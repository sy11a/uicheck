using System.Buffers.Binary;
using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The shot command: it takes the picture of one element of the page and says what the
/// picture costs. With <c>--context</c> the picture is of an ancestor of the element instead,
/// named by a second address; with <c>--mark</c> the element is outlined in the picture
/// through an attribute the shot sets and takes away again, even when the picture fails; on
/// an element without an ancestor, a <c>--pad</c> of its own grows the picture by the given
/// pixels on every side, and a <c>--mark</c> without a <c>--pad</c> grows it by the padding
/// of a shot that names none. Without the options the picture is of the element alone. The
/// picture is written only once the answer of the command is settled: a shot refused after
/// its picture was taken (its frame went, or moved to another origin, its tab closed, or the
/// browser failed) leaves no file behind.
/// </summary>
public sealed class ShotCommand : ElementCommand
{
    // The number of pixels that cost one token.
    private const double PixelsPerToken = 750d;

    // The most arguments of the shot: the address alone. The options of the picture are read
    // out of the words first, so that the strict count counts the words left. The maximum of
    // the command and the lookup of the client take it from this constant, so that the two
    // cannot drift.
    internal const int MaxArgumentCount = 1;

    // The mode of the picture on Unix: the user alone.
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// The word of the option that names the ancestor the picture covers: an address follows
    /// it, resolved and waited for as the address of the command is.
    /// </summary>
    public const string ContextOption = "--context";

    /// <summary>
    /// The word of the option that outlines the element in the picture.
    /// </summary>
    public const string MarkOption = "--mark";

    /// <summary>
    /// The word of the option of the padding around the element: a whole number of pixels
    /// follows it, and the picture of an element without an ancestor is grown by it on every
    /// side.
    /// </summary>
    public const string PadOption = "--pad";

    // The least and the most pixels of a padding, and the padding of a shot that names none:
    // a mark without a padding of its own grows the picture by it.
    internal const int MinPad = 0;
    internal const int MaxPad = 500;
    internal const int DefaultPad = 40;

    /// <summary>
    /// The line of a word of the option of the padding that is no padding of the shot: the
    /// command line says it on an option out of its pixels too.
    /// </summary>
    public const string BadPad = "--pad takes whole pixels from 0 to 500";

    /// <summary>
    /// The line of the option of an ancestor that names no address.
    /// </summary>
    public const string NeedsContext = "--context needs an address";

    /// <summary>
    /// The line of a shot with both options of the picture of its own: the padding pads the
    /// picture of an element that has no ancestor.
    /// </summary>
    public const string ContextOrPad = "--pad and --context do not go together";
    // The attribute of the mark, and the stylesheet that draws the outline through it: fixed
    // words of the binary, never text of the page. The value of the attribute is empty.
    private const string MarkAttribute = "data-uicheck-mark";
    private const string MarkStyle = "[" + MarkAttribute + "] { outline: 2px solid red !important; }";
    private const string SetMark = "element => { element.setAttribute('" + MarkAttribute + "', ''); return true; }";
    private const string RemoveMark = "element => { element.removeAttribute('" + MarkAttribute + "'); return true; }";

    // The scroll of the page: the box of an element is of the viewport, and the padded picture
    // is taken of the whole document, whose coordinates the scroll makes of them.
    private const string ScrollScript = "() => [window.scrollX, window.scrollY]";

    // Null in production; see the constructor that takes it.
    private readonly Func<CancellationToken, Task>? _workDone;

    // The options of the running shot, for the flow of that command alone: the commands of
    // several sessions run at once, and the work of the shot reads them below the place its
    // own run read them out of the words. Null once the flow of the shot is over.
    private static readonly AsyncLocal<ShotOptions?> _options = new();

    // The options of one shot, read out of its words and found good: the address of the
    // ancestor when one is named, the pixels of the padding, the mark, and whether the
    // picture of an element without an ancestor is the padded one (a padding of its own, or
    // the padding of a mark).
    private readonly record struct ShotOptions(string? Context, int Pad, bool Mark, bool Clip);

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

