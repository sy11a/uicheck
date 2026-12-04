using Uicheck.Core.Browser;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// A page the core lets go never costs a real tab: with the list full (8 tabs), a popup of a page of the core's own that
// comes after its window, or the page of a tab new nobody waits for any more that comes after the hold, takes no number,
// closes no tab and leaves no note, and is closed. While such a making goes on alone (abandoned), a page of the site
// with an opener is a tab at once, a page without one is held until the making ends, and a page that cannot tell its
// opener is a page of the site. The pages tell their openers through the fakes; the hold of a making nobody waits for
// runs on the system clock (the close timeout, 3 s), and the tests that need it abandoned wait for it on an event: the
// tab of a page of the site held in the window comes when the window ends, after the making was abandoned.
public sealed class TabLetGoTests
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    // A list of the tabs of a fake context with its first page adopted as the current one, and pages of the site opened
    // until the list holds the given number of tabs.
    private static (TabList Tabs, FakeContext Context, FakePage First) Started(int open)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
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

    // A tab new whose wait the token stopped, and whose making goes on past the hold of its window: a page of the site
    // that tells its opener (the first page), reported in the window (or after it), becomes the tab of the given number,
    // and once it is there the making is abandoned (it is abandoned before the window ends).
    private static async Task<FakeMaking> AbandonedAsync(TabList tabs, FakeContext context, FakePage first, int marker, CancellationToken cancellationToken)
    {
        FakeMaking making = new();
        context.NewPage = making;
        using (CancellationTokenSource stop = new())
        {
            await stop.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await TabCommand.NewAsync(tabs, tab => tabs.MakeCurrent(tab), context.Context, _profile, layer: null, "/new", stop.Token));
        }

        FakePage site = FakePage.Make(Base + "marker");
        site.Opener(first);
        context.Report(site);
        Tab? tab = await tabs.FindAsync(marker, TimeSpan.FromSeconds(1), new StillClock(), cancellationToken);
        Assert.Same(site.Page, tab!.Page);
        _ = tabs.TakeNotes();
        return making;
    }

    // ---- (a) a popup of a page of the core's own after its window ----

    // The probe page's window ended; the context reports a popup the probe page opened (the page first, then the
    // opener's Popup event): no tab, no number, no cap, no note, and the popup is closed.
    [Fact]
    public void Followed_APopupAfterTheWindow_WithEightTabs_CostsNoTab()
    {
        (TabList tabs, FakeContext context, _) = Started(TabList.Cap);
        FakePage probe = FakePage.Make(Base + "__login/home");
        using (TabMaking window = tabs.BeginMaking())
        {
            window.ClaimWithPopups(probe.Page);
        }

        FakePage popup = FakePage.Make(Base + "popup");
        popup.Opener(probe);

        context.Report(popup);
        string[] reported = Ids(tabs);
        probe.Raise("Popup", popup.Page);
        string[] raised = Ids(tabs);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        Assert.Equal(Numbered(TabList.Cap), reported);
        Assert.Equal(Numbered(TabList.Cap), raised);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal((1, 0), (popup.Closes, probe.Closes));
        Assert.Equal("t9", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }

    // ---- (b) the page of a tab new after the hold ----

    // A tab new nobody waits for, abandoned after the hold with 8 tabs open; the context then reports its page with no
    // opener, and the making ends with it: no tab goes, no number is used, no note, and the page is closed.
    [Fact(Timeout = 60_000)]
    public async Task Abandoned_ThePageOfTheMakingAfterTheHold_WithEightTabs_CostsNoTabAsync()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started(TabList.Cap - 1);
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeMaking making = await AbandonedAsync(tabs, context, first, TabList.Cap, ct);
        FakePage page = FakePage.Make("about:blank");
        page.Opener(opener: null);
        TaskCompletionSource closed = Closing(page);

        context.Report(page);
        string[] reported = Ids(tabs);
        making.Complete(page);
        await closed.Task.WaitAsync(ct);
        string notes = Notes(tabs);
        FakePage after = context.Open(Base + "after");

        Assert.Equal(Numbered(TabList.Cap), reported);
        Assert.Equal(" | dropped 0 | refused 0", notes);
        Assert.Equal(1, page.Closes);
        Assert.Equal("t9", tabs.Open.Single(tab => ReferenceEquals(tab.Page, after.Page)).Id);
    }

    // ---- (c) a page of the site while a making is abandoned ----

    // While the making is abandoned, a page of the site with an opener is a tab at once; one without an opener is held
    // (it may be the page of the making) until the making ends, then it is the next tab with its note, and the page of
    // the making is let go.
    [Fact(Timeout = 60_000)]
    public async Task Abandoned_APageOfTheSite_WithAnOpenerAtOnce_WithoutOneWhenTheMakingEndsAsync()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started(1);
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeMaking making = await AbandonedAsync(tabs, context, first, 2, ct);
        FakePage opened = FakePage.Make(Base + "opened");
        opened.Opener(first);
        FakePage orphan = FakePage.Make(Base + "orphan");
        orphan.Opener(opener: null);
        FakePage page = FakePage.Make("about:blank");
        page.Opener(opener: null);
        TaskCompletionSource closed = Closing(page);

        context.Report(opened);
        string[] withOpener = Ids(tabs);
        context.Report(orphan);
        context.Report(page);
        string[] held = Ids(tabs);
        making.Complete(page);
        Tab? released = await tabs.FindAsync(4, TimeSpan.FromSeconds(1), new StillClock(), ct);
        await closed.Task.WaitAsync(ct);

        Assert.Equal(["t1", "t2", "t3"], withOpener);
        Assert.Equal(["t1", "t2", "t3"], held);
        Assert.Same(orphan.Page, released!.Page);
        Assert.Equal(["t1", "t2", "t3", "t4"], Ids(tabs));
        Assert.Equal("t3 opened,t4 opened | dropped 0 | refused 0", Notes(tabs));
        Assert.Equal((1, 0, 0), (page.Closes, orphan.Closes, opened.Closes));
    }

    // ---- (d) a page that cannot tell its opener ----

    // While the making is abandoned, a page that fails to tell its opener, and one that never answers, are pages of the
    // site: each is a tab at once.
    [Fact(Timeout = 60_000)]
    public async Task Abandoned_APageThatCannotTellItsOpener_IsATabAtOnceAsync()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started(1);
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeMaking making = await AbandonedAsync(tabs, context, first, 2, ct);
        FakePage failing = FakePage.Make(Base + "failing");
        FakePage silent = FakePage.Make(Base + "silent");
        silent.OpenerUntold();
        FakePage page = FakePage.Make("about:blank");
        page.Opener(opener: null);
        TaskCompletionSource closed = Closing(page);

        context.Report(failing);
        context.Report(silent);
        string[] reported = Ids(tabs);
        making.Complete(page);
        await closed.Task.WaitAsync(ct);

        Assert.Equal(["t1", "t2", "t3", "t4"], reported);
        Assert.Same(failing.Page, tabs.Open[2].Page);
        Assert.Same(silent.Page, tabs.Open[3].Page);
        Assert.Equal("t3 opened,t4 opened | dropped 0 | refused 0", Notes(tabs));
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
