namespace Uicheck.Core.Host;

/// <summary>
/// The git work tree a path lies in: the walk goes up from the path to the root of it, and
/// the first directory with the entry of a git work tree in it ends the walk. No git process
/// is ever started (decision 0002 B4, B8).
/// </summary>
public static class GitWorkTree
{
    /// <summary>
    /// The entry of a git work tree: a directory in a repository, a file in a worktree or
    /// in a submodule.
    /// </summary>
    public const string EntryName = ".git";

    /// <summary>
    /// The directory that holds the entry of a git work tree for the path: the path itself
    /// or the nearest of its ancestors.
    /// </summary>
    /// <param name="path">The full path the walk starts from.</param>
    /// <returns>The directory that holds the entry, or null when there is none.</returns>
    public static string? Find(string path)
    {
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (HasGitEntry(current))
            {
                return current;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                return null;
            }

            current = parent;
        }

        return null;
    }

    /// <summary>
    /// Every directory that holds the entry of a git work tree for the path: the path itself
    /// and all of its ancestors up to the root, the nearest first. An entry that is a link,
    /// even one that points nowhere, counts.
    /// </summary>
    /// <param name="path">The full path the walk starts from.</param>
    /// <returns>The directories that hold an entry; empty when there is none.</returns>
    public static IReadOnlyList<string> FindAll(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        List<string> found = [];
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            string entry = Path.Combine(current, EntryName);
            if (HasGitEntry(current) || new FileInfo(entry).LinkTarget is not null)
            {
                found.Add(current);
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }

        return found;
    }

    // Tells whether the directory holds the entry of a git work tree: a directory in a
    // repository, a file in a worktree or in a submodule.
    private static bool HasGitEntry(string directory)
    {
        string entry = Path.Combine(directory, EntryName);
        return Directory.Exists(entry) || File.Exists(entry);
    }
}
