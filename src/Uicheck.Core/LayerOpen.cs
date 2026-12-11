using System.Diagnostics.CodeAnalysis;
using Uicheck.Core.Output;

namespace Uicheck.Core;

/// <summary>
/// What a layer does with an open target it owns: it opens a URL, with a note and a tag for
/// the answer, or it refuses the target with an answer of its own and opens nothing.
/// </summary>
public sealed class LayerOpen
{
    /// <summary>
    /// The longest tag the open answer keeps.
    /// </summary>
    public const int MaxTagLength = 256;

    // The keys of the fields the core writes on the open answer after the address.
    private const string StatusKey = "status=";
    private const string BuildKey = "build=";

    private LayerOpen(Uri? url, string? note, string? tag, string? frame, Answer? refusal)
    {
        Url = url;
        Note = note;
        Tag = tag;
        Frame = frame;
        Refusal = refusal;
    }

    /// <summary>
    /// Gets the URL to open; null for a refusal.
    /// </summary>
    public Uri? Url { get; }

    /// <summary>
    /// Gets the note the open answer adds after its line; null for none, and for a note that
    /// is not one line or could pass for a field of the core (see <see cref="To"/>).
    /// </summary>
    public string? Note { get; }

    /// <summary>
    /// Gets the tag the open answer adds after the address, its status and its build; null
    /// for none, for a tag that is not one line of at most <see cref="MaxTagLength"/> characters,
    /// and for a tag that could pass for a field of the core (see <see cref="To"/>).
    /// </summary>
    public string? Tag { get; }

    /// <summary>
    /// Gets the name of the frame of the page the commands address after the open (the name
    /// the frame command takes); null for the main frame of the page. A name that does not
    /// fit the frame command is dropped (see <see cref="To"/>).
    /// </summary>
    public string? Frame { get; }

    /// <summary>
    /// Gets the answer of a refused target; null when the layer opens a URL.
    /// </summary>
    public Answer? Refusal { get; }

    /// <summary>
    /// An open of a URL.
    /// </summary>
    /// <param name="url">The URL to open.</param>
    /// <param name="note">The note after the answer line: a fixed text of the layer, one line that
    /// does not start with <c>status=</c> or <c>build=</c> and does not hold <c> status=</c> or
    /// <c> build=</c>; dropped otherwise; null for none.</param>
    /// <param name="tag">The tag after the address: one line of at most <see cref="MaxTagLength"/>
    /// characters that does not start with white space or <c>;</c>, does not start with
    /// <c>status=</c> or <c>build=</c> and does not hold <c> status=</c> or <c> build=</c>; dropped
    /// otherwise; null for none. The core's own <c>status=</c> and <c>build=</c> fields of the
    /// answer can never come from a layer's tag or note, which a layer may build from page data.</param>
    /// <param name="frame">The name of the frame of the page the commands address after the
    /// open, as the frame command takes it; null for the main frame of the page; dropped when
    /// the name does not fit the frame command.</param>
    /// <returns>The open.</returns>
    public static LayerOpen To(Uri url, string? note, string? tag, string? frame = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        string? kept = note is null || (NoBreak(note) && !HoldsCoreKey(note)) ? note : null;
        return new LayerOpen(
            url,
            kept,
            OneLine(tag) && !CoreField(tag) ? tag : null,
            frame is not null && FrameWords.Fit([frame]) ? frame : null,
            refusal: null);
    }

    /// <summary>
    /// A refused target: the answer of the open, with no navigation.
    /// </summary>
    /// <param name="answer">The answer of the open.</param>
    /// <returns>The refusal.</returns>
    public static LayerOpen Refuse(Answer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return new LayerOpen(url: null, note: null, tag: null, frame: null, refusal: answer);
    }

    // Tells whether the tag is one line the answer can hold: not empty, not longer than the
    // bound, and without a line break or another control character.
    private static bool OneLine([NotNullWhen(true)] string? tag) =>
        !string.IsNullOrEmpty(tag) && tag.Length <= MaxTagLength && NoBreak(tag);

    // Tells whether the text holds no line break and no other control character.
    private static bool NoBreak(string text)
    {
        foreach (char c in text)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029')
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the tag could pass for a field the core writes on the answer line: the
    // reasons of a check read the status right after the address, so a tag that starts with
    // white space or ';', or holds a core key, is dropped. The core's own status and build can
    // never come from a layer's tag.
    private static bool CoreField(string tag) =>
        char.IsWhiteSpace(tag[0]) || tag[0] == ';' || HoldsCoreKey(tag);

    // Tells whether the text starts with a 'status=' or 'build=' key or holds one after a space:
    // the readers of the answer find the core's fields so.
    private static bool HoldsCoreKey(string text)
    {
        return text.StartsWith(StatusKey, StringComparison.Ordinal)
            || text.StartsWith(BuildKey, StringComparison.Ordinal)
            || text.Contains(" " + StatusKey, StringComparison.Ordinal)
            || text.Contains(" " + BuildKey, StringComparison.Ordinal);
    }
}
