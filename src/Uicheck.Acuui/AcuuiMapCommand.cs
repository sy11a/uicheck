using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Acuui;

/// <summary>
/// The map command: the views, fields and actions of a screen, from its wrapper
/// (decision 0002 B5). The summary is the answer; a long map spills to the out directory.
/// </summary>
internal sealed class AcuuiMapCommand : Uicheck.Core.Browser.BrowserCommand
{
    // The number of the lines of a map that the answer may stand for without a spill.
    private const int MaxInlineLines = 20;

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly AcuuiLayer _layer;

    /// <summary>
    /// Starts the map command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    /// <param name="layer">The layer: it keeps the wrappers.</param>
    public AcuuiMapCommand(IHostBrowser host, AcuuiLayer layer)
        : base(host) => _layer = layer;

    /// <inheritdoc/>
    public override string Name => "map";

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length is not 1 || !ScreenAddress.IsScreenId(args[0]))
        {
            return new Answer("usage: map <screen>", ExitCode.Usage);
        }

        string screen = args[0];
        SiteProfile? profile = session.Context.Options.Profile;
        IPage? page = session.Browser?.Page;
        if (profile is null || page is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        // The cookies of the login live in the context: the fetch works on a blank page.
        // The wrapper comes from the origin of the site only; a build marker only from a page on it.
        _layer.KnowSite(profile);
        string origin = profile.BaseUrl.GetLeftPart(UriPartial.Authority);
        string build = string.Empty;
        if (Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url)
            && string.Equals(url.GetLeftPart(UriPartial.Authority), origin, StringComparison.Ordinal)
            && string.Equals(ScreenAddress.ScreenFromUrl(url), screen, StringComparison.Ordinal))
        {
            build = await _layer.BuildMarkerAsync(page, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        }

        ScreenWrapper? wrapper = await _layer
            .WrapperAsync(page.Context, origin, screen, build, cancellationToken)
            .ConfigureAwait(false);
        if (wrapper is null)
        {
            return new Answer("no wrapper for " + screen, ExitCode.Unavailable);
        }

        string summary = MapFormat.Summary(screen, wrapper);
        IReadOnlyList<string> lines = MapFormat.Lines(wrapper);
        if (lines.Count <= MaxInlineLines)
        {
            return new Answer(summary, ExitCode.Ok);
        }

        string path = session.Writer.ReserveFile(".txt", Name);
        await File.WriteAllTextAsync(path, string.Join('\n', lines), _utf8, cancellationToken).ConfigureAwait(false);
        string sequence = Sequence(path);
        return new Answer(summary + " (spilled " + path + "; uicheck more " + sequence + ")", ExitCode.Ok);
    }

    // The number of a reserved file: the digits in front of the dash of its name.
    private static string Sequence(string path)
    {
        string name = Path.GetFileName(path);
        int dash = name.IndexOf('-', StringComparison.Ordinal);
        return dash > 0
            && int.TryParse(name.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out int sequence)
            ? sequence.ToString(CultureInfo.InvariantCulture)
            : name;
    }
}
