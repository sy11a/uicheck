using System.Text;
using System.Text.RegularExpressions;

namespace Uicheck.Core.Browser;

/// <summary>
/// The glob of a path: it matches the path of a URL (decision 0002 B7). A star is a run
/// without a slash, two stars are any run, and a question mark is one character. A glob
/// that starts with a slash matches the whole path; a glob that starts with another
/// thing matches anywhere in the path.
/// </summary>
public static class UrlGlob
{
    // The time a match may take: the glob comes from the command line.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Tells whether the path of a URL matches the glob.
    /// </summary>
    /// <param name="glob">The glob of the caller.</param>
    /// <param name="path">The path of the URL, with its query.</param>
    /// <returns>True when the path matches the glob.</returns>
    public static bool IsMatch(string glob, string path)
    {
        ArgumentNullException.ThrowIfNull(glob);
        ArgumentNullException.ThrowIfNull(path);

        return Build(glob).IsMatch(path);
    }

    // The pattern of the glob: a glob that starts with a slash matches the whole path,
    // and a glob that does not start with one matches anywhere in the path.
    private static Regex Build(string glob)
    {
        StringBuilder pattern = new(glob.Length + 8);
        bool whole = glob.StartsWith('/');
        if (whole)
        {
            pattern.Append('^');
        }

        for (int index = 0; index < glob.Length; index++)
        {
            char character = glob[index];
            if (character is '*')
            {
                if (index + 1 < glob.Length && glob[index + 1] is '*')
                {
                    pattern.Append(".*");
                    index++;
                }
                else
                {
                    pattern.Append("[^/]*");
                }

                continue;
            }

            pattern.Append(character is '?' ? '.' : Regex.Escape(character.ToString()));
        }

        if (whole)
        {
            pattern.Append('$');
        }

        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant, _timeout);
    }
}
