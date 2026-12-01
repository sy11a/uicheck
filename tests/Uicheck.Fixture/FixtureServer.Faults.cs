namespace Uicheck.Fixture;

// The fault switches of the feedback loop as members; FaultSwitches holds them and serves their control
// routes. ResetSwitchesAsync (POST /__reset) turns every one off.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The time GET /__stall takes before it answers its page: zero (at once) unless a test or POST /__stall?seconds=N
    /// sets it.
    /// </summary>
    public TimeSpan StallDelay
    {
        get => _faults.StallDelay;
        set => _faults.StallDelay = value;
    }

    /// <summary>
    /// From now on the page of the screen answers 500 (/screen/&lt;id&gt; and /Scripts/Screens/&lt;id&gt;.html); the
    /// route is POST /__screen-500/&lt;id&gt;.
    /// </summary>
    public Task FailScreenAsync(string screenId)
    {
        _faults.FailScreen(screenId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// After that many more screen page requests (0: now) the login is lost: the sessions end and every screen page
    /// redirects to /__login/home, until a new login at /__login/auto or a reset. The route is POST /__lose-login?after=N.
    /// </summary>
    public Task LoseLoginAsync(int afterRequests = 0)
    {
        _faults.LoseLogin(afterRequests);
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on FV301000 shows the description of Ship Via (UPS Ground); its load answer
    /// (/api/screen/FV301000/load, fetched on every load) still carries the code (UPSGROUND). The route is POST
    /// /__selector-description.
    /// </summary>
    public Task ShowSelectorDescriptionAsync()
    {
        _faults.ShowSelectorDescription();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on TS301000 shows Ship Via (edShipping-ShipVia) on the tab Totals instead of Shipping; the wrapper does
    /// not change. The route is POST /__move-field.
    /// </summary>
    public Task MoveFieldAsync()
    {
        _faults.MoveField();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on TS301000 shows Ship Via on the tab Totals (edTotals-ShipVia) with a new value (UPS-2DAY), and keeps a
    /// stale copy with the old value (FEDEX-GROUND) on Shipping under the old id (edShipping-ShipVia); the wrapper does
    /// not change. The route is POST /__move-field-stale.
    /// </summary>
    public Task MoveFieldStaleAsync()
    {
        _faults.MoveFieldStale();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on the Save button of TB301000 posts to the route of Hold. The route is POST /__swap-action.
    /// </summary>
    public Task SwapActionAsync()
    {
        _faults.SwapAction();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on External Ref of FV301000 is EXT-1 on the odd loads of the page and EXT-2 on the even ones, counted
    /// from here. A load is a page load of the browser (Sec-Fetch-Mode navigate, Sec-Fetch-Dest document); any other GET
    /// of the page counts nothing and shows EXT-1. The route is POST /__alternate.
    /// </summary>
    public Task AlternateValueAsync()
    {
        _faults.AlternateValue();
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on Customer Order of FV301000 shows PO-00 at load and PO-77 that long later (in the page). The route is
    /// POST /__turn-late?ms=N.
    /// </summary>
    public Task TurnValueLateAsync(TimeSpan after)
    {
        _faults.TurnValueLate(after);
        return Task.CompletedTask;
    }

    /// <summary>
    /// From now on the save of TB301000 applies the fields it posts (a reload shows them), then cuts its connection
    /// before any answer; the toolbar posts the edited fields with its command. The route is POST /__cut-save.
    /// </summary>
    public Task CutSaveAnswerAsync()
    {
        _faults.CutSaveAnswer();
        return Task.CompletedTask;
    }
}
