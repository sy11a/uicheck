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

    private LayerOpen(Uri? url, string? note, string? tag, Answer? refusal)
    {
        Url = url;
        Note = note;
        Tag = tag;
        Refusal = refusal;
    }

    /// <summary>
    /// Gets the URL to open; null for a refusal.
    /// </summary>
    public Uri? Url { get; }

    /// <summary>
    /// Gets the note the open answer adds after its line; null for none.
    /// </summary>
    public string? Note { get; }

    /// <summary>
    /// Gets the tag the open answer adds after the address, its status and its build; null
    /// for none, and for a tag that is not one line of at most <see cref="MaxTagLength"/> characters.
    /// </summary>
    public string? Tag { get; }

    /// <summary>
    /// Gets the answer of a refused target; null when the layer opens a URL.
    /// </summary>
    public Answer? Refusal { get; }

    /// <summary>
    /// An open of a URL.
    /// </summary>
    /// <param name="url">The URL to open.</param>
    /// <param name="note">The note after the answer line: a fixed text of the layer; null for none.</param>
    /// <param name="tag">The tag after the address: one line of at most <see cref="MaxTagLength"/>
    /// characters, dropped otherwise; null for none.</param>
    /// <returns>The open.</returns>
    public static LayerOpen To(Uri url, string? note, string? tag)
    {
        ArgumentNullException.ThrowIfNull(url);
        return new LayerOpen(url, note, OneLine(tag) ? tag : null, refusal: null);
    }

    /// <summary>
    /// A refused target: the answer of the open, with no navigation.
    /// </summary>
    /// <param name="answer">The answer of the open.</param>
    /// <returns>The refusal.</returns>
    public static LayerOpen Refuse(Answer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return new LayerOpen(url: null, note: null, tag: null, refusal: answer);
    }

    // Tells whether the tag is one line the answer can hold: not empty, not longer than the
    // bound, and without a line break or another control character.
    private static bool OneLine(string? tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length > MaxTagLength)
        {
            return false;
        }

        foreach (char c in tag)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029')
            {
                return false;
            }
        }

        return true;
    }
}
