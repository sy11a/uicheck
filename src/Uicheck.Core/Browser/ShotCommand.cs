using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The shot command: it takes the picture of one element of the page and says what the
/// picture costs (decision 0002 B6, B9).
/// </summary>
public sealed class ShotCommand : ElementCommand
{
    // The number of pixels that cost one token.
    private const double PixelsPerToken = 750d;

    // The mode of the picture on Unix: the user alone.
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Starts the shot command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public ShotCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "shot";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <summary>
    /// Takes the picture of an element on a page without a session: the address is
    /// resolved and waited for as the shot command does, and the picture is handed to the
    /// caller instead of the out directory (decision 0002 B11). The caller owes the probe of
    /// the login and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the address first.</param>
    /// <param name="keep">Takes the PNG bytes of the picture and gives the answer of the step.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage page,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        Func<byte[], Answer> keep,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keep);
        return await RunOnPageAsync(
            page,
            layer,
            "shot",
            args,
            async address => keep(await PictureAsync(address.Locator).ConfigureAwait(false)),
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken)
    {
        byte[] picture = await PictureAsync(address.Locator).ConfigureAwait(false);

        // The picture goes to the out directory of the session, with the next number of
        // the spills: the number of it is the number of the answer.
        string path = session.Writer.ReserveFile(".png", Name);
        Write(path, picture);

        LocatorBoundingBoxResult? box = await address.Locator.BoundingBoxAsync().ConfigureAwait(false);
        int width = box is null ? 0 : (int)Math.Round(box.Width, MidpointRounding.AwayFromZero);
        int height = box is null ? 0 : (int)Math.Round(box.Height, MidpointRounding.AwayFromZero);
        long tokens = (long)Math.Ceiling(width * (double)height / PixelsPerToken);

        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{path} {width}x{height} tokens={tokens}");
        return new Answer(line, ExitCode.Ok);
    }

    // The PNG picture of the element.
    private static async Task<byte[]> PictureAsync(ILocator locator)
    {
        return await locator
            .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
            .ConfigureAwait(false);
    }

    // The picture of the element: it belongs to the user alone.
    private static void Write(string path, byte[] picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        File.WriteAllBytes(path, picture);
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the file to its own security model.
            return;
        }

        // The mode of the picture is the mode of the user alone.
        File.SetUnixFileMode(path, OwnerOnlyFile);
    }
}
