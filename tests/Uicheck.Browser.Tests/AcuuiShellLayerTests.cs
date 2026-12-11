using Microsoft.Playwright;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.TabKit;

namespace Uicheck.Browser.Tests;

// The layer's open target with the shell asked for, on a real page (the screen probe needs the context), and the open of the
// host on a stand whose fixture serves no /Main: the default open rewrites to the screen page, an open of the shell answers
// the honest failure of a frame that does not come.
public sealed class AcuuiShellLayerTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string ShellNote = "opened the screen, not the shell";
    private const string ShellOpenNote = "opened the shell, screen in frame main";

    private const string FreshVerdict =
        "^build=p\"(?<build>[0-9a-f]{8})\" page=p\"\\k<build>\" stale=no from_cache=\\S+ transfer=\\d+ delivery=\\S+$";

    private readonly LabHost _lab = fixture.Lab;

    private static (string Line, int Code) Reply(HostReply reply) => (reply.Line, reply.Code);

    // The open of the layer for a text asked on the page of the session: with the shell on, off, and through the old
    // overload without the word.
    private sealed record Opens(LayerOpen On, LayerOpen Off, LayerOpen Old);

    private async Task<Opens> AskLayerAsync(string session, string text)
    {
        HostReply first = await AskAsync(_lab, session, "open", "/");
        Assert.True(first.Code is 0, first.Line);
        Opens? opens = null;
        _lab.Probe = async (host, cancellationToken) =>
        {
            IPage page = host.Page ?? throw new InvalidOperationException("no page");
            SiteProfile profile = host.Context.Options.Profile ?? throw new InvalidOperationException("no profile");
            AcuuiLayer layer = (AcuuiLayer)(host.Context.Options.SiteLayer ?? throw new InvalidOperationException("no layer"));
            ISiteLayer asked = layer;
            opens = new Opens(
                await layer.OpenTargetAsync(page, profile, text, shell: true, cancellationToken) ?? throw new InvalidOperationException("on"),
                await layer.OpenTargetAsync(page, profile, text, shell: false, cancellationToken) ?? throw new InvalidOperationException("off"),
                await asked.OpenTargetAsync(page, profile, text, cancellationToken) ?? throw new InvalidOperationException("old"));
            return new Answer("asked", ExitCode.Ok);
        };
        HostReply probe = await AskAsync(_lab, session, "__probe");
        Assert.Equal(("asked", 0), Reply(probe));
        return opens ?? throw new InvalidOperationException("no opens");
    }

    [Fact]
    public async Task OpenTarget_OfAShellUrlWithTheShellAsked_IsTheShellUrlWithTheFrameMainAndTheShellNoteAsync()
    {
        Opens opens = await AskLayerAsync("l-shell", "Main?ScreenId=SO301000");

        Assert.Equal(_lab.Url("Main?ScreenId=SO301000"), opens.On.Url);
        Assert.Equal(ShellOpenNote, opens.On.Note);
        Assert.Equal("main", opens.On.Frame);
        Assert.Null(opens.On.Tag);
        Assert.Null(opens.On.Refusal);
        foreach (LayerOpen screen in new[] { opens.Off, opens.Old })
        {
            Assert.Equal(_lab.Url("/Scripts/Screens/SO301000.html"), screen.Url);
            Assert.Equal(ShellNote, screen.Note);
            Assert.Null(screen.Frame);
            Assert.Null(screen.Tag);
        }
    }

    [Fact]
    public async Task OpenTarget_OfAShellUrlWithOtherKeys_KeepsThemAfterTheScreenIdOnTheRootOfTheSiteAsync()
    {
        const string Text = "Main?ScreenId=SO301000&OrderType=SO&Mode=1";

        Opens opens = await AskLayerAsync("l-keys", Text);

        Assert.Equal(_lab.Url("Main?ScreenId=SO301000&OrderType=SO&Mode=1"), opens.On.Url);
        Assert.Equal("main", opens.On.Frame);
        Assert.Equal(_lab.Url("/Scripts/Screens/SO301000.html?OrderType=SO&Mode=1"), opens.Off.Url);
        Assert.Null(opens.Off.Frame);
    }

    // A text that is no shell URL opens as it did, whatever the word says: a bare id.
    [Fact]
    public async Task OpenTarget_OfABareScreenId_IsTheSameWithTheShellAskedOrNotAsync()
    {
        Opens opens = await AskLayerAsync("l-plain", "SO301000");

        Assert.Equal(_lab.Url("/Scripts/Screens/SO301000.html"), opens.On.Url);
        Assert.Null(opens.On.Frame);
        Assert.Equal(opens.Off.Note, opens.On.Note);
        Assert.Equal(opens.Off.Url, opens.On.Url);
        Assert.Equal(opens.Old.Url, opens.On.Url);
        Assert.Null(opens.On.Tag);
    }

    // A shell URL of a dashboard keeps its note and its page: the dashboard has no frame to take.
    [Fact]
    public async Task OpenTarget_OfTheShellOfADashboardWithTheShellAsked_KeepsTheScreenNoteAndNoFrameAsync()
    {
        const string text = "Main?ScreenId=" + DashboardLab.CustomerViewId;

        Opens opens = await AskLayerAsync("l-dash", text);

        Assert.Equal(ShellNote, opens.On.Note);
        Assert.Null(opens.On.Frame);
        Assert.Equal("/" + DashboardLab.PagePath, opens.On.Url!.AbsolutePath);
        Assert.Equal(opens.Off.Url, opens.On.Url);
        Assert.Equal(opens.Off.Tag, opens.On.Tag);
        Assert.NotNull(opens.On.Tag);
    }

    [Fact]
    public async Task OpenShell_AgainstAStandWithoutAMainPage_AnswersTheFailureOfTheFrameThatDoesNotComeAsync()
    {
        HostReply open = await AskAsync(_lab, "l-404", "open", "--shell", "Main?ScreenId=SO301000");

        Assert.Equal(1, open.Code);
        Assert.Equal("opened Main status=404; no frame main", open.Line);
    }

    [Fact]
    public async Task Open_WithoutTheFlagAndWithoutTheKey_RewritesTheShellToTheScreenWithTheOldNoteAsync()
    {
        const string s = "l-default";

        HostReply open = await AskAsync(_lab, s, "open", "Main?ScreenId=SO301000");
        HostReply rows = await AskAsync(_lab, s, "get", "Details");
        HostReply expect = await AskAsync(_lab, s, "cache", "expect", "Main?ScreenId=SO301000");

        Assert.Equal(0, open.Code);
        Assert.Matches("^opened Main build=p\"[0-9a-f]{8}\"; " + ShellNote + "$", open.Line);
        Assert.Equal(("25 rows", 0), Reply(rows));
        Assert.Equal(0, expect.Code);
        Assert.Matches(FreshVerdict, expect.Line);
    }
}
