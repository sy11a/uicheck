using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;
using Uicheck.Core.Skill;

[assembly: CLSCompliant(true)]

namespace Uicheck.Acuui;

/// <summary>
/// The layer of the Acumatica Modern UI stand: it adds the screen knowledge to the core.
/// </summary>
public sealed class AcuuiLayer : IHostLayer, ISkillSection, IParkLayer, IPageListener
{
    // The section of the layer in the skill.
    private static readonly string _skillSection =
        SkillFile.Resource(typeof(AcuuiLayer), "Uicheck.Acuui.SKILL.md");

    // The time the pattern of a bundle may take: the text comes from the page.
    private static readonly TimeSpan _hashTimeout = TimeSpan.FromSeconds(1);

    // The largest body of a wrapper the layer reads.
    private const int MaxWrapperBytes = 4 * 1024 * 1024;

    // The largest body of a page the layer reads for the build of the server.
    private const int MaxPageBytes = 4 * 1024 * 1024;

    // The number of the script srcs of a page the layer reads, and the length of each.
    private const int MaxScripts = 500;
    private const int MaxScriptSource = 2048;

    // The time a screen may take to build itself after its page loaded, and the pause
    // before the page is asked again after a wait that failed.
    internal static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan ReadyRetry = TimeSpan.FromMilliseconds(100);

    // The poll of the wait for a screen: an interval, not the animation frames, which a
    // page in the background may not get.
    internal const float ReadyPollMilliseconds = 100;

    // The wrappers of the screens, for the life of the host.
    private readonly WrapperCache _wrappers = new();

    // The candidates of the layer: the base table, the overlay of its site and the build of each
    // page, all its own, so that two layers of one process never share them.
    private readonly Candidates _candidates;

    // The open targets of the layer that need the site: the probe of a screen and the site map.
    private readonly OpenTargets _targets;

    // The dashboard each page shows.
    private readonly DashboardWatches _dashboards;

