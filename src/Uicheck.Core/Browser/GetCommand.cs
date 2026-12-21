using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The get command: it reads the value of an element of the page, and on a suffix of the
/// address the count, the box, the state or the style of the element. With <c>--within</c> it waits
/// for a late element: a read that misses tries again, with the rhythm of the retries of a
/// plan, until its seconds are up. A read of a suffix answers with what is there now, and
/// it never waits.
/// </summary>
public sealed class GetCommand : ElementCommand
{
    // The most arguments of the get: the address alone. The maximum of the command and the
    // lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 1;

    // The number of the matches of the address whose visibility a count looks at.
    private const int VisibleLook = 50;

    // The read of a style: it maps the properties of the suffix to their computed values
    // on the element, as the page gives them, and it is read once.
    private const string StyleScript =
        "(element, properties) => properties.map(property => property + ': ' + getComputedStyle(element).getPropertyValue(property))";

    /// <summary>
    /// Starts the get command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public GetCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "get";

    /// <inheritdoc/>
    protected override int MaxArguments => MaxArgumentCount;

    // The words of the command that are its arguments: the option of the wait is read out
    // of them, so that the strict count never counts it (a value that is no seconds is a
    // stray word, and it counts).
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        Within.WithoutOption(args.ToArray(), out _).Length > MaxArgumentCount ? TooMany() : null;

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override bool AnswersSuffixes => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        string[] words = Within.WithoutOption(args, out double seconds);
        if (seconds <= 0
            || words.Length is 0
            || AddressResolver.CarriesSuffix(words[0]))
        {
            // Without an option, and on a suffix: a read of a suffix answers with what is
            // there now (the agent asks again), and it never waits.
            return await base.RunInPageAsync(session, words, cancellationToken).ConfigureAwait(false);
        }

