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
/// main bundle of the page came from the cache of the browser (decision 0002 B7).
/// </summary>
public sealed class CacheCommand : BrowserCommand
{
    /// <summary>
    /// Starts the cache command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public CacheCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "cache";

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        SiteProfile? profile = session.Context.Options.Profile;
        ISiteLayer? layer = session.Context.Options.SiteLayer;

        if (layer is null && profile?.Build is null)
        {
            // The site does not say where its build is: the command cannot judge it.
            return NoBuild(session);
        }

        IPage? page = session.Browser?.Page;
        if (page is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        if (layer is not null)
        {
            // The layer of the site owns the cache of its own site: its answer is the
            // answer of the command.
            Answer? answer = await layer.CacheAsync(page, cancellationToken).ConfigureAwait(false);
            if (answer is not null)
            {
                return answer;
            }
        }

        if (profile?.Build is not { } build)
        {
            return NoBuild(session);
        }

        string? pageBuild = await BuildMarker.ReadAsync(page, build.Page).ConfigureAwait(false);
        string? serverBuild = await ServerAsync(page.Context, build).ConfigureAwait(false);
        Timing? timing = await TimingAsync(page, build.Bundle).ConfigureAwait(false);

        string line = Line(serverBuild, pageBuild, timing);

        // A stale page is a check that failed.
        ExitCode code = Stale(pageBuild, serverBuild) is "yes" ? ExitCode.CheckFalse : ExitCode.Ok;
        return new Answer(line, code);
    }

    // The answer of a site that does not say where its build is.
    private static Answer NoBuild(HostSession session) =>
        new("no build settings for site " + session.Context.Site, ExitCode.Usage);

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
    private static async Task<Timing?> TimingAsync(IPage page, string? glob)
    {
        if (glob is null)
        {
            return null;
        }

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
