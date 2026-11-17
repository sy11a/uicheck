using System.Globalization;
using System.Text;
using System.Text.Json;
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
/// The layer of the Acumatica Modern UI stand: it adds the screen knowledge to the core
/// (decision 0002 B3).
/// </summary>
public sealed class AcuuiLayer : IHostLayer, ISkillSection, IParkLayer
{
    // The section of the layer in the skill (decision 0002 B9).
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

    // The wait of a GET of the layer.
    private const float FetchTimeoutMilliseconds = 10_000;

    // The time a screen may take to build itself after its page loaded, and the pause
    // before the page is asked again after a wait that failed.
    private static readonly TimeSpan _readyTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan _readyRetry = TimeSpan.FromMilliseconds(100);

    // The poll of the wait for a screen: an interval, not the animation frames, which a
    // page in the background may not get.
    private const float ReadyPollMilliseconds = 100;

    // Tells whether the screen of the page is built. A Modern UI screen is a script
    // application on the body (aurelia-app): at its load the body is empty, then a splash
    // ("Screen is loading...") covers the containers of the screen (wg-container) while
    // they fill, and the splash goes when the screen is built. A page that is not such an
    // application is ready as it is. The page may change what the script sees: that moves
    // the end of the wait only, within its bound.
    private const string ReadyScript = """
        () => {
          const body = document.body;
          if (!body || !body.hasAttribute('aurelia-app')) {
            return true;
          }
          if (!document.querySelector('[wg-container]')) {
            return false;
          }
          for (const splash of document.querySelectorAll('.splash')) {
            const shown = typeof splash.checkVisibility === 'function'
              ? splash.checkVisibility()
              : splash.getClientRects().length > 0;
            if (shown) {
              return false;
            }
          }
          return true;
        }
        """;

    // The wrappers of the screens, for the life of the host.
    private readonly WrapperCache _wrappers = new();

    // The line of a layer that is asked about a page before it has a site.
    private const string NoSite = "the layer has no site";

