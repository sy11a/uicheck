using System.Diagnostics;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Act on an action whose toolbar item sits in a closed menu. TM301000 of the fixture has a toolbar of list items; a
// menu item holds a button with an aria-label (an icon, no data-cmd) and a hidden div of [data-cmd] items. A click on
// the button of a menu posts to /api/screen/TM301000/open/<menu id>, a click on an item or an action to a route of its
// own; the fixture records both. Schedule opens at once, Print 800 ms after the click, Export is a menu under the body
// that its button names with aria-controls, Reports never opens, and the item ArchiveDoc has no button at all.
// ScheduleView sits in the Schedule menu and has a shown button of its own as well.
public sealed class AcuuiMenuActionTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Routes = "/api/screen/TM301000/";
    private const string Opens = Routes + "open/";

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", "TM301000");
        Assert.Equal(0, open.Code);
    }

    // The click answers before its request is done: waits for the path among the requests after the given count.
    private async Task<string[]> PostedAfterAsync(int before, string path)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            string[] after = [.. _lab.Fixture.RequestedPaths.Skip(before)];
            if (after.Contains(path, StringComparer.Ordinal))
            {
                return after;
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        return [.. _lab.Fixture.RequestedPaths.Skip(before)];
    }

    // The posts of the toolbar after the given count, a moment after the answer, for what must not have come.
    private async Task<string[]> SettledAfterAsync(int before)
    {
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        return [.. _lab.Fixture.RequestedPaths.Skip(before).Where(p => p.StartsWith(Routes, StringComparison.Ordinal))];
    }

    // The item of a closed menu, by its action name or by its id: the button of the menu is clicked, then the item,
    // and the answer names the menu.
    [Theory]
    [InlineData("ScheduleAdd")]
    [InlineData("scheduleadd")]
    [InlineData("MainToolbarts_ScheduleAdd")]
    public async Task Act_AnItemOfAClosedMenu_OpensTheMenuAndClicksTheItemAsync(string word)
    {
        string s = "mn-closed-" + word;
        await OpenAsync(s);
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync(s, "act", word);
        string[] posted = await PostedAfterAsync(before, Routes + "scheduleadd");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked " + word + " (via menu p\"Schedule\")", act.Line);
        int open = Array.IndexOf(posted, Opens + "menuSchedule");
        int item = Array.IndexOf(posted, Routes + "scheduleadd");
        Assert.True(open >= 0, string.Join(' ', posted));
        Assert.True(item > open, string.Join(' ', posted));
        Assert.DoesNotContain(Routes + "scheduleview", posted, StringComparer.Ordinal);
    }

    // A menu that shows its item a moment after the click: the item is waited for.
    [Fact]
    public async Task Act_AnItemOfAMenuThatOpensLate_IsWaitedForAndClickedAsync()
    {
        await OpenAsync("mn-late");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("mn-late", "act", "PrintLabel");
        string[] posted = await PostedAfterAsync(before, Routes + "printlabel");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked PrintLabel (via menu p\"Print\")", act.Line);
        Assert.Contains(Opens + "menuPrint", posted, StringComparer.Ordinal);
        Assert.Contains(Routes + "printlabel", posted, StringComparer.Ordinal);
    }

    // A menu under the body, apart from its button: the button names it with aria-controls.
    [Fact]
    public async Task Act_AnItemOfAMenuUnderTheBody_OpensItByTheButtonThatControlsItAsync()
    {
        await OpenAsync("mn-portal");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("mn-portal", "act", "ExportCsv");
        string[] posted = await PostedAfterAsync(before, Routes + "exportcsv");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked ExportCsv (via menu p\"Export\")", act.Line);
        Assert.Contains(Opens + "menuExport", posted, StringComparer.Ordinal);
        Assert.Contains(Routes + "exportcsv", posted, StringComparer.Ordinal);
    }

    // The button is clicked and the menu stays closed: not found, the menu named, within the wait of the menu and far
    // inside the timeout of the command; the item is never clicked.
    [Fact]
    public async Task Act_AMenuThatDoesNotOpen_IsNotFoundNamingTheMenu_SoonAsync()
    {
        await OpenAsync("mn-stuck");
        int before = _lab.Fixture.RequestedPaths.Count;

        Stopwatch watch = Stopwatch.StartNew();
        HostReply act = await _lab.AskAsync("mn-stuck", "act", "ReportPrint");
        watch.Stop();
        string[] posted = await SettledAfterAsync(before);

        Assert.Equal(1, act.Code);
        Assert.Equal("not found: ReportPrint (menu p\"Reports\" did not show it)", act.Line);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
        Assert.Contains(Opens + "menuReports", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "reportprint", posted, StringComparer.Ordinal);
    }

    // A shown copy of the action keeps the old path: that copy is clicked, the menu is not opened.
    [Fact]
    public async Task Act_AnActionWithAShownCopy_ClicksTheCopy_TheMenuStaysClosedAsync()
    {
        await OpenAsync("mn-shown");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("mn-shown", "act", "ScheduleView");
        _ = await PostedAfterAsync(before, Routes + "scheduleview");
        string[] posted = await SettledAfterAsync(before);

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked ScheduleView", act.Line);
        Assert.Contains(Routes + "scheduleview", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(posted, p => p.StartsWith(Opens, StringComparison.Ordinal));
    }

    // A hidden item that no button owns keeps the old answer: not found, no menu named, nothing clicked.
    [Fact]
    public async Task Act_AHiddenItemWithoutAButton_KeepsTheOldNotFoundAsync()
    {
        await OpenAsync("mn-orphan");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("mn-orphan", "act", "ArchiveDoc");
        string[] posted = await SettledAfterAsync(before);

        Assert.True(act.Code is 1, act.Line);
        Assert.Equal("not found: ArchiveDoc", act.Line);
        Assert.Empty(posted);
    }

    // An action of its own on the toolbar is clicked as before, without a menu in the answer.
    [Fact]
    public async Task Act_AShownActionOfItsOwn_IsClickedAsBeforeAsync()
    {
        await OpenAsync("mn-save");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("mn-save", "act", "Save");
        string[] posted = await PostedAfterAsync(before, Routes + "save");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked Save", act.Line);
        Assert.Contains(Routes + "save", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(posted, p => p.StartsWith(Opens, StringComparison.Ordinal));
    }
}