    // The words of the command that are its arguments: the options of the picture are read out
    // of them, and an option that is out of its grammar is refused here, before the browser
    // comes up.
    protected override Answer? Refuse(ReadOnlySpan<string> args)
    {
        string[] words = WithoutOptions(args.ToArray(), out string? context, out string? pad, out bool mark);
        return Refusal(context, pad, mark, out _) ?? (words.Length > MaxArgumentCount ? TooMany() : null);
    }

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        // The options of the picture are read out of the words, wherever they stand: the strict
        // count of the command counts the words left, the address alone. The work of the shot
        // reads the options for the flow of this command alone, as it reads the frame the
        // command addressed.
        string[] words = WithoutOptions(args, out string? context, out string? pad, out bool mark);
        if (Refusal(context, pad, mark, out ShotOptions options) is { } usage)
        {
            return usage;
        }

        _options.Value = options;
        try
        {
            return await base.RunInPageAsync(session, words, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _options.Value = null;
        }
    }

    /// <summary>
    /// The words of a shot with its options read out, wherever the options stand: the
    /// <see cref="ContextOption"/> and the <see cref="PadOption"/> take the word after them
    /// when that word is there and starts with no dashes of an option (a word that starts
    /// with the dashes is another option, never a value: the option then names no value, and
    /// the refusal says what it takes), the <see cref="MarkOption"/> takes none, and an option
    /// word that names no value holds the empty string instead. The host counts the words left,
    /// and the client counts them for its strict word count the same way.
    /// </summary>
    /// <param name="args">The words of the command, as they came.</param>
    /// <param name="context">The word of the address of the ancestor; empty when the option
    /// took no word, null when the option is not there.</param>
    /// <param name="pad">The word of the pixels of the padding; empty when the option took no
    /// word, null when the option is not there.</param>
    /// <param name="mark">True when the option of the mark is there.</param>
    /// <returns>The words the command takes: the address alone.</returns>
    public static string[] WithoutOptions(IReadOnlyList<string> args, out string? context, out string? pad, out bool mark)
    {
        ArgumentNullException.ThrowIfNull(args);

        List<string> words = [];
        context = null;
        pad = null;
        mark = false;
        for (int index = 0; index < args.Count; index++)
        {
            string word = args[index];
            if (string.Equals(word, ContextOption, StringComparison.Ordinal))
            {
                context = OptionValue(args, index, ref index);
            }
            else if (string.Equals(word, PadOption, StringComparison.Ordinal))
            {
                pad = OptionValue(args, index, ref index);
            }
            else if (string.Equals(word, MarkOption, StringComparison.Ordinal))
            {
                mark = true;
            }
            else
            {
                words.Add(word);
            }
        }

        return [.. words];
    }

    // The value of an option that takes the word after it: that word when it is there and
    // starts with no dashes of an option (a word that starts with the dashes is another
    // option, never a value), else the empty string. The index of the option goes past the
    // value when one was taken.
    private static string OptionValue(IReadOnlyList<string> args, int index, ref int taken)
    {
        if (index + 1 < args.Count && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            taken = index + 1;
            return args[index + 1];
        }

        return string.Empty;
    }

