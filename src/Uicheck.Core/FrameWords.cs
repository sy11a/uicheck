using System.Buffers;

namespace Uicheck.Core;

/// <summary>
/// The words of the frame command, shared by the command, the plans and the parked tests:
/// <c>frame top</c> (the main frame of the page), <c>frame #&lt;id&gt;</c> (the frame of the
/// frame element with that id) and <c>frame &lt;name&gt;</c> (a frame name of the layer of the
/// site).
/// </summary>
public static class FrameWords
{
    /// <summary>
    /// The name of the main frame of the page.
    /// </summary>
    public const string Top = "top";

    /// <summary>
    /// The line of words the command does not take.
    /// </summary>
    public const string Refused = "frame takes top, #<id> or a frame name";

    // The longest id and the longest name of a frame the command takes.
    private const int MaxId = 128;
    private const int MaxName = 64;

    // The marks of an id.
    private static readonly SearchValues<char> _idMarks = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-:.");

    // The marks of a name.
    private static readonly SearchValues<char> _nameMarks = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyz0123456789_-");

    /// <summary>
    /// Tells whether the words fit the command: one word, <c>top</c>, <c>#</c> and an id of
    /// letters, digits, <c>_</c>, <c>-</c>, <c>:</c> and <c>.</c>, or a name of lower-case
    /// letters, digits, <c>_</c> and <c>-</c> that starts with a letter. The words are echoed by
    /// the answer, so nothing else is taken.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>True when they fit.</returns>
    public static bool Fit(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count is 1 && Fits(args[0]);
    }

    /// <summary>
    /// The id of a <c>#&lt;id&gt;</c> name; null for any other name.
    /// </summary>
    /// <param name="name">The name of the frame, as <see cref="Fit"/> took it.</param>
    /// <returns>The id without its <c>#</c>.</returns>
    public static string? Id(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith('#') ? name[1..] : null;
    }

    // Tells whether one word is a name of a frame the command takes.
    private static bool Fits(string? word)
    {
        if (string.IsNullOrEmpty(word))
        {
            return false;
        }

        if (word.StartsWith('#'))
        {
            return word.Length is > 1 and <= MaxId + 1
                && word.AsSpan(1).IndexOfAnyExcept(_idMarks) < 0;
        }

        return word.Length <= MaxName
            && char.IsAsciiLetterLower(word[0])
            && word.AsSpan().IndexOfAnyExcept(_nameMarks) < 0;
    }
}
