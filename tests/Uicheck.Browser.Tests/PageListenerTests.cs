using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// A layer that follows pages gets every page of a session once, before the page navigates: the first page, the page made
// after the browser went away, and the page made after the page itself went away. Its Listen may throw: the command that
// made the page fails as on any exception of a layer call.
public sealed class PageListenerTests
{
    // How many page loads the fixture saw that are no login page.
    private static int Loads(LabHost lab) =>
        lab.Fixture.RequestLog.Count(request => request.Navigation && !request.Path.StartsWith("/__login/", StringComparison.Ordinal));

    [Fact]
    public async Task Listen_IsCalledOncePerPageBeforeItsFirstNavigationAndAgainForEachNewPageAsync()
    {
        ListeningLayer layer = new();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));
        layer.Loads = () => Loads(lab);

        HostReply first = await lab.AskAsync("l", "open", "/__controls");
        HostReply second = await lab.AskAsync("l", "open", "/");
        int afterSession = layer.Calls.Count;

        lab.Counting!.Gone();
        HostReply browser = await lab.AskAsync("l", "get", "css:#desc");
        int afterBrowser = layer.Calls.Count;

        HostReply gone = await lab.AskAsync("l", "__page-gone");
        HostReply page = await lab.AskAsync("l", "get", "css:#desc");

        Assert.Equal(0, first.Code);
        Assert.Equal(0, second.Code);
        Assert.Equal(0, browser.Code);
        Assert.StartsWith("browser restarted: reopened ", browser.Line, StringComparison.Ordinal);
        Assert.Equal("page gone", gone.Line);
        Assert.Equal(0, page.Code);
        Assert.StartsWith("page restarted: reopened ", page.Line, StringComparison.Ordinal);
        Assert.Equal(1, afterSession);
        Assert.Equal(2, afterBrowser);
        Assert.Equal(3, layer.Calls.Count);

        // Three pages, each a new one.
        Assert.Equal(3, layer.Calls.Select(call => call.Page).Distinct(ReferenceEqualityComparer.Instance).Count());

        // Each page was given to the layer before it loaded anything: the first before the first open loaded its page,
        // each later one before the reopen loaded its page.
        Assert.Equal(0, layer.Calls[0].LoadsBefore);
        Assert.Equal(2, layer.Calls[1].LoadsBefore);
        Assert.Equal(3, layer.Calls[2].LoadsBefore);
        Assert.Equal(4, Loads(lab));
    }

    // Two sessions have a page each: each page is given to the layer once.
    [Fact]
    public async Task Listen_IsCalledForThePageOfEachSessionAsync()
    {
        ListeningLayer layer = new();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));

        HostReply a = await lab.AskAsync("a", "open", "/");
        HostReply b = await lab.AskAsync("b", "open", "/");
        HostReply again = await lab.AskAsync("a", "get", "css:#desc");

        Assert.Equal((0, 0, 0), (a.Code, b.Code, again.Code));
        Assert.Equal(2, layer.Calls.Count);
        Assert.NotSame(layer.Calls[0].Page, layer.Calls[1].Page);
    }

    // A Listen that throws fails the command that made the page, as the exception of a layer call does; the next
    // command of the session runs.
    [Fact]
    public async Task Listen_ThatThrows_FailsTheCommandThatMadeThePageAsync()
    {
        ListeningLayer layer = new() { ThrowOnFirst = true };
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: layer));
        int loads = Loads(lab);

        HostReply failed = await lab.AskAsync("t", "open", "/");
        int loadsAfterFailure = Loads(lab);
        HostReply next = await lab.AskAsync("t", "open", "/");

        Assert.Equal(new HostReply("command failed: open", 3), failed);
        Assert.Equal(loads, loadsAfterFailure);
        Assert.Equal(0, next.Code);
    }

    // A layer without the capability: the session opens and reads as before.
    [Fact]
    public async Task ALayerThatDoesNotFollowPages_IsUnaffectedAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Layer: new DefaultReadyLayer()));

        HostReply open = await lab.AskAsync("n", "open", "/");
        lab.Counting!.Gone();
        HostReply read = await lab.AskAsync("n", "get", "css:#desc");

        Assert.Equal(0, open.Code);
        Assert.Equal(0, read.Code);
        Assert.StartsWith("browser restarted: reopened ", read.Line, StringComparison.Ordinal);
    }

    // A layer that knows nothing, keeps every default of ISiteLayer, and follows pages: it notes each page it is given
    // and how many page loads the fixture had seen then. It touches nothing of the page.
    private sealed class ListeningLayer : ISiteLayer, IPageListener
    {
        private readonly Lock _lock = new();
        private readonly List<(object Page, int LoadsBefore)> _calls = [];
        private bool _thrown;

        public bool ThrowOnFirst { get; init; }

        public Func<int> Loads { get; set; } = () => -1;

        public IReadOnlyList<(object Page, int LoadsBefore)> Calls
        {
            get
            {
                lock (_lock)
                {
                    return [.. _calls];
                }
            }
        }

        public string Name => "listening";

        public bool ForSite(SiteProfile profile) => true;

        public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
            Task.FromResult<AddressResolution?>(null);

        public Uri? OpenUrl(SiteProfile profile, string text) => null;

        public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);

        public void Listen(IPage page)
        {
            lock (_lock)
            {
                _calls.Add((page, Loads()));
                if (!ThrowOnFirst || _thrown)
                {
                    return;
                }

                _thrown = true;
            }

            throw new InvalidOperationException("the layer could not follow the page");
        }
    }
}