    /// <summary>
    /// Initializes a new instance of the <see cref="AcuuiLayer"/> class on the clock of the
    /// system, without the environment of a host: the layer reads the base table of the markers
    /// alone, no overlay of a site. For the tests; a host takes the environment, for the
    /// overlay of its site.
    /// </summary>
    internal AcuuiLayer()
        : this(TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AcuuiLayer"/> class without the environment
    /// of a host: the layer reads the base table of the markers alone, no overlay of a site. For
    /// the tests; a host takes the environment, for the overlay of its site.
    /// </summary>
    /// <param name="timeProvider">The clock of the age of the site map the layer keeps.</param>
    internal AcuuiLayer(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _candidates = new Candidates(environment: null);
        _targets = new OpenTargets(timeProvider);
        _dashboards = new DashboardWatches(_targets, _candidates);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AcuuiLayer"/> class.
    /// </summary>
    /// <param name="environment">The environment of the process that hosts the layer: the
    /// overlay of a site is read out of its config directory.</param>
    /// <param name="timeProvider">The clock of the age of the site map the layer keeps.</param>
    public AcuuiLayer(IUserEnvironment environment, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _candidates = new Candidates(environment);
        _targets = new OpenTargets(timeProvider);
        _dashboards = new DashboardWatches(_targets, _candidates);
    }

    // The line of a layer that is asked about a page before it has a site.
    internal const string NoSite = "the layer has no site";

    // The line of a layer that is given a profile on another origin than its site.
    private const string OtherSite = "the layer serves another site";

    // The name the layer gives the frame of the shell that shows the screen: the shell shows
    // the screen in the frame element with the id main. The answers the layer reads there say
    // the frame by this name.
    internal const string MainFrameName = "main";

    // The note of an answer that was read in the frame of the tab, not in the main document of
    // the page: it names the frame as the layer knows it.
    private const string FrameNoteSuffix = " (in frame " + MainFrameName + ")";

    // The base URL of the site, from the profile the layer starts with; null until then.
    // Only a page on its origin is a screen of the layer: a page elsewhere gets no fetch and
    // no build.
    private Uri? _site;

    // The name of the layer: the site profile picks it with "layer: acuui".
    public string Name => "acuui";

    /// <inheritdoc/>
    public bool ForSite(SiteProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Uri? kept = Interlocked.CompareExchange(ref _site, profile.BaseUrl, comparand: null);
        bool taken = kept is null || SiteOrigin.Same(kept, profile.BaseUrl);
        if (taken)
        {
            // The table of the markers of the layer reads the overlay of the site under the name
            // the layer pinned with its first profile: a second profile of the origin under
            // another name refuses, so one layer never quietly switches to another site's
            // overlay. When the origin matches but the name differs, the origin stays pinned
            // to the first name; only the table refuses the profile.
            taken = _candidates.ForSite(profile.Name);
        }

        return taken;
    }

    /// <inheritdoc/>
    public string SkillSection => _skillSection;

    /// <inheritdoc/>
    public string? AnswerRefusal(string addr)
    {
        ArgumentNullException.ThrowIfNull(addr);

        // View.Field, View[n].Field, a widget address or a bare view or grid name; else an action name.
        return ScreenAddress.Parse(addr) is not null
            || DashboardWatches.IsWidgetAddress(addr)
            || IsActionName(addr)
            ? null
            : "acuui takes View.Field, View[n].Field, Widget[...], a grid name or an action name";
    }

    // Tells whether the text is an action name of an answer: [A-Za-z_][A-Za-z0-9_]*, at most 128.
    private static bool IsActionName(string text)
    {
        if (text.Length is 0 or > 128 || !(char.IsAsciiLetter(text[0]) || text[0] is '_'))
        {
            return false;
        }

        foreach (char character in text)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public bool NamesAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // View.Field, View[n].Field or a bare view or grid name; a widget address of a dashboard.
        return ScreenAddress.Parse(text) is not null
            || DashboardWatches.IsWidgetAddress(text);
    }

    /// <summary>
    /// The selector of the frame elements of a frame name of the layer: the shell of the
    /// stand shows the screen in the frame element with the id <c>main</c>, and the name
    /// <c>main</c> answers its selector. Any other name is not one of the layer.
    /// </summary>
    /// <param name="name">The name of the frame, as the agent typed it.</param>
    /// <returns>The selector of the frame elements of the shell; null for any other name.</returns>
    public string? FrameSelector(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Equals(name, MainFrameName, StringComparison.Ordinal) ? "iframe#main" : null;
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public IReadOnlyList<IHostCommand> Commands(IHostBrowser host) => [new AcuuiMapCommand(host, this)];

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<AddressResolution?> ResolveAsync(
        IPage page,
        string command,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await ResolveAsync(page.MainFrame, command, text, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<AddressResolution?> ResolveAsync(
        IFrame frame,
        string command,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            // A widget address is the layer's whatever page is open: a malformed one is refused
            // and never becomes a find of the core. The widget is read from the page, not from
            // the screen document of the frame: its answers carry no note of a frame.
            if (await _dashboards.WidgetAsync(frame.Page, command, text, Volatile.Read(ref _site), cancellationToken).ConfigureAwait(false) is { } widget)
            {
                return widget;
            }

            AddressResolution? resolved = await ResolveOfAsync(frame, command, text, cancellationToken).ConfigureAwait(false);
            return resolved is null ? null : Noted(resolved, frame);
        }
        catch (InvalidOperationException exception) when (Candidates.IsRefusal(exception))
        {
            // The table of the markers of the layer does not load: every read of the layer
            // that takes the table is refused with the file, the reason and the line, as a
            // file of the sites that does not load refuses the reads that take it.
            return Failure(exception.Message, ExitCode.Usage);
        }
    }

    // The address of the layer a command names: the field, the cell, the bare word or the
    // tab of a screen. The widget addresses are resolved before this, unnoted.
    private async Task<AddressResolution?> ResolveOfAsync(
        IFrame frame,
        string command,
        string text,
        CancellationToken cancellationToken)
    {
        // A text that is not an address of the layer is never fetched for.
        if (AddressOf(command, text) is not { } address)
        {
            return null;
        }

        // A dashboard has no fields and no wrapper: a field address names nothing on it, and a
        // bare word or an action name is left to the core.
        if (OnDashboardPath(frame.Page))
        {
            return address.Field is null
                ? null
                : Failure("unknown field: " + text + " (a dashboard has no fields; use Widget[...])", ExitCode.CheckFalse);
        }

        if (SiteScreen(frame) is not (Uri site, string screen, Uri url))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ScreenWrapper? wrapper = await WrapperAsync(frame, url, site, screen, cancellationToken)
            .ConfigureAwait(false);
        if (wrapper is null && address.Field is not null)
        {
            return Failure("no wrapper for " + screen, ExitCode.Unavailable);
        }

        if (address.Field is null)
        {
            // A bare word may be page text: what the layer does not know, the core path answers.
            return await ScreenTabs.BareAsync(frame, command, text, address.View, wrapper, _candidates, cancellationToken).ConfigureAwait(false);
        }

        if (wrapper is null)
        {
            return null;
        }

        if (address.Row is { } row)
        {
            return await ScreenField
                .CellAsync(frame, command, text, address.View, row, address.Field, address.Message, wrapper, _candidates, cancellationToken)
                .ConfigureAwait(false);
        }

        return await ScreenField
            .FieldAsync(frame, command, text, address.View, address.Field, address.Message, wrapper, cancellationToken)
            .ConfigureAwait(false);
    }

    // The address of the layer a text is: a screen address, or for act an action name, which
    // may hold more than a view name does (a menu item, CopyPaste@SaveTemplate); null otherwise.
    private static LayerAddress? AddressOf(string command, string text)
    {
        return ScreenAddress.Parse(text)
            ?? (string.Equals(command, "act", StringComparison.Ordinal) && ScreenAddress.IsSafeActionName(text)
                ? new LayerAddress(View: text, Row: null, Field: null)
                : null);
    }

    /// <summary>
    /// The URL of an open target of the layer: a screen id with an optional query
    /// (<c>SO301000?OrderType=SO</c>), or a URL of the shell of the site
    /// (<c>Main?ScreenId=SO301000&amp;OrderType=SO</c>): both open the screen itself,
    /// <c>&lt;base&gt;Scripts/Screens/&lt;id&gt;.html[?query]</c> under the root of the base. The
    /// shell shows the screen in a child frame, which the commands do not see.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>The URL of the screen, or null when the text is not a target of the layer.</returns>
    public Uri? OpenUrl(SiteProfile profile, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Uri site = SiteFor(profile);
        (string Screen, string Query)? target = ScreenAddress.ScreenTarget(text) ?? Shell(site, text);
        return target is (string screen, string query) ? ScreenAddress.ScreenUrl(site, screen, query) : null;
    }

    /// <summary>
    /// The note of the open answer: a URL of the shell opened the screen instead.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>The note for a URL of the shell; null otherwise.</returns>
    public string? OpenNote(SiteProfile profile, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return ScreenAddress.ScreenTarget(text) is null && Shell(SiteFor(profile), text) is not null
            ? ShellNote
            : null;
    }

    /// <summary>
    /// The note of an open of a URL of the shell that opened the screen instead.
    /// </summary>
    internal const string ShellNote = "opened the screen, not the shell";

    /// <summary>
    /// The note of an open of a URL of the shell that opened the shell itself: the commands
    /// read the screen in the frame the shell shows it in.
    /// </summary>
    internal const string ShellOpenNote = "opened the shell, screen in frame " + MainFrameName;

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public void Listen(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        // The dashboard a page shows is known only to a watch that saw the page navigate.
        _dashboards.Listen(page, Volatile.Read(ref _site));
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<LayerOpen?> OpenTargetAsync(
        IPage page,
        SiteProfile profile,
        string text,
        bool shell,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(profile);
        Uri site = SiteFor(profile);
        LayerOpen? open = await _targets.OpenAsync(page, site, text, shell, cancellationToken).ConfigureAwait(false);

        // The page of a dashboard drops its query once it loads: the watch follows the page from
        // before the core navigates, so the dashboard it shows stays known.
        if (open?.Url is { } url)
        {
            _dashboards.Follow(page, site, url, text);
        }

        return open;
    }

    // The screen of a target that is a URL of the shell on the origin of the site, absolute
    // or relative to the base URL; null for any other text.
    internal static (string Screen, string Query)? Shell(Uri site, string? text)
    {
        if (string.IsNullOrEmpty(text)
            || text.StartsWith("//", StringComparison.Ordinal)
            || text.StartsWith('\\'))
        {
            return null;
        }

        Uri? url;
        if (text.Contains("://", StringComparison.Ordinal))
        {
            _ = Uri.TryCreate(text, UriKind.Absolute, out url);
        }
        else
        {
            _ = Uri.TryCreate(site, text, out url);
        }

        return url is not null
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            && SiteOrigin.Same(url, site)
                ? ScreenAddress.ShellTarget(url)
                : null;
    }

    /// <summary>
    /// The category of a parked test: the screen id of its first open step, typed bare
    /// (<c>SO301000</c>, with a query or not) or as an absolute <c>http</c>/<c>https</c> URL of a
    /// screen (<c>http://&lt;base&gt;/Scripts/Screens/SO301000.html</c>, the form
    /// <see cref="OpenUrl"/> builds; the shell <c>Main?ScreenId=SO301000</c> and the old
    /// <c>http://&lt;base&gt;/screen/SO301000</c> of older records as well).
    /// </summary>
    /// <param name="openTarget">The target of the first open step, as the journal holds it.</param>
    /// <returns>The screen id, or null when the target names no screen.</returns>
    public string? Category(string openTarget)
    {
        if (ScreenAddress.ScreenTarget(openTarget) is (string screen, _))
        {
            return screen;
        }

        return Uri.TryCreate(openTarget, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? ScreenAddress.ScreenFromUrl(uri)
            : null;
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> ReadyAsync(IPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await ReadyAsync(page.MainFrame, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> ReadyAsync(IFrame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        try
        {
            return await ReadyOfAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (Candidates.IsRefusal(exception))
        {
            // The table of the markers of the layer does not load: every read of the layer
            // that takes the table is refused with the file, the reason and the line, as a
            // file of the sites that does not load refuses the reads that take it.
            return new Answer(exception.Message, ExitCode.Usage);
        }
    }

    // The ready wait of a document: the readiness of a screen in the frame, else the readiness
    // of the dashboard the page shows.
    private async Task<Answer?> ReadyOfAsync(IFrame frame, CancellationToken cancellationToken)
    {
        // A layer without a site has no screen to wait for.
        if (Volatile.Read(ref _site) is not { } site)
        {
            return null;
        }

        if (SiteScreen(frame) is (_, string screen, _))
        {
            Answer? notReady = await ScreenReadyAsync(frame, screen, cancellationToken).ConfigureAwait(false);
            return notReady is null ? null : Noted(notReady, frame);
        }

        // The page of the dashboards waits for the dashboard it shows.
        return await _dashboards.ReadyAsync(frame.Page, site, cancellationToken).ConfigureAwait(false);
    }

    // Waits until the screen of the frame is built, within the bound.
    private async Task<Answer?> ScreenReadyAsync(IFrame frame, string screen, CancellationToken cancellationToken)
    {
        // The bound starts here, before the build of the page is read: the scan runs inside it.
        long start = TimeProvider.System.GetTimestamp();

        // The build of the page is read before the wait: the readiness is a row of the table, and
        // a row pinned to the build of the screen holds for the first open of that screen. A read
        // that failed leaves the build of the screen unknown, for the page is kept at null; a
        // read that ran out of time leaves the pair of the screen the page told before.
        try
        {
            _ = await PageBuildAsync(frame, screen, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The rows of the wait are picked at the pair the page told before, if any; the
            // marker read of the open asks the page again, and the next command reads there.
        }

        // The table of the command is read once, after the build of the page: the wait and the
        // not-ready answer take the same snapshot of it, so one command never sees two versions
        // of the file of the overlay.
        CandidatesTable table = _candidates.Load(frame.Page);
        return await WaitScreenAsync(frame, table, screen, start, cancellationToken).ConfigureAwait(false);
    }

    // The wait itself: asks the document of the frame by the script of the table until it is
    // built or the bound runs out, and answers not ready at the same table the wait read.
    private async Task<Answer?> WaitScreenAsync(
        IFrame frame,
        CandidatesTable table,
        string screen,
        long start,
        CancellationToken cancellationToken)
    {
        IPage page = frame.Page;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan left = ReadyTimeout - TimeProvider.System.GetElapsedTime(start);
            if (left.TotalMilliseconds < 1)
            {
                return Candidates.ScreenNotReady(table, screen);
            }

            try
            {
                // The wait of the driver ends at the bound; a page whose main thread is stuck
                // keeps it from saying so, and the bound ends the wait then.
                IJSHandle handle = await PageCall
                    .BoundOwnedAsync(
                        frame.WaitForFunctionAsync(
                            Candidates.ScreenReadyScript(table),
                            arg: null,
                            new FrameWaitForFunctionOptions { Timeout = (float)left.TotalMilliseconds, PollingInterval = ReadyPollMilliseconds }),
                        left,
                        cancellationToken)
                    .ConfigureAwait(false);
                await handle.DisposeAsync().ConfigureAwait(false);
                return null;
            }
            catch (TimeoutException)
            {
                return Candidates.ScreenNotReady(table, screen);
            }
            catch (PlaywrightException) when (!page.IsClosed)
            {
                // The document of the frame went to another one in the wait, or its script
                // failed: a document that left the screens has nothing to wait for, and a
                // screen is asked again while the bound lasts. A closed page fails the
                // command as it is.
                if (SiteScreen(frame) is null)
                {
                    return null;
                }

                await Task.Delay(ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // Tells whether the page is on the page of the dashboards of the site, whatever dashboard it shows.
    private bool OnDashboardPath(IPage page)
    {
        Uri site = Volatile.Read(ref _site) ?? throw new InvalidOperationException(NoSite);
        return Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) && ScreenAddress.IsDashboardPage(url, site);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await BuildMarkerAsync(page.MainFrame, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<string?> BuildMarkerAsync(IFrame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (SiteScreen(frame) is not (_, string screen, _))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await PageBuildAsync(frame, screen, cancellationToken).ConfigureAwait(false);
    }

    // The build of the document of a frame for a screen, read and kept for that page and
    // screen: the hash of the bundle of the screen among the scripts of the document. Null
    // when the document tells none or its read failed (the pair of the screen is kept at null
    // then); the timeout of the command when it does not answer in time. The reads of the page
    // pick the rows that hold for particular builds against the build kept here, so a row
    // pinned to the build of a screen applies on the screen it was read on, and a page that
    // moved to another screen reads at an unknown build until a scan names what it shows then.
    private async Task<string?> PageBuildAsync(IFrame frame, string screen, CancellationToken cancellationToken)
    {
        string? build = await ScanBuildAsync(frame, screen, cancellationToken).ConfigureAwait(false);
        _candidates.Seen(frame.Page, screen, build);
        return build;
    }

    // The hash of the bundle of a screen among the script srcs of the document of a frame;
    // null when the document carries none or its read failed. A document that does not answer
    // in time throws the timeout of the command.
    private static async Task<string?> ScanBuildAsync(IFrame frame, string screen, CancellationToken cancellationToken)
    {
        string[]? sources;
        try
        {
            sources = await PageCall
                .BoundAsync(
                    frame.EvaluateAsync<string[]>(
                        "Array.from(document.scripts).slice(0, " + MaxScripts.ToString(CultureInfo.InvariantCulture)
                        + ").map(s => (s.getAttribute('src') || '').slice(0, "
                        + MaxScriptSource.ToString(CultureInfo.InvariantCulture) + "))"),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            return null;
        }

        // The page is untrusted: the caps hold here too, whatever the script gave back.
        foreach (string source in (sources ?? []).Take(MaxScripts))
        {
            if (source is null || source.Length > MaxScriptSource)
            {
                continue;
            }

            if (Hash(screen, source) is { } hash)
            {
                return hash;
            }
        }

        return null;
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await CacheAsync(page.MainFrame, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> CacheAsync(IFrame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (SiteScreen(frame) is not (_, string screen, Uri url))
        {
            // Not a screen of the site: the core path of the cache answers.
            return null;
        }

        string? pageBuild = await BuildMarkerAsync(frame, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        string? serverBuild = await ServerBuildAsync(frame.Page.Context, url, screen).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        (long TransferSize, string DeliveryType)? timing = await BundleTiming
            .ReadAsync(frame, screen, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        bool stale = pageBuild is not null && serverBuild is not null && pageBuild != serverBuild;
        string line = CacheLine(serverBuild, pageBuild, timing?.TransferSize, timing?.DeliveryType);
        return stale
            ? Noted(new Answer(line + StaleHints, ExitCode.CheckFalse), frame)
            : Noted(new Answer(line, ExitCode.Ok), frame);
    }

    /// <summary>
    /// The hints of a stale screen: the ways to bring the new build to the page.
    /// </summary>
    internal const string StaleHints =
        "; hints: restart the instance (Restart Application on Apply Updates SM203510), then hard-refresh;"
        + " Reset Caches on SM203510 if the change still does not show;"
        + " recycle the application pool after a schema change";

    /// <summary>
    /// The line of the cache answer, in the shape of the core: the two builds, the verdict
    /// and the timing of the bundle of the screen.
    /// </summary>
    /// <param name="serverBuild">The build the server serves, or null.</param>
    /// <param name="pageBuild">The build the page shows, or null.</param>
    /// <param name="transferSize">The bytes of the bundle over the wire, negative when unknown; null without timing.</param>
    /// <param name="deliveryType">The way the bundle came; null without timing.</param>
    /// <returns>The line, without the hints.</returns>
    internal static string CacheLine(string? serverBuild, string? pageBuild, long? transferSize, string? deliveryType)
    {
        string stale = (pageBuild, serverBuild) switch
        {
            (null, _) or (_, null) => "unknown",
            _ when pageBuild == serverBuild => "no",
            _ => "yes",
        };
        string fromCache = transferSize switch
        {
            null or < 0 => "unknown",
            0 => "yes",
            _ => "no",
        };
        string transfer = transferSize is not { } bytes || bytes < 0
            ? "unknown"
            : bytes.ToString(CultureInfo.InvariantCulture);
        string delivery = (transferSize, deliveryType) switch
        {
            (null, _) => "unknown",
            (_, "") => "network",
            (_, "cache") => "cache",
            (_, "navigational-prefetch") => "navigational-prefetch",
            _ => "unknown",
        };

        return $"build={QuoteBuild(serverBuild)} page={QuoteBuild(pageBuild)} stale={stale}"
            + $" from_cache={fromCache} transfer={transfer} delivery={delivery}";
    }

    /// <summary>
    /// The wrapper of a screen through the cache of the layer, fetched through the context
    /// of a page: the login cookies apply. A new build of the screen fetches its wrapper
    /// again; the build marker is read only from a document of the site that showed that
    /// screen.
    /// </summary>
    /// <param name="frame">The frame of the session whose document is checked. Its page fetches, its build keys the cache.</param>
    /// <param name="url">The address of the document as it was checked; null when it is none.</param>
    /// <param name="site">The base URL of the stand: the cache keys on its origin.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="cancellationToken">The token that stops the fetch.</param>
    /// <returns>The wrapper, or null when there is none.</returns>
    internal async Task<ScreenWrapper?> WrapperAsync(
        IFrame frame,
        Uri? url,
        Uri site,
        string screen,
        CancellationToken cancellationToken)
    {
        string build = url is not null
            && SiteOrigin.Same(url, site)
            && string.Equals(ScreenAddress.ScreenFromUrl(url), screen, StringComparison.Ordinal)
            ? await BuildMarkerAsync(frame, cancellationToken).ConfigureAwait(false) ?? string.Empty
            : string.Empty;
        cancellationToken.ThrowIfCancellationRequested();
        return await _wrappers
            .GetAsync(
                SiteOrigin.Of(site),
                screen,
                async () => await FetchAsync(frame.Page.Context, ScreenAddress.WrapperUrl(site, screen)).ConfigureAwait(false),
                build,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The site of the layer for a profile: the layer starts on it, or serves it already.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>The base URL of the site of the layer.</returns>
    /// <exception cref="InvalidOperationException">The layer serves another origin.</exception>
    internal Uri SiteFor(SiteProfile profile)
    {
        if (!ForSite(profile))
        {
            throw new InvalidOperationException(OtherSite);
        }

        return Volatile.Read(ref _site)!;
    }

    // The site and the screen of a document, or null when the document is not a screen on the
    // origin of the site. A layer without a site refuses: the host starts it with the profile.
    // The url is the one that was checked: a later read of the document's URL may name another
    // place.
    private (Uri Site, string Screen, Uri Url)? SiteScreen(IFrame frame)
    {
        Uri site = Volatile.Read(ref _site) ?? throw new InvalidOperationException(NoSite);
        // The page of the dashboards is no screen: it gets no wrapper, no build and no bundle.
        if (!Uri.TryCreate(frame.Url, UriKind.Absolute, out Uri? url)
            || !SiteOrigin.Same(url, site)
            || ScreenAddress.IsDashboardPage(url, site))
        {
            return null;
        }

        return ScreenAddress.ScreenFromUrl(url) is { } screen ? (site, screen, url) : null;
    }

    // The hash of the bundle of the screen in a text: a script path, or the body of a page.
    private static string? Hash(string screen, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        try
        {
            Match match = Regex.Match(
                text,
                "/Scripts/Screens/" + Regex.Escape(screen) + @"\.(?<hash>[0-9a-f]{6,64})\.bundle\.js",
                RegexOptions.CultureInvariant,
                _hashTimeout);
            return match.Success ? match.Groups["hash"].Value : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    // The build the server serves: a fetch of the page that keeps nothing, through the
    // context of the page.
    private static async Task<string?> ServerBuildAsync(IBrowserContext context, Uri url, string screen)
    {
        try
        {
            IAPIResponse response = await context.APIRequest
                .GetAsync(url.AbsoluteUri, SiteFetch.Options(noCache: true))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return Hash(screen, await SiteFetch.BodyAsync(response, url, MaxPageBytes).ConfigureAwait(false));
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // The build as the answer shows it: page text is quoted, a missing build is unknown.
    private static string QuoteBuild(string? value) => value is null ? "unknown" : PageText.Quote(value);

    // The site, the screen and the address a search of the text looks in: null when the
    // text is empty or the document of the frame is no screen of the site. A cancelled
    // search throws.
    private (Uri Site, string Screen, Uri Url)? SearchScreen(IFrame frame, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length is 0 || SiteScreen(frame) is not { } target)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return target;
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IPage page, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await HiddenAsync(page.MainFrame, text, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (SearchScreen(frame, text, cancellationToken) is not (Uri site, string screen, Uri url))
        {
            return [];
        }

        IReadOnlyList<HiddenElement> hidden = await ScreenPage.HiddenAsync(frame, text, cancellationToken).ConfigureAwait(false);
        if (hidden.Count is 0)
        {
            return [];
        }

        // The wrapper tells whether the word of a tab is an action as well: act takes the
        // action first, so such a tab is named by its id. It is fetched only when something
        // hidden matches.
        ScreenWrapper? wrapper = await WrapperAsync(frame, url, site, screen, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            return await ScreenTabs
                .HiddenAsync(frame, hidden, wrapper, _candidates, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException exception) when (Candidates.IsRefusal(exception))
        {
            // The table of the markers of the layer does not load: the find is refused with
            // the file, the reason and the line, as every read of the layer that takes the
            // table is (exit 2).
            throw new LayerRefusedException(exception.Message, exception);
        }
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IPage page, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return await LabeledAsync(page.MainFrame, text, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (SearchScreen(frame, text, cancellationToken) is not (Uri site, string screen, Uri url))
        {
            return [];
        }

        ScreenWrapper? wrapper = await WrapperAsync(frame, url, site, screen, cancellationToken)
            .ConfigureAwait(false);
        return wrapper is null
            ? []
            : await ScreenField.LabeledAsync(frame, text, wrapper, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> StateRefusalAsync(Address address, bool writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        // The wrapper of the control is read for a field of the form of the layer alone: a
        // bare word, an action or a cell answers by the state of its own element.
        if (FieldId(address) is not { } id)
        {
            return null;
        }

        string? word = await ScreenField.WrapperStateAsync(address.Locator, id, cancellationToken).ConfigureAwait(false);
        return word is null || (word is ScreenField.ReadOnly && !writes)
            ? null
            : new Answer(word + ": " + address.Logical, ExitCode.CheckFalse);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<Answer?> ValueRefusalAsync(Address address, string value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        // The options of a dropdown are read for a field of the form of the layer alone.
        return FieldId(address) is not { } id
            ? null
            : await ScreenField.WrapperOptionRefusalAsync(address.Locator, id, value, cancellationToken).ConfigureAwait(false);
    }

    // The id of the field a resolved address names: the id the concrete selector carries (the
    // wrapper of the control, or the control itself), when the address names a field of the
    // form; null for a cell, an action, a bare word or any address of the core.
    private static string? FieldId(Address address)
    {
        if (ScreenAddress.Parse(address.Logical) is not { Row: null, Field: not null })
        {
            return null;
        }

        // The selector names the id first: the id runs from the mark of an id to the first
        // mark that follows it (the separator of the value element, the suffix of a read).
        Match match = Regex.Match(address.Concrete, "^#(?<id>[^\\[\\] .>:]+)", RegexOptions.CultureInvariant, _hashTimeout);
        return match.Success && ScreenAddress.IsSafeId(match.Groups[1].Value) ? match.Groups[1].Value : null;
    }

    // The wrapper of a screen through the context of the page: the login cookies apply.
    private static async Task<ScreenWrapper?> FetchAsync(IBrowserContext context, Uri url)
    {
        try
        {
            IAPIResponse response = await context.APIRequest
                .GetAsync(url.AbsoluteUri, SiteFetch.Options(noCache: false))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return ScreenWrapper.Parse(await SiteFetch.BodyAsync(response, url, MaxWrapperBytes).ConfigureAwait(false));
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // The address of the element: the first one when there are more.
    internal static AddressResolution Ok(ILocator locator, string logical, string concrete, int count)
    {
        return new()
        {
            Address = new()
            {
                Locator = count > 1 ? locator.First : locator,
                Logical = logical,
                Concrete = concrete,
                Count = count,
            },
        };
    }

    // The answer of the caller: the screen did not build itself within the bound. The
    // screen id passed the rule of the ids; a dashboard without one is named by its GUID.
    internal static Answer NotReady(string screen)
    {
        return new(
            "screen not ready: " + screen + " after "
            + ReadyTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture) + "s",
            ExitCode.Timeout);
    }

    // The answer of the caller: the address names no element.
    internal static AddressResolution Failure(string line, ExitCode code) =>
        new() { Failure = new(line, code) };

    // The note of an answer that was read in the frame of the tab, not in the main document
    // of the page: an answer read there names the frame it read, by the name the layer knows
    // it by. Empty at the main frame, where no answer says a frame.
    private static string FrameNote(IFrame frame) =>
        frame.ParentFrame is null ? string.Empty : FrameNoteSuffix;

    // The one-line answer of a read, with the note of the frame the read ran in.
    private static Answer Noted(Answer answer, IFrame frame)
    {
        string note = FrameNote(frame);
        return note.Length is 0 ? answer : answer with { Line = answer.Line + note };
    }

    // The resolution of a read, its one-line answers with the note of the frame the read ran
    // in; an address resolution carries no line of the layer.
    private static AddressResolution Noted(AddressResolution resolution, IFrame frame)
    {
        string note = FrameNote(frame);
        if (note.Length is 0)
        {
            return resolution;
        }

        if (resolution.Direct is { } direct)
        {
            resolution = resolution with { Direct = direct with { Line = direct.Line + note } };
        }

        if (resolution.Failure is { } failure)
        {
            resolution = resolution with { Failure = failure with { Line = failure.Line + note } };
        }

        return resolution;
    }
}
