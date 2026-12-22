using System.Diagnostics;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Act on an action whose menu makes its item only when clicked. TM302000 of the fixture has a toolbar of parents (the
// wrapper names them by parentActionName); before the click nothing of an item is in the document. A click on a parent
// posts to /api/screen/TM302000/open/<parent id>, a click on an item or a shown action to a route of its own; the
// fixture records both. Schedule makes its items at once, Print 800 ms after the click, Reports never.
public sealed class AcuuiDynamicMenuActionTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Routes = "/api/screen/TM302000/";
    private const string Opens = Routes + "open/";

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "TM302000");
        Assert.Equal(0, open.Code);
    }

    // The click answers before its request is done: waits for the path among the requests after the given count.
    private async Task<string[]> PostedAfterAsync(int before, string path)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (_lab.Fixture.RequestedPaths.Skip(before).Contains(path, StringComparer.Ordinal))
            {
                break;
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        return await SettledAfterAsync(before);
    }

    // The posts of the toolbar after the given count, a moment later, for what must not have come.
    private async Task<string[]> SettledAfterAsync(int before)
    {
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        return [.. _lab.Fixture.RequestedPaths.Skip(before).Where(p => p.StartsWith(Routes, StringComparison.Ordinal))];
    }

    // The item does not exist before the click: the parent is clicked, then the item made by it, nothing else; the
    // answer names the menu by the text of its tooltip, once.
    [Theory]
    [InlineData("MainToolbarts__ScheduleAdd_")]
    [InlineData("Add")]
    public async Task Act_AnItemMadeOnOpening_ClicksTheParentAndThenTheItemAsync(string word)
    {
        string s = "dm-made-" + word;
        await OpenAsync(s);
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync(s, "act", word);
        string[] posted = await PostedAfterAsync(before, Routes + "scheduleadd");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked " + word + " (via menu p\"Schedules\")", act.Line);
        Assert.DoesNotContain('\n', act.Line);
        Assert.DoesNotContain('\t', act.Line);
        Assert.DoesNotContain("  ", act.Line, StringComparison.Ordinal);
        Assert.Equal([Opens + "MainToolbarts_Schedule", Routes + "scheduleadd"], posted);
    }

    // Acts again in one session, after the items made by the first act stayed in the hidden menu: each act opens the
    // menu and clicks the item, and the menu keeps its name, without the texts of the items or a second tooltip copy.
    [Theory]
    [InlineData("add", "MainToolbarts__ScheduleAdd_", "scheduleadd", "MainToolbarts__ScheduleAdd_", "scheduleadd", "Schedules", "MainToolbarts_Schedule")]
    [InlineData("view", "MainToolbarts__ScheduleAdd_", "scheduleadd", "MainToolbarts__ScheduleView_", "scheduleview", "Schedules", "MainToolbarts_Schedule")]
    [InlineData("print", "PrintLabel", "printlabel", "PrintLabel", "printlabel", "Print", "MainToolbarts_Print")]
    public async Task Act_AgainInOneSession_KeepsTheNameOfTheMenuAsync(
        string name, string first, string firstRoute, string second, string secondRoute, string menu, string parent)
    {
        string s = "dm-again-" + name;
        await OpenAsync(s);

        foreach ((string word, string route) in new[] { (first, firstRoute), (second, secondRoute) })
        {
            int before = _lab.Fixture.RequestedPaths.Count;

            HostReply act = await _lab.AskAsync(s, "act", word);
            string[] posted = await PostedAfterAsync(before, Routes + route);

            Assert.Equal(0, act.Code);
            Assert.Equal("clicked " + word + " (via menu p\"" + menu + "\")", act.Line);
            Assert.Equal([Opens + parent, Routes + route], posted);
        }
    }

    // The parent has no element of its id, only data-cmd with the actionName of its action; its item comes late, has no id and is found by data-cmd.
    [Fact]
    public async Task Act_AParentFoundByItsCommand_OpensItAndWaitsForTheItemAsync()
    {
        await OpenAsync("dm-command");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("dm-command", "act", "PrintLabel");
        string[] posted = await PostedAfterAsync(before, Routes + "printlabel");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked PrintLabel (via menu p\"Print\")", act.Line);
        Assert.Equal([Opens + "MainToolbarts_Print", Routes + "printlabel"], posted);
    }

    // The click makes no item: not found, the menu named with the whitespace inside its tooltip text collapsed, within the wait
    // of the menu; no item is clicked.
    [Fact]
    public async Task Act_AMenuThatMakesNoItem_IsNotFoundNamingTheMenu_SoonAsync()
    {
        await OpenAsync("dm-empty");
        int before = _lab.Fixture.RequestedPaths.Count;

        Stopwatch watch = Stopwatch.StartNew();
        HostReply act = await _lab.AskAsync("dm-empty", "act", "MainToolbarts__ReportPrint_");
        watch.Stop();
        string[] posted = await SettledAfterAsync(before);

        Assert.Equal(1, act.Code);
        Assert.Equal("not found: MainToolbarts__ReportPrint_ (menu p\"Report Forms\" did not show it)", act.Line);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
        Assert.Equal([Opens + "MainToolbarts_Reports"], posted);
    }

    // A parent that is not in the document, or in it but not shown: the old answer, no menu named, nothing clicked.
    [Theory]
    [InlineData("MainToolbarts__Ghost_")]
    [InlineData("MainToolbarts__Secret_")]
    public async Task Act_AParentThatIsNotShown_KeepsTheOldNotFoundAsync(string word)
    {
        string s = "dm-gone-" + word;
        await OpenAsync(s);
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync(s, "act", word);
        string[] posted = await SettledAfterAsync(before);

        Assert.True(act.Code is 1, act.Line);
        Assert.Equal("not found: " + word, act.Line);
        Assert.Empty(posted);
    }

    // An action with a parent and a shown button of its own: the button is clicked, the parent is not.
    [Fact]
    public async Task Act_AShownCopyOfAMenuItem_IsClicked_TheParentIsNotAsync()
    {
        await OpenAsync("dm-shown");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("dm-shown", "act", "ScheduleList");
        string[] posted = await PostedAfterAsync(before, Routes + "schedulelist");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked ScheduleList", act.Line);
        Assert.Equal([Routes + "schedulelist"], posted);
    }
}
