using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Login probe gating (decision 0002 B4).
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
}
