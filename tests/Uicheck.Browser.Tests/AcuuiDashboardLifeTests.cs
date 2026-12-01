using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A dashboard across the life of its page, each in a lab of its own: cache gives the answer of the core on it; after a
// restart of the browser the reopened page, which drops its query in place again, is known again from the URL its
// document was loaded with; a page closed while a read waits for the dashboard fails the read as a screen does.
public sealed class AcuuiDashboardLifeTests
{
    private const string OrderCell = "css:#grid-OpenOrders tr[data-index=\"0\"] > td:nth-child(2)";

    // The lines of the core for a read whose page closed under it: seen closed, or failed before the core saw the close.
    private static readonly string[] _closedLines = ["browser closed: run the command again", "command failed: get"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The longest a restart of the browser the test asks for may take: a restart that hangs fails the test instead of
    // holding the run.
    private static readonly TimeSpan _restartBound = TimeSpan.FromSeconds(60);

    // Restarts the browser of the lab, within the bound.
    private static async Task<bool> RestartBrowserAsync(LabHost lab)
    {
        bool restarted = await lab.Browser.RestartAsync(Ct).WaitAsync(_restartBound, TimeProvider.System, Ct);
        return restarted;
    }

    // The head of the answer of the first command after the browser went away: the page of the dashboards reopened.
    private static string Restarted(LabHost lab) =>
        "browser restarted: reopened " + lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority) + "/" + DashboardLab.PagePath + ", marks lost; ";

    private static string Lower(string guid) => guid.ToLowerInvariant();

    // The queries the navigations to the page of the dashboards came with, in their order.
    private static string[] PageQueries(LabHost lab) =>
        [.. lab.Fixture.RequestLog.Where(request => request.Navigation && request.Path is "/" + DashboardLab.PagePath).Select(request => request.Query)];

    // The profile has a build of its own (the core's), which the page of the dashboards does not show: the answer is
    // the core's, with the build of the server and no hint of the layer.
    [Fact]
    public async Task Cache_OnADashboard_IsTheAnswerOfTheCoreAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        HostReply open = await lab.AskAsync("c", "open", DashboardLab.CustomerViewId);

        HostReply cache = await lab.AskAsync("c", "cache");

