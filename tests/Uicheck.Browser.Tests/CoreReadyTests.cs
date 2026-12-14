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
        // The control: a lab with the acuui layer holds LD302000 for its whole ready wait, under this load; a command
        // that is not held answers under half of what the held one took.
        TimeSpan bound;
        await using (LabHost held = await LabHost.StartAsync(login: true, withBuild: false, acuui: true))
        {
            bound = AcuuiReadyWait.HalfOf(await AcuuiReadyWait.HeldControlAsync(held, "held"));
        }

        HostReply open = await AcuuiReadyWait.OnceAsync(lab, "c", bound, "open", lab.Url("/screen/LD302000").AbsoluteUri);
        HostReply find = await AcuuiReadyWait.ReadAsync(lab, "c", bound, "find", "Screen is loading");

        Assert.Equal(0, open.Code);
        Assert.StartsWith("opened ", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("not ready", open.Line, StringComparison.Ordinal);
        Assert.Equal(0, find.Code);
        Assert.StartsWith("1 match:", find.Line, StringComparison.Ordinal);
    }
}
