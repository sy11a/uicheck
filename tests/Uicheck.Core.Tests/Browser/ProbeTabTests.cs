using System.Diagnostics;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The page of the probe of the login in the tabs of a session, on a fake context, run as a command of the host runs the
// probe: in a window of making of the tab list, the page claimed as it is made, and the making the probe stopped
// waiting for handed to the let-go of the window. A probe page that is not made within 10 s comes after the timeout and
// is let go: it is never a tab, takes no number and leaves no note. A probe page whose close never ends is no tab
// either, and the next page of the site is the next tab. A wait for the element of the probe the driver never answers
// fails the probe as a timeout, as a page not made in time does, never as a lost login; its page is closed and is no
// tab. The bounds run on the system clock, so each test waits its bound for real.
public sealed class ProbeTabTests
{
    private const string Base = "http://h.example/";

    // The longest any of these tests may take: a wait that never ends fails the test instead of holding the run.
    private const int Limit = 60_000;

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // The time the probe waits for its page and its element.
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(1);

    // How early a timer of a wait may fire as the stopwatch reads it: a timer counts the coarse tick of the system clock.
    private static readonly TimeSpan _tick = TimeSpan.FromMilliseconds(20);

    // A list of the tabs of a fake context with its first page adopted as the current one; the context makes its next
    // page when the test completes the making.
    private static (TabList Tabs, FakeContext Context, FakeMaking Making) Started()
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        _ = tabs.Adopt(FakePage.Make(Base + "main").Page, current: true);
        _ = tabs.TakeNotes();
        FakeMaking making = new();
        context.NewPage = making;
        return (tabs, context, making);
    }

    // The probe, as a command of the host runs it: in a window of making, its page claimed with its popups as it is
    // made, the making it stopped waiting for let go by the window, which owns itself from then on.
    private static async Task<Answer?> ProbeAsync(TabList tabs, FakeContext context, CancellationToken cancellationToken)
    {
        TabMaking? window = tabs.BeginMaking();
        TabMaking open = window;
        try
        {
            return await LoginProbe.CheckAsync(
                context.Context,
                _profile,
                _wait,
                page => window?.ClaimWithPopups(page),
                making =>
                {
                    open.LetGo(making);
                    window = null;
                },
                cancellationToken);
        }
        finally
        {
            window?.Dispose();
        }
    }

    private static string[] Ids(TabList tabs) => [.. tabs.Open.Select(tab => tab.Id)];

    // The notes the next answer would carry, as "t<n> opened|closed" joined by commas, then the counts of the notes
    // dropped and of the pages refused at the cap.
    private static string Notes(TabList tabs)
    {
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        string said = string.Join(',', notes.Select(note => note.Tab!.Id + (note.Opened ? " opened" : " closed")));
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{said} | dropped {dropped} | refused {refused}");
    }

    // The probe page is not made within 10 s: the probe fails as a timeout. The context then reports the page (with no
    // opener, as the browser reports a page the core made) and the making ends with it: the page is let go (closed),
    // no tab, no note, and the next page of the site is t2.
    [Fact(Timeout = Limit)]
    public async Task Probe_APageMadeAfterTheTimeout_IsNeverATabAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (TabList tabs, FakeContext context, FakeMaking making) = Started();
        Stopwatch watch = Stopwatch.StartNew();

        _ = await Assert.ThrowsAsync<TimeoutException>(async () => await ProbeAsync(tabs, context, ct));

        TimeSpan took = watch.Elapsed;
        ProbePage late = ProbePage.Make();
        late.Fake.Opener(opener: null);
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        late.Fake.OnClose(() => closed.TrySetResult());
        context.Report(late.Fake);
        string[] reported = Ids(tabs);
        making.Complete(late.Fake);
        await closed.Task.WaitAsync(ct);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        Assert.InRange(took, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(30));
        Assert.Equal(["t1"], reported);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal(1, late.Closes);
        Assert.Equal("t2", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }

    // The probe page is reported while it is made (before its making ends, as the browser reports it), the login is
    // alive, and the close of the probe page never ends: the probe is alive once the close was given up (3 s), the page
    // is no tab and leaves no note, and the next page of the site is t2.
    [Fact(Timeout = Limit)]
    public async Task Probe_APageWhoseCloseNeverEnds_IsNoTabAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (TabList tabs, FakeContext context, FakeMaking making) = Started();
        ProbePage page = ProbePage.Make(closeNeverEnds: true);
        page.Fake.Opener(opener: null);
        Stopwatch watch = Stopwatch.StartNew();

        Task<Answer?> probe = ProbeAsync(tabs, context, ct);
        context.Report(page.Fake);
        making.Complete(page.Fake);
        Answer? answer = await probe;

        TimeSpan took = watch.Elapsed;
        string[] ids = Ids(tabs);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        Assert.Null(answer);
        Assert.InRange(took, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(23));
        Assert.Equal(["t1"], ids);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal(1, page.Closes);
        Assert.False(page.Fake.IsClosed);
        Assert.Equal("t2", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }

    // The probe page is made and reported, the go-to comes, and the driver never answers the wait for the element of the
    // probe: the probe fails as a timeout once the wait was given up (the timeout and the margin of the driver), as a
    // probe page not made in time fails it, never as a lost login. The page is closed, is no tab and leaves no note, and
    // the next page of the site is t2.
    [Fact(Timeout = Limit)]
    public async Task Probe_AWaitForTheElementThatNeverAnswers_IsATimeoutAndThePageIsNoTabAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (TabList tabs, FakeContext context, FakeMaking making) = Started();
        Stopwatch watch = new();
        ProbePage page = ProbePage.Make(waitFor: () =>
        {
            watch.Start();
            return ProbePage.Never();
        });
        page.Fake.Opener(opener: null);

        Task<Answer?> probe = ProbeAsync(tabs, context, ct);
        context.Report(page.Fake);
        making.Complete(page.Fake);
        TimeoutException? failed = null;
        try
        {
            _ = await probe;
        }
        catch (TimeoutException exception)
        {
            failed = exception;
        }

        TimeSpan took = watch.Elapsed;
        string[] ids = Ids(tabs);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        TimeSpan bound = _wait + LoginCall.Margin;
        Assert.NotNull(failed);
        Assert.InRange(took, bound - _tick, bound * 4);
        Assert.Equal(["t1"], ids);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal((1, 1, true), (page.Waits, page.Closes, page.Fake.IsClosed));
        Assert.Equal("t2", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }
}
