using Uicheck.Core.Host;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// New tabs and popup windows against the tabs lab of the fixture, in a lab of their own so no popup of these tests can
// reach another class. Every page the context of a session opens is a tab numbered in the order it came; the command
// that caused one ends with "; opened tab t<n> <url>"; tab switches, opens a target in a new tab or closes one; tabs
// lists them; the page commands, net, errors and mark work on the current tab. Each test opens the lab afresh in its
// own session. Without the tabs, none of these answers exists: the host knows no tab or tabs command, a popup is
// never seen, and the commands go on reading the first page.
public sealed class TabFlowTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    // The notes of the three oldest popups the cap closes.
    private static readonly string[] _oldest = ["closed tab t2 (cap)", "closed tab t3 (cap)", "closed tab t4 (cap)"];

    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Main => Origin(_lab) + FixtureServer.TabsPath;

    private string Child => Origin(_lab) + FixtureServer.TabsChildPath;

    private async Task<HostReply> AskAsync(string session, params string[] command)
    {
        HostReply reply = await TabKit.AskAsync(_lab, session, command);
        return reply;
    }

    // A text that ends in the note of a new tab, without the " loading" the note ends with when the document of the tab
    // did not load in the wait of the answer, which depends on the load of the machine.
    private static string Loaded(string text) => text.EndsWith(" loading", StringComparison.Ordinal) ? text[..^" loading".Length] : text;

    // The session on a fresh tabs lab: one tab, the main page.
    private async Task OpenAsync(string session)
    {
        HostReply open = await AskAsync(session, "open", FixtureServer.TabsPath);
        Assert.True(open.Code is 0, open.Line);
        Assert.Equal("p\"main\"", (await AskAsync(session, "get", "css:#who")).Line);
    }

    // The text of an element of the current tab, as get answers it, without the notes.
    private async Task<string> ReadAsync(string session, string id)
    {
        HostReply reply = await AskAsync(session, "get", "css:#" + id);
        Assert.True(reply.Code is 0, reply.Line);
        return Own(reply.Line);
    }

    // A gesture that opens a tab, then the list until it holds the number of tabs given: every note on the way.
    private async Task<List<string>> OpenedAsync(string session, string button, int tabs)
    {
        HostReply act = await AskAsync(session, "act", "css:#" + button);
        Assert.True(act.Code is 0, act.Line);
        Assert.Equal("clicked css:#" + button, Own(act.Line));
        (_, List<string> notes) = await TabsUntilAsync(_lab, session, tabs.ToString(System.Globalization.CultureInfo.InvariantCulture) + " tabs,");
        return [.. Notes(act.Line), .. notes];
    }

    // The act that opened a tab ends with the note of the new tab, its URL as a reopen shows it (the query dropped), and
    // the list names both tabs with the first one current. The note is read without its " loading".
    [Fact]
    public async Task Act_ThatOpensATab_EndsWithItsNote_AndTabsListsBothAsync()
    {
        const string s = "tabs-act";
        await OpenAsync(s);

        HostReply act = await AskAsync(s, "act", "css:#open");
        HostReply tabs = await AskAsync(s, "tabs");

        Assert.Equal(("clicked css:#open; opened tab t2 " + Child, 0), (Loaded(act.Line), act.Code));
        Assert.Equal(("2 tabs, current t1: t1 " + Main + "; t2 " + Child, 0), (tabs.Line, tabs.Code));
    }

    // A link with target _blank opens a tab, with rel noopener and without; the note is read without its " loading".
    [Theory]
    [InlineData("link-blank")]
    [InlineData("link-noopener")]
    public async Task Link_WithTargetBlank_OpensATabAsync(string link)
    {
        string s = "tabs-" + link;
        await OpenAsync(s);

        List<string> notes = await OpenedAsync(s, link, 2);

        Assert.Equal(["opened tab t2 " + Child], notes.Select(note => Loaded(note)), StringComparer.Ordinal);
        Assert.Equal("switched to t2 " + Child, Own((await AskAsync(s, "tab", "t2")).Line));
        Assert.Equal("p\"child " + link[5..] + "\"", await ReadAsync(s, "who"));
    }

    // After a switch the page commands read the other tab; the first tab is read again after switching back, as it
    // was left. "tab 2" names the same tab as "tab t2".
    [Fact]
    public async Task Switch_ThenGet_ReadsTheOtherTab_AndTheOldTabAgainAfterSwitchingBackAsync()
    {
        const string s = "tabs-switch";
        await OpenAsync(s);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#bump")).Code);
        _ = await OpenedAsync(s, "open", 2);

        HostReply toChild = await AskAsync(s, "tab", "2");
        string child = await ReadAsync(s, "who");
        HostReply toMain = await AskAsync(s, "tab", "t1");
        string main = await ReadAsync(s, "who");

        Assert.Equal(("switched to t2 " + Child, 0), (Own(toChild.Line), toChild.Code));
        Assert.Equal("p\"child open\"", child);
        Assert.Equal(("switched to t1 " + Main, 0), (Own(toMain.Line), toMain.Code));
        Assert.Equal("p\"main\"", main);
        Assert.Equal("p\"1\"", await ReadAsync(s, "count"));
        Assert.Equal("2 tabs, current t1: t1 " + Main + "; t2 " + Child, Own((await AskAsync(s, "tabs")).Line));
    }

    // A window of a name is reused: the second click opens no new tab. Whether the popup's document loaded within the
    // wait of the answer depends on the load of the machine, so the note is read without its " loading".
    [Fact]
    public async Task NamedPopup_ClickedTwice_IsOneTabAsync()
    {
        const string s = "tabs-named";
        await OpenAsync(s);

        List<string> first = await OpenedAsync(s, "named", 2);
        HostReply again = await AskAsync(s, "act", "css:#named");
        HostReply tabs = await AskAsync(s, "tabs");

        Assert.Equal(["opened tab t2 " + Child], first.Select(note => Loaded(note)), StringComparer.Ordinal);
        Assert.Equal(("clicked css:#named", 0), (again.Line, again.Code));
        Assert.StartsWith("2 tabs, current t1: ", tabs.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("t3", tabs.Line, StringComparison.Ordinal);
    }

    // window.open('') opens a blank tab; the note is read without its " loading".
    [Fact]
    public async Task EmptyOpen_IsABlankTabAsync()
    {
        const string s = "tabs-empty";
        await OpenAsync(s);

        List<string> notes = await OpenedAsync(s, "empty", 2);

        Assert.Equal(["opened tab t2 about:blank"], notes.Select(note => Loaded(note)), StringComparer.Ordinal);
    }

    // The usage lines, exit 2, before the browser too; a tab that never came, the last tab, and a close of no tab.
    [Theory]
    [InlineData("", "tab takes t<n>, new <target> or close t<n>")]
    [InlineData("t0", "tab takes t<n>, new <target> or close t<n>")]
    [InlineData("close", "tab takes t<n>, new <target> or close t<n>")]
    [InlineData("new", "tab takes t<n>, new <target> or close t<n>")]
    [InlineData("t2|t3", "tab takes t<n>, new <target> or close t<n>")]
    public async Task Tab_BadWords_AreUsageBeforeThePageAsync(string words, string line)
    {
        string[] args = words.Length is 0 ? [] : words.Split('|');

        HostReply reply = await AskAsync("tabs-usage-nopage", ["tab", .. args]);

        Assert.Equal((line, 2), (reply.Line, reply.Code));
    }

    [Fact]
    public async Task Tab_ATabThatIsNotThere_TheLastTab_AndTabsWithWords_AreExitTwoAsync()
    {
        const string s = "tabs-usage";
        await OpenAsync(s);

        HostReply never = await AskAsync(s, "tab", "t5");
        HostReply last = await AskAsync(s, "tab", "close", "t1");
        HostReply none = await AskAsync(s, "tab", "close", "t9");
        HostReply words = await AskAsync(s, "tabs", "x");

        Assert.Equal(("no tab t5: open tabs t1", 2), (never.Line, never.Code));
        Assert.Equal(("tab t1 is the last tab: stop ends the session", 2), (last.Line, last.Code));
        Assert.Equal(("no tab t9: open tabs t1", 2), (none.Line, none.Code));
        Assert.Equal(("tabs takes no arguments", 2), (words.Line, words.Code));
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // A tab that is not current closes and the current tab stays; a switch to it then answers that it closed, exit 3.
    [Fact]
    public async Task Close_ATabThatIsNotCurrent_KeepsTheCurrentTabAsync()
    {
        const string s = "tabs-close-other";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "open", 2);

        HostReply close = await AskAsync(s, "tab", "close", "t2");
        HostReply back = await AskAsync(s, "tab", "t2");

        Assert.Equal(("closed tab t2; current t1", 0), (close.Line, close.Code));
        Assert.Equal(("tab t2 closed: open tabs t1", 3), (back.Line, back.Code));
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // The agent closes the current tab with another open: no current tab; the next page command answers that the tab
    // closed (exit 3) and reads nothing; a switch recovers.
    [Fact]
    public async Task Close_TheCurrentTab_LeavesNoCurrentTabUntilASwitchAsync()
    {
        const string s = "tabs-close-current";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "open", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);

        HostReply close = await AskAsync(s, "tab", "close", "t2");
        HostReply get = await AskAsync(s, "get", "css:#who");
        HostReply tabs = await AskAsync(s, "tabs");
        HostReply back = await AskAsync(s, "tab", "t1");

        Assert.Equal(("closed tab t2; no current tab: open tabs t1, switch with tab <n>", 0), (close.Line, close.Code));
        Assert.Equal(("tab t2 closed: open tabs t1, switch with tab <n>", 3), (get.Line, get.Code));
        Assert.Equal("1 tab, current none: t1 " + Main, tabs.Line);
        Assert.Equal(("switched to t1 " + Main, 0), (back.Line, back.Code));
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // The page closes the current tab itself with another open: the act says what it did, the next read answers that
    // the tab closed (exit 3) and reads nothing, a mark gives no mark, and a switch recovers.
    [Fact]
    public async Task TheSiteClosesTheCurrentTab_TheNextCommandsAnswerThatItClosedAsync()
    {
        const string s = "tabs-site-close";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "open", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal("mark 1", (await AskAsync(s, "mark")).Line);

        HostReply act = await AskAsync(s, "act", "css:#close-me");
        (_, List<string> notes) = await TabsUntilAsync(_lab, s, "1 tab,");
        HostReply get = await AskAsync(s, "get", "css:#who");
        HostReply mark = await AskAsync(s, "mark");
        HostReply back = await AskAsync(s, "tab", "t1");
        HostReply markAgain = await AskAsync(s, "mark");

        // The click may finish before the window goes, or the window may go under it: either way the act runs nothing
        // in another tab, and the closed tab is said once.
        Assert.Contains(
            (Own(act.Line), act.Code),
            new[] { ("clicked css:#close-me", 0), ("tab t2 closed: open tabs t1, switch with tab <n>", 3) });
        Assert.Equal(["closed tab t2"], [.. Notes(act.Line), .. notes]);
        Assert.Equal(("tab t2 closed: open tabs t1, switch with tab <n>", 3), (get.Line, get.Code));
        Assert.Equal(("tab t2 closed: open tabs t1, switch with tab <n>", 3), (mark.Line, mark.Code));
        Assert.Equal(0, back.Code);
        Assert.Equal("mark 2", markAgain.Line);
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // A popup that closes itself once it loaded: said once as opened and once as closed, and gone from the list.
    [Fact]
    public async Task APopupThatClosesItself_IsSaidOpenedAndClosedOnceAsync()
    {
        const string s = "tabs-self-closing";
        await OpenAsync(s);

        HostReply act = await AskAsync(s, "act", "css:#self-closing");
        List<string> all = [.. Notes(act.Line)];

        // The list is one tab before the popup came and after it went: it is read until the popup was said gone.
        for (int round = 0; round < 50 && !all.Contains("closed tab t2", StringComparer.Ordinal); round++)
        {
            (_, List<string> notes) = await TabsUntilAsync(_lab, s, "1 tab,");
            all.AddRange(notes);
        }

        HostReply tabs = await AskAsync(s, "tabs");
        all.AddRange(Notes(tabs.Line));

        Assert.Equal(0, act.Code);
        Assert.Equal("1 tab, current t1: t1 " + Main, Own(tabs.Line));
        _ = Assert.Single(all, note => note.StartsWith("opened tab t2 ", StringComparison.Ordinal));
        _ = Assert.Single(all, note => note is "closed tab t2");
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // net, errors and mark work on the current tab: the main page's request is not the popup's, the popup's console
    // error is not the main page's; net --all-tabs reads both, each named by its tab.
    [Fact]
    public async Task NetAndErrors_ArePerTab_AndAllTabsReadsAcrossAsync()
    {
        const string s = "tabs-per-tab";
        await OpenAsync(s);
        Assert.Equal("mark 1", (await AskAsync(s, "mark")).Line);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#ping")).Code);
        _ = await OpenedAsync(s, "noisy", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));

        HostReply popupNet = await AskAsync(s, "net", "*__tabs/ping*");
        HostReply popupErrors = await AskAsync(s, "errors");
        HostReply all = await AskAsync(s, "net", "--all-tabs", "*__tabs/ping*");
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        HostReply mainNet = await AskAsync(s, "net", "*__tabs/ping*");
        HostReply mainErrors = await AskAsync(s, "errors");

        Assert.StartsWith("1 match: GET /__tabs/ping 200 ", popupNet.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("0 console", popupErrors.Line, StringComparison.Ordinal);
        Assert.Contains(FixtureServer.TabsNoisyLateError, popupErrors.Line, StringComparison.Ordinal);
        Assert.StartsWith("2 matches: t1 GET /__tabs/ping 200 ", all.Line, StringComparison.Ordinal);
        Assert.Contains("; t2 GET /__tabs/ping 200 ", all.Line, StringComparison.Ordinal);
        Assert.StartsWith("1 match: GET /__tabs/ping 200 ", mainNet.Line, StringComparison.Ordinal);
        Assert.Equal("0 console, 0 page errors since mark 1", mainErrors.Line);
    }

    // Every tab has its own errors, from its start: the error a popup logs as soon as its first script runs is the
    // popup's too. Fails while a page the site opens is wired only after its first document ran.
    [Fact]
    public async Task Errors_OfAPopup_HoldTheErrorOfItsFirstScriptAsync()
    {
        const string s = "tabs-first-error";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "noisy", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));

        HostReply errors = await AskAsync(s, "errors");

        Assert.Contains(FixtureServer.TabsNoisyError + "\"", errors.Line, StringComparison.Ordinal);
        Assert.Contains(FixtureServer.TabsNoisyLateError, errors.Line, StringComparison.Ordinal);
    }

    // The first requests of a popup (its document, and the fetch its inline script makes while the document loads) are
    // in its table every time: a popup is reported only once its first document committed, so a table wired at that
    // moment would miss them now and then. Five popups in a row make a late wiring visible.
    [Fact]
    public async Task Net_OfAPopup_HoldsItsFirstRequestsEveryTimeAsync()
    {
        const string s = "tabs-early-net";
        await OpenAsync(s);

        for (int round = 0; round < 5; round++)
        {
            _ = await OpenedAsync(s, "noisy", 2);
            string tab = "t" + (round + 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(0, (await AskAsync(s, "tab", tab)).Code);
            Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));

            HostReply document = await AskAsync(s, "net", "*__tabs/noisy*");
            HostReply fetch = await AskAsync(s, "net", "*__tabs/ping*");

            Assert.True(Own(fetch.Line).StartsWith("1 match: GET /__tabs/ping 200 ", StringComparison.Ordinal), tab + " fetch: " + fetch.Line);
            Assert.True(Own(document.Line).StartsWith("1 match: GET /__tabs/noisy 200 ", StringComparison.Ordinal), tab + " document: " + document.Line);
            Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
            Assert.Equal(0, (await AskAsync(s, "tab", "close", tab)).Code);
        }
    }

    // After a mark, a new popup's requests show and the earlier popup's do not.
    [Fact]
    public async Task Mark_ANewPopupsRequestsShow_TheEarlierPopupsDoNotAsync()
    {
        const string s = "tabs-mark-popups";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "noisy", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);

        Assert.Equal("mark 1", (await AskAsync(s, "mark")).Line);
        _ = await OpenedAsync(s, "noisy", 3);
        Assert.Equal(0, (await AskAsync(s, "tab", "t3")).Code);
        Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));
        HostReply fresh = await AskAsync(s, "net", "*__tabs/ping*");
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        HostReply earlier = await AskAsync(s, "net", "*__tabs/ping*");

        Assert.StartsWith("1 match: GET /__tabs/ping 200 ", Own(fresh.Line), StringComparison.Ordinal);
        Assert.Equal("0 matches", Own(earlier.Line));
    }

    // The requests of a dedicated worker go to the tab of the page that started it.
    [Fact]
    public async Task Net_TheRequestOfADedicatedWorker_IsInItsPagesTableAsync()
    {
        const string s = "tabs-worker";
        Assert.Equal(0, (await AskAsync(s, "open", FixtureServer.TabsWorkerPath)).Code);
        long start = TimeProvider.System.GetTimestamp();
        string worked;
        while (true)
        {
            worked = Own((await AskAsync(s, "get", "css:#worked")).Line);
            if (worked is "p\"yes\"" || TimeProvider.System.GetElapsedTime(start) > SettleBound)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        HostReply net = await AskAsync(s, "net", "*__tabs/ping*");

        Assert.Equal("p\"yes\"", worked);
        Assert.StartsWith("1 match: GET /__tabs/ping 200 ", Own(net.Line), StringComparison.Ordinal);
    }

    // A mark empties the tables of every open tab: a tab switched to after the mark shows nothing from before it. Fails
    // when a mark reset only the current tab: t1 would still show its request and t2 its console error.
    [Fact]
    public async Task Mark_EmptiesEveryOpenTab_ASwitchAfterItShowsNothingOlderAsync()
    {
        const string s = "tabs-mark-all";
        await OpenAsync(s);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#ping")).Code);
        _ = await OpenedAsync(s, "noisy", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal("p\"yes\"", Own((await AskAsync(s, "get", "css:#pinged")).Line));
        Assert.Contains(FixtureServer.TabsNoisyLateError, (await AskAsync(s, "errors")).Line, StringComparison.Ordinal);
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        Assert.StartsWith("1 match", (await AskAsync(s, "net", "*__tabs/ping*")).Line, StringComparison.Ordinal);

        HostReply mark = await AskAsync(s, "mark");
        HostReply mainNet = await AskAsync(s, "net", "*__tabs/ping*");
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        HostReply popupNet = await AskAsync(s, "net", "*__tabs/ping*");
        HostReply popupErrors = await AskAsync(s, "errors");
        HostReply all = await AskAsync(s, "net", "--all-tabs", "*__tabs/ping*");

        Assert.Equal("mark 1", mark.Line);
        Assert.Equal("0 matches", mainNet.Line);
        Assert.Equal("0 matches", popupNet.Line);
        Assert.Equal("0 console, 0 page errors since mark 1", popupErrors.Line);
        Assert.Equal("0 matches", all.Line);
    }

    // Ten popups at once: no more than 8 tabs are tracked, the oldest that are not current are closed with (cap), and
    // every note is either shown or counted.
    [Fact]
    public async Task TenPopups_AtMostEightTabs_TheOldestClosedWithCapAsync()
    {
        const string s = "tabs-cap";
        await OpenAsync(s);

        HostReply act = await AskAsync(s, "act", "css:#ten");
        List<string> notes = [.. Notes(act.Line)];
        long start = TimeProvider.System.GetTimestamp();
        HostReply last;
        while (true)
        {
            last = await AskAsync(s, "tab", "t11");
            notes.AddRange(Notes(last.Line));
            if (last.Code is 0)
            {
                break;
            }

            Assert.True(TimeProvider.System.GetElapsedTime(start) < SettleBound, last.Line);
        }

        HostReply back = await AskAsync(s, "tab", "t1");
        notes.AddRange(Notes(back.Line));
        HostReply tabs = await AskAsync(s, "tabs");
        notes.AddRange(Notes(tabs.Line));
        HostReply oldest = await AskAsync(s, "tab", "t2");
        notes.AddRange(Notes(oldest.Line));
        HostReply kept = await AskAsync(s, "tab", "t5");
        notes.AddRange(Notes(kept.Line));

        Assert.Equal(0, act.Code);
        Assert.StartsWith("8 tabs, current t1: t1 " + Main + "; t5 ", tabs.Line, StringComparison.Ordinal);
        Assert.Equal(("tab t2 closed: open tabs t1 t5 t6 t7 t8 t9 t10 t11", 3), (Own(oldest.Line), oldest.Code));
        Assert.Equal(0, kept.Code);
        string[] caps = [.. notes.Where(note => note.EndsWith(" (cap)", StringComparison.Ordinal))];
        Assert.NotEmpty(caps);
        Assert.All(caps, note => Assert.Contains(note, _oldest, StringComparer.Ordinal));
        int counted = notes.Where(note => note.StartsWith('+')).Sum(note => int.Parse(note[1..note.IndexOf(' ', StringComparison.Ordinal)], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(13, notes.Count(note => !note.StartsWith('+')) + counted);
    }

    // A popup whose document never loads is named as loading, and the command returns in seconds.
    [Fact]
    public async Task APopupThatNeverLoads_IsNamedLoading_AndTheCommandReturnsAsync()
    {
        const string s = "tabs-hang";
        await OpenAsync(s);
        long start = TimeProvider.System.GetTimestamp();

        HostReply act = await AskAsync(s, "act", "css:#hang");
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        (_, List<string> notes) = await TabsUntilAsync(_lab, s, "2 tabs,");
        List<string> all = [.. Notes(act.Line), .. notes];

        Assert.Equal(0, act.Code);
        Assert.True(took < TimeSpan.FromSeconds(20), took.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string opened = Assert.Single(all);
        Assert.StartsWith("opened tab t2 ", opened, StringComparison.Ordinal);
        Assert.EndsWith(" loading", opened, StringComparison.Ordinal);
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // Two tabs of the same screen: tab new opens the target in a new tab, current from then on; each tab keeps its own
    // page state.
    [Fact]
    public async Task TabNew_Twice_GivesTwoTabsOfTheSameScreenAsync()
    {
        const string s = "tabs-new";
        await OpenAsync(s);

        HostReply second = await AskAsync(s, "tab", "new", FixtureServer.TabsPath);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#bump")).Code);
        HostReply third = await AskAsync(s, "tab", "new", FixtureServer.TabsPath);
        HostReply tabs = await AskAsync(s, "tabs");
        string thirdCount = await ReadAsync(s, "count");
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        string secondCount = await ReadAsync(s, "count");

        Assert.Equal(0, second.Code);
        Assert.StartsWith("new tab t2: ", second.Line, StringComparison.Ordinal);
        Assert.Empty(Notes(second.Line));
        Assert.Equal(0, third.Code);
        Assert.StartsWith("new tab t3: ", third.Line, StringComparison.Ordinal);
        Assert.Equal("3 tabs, current t3: t1 " + Main + "; t2 " + Main + "; t3 " + Main, tabs.Line);
        Assert.Equal(("p\"0\"", "p\"1\""), (thirdCount, secondCount));
    }

    // A new tab whose open fails goes: the current tab stays, the answer says the open failed with its exit, and no tab
    // is left behind. Fails when the failed open kept its tab (current or not).
    [Fact]
    public async Task TabNew_WhoseOpenFails_LeavesNoTabAndKeepsTheCurrentAsync()
    {
        const string s = "tabs-new-failed";
        await OpenAsync(s);

        HostReply failed = await AskAsync(s, "tab", "new", "/__drop");
        HostReply tabs = await AskAsync(s, "tabs");

        Assert.NotEqual(0, failed.Code);
        Assert.StartsWith("new tab failed: ", failed.Line, StringComparison.Ordinal);
        Assert.EndsWith("; current t1", failed.Line, StringComparison.Ordinal);
        Assert.Equal("1 tab, current t1: t1 " + Main, tabs.Line);
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // A page that replaces itself in place is no new tab: the one tab follows it.
    [Fact]
    public async Task APageThatReplacesItself_IsNoNewTabAsync()
    {
        const string s = "tabs-replace";
        HostReply open = await AskAsync(s, "open", FixtureServer.TabsRedirectPath);
        Assert.True(open.Code is 0, open.Line);
        (HostReply tabs, List<string> notes) = await TabsUntilAsync(_lab, s, "1 tab, current t1: t1 " + Child);

        Assert.Equal("1 tab, current t1: t1 " + Child, tabs.Line);
        Assert.Empty(notes);
        Assert.Empty(Notes(open.Line));
        Assert.Equal("p\"child replaced\"", await ReadAsync(s, "who"));
    }

    // A read whose tab closes while it waits: the answer is the closed tab's (exit 3), or the true row of the request
    // when its failure came before the close; never "0 matches" and never another row. Fails when a read whose tab
    // went answered from an empty or stale table.
    [Fact]
    public async Task Net_WhoseTabClosesWhileItWaits_AnswersThatTheTabClosedAsync()
    {
        const string s = "tabs-net-closing";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "slow", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal(0, (await AskAsync(s, "act", "css:#go")).Code);

        HostReply net = await AskAsync(s, "net", "*__hold*");

        Assert.Contains((Own(net.Line), net.Code), ClosingTabAnswers("tab t2 closed: open tabs t1, switch with tab <n>"));
        Assert.Equal(0, (await AskAsync(s, "tab", "t1")).Code);
        Assert.Equal("p\"main\"", await ReadAsync(s, "who"));
    }

    // The same with the closing tab alone: the answer is the closed browser's (exit 3), or the true failed row.
    [Fact]
    public async Task Net_WhoseOnlyTabClosesWhileItWaits_AnswersThatTheBrowserClosedAsync()
    {
        const string s = "tabs-net-closing-alone";
        await OpenAsync(s);
        _ = await OpenedAsync(s, "slow", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal(("closed tab t1; current t2", 0), Tuple(await AskAsync(s, "tab", "close", "t1")));
        Assert.Equal(0, (await AskAsync(s, "act", "css:#go")).Code);

        HostReply net = await AskAsync(s, "net", "*__hold*");

        Assert.Contains((Own(net.Line), net.Code), ClosingTabAnswers("browser closed: run the command again"));
    }

    // A plan whose net step waits on the request of a tab that closes: whichever true answer comes, the step never
    // passes on "count": 0.
    [Fact]
    public async Task Plan_ANetOfATabThatClosesWhileItWaits_DoesNotPassAsync()
    {
        string steps = string.Join(
            ',',
            "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"" + FixtureServer.TabsPath + "\"}",
            "{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"css:#slow\"}",
            "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"t2\",\"expect\":{\"within_s\":10}}",
            "{\"id\":\"s4\",\"cmd\":\"act\",\"addr\":\"css:#go\"}",
            "{\"id\":\"s5\",\"cmd\":\"net\",\"glob\":\"*__hold*\",\"expect\":{\"count\":0}}");

        PlanRunResult result = await LabPlan.RunAsync(_lab, "tabs-plan-net", steps, Ct).WaitAsync(5 * CommandBound, TimeProvider.System, Ct);

        StepRecord net = Assert.Single(result.Records, record => record.Step.Id is "s5");
        Assert.NotEqual(StepStatus.Pass, net.Status);
        string[] passed = [.. result.Records.Where(record => record.Status is StepStatus.Pass).Select(record => record.Step.Id)];
        Assert.Equal(["s1", "s2", "s3", "s4"], passed);
    }

    // A plan switches tabs: the switch is a read that may wait for the tab, and the reads after it read that tab.
    [Fact]
    public async Task Plan_WithATabSwitch_ReadsTheTabItSwitchedToAsync()
    {
        string steps = string.Join(
            ',',
            "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"" + FixtureServer.TabsPath + "\"}",
            "{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"css:#open\"}",
            "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"t2\",\"expect\":{\"within_s\":10}}",
            "{\"id\":\"s4\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"child open\"}}",
            "{\"id\":\"s5\",\"cmd\":\"tab\",\"value\":\"t1\"}",
            "{\"id\":\"s6\",\"cmd\":\"get\",\"addr\":\"css:#who\",\"expect\":{\"value\":\"main\"}}",
            "{\"id\":\"s7\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"" + FixtureServer.TabsPath + "\"}",
            "{\"id\":\"s8\",\"cmd\":\"get\",\"addr\":\"css:#count\",\"expect\":{\"value\":\"0\"}}");

        PlanRunResult result = await LabPlan.RunAsync(_lab, "tabs-plan", steps, Ct).WaitAsync(5 * CommandBound, TimeProvider.System, Ct);

        Assert.All(result.Records, record => Assert.True(record.Status is StepStatus.Pass, record.Step.Id + " " + record.Why + " " + record.Answer));
        Assert.Equal(8, result.Records.Count);
        StepRecord[] tabs = [.. result.Records.Where(record => record.Step.Command is "tab")];
        Assert.Equal([(true, false), (true, false), (false, true)], tabs.Select(record => (record.Step.IsRead, record.Step.IsWrite)));
        Assert.True(tabs[2].WriteRan);
    }

    // The journal keeps the tab commands as the agent typed them.
    [Fact]
    public async Task Journal_RecordsTheTabCommandsAsync()
    {
        string s = "tabs-journal-" + Guid.NewGuid().ToString("N")[..8];
        await OpenAsync(s);
        _ = await OpenedAsync(s, "open", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal(0, (await AskAsync(s, "tab", "new", FixtureServer.TabsPath)).Code);
        Assert.Equal(0, (await AskAsync(s, "tab", "close", "t3")).Code);

        List<string[]> tab = await JournalAsync(_lab, s, "tab");
        List<string[]> tabs = await JournalAsync(_lab, s, "tabs");

        Assert.Equal(3, tab.Count);
        Assert.Equal(["t2"], tab[0]);
        Assert.Equal(["new", FixtureServer.TabsPath], tab[1]);
        Assert.Equal(["close", "t3"], tab[2]);
        Assert.NotEmpty(tabs);
        Assert.All(tabs, args => Assert.Empty(args));
    }

    // The answers a net on a closing tab may give: the closed answer, or the true row of its failed request.
    private static (string Line, int Code)[] ClosingTabAnswers(string closed) => [(closed, 3), ("1 match: GET /__hold failed", 0)];

    // The only tab closes from the page: the first read after it answers that the browser closed (exit 3) or restarts
    // the page and reads the fresh one; never an empty result of no tab. Fails when a read ran on no tab and answered
    // "0 matches" or "0 console, 0 page errors".
    [Theory]
    [InlineData("net", "*__tabs/ping*")]
    [InlineData("errors", null)]
    public async Task ARead_AfterTheOnlyTabClosed_NeverAnswersFromNoTabAsync(string command, string? glob)
    {
        string s = "tabs-gone-" + command;
        await OpenAsync(s);
        _ = await OpenedAsync(s, "open", 2);
        Assert.Equal(0, (await AskAsync(s, "tab", "t2")).Code);
        Assert.Equal(("closed tab t1; current t2", 0), Tuple(await AskAsync(s, "tab", "close", "t1")));
        _ = await AskAsync(s, "act", "css:#close-me");

        HostReply read = glob is null ? await AskAsync(s, command) : await AskAsync(s, command, glob);

        bool closed = read is { Line: "browser closed: run the command again", Code: 3 };
        bool restarted = read.Code is 0 && read.Line.StartsWith("page restarted: reopened ", StringComparison.Ordinal);
        Assert.True(closed || restarted, read.Line);
    }

    private static (string Line, int Code) Tuple(HostReply reply) => (reply.Line, reply.Code);
}
