using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// A site in the virtual directory /AcuDemo/: the site map is read there (a tree of folders), the page of a dashboard is
// below the directory, a form screen of the directory reads no site map, and the trust rules hold as at the root. The
// tests of the class share the lab, one after the other: each reads the log from where it starts. A test that needs a
// layer which has read no site map yet starts its own lab: the layer keeps the map it read for the life of the host.
public sealed class AcuuiDashboardVirtualDirectoryTests(AcuuiVirtualDirectoryLab fixture) : IClassFixture<AcuuiVirtualDirectoryLab>
{
    private const string Page = "/AcuDemo/" + DashboardLab.PagePath;

    private readonly LabHost _lab = fixture.Lab;

    private static string Lower(string guid) => guid.ToLowerInvariant();

    // Its own lab: with no site map read yet, the layer probes the screen file in the directory before it reads the map
    // there. In the shared lab a sibling may have read the map first, and a dashboard of a map read opens unprobed.
    [Fact]
    public async Task Open_ADashboardId_GoesToItsPageInTheDirectoryAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(BasePath: "/AcuDemo/"));
        int seen = lab.Fixture.RequestLog.Count;

        HostReply open = await lab.AskAsync("v-id", "open", DashboardLab.CustomerViewId);

        Assert.Equal(
            new HostReply(
                "opened " + DashboardLab.CustomerViewId + " dashboard=p\"" + DashboardLab.CustomerViewTitle + "\" guid=" + Lower(DashboardLab.CustomerViewGuid),
                0),
            open);
        FixtureRequest[] requests = [.. lab.Fixture.RequestLog.Skip(seen)];
        FixtureRequest page = Assert.Single(requests, request => request.Path is Page);
        Assert.True(page.Navigation);
        Assert.Equal("?id=" + Lower(DashboardLab.CustomerViewGuid), page.Query);
        int probe = Array.FindIndex(requests, request => request.Path is "/AcuDemo/Scripts/Screens/DB000031.html" && !request.Navigation);
        int map = Array.FindIndex(requests, request => request.Path == "/AcuDemo/" + DashboardLab.SiteMapPath);
        Assert.InRange(probe, 0, map - 1);
        Assert.DoesNotContain("/" + DashboardLab.SiteMapPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Open_TheUrlOfADashboard_IsBelowTheDirectoryAsync()
    {
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply open = await _lab.AskAsync("v-url", "open", DashboardLab.PagePath + "?id=" + DashboardLab.SecondGuid + "&x=1");

        Assert.Equal(0, open.Code);
        Assert.EndsWith(
            " dashboard=p\"" + DashboardLab.SecondTitle + "\" guid=" + Lower(DashboardLab.SecondGuid) + "; query dropped: a dashboard takes only its id",
            open.Line,
            StringComparison.Ordinal);
        FixtureRequest page = Assert.Single(_lab.Fixture.RequestLog.Skip(seen), request => request.Path is Page);
        Assert.Equal("?id=" + Lower(DashboardLab.SecondGuid), page.Query);
    }

    // The dashboard in the directory is waited for: its rows behind a loader, and a refresh under the request prefix
    // below the directory, which shows no loader.
    [Fact]
    public async Task Refresh_OfADashboardInTheDirectory_IsWaitedForAsync()
    {
        HostReply open = await _lab.AskAsync("v-refresh", "open", DashboardLab.CustomerViewId);
        HostReply cell = await _lab.AskAsync("v-refresh", "get", "css:#grid-OpenOrders tr[data-index=\"0\"] > td:nth-child(2)");
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply act = await _lab.AskAsync("v-refresh", "act", "css:#refresh");
        HostReply refreshed = await _lab.AskAsync("v-refresh", "get", "css:#refreshed");

        Assert.Equal(0, open.Code);
        Assert.Equal(new HostReply("p\"SO000101\"", 0), cell);
        Assert.Equal(0, act.Code);
        Assert.Equal(new HostReply("p\"refresh 1\"", 0), refreshed);
        FixtureRequest refresh = Assert.Single(_lab.Fixture.RequestLog.Skip(seen), request => request.Path.EndsWith("/refresh", StringComparison.Ordinal));
        Assert.Equal("/AcuDemo/ui/dashboard/" + Lower(DashboardLab.CustomerViewGuid) + "/refresh", refresh.Path);
    }

    [Theory]
    [InlineData(DashboardLab.OffOriginId, "dashboard url refused: " + DashboardLab.OffOriginId)]
    [InlineData(DashboardLab.DuplicateId, "site map holds 2 dashboards for " + DashboardLab.DuplicateId)]
    [InlineData("DBNONE01", "no screen or dashboard for DBNONE01")]
    public async Task Open_AnIdTheSiteMapCannotOpen_IsRefusedAsync(string id, string line)
    {
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply open = await _lab.AskAsync("v-bad-" + id, "open", id);

        Assert.Equal(new HostReply(line, 3), open);
        Assert.DoesNotContain(_lab.Fixture.RequestLog.Skip(seen), request => request.Path.EndsWith(DashboardLab.PagePath, StringComparison.Ordinal));
    }

    // A form screen of the directory is served, so the site map is not read for it, and its answer names no dashboard.
    [Fact]
    public async Task Open_AFormScreenOfTheDirectory_ReadsNoSiteMapAsync()
    {
        int seen = _lab.Fixture.RequestLog.Count;

        HostReply open = await _lab.AskAsync("v-form", "open", "VD301000");

        Assert.Equal(0, open.Code);
        Assert.StartsWith("opened VD301000", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("dashboard", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(_lab.Fixture.RequestLog.Skip(seen), request => request.Path.EndsWith(DashboardLab.SiteMapPath, StringComparison.Ordinal));
        Assert.Equal(1, _lab.Fixture.RequestLog.Skip(seen).Count(request => request.Path is "/AcuDemo/Scripts/Screens/VD301000.html" && !request.Navigation));
    }
}
