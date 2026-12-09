using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Fixture;
using Xunit;
using static Uicheck.Browser.Tests.AcuuiDashboardKit;

namespace Uicheck.Browser.Tests;

// The layer waits for a dashboard it knows before every command; these are the waits that do not end: a request of the
// dashboard that never comes holds the reads for the bound of the layer, a page that builds its container and no widget
// never gets ready, and one request more on its way at once than the layer counts fails closed, so the dashboard stays
// not ready although nothing is on its way any more, until another one replaces it. The tests of the class share the
// lab and its layer, one after the other; each puts the switches of the fixture back first, so a test that sets one
// leaves no trace in the next. The tests of the dashboards that get ready are in AcuuiDashboardReadyTests.
public sealed class AcuuiDashboardNotReadyTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    // A refresh whose answer never comes holds the next read for the bound of the layer; a check reads the answer as
    // not-ready.
    [Fact]
    public async Task Get_WhileARequestOfTheDashboardNeverEnds_IsNotReadyAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync(_lab, "r-stuck");
        await _lab.Fixture.StickDashboardsAsync();

        HostReply act = await _lab.AskAsync("r-stuck", "act", "css:#refresh");
        HostReply get = await _lab.AskAsync("r-stuck", "get", "css:#refreshed");
        await _lab.Fixture.ResetSwitchesAsync();

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply(NotReadyA, 4), get);
        Assert.Equal("not-ready", Reason.Of(get.Code, get.Line, inCheck: true));
    }

    // A dashboard page that builds its container and no widget never gets ready; with no screen id the answer names the
    // GUID.
    [Fact]
    public async Task Open_ADashboardWithNoWidget_IsNotReadyByItsGuidAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();

        HostReply open = await _lab.AskAsync("r-empty", "open", DashboardLab.PagePath + "?id=" + DashboardLab.EmptyGuid);

        Assert.Equal(4, open.Code);
        Assert.EndsWith(
            " dashboard=unknown guid=" + DashboardLab.EmptyGuid + "; screen not ready: dashboard " + DashboardLab.EmptyGuid + " after 20s",
            open.Line,
            StringComparison.Ordinal);
    }

    // One request more on its way at once than the layer counts, started together 1 s after the click under a shown
    // loader and all aborted together 1 s later: the count fails closed, so the dashboard is not ready although nothing
    // is on its way any more, until the page shows another dashboard.
    [Fact]
    public async Task Get_AfterMoreRequestsAtOnceThanTheLayerCounts_IsNotReadyUntilTheDashboardChangesAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync(_lab, "r-overflow");

        HostReply act = await _lab.AskAsync("r-overflow", "act", "css:#burst-max");
        HostReply get = await _lab.AskAsync("r-overflow", "get", "css:#revenue");
        HostReply other = await _lab.AskAsync("r-overflow", "open", DashboardLab.SecondId);
        HostReply cell = await _lab.AskAsync("r-overflow", "get", StockCell);

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply(NotReadyA, 4), get);
        Assert.Equal(0, other.Code);
        Assert.Equal(new HostReply("p\"AALEGO500\"", 0), cell);
    }
}
