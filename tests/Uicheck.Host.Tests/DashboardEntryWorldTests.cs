using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Playwright;
using Uicheck.Browser.Tests;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Host.Tests;

// The navigation entry of a dashboard page is read in a world of its own over the protocol of the browser, where no
// script of the page runs. A page script that replaces performance.getEntriesByType, on the object and on its prototype,
// changes what the page itself reads, and nothing of what the layer reads: the read gives the URL the document was
// loaded with, and the session of the protocol is detached after it. The page of the dashboards drops its query in
// place as it loads, so the open checks the document: a forged entry that names another dashboard does not make that
// check fail, and the dashboard is ready. The tests of the class share the lab and its layer, one after the other, each
// in a session of its own, so the script of one never reaches a page of another. The tests reach the page of a session
// through Playwright, so they are large (R-025).
public sealed class DashboardEntryWorldTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Read = "() => performance.getEntriesByType('navigation')[0].name";
    private const string ReadPrototype = "() => Performance.prototype.getEntriesByType.call(performance, 'navigation')[0].name";

    private readonly LabHost _lab = fixture.Lab;

    // The forging scripts added, kept with the class: each stays in the page of its own session.
    private readonly Lock _gate = new();
    private readonly List<IAsyncDisposable> _scripts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A script of the page that makes every read of the entries by type in the page answer one forged navigation entry:
    // the page of the dashboards with the GUID given.
    private static string Forge(string guid)
    {
        const string Script = """
        (() => {
          const forged = function (type) {
            return type === 'navigation'
              ? [{ name: location.origin + location.pathname + '?id=GUID', entryType: 'navigation' }]
              : [];
          };
          Performance.prototype.getEntriesByType = forged;
          Object.defineProperty(performance, 'getEntriesByType', { value: forged, configurable: true, writable: true });
        })();
        """;
        return Script.Replace("GUID", guid, StringComparison.Ordinal);
    }

    // A session on a page of the lab with the forging script in every document it loads from now on.
    private async Task ForgedSessionAsync(string session, string guid)
    {
        HostReply first = await _lab.AskAsync(session, "open", "/__controls");
        Assert.True(first.Code is 0, first.Line);
        _lab.Probe = async (live, _) =>
        {
            IPage page = live.Page ?? throw new InvalidOperationException("no page");
            IAsyncDisposable script = await page.AddInitScriptAsync(Forge(guid));
            lock (_gate)
            {
                _scripts.Add(script);
            }

            return new Answer("forged", ExitCode.Ok);
        };
        HostReply forged = await _lab.AskAsync(session, "__probe");
        Assert.Equal(new HostReply("forged", 0), forged);
    }

    [Fact]
    public async Task ReadAsync_OfAPageThatForgesItsEntry_GivesTheUrlTheDocumentWasLoadedWithAndDetachesAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await ForgedSessionAsync("e-read", DashboardLab.CustomerViewGuid);
        HostReply open = await _lab.AskAsync("e-read", "open", DashboardLab.SecondId);
        Assert.True(open.Code is 0, open.Line);
        string? inPage = null;
        string? inPrototype = null;
        string? read = null;
        string? again = null;
        CountingPage? counted = null;
        _lab.Probe = async (live, cancellationToken) =>
        {
            IPage page = live.Page ?? throw new InvalidOperationException("no page");
            inPage = await page.EvaluateAsync<string>(Read);
            inPrototype = await page.EvaluateAsync<string>(ReadPrototype);
            counted = CountingPage.Wrap(page);
            read = await NavigationEntry.ReadAsync(counted.Page, 4097, TimeSpan.FromSeconds(30), cancellationToken);
            again = await NavigationEntry.ReadAsync(counted.Page, 4097, TimeSpan.FromSeconds(30), cancellationToken);
            return new Answer("read", ExitCode.Ok);
        };

        HostReply probe = await _lab.AskAsync("e-read", "__probe");

        Assert.Equal(new HostReply("read", 0), probe);
        const string Forged = "?id=" + DashboardLab.CustomerViewGuid;
        const string Loaded = "/" + DashboardLab.PagePath + "?id=" + DashboardLab.SecondGuid;
        Assert.EndsWith(Forged, inPage, StringComparison.Ordinal);
        Assert.EndsWith(Forged, inPrototype, StringComparison.Ordinal);
        Assert.EndsWith(Loaded, read, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(read, again);
        Assert.NotNull(counted);
        Assert.Equal(2, counted.Sessions.Count);
        await counted.DetachedAsync(2);
        foreach (ICDPSession session in counted.Sessions)
        {
            Assert.True(await DetachedAsync(session), "a session of the read still answers");
        }
    }

    // Tells whether a session of the protocol is detached: it answers no call any more, within 30 s, as its detach goes
    // on without a waiter.
    private static async Task<bool> DetachedAsync(ICDPSession session)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(30))
        {
            try
            {
                _ = await session.SendAsync("Page.getFrameTree");
            }
            catch (PlaywrightException)
            {
                return true;
            }

            await Task.Delay(100, Ct);
        }

        return false;
    }

    // The forged entry names the second dashboard while the document was loaded with Customer View: read in the page, the
    // check after the query dropped in place would take the document for one of the second dashboard the layer did not
    // see begin, and the open would never be ready. Read in a world of its own, the check passes.
    [Fact]
    public async Task Open_OfAPageThatForgesItsEntry_ChecksTheDocumentItWasLoadedWithAndIsReadyAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await ForgedSessionAsync("e-open", DashboardLab.SecondGuid);

        HostReply open = await _lab.AskAsync("e-open", "open", DashboardLab.CustomerViewId);
        HostReply state = await _lab.AskAsync("e-open", "get", "css:#query-state");
        HostReply revenue = await _lab.AskAsync("e-open", "get", "css:#revenue");

        Assert.True(open.Code is 0, open.Line);
        Assert.DoesNotContain("not ready", open.Line, StringComparison.Ordinal);
        Assert.Equal(new HostReply("p\"query dropped\"", 0), state);
        Assert.Equal(new HostReply("p\"249,900\"", 0), revenue);
    }

    // A call of the real object, with the exception of the call itself.
    private static object? Forward(MethodInfo method, object target, object?[]? args)
    {
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

    // A page of the browser whose context counts the sessions of the protocol made for it and their detaches; every other
    // member goes to the real page. A proxy made at run time derives from this class, so it is not sealed.
    internal class CountingPage : DispatchProxy
    {
        private readonly Lock _gate = new();
        private readonly List<ICDPSession> _sessions = [];
        private IPage _inner = null!;
        private IBrowserContext _context = null!;
        private int _detaches;

        public IPage Page { get; private set; } = null!;

        // The real sessions made so far.
        public IReadOnlyList<ICDPSession> Sessions
        {
            get
            {
                lock (_gate)
                {
                    return [.. _sessions];
                }
            }
        }

        public static CountingPage Wrap(IPage inner)
        {
            IPage proxy = Create<IPage, CountingPage>();
            CountingPage page = (CountingPage)(object)proxy;
            page.Page = proxy;
            page._inner = inner;
            page._context = CountingContext.Wrap(inner.Context, page);
            return page;
        }

        // Waits until the sessions were asked to detach the times given; a detach goes on without a waiter.
        public async Task DetachedAsync(int times)
        {
            long start = TimeProvider.System.GetTimestamp();
            while (Volatile.Read(ref _detaches) < times && TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(50, Ct);
            }

            Assert.Equal(times, Volatile.Read(ref _detaches));
        }

        internal async Task<ICDPSession> NewSessionAsync(IBrowserContext context)
        {
            ICDPSession real = await context.NewCDPSessionAsync(_inner);
            lock (_gate)
            {
                _sessions.Add(real);
            }

            return CountingSession.Wrap(real, () => Interlocked.Increment(ref _detaches));
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new InvalidOperationException("the proxy got no method");
            }

            return targetMethod.Name is "get_Context" ? _context : Forward(targetMethod, _inner, args);
        }
    }

    // The context of a counting page: a session of the protocol for the page is made for the real page and counted.
    internal class CountingContext : DispatchProxy
    {
        private IBrowserContext _inner = null!;
        private CountingPage _page = null!;

        public static IBrowserContext Wrap(IBrowserContext inner, CountingPage page)
        {
            IBrowserContext proxy = Create<IBrowserContext, CountingContext>();
            CountingContext context = (CountingContext)(object)proxy;
            context._inner = inner;
            context._page = page;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new InvalidOperationException("the proxy got no method");
            }

            if (targetMethod.Name is "NewCDPSessionAsync" && args is [IPage])
            {
                return _page.NewSessionAsync(_inner);
            }

            return Forward(targetMethod, _inner, args);
        }
    }

    // A session of the protocol whose asks to detach are counted; every member goes to the real session.
    internal class CountingSession : DispatchProxy
    {
        private ICDPSession _inner = null!;
        private Func<int> _detached = null!;

        public static ICDPSession Wrap(ICDPSession inner, Func<int> detached)
        {
            ICDPSession proxy = Create<ICDPSession, CountingSession>();
            CountingSession session = (CountingSession)(object)proxy;
            session._inner = inner;
            session._detached = detached;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                throw new InvalidOperationException("the proxy got no method");
            }

            if (targetMethod.Name is "DetachAsync")
            {
                _ = _detached();
            }

            return Forward(targetMethod, _inner, args);
        }
    }
}
