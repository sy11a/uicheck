using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The cache command: it tells whether the build of the page is stale, and whether the
/// main bundle of the page came from the cache of the browser.
/// </summary>
public sealed class CacheCommand : BrowserCommand
{
    private readonly IHostBrowser _host;

    /// <summary>
    /// Starts the cache command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public CacheCommand(IHostBrowser host)
        : base(host) => _host = host;

    /// <summary>
    /// The argument that ties the verdict to a target: <c>cache expect &lt;target&gt;</c>
    /// judges the page only while it is where <c>open &lt;target&gt;</c> sends it (the same
    /// origin and the same path, a slash at the end aside, for a screen of the layer and for
    /// a URL; the same origin alone for the base URL of the site, which most sites send on by
    /// themselves), looked at before and after the judgement in the one request. The stale
    /// check of a run asks it.
    /// </summary>
    public const string Expect = "expect";

    /// <summary>
    /// The answer of <c>cache expect &lt;target&gt;</c> when the page is not, or no longer,
    /// where the target sends it: exit 3, no verdict.
    /// </summary>
    public const string PageLeft = "page left the target";

    /// <inheritdoc/>
    public override string Name => "cache";

    /// <inheritdoc/>
    /// <remarks>
    /// Without arguments, and with the target it expects, the command reads the page as it is
    /// (the build of the page); the clear goes somewhere.
    /// </remarks>
    protected override bool ReadsPageWith(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count is 0 || (args.Count is 2 && string.Equals(args[0], Expect, StringComparison.Ordinal));
    }

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args)
    {
        return args is [] or [CacheClear.Argument] or [CacheClear.Argument, CacheClear.BlankArgument] or [Expect, _]
            ? null
            : new Answer("cache takes clear or nothing", ExitCode.Usage);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (args is [Expect, string target])
        {
            return await ExpectAsync(session, target, cancellationToken).ConfigureAwait(false);
        }

        if (args.Length is not 0)
        {
            // The clear of the browser comes before the layer: the layer never acts on
            // the server. The base refused a site without a profile
            // and every argument but the clear.
            SiteProfile profile = session.Context.Options.Profile!;
            bool blank = args is [_, CacheClear.BlankArgument];
            return await CacheClear.RunAsync(
                session,
                _host,
                profile,
                blank,
                CacheClear.Deadline,
                step: null,
                cancellationToken)
                .ConfigureAwait(false);
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        ISiteLayer? layer = session.Context.Options.SiteLayer;

        // The frame the layer reads is refused first, as the reads of the addresses are: a
        // frame that went keeps its old URL, and a verdict of it would be the verdict of a
        // frame that is not there. The answer names the command, as a command the frame going
        // cuts. A site without a layer reads the page, which is still there, and answers its
        // own line.
        if (layer is not null
            && await FrameRefusalAsync(frame, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        return await RunOnPageAsync(
            frame,
            session.Context.Site,
            session.Context.Options.Profile,
            layer,
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the cache command without arguments on a page without a session: the direct
    /// answer of the layer when it gives one, the build of the page and of the server
    /// otherwise, and the answer line. The layer of the site reads the main document of the
    /// page. The caller owes the probe of
    /// the login and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page of the step; null when the browser is gone.</param>
    /// <param name="site">The name of the site.</param>
    /// <param name="profile">The profile of the site; null when there is none.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage? page,
        string site,
        SiteProfile? profile,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        Answer answer = await RunOnPageAsync(page?.MainFrame, site, profile, layer, cancellationToken).ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Runs the cache command without arguments in the frame of a tab: the direct answer of
    /// the layer when it gives one (it reads the document of the frame), the build of the
    /// page and of the server otherwise, and the answer line. The caller owes the probe of
    /// the login, the refusal of a frame that may not be read
    /// (see <see cref="FrameRefusalAsync"/>) and the map of the exceptions that
    /// <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="frame">The frame of the tab the command addresses; null when the browser is gone.</param>
    /// <param name="site">The name of the site.</param>
    /// <param name="profile">The profile of the site; null when there is none.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IFrame? frame,
        string site,
        SiteProfile? profile,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(site);

        if (layer is null && profile?.Build is null)
        {
            // The site does not say where its build is: the command cannot judge it.
            return NoBuild(site);
        }

        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        IPage page = frame.Page;
        if (layer is not null)
        {
            // The layer of the site owns the cache of its own site: its answer is the
            // answer of the command.
            Answer? answer = await layer.CacheAsync(frame, cancellationToken).ConfigureAwait(false);
            if (answer is not null)
            {
                return answer;
            }
        }

        if (profile?.Build is not { } build)
        {
            return NoBuild(site);
        }

        // A page that shows no build (a blank page before any open, or a marker that gives
        // nothing) has no build to judge: the verdict is unknown, never stale.
        string? pageBuild = Shown(await BuildMarker.ReadAsync(page, build.Page, cancellationToken).ConfigureAwait(false));
        string? serverBuild = await ServerAsync(page.Context, build).ConfigureAwait(false);
        Timing? timing = await TimingAsync(page, build.Bundle, cancellationToken).ConfigureAwait(false);

        string line = Line(serverBuild, pageBuild, timing);

        // A stale page is a check that failed.
        ExitCode code = Stale(pageBuild, serverBuild) is "yes" ? ExitCode.CheckFalse : ExitCode.Ok;
        return new Answer(line, code);
    }

    /// <summary>
    /// The answer of a cache read of the layer in a frame that may not be read, as the command
    /// answers it before it hands the frame to the layer (see
    /// <see cref="FrameScope.RefusalAsync(IFrame, string, CancellationToken)"/>): a frame that
    /// went (exit 1), one whose document is on another origin than the page now, or that the
    /// page may not reach, or one whose document the tool cannot read (exit 3). Null for the
    /// main frame, at once and without a call of the browser, and for a frame that may be
    /// read. A frame that went keeps its old URL: without the refusal the layer would judge it
    /// as the screen it was. A site without a layer reads the page, and asks for no refusal. A
    /// parked test asks for it before its cache step of a layer, for the same refusal the
    /// command of the host answers. The caller owes the map of the exceptions, as for
    /// <see cref="RunOnPageAsync(IFrame?, string, SiteProfile?, ISiteLayer?, CancellationToken)"/>.
    /// </summary>
    /// <param name="frame">The frame of the tab the command addresses.</param>
    /// <param name="cancellationToken">The token that stops the check.</param>
    /// <returns>The answer of the caller; null when the frame may be read.</returns>
    /// <exception cref="TimeoutException">The page did not answer the check in time.</exception>
    [CLSCompliant(false)]
    public static async Task<Answer?> FrameRefusalAsync(IFrame frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);

        Answer? refused = await FrameScope.RefusalAsync(frame, "cache", cancellationToken).ConfigureAwait(false);
        return refused;
    }

    /// <summary>
    /// Tells whether the answer of the cache command says that the page is fresh: exit 0
    /// and <c>build=&lt;b&gt; page=&lt;b&gt; stale=no</c> at the start of the line, a build
    /// being a quote of page text or <c>unknown</c>.
    /// </summary>
    /// <param name="answer">The answer of the cache command.</param>
    /// <returns>True when the page is fresh.</returns>
    public static bool IsFresh(Answer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Code is ExitCode.Ok && Verdict(answer.Line) is "no";
    }

    /// <summary>
    /// The verdict of a line of the cache command: <c>no</c>, <c>yes</c> or <c>unknown</c>
    /// after <c>build=&lt;b&gt; page=&lt;b&gt; stale=</c> at the start of the line, a build
    /// being a quote of page text or <c>unknown</c>; a <c>stale=</c> inside a quote never
    /// counts.
    /// </summary>
    /// <param name="line">The answer line of the cache command.</param>
    /// <returns>The verdict, or null when the line is no cache line.</returns>
    public static string? Verdict(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        int index = 0;
        bool head = Take(line, ref index, "build=") && SkipBuild(line, ref index)
            && Take(line, ref index, " page=") && SkipBuild(line, ref index)
            && Take(line, ref index, " stale=");
        if (!head)
        {
            return null;
        }

        foreach (string verdict in (string[])["no", "yes", "unknown"])
        {
            int end = index + verdict.Length;
            if (string.CompareOrdinal(line, index, verdict, 0, verdict.Length) is 0
                && (end == line.Length || (end < line.Length && line[end] is ' ')))
            {
                return verdict;
            }
        }

        return null;
    }

    // The verdict tied to the target: the page must be where an open of the target sends it
    // before the judgement and still after it, in this one request; else no verdict at all.
    private static async Task<Answer> ExpectAsync(HostSession session, string target, CancellationToken cancellationToken)
    {
        SiteProfile profile = session.Context.Options.Profile!;
        ISiteLayer? layer = session.Context.Options.SiteLayer;
        IPage? page = session.Page;
        Uri? expected;
        bool screen;
        if (page is null)
        {
            expected = OpenCommand.Target(profile, layer, target, out screen);
        }
        else
        {
            // The target resolves as the open resolves it (the profile of the site says when
            // the shell of the site is asked for); a target the layer refuses gets the
            // answer the open gives it, and no verdict.
            (LayerOpen? open, expected) = await OpenCommand
                .TargetAsync(page, profile, layer, target, profile.OpenShell, cancellationToken)
                .ConfigureAwait(false);
            if (open?.Refusal is { } refusal)
            {
                return refusal;
            }

            screen = open is not null;
        }

        if (expected is null)
        {
            return new Answer("open needs an http or https URL", ExitCode.Usage);
        }

        bool path = screen || !IsSite(expected, profile);
        if (page is not null && !IsOn(page, expected, path))
        {
            return Left();
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        // The read the verdict is of is refused in a frame that may not be read, as the read
        // without a target is: no verdict is of a frame that went. A site without a layer
        // reads the page, which is still there.
        if (layer is not null
            && await FrameRefusalAsync(frame, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        Answer answer = await RunOnPageAsync(frame, session.Context.Site, profile, layer, cancellationToken)
            .ConfigureAwait(false);
        return page is not null && !IsOn(page, expected, path) ? Left() : answer;
    }

    // Tells whether the page is where the target sends it: the origin of the target, and its
    // path as well (a slash at the end aside) for a screen of the layer and for a URL other
    // than the base URL of the site. The site target (its base URL) checks the origin alone:
    // most base URLs send the page on by themselves (to a login or a start page), and a path
    // check would fail every stale check of a site without a layer. The known limit: a base
    // URL that sends the page on to a page of another screen lets the build of that page
    // answer for the site category (a layer site's categories are screens, so this concerns
    // the sites without a layer).
    private static bool IsOn(IPage page, Uri expected, bool path)
    {
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) || !SiteOrigin.Same(url, expected))
        {
            return false;
        }

        return !path || SamePath(url, expected);
    }

    // Tells whether the URL is the base URL of the site: the same origin and the same path.
    private static bool IsSite(Uri expected, SiteProfile profile)
    {
        return profile.BaseUrl is { IsAbsoluteUri: true } site
            && SiteOrigin.Same(expected, site)
            && SamePath(expected, site);
    }

    // Tells whether two URLs have the same path, a slash at the end aside.
    private static bool SamePath(Uri left, Uri right)
    {
        return string.Equals(
            left.AbsolutePath.TrimEnd('/'), right.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal);
    }

    // The answer of a page that is not where the target sends it.
    private static Answer Left() => new(PageLeft, ExitCode.Unavailable);

    // Takes the text at the index of the line.
    private static bool Take(string line, ref int index, string text)
    {
        if (string.CompareOrdinal(line, index, text, 0, text.Length) is not 0)
        {
            return false;
        }

        index += text.Length;
        return true;
    }

    // Skips one build of the line: unknown, or a quote of page text up to its closing
    // quote, the escapes of the quote included.
    private static bool SkipBuild(string line, ref int index)
    {
        if (Take(line, ref index, "unknown"))
        {
            return true;
        }

        if (!Take(line, ref index, "p\""))
        {
            return false;
        }

        while (index < line.Length)
        {
            char character = line[index++];
            if (character is '\\')
            {
                index++;
            }
            else if (character is '"')
            {
                return true;
            }
        }

        return false;
    }

    // The answer of a site that does not say where its build is.
    private static Answer NoBuild(string site) =>
        new("no build settings for site " + site, ExitCode.Usage);

    // The line of the answer: the two builds, the verdict and the timing of the bundle.
    private static string Line(string? serverBuild, string? pageBuild, Timing? timing)
    {
        return $"build={Quote(serverBuild)} page={Quote(pageBuild)}"
            + $" stale={Stale(pageBuild, serverBuild)}"
            + $" from_cache={FromCache(timing)}"
            + $" transfer={Transfer(timing)}"
            + $" delivery={Delivery(timing)}";
    }

    // The verdict: the page is stale when the build it shows is not the build the server
    // serves. A build that is not there leaves the verdict unknown.
    private static string Stale(string? pageBuild, string? serverBuild)
    {
        if (pageBuild is null || serverBuild is null)
        {
            return "unknown";
        }

        return pageBuild == serverBuild ? "no" : "yes";
    }

    // The bundle came from the cache when nothing came over the wire.
    private static string FromCache(Timing? timing)
    {
        if (timing is null || timing.TransferSize < 0)
        {
            return "unknown";
        }

        return timing.TransferSize is 0 ? "yes" : "no";
    }

    // The number of the bytes that came over the wire.
    private static string Transfer(Timing? timing)
    {
        if (timing is null || timing.TransferSize < 0)
        {
            return "unknown";
        }

        return timing.TransferSize.ToString(CultureInfo.InvariantCulture);
    }

    // The way the bundle came: the cache, the network, or nothing at all. The page says
    // how it came, and only the ways that may reach an answer are shown.
    private static string Delivery(Timing? timing)
    {
        if (timing is null)
        {
            return "unknown";
        }

        return timing.DeliveryType switch
        {
            "" => "network",
            "cache" => "cache",
            "navigational-prefetch" => "navigational-prefetch",
            _ => "unknown",
        };
    }

    // The build the page shows: empty or blank text is no build at all. A JS marker that
    // gives undefined or null on a page (about:blank, say) reads as empty text.
    private static string? Shown(string? pageBuild) =>
        string.IsNullOrWhiteSpace(pageBuild) ? null : pageBuild;

    // The build as the answer shows it: the text of the page is data, and a build that
    // is not there says so.
    private static string Quote(string? value) =>
        value is null ? "unknown" : PageText.Quote(value);

    // The build of the server: a fetch that keeps nothing, through the context of the
    // page. The body of it is the build, or the value at the path of it.
    private static async Task<string?> ServerAsync(IBrowserContext context, SiteBuild build)
    {
        if (build.Server is not { } url)
        {
            return null;
        }

        string body;
        try
        {
            IAPIResponse response = await context.APIRequest.GetAsync(
                url.AbsoluteUri,
                new APIRequestContextOptions
                {
                    Headers = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Cache-Control"] = "no-cache",
                    },
                })
                .ConfigureAwait(false);
            body = await response.TextAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The server does not tell the build: the answer says that it is unknown.
            return null;
        }

        if (build.ServerJson is { } path)
        {
            JsonPath.Value value = JsonPath.Read(body, path);
            return value.Kind is JsonPath.Kind.Value ? value.Text : null;
        }

        return body.Trim();
    }

    // The timing of the main bundle of the page: the first entry of the resource timing
    // of the page whose path matches the glob of the bundle.
    private static async Task<Timing?> TimingAsync(IPage page, string? glob, CancellationToken cancellationToken)
    {
        if (glob is null)
        {
            return null;
        }

        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(
                    page.EvaluateAsync<string>(
                        "JSON.stringify(performance.getEntriesByType('resource').map(e => ({"
                        + " name: e.name,"
                        + " transferSize: typeof e.transferSize === 'number' ? e.transferSize : -1,"
                        + " deliveryType: e.deliveryType || '' })))"),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // The page does not tell its timing; a page that does not answer in time is the
            // timeout of the command.
            return null;
        }

        if (json is null)
        {
            return null;
        }

        List<Entry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<Entry>>(json);
        }
        catch (JsonException)
        {
            return null;
        }

        foreach (Entry entry in entries ?? [])
        {
            if (Uri.TryCreate(entry.Name, UriKind.Absolute, out Uri? uri)
                && UrlGlob.IsMatch(glob, uri.PathAndQuery))
            {
                return new Timing(entry.TransferSize, entry.DeliveryType);
            }
        }

        return null;
    }

    // The timing of the bundle of the page.
    private sealed record Timing(long TransferSize, string DeliveryType);

    // One entry of the resource timing of the page.
    private sealed class Entry
    {
        /// <summary>
        /// The URL of the entry.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// The number of the bytes that came over the wire.
        /// </summary>
        [JsonPropertyName("transferSize")]
        public long TransferSize { get; init; }

        /// <summary>
        /// The way the entry came: the cache, the network or nothing at all.
        /// </summary>
        [JsonPropertyName("deliveryType")]
        public string DeliveryType { get; init; } = string.Empty;
    }
}
