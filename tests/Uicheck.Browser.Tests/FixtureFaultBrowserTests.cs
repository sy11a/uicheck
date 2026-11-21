using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// Two fault switches of the fixture (spec 0003, S2) in a real browser: the swapped action of TB301000 and the late turn
// of Customer Order on FV301000. The switches hold for the whole site, so each test has a lab of its own; the swap row
// reads first off, then on (a new session opens the page again after the switch).
public sealed class FixtureFaultBrowserTests
{
    private const string Routes = "/api/screen/TB301000/";
    private const string CustomerOrder = "CurrentDocument.CustomerOrder";

    // The click answers before its request is done: waits for the path among the requests after the given count.
    private static async Task<string[]> PostedAfterAsync(LabHost lab, int before, string path)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            string[] after = [.. lab.Fixture.RequestedPaths.Skip(before)];
            if (after.Contains(path, StringComparer.Ordinal))
            {
                return after;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return [.. lab.Fixture.RequestedPaths.Skip(before)];
    }

    // Polls a read of Customer Order until it shows the expected line or the time is up; returns the last read.
    private static async Task<HostReply> ReadUntilAsync(LabHost lab, string session, string expected, TimeSpan limit)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply read = await lab.AskAsync(session, "get", CustomerOrder);
            if (read.Line == expected || TimeProvider.System.GetElapsedTime(start) >= limit)
            {
                return read;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    // A real click on Save in the page: what the server received after it.
    private static async Task<string[]> ClickSaveAsync(LabHost lab, string session, string expected)
    {
        HostReply open = await lab.AskAsync(session, "open", "TB301000");
        Assert.Equal(0, open.Code);
        int before = lab.Fixture.RequestedPaths.Count;

        HostReply act = await lab.AskAsync(session, "act", "Save");

        Assert.Equal(0, act.Code);
        Assert.Equal("clicked Save", act.Line);
        return await PostedAfterAsync(lab, before, Routes + expected);
    }

    [Fact]
    public async Task SwapAction_ASaveClickInTheBrowser_PostsHoldWhileOn_SaveWhileOffAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

        string[] off = await ClickSaveAsync(lab, "swap-off", "save");
        await lab.Fixture.SwapActionAsync();
        string[] on = await ClickSaveAsync(lab, "swap-on", "hold");

        Assert.Contains(Routes + "save", off, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "hold", off, StringComparer.Ordinal);
        Assert.Contains(Routes + "hold", on, StringComparer.Ordinal);
        Assert.DoesNotContain(Routes + "save", on, StringComparer.Ordinal);
    }

    // The turn is late by 60 s, far beyond any open on a loaded host: the read right after open sees the early value.
    [Fact]
    public async Task TurnValueLate_BeforeTheTurn_CustomerOrderReadsPo00Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        await lab.Fixture.TurnValueLateAsync(TimeSpan.FromSeconds(60));

        HostReply open = await lab.AskAsync("late-before", "open", "FV301000");
        HostReply early = await lab.AskAsync("late-before", "get", CustomerOrder);

        Assert.Equal(0, open.Code);
        Assert.Equal(0, early.Code);
        Assert.Equal("p\"PO-00\"", early.Line);
    }

    // A short delay: the page turns the field by itself; no claim on what a read before the turn sees.
    [Fact]
    public async Task TurnValueLate_AfterAShortDelay_CustomerOrderTurnsToPo77Async()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        await lab.Fixture.TurnValueLateAsync(TimeSpan.FromMilliseconds(300));

        HostReply open = await lab.AskAsync("late-turn", "open", "FV301000");
        HostReply read = await ReadUntilAsync(lab, "late-turn", "p\"PO-77\"", TimeSpan.FromSeconds(20));

        Assert.Equal(0, open.Code);
        Assert.Equal(0, read.Code);
        Assert.Equal("p\"PO-77\"", read.Line);
    }

    // The switch off: the first read after open already sees the final value.
    [Fact]
    public async Task TurnValueLate_Off_CustomerOrderReadsPo77AtOnceAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

        HostReply open = await lab.AskAsync("late-off", "open", "FV301000");
        HostReply first = await lab.AskAsync("late-off", "get", CustomerOrder);

        Assert.Equal(0, open.Code);
        Assert.Equal(0, first.Code);
        Assert.Equal("p\"PO-77\"", first.Line);
    }
}
