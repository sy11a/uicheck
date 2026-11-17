using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #137: act on the actions of a screen. TB301000 of the fixture has the shape of a real Acumatica screen (the
// toolbar actions in allActions, icon buttons [data-cmd="<actionName>"] without a name, no element with the id of an
// action, a hidden copy of Save before the visible one); each click posts to a route of its own, which the fixture
// records. SO301000 keeps the old shape: its Save is the element #save.
public sealed class AcuuiActionTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Routes = "/api/screen/TB301000/";

    private readonly LabHost _lab = fixture.Lab;

    private async Task OpenAsync(string session, string screen)
    {
        HostReply open = await _lab.AskAsync(session, "open", screen);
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

    [Theory]
    [InlineData("save")]
    [InlineData("Save")]
    [InlineData("SAVE")]
    public async Task Act_Save_OnARealShapedScreen_ClicksTheVisibleDataCmdButton_OnlySaveIsPostedAsync(string word)
    {
        string s = "x-save-" + word;
        await OpenAsync(s, "TB301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync(s, "act", word);
        string[] posted = await PostedAfterAsync(before, Routes + "save");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked " + word, act.Line);
        Assert.Contains(Routes + "save", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "saveclose", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "savetemplate", posted, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Act_SaveCloseToList_ClicksSaveAndCloseAsync()
    {
        await OpenAsync("x-close", "TB301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("x-close", "act", "SaveCloseToList");
        string[] posted = await PostedAfterAsync(before, Routes + "saveclose");

        Assert.Equal(0, act.Code);
        Assert.Contains(Routes + "saveclose", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "save", posted, StringComparer.Ordinal);
    }

    // Hold is the display name of the action putOnHold: the button is [data-cmd="putOnHold"].
    [Fact]
    public async Task Act_ByDisplayName_ClicksTheButtonOfItsActionNameAsync()
    {
        await OpenAsync("x-hold", "TB301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("x-hold", "act", "hold");
        string[] posted = await PostedAfterAsync(before, Routes + "hold");

        Assert.Equal(0, act.Code);
        Assert.Contains(Routes + "hold", posted, StringComparer.Ordinal);
    }

    // An action name with @ (a menu item) is an address of the layer: the menu opens, then its item is clicked.
    [Fact]
    public async Task Act_AMenuItemWithAnAt_ClicksItOnceTheMenuIsOpenAsync()
    {
        await OpenAsync("x-menu", "TB301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply menu = await _lab.AskAsync("x-menu", "act", "CopyPaste");
        HostReply item = await _lab.AskAsync("x-menu", "act", "CopyPaste@SaveTemplate");
        string[] posted = await PostedAfterAsync(before, Routes + "savetemplate");

        Assert.Equal(0, menu.Code);
        Assert.Equal(0, item.Code);
        Assert.Equal("clicked CopyPaste@SaveTemplate", item.Line);
        Assert.Contains(Routes + "savetemplate", posted, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "save", posted, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Act_AnUnknownAction_IsLeftToTheCore_ZeroMatchesAsync()
    {
        await OpenAsync("x-unknown", "TB301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("x-unknown", "act", "Frobnicate");

        Assert.Equal(1, act.Code);
        Assert.StartsWith("0 matches", act.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(_lab.Fixture.RequestedPaths.Skip(before), p => p.StartsWith(Routes, StringComparison.Ordinal));
    }

    // The old shape: no [data-cmd] on the page, the action is the element of its id (#save).
    [Fact]
    public async Task Act_Save_OnTheOldShape_FallsBackToTheIdAndTheSaveIsPostedAsync()
    {
        await OpenAsync("x-old", "SO301000");
        int before = _lab.Fixture.RequestedPaths.Count;

        HostReply act = await _lab.AskAsync("x-old", "act", "save");
        string[] posted = await PostedAfterAsync(before, "/api/screen/SO301000/save");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked save", act.Line);
        Assert.Contains("/api/screen/SO301000/save", posted, StringComparer.Ordinal);
    }
}
