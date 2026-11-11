namespace Uicheck.Core.Sites;

/// <summary>
/// The name of a site: the name of the directory of the state of the site and the name
/// the command line gives (decision 0002 B4). One validator for both, so that the name
/// of a site in the file of the sites is the name of a site on the command line.
/// </summary>
public static class SiteName
{
    // The longest name a site may have.
    private const int MaxLength = 64;

    /// <summary>
    /// Tells whether the name is the name of a site: it starts with a letter or a digit,
    /// and it holds letters, digits, dots, underscores and dashes after that.
    /// </summary>
    /// <param name="name">The name to check.</param>
    /// <returns>True when the name is the name of a site; false when it is not.</returns>
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength)
        {
            return false;
        }

        if (name is "." or "..")
        {
            return false;
        }

        if (!IsLetterOrDigit(name[0]))
        {
            return false;
        }

        for (int index = 1; index < name.Length; index++)
        {
            char character = name[index];
            if (!IsLetterOrDigit(character) && character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the character is a letter or a digit of the Latin alphabet: the name
    // of a site is a name of a directory, and it travels between systems.
    private static bool IsLetterOrDigit(char character) =>
        character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9');

    /// <summary>
    /// Tells whether the text is a plain name: letters, digits, dots, underscores and
    /// dashes, and nothing else. A name that is not plain never reaches the console: it
    /// may hold control characters.
    /// </summary>
    /// <param name="text">The text to check.</param>
    /// <returns>True when the text is a plain name; false when it is not.</returns>
    public static bool IsPlain(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength)
        {
            return false;
        }

        foreach (char character in text)
        {
            bool plain = character is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9');
            if (!plain && character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