        Assert.Equal(0, open.Code);
        Assert.StartsWith("build=p\"b1\" page=", cache.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("hints:", cache.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(lab.Fixture.RequestedPaths, path => path.Contains("/ui/wrappers/", StringComparison.Ordinal));
    }

    // The browser goes away; the next read reopens the page with the query it was loaded with, the page drops it again
    // at once, and the read still waits for the rows of the dashboard (late by 3 s): the layer knew the dashboard again
    // from the navigation entry of the document.
    [Fact]
    public async Task BrowserRestarted_OnADashboard_KnowsTheDashboardAgainAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        HostReply open = await lab.AskAsync("r", "open", DashboardLab.CustomerViewId);
        await lab.Fixture.SetDashboardDelayAsync(TimeSpan.FromSeconds(3));

        lab.Counting!.Gone();
        HostReply cell = await lab.AskAsync("r", "get", OrderCell);
        HostReply state = await lab.AskAsync("r", "get", "css:#query-state");

        string restarted = Restarted(lab);
        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply(restarted + "p\"SO000101\"", 0), cell);
        Assert.Equal(new HostReply("p\"query dropped\"", 0), state);
        string query = "?id=" + Lower(DashboardLab.CustomerViewGuid);
        Assert.Equal([query, query], PageQueries(lab));
        Assert.Equal(1, lab.Counting.Restarts);
    }

    // A read that waits for a screen that never builds itself, and a read that waits for the pending request of a
    // dashboard: the browser goes away under each, 5 s into the wait of 20 s, which closes their pages. Both fail as a
    // command whose page closed under it (exit 3; never ready, never not ready), and the next command of the session
    // works. Which of the core's lines for a closed page comes depends on when the core sees the close (the page
    // marked dead or not yet), so the test asks for the exit and the kind of line, not for one line.
    [Fact]
    public async Task PageClosed_WhileAReadWaitsForTheDashboard_FailsTheReadAsAScreenDoesAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        lab.Fixture.ScreenBuildDelay = TimeSpan.FromSeconds(60);
        HostReply screenOpen = await lab.AskAsync("s", "open", "LD301000");
        Task<HostReply> screenRead = lab.AskAsync("s", "get", "css:#edOrder-CustomerName");
        await Task.Delay(5000, Ct);
        Assert.True(await RestartBrowserAsync(lab));
        HostReply screen = await screenRead;
        lab.Fixture.ScreenBuildDelay = TimeSpan.FromMilliseconds(1500);

        HostReply open = await lab.AskAsync("d", "open", DashboardLab.CustomerViewId);
        Assert.True(open.Code is 0, open.Line);
        await lab.Fixture.StickDashboardsAsync();
        HostReply act = await lab.AskAsync("d", "act", "css:#refresh");
        Task<HostReply> read = lab.AskAsync("d", "get", "css:#refreshed");
        await Task.Delay(5000, Ct);
        Assert.True(await RestartBrowserAsync(lab));
        HostReply dashboard = await read;
        await lab.Fixture.ResetSwitchesAsync();
        HostReply after = await lab.AskAsync("d", "get", "css:#revenue");

        Assert.Equal(4, screenOpen.Code);
        Assert.Equal(0, act.Code);
        Assert.Equal(screen.Code, dashboard.Code);
        Assert.All([screen, dashboard], reply =>
        {
            Assert.Equal(3, reply.Code);
            Assert.Contains(reply.Line, _closedLines, StringComparer.Ordinal);
        });
        Assert.Equal(0, after.Code);
        Assert.EndsWith("p\"249,900\"", after.Line, StringComparison.Ordinal);
    }

    // The browser goes away just before a read of a dashboard: the core reopens the page with the query it was loaded
    // with, and the read waits for the reopened dashboard as for one opened.
    [Fact]
    public async Task PageClosed_JustBeforeAReadOfTheDashboard_TheReadReopensItAndWaitsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        HostReply open = await lab.AskAsync("b", "open", DashboardLab.CustomerViewId);

        Assert.True(await RestartBrowserAsync(lab));
        HostReply cell = await lab.AskAsync("b", "get", OrderCell);

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply(Restarted(lab) + "p\"SO000101\"", 0), cell);
    }

    // The browser goes away; the page of a dashboard whose data comes late from a request that begins while the document
    // loads, with no loader, is reopened. The layer did not see that request begin, so the read waits for the page to be
    // quiet on the network before it trusts its count: it reads the data, not the placeholder.
    [Fact]
    public async Task BrowserRestarted_OnADashboardWhoseDataComesLateWithNoLoader_TheReadWaitsForTheDataAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        await lab.Fixture.SetDashboardDelayAsync(TimeSpan.FromSeconds(3));
        HostReply open = await lab.AskAsync("l", "open", DashboardLab.PagePath + "?id=" + DashboardLab.SlowGuid);
        HostReply before = await lab.AskAsync("l", "get", "css:#early");

        lab.Counting!.Gone();
        HostReply after = await lab.AskAsync("l", "get", "css:#early");

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"early done\"", 0), before);
        Assert.Equal(new HostReply(Restarted(lab) + "p\"early done\"", 0), after);
        Assert.Equal(1, lab.Counting.Restarts);
    }

    // The browser goes away; the reopened page of a dashboard holds a request open for as long as it lives, outside the
    // request prefixes. The layer follows the reopened page from before its navigation, so it trusts its count, and the
    // request it does not count holds nothing: the read is ready.
    [Fact]
    public async Task BrowserRestarted_OnADashboardThatHoldsARequestOpenOutsideThePrefixes_IsReadyAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true);
        HostReply open = await lab.AskAsync("p", "open", DashboardLab.PagePath + "?id=" + DashboardLab.PollGuid);

        lab.Counting!.Gone();
        HostReply after = await lab.AskAsync("p", "get", "css:#poll");

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply(Restarted(lab) + "p\"ready\"", 0), after);
    }
}
