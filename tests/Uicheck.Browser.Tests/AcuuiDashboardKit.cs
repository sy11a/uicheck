using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The helpers of the tests of the waits of the dashboard, shared by AcuuiDashboardReadyTests and
// AcuuiDashboardNotReadyTests: the addresses of the cells and the counter of the widgets of the customer view, the
// not-ready answer of its 20 s wait, and the open of the customer view a test starts from.
internal static class AcuuiDashboardKit
{
    internal const string OrderCell = "css:#grid-OpenOrders tr[data-index=\"0\"] > td:nth-child(2)";
    internal const string OrderCounter = "css:#grid-OpenOrders .record-counter";
    internal const string StockCell = "css:#grid-PendingStock tr[data-index=\"0\"] > td:nth-child(2)";
    internal const string NotReadyA = "screen not ready: " + DashboardLab.CustomerViewId + " after 20s";

    internal static string Lower(string guid) => guid.ToLowerInvariant();

    // A session on DB000031 with the switches of the fixture off: the open answered ready.
    internal static async Task OpenCustomerViewAsync(LabHost lab, string session)
    {
        HostReply open = await lab.AskAsync(session, "open", DashboardLab.CustomerViewId);
        Assert.True(open.Code is 0, open.Line);
    }
}
