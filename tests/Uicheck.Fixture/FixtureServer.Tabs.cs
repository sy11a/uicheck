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
    /// asks TabsPingPath?from=main; #slow opens TabsSlowClosePath; #churn opens TabsBriefPath?n=c1 to ?n=c24, one every
    /// 150 ms, and closes every other one itself 200 ms after it opened it; after the last it closes, every 250 ms, any of
    /// them still open, and #churned shows "done" once all of them report closed.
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

    /// <summary>
    /// A page for the probe of the login that opens popups: as soon as its script runs it opens TabsProbePopupPath?n=plain,
    /// ?n=noopener (with the feature noopener) and ?n=parent, which opens ?n=grand itself, each with the run of the page
    /// (r, a number it draws). It asks TabsProbeSeenPath until all four of its run said their document loaded (#seen
    /// shows what the fixture said), and only then shows #signed-in: every popup ran in its page while the probe page was
    /// still open and not signed in.
    /// </summary>
    public const string TabsProbePath = TabsPath + "/probe";

    /// <summary>
    /// A popup of the probe page: #who shows "probe " and its name (letters and digits, at most 16, else "x"); once its
    /// document loaded it tells TabsProbeLoadedPath its name and run. The one named parent opens
    /// TabsProbePopupPath?n=grand with its own run.
    /// </summary>
    public const string TabsProbePopupPath = TabsPath + "/probepopup";

    /// <summary>
    /// The names of the popups of a run of the probe page (?r=) that told a fixture their document loaded, sorted, each
    /// once, joined by spaces, as plain text. The runs are drawn at random, so the fixtures of one process never share one.
    /// </summary>
    public const string TabsProbeSeenPath = TabsPath + "/probeseen";

    /// <summary>
    /// A popup of the probe page tells the fixture here that its document loaded (?n= its name, ?r= its run); the answer
    /// is "ok" as plain text.
    /// </summary>
    public const string TabsProbeLoadedPath = TabsPath + "/probeloaded";

    /// <summary>
    /// A page that floods its own tables: #requests asks TabsPingPath?from=flood TabsFloodRequests times, 16 at a time,
    /// and #flooded shows "done" once every answer is read; #errors logs TabsFloodConsoleErrors console errors ("flood
    /// error 0" and up) at once, then throws TabsFloodPageErrors page errors ("flood page error 1" and up) from timers,
    /// and #errored shows "done" after them.
    /// </summary>
    public const string TabsFloodPath = TabsPath + "/flood";

    /// <summary>
    /// The number of requests the flood page asks.
    /// </summary>
    public const int TabsFloodRequests = 5010;

    /// <summary>
    /// The number of console errors the flood page logs.
    /// </summary>
    public const int TabsFloodConsoleErrors = 1003;

    /// <summary>
    /// The number of page errors the flood page throws.
    /// </summary>
    public const int TabsFloodPageErrors = 2;
}
