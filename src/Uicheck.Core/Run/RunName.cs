using System.Buffers;

namespace Uicheck.Core.Run;

// The names of a run that may reach an answer: the class of a parked test and the name of
// its file, out of a file of a child process.
internal static class RunName
{
    // The longest name of a class.
    private const int MaxLength = 64;

    // The ASCII digits.
    private static readonly SearchValues<char> _digits = SearchValues.Create("0123456789");

    // Tells whether the text holds ASCII digits alone; an empty text does too.
    internal static bool IsDigits(ReadOnlySpan<char> text) => !text.ContainsAnyExcept(_digits);

    // Tells whether the text is a name an answer may show: ^[A-Za-z][A-Za-z0-9_]{0,63}$.
    internal static bool IsClassName(string name)
    {
        if (name.Length is 0 or > MaxLength || !char.IsAsciiLetter(name[0]))
        {
            return false;
        }

        foreach (char character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '_')
            {
                return false;
            }
        }

        return true;
    }
}
