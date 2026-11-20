using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The browser dies: the next command starts it again (decision 0002 B1, B14).
public sealed class LifecycleTests
{
    [Fact]
    public async Task BrowserCrashed_NextCommandSaysRestartedAndMarksLostAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("crash", "open", "/");
        HostReply mark = await lab.AskAsync("crash", "mark");
        Assert.True(await lab.Browser.RestartAsync(TestContext.Current.CancellationToken));

        HostReply reply = await lab.AskAsync("crash", "find", "Description");
        HostReply next = await lab.AskAsync("crash", "mark");

        Assert.Equal("mark 1", mark.Line);
        Assert.Equal(0, reply.Code);
        Assert.StartsWith("browser restarted: reopened http://127.0.0.1:", reply.Line, StringComparison.Ordinal);
        Assert.Contains("/, marks lost; ", reply.Line, StringComparison.Ordinal);
        Assert.EndsWith("textbox p\"Description\" e1", reply.Line, StringComparison.Ordinal);
        Assert.Equal("mark 1", next.Line);
    }
}
