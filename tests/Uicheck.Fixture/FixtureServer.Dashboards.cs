namespace Uicheck.Fixture;

// The switches of the site map and the page of the dashboards (DashboardScreen, held by FaultSwitches) as members;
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

    /// <summary>
    /// From now on the data answers of the dashboards (the rows of a grid widget, a refresh) take the given time, and a
    /// grid a dashboard fills by a timer is filled that long after the build. The route is POST /__dashboard-delay?ms=N.
    /// </summary>
    public Task SetDashboardDelayAsync(TimeSpan delay)
    {
        _faults.SetDashboardDelay(delay);
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on the data answers of the dashboards never come: each is held until its page goes away. The route is
    /// POST /__dashboard-stuck.
    /// </summary>
    public Task StickDashboardsAsync()
    {
        _faults.StickDashboards();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on GET &lt;root&gt;__late-total (the late value of the tile Late Total) takes the given time. The route
    /// is POST /__late-total-ms?ms=N.
    /// </summary>
    public Task SetLateTotalDelayAsync(TimeSpan delay)
    {
        _faults.SetLateTotalDelay(delay);
        return Task.CompletedTask;
    }
}
