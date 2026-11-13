using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Issue #33: a browser that cannot be launched. The profile names a channel of Chromium that Playwright does not know:
// the launch of the real host browser fails, with no seam in the product.
public sealed class LaunchFailureTests
{
    [Fact]
    public async Task Launch_AChannelPlaywrightDoesNotKnow_AnswersBrowserNotStartedEveryTimeAndOpensNoContextAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            shape: profile => profile with { Channel = "uicheck-no-such-channel" });

        HostReply first = await lab.AskAsync("l", "open", "/");
        HostReply second = await lab.AskAsync("l", "get", "css:#desc");
        HostReply other = await lab.AskAsync("m", "open", "/");
        HostReply ping = await lab.AskAsync("l", "ping");

        Assert.Equal(3, first.Code);
        Assert.Equal("browser not started", first.Line);
        Assert.Equal(3, second.Code);
        Assert.Equal("browser not started", second.Line);
        Assert.Equal("browser not started", other.Line);
        // the host stays up, and no browser came: no context, no generation
        Assert.Equal(0, ping.Code);
        Assert.Equal(0, lab.Counting!.OpenedContexts);
        Assert.Equal(0, lab.Counting.Generation);
        Assert.False(lab.Counting.IsAlive);
    }
}
