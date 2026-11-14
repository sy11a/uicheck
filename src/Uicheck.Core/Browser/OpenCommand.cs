using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The open command: it opens a page of the site and tells what the site answered
/// (decision 0002 B6).
/// </summary>
public sealed class OpenCommand : BrowserCommand
{
    // The time the page may take to come.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Starts the open command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public OpenCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "open";

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // Every open drops the missed reopen: the answer of the open itself tells where the
        // page went, so an older URL is stale whatever the open answers.
        session.NotReopened = null;

        SiteProfile? profile = session.Context.Options.Profile;
        if (profile is null)
        {
            return new Answer("open needs a URL", ExitCode.Usage);
        }

        return await RunOnPageAsync(
            session.Browser?.Page,
            profile,
            session.Context.Options.SiteLayer,
            args,
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the open command on a page without a session: the URL of the target, the goto
    /// and the answer line (decision 0002 B6, B11). The caller owes the probe of the login
    /// and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in; null when the browser is gone.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the target first.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage? page,
        SiteProfile profile,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count is 0)
        {
            return new Answer("open needs a URL", ExitCode.Usage);
        }

        // The layer of the site is asked first: it owns the targets of its own site, and
        // a null answer means that the text is not one of them.
        Uri? url = layer?.OpenUrl(profile, args[0]);
        string shown = args[0];
        if (url is null)
        {
            url = Resolve(profile, args[0]);
            if (url is null)
            {
                return new Answer("open needs an http or https URL", ExitCode.Usage);
            }

            shown = SiteAddress.Shown(url);
        }

        if (page is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        return await OpenAsync(page, url, profile, shown, layer, cancellationToken).ConfigureAwait(false);
    }

    // Goes to the URL of the page and tells what the site answered.
    private static async Task<Answer> OpenAsync(
        IPage page,
        Uri url,
        SiteProfile profile,
        string shown,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        IResponse? response;
        try
        {
            // A failed navigation goes on once the error page of the browser committed: the
            // error page never interrupts the next navigation of the page.
            response = await ErrorPageCommit.SettledAsync(
                page,
                async () => await page.GotoAsync(
                    url.AbsoluteUri,
                    new PageGotoOptions
                    {
                        Timeout = (float)_timeout.TotalMilliseconds,
                        WaitUntil = WaitUntilState.Load,
                    })
                    .ConfigureAwait(false),
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (PlaywrightException exception) when (IsNavigationFailure(exception))
        {
            // The site is not there: the origin of it is the answer.
            return SiteAddress.Unavailable(url);
        }

        string line = "opened " + shown;
        if (response?.Status is { } status && status >= 400)
        {
            line += " status=" + status.ToString(CultureInfo.InvariantCulture);
        }

        if (profile.Build?.Page is not null)
        {
            string? build = await BuildMarker
                .ReadAsync(page, profile.Build.Page)
                .ConfigureAwait(false);
            line += " build=" + PageText.Quote(build);
        }
        else if (layer is not null)
        {
            // The site does not say where its build is: the layer of the site knows the
            // build of the page it opened.
            string? build = await layer
                .BuildMarkerAsync(page, cancellationToken)
                .ConfigureAwait(false);
            if (build is not null)
            {
                line += " build=" + PageText.Quote(build);
            }
        }

        return new Answer(line, ExitCode.Ok);
    }

    /// <summary>
    /// The URL an open of the target goes to, as <see cref="RunOnPageAsync"/> resolves it: the
    /// layer first, then a URL of the site.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="text">The target.</param>
    /// <param name="ofLayer">True when the layer owns the target (a screen of the layer).</param>
    /// <returns>The URL, or null when the target names none.</returns>
    internal static Uri? Target(SiteProfile profile, ISiteLayer? layer, string text, out bool ofLayer)
    {
        Uri? url = layer?.OpenUrl(profile, text);
        ofLayer = url is not null;
        return url ?? Resolve(profile, text);
    }

    // The URL of the page: a path or a relative URL belongs to the base of the site, and
    // an absolute URL is an http or https URL.
    private static Uri? Resolve(SiteProfile profile, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? absolute) || !IsHttp(absolute))
            {
                return null;
            }

            return absolute;
        }

        if (text.StartsWith("//", StringComparison.Ordinal) || text.StartsWith('\\'))
        {
            // A path that starts with two slashes names the authority of another site.
            return null;
        }

        if (!Uri.TryCreate(profile.BaseUrl, text, out Uri? relative) || !IsHttp(relative))
        {
            return null;
        }

        return relative;
    }

    // Tells whether the URL is an http or https URL.
    private static bool IsHttp(Uri uri)
    {
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
    }
}
