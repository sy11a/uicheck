using Uicheck.Core.Sites;

namespace Uicheck.Core.Run;

/// <summary>
/// Finds the <c>dotnet</c> a run starts: <c>DOTNET_HOST_PATH</c> when it is a whole path to a
/// file, else the first whole entry of <c>PATH</c> that holds <c>dotnet</c> (<c>dotnet.exe</c>
/// on Windows). A relative entry is skipped (it would be looked up from the current directory),
/// and so is any candidate inside an excluded directory (the directory of the park, the state
/// directory that holds the copy, the current directory): the candidate is looked at as
/// written and with every link on its way resolved, its folder too, against the excluded
/// directories as written and resolved (ignoring case on Windows and macOS).
/// </summary>
public static class DotnetLocator
{
    /// <summary>
    /// The variable the SDK sets to the <c>dotnet</c> that runs it.
    /// </summary>
    public const string HostPathVariable = "DOTNET_HOST_PATH";

    /// <summary>
    /// The variable of the search path.
    /// </summary>
    public const string PathVariable = "PATH";

    // The most links one path may lead through, as the kernel allows (ELOOP).
    private const int MaxLinks = 40;

    /// <summary>
    /// Finds <c>dotnet</c>.
    /// </summary>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="excluded">The directories no candidate may lie in; each a whole path.</param>
    /// <returns>The whole path of <c>dotnet</c>; null when none was found.</returns>
    public static string? Find(IUserEnvironment environment, IReadOnlyList<string> excluded)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(excluded);

        // The variable may reach uicheck without anyone choosing it (a dotnet run, a local
        // tool): it takes the same exclusion as an entry of the search path.
        string? hostPath = environment.Variable(HostPathVariable);
        if (IsWhole(hostPath) && IsAllowed(hostPath!, excluded))
        {
            return hostPath;
        }

        string name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        foreach (string entry in (environment.Variable(PathVariable) ?? string.Empty).Split(Path.PathSeparator))
        {
            if (!IsWhole(entry))
            {
                continue;
            }

            string candidate = Path.Combine(entry, name);
            if (IsAllowed(candidate, excluded))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The root of a <c>dotnet</c>: the folder of the file its links end on, where its
    /// <c>host/fxr</c> lies; the run gives it to the child as <c>DOTNET_ROOT</c>.
    /// </summary>
    /// <param name="dotnet">The whole path of <c>dotnet</c>, as <see cref="Find"/> gave it.</param>
    /// <returns>The whole path of its folder.</returns>
    public static string RootOf(string dotnet)
    {
        ArgumentNullException.ThrowIfNull(dotnet);

        string real;
        try
        {
            real = Resolve(dotnet, 0) ?? dotnet;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            real = dotnet;
        }

        return Path.GetDirectoryName(Path.GetFullPath(real)) ?? real;
    }

    // Tells whether an entry of the search path is a whole path that lies outside the excluded
    // directories, as written and with every link on its way resolved, against the excluded
    // directories as written and resolved; false when it cannot be looked at.
    internal static bool IsOutside(string folder, IReadOnlyList<string> excluded)
    {
        if (!IsWhole(folder))
        {
            return false;
        }

        try
        {
            string? realFolder = Resolve(folder, 0);
            if (realFolder is null)
            {
                return false;
            }

            List<string> roots = RootsOf(excluded);
            return !IsInside(folder, roots) && !IsInside(realFolder, roots);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    // A whole path: rooted with its drive, no relative step.
    private static bool IsWhole(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    // A file there, and neither it, its folder nor the file and folder with every link on the
    // way resolved inside an excluded directory, as written or resolved.
    private static bool IsAllowed(string candidate, IReadOnlyList<string> excluded)
    {
        try
        {
            if (!File.Exists(candidate))
            {
                return false;
            }

            string? folder = Path.GetDirectoryName(Path.GetFullPath(candidate));
            string? realFolder = folder is null ? null : Resolve(folder, 0);
            string? realFile = Resolve(candidate, 0);
            if (realFolder is null || realFile is null)
            {
                // A way of too many links is not followed, nor taken.
                return false;
            }

            List<string> roots = RootsOf(excluded);
            return !IsInside(candidate, roots) && !IsInside(realFolder, roots) && !IsInside(realFile, roots);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // A candidate that cannot be looked at is not taken.
            return false;
        }
    }

    // The excluded directories as written and with every link on their way resolved.
    private static List<string> RootsOf(IReadOnlyList<string> excluded)
    {
        List<string> roots = [];
        foreach (string directory in excluded)
        {
            if (string.IsNullOrEmpty(directory))
            {
                continue;
            }

            roots.Add(directory);
            if (Resolve(directory, 0) is { } realDirectory)
            {
                roots.Add(realDirectory);
            }
        }

        return roots;
    }

    // The path with every link on its way resolved, step by step from its root, the way the
    // system walks it; a step that is missing is kept as written. Null after too many links.
    private static string? Resolve(string path, int links)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetPathRoot(full) ?? string.Empty;
        string current = root;
        string[] steps = full[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (string step in steps)
        {
            string next = Path.Combine(current, step);
            string? target = new FileInfo(next).LinkTarget;
            if (target is null)
            {
                current = next;
                continue;
            }

            links++;
            if (links > MaxLinks)
            {
                return null;
            }

            // A relative target is read from the folder of the link; the target may hold
            // links of its own on its way.
            string? resolved = Resolve(Path.GetFullPath(target, current), links);
            if (resolved is null)
            {
                return null;
            }

            current = resolved;
        }

        return current;
    }

    // Tells whether the path is one of the directories or lies below one.
    private static bool IsInside(string path, IReadOnlyList<string> excluded)
    {
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string full = Path.GetFullPath(path);
        foreach (string directory in excluded)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            if (string.Equals(full, root, comparison)
                || full.StartsWith(root + Path.DirectorySeparatorChar, comparison)
                || full.StartsWith(root + Path.AltDirectorySeparatorChar, comparison))
            {
                return true;
            }
        }

        return false;
    }
}
