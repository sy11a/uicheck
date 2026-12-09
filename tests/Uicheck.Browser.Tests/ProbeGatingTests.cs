using Uicheck.Core.Host;
using Xunit;
using static Uicheck.Browser.Tests.ProbeGatingKit;

namespace Uicheck.Browser.Tests;

// The gating of the probe of the login on the answers of the expired login: the first command with no file of the state,
// the first command of a new session once the site ended the login, and the commands and the probes that follow them,
// all answer the login expired (exit 3), as long as the file of the state stays the one the session holds a context of.
// The tests of the login a new sign-in renews are in ProbeGatingRenewedTests.
public sealed class ProbeGatingTests
{
    [Fact]
    public async Task FirstCommand_WithNoStorageState_AnswersCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: false);

        HostReply reply = await lab.AskAsync("nostate", "open", "/");

        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

    [Fact]
    public async Task FirstCommandOfANewSession_AfterTheServerEndedTheLogin_AnswersLoginExpiredCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        HostReply ok = await lab.AskAsync("alive", "open", "/");
        lab.Fixture.InvalidateLoginSessions();

        HostReply reply = await lab.AskAsync("fresh", "open", "/");

        Assert.Equal(0, ok.Code);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

    // The probe of the first command fails and the session keeps its live context, so the next command probes again.
    [Fact]
    public async Task NextCommand_WithTheStateFileUntouched_StillAnswersLoginExpiredAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        lab.Fixture.InvalidateLoginSessions();
        HostReply first = await lab.AskAsync("kept", "open", "/");

        HostReply reply = await lab.AskAsync("kept", "open", "/");

        Assert.Equal(3, first.Code);
        Assert.Equal("login expired: run uicheck login lab", first.Line);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }

    // The cache clear carries the live state of the old context over, whose text is not the text of the file: the file
    // has one line end more here. The file itself does not change, so the login is lost and not renewed.
    [Fact]
    public async Task NextProbe_AfterACacheClearWithTheStateFileUntouched_AnswersLoginExpiredCode3Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        await AddALineEndToTheStateFileAsync(lab);
        HostReply opened = await lab.AskAsync("cleared", "open", "/");
        HostReply clear = await lab.AskAsync("cleared", "cache", "clear");
        await LoseTheLoginAsync(lab, "cleared");

        HostReply reply = await lab.AskAsync("cleared", "open", "/");

        Assert.Equal(0, opened.Code);
        Assert.Equal(0, clear.Code);
        Assert.Equal(3, reply.Code);
        Assert.Equal("login expired: run uicheck login lab", reply.Line);
    }
}
