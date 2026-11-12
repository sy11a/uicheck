using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// cache: the build of the page against the build of the server (decision 0002 B7).
public sealed partial class CacheTests
{
    [GeneratedRegex(@"^build=p""b1"" page=p""b1"" stale=no from_cache=(yes|no) transfer=\d+ delivery=\S+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Fresh { get; }

    [Fact]
    public async Task Cache_FreshPage_StaleNoCode0Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Assert.Matches(Fresh, reply.Line);
    }

    [Fact]
    public async Task Cache_AfterDeploy_StaleYesCode1Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true);
        _ = await lab.AskAsync("c", "open", "/");
        await lab.Fixture.DeployAsync();

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(1, reply.Code);
        Assert.StartsWith("build=p\"b2\" page=p\"b1\" stale=yes ", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cache_NoBuildSettings_AnswersCode2AndOpenShowsNoBuildAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false);
        HostReply open = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.DoesNotContain("build=", open.Line, StringComparison.Ordinal);
        Assert.Equal(2, reply.Code);
        Assert.Equal("no build settings for site lab", reply.Line);
    }
}
