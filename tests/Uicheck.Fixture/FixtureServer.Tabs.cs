namespace Uicheck.Fixture;

// The tabs lab: a page whose links and buttons open new tabs and popup windows of every kind a site opens, close them,
// and navigate in place, for the tabs of a session. Its pages are served by TabsLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the tabs lab: #who shows "main", #count a number #bump raises by one. The links #link-blank (target
    /// _blank) and #link-noopener (target _blank, rel noopener) open TabsChildPath?n=blank and ?n=noopener in a new tab.
    /// The buttons: #open does window.open(TabsChildPath?n=open); #named does window.open(TabsChildPath?n=named,
    /// "lab-popup"), so a second click reuses that window; #empty does window.open(""); #self-closing opens
    /// TabsClosesPath; #close-me closes the window it is in; #hang opens TabsHangPath; #replace replaces the page in place
    /// with TabsChildPath?n=replaced; #ten opens TabsChildPath?n=p0 to ?n=p9 at once; #noisy opens TabsNoisyPath; #ping
    /// asks TabsPingPath?from=main; #slow opens TabsSlowClosePath; #churn opens TabsBriefPath?n=c1 to ?n=c24, one every 150 ms, and closes every other one
    /// itself 200 ms after it opened it (#churned shows "done" after the last).
    /// </summary>
    public const string TabsPath = "/__tabs";

    /// <summary>
    /// A page of a new tab: #who shows "child " and its n (letters and digits, at most 16, else "x"); #close-me closes the
    /// window it is in; #ping asks TabsPingPath?from=child.
    /// </summary>
    public const string TabsChildPath = TabsPath + "/child";

    /// <summary>
    /// A popup that closes itself once it loaded: #who shows "closes".
    /// </summary>
    public const string TabsClosesPath = TabsPath + "/closes";

    /// <summary>
    /// A popup whose response never finishes: the headers and the start of the document come at once, the rest never
    /// (the server holds the response for a minute at most, or until the browser goes away), so its document never
    /// loads.
    /// </summary>
    public const string TabsHangPath = TabsPath + "/hang";

    /// <summary>
    /// A popup that makes its own request and logs errors to the console: TabsNoisyError as soon as its script runs; it
    /// asks TabsPingPath?from=noisy and reads the answer, then logs TabsNoisyLateError and #pinged shows "yes". Every
    /// request of the lab reads its answer.
    /// </summary>
    public const string TabsNoisyPath = TabsPath + "/noisy";

    /// <summary>
    /// A page that replaces itself in place with TabsChildPath?n=replaced as soon as it runs.
    /// </summary>
    public const string TabsRedirectPath = TabsPath + "/redirect";

    /// <summary>
    /// A popup of the churn of the tabs lab: it closes itself 300 ms after it loaded; #who shows "brief " and its n.
    /// </summary>
    public const string TabsBriefPath = TabsPath + "/brief";

    /// <summary>
    /// A popup whose #go asks /__hold (answered after a minute, or never once the page went) and closes the window 1.5 s
    /// later, while that request is still on its way: #who shows "slowclose".
    /// </summary>
    public const string TabsSlowClosePath = TabsPath + "/slowclose";

    /// <summary>
    /// A JSON request of the tabs lab: {"pong":"&lt;from&gt;"} (letters and digits, at most 16, else "x").
    /// </summary>
    public const string TabsPingPath = TabsPath + "/ping";

    /// <summary>
    /// The text the noisy popup logs to the console as an error as soon as its script runs.
    /// </summary>
    public const string TabsNoisyError = "noisy popup error";

    /// <summary>
    /// The text the noisy popup logs to the console as an error once its ping answered, just before #pinged shows "yes".
    /// </summary>
    public const string TabsNoisyLateError = "noisy popup late error";

    /// <summary>
    /// A page that starts a dedicated worker (TabsWorkerScriptPath); the worker asks TabsPingPath?from=worker, reads the
    /// answer and tells the page, and #worked shows "yes".
    /// </summary>
    public const string TabsWorkerPath = TabsPath + "/worker";

    /// <summary>
    /// The script of the worker of TabsWorkerPath.
    /// </summary>
    public const string TabsWorkerScriptPath = TabsPath + "/worker.js";
}
