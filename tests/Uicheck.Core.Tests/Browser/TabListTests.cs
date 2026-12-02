using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The tabs of a session without a browser: every page of the context is a tab numbered in the order it came (t1 the
// page of the session), the current one is a pointer, at most 8 are open (past that the oldest that is not current is
// closed), and the next answer says once what came and went since the last one. The pages and the context are fakes
// whose events the tests raise.
public sealed class TabListTests : IDisposable
{
    private const string Base = "http://h.example/";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri(Base),
        LoginProbe = new SiteLoginProbe { Url = new Uri(Base + "__login/home"), Selector = "#signed-in" },
    };

    private readonly TempDirectory _temp = new();
    private readonly IHostBrowser _host;

    public TabListTests() => _host = Inert.Host();

    public void Dispose()
    {
        _host.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A list of the tabs of a fake context with its first page adopted as the current one.
    private static (TabList Tabs, FakeContext Context, FakePage First) Started(TabHooks? hooks = null)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(hooks ?? new TabHooks());
        tabs.Watch(context.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = tabs.Adopt(first.Page, current: true);
        return (tabs, context, first);
    }

    private static string[] Ids(TabList tabs) => [.. tabs.Open.Select(tab => tab.Id)];

    // A session of a host that never ran, with the browser of its tabs; layer is the layer of the site.
    private (HostSession Session, SessionBrowser Browser, FakeContext Context, FakePage First) Session(ISiteLayer? layer = null)
    {
        HostOptions options = new() { Profile = _profile, SiteLayer = layer };
        HostContext context = new(new HostPaths(_temp.Path, "lab"), options, processId: 1, new FrozenClock());
        HostSession session = new("s", new AnswerWriter(Path.Combine(_temp.Path, "out", "s")), context);
        SessionBrowser browser = new(session, _host);
        session.Browser = browser;
        FakeContext fake = FakeContext.Make();
        browser.Tabs.Watch(fake.Context);
        FakePage first = FakePage.Make(Base + "main");
        _ = browser.Tabs.Adopt(first.Page, current: true);
        return (session, browser, fake, first);
    }

    // The answer of a command with the notes of the tabs at its end.
    private static async Task<string> NotedAsync(HostSession session, string line = "clicked css:#a", bool gesture = false)
    {
        Answer answer = await TabAnswers.WithNotesAsync(session, new Answer(line, ExitCode.Ok), gesture, Ct);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal(line, TabNoteReader.Without(answer.Line));
        return answer.Line;
    }

    // ---- numbering and the current tab ----

    [Fact]
    public void Adopt_TheFirstPage_IsT1Current_AndSaidByNobody()
    {
        (TabList tabs, _, FakePage first) = Started();

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Same(first.Page, tabs.CurrentPage);
        Assert.Equal("t1", tabs.Current!.Id);
        Assert.Empty(tabs.TakeNotes().Notes);
    }

    // The pages the site opens are tabs in the order they came, each said once, the current tab unchanged.
    [Fact]
    public void Appeared_PagesOfTheSite_AreTheNextTabsInOrder_TheCurrentStays()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();

        FakePage second = context.Open(Base + "b");
        FakePage third = context.Open(Base + "c");

        Assert.Equal(["t1", "t2", "t3"], Ids(tabs));
        Assert.Same(first.Page, tabs.CurrentPage);
        (IReadOnlyList<TabNote> notes, int dropped, int refused) = tabs.TakeNotes();
        Assert.Equal([(2, true), (3, true)], notes.Select(note => (note.Tab!.Number, note.Opened)));
        Assert.Equal((0, 0), (dropped, refused));
        Assert.Empty(tabs.TakeNotes().Notes);
        Assert.Same(second.Page, tabs.Open[1].Page);
        Assert.Same(third.Page, tabs.Open[2].Page);
    }

    // A page reported twice is one tab.
    [Fact]
    public void Appeared_ThePageAgain_IsNoNewTab()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");

        context.Report(second);

        Assert.Equal(["t1", "t2"], Ids(tabs));
        _ = Assert.Single(tabs.TakeNotes().Notes);
    }

    // The errors come from the context, each to the tab of its page: the console errors (no other message) and the
    // errors of the page; the current tab's alone are read.
    [Fact]
    public void Errors_AreKeptPerTab()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage second = context.Open(Base + "b");

        context.Error(first, "main broke");
        context.Console(second, "error", "popup error");
        context.Console(second, "log", "just a log");
        (IReadOnlyList<ErrorEntry> mainErrors, _) = tabs.CurrentErrors()!.Value;
        Assert.True(tabs.MakeCurrent(tabs.Open[1]));
        (IReadOnlyList<ErrorEntry> popupErrors, _) = tabs.CurrentErrors()!.Value;

        Assert.Equal([("page", "main broke")], mainErrors.Select(error => (error.Kind, error.Text)));
        Assert.Equal([("console", "popup error")], popupErrors.Select(error => (error.Kind, error.Text)));
    }

    // The errors of a page the context does not know as a tab or as held, and of no page, reach no tab.
    [Fact]
    public void Errors_OfAnUnknownPageOrOfNoPage_AreDropped()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        FakePage stranger = FakePage.Make(Base + "stranger");

        context.Error(stranger, "stranger broke");
        context.Console(stranger, "error", "stranger logged");
        context.Error(page: null, "nobody broke");
        context.Console(page: null, "error", "nobody logged");
        context.Report(stranger);

        Assert.Empty(tabs.ErrorsOf(tabs.Open[0]).Errors);
        Assert.Empty(tabs.ErrorsOf(tabs.Open[1]).Errors);
        Assert.Same(first.Page, tabs.CurrentPage);
    }

    // A page held while the core makes one keeps its errors, and its tab has them once it is added: an error of its
    // first document is never lost by a tab that is wired late.
    [Fact]
    public void Errors_OfAHeldPage_ReachItsTabWhenItIsAdded()
    {
        (TabList tabs, FakeContext context, _) = Started();

        using (tabs.BeginMaking())
        {
            FakePage popup = context.Open(Base + "popup");
            context.Console(popup, "error", "early console");
            context.Error(popup, "early page");
        }

        context.Error(FakePageOf(tabs, 1), "late page");

        Assert.Equal(
            [("console", "early console"), ("page", "early page"), ("page", "late page")],
            tabs.ErrorsOf(tabs.Open[1]).Errors.Select(error => (error.Kind, error.Text)));
    }

    // A held page that the core claims, or that is discarded, takes its errors with it: no tab ever shows them.
    [Fact]
    public void Errors_OfAHeldPageThatIsClaimedOrDiscarded_AreDropped()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage claimed = FakePage.Make(Base + "claimed");
        FakePage discarded = FakePage.Make(Base + "discarded");

        using (TabMaking window = tabs.BeginMaking())
        {
            context.Report(claimed);
            context.Report(discarded);
            context.Error(claimed, "claimed broke");
            context.Error(discarded, "discarded broke");
            window.Claim(claimed.Page);
            tabs.Discard(discarded.Page);
        }

        Tab late = tabs.Adopt(claimed.Page, current: false);

        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Empty(tabs.ErrorsOf(late).Errors);
        Assert.Empty(tabs.ErrorsOf(tabs.Open[0]).Errors);
        Assert.Equal(1, discarded.Closes);
    }

    // A held page keeps at most 64 errors; the tab it becomes starts with those and takes the later ones.
    [Fact]
    public void Errors_OfAHeldPage_AreBoundedAt64()
    {
        (TabList tabs, FakeContext context, _) = Started();

        using (tabs.BeginMaking())
        {
            FakePage popup = context.Open(Base + "popup");
            for (int index = 0; index < 70; index++)
            {
                context.Error(popup, "early " + index.ToString(CultureInfo.InvariantCulture));
            }
        }

        context.Error(FakePageOf(tabs, 1), "late");

        IReadOnlyList<ErrorEntry> errors = tabs.ErrorsOf(tabs.Open[1]).Errors;
        Assert.Equal(65, errors.Count);
        Assert.Equal("early 63", errors[63].Text);
        Assert.Equal("late", errors[64].Text);
    }

    // A mark empties the tables of every open tab and starts them all at the mark: no tab shows anything older than the
    // last mark of the session. A tab that comes later starts at the mark of the session then.
    [Fact]
    public void ResetAll_EmptiesEveryOpenTab()
    {
        int mark = 4;
        (TabList tabs, FakeContext context, FakePage first) = Started(new TabHooks { Mark = () => mark });
        FakePage second = context.Open(Base + "b");
        context.Error(first, "main broke");
        context.Error(second, "popup broke");

        tabs.ResetAll(5);
        mark = 5;
        FakePage third = context.Open(Base + "c");
        context.Error(third, "late popup broke");

        (IReadOnlyList<ErrorEntry> main, int mainMark) = tabs.ErrorsOf(tabs.Open[0]);
        (IReadOnlyList<ErrorEntry> popup, int popupMark) = tabs.ErrorsOf(tabs.Open[1]);
        (IReadOnlyList<ErrorEntry> late, int lateMark) = tabs.ErrorsOf(tabs.Open[2]);
        Assert.Equal((0, 5), (main.Count, mainMark));
        Assert.Equal((0, 5), (popup.Count, popupMark));
        Assert.Equal((1, 5), (late.Count, lateMark));
    }

    // ---- going ----

    // A tab the site closes leaves the list and is said; the current tab stays.
    [Fact]
    public void Gone_ATabTheSiteClosed_LeavesAndIsSaid()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        _ = tabs.TakeNotes();

        second.Close();

        Assert.Equal(["t1"], Ids(tabs));
        TabNote note = Assert.Single(tabs.TakeNotes().Notes);
        Assert.Equal<(int, bool, string?)>((2, false, null), (note.Tab!.Number, note.Opened, note.Why));
        Assert.Equal("t1", tabs.Current!.Id);
    }

    // A crashed tab is said as crashed, and its page is closed.
    [Fact]
    public void Gone_ACrashedTab_IsSaidAsCrashedAndClosed()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        _ = tabs.TakeNotes();

        second.Crash();

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Equal("crashed", Assert.Single(tabs.TakeNotes().Notes).Why);
        Assert.Equal(1, second.Closes);
    }

    // The current tab that goes while others are open leaves no current tab: the commands answer that it closed and
    // name the open ones; nothing reads another tab in its place.
    [Fact]
    public void Gone_TheCurrentTabWithOthersOpen_LeavesNoCurrentTab()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        _ = context.Open(Base + "b");
        _ = context.Open(Base + "c");

        first.Close();

        Assert.Null(tabs.Current);
        Assert.Null(tabs.CurrentPage);
        Assert.Equal("t1", tabs.Lost!.Id);
        Assert.Equal(new Answer("tab t1 closed: open tabs t2 t3, switch with tab <n>", ExitCode.Unavailable), TabCommand.CurrentGone(tabs));
        Assert.Null(tabs.CurrentErrors());
        Assert.False(tabs.AllClosed);
    }

    // The last tab that goes is not said: the restart of the page speaks for it; the owner hears that all are gone.
    [Fact]
    public void Gone_TheLastTab_IsNotSaid_TheOwnerHearsIt()
    {
        int emptied = 0;
        (TabList tabs, _, FakePage first) = Started(new TabHooks { Emptied = () => emptied++ });

        first.Close();

        Assert.Empty(tabs.Open);
        Assert.Empty(tabs.TakeNotes().Notes);
        Assert.Equal(1, emptied);
        Assert.True(tabs.AllClosed);
        Assert.Null(TabCommand.CurrentGone(tabs));
    }

    // A page that was closed before it was wired is gone at once.
    [Fact]
    public void Appeared_APageClosedAlready_IsGoneAtOnce()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage closed = FakePage.Make(Base + "b");
        closed.Close();

        context.Report(closed);

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Equal([true, false], tabs.TakeNotes().Notes.Select(note => note.Opened));
    }

    // ---- the cap ----

    // Past 8 tabs the oldest that is not current is closed, its page too, and the next answer says so with (cap).
    [Fact]
    public void Cap_PastEightTabs_TheOldestNotCurrentIsClosed()
    {
        (TabList tabs, FakeContext context, FakePage first) = Started();
        List<FakePage> pages = [.. Enumerable.Range(2, 10).Select(number => context.Open(Base + "p" + number.ToString(CultureInfo.InvariantCulture)))];

        Assert.Equal(TabList.Cap, tabs.Open.Count);
        Assert.Equal(["t1", "t5", "t6", "t7", "t8", "t9", "t10", "t11"], Ids(tabs));
        Assert.Same(first.Page, tabs.CurrentPage);
        Assert.Equal([1, 1, 1], pages.Take(3).Select(page => page.Closes));
        Assert.All(pages.Skip(3), page => Assert.Equal(0, page.Closes));
        TabNote[] caps = [.. tabs.TakeNotes().Notes.Where(note => !note.Opened)];
        Assert.Equal([(2, "cap"), (3, "cap"), (4, "cap")], caps.Select(note => (note.Tab!.Number, note.Why)));
    }

    // The current tab is never the one the cap closes, wherever it is.
    [Fact]
    public void Cap_TheCurrentTabIsNeverClosed()
    {
        (TabList tabs, FakeContext context, _) = Started();
        _ = context.Open(Base + "b");
        Assert.True(tabs.MakeCurrent(tabs.Open[1]));

        for (int index = 0; index < 8; index++)
        {
            _ = context.Open(Base + "x");
        }

        Assert.Equal(8, tabs.Open.Count);
        Assert.Equal("t2", tabs.Current!.Id);
        Assert.Contains("t2", Ids(tabs), StringComparer.Ordinal);
        Assert.DoesNotContain("t1", Ids(tabs), StringComparer.Ordinal);
    }

    // ---- the window of a page the core makes ----

    // A page the core makes and claims is never a tab of the site; a page the site opens meanwhile is held, and becomes
    // a tab when the making ends.
    [Fact]
    public void Making_TheClaimedPageIsNoTab_AHeldPageBecomesOneAtTheEnd()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage probe = FakePage.Make(Base + "__login/home");

        TabMaking window = tabs.BeginMaking();
        context.Report(probe);
        window.Claim(probe.Page);
        FakePage popup = context.Open(Base + "popup");
        Assert.Equal(["t1"], Ids(tabs));
        window.Dispose();
        window.Dispose();

        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Same(popup.Page, tabs.Open[1].Page);
        context.Report(probe);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal(0, probe.Closes);
    }

    // A held page that closed before the making ended is dropped unsaid.
    [Fact]
    public void Making_AHeldPageThatClosed_IsDroppedUnsaid()
    {
        (TabList tabs, FakeContext context, _) = Started();

        using (tabs.BeginMaking())
        {
            FakePage popup = context.Open(Base + "popup");
            popup.Close();
        }

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Empty(tabs.TakeNotes().Notes);
    }

    // Past 8 pages held while the core makes one, the next are closed at once and counted.
    [Fact]
    public void Making_PastEightHeldPages_TheRestAreClosedAndCounted()
    {
        (TabList tabs, FakeContext context, _) = Started();
        List<FakePage> pages = [];

        using (tabs.BeginMaking())
        {
            for (int index = 0; index < 10; index++)
            {
                pages.Add(context.Open(Base + "p" + index.ToString(CultureInfo.InvariantCulture)));
            }
        }

        // The ninth and tenth are closed at once; the eight held become tabs, and the cap closes the oldest of them.
        Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0, 1, 1], pages.Select(page => page.Closes));
        Assert.Equal(TabList.Cap, tabs.Open.Count);
        (_, _, int refused) = tabs.TakeNotes();
        Assert.Equal(2, refused);
    }

    // The core lets go of a page it made that nobody waits for: no tab, no note, closed.
    [Fact]
    public void Discard_APageOfTheCore_LeavesNoTabAndNoNote()
    {
        (TabList tabs, _, _) = Started();
        FakePage made = FakePage.Make(Base + "new");
        Tab tab = tabs.Adopt(made.Page, current: false);
        Assert.Equal(["t1", "t2"], Ids(tabs));

        tabs.Discard(made.Page);

        Assert.Equal(["t1"], Ids(tabs));
        Assert.Empty(tabs.TakeNotes().Notes);
        Assert.Equal(1, made.Closes);
        Assert.False(tabs.MakeCurrent(tab));
    }

    // A tab the caller said is not said again by the next answer.
    [Fact]
    public void Said_ATabTheCallerSaid_IsNotSaidAgain()
    {
        (TabList tabs, _, _) = Started();
        Tab tab = tabs.Adopt(FakePage.Make(Base + "new").Page, current: false);

        tabs.Said(tab);

        Assert.Empty(tabs.TakeNotes().Notes);
    }

    // A layer that follows pages gets each tab's page once; one that fails on a page the site opened has it dropped
    // and said as unfollowed. On a page the core made, its failure fails the caller and the tab goes unsaid.
    [Fact]
    public void Layer_FollowsEachPageOnce_AFailureDropsThePage()
    {
        ListeningLayer layer = new() { FailOn = Base + "bad" };
        (TabList tabs, FakeContext context, FakePage first) = Started(new TabHooks { Layer = () => layer });

        FakePage good = context.Open(Base + "good");
        FakePage bad = context.Open(Base + "bad");
        FakePage made = FakePage.Make(Base + "bad");
        _ = Assert.Throws<InvalidOperationException>(() => tabs.Adopt(made.Page, current: false));

        Assert.Equal(new object[] { first.Page, good.Page, bad.Page, made.Page }, layer.Pages);
        Assert.Equal(["t1", "t2"], Ids(tabs));
        Assert.Equal((1, 1), (bad.Closes, made.Closes));
        TabNote[] notes = [.. tabs.TakeNotes().Notes];
        Assert.Equal([(2, true, null), (3, true, null), (3, false, "unfollowed")], notes.Select(note => (note.Tab!.Number, note.Opened, note.Why)));
    }

    // ---- the commands of the tabs, on the list ----

    [Fact]
    public async Task Switch_ToAnOpenTab_MakesItCurrentAndNamesItsUrlAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();
        _ = context.Open(Base + "b?token=secret7");

        Answer answer = await TabCommand.SwitchAsync(tabs, tab => tabs.MakeCurrent(tab), 2, _profile, new FrozenClock(), Ct);

        Assert.Equal(new Answer("switched to t2 http://h.example/b", ExitCode.Ok), answer);
        Assert.Equal("t2", tabs.Current!.Id);
    }

    // A tab that came and went is a closed tab (exit 3: the site or the agent closed it), a tab that never came (its wait
    // runs out) a usage failure (exit 2); both name the open tabs.
    [Fact]
    public async Task Switch_ToATabThatIsNotOpen_IsExitTwoNamingTheOpenTabsAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        _ = context.Open(Base + "c");
        second.Close();

        Answer gone = await TabCommand.SwitchAsync(tabs, tab => tabs.MakeCurrent(tab), 2, _profile, new FrozenClock(), Ct);
        Answer never = await TabCommand.SwitchAsync(tabs, tab => tabs.MakeCurrent(tab), 5, _profile, new FrozenClock(), Ct);

        Assert.Equal(new Answer("tab t2 closed: open tabs t1 t3", ExitCode.Unavailable), gone);
        Assert.Equal(new Answer("no tab t5: open tabs t1 t3", ExitCode.Usage), never);
        Assert.Equal("t1", tabs.Current!.Id);
    }

    // A switch to the next tab waits for it: a page the gesture opened that comes during the wait is the tab.
    [Fact(Timeout = 30_000)]
    public async Task Find_TheNextTab_WaitsForItsPageAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();

        Task<Tab?> find = tabs.FindAsync(2, TimeSpan.FromSeconds(2), new StillClock(), TestContext.Current.CancellationToken);
        Assert.False(find.IsCompleted);
        FakePage second = context.Open(Base + "b");
        Tab? tab = await find;

        Assert.Same(second.Page, tab!.Page);
    }

    // A number past the next one is waited for too, and the wait ends without it when its time is up.
    [Fact(Timeout = 30_000)]
    public async Task Find_ATabThatDoesNotCome_IsNullWhenTheWaitIsOverAsync()
    {
        (TabList tabs, _, _) = Started();

        Tab? tab = await tabs.FindAsync(3, TimeSpan.FromSeconds(2), new FrozenClock(), TestContext.Current.CancellationToken);

        Assert.Null(tab);
    }

    // Close: a tab that is not current, the current one, the last one, one that is not open.
    [Fact]
    public async Task Close_AnswersForEachCaseAsync()
    {
        (TabList tabs, FakeContext context, _) = Started();
        FakePage second = context.Open(Base + "b");
        _ = context.Open(Base + "c");
        _ = context.Open(Base + "d");
        _ = tabs.TakeNotes();

        Answer other = await TabCommand.CloseAsync(tabs, 2, Ct);
        Assert.True(tabs.MakeCurrent(tabs.Open[1]));
        Answer current = await TabCommand.CloseAsync(tabs, 3, Ct);
        Answer missing = await TabCommand.CloseAsync(tabs, 9, Ct);
        Answer gone = await TabCommand.CloseAsync(tabs, 2, Ct);
        Answer before = await TabCommand.CloseAsync(tabs, 4, Ct);
        Answer last = await TabCommand.CloseAsync(tabs, 1, Ct);

        Assert.Equal(new Answer("closed tab t2; current t1", ExitCode.Ok), other);
        Assert.Equal(1, second.Closes);
        Assert.Equal(new Answer("closed tab t3; no current tab: open tabs t1 t4, switch with tab <n>", ExitCode.Ok), current);
        Assert.Equal(new Answer("no tab t9: open tabs t1 t4", ExitCode.Usage), missing);
        Assert.Equal(new Answer("tab t2 closed: open tabs t1 t4", ExitCode.Unavailable), gone);
        Assert.Equal(new Answer("closed tab t4; current none", ExitCode.Ok), before);
        Assert.Equal(new Answer("tab t1 is the last tab: stop ends the session", ExitCode.Usage), last);
        Assert.Equal(["t1"], Ids(tabs));
        Assert.Empty(tabs.TakeNotes().Notes);
    }

    // ---- what a replaced browser loses ----

    // The open tabs and the tabs that went unsaid are lost with the browser; the one the new browser reopens is not.
    [Fact]
    public void Lost_TheOpenTabsAndTheUnsaidGoneOnes_ButTheReopenedOne()
    {
        (HostSession _, SessionBrowser browser, FakeContext context, _) = Session();
        _ = context.Open(Base + "b");
        FakePage third = context.Open(Base + "c");
        Assert.Equal(2, BrowserCommand.Lost(browser));

        third.Close();

        Assert.Equal(2, BrowserCommand.Lost(browser));
        _ = browser.Tabs.TakeNotes();
        Assert.Equal(1, BrowserCommand.Lost(browser));
    }

    // Once the browser left its session, the events of its pages do nothing, and what it loses stays as it was.
    [Fact]
    public async Task Detach_TheEventsOfThePagesDoNothing_TheLossStaysAsync()
    {
        (HostSession _, SessionBrowser browser, FakeContext context, FakePage first) = Session();
        FakePage second = context.Open(Base + "b");
        Assert.Equal(1, BrowserCommand.Lost(browser));

        await browser.CloseAsync(Ct);
        context.Error(second, "late");
        first.Close();
        _ = context.Open(Base + "late");

        Assert.Empty(browser.Tabs.Open);
        Assert.Null(browser.Page);
        Assert.Equal(1, BrowserCommand.Lost(browser));
    }

    // ---- the notes at the end of an answer ----

    // A tab the site opened is named once by the next answer, with its URL as a reopen shows it.
    [Fact]
    public async Task Notes_ATabThatCame_IsNamedOnceAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();
        _ = context.Open(Base + "child?n=a#x");

        string first = await NotedAsync(session);
        string second = await NotedAsync(session);

        Assert.Equal("clicked css:#a; opened tab t2 http://h.example/child", first);
        Assert.Equal("clicked css:#a", second);
    }

    // A document that does not load in time is named as loading.
    [Fact]
    public async Task Notes_ADocumentThatDidNotLoad_IsLoadingAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();
        FakePage hang = FakePage.Make(Base + "hang");
        hang.Load = () => Task.FromException(new TimeoutException("no load"));
        context.Report(hang);

        Assert.Equal("clicked css:#a; opened tab t2 http://h.example/hang loading", await NotedAsync(session));
    }

    // The ways a tab goes, each said once, in the order they came, after the tab that came.
    [Fact]
    public async Task Notes_TheWaysATabGoes_AreSaidInOrderAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();
        FakePage second = context.Open(Base + "b");
        FakePage third = context.Open(Base + "c");
        _ = await NotedAsync(session);

        second.Close();
        third.Crash();

        Assert.Equal("p\"x\"; closed tab t2; closed tab t3 (crashed)", await NotedAsync(session, "p\"x\""));
    }

    // Ten pages at once: eight tabs stay, the three oldest are closed with (cap); eight notes are shown and the rest
    // counted.
    [Fact]
    public async Task Notes_TheCap_SaysCapAndCountsTheNotesPastEightAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();
        for (int index = 0; index < 10; index++)
        {
            _ = context.Open(Base + "p" + index.ToString(CultureInfo.InvariantCulture));
        }

        string line = await NotedAsync(session);

        Assert.Equal(
            "clicked css:#a; opened tab t2 http://h.example/p0; opened tab t3 http://h.example/p1; opened tab t4 http://h.example/p2"
            + "; opened tab t5 http://h.example/p3; opened tab t6 http://h.example/p4; opened tab t7 http://h.example/p5"
            + "; opened tab t8 http://h.example/p6; closed tab t2 (cap); +5 more tab notes: tabs",
            line);
    }

    // The pages closed at once while the core made a page are counted.
    [Fact]
    public async Task Notes_PagesClosedWhileTheCoreMadeOne_AreCountedAsync()
    {
        (HostSession session, SessionBrowser browser, FakeContext context, _) = Session();
        using (browser.Tabs.BeginMaking())
        {
            for (int index = 0; index < 9; index++)
            {
                _ = context.Open(Base + "p" + index.ToString(CultureInfo.InvariantCulture));
            }
        }

        string line = await NotedAsync(session);

        Assert.EndsWith("; 1 new tab closed (cap); +1 more tab notes: tabs", line, StringComparison.Ordinal);
    }

    // A wait for the document of a new tab that the token stops loses no note: the next answer still names the tab.
    [Fact]
    public async Task Notes_AStoppedWaitForADocument_LosesNoNoteAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();
        FakePage slow = FakePage.Make(Base + "slow");
        slow.Load = async () => await Task.Delay(Timeout.InfiniteTimeSpan, new StillClock(), CancellationToken.None);
        context.Report(slow);
        using CancellationTokenSource stop = new();
        await stop.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await TabAnswers.WithNotesAsync(session, new Answer("clicked css:#a", ExitCode.Ok), gesture: false, stop.Token));
        slow.Load = () => Task.CompletedTask;

        Assert.Equal("clicked css:#a; opened tab t2 http://h.example/slow", await NotedAsync(session));
    }

    // The tabs a replaced browser lost.
    [Theory]
    [InlineData(1, "; 1 other tab lost")]
    [InlineData(3, "; 3 other tabs lost")]
    [InlineData(0, "")]
    public async Task Notes_TheTabsAReplacedBrowserLost_AreCountedAsync(int lost, string note)
    {
        (HostSession session, SessionBrowser browser, _, _) = Session();

        browser.Tabs.NoteLost(lost);

        Assert.Equal("p\"x\"" + note, await NotedAsync(session, "p\"x\""));
    }

    // A layer that cannot follow a page the site opened: the page is closed and said as unfollowed.
    [Fact]
    public async Task Notes_APageTheLayerCouldNotFollow_IsUnfollowedAsync()
    {
        ListeningLayer layer = new() { FailOn = Base + "bad" };
        (HostSession session, _, FakeContext context, _) = Session(layer);
        FakePage bad = context.Open(Base + "bad");

        Assert.Equal("clicked css:#a; opened tab t2 http://h.example/bad; closed tab t2 (unfollowed)", await NotedAsync(session));
        Assert.Equal(1, bad.Closes);
    }

    // A gesture waits a moment for a page it may open; a page that came already is not waited for.
    [Fact]
    public async Task Notes_AGesture_WaitsAMomentForAPageAsync()
    {
        (HostSession session, _, FakeContext context, _) = Session();

        string nothing = await NotedAsync(session, gesture: true);
        _ = context.Open(Base + "b");
        string opened = await NotedAsync(session, gesture: true);

        Assert.Equal("clicked css:#a", nothing);
        Assert.Equal("clicked css:#a; opened tab t2 http://h.example/b", opened);
    }

    // The browser of the session: its page is the current tab's, and the last tab that went leaves a dead page.
    [Fact]
    public void SessionBrowser_ThePageIsTheCurrentTabs_TheLastTabGoneIsADeadPage()
    {
        (HostSession session, SessionBrowser browser, FakeContext context, FakePage first) = Session();
        FakePage second = context.Open(Base + "b");

        Assert.True(browser.SwitchTo(browser.Tabs.Open[1]));
        Assert.Same(second.Page, browser.Page);
        Assert.Equal(new Uri(Base + "b"), session.LastUrl);
        second.Close();
        Assert.Null(browser.Page);
        Assert.False(browser.IsDead);
        first.Close();

        Assert.True(browser.IsDead);
    }

    // ---- the start of a command ----

    // A command starts on the current tab when it is there and the browser lives.
    [Fact]
    public void Start_TheCurrentTabIsThere_RunsOnIt()
    {
        (_, SessionBrowser browser, _, FakePage first) = Session();

        Answer? answer = TabAnswers.Start(browser, out Tab? start);

        Assert.Null(answer);
        Assert.Same(first.Page, start!.Page);
    }

    // The current tab went while another is open: the command answers that it closed (exit 3) and runs on no tab.
    [Fact]
    public void Start_TheCurrentTabWentWithAnotherOpen_AnswersThatItClosed()
    {
        (_, SessionBrowser browser, FakeContext context, FakePage first) = Session();
        _ = context.Open(Base + "b");
        first.Close();

        Answer? answer = TabAnswers.Start(browser, out Tab? start);

        Assert.Equal(new Answer("tab t1 closed: open tabs t2, switch with tab <n>", ExitCode.Unavailable), answer);
        Assert.Null(start);
        Assert.False(browser.IsDead);
    }

    // No tab is left, or the browser is dead: the command answers that the browser closed (exit 3), runs on no tab, and
    // the page is marked dead so the next command restarts it. No command reads an empty table of no tab.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Start_NoTabLeftOrADeadBrowser_AnswersThatTheBrowserClosed(bool closeTheTab)
    {
        (_, SessionBrowser browser, _, FakePage first) = Session();
        if (closeTheTab)
        {
            first.Close();
        }
        else
        {
            browser.MarkDead();
        }

        Answer? answer = TabAnswers.Start(browser, out Tab? start);

        Assert.Equal(new Answer("browser closed: run the command again", ExitCode.Unavailable), answer);
        Assert.Null(start);
        Assert.True(browser.IsDead);
    }

    // The fake page of an open tab.
    private static FakePage FakePageOf(TabList tabs, int index) => (FakePage)(object)tabs.Open[index].Page;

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

    // A layer that follows pages: it notes each page it is given, and fails on the pages of one URL.
    private sealed class ListeningLayer : ISiteLayer, IPageListener
    {
        private readonly Lock _gate = new();
        private readonly List<object> _pages = [];

        public string? FailOn { get; init; }

        public IReadOnlyList<object> Pages
        {
            get
            {
                lock (_gate)
                {
                    return [.. _pages];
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
            lock (_gate)
            {
                _pages.Add(page);
            }

            if (FailOn is not { } url || !string.Equals(((FakePage)(object)page).Url, url, StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException("the layer could not follow the page");
        }
    }
}
