using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The shot command: it takes the picture of one element of the page and says what the
/// picture costs.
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

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        // The PNG picture of the element.
        byte[] picture = await address.Locator
            .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
            .ConfigureAwait(false);

        // A picture taken while the frame went, or moved to another origin, is never written.
        if (session.Frame is not { } frame)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        if (FrameScope.Refusal(frame, args[0]) is { } refused)
        {
            return refused;
        }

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
