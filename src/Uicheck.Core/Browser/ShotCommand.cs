using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The shot command: it takes the picture of one element of the page and says what the
/// picture costs. The picture is written only once the answer of the command is settled: a
/// shot refused after its picture was taken (its frame went, or moved to another origin, its tab
/// closed, or the browser failed) leaves no file behind.
/// </summary>
public sealed class ShotCommand : ElementCommand
{
    // The number of pixels that cost one token.
    private const double PixelsPerToken = 750d;

    // The most arguments of the shot: the address alone. The maximum of the command and the
    // lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 1;

    // The mode of the picture on Unix: the user alone.
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // Null in production; see the constructor that takes it.
    private readonly Func<CancellationToken, Task>? _workDone;

    /// <summary>
    /// Starts the shot command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public ShotCommand(IHostBrowser host)
        : this(host, workDone: null)
    {
    }

    /// <summary>
    /// Starts the shot command with a step at the end of its work on the element.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    /// <param name="workDone">
    /// Null in production. A test hook awaited with the token of the command once the work on
    /// the element is done and before the checks that follow it, so a test can change the page
    /// between the work and the answer.
    /// </param>
    internal ShotCommand(IHostBrowser host, Func<CancellationToken, Task>? workDone)
        : base(host) => _workDone = workDone;

    /// <inheritdoc/>
    public override string Name => "shot";

    /// <inheritdoc/>
    protected override int MaxArguments => MaxArgumentCount;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        args.Length > MaxArgumentCount ? TooMany() : null;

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
        ArgumentNullException.ThrowIfNull(session);

        // A picture taken while the frame went, or moved to another origin, is never written. The
        // frame judged is the one the command addressed at its start, the frame the picture is
        // taken in, not the current frame of the session, which may change meanwhile. The shot
        // seals its own checks around the picture: the picture is given only from the document
        // both checked, whatever checks the element command makes around its work.
        if (StartFrame() is not { } frame)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, args[0], seal, cancellationToken).ConfigureAwait(false) is { } before)
        {
            return before;
        }

        // The PNG picture of the element.
        byte[] png = await address.Locator
            .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
            .ConfigureAwait(false);

        LocatorBoundingBoxResult? box = await address.Locator.BoundingBoxAsync().ConfigureAwait(false);
        int width = box is null ? 0 : (int)Math.Round(box.Width, MidpointRounding.AwayFromZero);
        int height = box is null ? 0 : (int)Math.Round(box.Height, MidpointRounding.AwayFromZero);
        long tokens = (long)Math.Ceiling(width * (double)height / PixelsPerToken);

        if (_workDone is not null)
        {
            await _workDone(cancellationToken).ConfigureAwait(false);
        }

        if (await FrameScope.RefusalAsync(frame, args[0], seal, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        // The picture goes to the out directory of the session, with the next number of
        // the spills: the number of it is the number of the answer. It is written once the
        // answer of the command is settled, and only when that answer gives it: the checks of
        // the frame and of the tab after the work may still refuse the shot.
        string path = session.Writer.ReserveFile(".png", Name);
        WhenSettled(answer => Settle(answer, path, png));

        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{path} {width}x{height} tokens={tokens}");
        return new Answer(line, ExitCode.Ok);
    }

    // Writes the picture once the answer of the command is settled, when that answer gives it.
    private static void Settle(Answer answer, string path, byte[] picture)
    {
        if (answer.Code is not ExitCode.Ok)
        {
            return;
        }

        Write(path, picture);
    }

    // The picture of the element: it belongs to the user alone from the moment the file is
    // made. The path is a new number of the out directory, so no file is there yet: one that is
    // fails the write rather than being overwritten.
    private static void Write(string path, byte[] picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the file to its own security model.
            options.UnixCreateMode = OwnerOnlyFile;
        }

        using FileStream file = new(path, options);
        file.Write(picture);
    }
}
