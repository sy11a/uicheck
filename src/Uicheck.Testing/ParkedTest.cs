using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

[assembly: CLSCompliant(true)]

namespace Uicheck.Testing;

/// <summary>
/// The base of a parked test: a check the agent parked turns into an NUnit test that drives
/// the page of a site through Playwright. Each helper replays one step
/// of the journal with the same work and the same answer line as the command of the host;
/// a step whose command would not exit 0 fails the test with that line.
/// </summary>
[CLSCompliant(false)]
public abstract class ParkedTest : PageTest
{
    /// <summary>
    /// The environment variable that names the site instead of <see cref="Site"/>.
    /// </summary>
    public const string SiteVariable = "UICHECK_SITE";

    // The line of a helper that runs before the page was opened.
    private const string NoPage = "no page: OpenAsync comes first";

    // The time between two snapshots of a tree step that are not yet equal to the baseline.
    private static readonly TimeSpan _treePoll = TimeSpan.FromMilliseconds(100);

    private ParkedSite? _site;

    // The page the last open of the test went to: a new test has a new page.
    private IPage? _opened;

    // The tabs of the context of the test since its first open, as the session of the host keeps
    // them: each with its own net table, recorded as the net of the host records the requests of
    // a tab, and the current one the steps work on.
    private TabList? _tabs;

    // The page of the test the tabs started with.
    private IPage? _recorded;

    // The trace of the test; null when the run asked for none.
    private ParkedTrace? _trace;

    /// <summary>
    /// The name of the site profile the parked test runs against.
    /// </summary>
    protected abstract string Site { get; }

    /// <summary>
    /// The options of the context of the test: the state of the login of the site, read at
    /// run time from the state directory of the user and never written anywhere else.
    /// Video and HAR stay off; tracing is off unless <c>uicheck run</c> names its trace directory
    /// in <c>UICHECK_TRACE_DIR</c> (see <see cref="TraceSetUpAsync"/>).
    /// </summary>
    /// <returns>The options of the context.</returns>
    public override BrowserNewContextOptions ContextOptions()
    {
        ParkedSite site = ParkedSite.Load(SiteNameOf());
        _site = site;
        _opened = null;

        // The tabs of the previous test hold their answers: none of them stays reachable.
        _tabs = null;
        _recorded = null;

        StorageStateUse use = StorageState.TryOpenForUse(site.Paths);
        if (use.Status is StorageStateStatus.Refused)
        {
            // The line of the reader holds the path of the file: it never leaves here.
            throw ParkedSite.Failed("login state refused: run uicheck login " + site.Profile.Name);
        }

        if (use.Status is not StorageStateStatus.Ready || use.Json is null)
        {
            throw ParkedSite.Failed(LoginProbe.Expired(site.Profile).Line);
        }

        if (site.IsForAnotherSite(use.Json))
        {
            // The line holds the name of the site only: no domain of a cookie, no path.
            throw ParkedSite.Failed("login state is for another site: run uicheck login " + site.Profile.Name);
        }

        return new BrowserNewContextOptions { StorageState = use.Json };
    }

    /// <summary>
    /// The options of the launch of the browser of the worker. When <c>UICHECK_TRACE_DIR</c>
    /// is set and not empty, Playwright writes the live trace of a context (its
    /// <c>.trace</c>, its <c>.network</c> with the headers and the cookies, its
    /// <c>resources/</c>) into <c>&lt;run&gt;/live</c>, the directory beside the trace
    /// directory. The trace directory must be exactly <c>&lt;state&gt;/runs/&lt;run&gt;/traces</c>
    /// of the site, with a run name for <c>&lt;run&gt;</c>; the live directory is made for the
    /// user alone and checked like the trace directory, else the test fails with
    /// <c>trace dir refused</c>. When the variable is not set, the options
    /// stay those of Playwright for the trace. In every case Chromium is launched without the
    /// variables of the desktop, exactly as the host launches it (see
    /// <see cref="BrowserDesktop"/>): a baseline the host took and the check of a run render
    /// alike, whatever desktop the process runs in. Before the options are given, the engine of
    /// the check of a frame is registered with the driver, as the host does.
    /// </summary>
    /// <returns>The options of the launch.</returns>
    public override async Task<BrowserTypeLaunchOptions?> LaunchOptionsAsync()
    {
        BrowserTypeLaunchOptions? options = await base.LaunchOptionsAsync().ConfigureAwait(false);

        // The check of a frame asks with its engine, as in the host: registered with the driver
        // before the browser makes the first context of the test.
        await ParkedTabs.RegisterAsync(this).ConfigureAwait(false);

        // A copy: the options Playwright gives may be shared by every launch of the process.
        // The base gives the options of the runsettings; should it ever give null, the copy
        // starts empty rather than reach into the settings of the test adapter, a type of
        // Playwright.NUnit's own wiring that this package does not take in. Safety does not
        // rest on it: the probe of the trace set-up gates every trace either way.
        BrowserTypeLaunchOptions launch = options is null ? new() : new(options);
        ParkedLaunch.Apply(launch);
        string? live = ParkedTrace.LiveDirectory(() => Loaded().Paths.StateDirectory);
        if (live is not null)
        {
            launch.TracesDir = live;
        }

        return launch;
    }