    // The line of a layer that is given a profile on another origin than its site.
    private const string OtherSite = "the layer serves another site";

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
        return kept is null || SiteOrigin.Same(kept, profile.BaseUrl);
    }

    /// <inheritdoc/>
    public string SkillSection => _skillSection;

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
        ArgumentNullException.ThrowIfNull(command);

        // A text that is not an address of the layer is never fetched for. An action name
        // may hold more than a view name does (a menu item, CopyPaste@SaveTemplate).
        LayerAddress? address = ScreenAddress.Parse(text)
            ?? (string.Equals(command, "act", StringComparison.Ordinal) && ScreenAddress.IsSafeActionName(text)
                ? new LayerAddress(View: text, Row: null, Field: null)
                : null);
        if (address is null)
        {
            return null;
        }

        if (SiteScreen(page) is not (Uri site, string screen, _))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // A new build of the screen fetches its wrapper again.
        string build = await BuildMarkerAsync(page, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        ScreenWrapper? wrapper = await WrapperAsync(page.Context, site, screen, build, cancellationToken)
            .ConfigureAwait(false);
        if (wrapper is null)
        {
            // A bare word may be page text: without a wrapper the core path answers it.
            return address.Field is null ? null : Failure("no wrapper for " + screen, ExitCode.Unavailable);
        }

        if (address.Field is null)
        {
            return await BareAsync(page, command, text, address.View, wrapper).ConfigureAwait(false);
        }

        if (address.Row is { } row)
        {
            return await CellAsync(page, text, address.View, row, address.Field, wrapper).ConfigureAwait(false);
        }

        return await FieldAsync(page, text, address.View, address.Field, wrapper).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Uri? OpenUrl(SiteProfile profile, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _ = SiteFor(profile);
        return ScreenAddress.IsScreenId(text) ? new Uri(profile.BaseUrl, "/screen/" + text) : null;
    }

    /// <summary>
    /// The category of a parked test: the screen id of its first open step, typed bare
    /// (<c>SO301000</c>) or as an absolute <c>http</c>/<c>https</c> URL of a screen
    /// (<c>http://&lt;base&gt;/screen/SO301000</c>, the form <see cref="OpenUrl"/> builds).
    /// </summary>
    /// <param name="openTarget">The target of the first open step, as the journal holds it.</param>
    /// <returns>The screen id, or null when the target names no screen.</returns>
    public string? Category(string openTarget)
    {
        if (ScreenAddress.IsScreenId(openTarget))
        {
            return openTarget;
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

        // A layer without a site has no screen to wait for.
        if (Volatile.Read(ref _site) is null || SiteScreen(page) is not (_, string screen, _))
        {
            return null;
        }

        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double left = (_readyTimeout - TimeProvider.System.GetElapsedTime(start)).TotalMilliseconds;
            if (left < 1)
            {
                return NotReady(screen);
            }

            try
            {
                IJSHandle handle = await page
                    .WaitForFunctionAsync(
                        ReadyScript,
                        arg: null,
                        new PageWaitForFunctionOptions { Timeout = (float)left, PollingInterval = ReadyPollMilliseconds })
                    .ConfigureAwait(false);
                await handle.DisposeAsync().ConfigureAwait(false);
                return null;
            }
            catch (TimeoutException)
            {
                return NotReady(screen);
            }
            catch (PlaywrightException) when (!page.IsClosed)
            {
                // The page went to another document in the wait, or its script failed: a page
                // that left the screens has nothing to wait for, and a screen is asked again
                // while the bound lasts. A closed page fails the command as it is.
                if (SiteScreen(page) is null)
                {
                    return null;
                }

                await Task.Delay(_readyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (SiteScreen(page) is not (_, string screen, _))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        string[]? sources;
        try
        {
            sources = await page
                .EvaluateAsync<string[]>(
                    "Array.from(document.scripts).slice(0, " + MaxScripts.ToString(CultureInfo.InvariantCulture)
                    + ").map(s => (s.getAttribute('src') || '').slice(0, "
                    + MaxScriptSource.ToString(CultureInfo.InvariantCulture) + "))")
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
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

        if (SiteScreen(page) is not (_, string screen, Uri url))
        {
            // Not a screen of the site: the core path of the cache answers.
            return null;
        }

        string? pageBuild = await BuildMarkerAsync(page, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        string? serverBuild = await ServerBuildAsync(page.Context, url, screen).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        (long TransferSize, string DeliveryType)? timing = await TimingAsync(page, screen).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        bool stale = pageBuild is not null && serverBuild is not null && pageBuild != serverBuild;
        string line = CacheLine(serverBuild, pageBuild, timing?.TransferSize, timing?.DeliveryType);
        return stale ? new Answer(line + StaleHints, ExitCode.CheckFalse) : new Answer(line, ExitCode.Ok);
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
    /// of a page: the login cookies apply.
    /// </summary>
    /// <param name="context">The browser context of the session.</param>
    /// <param name="site">The base URL of the stand: the cache keys on its origin.</param>
    /// <param name="screen">The screen id.</param>
    /// <param name="build">The build of the screen; empty when it is not known.</param>
    /// <param name="cancellationToken">The token that stops the fetch.</param>
    /// <returns>The wrapper, or null when there is none.</returns>
    internal async Task<ScreenWrapper?> WrapperAsync(
        IBrowserContext context,
        Uri site,
        string screen,
        string build,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _wrappers
            .GetAsync(
                SiteOrigin.Of(site),
                screen,
                async () => await FetchAsync(context, ScreenAddress.WrapperUrl(site, screen)).ConfigureAwait(false),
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

    // The site and the screen of the page, or null when the page is not a screen on the
    // origin of the site. A layer without a site refuses: the host starts it with the profile.
    // The url is the one that was checked: a later read of page.Url may name another place.
    private (Uri Site, string Screen, Uri Url)? SiteScreen(IPage page)
    {
        Uri site = Volatile.Read(ref _site) ?? throw new InvalidOperationException(NoSite);
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) || !SiteOrigin.Same(url, site))
        {
            return null;
        }

        return ScreenAddress.ScreenFromUrl(url) is { } screen ? (site, screen, url) : null;
    }

    // The options of a GET of the layer: no redirect is followed, and the wait is bounded.
    private static APIRequestContextOptions GetOptions(bool noCache)
    {
        APIRequestContextOptions options = new()
        {
            MaxRedirects = 0,
            Timeout = FetchTimeoutMilliseconds,
        };
        if (noCache)
        {
            options.Headers = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Cache-Control"] = "no-cache",
            };
        }

        return options;
    }

    // The body of a 2xx response from the origin of the site, or null: another origin, a
    // body above the limit, or an answer that is not a success.
    private static async Task<string?> BodyAsync(IAPIResponse response, Uri origin, int maxBytes)
    {
        if (!response.Ok
            || !Uri.TryCreate(response.Url, UriKind.Absolute, out Uri? url)
            || !SiteOrigin.Same(url, origin))
        {
            return null;
        }

        if (response.Headers.TryGetValue("content-length", out string? length)
            && (!long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out long declared)
                || declared > maxBytes))
        {
            return null;
        }

        byte[] body = await response.BodyAsync().ConfigureAwait(false);
        return body.Length > maxBytes ? null : Encoding.UTF8.GetString(body);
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
                .GetAsync(url.AbsoluteUri, GetOptions(noCache: true))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return Hash(screen, await BodyAsync(response, url, MaxPageBytes).ConfigureAwait(false));
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // The timing of the bundle of the screen: the first resource-timing entry whose path
    // matches it.
    private static async Task<(long TransferSize, string DeliveryType)?> TimingAsync(IPage page, string screen)
    {
        string glob = "/Scripts/Screens/" + screen + ".*.bundle.js";
        string? json;
        try
        {
            json = await page.EvaluateAsync<string>(
                "JSON.stringify(performance.getEntriesByType('resource').map(e => ({"
                + " name: e.name,"
                + " transferSize: typeof e.transferSize === 'number' ? e.transferSize : -1,"
                + " deliveryType: e.deliveryType || '' })))")
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }

        return string.IsNullOrEmpty(json) ? null : FindTiming(json, glob);
    }

    // The first entry of the resource timing whose path matches the glob of the bundle.
    private static (long TransferSize, string DeliveryType)? FindTiming(string json, string glob)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind is not JsonValueKind.Array)
            {
                return null;
            }

            foreach (JsonElement entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind is not JsonValueKind.Object
                    || !entry.TryGetProperty("name", out JsonElement name)
                    || name.ValueKind is not JsonValueKind.String
                    || !Uri.TryCreate(name.GetString(), UriKind.Absolute, out Uri? uri)
                    || !UrlGlob.IsMatch(glob, uri.AbsolutePath))
                {
                    continue;
                }

                long size = entry.TryGetProperty("transferSize", out JsonElement transfer)
                    && transfer.ValueKind is JsonValueKind.Number
                    && transfer.TryGetInt64(out long value)
                        ? value
                        : -1;
                string delivery = entry.TryGetProperty("deliveryType", out JsonElement kind)
                    && kind.ValueKind is JsonValueKind.String
                        ? kind.GetString() ?? string.Empty
                        : string.Empty;
                return (size, delivery);
            }
        }
        catch (JsonException)
        {
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        return null;
    }

    // The build as the answer shows it: page text is quoted, a missing build is unknown.
    private static string QuoteBuild(string? value) => value is null ? "unknown" : PageText.Quote(value);

    // The field of a view: View.Field, by its id, else by its label.
    private static async Task<AddressResolution> FieldAsync(
        IPage page,
        string text,
        string view,
        string name,
        ScreenWrapper wrapper)
    {
        WrapperField? field = wrapper.Field(view, name);
        if (field?.Id is not { } id)
        {
            return UnknownField(text);
        }

        string concrete = "#" + id;
        ILocator locator = page.Locator(concrete);
        int count = await locator.CountAsync().ConfigureAwait(false);
        if (count is 0 && !string.IsNullOrEmpty(field.DisplayName))
        {
            ILocator label = page.GetByLabel(field.DisplayName, new() { Exact = true });
            int labelCount = await label.CountAsync().ConfigureAwait(false);
            if (labelCount > 0)
            {
                // The name is page text: the answer shows it quoted; the locator keeps the raw name.
                return Ok(label, text, "internal:label=" + PageText.Quote(field.DisplayName), labelCount);
            }
        }

        // No element yet: the id address stays, and the wait of the command answers.
        return Ok(locator, text, concrete, count);
    }

    // The cell of a row of a grid: View[row].Field.
    private static async Task<AddressResolution> CellAsync(
        IPage page,
        string text,
        string view,
        int row,
        string name,
        ScreenWrapper wrapper)
    {
        WrapperContainer? grid = wrapper.Grid(view);
        WrapperField? column = grid is null ? null : ScreenWrapper.Column(grid, name);
        if (grid?.Id is not { } gridId || column?.Id is not { } columnId)
        {
            return UnknownField(text);
        }

        string concrete = "#" + gridId + " tbody tr:nth-child("
            + row.ToString(CultureInfo.InvariantCulture) + ") td[data-field=\"" + columnId + "\"]";
        ILocator locator = page.Locator(concrete);
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, concrete, count);
    }

    // A bare word: the rows of a grid for get, an action for act; else the core answers.
    // Only an addressable action comes back from the wrapper: one candidate at least.
    private static async Task<AddressResolution?> BareAsync(
        IPage page,
        string command,
        string text,
        string word,
        ScreenWrapper wrapper)
    {
        if (string.Equals(command, "get", StringComparison.Ordinal) && wrapper.Grid(word)?.Id is { } gridId)
        {
            int rows = await page.Locator("#" + gridId + " tbody tr").CountAsync().ConfigureAwait(false);
            return new()
            {
                Direct = new(rows.ToString(CultureInfo.InvariantCulture) + " rows", ExitCode.Ok),
            };
        }

        if (!string.Equals(command, "act", StringComparison.Ordinal) || wrapper.Action(word) is not { } action)
        {
            return null;
        }

        // The visible toolbar button of the action, else the element of its id; with
        // neither on the page yet, the first of them stays, and the wait of the command answers.
        List<string> candidates = [];
        if (ScreenAddress.IsSafeActionName(action.ActionName))
        {
            candidates.Add(ScreenAddress.CommandSelector(action.ActionName!));
        }

        if (ScreenAddress.IsSafeId(action.Id))
        {
            candidates.Add("#" + action.Id);
        }

        foreach (string candidate in candidates)
        {
            ILocator found = page.Locator(candidate);
            int count = await found.CountAsync().ConfigureAwait(false);
            if (count > 0)
            {
                return Ok(found, text, candidate, count);
            }
        }

        string concrete = candidates[0];
        return Ok(page.Locator(concrete), text, concrete, 0);
    }

    // The wrapper of a screen through the context of the page: the login cookies apply.
    private static async Task<ScreenWrapper?> FetchAsync(IBrowserContext context, Uri url)
    {
        try
        {
            IAPIResponse response = await context.APIRequest
                .GetAsync(url.AbsoluteUri, GetOptions(noCache: false))
                .ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return ScreenWrapper.Parse(await BodyAsync(response, url, MaxWrapperBytes).ConfigureAwait(false));
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            return null;
        }
    }

    // The address of the element: the first one when there are more (decision 0002 B5).
    private static AddressResolution Ok(ILocator locator, string logical, string concrete, int count)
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
    // screen id passed the rule of the ids.
    private static Answer NotReady(string screen)
    {
        return new(
            "screen not ready: " + screen + " after "
            + _readyTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture) + "s",
            ExitCode.Timeout);
    }

    // The answer of the caller: the screen has no such field.
    private static AddressResolution UnknownField(string text) =>
        Failure("unknown field: " + text, ExitCode.CheckFalse);

    // The answer of the caller: the address names no element.
    private static AddressResolution Failure(string line, ExitCode code) =>
        new() { Failure = new(line, code) };
}
