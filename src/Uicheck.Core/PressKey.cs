using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core;

/// <summary>
/// The grammar of the key of the press command, checked before the browser sees the key: a
/// key, or a chord of modifiers and one key joined by <c>+</c> (<c>Control+Shift+s</c>). The
/// modifiers are <c>Alt</c>, <c>Control</c>, <c>ControlOrMeta</c>, <c>Meta</c> and
/// <c>Shift</c>, each at most once and only before the key. The key is a key name of the US
/// keyboard of Playwright (<c>Escape</c>, <c>Enter</c>, <c>F2</c>, <c>ArrowDown</c>,
/// <c>KeyA</c>, <c>Digit1</c>, a modifier alone, ...) or one printable ASCII character other
/// than the space, the quote and the backslash (<c>s</c>, <c>F</c>, <c>+</c>). Names are
/// case-sensitive, as Playwright reads them; anything else is refused.
/// </summary>
public static class PressKey
{
    /// <summary>
    /// The most characters a key may hold.
    /// </summary>
    public const int MaxChars = 64;

    // The most characters of a refused key the answer shows.
    private const int MaxShown = 40;

    // The modifiers of a chord.
    private static readonly HashSet<string> _modifiers =
        new(["Alt", "Control", "ControlOrMeta", "Meta", "Shift"], StringComparer.Ordinal);

    // The key names of the modifiers by their side: pressed alone, each holds its modifier.
    private static readonly HashSet<string> _held =
        new(
            ["ShiftLeft", "ShiftRight", "ControlLeft", "ControlRight", "AltLeft", "AltRight", "MetaLeft", "MetaRight"],
            StringComparer.Ordinal);

    // The key names: the named keys of the US keyboard of Playwright, without the media and
    // the volume keys.
    private static readonly HashSet<string> _names = Names();

    /// <summary>
    /// Tells whether a key fits the grammar.
    /// </summary>
    /// <param name="key">The key as the agent typed it.</param>
    /// <returns>True when the key may reach the browser.</returns>
    public static bool IsValid(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxChars)
        {
            return false;
        }

        List<string> tokens = Split(key);
        HashSet<string> held = [with(StringComparer.Ordinal)];
        for (int index = 0; index < tokens.Count - 1; index++)
        {
            if (!_modifiers.Contains(tokens[index]) || !held.Add(tokens[index]))
            {
                return false;
            }
        }

        string last = tokens[^1];
        return !held.Contains(last) && (_modifiers.Contains(last) || _names.Contains(last) || IsCharacter(last));
    }

    /// <summary>
    /// The refusal of a key that does not fit the grammar: <c>bad key: "&lt;key&gt;"</c>, exit 2.
    /// The key is the caller's own text: it is escaped and cut, so it never breaks the line.
    /// </summary>
    /// <param name="key">The key as the agent typed it.</param>
    /// <returns>Null when the key fits; the answer of the caller otherwise.</returns>
    public static Answer? Refusal(string? key)
    {
        return IsValid(key)
            ? null
            : new Answer("bad key: " + PageText.QuoteOwn(key ?? string.Empty, MaxShown), ExitCode.Usage);
    }

    // The tokens of a key, split the way Playwright splits it: a '+' after a token ends it, so
    // a '+' that starts a token is the character itself (Control++ is Control and +).
    private static List<string> Split(string key)
    {
        List<string> tokens = [];
        int start = 0;
        for (int index = 0; index < key.Length; index++)
        {
            if (key[index] is '+' && index > start)
            {
                tokens.Add(key[start..index]);
                start = index + 1;
            }
        }

        tokens.Add(key[start..]);
        return tokens;
    }

    /// <summary>
    /// Tells whether a key holds a modifier: a chord, or a modifier pressed alone. Such a
    /// press holds the modifier down while it runs.
    /// </summary>
    /// <param name="key">The key as the agent typed it.</param>
    /// <returns>True when a token of the key is a modifier.</returns>
    public static bool HoldsModifier(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Split(key).Exists(token => _modifiers.Contains(token) || _held.Contains(token));
    }

    // Tells whether a token is one printable ASCII character other than the space, the quote
    // and the backslash: an accepted key is shown as it is in the answer, and neither may
    // reach the line there (the keys Quote and Backslash press them).
    private static bool IsCharacter(string token) =>
        token.Length is 1 && token[0] is > ' ' and < '\u007F' and not ('"' or '\\');

    // The key names of the grammar.
    private static HashSet<string> Names()
    {
        HashSet<string> names = new(
            [
                "Escape", "Enter", "Tab", "Backspace", "Delete", "Insert", "Space",
                "Home", "End", "PageUp", "PageDown",
                "ArrowLeft", "ArrowUp", "ArrowRight", "ArrowDown",
                "Backquote", "Minus", "Equal", "Backslash", "BracketLeft", "BracketRight",
                "Semicolon", "Quote", "Comma", "Period", "Slash",
                "CapsLock", "NumLock", "ScrollLock", "PrintScreen", "Pause", "ContextMenu",
                "ShiftLeft", "ShiftRight", "ControlLeft", "ControlRight",
                "AltLeft", "AltRight", "MetaLeft", "MetaRight",
                "NumpadDivide", "NumpadMultiply", "NumpadSubtract", "NumpadAdd",
                "NumpadDecimal", "NumpadEnter",
            ],
            StringComparer.Ordinal);
        for (int number = 1; number <= 12; number++)
        {
            _ = names.Add("F" + number.ToString(CultureInfo.InvariantCulture));
        }

        for (int digit = 0; digit <= 9; digit++)
        {
            string text = digit.ToString(CultureInfo.InvariantCulture);
            _ = names.Add("Digit" + text);
            _ = names.Add("Numpad" + text);
        }

        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            _ = names.Add("Key" + letter);
        }

        return names;
    }
}