    /// <summary>
    /// Starts the Playwright trace of the context when <c>UICHECK_TRACE_DIR</c> is set and not
    /// empty; otherwise it does nothing. NUnit runs it after the set-up of
    /// <see cref="PageTest"/>, so the context exists, and before the test. The directory must
    /// be fully qualified, a directory with no link on the way, below the state directory of
    /// the site and, on Unix, the user's alone (Windows has no check of the owner or of the
    /// ACL here); the same holds for <c>&lt;run&gt;/live</c> beside it (see
    /// <see cref="LaunchOptionsAsync"/>). Once per browser, a context with no state proves
    /// with a trace of its own that the browser writes its live trace into
    /// <c>&lt;run&gt;/live</c>: a browser that does not (launched by a fixture that is no
    /// <see cref="ParkedTest"/>, or with other options) fails the test with
    /// <c>trace dir refused</c> before the trace of the test starts. Screenshots and
    /// snapshots are on, sources off.
    /// </summary>
    /// <returns>The task of the set-up.</returns>
    [SetUp]
    public async Task TraceSetUpAsync()
    {
        _trace = null;
        _trace = await ParkedTrace.StartAsync(Context, () => Loaded().Paths.StateDirectory).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops the trace before the context closes: NUnit runs it before the tear-down of
    /// <see cref="PageTest"/>. A test that failed keeps it as
    /// <c>&lt;Class&gt;.&lt;Class&gt;Async.zip</c> in the trace directory, for the user alone;
    /// any other test discards it. A zip that cannot be written changes nothing of the
    /// result of the test and adds only the words <c>trace not written</c> to its output:
    /// so does a failed test whose class or method does not fit the name, or whose class is
    /// a device name of Windows (<c>CON</c>, <c>PRN</c>, <c>AUX</c>, <c>NUL</c>,
    /// <c>COM1</c>-<c>COM9</c>, <c>LPT1</c>-<c>LPT9</c>, in any case). The live trace in
    /// <c>&lt;run&gt;/live</c> is not taken away by the stop, nor by Playwright: a discarded
    /// trace deletes nothing. <c>uicheck run</c> keeps this contract for it:
    /// it makes a fresh run directory below the state directory of the site, for the user
    /// alone (0700), and sets <c>UICHECK_TRACE_DIR=&lt;run&gt;/traces</c>, never
    /// <c>&lt;state&gt;/traces</c> (any other trace directory fails the test with
    /// <c>trace dir refused</c>). After the test process exits (the browsers write until
    /// they close), it deletes <c>&lt;run&gt;/live</c> recursively, whatever the result: a
    /// link is removed itself, never followed, and nothing in it is ever read, listed or
    /// attached. A delete that fails prints one fixed line with no path, and the start of the
    /// next run removes any <c>live</c> left in a run directory.
    /// </summary>
    /// <returns>The task of the tear-down.</returns>
    [TearDown]
    public async Task TraceTearDownAsync()
    {
        ParkedTrace? trace = _trace;
        _trace = null;
        if (trace is null)
        {
            return;
        }

        if (await trace.StopAsync(Context, GetType().Name).ConfigureAwait(false))
        {
            return;
        }

        // A failed test whose zip was not written says so; its result stays its own.
        await TestContext.Out.WriteLineAsync(ParkedTrace.NotWritten).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a page of the site as the open command does. Before the first open of the
    /// test the login of the site is checked, as the host checks it before the first command
    /// of a session.
    /// </summary>
    /// <param name="args">The arguments of the step: the target first.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task OpenAsync(params string[] args)
    {
        ParkedSite site = Loaded();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;

        if (_recorded is null || !ReferenceEquals(_recorded, Page))
        {
            // The probe of the login runs before the first goto: an expired login fails
            // the test with the line of the probe, not with the line of the open.
            Answer? expired = await StepAsync(
                "open",
                async () => await LoginProbe
                    .CheckAsync(Context, site.Profile, SiteLogin.ProbeTimeout, cancellationToken)
                    .ConfigureAwait(false))
                .ConfigureAwait(false);
            if (expired is not null)
            {
                throw ParkedSite.Failed(expired.Line);
            }

            // The recording starts before the first goto: the net of the test sees what
            // the net of the host sees, the requests of the page since it came. The pages the
            // site opens from then on are tabs, as in a session of the host.
            _tabs = ParkedTabs.Start(Context, Page);
            _recorded = Page;
        }

        IPage current = Current();
        TabList? tabs = _tabs;
        Answer answer = await StepAsync(
            "open",
            async () => await ParkedTabs.OpenAsync(current, tabs, site, args, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);

        _opened = Page;
    }

    /// <summary>
    /// Writes the value of an element as the set command does.
    /// </summary>
    /// <param name="args">The arguments of the step: the address, then the value.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task SetAsync(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ParkedSite site = Opened();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "set",
            async () => args.Length < 2
                ? new Answer("set needs a value", ExitCode.Usage)
                : await ElementCommand
                    .RunOnPageAsync(
                        CurrentFrame(),
                        site.Layer,
                        "set",
                        args,
                        reads: false,
                        async resolved => await SetCommand.WriteAsync(resolved, args, site.Layer, cancellationToken).ConfigureAwait(false),
                        cancellationToken)
                    .ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
    }

    /// <summary>
    /// Acts on an element as the act command does.
    /// </summary>
    /// <param name="args">The arguments of the step: the address first.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task ActAsync(params string[] args)
    {
        ParkedSite site = Opened();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "act",
            async () => await ElementCommand
                .RunOnPageAsync(
                    CurrentFrame(),
                    site.Layer,
                    "act",
                    args,
                    reads: false,
                    async resolved => await ActCommand.ClickAsync(resolved, site.Layer, cancellationToken).ConfigureAwait(false),
                    cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
    }

    /// <summary>
    /// Presses a key or a chord as the press command does: on the element of the address,
    /// or on the element that has the focus when the step has no address.
    /// </summary>
    /// <param name="args">The arguments of the step: the key, then maybe the address.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task PressAsync(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ParkedSite site = Opened();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "press",
            async () =>
            {
                if (PressCommand.Usage(args) is { } usage)
                {
                    return usage;
                }

                IFrame frame = CurrentFrame();
                return args.Length is 2
                    ? await ElementCommand
                        .RunOnPageAsync(
                            frame,
                            site.Layer,
                            "press",
                            [args[1], args[0]],
                            reads: false,
                            async resolved => await PressCommand.PressOnAsync(resolved, args[0], cancellationToken).ConfigureAwait(false),
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await PressCommand.PressFocusedAsync(frame, site.Layer, args[0], cancellationToken).ConfigureAwait(false);
            })
            .ConfigureAwait(false);
        Pass(answer);
    }

    /// <summary>
    /// Replays a tab step as the tab command does: a switch to a tab (a tab the site opens is
    /// waited for a moment), a target opened in a new tab, or a tab closed. The tabs are those
    /// of the context of the test, numbered in the order they came since its first open.
    /// </summary>
    /// <param name="args">The words of the step: a tab, new and a target, or close and a tab.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task TabAsync(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ParkedSite site = Opened();
        TabList tabs = _tabs ?? throw ParkedSite.Failed(NoPage);
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "tab",
            async () => await ParkedTabs.RunAsync(tabs, Context, site, args, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
    }

    /// <summary>
    /// Replays a frame step as the frame command does: the current frame of the current tab
    /// becomes the frame of the name (a frame that has not come yet is waited for a moment), and
    /// the later steps of the tab address it.
    /// </summary>
    /// <param name="args">The words of the step: top, #&lt;id&gt; or a frame name of the layer.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task FrameAsync(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ParkedSite site = Opened();
        TabList tabs = _tabs ?? throw ParkedSite.Failed(NoPage);
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "frame",
            async () => await ParkedTabs.FrameAsync(tabs, site, args, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
    }

    /// <summary>
    /// Reads an element as the get command does and asserts that its answer line is the
    /// expected one.
    /// </summary>
    /// <param name="expected">The answer line the journal held.</param>
    /// <param name="args">The arguments of the step: the address first.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task ExpectGetAsync(string expected, params string[] args)
    {
        ParkedSite site = Opened();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "get",
            async () => await ElementCommand
                .RunOnPageAsync(
                    CurrentFrame(),
                    site.Layer,
                    "get",
                    args,
                    reads: true,
                    async resolved => await GetCommand.AnswerAsync(resolved, cancellationToken).ConfigureAwait(false),
                    cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
        Assert.That(answer.Line, Is.EqualTo(expected));
    }

    /// <summary>
    /// Empties the requests of the page as the mark command empties the net of the host:
    /// a net step after it sees the requests since the mark only. Before the first open it
    /// does nothing: the recording starts there.
    /// </summary>
    /// <returns>The task of the step.</returns>
    protected internal Task MarkAsync()
    {
        if (_recorded is not null && ReferenceEquals(_recorded, Page))
        {
            _tabs?.ResetAll(0);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Asserts the requests of the page as the net command lists them: the number of the
    /// matches of the glob, then per listed match the method, the status and, when a value
    /// was given, the value token of the JSON path. The helper waits until at least
    /// <paramref name="count"/> matches have their answer and none is on its way, up to the
    /// wait of the command.
    /// </summary>
    /// <param name="glob">The glob of the path of the requests.</param>
    /// <param name="path">The JSON path in the body of the answers; null for none.</param>
    /// <param name="count">The number of the matches.</param>
    /// <param name="expected">The first matches in the order of the answer.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task ExpectNetAsync(string glob, string? path, int count, params NetExpect[] expected)
    {
        ArgumentNullException.ThrowIfNull(glob);
        ArgumentNullException.ThrowIfNull(expected);

        _ = Opened();
        if (glob.Length is 0)
        {
            throw ParkedSite.Failed(NetCommand.NeedsGlob);
        }

        if (expected.Length > count)
        {
            // A listed match beyond the count would never be asserted.
            throw ParkedSite.Failed("net: more matches expected than the count");
        }

        _ = Current();
        TabList tabs = _tabs ?? throw ParkedSite.Failed(NoPage);
        Tab tab = tabs.Current ?? throw ParkedSite.Failed(NoPage);
        NetRecorder recorder = tab.Net;
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        IReadOnlyList<NetEntry> matches = await StepAsync(
            "net",
            async () => await NetCommand
                .CollectAsync(() => recorder.Entries, glob, count, TimeProvider.System, cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);

        // A tab that went while its requests were read has no result: the step fails as the host
        // answers it.
        ParkedTabs.StillThere(tabs, tab);

        // A table that let its oldest rows go may have lost the very rows the count is of.
        Assert.That(recorder.Dropped, Is.Zero, "net: older rows dropped");
        Assert.That(matches.Count, Is.EqualTo(count), "net: the number of the matches");
        int listed = Math.Min(expected.Length, matches.Count);
        for (int index = 0; index < listed; index++)
        {
            await MatchAsync(index, matches[index], expected[index], path).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asserts that the page is fresh as the cache command without arguments judges it:
    /// exit 0 with <c>stale=no</c>. Any other answer fails the test with its line. A site
    /// with a layer has the read of its frame refused first, as the command refuses it
    /// (see <see cref="CacheCommand.FrameRefusalAsync"/>): no verdict is of a frame that went.
    /// </summary>
    /// <returns>The task of the step.</returns>
    protected internal async Task ExpectFreshAsync()
    {
        ParkedSite site = Opened();
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer answer = await StepAsync(
            "cache",
            async () =>
            {
                IFrame frame = CurrentFrame();
                if (site.Layer is not null
                    && await CacheCommand.FrameRefusalAsync(frame, cancellationToken).ConfigureAwait(false) is { } refused)
                {
                    return refused;
                }

                return await CacheCommand
                    .RunOnPageAsync(frame, site.Profile.Name, site.Profile, site.Layer, cancellationToken)
                    .ConfigureAwait(false);
            })
            .ConfigureAwait(false);
        if (CacheCommand.IsFresh(answer))
        {
            return;
        }

        throw ParkedSite.Failed(answer.Line);
    }

    /// <summary>
    /// Takes the picture of an element as the shot command does and compares it pixel by
    /// pixel with the baseline beside the test, <c>&lt;Name&gt;.&lt;baseline&gt;.verified.png</c>.
    /// The picture is written beside it as <c>&lt;Name&gt;.&lt;baseline&gt;.received.png</c>
    /// and stays there unless the two are the same. <c>&lt;Name&gt;</c> is the simple name
    /// of the type of the test, without its namespace: two fixtures of one name in one
    /// directory share their baselines.
    /// </summary>
    /// <param name="address">The address of the element.</param>
    /// <param name="baseline">The name of the baseline: step&lt;n&gt;.</param>
    /// <param name="sourceFile">The source file of the test: the compiler gives it.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task ExpectShotAsync(
        string address,
        string baseline,
        [CallerFilePath] string sourceFile = "")
    {
        ArgumentNullException.ThrowIfNull(address);

        ParkedSite site = Opened();
        ParkedBaseline files = ParkedBaseline.Of(GetType().Name, baseline, sourceFile, string.Empty, ".png");

        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        byte[]? picture = null;
        Answer answer = await StepAsync(
            "shot",
            async () => await ElementCommand
                .RunOnPageAsync(
                    CurrentFrame(),
                    site.Layer,
                    "shot",
                    [address],
                    reads: true,
                    async resolved =>
                    {
                        // The picture as the shot command takes it: the PNG of the element.
                        picture = await resolved.Locator
                            .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
                            .ConfigureAwait(false);
                        return new Answer("shot", ExitCode.Ok);
                    },
                    cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
        if (picture is null)
        {
            throw ParkedSite.Failed(answer.Line);
        }

        files.WriteReceived(picture);
        if (!files.HasVerified())
        {
            throw ParkedSite.Failed(files.NoBaseline);
        }

        if (files.ShotDifference() is { } difference)
        {
            // The received picture stays for diff-shot and for the operator to accept.
            throw ParkedSite.Failed(difference);
        }

        files.DeleteReceived();
    }

    /// <summary>
    /// Compares the aria snapshot of a region, resolved as the tree command does, with the
    /// baseline beside the test, <c>&lt;Name&gt;.&lt;baseline&gt;.tree.verified.yml</c>. A
    /// missing or different baseline writes the snapshot of the page beside it as
    /// <c>&lt;Name&gt;.&lt;baseline&gt;.tree.received.yml</c>; the text of the page goes into
    /// that file only. Without a baseline the snapshot is taken once the region has settled:
    /// two snapshots 100 ms apart are equal, else the last one within the wait of an
    /// element. An empty baseline fails the test. <c>&lt;Name&gt;</c> is the simple name of
    /// the type of the test, without its namespace: two fixtures of one name in one
    /// directory share their baselines.
    /// </summary>
    /// <param name="address">The address of the region.</param>
    /// <param name="baseline">The name of the baseline: step&lt;n&gt;.</param>
    /// <param name="sourceFile">The source file of the test: the compiler gives it.</param>
    /// <returns>The task of the step.</returns>
    protected internal async Task ExpectTreeAsync(
        string address,
        string baseline,
        [CallerFilePath] string sourceFile = "")
    {
        ArgumentNullException.ThrowIfNull(address);

        ParkedSite site = Opened();
        ParkedBaseline files = ParkedBaseline.Of(GetType().Name, baseline, sourceFile, ".tree", ".yml");
        IFrame frame = CurrentFrame();
        ILocator region = await RegionAsync(site, frame, address).ConfigureAwait(false);
        if (!files.HasVerified())
        {
            string settled = await SettledAsync(region).ConfigureAwait(false);
            await ReadableAsync(frame, address, region).ConfigureAwait(false);
            files.WriteReceived(settled);
            throw ParkedSite.Failed(files.NoBaseline);
        }

        // An empty baseline asserts nothing of the region: it is no baseline.
        string expected = TreeText(files.ReadVerifiedText());
        if (expected.Length is 0)
        {
            throw ParkedSite.Failed("bad baseline: " + files.VerifiedName);
        }

        string? difference = await DifferenceAsync(region, expected).ConfigureAwait(false);
        await ReadableAsync(frame, address, region).ConfigureAwait(false);
        if (difference is { } received)
        {
            files.WriteReceived(received);
            throw ParkedSite.Failed("tree differs: baseline=" + files.Stem);
        }

        files.DeleteReceived();
    }

    // The snapshots of a tree step are taken from a frame that may still be read, as the tree
    // command takes them: one that went, or moved to another origin, while they were taken fails
    // the step with the answer of the tree command: nothing of them is written, and their
    // comparison decides nothing. A frame that loaded another document since its region was
    // checked fails it so too. A check the page does not answer, or that the browser fails,
    // fails the step as a step of the tree command does.
    private static async Task ReadableAsync(IFrame frame, string address, ILocator region)
    {
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        Answer? refusal = await StepAsync(
                "tree",
                async () => await TreeCommand.FrameRefusalAsync(frame, address, region, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
        if (refusal is not { } refused)
        {
            return;
        }

        throw ParkedSite.Failed(refused.Line);
    }

    // The region of a tree step, resolved and waited for as the tree command does.
    private static async Task<ILocator> RegionAsync(ParkedSite site, IFrame frame, string address)
    {
        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        ILocator? region = null;
        Answer answer = await StepAsync(
            "tree",
            async () => await TreeCommand
                .RunOnPageAsync(
                    frame,
                    site.Layer,
                    address,
                    resolved =>
                    {
                        region = resolved.Locator;
                        return Task.FromResult(new Answer("tree", ExitCode.Ok));
                    },
                    cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
        Pass(answer);
        return region ?? throw ParkedSite.Failed(answer.Line);
    }

    // The aria snapshot of the region when it is not equal to the text of the baseline, as
    // it is compared; null when it is. The snapshot is taken again until it is equal, waiting no longer
    // than an element may take to come. Equal is equal: a region that gained a child is
    // different, and no line of the baseline is a pattern.
    private static async Task<string?> DifferenceAsync(ILocator region, string expected)
    {
        long started = TimeProvider.System.GetTimestamp();
        string snapshot = await StepAsync(
                "tree",
                async () => await region.AriaSnapshotAsync(SnapshotOptions(started)).ConfigureAwait(false))
            .ConfigureAwait(false);
        while (!string.Equals(TreeText(snapshot), expected, StringComparison.Ordinal))
        {
            if (await NextSnapshotAsync(region, started).ConfigureAwait(false) is not { } next)
            {
                return snapshot;
            }

            snapshot = next;
        }

        return null;
    }

    // The aria snapshot of a region that has settled: two snapshots one poll apart are
    // equal. When the region does not settle before an element may take to come, the last
    // snapshot is taken.
    private static async Task<string> SettledAsync(ILocator region)
    {
        long started = TimeProvider.System.GetTimestamp();
        string snapshot = await StepAsync(
                "tree",
                async () => await region.AriaSnapshotAsync(SnapshotOptions(started)).ConfigureAwait(false))
            .ConfigureAwait(false);
        while (await NextSnapshotAsync(region, started).ConfigureAwait(false) is { } next)
        {
            if (string.Equals(TreeText(next), TreeText(snapshot), StringComparison.Ordinal))
            {
                return next;
            }

            snapshot = next;
        }

        return snapshot;
    }

    // Waits one poll of a tree step; false when the wait of an element is over, before or
    // after the poll.
    private static async Task<bool> PollAsync(long started)
    {
        if (Remaining(started) <= TimeSpan.Zero)
        {
            return false;
        }

        CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
        await Task.Delay(_treePoll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        return Remaining(started) > TimeSpan.Zero;
    }

    // The part of the wait of an element that is left since the start of the poll.
    private static TimeSpan Remaining(long started) =>
        AddressResolver.ElementWait - TimeProvider.System.GetElapsedTime(started);

    // The text of a tree as it is compared: the line ends are \n, and one line end at the
    // end is no part of it.
    private static string TreeText(string text)
    {
        string unix = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return unix.EndsWith('\n') ? unix[..^1] : unix;
    }

    // A later snapshot of the poll, one poll after the one before it; null when the wait of
    // an element is over, before or after the poll, or ran out while the snapshot was taken,
    // so that the poll ends with the snapshot before it.
    private static async Task<string?> NextSnapshotAsync(ILocator region, long started)
    {
        if (!await PollAsync(started).ConfigureAwait(false))
        {
            return null;
        }

        return await StepAsync(
            "tree",
            async () =>
            {
                try
                {
                    return await region.AriaSnapshotAsync(SnapshotOptions(started)).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    return null;
                }
            })
            .ConfigureAwait(false);
    }

    // The options of an aria snapshot of the region: it waits no longer than the part of the
    // wait of an element that the poll has left; never the wait of Playwright, and at least
    // 1 ms, as 0 would wait for ever. A snapshot is text of the page: it goes into the
    // received file only.
    private static LocatorAriaSnapshotOptions SnapshotOptions(long started) =>
        new() { Timeout = (float)Math.Max(Remaining(started).TotalMilliseconds, 1) };

    // Asserts one listed match: the lines hold the method, the status and the value token
    // only, never the URL, a header or a body.
    private static async Task MatchAsync(int index, NetEntry match, NetExpect expected, string? path)
    {
        string label = "net match " + (index + 1).ToString(CultureInfo.InvariantCulture);
        string method = NetCommand.Method(match.Method);
        Assert.That(method, Is.EqualTo(expected.Method), label + ": method");
        if (match.Pending)
        {
            throw ParkedSite.Failed(label + ": " + method + " pending");
        }

        Assert.That(match.Status, Is.EqualTo(expected.Status), label + ": status");
        if (expected.Value is null)
        {
            return;
        }

        if (path is null)
        {
            throw ParkedSite.Failed(label + ": a value needs a JSON path");
        }

        string value = await StepAsync(
            "net",
            async () => await NetCommand.ValueAsync(match, path, TestContext.CurrentContext.CancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);

        // A body that did not come in was not read: its value meets no expectation, not even
        // one that holds the same word.
        if (string.Equals(value, NetCommand.PendingValue, StringComparison.Ordinal))
        {
            throw ParkedSite.Failed(label + ": " + path + "=" + NetCommand.PendingValue);
        }

        // A value the answer cut shows its start only: it meets no expectation, not even one
        // that holds the same cut token.
        if (NetCommand.IsCut(value))
        {
            throw ParkedSite.Failed(label + ": " + path + " cut");
        }

        Assert.That(value, Is.EqualTo(expected.Value), label + ": " + path);
    }

    // The name of the site: the environment variable when it is set. A set variable that
    // holds no valid name fails the test, so that no step runs against another site; the
    // value never reaches the line.
    private string SiteNameOf()
    {
        string? configured = TestEnvironment.Instance.Variable(SiteVariable);
        if (string.IsNullOrEmpty(configured))
        {
            return Site;
        }

        return SiteName.IsValid(configured) ? configured : throw ParkedSite.Failed("bad site name");
    }

    // The site of the test: the options of the context loaded it.
    private ParkedSite Loaded() => _site ??= ParkedSite.Load(SiteNameOf());

    // The page of the current tab of the test: the page of the test until a tab step switched.
    // A current tab that went while other tabs are open fails the step with the line of the
    // host: no other tab is read in its place.
    private IPage Current()
    {
        TabList? tabs = _tabs;
        return tabs is null || !ReferenceEquals(_recorded, Page) ? Page : ParkedTabs.Current(tabs);
    }

    // The frame the addressed steps of the test resolve in: the current frame of the current tab,
    // the main frame of the page of the test until a frame step switched.
    private IFrame CurrentFrame()
    {
        TabList? tabs = _tabs;
        return tabs is null || !ReferenceEquals(_recorded, Page) ? Page.MainFrame : ParkedTabs.CurrentFrame(tabs);
    }

    // The site of a test whose page was opened.
    private ParkedSite Opened()
    {
        ParkedSite site = Loaded();
        if (_opened is null || !ReferenceEquals(_opened, Page))
        {
            throw ParkedSite.Failed(NoPage);
        }

        return site;
    }

    // A step whose command would not exit 0 fails the test with its answer line.
    private static void Pass(Answer answer)
    {
        if (answer.Code is ExitCode.Ok)
        {
            return;
        }

        throw ParkedSite.Failed(answer.Line);
    }

    // Runs one step: a failure of the browser, of the layer or of any other code fails the
    // test with the line the host gives for it, never with the text of the exception. The
    // stop of the test and the results of NUnit itself pass as they are. Internal, not private,
    // for Uicheck.Testing.Tests alone: a test gives it a step that throws a plain exception,
    // which no step of a fixed layer can be made to throw.
    internal static async Task<T> StepAsync<T>(string command, Func<Task<T>> step)
    {
        string line;
        try
        {
            return await step().ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            line = "timeout: " + command;
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException and not ResultStateException)
        {
            line = "command failed: " + command;
        }

        throw ParkedSite.Failed(line);
    }
}