        return await Within.ReadAsync(
            async () => await TryOnceAsync(session, words, cancellationToken).ConfigureAwait(false),
            TimeSpan.FromSeconds(seconds),
            session.Context.Time,
            cancellationToken)
            .ConfigureAwait(false);
    }

    // One try of the get: the read of the element of the address. The second word of the
    // answer tells whether the answer is a miss that waiting may improve.
    private async Task<(Answer Answer, bool Misses)> TryOnceAsync(
        HostSession session,
        string[] words,
        CancellationToken cancellationToken)
    {
        Answer answer = await base.RunInPageAsync(session, words, cancellationToken).ConfigureAwait(false);
        return (answer, words.Length > 0 && IsMiss(answer, words[0]));
    }

    // Tells whether the answer of a get is a miss that waiting may improve: the address
    // names no element yet — the not found of an element that is late, or the no-match of a
    // bare text, the hidden fields of the layer included. A usage failure (a bad address or
    // a bad suffix), a refusal of a frame and a lost page never improve by waiting.
    private static bool IsMiss(Answer answer, string text)
    {
        return answer.Code is ExitCode.CheckFalse
            && (answer.Line == AddressResolver.NotFoundHead + text
                || answer.Line == SnapshotSearch.NoMatchLine(text)
                || answer.Line.StartsWith(SnapshotSearch.HiddenHead, StringComparison.Ordinal));
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await AnswerAsync(address, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads the element of a resolved address: its value, quoted as text of the page; on
    /// a suffix of the address, the count, the box or the style the suffix asks for. The
    /// work of the get command, in a session or on the page of a parked test.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the get.</returns>
    public static async Task<Answer> AnswerAsync(Address address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.Suffix is { } suffix)
        {
            return await SuffixAnswerAsync(address, suffix, cancellationToken).ConfigureAwait(false);
        }

        string value = await ReadAsync(address.Locator, cancellationToken).ConfigureAwait(false);
        return new Answer(PageText.Quote(value), ExitCode.Ok);
    }

    // The answer of the read the suffix of the address asks for. The count reads the whole
    // address; the box and the style read its first match, as every element command does.
    private static async Task<Answer> SuffixAnswerAsync(
        Address address,
        ElementSuffix suffix,
        CancellationToken cancellationToken)
    {
        return suffix.Kind switch
        {
            ElementSuffixKind.Count => await CountAnswerAsync(address, cancellationToken).ConfigureAwait(false),
            ElementSuffixKind.Box => await BoxAnswerAsync(address, cancellationToken).ConfigureAwait(false),
            ElementSuffixKind.State => await StateAnswerAsync(address, cancellationToken).ConfigureAwait(false),
            _ => await StyleAnswerAsync(address, suffix.Properties, cancellationToken).ConfigureAwait(false),
        };
    }

    // The count of the whole address, and the count of the visible matches among its
    // first 50: zero is data, and the answer says so instead of a miss.
    private static async Task<Answer> CountAnswerAsync(Address address, CancellationToken cancellationToken)
    {
        ILocator all = address.Matches ?? address.Locator;
        int total = await PageCall.BoundAsync(all.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        int visible = 0;
        for (int index = 0; index < Math.Min(total, VisibleLook); index++)
        {
            if (await PageCall
                .BoundAsync(all.Nth(index).IsVisibleAsync(), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false))
            {
                visible++;
            }
        }

        return new Answer(
            total.ToString(CultureInfo.InvariantCulture)
                + " (visible "
                + visible.ToString(CultureInfo.InvariantCulture)
                + ")",
            ExitCode.Ok);
    }

    // The box of the first match, in whole pixels: a match without a box (a hidden one)
    // says so instead of numbers.
    private static async Task<Answer> BoxAnswerAsync(Address address, CancellationToken cancellationToken)
    {
        LocatorBoundingBoxResult? box = await PageCall
            .BoundAsync(address.Locator.BoundingBoxAsync(), PageCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        if (box is null)
        {
            return new Answer("box hidden", ExitCode.CheckFalse);
        }

        return new Answer(
            string.Create(
                CultureInfo.InvariantCulture,
                $"box x={Whole(box.X)} y={Whole(box.Y)} w={Whole(box.Width)} h={Whole(box.Height)}"),
            ExitCode.Ok);
    }

    // The state of the first match in its fixed words, separated by ", ": the words are the
    // core's own, never text of the page.
    private static async Task<Answer> StateAnswerAsync(Address address, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> words = await ElementState.ReadAsync(address.Locator, cancellationToken).ConfigureAwait(false);
        return new Answer(string.Join(", ", words), ExitCode.Ok);
    }

    // The pixel of a coordinate of a box: the rounding of the shot.
    private static int Whole(double pixels) => (int)Math.Round(pixels, MidpointRounding.AwayFromZero);

    // The computed style of the first match, for the properties of the suffix, read in one
    // call of the page: the values are the ones the page gives, as it gives them.
    private static async Task<Answer> StyleAnswerAsync(
        Address address,
        IReadOnlyList<string> properties,
        CancellationToken cancellationToken)
    {
        string[] values = await PageCall
            .BoundAsync(
                address.Locator.EvaluateAsync<string[]>(StyleScript, properties.ToArray()),
                PageCall.Bound,
                cancellationToken)
            .ConfigureAwait(false);
        return new Answer(string.Join("; ", values), ExitCode.Ok);
    }

    // The value of an element: the inputs, the textareas and the selects give their
    // value, the checkboxes and the radios say whether they are checked, and the rest
    // gives the text it shows.
    private static async Task<string> ReadAsync(ILocator locator, CancellationToken cancellationToken)
    {
        string tag = await TagAsync(locator, cancellationToken).ConfigureAwait(false);
        if (tag is "input")
        {
            string? type = await locator.GetAttributeAsync("type").ConfigureAwait(false);
            if (IsCheck(type))
            {
                bool isChecked = await locator.IsCheckedAsync().ConfigureAwait(false);
                return isChecked ? "checked" : "unchecked";
            }

            return await locator.InputValueAsync().ConfigureAwait(false);
        }

        if (tag is "textarea" or "select")
        {
            return await locator.InputValueAsync().ConfigureAwait(false);
        }

        return await locator.InnerTextAsync().ConfigureAwait(false);
    }

    // The tag of an element: the page tells it, and the browser does not.
    private static async Task<string> TagAsync(ILocator locator, CancellationToken cancellationToken)
    {
        string tag = await PageCall
            .BoundAsync(
                locator.EvaluateAsync<string>("element => element.tagName.toLowerCase()"),
                PageCall.Bound,
                cancellationToken)
            .ConfigureAwait(false);
        return tag ?? string.Empty;
    }

    // Tells whether the type of an input is a checkbox or a radio.
    private static bool IsCheck(string? type)
    {
        return string.Equals(type, "checkbox", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "radio", StringComparison.OrdinalIgnoreCase);
    }
}
