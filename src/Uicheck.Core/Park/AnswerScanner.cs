using System.Globalization;

namespace Uicheck.Core.Park;

// A cursor over the answer of a command in a journal: it reads the answer exactly as the
// command wrote it, and a reader that meets anything else gives up.
internal sealed class AnswerScanner
{
    // The start of a quote of page text.
    private const string QuoteStart = "p\"";

    private readonly string _text;
    private int _at;

    // Starts the cursor at the start of the answer.
    internal AnswerScanner(string text) => _text = text;

    // Tells whether the whole answer was read.
    internal bool AtEnd => _at == _text.Length;

    // Tells whether a quote of page text starts at the cursor.
    internal bool AtQuote => _text.AsSpan(_at).StartsWith(QuoteStart, StringComparison.Ordinal);

    // Reads the text when it stands at the cursor.
    internal bool Take(string literal)
    {
        if (!_text.AsSpan(_at).StartsWith(literal, StringComparison.Ordinal))
        {
            return false;
        }

        _at += literal.Length;
        return true;
    }

    // Reads a quote of page text whole, from p" to the closing quote: null when none is
    // there. The escapes of the quote are skipped, so its body may hold any mark.
    internal string? Quote()
    {
        if (!AtQuote)
        {
            return null;
        }

        int index = _at + QuoteStart.Length;
        while (index < _text.Length)
        {
            char character = _text[index];
            if (character is '"')
            {
                string quote = _text[_at..(index + 1)];
                _at = index + 1;
                return quote;
            }

            index += character is '\\' ? 2 : 1;
        }

        return null;
    }

    // Reads a word: the characters up to the next space, semicolon or the end. Null when
    // the word is empty.
    internal string? Word()
    {
        int index = _at;
        while (index < _text.Length && _text[index] is not (' ' or ';'))
        {
            index++;
        }

        if (index == _at)
        {
            return null;
        }

        string word = _text[_at..index];
        _at = index;
        return word;
    }

    // Reads a whole number of plain digits; null when none is there.
    internal int? Number()
    {
        int index = _at;
        while (index < _text.Length && char.IsAsciiDigit(_text[index]))
        {
            index++;
        }

        if (index == _at ||
            !int.TryParse(_text.AsSpan(_at, index - _at), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
        {
            return null;
        }

        _at = index;
        return number;
    }

    // Reads a size the way the net command writes it: digits and group commas.
    internal bool Size()
    {
        int index = _at;
        while (index < _text.Length && (char.IsAsciiDigit(_text[index]) || _text[index] is ','))
        {
            index++;
        }

        if (index == _at)
        {
            return false;
        }

        _at = index;
        return true;
    }

    // Reads a run of plain marks: the characters up to a space, a semicolon, a double quote,
    // the start of a quote of page text or the end. Null when the run is empty.
    internal string? Plain()
    {
        int index = _at;
        while (index < _text.Length && _text[index] is not (' ' or ';' or '"')
            && !_text.AsSpan(index).StartsWith(QuoteStart, StringComparison.Ordinal))
        {
            index++;
        }

        if (index == _at)
        {
            return null;
        }

        string run = _text[_at..index];
        _at = index;
        return run;
    }

    // Reads a value: a quote of page text whole, or a word. Null when neither is there.
    internal string? QuoteOrWord() => AtQuote ? Quote() : Word();
}
