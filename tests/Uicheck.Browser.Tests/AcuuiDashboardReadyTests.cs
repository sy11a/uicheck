using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The layer waits for a dashboard it knows before every command: the widgets are built, no loader is shown, no stock grid
// waits for its rows, no request under the dashboard's own prefixes is on its way, and the text holds still over three
// reads. The dashboard stays known when the page drops its query in place, a link to a second dashboard switches it, a
// form screen leaves it. A dashboard has no fields, and the layer asks the site for no wrapper on it. The tests of the
// class share the lab and its layer, one after the other; each puts the switches of the fixture back first, so a test
// that sets one leaves no trace in the next.
public sealed class AcuuiDashboardReadyTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string OrderCell = "css:#grid-OpenOrders tr[data-index=\"0\"] > td:nth-child(2)";
    private const string OrderCounter = "css:#grid-OpenOrders .record-counter";
    private const string StockCell = "css:#grid-PendingStock tr[data-index=\"0\"] > td:nth-child(2)";
    private const string NotReadyA = "screen not ready: " + DashboardLab.CustomerViewId + " after 20s";
    // The most reads of the edge burst's state, each up to the layer's 20 s wait, before it must read settled.
    private const int EdgeReads = 4;
    private const string NoFields = "unknown field: Order.Status (a dashboard has no fields; use Widget[...])";
    private const string NotIdentified = "dashboard not identified: open it again";

    // The longest a link takes to show the document it led to.
    private static readonly TimeSpan _navigationWait = TimeSpan.FromSeconds(15);

    private readonly LabHost _lab = fixture.Lab;

    private static string Lower(string guid) => guid.ToLowerInvariant();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The requests of the fixture since the given count of its log whose path ends with the tail.
    private int RequestsSince(int seen, string tail) =>
        _lab.Fixture.RequestLog.Skip(seen).Count(request => request.Path.EndsWith(tail, StringComparison.Ordinal));

    // A session on DB000031 with the switches of the fixture off: the open answered ready.
    private async Task OpenCustomerViewAsync(string session)
    {
        HostReply open = await _lab.AskAsync(session, "open", DashboardLab.CustomerViewId);
        Assert.True(open.Code is 0, open.Line);
    }

    // Asks the address until its answer is the expected one or the wait of a link is over: the document a link led to
    // has come.
    private async Task<HostReply> UntilAsync(string session, string address, HostReply expected)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            HostReply reply = await _lab.AskAsync(session, "get", address);
            if (reply == expected || TimeProvider.System.GetElapsedTime(start) >= _navigationWait)
            {
                return reply;
            }

            await Task.Delay(100, Ct);
        }
    }

    [Fact]
    public async Task Open_ADashboardWithItsRowsBehindALoader_TheGetRightAfterSeesTheRowsAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();

        HostReply open = await _lab.AskAsync("r-loader", "open", DashboardLab.CustomerViewId);
        HostReply cell = await _lab.AskAsync("r-loader", "get", OrderCell);
        HostReply counter = await _lab.AskAsync("r-loader", "get", OrderCounter);
        HostReply loader = await _lab.AskAsync("r-loader", "get", "css:qp-loader-indicator");

        Assert.Equal(
            new HostReply("opened " + DashboardLab.CustomerViewId + " dashboard=p\"" + DashboardLab.CustomerViewTitle + "\" guid=" + Lower(DashboardLab.CustomerViewGuid), 0),
            open);
        Assert.Equal(new HostReply("p\"SO000101\"", 0), cell);
        Assert.Equal(new HostReply("p\"1-3 of 5\"", 0), counter);
        Assert.NotEqual(0, loader.Code);
    }

    // The stock grid of Pending Stock shows no loader and asks for nothing: its content table waits for its rows alone.
    [Fact]
    public async Task Open_ADashboardWithAPendingStockGrid_WaitsForItsRowsAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();

        HostReply open = await _lab.AskAsync("r-stock", "open", DashboardLab.SecondId);
        HostReply cell = await _lab.AskAsync("r-stock", "get", StockCell);

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"AALEGO500\"", 0), cell);
    }

    // The rows come at once; the tile Activity then still changes its text every 100 ms for about a second.
    [Fact]
    public async Task Open_ADashboardWhoseTextKeepsChanging_WaitsUntilItIsQuietAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await _lab.Fixture.SetDashboardDelayAsync(TimeSpan.Zero);

        HostReply open = await _lab.AskAsync("r-quiet", "open", DashboardLab.CustomerViewId);
        HostReply ticker = await _lab.AskAsync("r-quiet", "get", "css:#ticker");

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"settled\"", 0), ticker);
    }

    // A refresh whose answer never comes holds the next read for the bound of the layer; a check reads the answer as
    // not-ready.
    [Fact]
    public async Task Get_WhileARequestOfTheDashboardNeverEnds_IsNotReadyAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-stuck");
        await _lab.Fixture.StickDashboardsAsync();

        HostReply act = await _lab.AskAsync("r-stuck", "act", "css:#refresh");
        HostReply get = await _lab.AskAsync("r-stuck", "get", "css:#refreshed");
        await _lab.Fixture.ResetSwitchesAsync();

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply(NotReadyA, 4), get);
        Assert.Equal("not-ready", Reason.Of(get.Code, get.Line, inCheck: true));
    }

    // The page dropped its query in place as it loaded; the dashboard is still known: a refresh under its prefix, with no
    // loader, is waited for.
    [Fact]
    public async Task Refresh_AfterThePageDroppedItsQuery_IsWaitedForAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-drop");
        HostReply state = await _lab.AskAsync("r-drop", "get", "css:#query-state");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync("r-drop", "act", "css:#refresh");
        HostReply refreshed = await _lab.AskAsync("r-drop", "get", "css:#refreshed");

        Assert.Equal(new HostReply("p\"query dropped\"", 0), state);
        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        Assert.Equal(1, RequestsSince(seen, "/ui/dashboard/" + Lower(DashboardLab.CustomerViewGuid) + "/refresh"));
    }

    // A link to the second dashboard: from then on the requests of the second one are waited for, and it has no fields
    // either.
    [Fact]
    public async Task LinkToTheSecondDashboard_SwitchesTheDashboardTheLayerWaitsForAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-link");

        HostReply link = await _lab.AskAsync("r-link", "act", "css:#to-b");
        HostReply board = await UntilAsync("r-link", "css:#board", new HostReply("p\"board b\"", 0));
        HostReply act = await _lab.AskAsync("r-link", "act", "css:#refresh-b");
        HostReply refreshed = await _lab.AskAsync("r-link", "get", "css:#refreshed-b");
        HostReply field = await _lab.AskAsync("r-link", "get", "Order.Status");

        Assert.Equal(0, link.Code);
        Assert.Equal(new HostReply("p\"board b\"", 0), board);
        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        Assert.Equal(new HostReply(NoFields, 1), field);
        Assert.Contains(
            _lab.Fixture.RequestLog,
            request => request.Navigation && request.Path is "/" + DashboardLab.PagePath && request.Query == "?id=" + Lower(DashboardLab.SecondGuid));
    }

    // A field address on a dashboard names nothing; after an open of the form screen it reads the form again.
    [Fact]
    public async Task OpenOfAFormScreen_AfterADashboard_ReadsTheFormAgainAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-form");

        HostReply onDashboard = await _lab.AskAsync("r-form", "get", "Order.Status");
        HostReply cell = await _lab.AskAsync("r-form", "get", "Details[3].Quantity");
        HostReply open = await _lab.AskAsync("r-form", "open", DashboardLab.ScreenId);
        HostReply onForm = await _lab.AskAsync("r-form", "get", "Order.Status");

        Assert.Equal(new HostReply(NoFields, 1), onDashboard);
        Assert.Equal(1, cell.Code);
        Assert.Equal("unknown field: Details[3].Quantity (a dashboard has no fields; use Widget[...])", cell.Line);
        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"Open\"", 0), onForm);
    }

    // A link from the dashboard to the page of a form screen: the layer reads the form there.
    [Fact]
    public async Task LinkToAFormScreen_LeavesTheDashboardAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-leave");

        HostReply link = await _lab.AskAsync("r-leave", "act", "css:#to-screen");
        HostReply onForm = await UntilAsync("r-leave", "Order.Status", new HostReply("p\"Open\"", 0));

        Assert.Equal(0, link.Code);
        Assert.Equal(new HostReply("p\"Open\"", 0), onForm);
    }

    // A bare word and the name of a button go to the find and the click of the core; the layer asks the site for no
    // wrapper on a dashboard.
    [Fact]
    public async Task Find_OnADashboard_AsksForNoWrapperAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-find");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply find = await _lab.AskAsync("r-find", "find", "Refresh");
        HostReply field = await _lab.AskAsync("r-find", "get", "Order.Status");
        HostReply act = await _lab.AskAsync("r-find", "act", "Refresh");
        HostReply refreshed = await _lab.AskAsync("r-find", "get", "css:#refreshed");

        Assert.Equal(0, find.Code);
        Assert.Contains("Refresh", find.Line, StringComparison.Ordinal);
        Assert.Equal(new HostReply(NoFields, 1), field);
        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        Assert.DoesNotContain(_lab.Fixture.RequestLog.Skip(seen), request => request.Path.Contains("/ui/wrappers/", StringComparison.OrdinalIgnoreCase));
    }

    // Many requests of the dashboard, started together 1 s after the click under a shown loader, held together and then
    // answered one right after the other while a read waits: the read sees them all answered, and the next read is not
    // held by any of them.
    [Fact]
    public async Task Get_WhileManyRequestsFinishTogether_WaitsForAllOfThemAndNothingStaysPendingAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-burst");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync("r-burst", "act", "css:#burst");
        HostReply state = await _lab.AskAsync("r-burst", "get", "css:#burst-state");
        HostReply next = await _lab.AskAsync("r-burst", "get", "css:#revenue");
        HostReply again = await _lab.AskAsync("r-burst", "get", "css:#burst-state");

        string done = "p\"burst " + DashboardLab.Burst.ToString(CultureInfo.InvariantCulture) + "/" + DashboardLab.Burst.ToString(CultureInfo.InvariantCulture) + " done\"";
        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply(done, 0), state);
        Assert.Equal(new HostReply("p\"249,900\"", 0), next);
        Assert.Equal(new HostReply(done, 0), again);
        Assert.Equal(DashboardLab.Burst, RequestsSince(seen, "/burst"));
    }

    // As many requests on their way at once as the layer counts, started together 1 s after the click under a shown
    // loader and all aborted together 1 s later: the read waits for them and then sees every one settled. On a loaded
    // machine the browser can take longer than the layer's 20 s wait to settle thousands of aborted requests; the read
    // then answers not ready, which is correct while requests are still on their way, so the read is asked again a few
    // times while that is its answer. Any other answer ends the reads, and the last one must be the settled burst.
    [Fact]
    public async Task Get_AfterAsManyRequestsAtOnceAsTheLayerCounts_IsReadyOnceTheyEndAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-edge");
        HostReply notReady = new(NotReadyA, 4);

        HostReply act = await _lab.AskAsync("r-edge", "act", "css:#burst-edge");
        HostReply state;
        int reads = 0;
        do
        {
            state = await _lab.AskAsync("r-edge", "get", "css:#burst-state");
            reads++;
        }
        while (state == notReady && reads < EdgeReads);

        HostReply next = await _lab.AskAsync("r-edge", "get", "css:#revenue");

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"burst 0/" + DashboardLab.EdgeBurst.ToString(CultureInfo.InvariantCulture) + " done\"", 0), state);
        Assert.Equal(new HostReply("p\"249,900\"", 0), next);
    }

    // One request more on its way at once than the layer counts, started together 1 s after the click under a shown
    // loader and all aborted together 1 s later: the count fails closed, so the dashboard is not ready although nothing
    // is on its way any more, until the page shows another dashboard.
    [Fact]
    public async Task Get_AfterMoreRequestsAtOnceThanTheLayerCounts_IsNotReadyUntilTheDashboardChangesAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-overflow");

        HostReply act = await _lab.AskAsync("r-overflow", "act", "css:#burst-max");
        HostReply get = await _lab.AskAsync("r-overflow", "get", "css:#revenue");
        HostReply other = await _lab.AskAsync("r-overflow", "open", DashboardLab.SecondId);
        HostReply cell = await _lab.AskAsync("r-overflow", "get", StockCell);

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply(NotReadyA, 4), get);
        Assert.Equal(0, other.Code);
        Assert.Equal(new HostReply("p\"AALEGO500\"", 0), cell);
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

    // The tile Late Total shows 0 and gets its value from a request outside the prefixes, with no loader, after the page
    // went quiet: the layer cannot tell the placeholder from a value, so a plain read sees 0. A read with within_s and
    // the real value passes.
    [Fact]
    public async Task Get_OfAPlaceholderWhoseValueComesLateOutsideThePrefixes_ReadsThePlaceholderAndWithinSReadsTheValueAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await _lab.Fixture.SetLateTotalDelayAsync(TimeSpan.FromSeconds(3));
        await OpenCustomerViewAsync("r-late");

        HostReply plain = await _lab.AskAsync("r-late", "get", "css:#late-total");
        PlanRunResult within = await LabPlan.RunAsync(
            _lab,
            "r-late",
            "{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"css:#late-total\",\"expect\":{\"value\":\"1,200\",\"within_s\":10}}",
            Ct);
        await _lab.Fixture.ResetSwitchesAsync();

        Assert.Equal(new HostReply("p\"0\"", 0), plain);
        Assert.Equal(0, within.Exit);
        StepRecord record = Assert.Single(within.Records);
        Assert.Equal(StepStatus.Pass, record.Status);
        Assert.Equal("p\"1,200\"", record.Answer);
    }

    // The page makes a request under the request prefixes and never reads its answer, so the browser never reports it
    // finished: the request leaves the count a grace after its answer came, and the dashboard is ready.
    [Fact]
    public async Task Open_ADashboardThatNeverReadsAnAnswer_IsReadyAfterTheGraceAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();

        HostReply open = await _lab.AskAsync("r-forget", "open", DashboardLab.PagePath + "?id=" + DashboardLab.ForgetGuid);
        HostReply tile = await _lab.AskAsync("r-forget", "get", "css:#forget");

        Assert.Equal(0, open.Code);
        Assert.EndsWith(" dashboard=unknown guid=" + DashboardLab.ForgetGuid, open.Line, StringComparison.Ordinal);
        Assert.Equal(new HostReply("p\"ready\"", 0), tile);
    }

    // A request of the dashboard that outlives its document (keepalive, never answered) is left behind by a new
    // document of the same dashboard: the count starts over, and the opened again dashboard is ready.
    [Fact]
    public async Task OpenAgain_OfTheSameDashboard_StartsTheCountOverAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-again");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync("r-again", "act", "css:#refresh-keep");
        HostReply again = await _lab.AskAsync("r-again", "open", DashboardLab.CustomerViewId);
        HostReply cell = await _lab.AskAsync("r-again", "get", OrderCell);

        Assert.Equal(0, act.Code);
        Assert.Equal(0, again.Code);
        Assert.DoesNotContain("screen not ready", again.Line, StringComparison.Ordinal);
        Assert.Equal(new HostReply("p\"SO000101\"", 0), cell);
        Assert.Equal(1, RequestsSince(seen, "/held"));
    }

    // A refresh under the prefixes, and in the same click a change of the history in place: the query gains a key next
    // to the same id, or loses the id. The page loads no new document, so the dashboard stays known and the refresh on
    // its way stays counted: the read waits for it.
    [Theory]
    [InlineData("css:#refresh-push")]
    [InlineData("css:#refresh-replace")]
    public async Task Refresh_WithAChangeOfTheHistoryInPlace_IsStillWaitedForAsync(string button)
    {
        await _lab.Fixture.ResetSwitchesAsync();
        string session = "r-history-" + button[^4..];
        await OpenCustomerViewAsync(session);
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync(session, "act", button);
        HostReply refreshed = await _lab.AskAsync(session, "get", "css:#refreshed");
        HostReply field = await _lab.AskAsync(session, "get", "Order.Status");

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        Assert.Equal(new HostReply(NoFields, 1), field);
        Assert.DoesNotContain(_lab.Fixture.RequestLog.Skip(seen), request => request.Navigation);
    }

    // A refresh under the prefixes, and in the same click two changes of the history in place: off the page of the
    // dashboards and at once back to its bare page. The page loads no new document, so the dashboard is still known,
    // its count still trusted and the refresh on its way still counted: the reads wait for it and are ready.
    [Fact]
    public async Task Refresh_WithALeaveAndAReturnInPlace_IsWaitedForAndTheDashboardStaysReadyAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-away");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync("r-away", "act", "css:#refresh-away");
        HostReply refreshed = await _lab.AskAsync("r-away", "get", "css:#refreshed");
        HostReply widget = await _lab.AskAsync("r-away", "get", "Widget['Revenue']");
        HostReply url = await _lab.AskAsync("r-away", "get", "css:#query-state");

        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        Assert.Equal(new HostReply("p\"249,900\"", 0), widget);
        Assert.Equal(new HostReply("p\"query dropped\"", 0), url);
        Assert.Equal(1, RequestsSince(seen, "/ui/dashboard/" + Lower(DashboardLab.CustomerViewGuid) + "/refresh"));
        Assert.DoesNotContain(_lab.Fixture.RequestLog.Skip(seen), request => request.Navigation);
    }

    // A link to the bare page of the dashboards, with no query: the layer cannot tell which dashboard the page shows, so
    // every command that waits for it answers not identified at once, a widget address as well as a read and a find.
    // An open names the dashboard again.
    [Fact]
    public async Task LinkToTheBarePage_EveryWaitingCommandAnswersNotIdentifiedAsync()
    {
        await _lab.Fixture.ResetSwitchesAsync();
        await OpenCustomerViewAsync("r-bare");
        HostReply notIdentified = new(NotIdentified, 3);

        HostReply link = await _lab.AskAsync("r-bare", "act", "css:#to-bare");
        HostReply get = await UntilAsync("r-bare", "css:#query-state", notIdentified);
        long start = TimeProvider.System.GetTimestamp();
        HostReply find = await _lab.AskAsync("r-bare", "find", "dashboard lab");
        HostReply widget = await _lab.AskAsync("r-bare", "get", "Widget['Revenue']");
        TimeSpan took = TimeProvider.System.GetElapsedTime(start);
        HostReply open = await _lab.AskAsync("r-bare", "open", DashboardLab.CustomerViewId);
        HostReply revenue = await _lab.AskAsync("r-bare", "get", "css:#revenue");

        Assert.Equal(0, link.Code);
        Assert.Equal(notIdentified, get);
        Assert.Equal(notIdentified, find);
        Assert.Equal(notIdentified, widget);
        Assert.True(took < TimeSpan.FromSeconds(10), "the not-identified answers took " + took.ToString());
        Assert.Contains(
            _lab.Fixture.RequestLog,
            request => request.Navigation && request.Path is "/" + DashboardLab.PagePath && request.Query.Length is 0);
        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"249,900\"", 0), revenue);
    }
}
