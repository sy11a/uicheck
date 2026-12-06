using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Run;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The waits of the makings of a page and the holds of the pages that come meanwhile run on the clock of the tab list, here
// a clock the test moves by hand: a tab new whose page never comes fails with the timeout once 30 s passed on it; the
// window of a making nobody waits for any more ends after the close timeout (3 s) on it, and a page of the site held in
// it becomes a tab then. While such a making goes on alone (abandoned), a page without an opener is held 30 s at most
// from when it came, whatever other making is abandoned meanwhile, then it is the next tab with its note; and the page
// of the making, however late it comes, is let go and never costs a real tab. Nothing waits for the system clock: a
// tab or a close comes on an event of the list or of the page.
public sealed class TabHoldClockTests
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // A list of the tabs of a fake context on the clock given, its first page adopted as the current one, and pages of
    // the site opened until the list holds the given number of tabs; no note is left.
    private static (TabList Tabs, FakeContext Context, FakePage First) Started(ManualClock clock, int open)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks(), clock);
        tabs.Watch(context.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = tabs.Adopt(first.Page, current: true);
        for (int number = 2; number <= open; number++)
        {
            _ = context.Open(Base + "site" + number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        _ = tabs.TakeNotes();
        return (tabs, context, first);
    }

    private static string[] Ids(TabList tabs) => [.. tabs.Open.Select(tab => tab.Id)];

    private static string[] Numbered(int last) =>
        [.. Enumerable.Range(1, last).Select(number => "t" + number.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    // The notes the next answer would carry, as "t<n> opened|closed" joined by commas, then the counts of the notes
    // dropped and of the pages refused at the cap.
    private static string Notes(TabList tabs)
    {
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        string said = string.Join(',', notes.Select(note => note.Tab!.Id + (note.Opened ? " opened" : " closed")));
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{said} | dropped {dropped} | refused {refused}");
    }

    // A source done when the page closes.
    private static TaskCompletionSource Closing(FakePage page)
    {
        TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.OnClose(() => closed.TrySetResult());
        return closed;
    }

    // Waits for the tab of a number: it comes on an event of the list (the clock of the wait never fires).
    private static async Task<Tab> TabAsync(TabList tabs, int number, CancellationToken cancellationToken)
    {
        Tab? tab = await tabs.FindAsync(number, TimeSpan.FromSeconds(1), new StillClock(), cancellationToken);
        return tab!;
    }

    // A tab new whose wait the token stopped before the making ended: the command fails with the cancellation, and the
    // making goes on, its window open until the close timeout passed on the clock of the list.
    private static async Task<FakeMaking> StoppedAsync(TabList tabs, FakeContext context)
    {
        FakeMaking making = new();
        context.NewPage = making;
        using CancellationTokenSource stop = new();
        await stop.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TabCommand.NewAsync(tabs, tab => tabs.MakeCurrent(tab), context.Context, _profile, layer: null, "/new", stop.Token));
        return making;
    }

    // A tab new nobody waits for, abandoned once the clock passed its hold (3 s): a page of the site that tells its opener
    // (the first page), held in its window, becomes the tab of the given number when the window ends, after the making
    // was abandoned. Its note is taken.
    private static async Task<FakeMaking> AbandonedAsync(
        TabList tabs, FakeContext context, FakePage first, ManualClock clock, int marker, CancellationToken cancellationToken)
    {
        FakeMaking making = await StoppedAsync(tabs, context);
        FakePage site = FakePage.Make(Base + "marker" + marker.ToString(System.Globalization.CultureInfo.InvariantCulture));
        site.Opener(first);
        context.Report(site);
        clock.Advance(TimeSpan.FromSeconds(3.5));
        Tab tab = await TabAsync(tabs, marker, cancellationToken);
        Assert.Same(site.Page, tab.Page);
        _ = tabs.TakeNotes();
        return making;
    }

    // ---- the waits of a making on the clock of the list ----

    // A tab new whose page never comes waits on the clock of the list: it still waits when 29 s passed on it, and fails
    // with the timeout once 30 s passed; no tab is made.
    [Fact(Timeout = 30_000)]
    public async Task New_APageThatNeverComes_FailsWithTheTimeoutOnceTheClockPassedThirtySecondsAsync()
    {
        ManualClock clock = new();
        (TabList tabs, FakeContext context, _) = Started(clock, 1);
        context.NewPage = new FakeMaking();

        Task<Answer> made = TabCommand.NewAsync(
            tabs, tab => tabs.MakeCurrent(tab), context.Context, _profile, layer: null, "/new", TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(29));
        bool doneEarly = made.IsCompleted;
        clock.Advance(TimeSpan.FromSeconds(1.5));
        TimeoutException? failed = null;
        try
        {
            _ = await made.WaitAsync(TestContext.Current.CancellationToken);
        }
        catch (TimeoutException exception)
        {
            failed = exception;
        }

        Assert.False(doneEarly);
        Assert.NotNull(failed);
        Assert.Equal(["t1"], Ids(tabs));
        Assert.Equal(" | dropped 0 | refused 0", Notes(tabs));
    }

    // A tab new nobody waits for keeps its window open until the close timeout (3 s) passed on the clock of the list: a
    // page of the site that comes meanwhile is held while 2.9 s passed, and becomes the next tab with its note once the
    // clock passed 3 s, though the making never ends.
    [Fact(Timeout = 30_000)]
    public async Task LetGo_TheWindowReleasesAHeldPageOfTheSite_OnceTheClockPassedTheHoldAsync()
    {
        ManualClock clock = new();
        (TabList tabs, FakeContext context, FakePage first) = Started(clock, 1);
        _ = await StoppedAsync(tabs, context);
        FakePage site = FakePage.Make(Base + "site");
        site.Opener(first);

        context.Report(site);
        clock.Advance(TimeSpan.FromSeconds(2.9));
        string[] held = Ids(tabs);
        clock.Advance(TimeSpan.FromSeconds(0.2));
        Tab released = await TabAsync(tabs, 2, TestContext.Current.CancellationToken);

        Assert.Equal(["t1"], held);
        Assert.Same(site.Page, released.Page);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal("t2 opened | dropped 0 | refused 0", Notes(tabs));
        Assert.Equal(0, site.Closes);
    }

    // ---- the hold of a page without an opener ----

    // While a making that never ends is abandoned, a page of the site without an opener is held: still held when 29 s
    // passed since it came, the next tab with its note once 30 s passed, and open.
    [Fact(Timeout = 30_000)]
    public async Task Abandoned_APageWithoutAnOpener_IsTheNextTabOnceThirtySecondsPassedSinceItCameAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        (TabList tabs, FakeContext context, FakePage first) = Started(clock, 1);
        _ = await AbandonedAsync(tabs, context, first, clock, 2, ct);
        FakePage orphan = FakePage.Make(Base + "orphan");
        orphan.Opener(opener: null);

        context.Report(orphan);
        string[] reported = Ids(tabs);
        clock.Advance(TimeSpan.FromSeconds(29));
        string[] held = Ids(tabs);
        clock.Advance(TimeSpan.FromSeconds(1.5));
        Tab released = await TabAsync(tabs, 3, ct);

        Assert.Equal(["t1", "t2"], reported);
        Assert.Equal(["t1", "t2"], held);
        Assert.Same(orphan.Page, released.Page);
        Assert.Equal(["t1", "t2", "t3"], Ids(tabs));
        Assert.Equal("t3 opened | dropped 0 | refused 0", Notes(tabs));
        Assert.Equal(0, orphan.Closes);
    }

    // A second making abandoned while the page without an opener is held does not hold it longer: the page came at 3.5 s,
    // the second making is abandoned at 13.5 s (its marker t3 comes then), and the page is still held at 32.5 s and the
    // next tab once 33.5 s passed, while both makings go on.
    [Fact(Timeout = 30_000)]
    public async Task Abandoned_ASecondAbandonedMaking_DoesNotExtendTheHoldOfAPageWithoutAnOpenerAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        (TabList tabs, FakeContext context, FakePage first) = Started(clock, 1);
        _ = await AbandonedAsync(tabs, context, first, clock, 2, ct);
        FakePage orphan = FakePage.Make(Base + "orphan");
        orphan.Opener(opener: null);
        context.Report(orphan);
        clock.Advance(TimeSpan.FromSeconds(6.5));

        _ = await AbandonedAsync(tabs, context, first, clock, 3, ct);
        string[] second = Ids(tabs);
        clock.Advance(TimeSpan.FromSeconds(19));
        string[] held = Ids(tabs);
        clock.Advance(TimeSpan.FromSeconds(1));
        Tab released = await TabAsync(tabs, 4, ct);

        Assert.Equal(["t1", "t2", "t3"], second);
        Assert.Equal(["t1", "t2", "t3"], held);
        Assert.Same(orphan.Page, released.Page);
        Assert.Equal(["t1", "t2", "t3", "t4"], Ids(tabs));
        Assert.Equal("t4 opened | dropped 0 | refused 0", Notes(tabs));
        Assert.Equal(0, orphan.Closes);
    }

    // ---- the page of an abandoned making, however late ----

    // A tab new nobody waits for, abandoned with 8 tabs open; 34 s pass on the clock of the list, then the context
    // reports its page with no opener and the making ends with it: no tab goes, no number is used, no note, and the page
    // is closed once.
    [Fact(Timeout = 30_000)]
    public async Task Abandoned_ThePageOfTheMakingPastThirtyThreeSeconds_WithEightTabs_CostsNoTabAsync()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ManualClock clock = new();
        (TabList tabs, FakeContext context, FakePage first) = Started(clock, TabList.Cap - 1);
        FakeMaking making = await AbandonedAsync(tabs, context, first, clock, TabList.Cap, ct);
        clock.Advance(TimeSpan.FromSeconds(30.5));
        FakePage page = FakePage.Make("about:blank");
        page.Opener(opener: null);
        TaskCompletionSource closed = Closing(page);

        context.Report(page);
        string[] reported = Ids(tabs);
        making.Complete(page);
        await closed.Task.WaitAsync(ct);
        string[] after = Ids(tabs);
        string notes = Notes(tabs);
        FakePage next = context.Open(Base + "next");

        Assert.Equal(Numbered(TabList.Cap), reported);
        Assert.Equal(Numbered(TabList.Cap), after);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal(1, page.Closes);
        Assert.Equal("t9", tabs.Open.Single(tab => ReferenceEquals(tab.Page, next.Page)).Id);
    }

    // A clock that never moves and whose timers never fire: a wait on it ends only by what it waits for.
    private sealed class StillClock : TimeProvider
    {
        public override long GetTimestamp() => 0;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new NoTimer();

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
