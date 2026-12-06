using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// cache on a screen of the layer: the bundle hash of the page against the one of the server.
public sealed partial class AcuuiCacheTests
{
    [GeneratedRegex(@"^build=p""(?<server>[0-9a-f]{8})"" page=p""(?<page>[0-9a-f]{8})"" stale=(?<stale>no|yes) from_cache=\S+ transfer=\d+ delivery=\S+", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ScreenLine { get; }

    [GeneratedRegex(@"^build=p""b1"" page=p""b1"" stale=no from_cache=(yes|no) transfer=\d+ delivery=\S+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex CoreFresh { get; }

    [GeneratedRegex("build=p\"[0-9a-f]+\"", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Build { get; }

    [Fact]
    public async Task Cache_OnAFreshScreen_StaleNoCode0WithoutHintsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        _ = await lab.AskAsync("c", "open", "SO301000");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Match match = ScreenLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        Assert.Equal("no", match.Groups["stale"].Value);
        Assert.Equal(match.Groups["server"].Value, match.Groups["page"].Value);
        Assert.DoesNotContain("hints:", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cache_AfterADeploy_StaleYesCode1WithTheHintsAtTheEndAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        _ = await lab.AskAsync("c", "open", "SO301000");
        HostReply before = await lab.AskAsync("c", "cache");
        await lab.Fixture.DeployAsync();

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(1, reply.Code);
        Match match = ScreenLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        Assert.Equal("yes", match.Groups["stale"].Value);
        Assert.NotEqual(match.Groups["server"].Value, match.Groups["page"].Value, StringComparer.Ordinal);
        Assert.Equal(ScreenLine.Match(before.Line).Groups["page"].Value, match.Groups["page"].Value);
        int hints = reply.Line.IndexOf("; hints: ", StringComparison.Ordinal);
        Assert.True(hints > 0, reply.Line);
        Assert.Contains("Reset Caches", reply.Line[hints..], StringComparison.Ordinal);
        Assert.Contains("SM203510", reply.Line[hints..], StringComparison.Ordinal);
        Assert.EndsWith("recycle the application pool after a schema change", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cache_OnANonScreenPage_KeepsTheCoreAnswerAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        _ = await lab.AskAsync("c", "open", "/");

        HostReply reply = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reply.Code);
        Assert.Matches(CoreFresh, reply.Line);
    }

    // cache expect <target> judges the page only where an open of the target sends it: on its screen it is the verdict
    // of the screen, the same as a bare cache.
    [Fact]
    public async Task CacheExpect_OnTheScreenOfTheTarget_IsTheVerdictOfTheScreenAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        Assert.Equal(0, (await lab.AskAsync("run-check", "open", "SO301000")).Code);

        HostReply reply = await lab.AskAsync("run-check", "cache", "expect", "SO301000");

        Assert.Equal(0, reply.Code);
        Match match = ScreenLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        Assert.Equal("no", match.Groups["stale"].Value);
    }

    // Another page of the site opened in the session between the open of the target and the cache: the page left the
    // target (exit 3, no verdict), whether the other page is a path of the site or another screen of the layer.
    [Theory]
    [InlineData("/")]
    [InlineData("WORDS001")]
    public async Task CacheExpect_AfterAnotherPageWasOpened_IsPageLeftTheTargetAsync(string other)
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        Assert.Equal(0, (await lab.AskAsync("run-check", "open", "SO301000")).Code);
        HostReply moved = await lab.AskAsync("run-check", "open", other);
        Assert.True(moved.Code is 0, moved.Line);

        HostReply reply = await lab.AskAsync("run-check", "cache", "expect", "SO301000");

        Assert.Equal(new HostReply("page left the target", 3), reply);
    }

    // The URL of the site as a target: any page of its origin is where it sends the page (the path is not compared);
    // a screen of the layer as a target is compared by its path.
    [Fact]
    public async Task CacheExpect_TheBaseUrlOfTheSite_IsJudgedOnAnyPageOfItsOriginAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        Assert.Equal(0, (await lab.AskAsync("run-check", "open", "SO301000")).Code);

        HostReply reply = await lab.AskAsync("run-check", "cache", "expect", lab.Url("/").AbsoluteUri);

        Assert.True(reply.Code is 0, reply.Line);
        Assert.Matches(ScreenLine, reply.Line);
    }

    [Fact]
    public async Task CacheExpect_ATargetOutsideTheSite_IsPageLeftTheTargetAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        Assert.Equal(0, (await lab.AskAsync("run-check", "open", "SO301000")).Code);

        HostReply reply = await lab.AskAsync("run-check", "cache", "expect", "http://127.0.0.2:9/");

        Assert.Equal(new HostReply("page left the target", 3), reply);
    }

    [Fact]
    public async Task Addressing_AfterADeployAndAFreshOpen_StillWorksAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        HostReply first = await lab.AskAsync("c", "open", "SO301000");
        Assert.Equal(0, (await lab.AskAsync("c", "get", "Order.Status")).Code);
        await lab.Fixture.DeployAsync();

        // The screen shell is cached for the session of the browser: a new query is a new page, a new build.
        HostReply reopened = await lab.AskAsync("c", "open", "/screen/SO301000?v=2");
        HostReply status = await lab.AskAsync("c", "get", "Order.Status");
        HostReply cell = await lab.AskAsync("c", "get", "Details[3].Quantity");
        HostReply cache = await lab.AskAsync("c", "cache");

        Assert.Equal(0, reopened.Code);
        Assert.NotEqual(Build.Match(first.Line).Value, Build.Match(reopened.Line).Value, StringComparer.Ordinal);
        Assert.Equal("p\"Open\"", status.Line);
        Assert.Equal("p\"37.50\"", cell.Line);
        Assert.Equal(0, cache.Code);
        Assert.Contains("stale=no", cache.Line, StringComparison.Ordinal);
    }
}