    /// <summary>
    /// Reads the pixels of a word of the option of the padding: invariant text of a whole
    /// number, from the least to the most the shot pads. False for any other word.
    /// </summary>
    /// <param name="word">The word that follows the option.</param>
    /// <param name="pixels">The pixels of the padding.</param>
    /// <returns>True when the word is a padding of the shot.</returns>
    public static bool TryPad(string? word, out int pixels)
    {
        return int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out pixels)
            && pixels >= MinPad
            && pixels <= MaxPad;
    }

    // The refusal of the options read out of the words: an ancestor that names no address (the
    // option is there but the word after it is no address: it is missing, or it is another
    // option), a padding outside its pixels, and both at once, for the padding pads the
    // picture of an element that has no ancestor. Null with the options of the picture when
    // they are good. Without an ancestor the picture is grown by the padding when the option
    // names one, or when the mark asks for a wider picture (the padding of a shot that names
    // none); without any of the options the picture is of the element alone, as it always was.
    private static Answer? Refusal(string? context, string? pad, bool mark, out ShotOptions options)
    {
        int pixels = DefaultPad;
        if (context is not null && (context is "" || context.StartsWith("--", StringComparison.Ordinal)))
        {
            options = default;
            return new Answer(NeedsContext, ExitCode.Usage);
        }

        if (context is not null && pad is not null)
        {
            options = default;
            return new Answer(ContextOrPad, ExitCode.Usage);
        }

        if (pad is not null && !TryPad(pad, out pixels))
        {
            options = default;
            return new Answer(BadPad, ExitCode.Usage);
        }

        bool clip = context is null && (pad is not null || mark);
        options = new ShotOptions(context, pixels, mark, clip);
        return null;
    }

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

        ShotOptions options = _options.Value ?? new ShotOptions(Context: null, Pad: DefaultPad, Mark: false, Clip: false);
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, args[0], seal, cancellationToken).ConfigureAwait(false) is { } before)
        {
            return before;
        }

        (ILocator? ancestor, Answer? missing) = await AncestorAsync(options.Context, frame, session, cancellationToken)
            .ConfigureAwait(false);
        if (missing is not null)
        {
            return missing;
        }

        (byte[]? taken, int width, int height, Answer? hidden) =
            await PictureAsync(ancestor, address, options, frame).ConfigureAwait(false);
        if (hidden is not null)
        {
            return hidden;
        }

        byte[] picture = taken!;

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
        WhenSettled(answer => Settle(answer, path, picture));

        // The size and the price of the picture that is delivered, not of the element: the
        // ancestor when one is named, else the padded box cut by the browser to the document.
        return new Answer(Delivered(path, width, height, options.Mark ? args[0] : null), ExitCode.Ok);
    }

    // The line of the answer: the picture, its size and its price as the answer took them,
    // and the address the mark was drawn around, as the command was given it.
    private static string Delivered(string path, int width, int height, string? marked)
    {
        long tokens = (long)Math.Ceiling(width * (double)height / PixelsPerToken);
        string line = string.Create(CultureInfo.InvariantCulture, $"{path} {width}x{height} tokens={tokens}");
        return marked is { } address ? line + " marked " + address : line;
    }

    // The ancestor of the picture, when one is named: its locator, or the refusal that answers
    // the command instead of the picture. A second address, resolved and waited for through
    // the same machinery as the target (the layer of the site, the suffixes, the wait), inside
    // the checks the shot seals around its picture. An ancestor that does not resolve answers
    // its own failure or not found, and nothing of the page is touched.
    private async Task<(ILocator? Ancestor, Answer? Refusal)> AncestorAsync(
        string? text,
        IFrame frame,
        HostSession session,
        CancellationToken cancellationToken)
    {
        if (text is null)
        {
            return (null, null);
        }

        AddressResolution resolution = await AddressResolver
            .ResolveAsync(frame, text, session, session.Context.Options.SiteLayer, Name, cancellationToken)
            .ConfigureAwait(false);
        if (resolution.Address?.Suffix is not null)
        {
            // A suffix asks a read of an element: the ancestor of a picture is an element, and
            // it is not read.
            return (null, new Answer(ElementCommand.SuffixReadsLine, ExitCode.Usage));
        }

        if (resolution.Direct is { } direct)
        {
            return (null, direct);
        }

        if (resolution.Address is not { } ancestor)
        {
            return (null, resolution.Failure ?? new Answer("bad address: " + text, ExitCode.Usage));
        }

        return (ancestor.Locator, await AddressResolver
            .WaitAsync(ancestor.Locator, ancestor.Logical, cancellationToken)
            .ConfigureAwait(false));
    }

    // The picture of the shot, and the size of what is delivered, or the refusal that answers
    // instead of it. Of the ancestor when one is named (its own box, as the picture of an
    // element always said its size); else, without the options, the picture of the element
    // alone, as it always was; else the padded box of the element, whose size the header of
    // the file says, cut by the browser where the padding runs past an edge of the document.
    // An element without a box (a hidden one) has no picture to grow.
    private static async Task<(byte[]? Picture, int Width, int Height, Answer? Refusal)> PictureAsync(
        ILocator? ancestor,
        Address address,
        ShotOptions options,
        IFrame frame)
    {
        if (ancestor is { } context)
        {
            byte[] ofAncestor = await AncestorPictureAsync(context, address.Locator, options.Mark).ConfigureAwait(false);
            (int ofWidth, int ofHeight) = await SizeAsync(context).ConfigureAwait(false);
            return (ofAncestor, ofWidth, ofHeight, null);
        }

        if (!options.Clip)
        {
            // The picture of the element alone, and the size of it, as the shot has always
            // given them.
            byte[] ofElement = await address.Locator
                .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
                .ConfigureAwait(false);
            (int boxWidth, int boxHeight) = await SizeAsync(address.Locator).ConfigureAwait(false);
            return (ofElement, boxWidth, boxHeight, null);
        }

        LocatorBoundingBoxResult? box = await address.Locator.BoundingBoxAsync().ConfigureAwait(false);
        if (box is null)
        {
            // The element is not on the page to be grown: the picture says so, as the read
            // of a box does.
            return (null, 0, 0, new Answer("box hidden", ExitCode.CheckFalse));
        }

        byte[] taken = await PaddedPictureAsync(frame.Page, address.Locator, box, options.Pad, options.Mark)
            .ConfigureAwait(false);
        (int width, int height) = SizeOf(taken);
        return (taken, width, height, null);
    }

    // The size of the picture of a locator, as the shot has always said it: the box of the
    // element, in whole pixels. An element without a box has none of either.
    private static async Task<(int Width, int Height)> SizeAsync(ILocator locator)
    {
        LocatorBoundingBoxResult? box = await locator.BoundingBoxAsync().ConfigureAwait(false);
        return box is null
            ? (0, 0)
            : (Whole(box.Width), Whole(box.Height));
    }

    // The pixel of a coordinate of a box: the rounding of the sizes of the picture.
    private static int Whole(double pixels) => (int)Math.Round(pixels, MidpointRounding.AwayFromZero);

    // The picture of the ancestor: the picture of another element, with the outline of the mark
    // drawn through the stylesheet of the mark when it is asked for.
    private static async Task<byte[]> AncestorPictureAsync(ILocator ancestor, ILocator target, bool mark)
    {
        if (!mark)
        {
            return await ancestor.ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png })
                .ConfigureAwait(false);
        }

        return await MarkedAsync(
            target,
            async () => await ancestor
                .ScreenshotAsync(new LocatorScreenshotOptions { Type = ScreenshotType.Png, Style = MarkStyle })
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    // The picture of the element grown by its padding: the page, taken of the whole document
    // and clipped to the box of the element in the coordinates of the document, grown by the
    // padding on every side. The browser cuts the box to the document, so a padding that runs
    // past an edge of the page gives the picture that is there, and the answer says the size
    // of what is delivered. The box of the element is of the viewport: the scroll of the page
    // makes the coordinates of the document of it.
    private static async Task<byte[]> PaddedPictureAsync(
        IPage page,
        ILocator target,
        LocatorBoundingBoxResult box,
        int pad,
        bool mark)
    {
        double[] scroll = await page.EvaluateAsync<double[]>(ScrollScript).ConfigureAwait(false);
        if (!mark)
        {
            return await page.ScreenshotAsync(PaddedOptions(box, pad, scroll, style: null)).ConfigureAwait(false);
        }

        return await MarkedAsync(
            target,
            async () => await page
                .ScreenshotAsync(PaddedOptions(box, pad, scroll, MarkStyle))
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    // The options of the padded picture: the whole document, clipped to the box of the element
    // grown by the padding, with the stylesheet of the mark when the mark is drawn.
    private static PageScreenshotOptions PaddedOptions(
        LocatorBoundingBoxResult box,
        int pad,
        double[] scroll,
        string? style)
    {
        return new PageScreenshotOptions
        {
            Type = ScreenshotType.Png,
            Clip = new Clip
            {
                X = (float)(box.X + scroll[0] - pad),
                Y = (float)(box.Y + scroll[1] - pad),
                Width = (float)(box.Width + (2d * pad)),
                Height = (float)(box.Height + (2d * pad)),
            },
            FullPage = true,
            Style = style,
        };
    }

    // One picture with the outline of the mark: the attribute goes on the element, the picture
    // is taken, and the attribute goes off again in the end, even when the picture fails: the
    // page is as it was, whatever became of the picture.
    private static async Task<byte[]> MarkedAsync(ILocator target, Func<Task<byte[]>> take)
    {
        bool marked = false;
        try
        {
            _ = await target.EvaluateAsync<bool>(SetMark).ConfigureAwait(false);
            marked = true;
            return await take().ConfigureAwait(false);
        }
        finally
        {
            if (marked)
            {
                _ = await target.EvaluateAsync<bool>(RemoveMark).ConfigureAwait(false);
            }
        }
    }

    // The size of the picture that is delivered, as the header of the PNG says it: the width
    // and the height of the first block of the file, whole numbers in the order of the bytes
    // of the network. A picture too short to carry a header has none of either.
    private static (int Width, int Height) SizeOf(byte[] png)
    {
        return png.Length < 24
            ? (0, 0)
            : (
                BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)),
                BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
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
