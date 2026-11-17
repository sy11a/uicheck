using System.Diagnostics;
using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The core waits for no page by itself (#134): without a layer, or with a layer that keeps the default of ReadyAsync,
// the screen LD302000 that never builds itself is opened and read at once.
public sealed class CoreReadyTests
{
    [Fact]
    public async Task OpenAndFind_WithoutALayer_DoNotWaitAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: false);

        await AssertNotHeldAsync(lab);
    }

    [Fact]
    public async Task OpenAndFind_WithALayerThatKeepsTheDefault_DoNotWaitAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new DefaultReadyLayer()));

        await AssertNotHeldAsync(lab);
    }

    private static async Task AssertNotHeldAsync(LabHost lab)
    {
        Stopwatch watch = Stopwatch.StartNew();

        HostReply open = await lab.AskAsync("c", "open", lab.Url("/screen/LD302000").AbsoluteUri);
        HostReply find = await lab.AskAsync("c", "find", "Screen is loading");
        TimeSpan took = watch.Elapsed;

        Assert.Equal(0, open.Code);
        Assert.StartsWith("opened ", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("not ready", open.Line, StringComparison.Ordinal);
        Assert.Equal(0, find.Code);
        Assert.StartsWith("1 match:", find.Line, StringComparison.Ordinal);
        Assert.True(
            took < TimeSpan.FromSeconds(10),
            "the commands took " + took.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms");
    }
}
