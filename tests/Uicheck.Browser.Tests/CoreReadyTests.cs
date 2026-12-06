using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The core waits for no page by itself: without a layer, or with a layer that keeps the default of ReadyAsync,
// the screen LD302000 that never builds itself is opened and read at once. A command held for that screen would take
// the whole ready wait of the acuui layer, so each command answers under half of it. The open is sent once; the find,
// which changes nothing, up to three times.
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
        HostReply open = await AcuuiReadyWait.OnceAsync(lab, "c", "open", lab.Url("/screen/LD302000").AbsoluteUri);
        HostReply find = await AcuuiReadyWait.ReadAsync(lab, "c", "find", "Screen is loading");

        Assert.Equal(0, open.Code);
        Assert.StartsWith("opened ", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("not ready", open.Line, StringComparison.Ordinal);
        Assert.Equal(0, find.Code);
        Assert.StartsWith("1 match:", find.Line, StringComparison.Ordinal);
    }
}
