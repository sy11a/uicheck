namespace Uicheck.Fixture;

// The switches of the site map of the dashboards (DashboardScreen, held by FaultSwitches) as members;
// ResetSwitchesAsync (POST /__reset) turns every one off.
public sealed partial class FixtureServer
{
    /// <summary>
    /// From the next read on, the site map lists DBLATE01 (DashboardLab.LateId) as a dashboard. The route is POST
    /// /__sitemap-add.
    /// </summary>
    public Task AddLateDashboardAsync()
    {
        _faults.AddLateDashboard();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From the next read on, the site map lists SO301000 (DashboardLab.ScreenId), a screen the site serves, also as the
    /// dashboard DashboardLab.ShadowGuid. The route is POST /__sitemap-shadow.
    /// </summary>
    public Task ShadowScreenAsync()
    {
        _faults.ShadowScreen();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on the site map answers 500. The route is POST /__sitemap-500.
    /// </summary>
    public Task FailSiteMapAsync()
    {
        _faults.FailSiteMap();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on the site map is padded to 8 MiB + 1 byte (DashboardLab.BigSiteMapBytes), still JSON, and sent without
    /// a length. The route is POST /__sitemap-big.
    /// </summary>
    public Task PadSiteMapAsync()
    {
        _faults.PadSiteMap();
        return Task.CompletedTask;
    }
}
