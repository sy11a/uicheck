using System.Globalization;
using System.Security.Cryptography;

namespace Uicheck.Core.Tests.Park;

// The state of a directory tree, taken without following a link: every entry with its kind, its mode, its time, and
// the bytes of a file. Two snapshots that are equal mean that nothing in the tree was written, made or removed.
internal static class TreeSnapshot
{
    // The snapshot: one text line per entry, sorted.
    public static string[] Take(string root)
    {
        List<string> lines = [];
        if (Directory.Exists(root))
        {
            Walk(root, root, lines);
        }

        lines.Sort(StringComparer.Ordinal);
        return [.. lines];
    }

    // The entries that are in the second snapshot and not in the first, by path.
    public static string[] NewPaths(string[] before, string[] after)
    {
        HashSet<string> known = [with(StringComparer.Ordinal), .. before.Select(line => PathOf(line))];
        return [.. after.Select(line => PathOf(line)).Where(path => !known.Contains(path))];
    }

    private static string PathOf(string line) => line[..line.IndexOf('|', StringComparison.Ordinal)];

    private static void Walk(string root, string directory, List<string> lines)
    {
        lines.Add(Describe(root, directory));
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            FileSystemInfo info = new FileInfo(entry);
            bool isLink = info.LinkTarget is not null;
            if (!isLink && Directory.Exists(entry))
            {
                Walk(root, entry, lines);
            }
            else
            {
                lines.Add(Describe(root, entry));
            }
        }
    }

    private static string Describe(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        FileInfo info = new(path);
        if (info.LinkTarget is { } target)
        {
            return relative + "|link|" + target;
        }

        string mode = OperatingSystem.IsWindows() ? "-" : File.GetUnixFileMode(path).ToString();
        if (Directory.Exists(path))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{relative}|dir|{mode}|{Directory.GetLastWriteTimeUtc(path).Ticks}");
        }

        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        return string.Create(CultureInfo.InvariantCulture, $"{relative}|file|{mode}|{info.Length}|{hash}|{info.LastWriteTimeUtc.Ticks}");
    }
}
