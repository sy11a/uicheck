using System.Buffers;
using System.Xml;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

// The allow-list of the nuget.config of the template: a root configuration holding exactly
// one packageSources and one packageSourceMapping, each one with clear first. The sources are
// the feed of nuget.org and local folders, relative to the file, that stay inside the
// directory of the park on a way without links (so the copied file finds the copied folders
// unchanged). A folder source is mapped the one exact id Uicheck.Testing and nothing else (a
// folder source that maps nothing is refused too), and
// Uicheck.Testing is mapped only to folder sources, so that no feed can serve a package of its
// name and no folder can serve any other package; * must be mapped to nuget.org. No other
// section (credentials, config, trusted signers) is taken.
internal static class NuGetConfigAllowList
{
    // The file every reason names.
    private const string Config = ProjectReason.NuGetConfig;

    // The names of the elements.
    private const string ConfigurationName = "configuration";
    private const string SourcesName = "packageSources";
    private const string MappingName = "packageSourceMapping";
    private const string ClearName = "clear";
    private const string AddName = "add";
    private const string SourceName = "packageSource";
    private const string PackageName = "package";

    // The one feed on the network.
    private const string NuGetOrg = "https://api.nuget.org/v3/index.json";

    // The package that must come from a folder of the park.
    private const string Testing = "Uicheck.Testing";

    // The pattern of every other package.
    private const string Everything = "*";

    // The longest local folder.
    private const int MaxFolder = 260;

    // The characters of the key of a source.
    private static readonly SearchValues<char> _key =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-");

    // The characters of a pattern of a package.
    private static readonly SearchValues<char> _pattern =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-*");

    // The characters a local folder never holds: NuGet expands %VAR% in a value, and the rest
    // belong to variables, lists and globs.
    private static readonly SearchValues<char> _notInFolder = SearchValues.Create("%$;|*?<>\"");

    /// <summary>
    /// The refusal of the nuget.config of the template.
    /// </summary>
    /// <param name="document">The plain XML of the file.</param>
    /// <param name="parkDir">The whole path of the directory of the park.</param>
    /// <param name="folders">Takes the folder sources, relative to the directory of the park, each once.</param>
    /// <returns>The reason, or null when the file passes.</returns>
    internal static string? Refusal(XmlDocument document, string parkDir, List<string> folders)
    {
        XmlElement root = document.DocumentElement!;
        if (!string.Equals(root.Name, ConfigurationName, StringComparison.Ordinal))
        {
            return ProjectReason.Element(Config, root.Name);
        }

        string? refusal = SectionRefusal(root);
        if (refusal is not null)
        {
            return refusal;
        }

        XmlElement? sources = null;
        XmlElement? mapping = null;
        foreach (XmlElement section in ProjectXml.Elements(root))
        {
            switch (section.Name)
            {
                case SourcesName when sources is null:
                    {
                        sources = section;
                        break;
                    }

                case MappingName when mapping is null:
                    {
                        mapping = section;
                        break;
                    }

                case SourcesName or MappingName:
                    return ProjectReason.TwoSections(section.Name);
                default:
                    return ProjectReason.Element(Config, section.Name);
            }
        }

        if (sources is null)
        {
            return ProjectReason.NoSection(SourcesName);
        }

        if (mapping is null)
        {
            return ProjectReason.NoSection(MappingName);
        }

        // The key of each source, and whether it is a local folder.
        Dictionary<string, bool> keys = [with(StringComparer.OrdinalIgnoreCase)];
        return SourcesRefusal(sources, parkDir, keys, folders) ?? MappingRefusal(mapping, keys);
    }

    // The sources: clear first, then add elements with a key and a value.
    private static string? SourcesRefusal(
        XmlElement sources, string parkDir, Dictionary<string, bool> keys, List<string> folders)
    {
        string? refusal = SectionRefusal(sources);
        if (refusal is not null)
        {
            return refusal;
        }

        foreach (XmlElement add in ProjectXml.Elements(sources).Skip(1))
        {
            if (!string.Equals(add.Name, AddName, StringComparison.Ordinal))
            {
                return ProjectReason.Element(Config, add.Name);
            }

            refusal = ProjectXml.AttributeRefusal(
                    Config,
                    add,
                    ["key", "value"],
                    ["protocolVersion"],
                    static (attribute, value) => IsValidAdd(attribute, value))
                ?? ProjectXml.EmptyChildrenRefusal(Config, add);
            if (refusal is not null)
            {
                return refusal;
            }

            string value = add.GetAttribute("value");
            bool isFolder = !string.Equals(value, NuGetOrg, StringComparison.Ordinal);
            string? full = null;
            refusal = isFolder ? FolderRefusal(value, parkDir, out full) : null;
            if (refusal is not null)
            {
                return refusal;
            }

            if (!keys.TryAdd(add.GetAttribute("key"), isFolder))
            {
                return ProjectReason.TwoSources;
            }

            // Two values that name one folder on a file system blind to case are one source.
            string? relative = full is null ? null : Path.GetRelativePath(parkDir, full);
            if (relative is not null && !folders.Contains(relative, FolderComparer))
            {
                folders.Add(relative);
            }
        }

        return null;
    }

    // The mapping: clear first, then packageSource elements of known keys, each one holding
    // package elements with a pattern. The exact id of Uicheck.Testing wins over every prefix
    // pattern, so it must be there, and every source that holds it must be a folder; a folder
    // holds no other pattern, and nuget.org holds *. Every folder source maps a pattern: the
    // copy takes the packages of each one.
    private static string? MappingRefusal(XmlElement mapping, Dictionary<string, bool> keys)
    {
        string? refusal = SectionRefusal(mapping);
        if (refusal is not null)
        {
            return refusal;
        }

        List<(string Pattern, bool IsFolder)> patterns = [];
        HashSet<string> mapped = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (XmlElement source in ProjectXml.Elements(mapping).Skip(1))
        {
            if (!string.Equals(source.Name, SourceName, StringComparison.Ordinal))
            {
                return ProjectReason.Element(Config, source.Name);
            }

            refusal = ProjectXml.AttributeRefusal(
                Config, source, ["key"], [], static (_, value) => ProjectXml.IsOf(value, _key, 1, 64));
            if (refusal is not null)
            {
                return refusal;
            }

            if (!keys.TryGetValue(source.GetAttribute("key"), out bool isFolder))
            {
                return ProjectReason.UnknownSource;
            }

            if (ProjectXml.HasText(source))
            {
                return ProjectReason.NotPlainXml(Config);
            }

            foreach (XmlElement package in ProjectXml.Elements(source))
            {
                refusal = PackageRefusal(package);
                if (refusal is not null)
                {
                    return refusal;
                }

                patterns.Add((package.GetAttribute("pattern"), isFolder));
                _ = mapped.Add(source.GetAttribute("key"));
            }
        }

        return PatternRefusal(patterns)
            ?? (keys.Any(key => key.Value && !mapped.Contains(key.Key)) ? ProjectReason.SourceNotMapped : null);
    }

    // The patterns of the mapping, each with whether its source is a folder: a folder holds
    // Uicheck.Testing alone, Uicheck.Testing is mapped to folders only, and nuget.org holds *.
    private static string? PatternRefusal(List<(string Pattern, bool IsFolder)> patterns)
    {
        if (patterns.Exists(item => item.IsFolder && !string.Equals(item.Pattern, Testing, StringComparison.Ordinal)))
        {
            return ProjectReason.FolderPattern;
        }

        List<(string Pattern, bool IsFolder)> testing = patterns.FindAll(
            item => string.Equals(item.Pattern, Testing, StringComparison.OrdinalIgnoreCase));
        if (testing.Count is 0 || !testing.TrueForAll(item => item.IsFolder))
        {
            return ProjectReason.TestingMapping;
        }

        return patterns.Exists(item => !item.IsFolder && string.Equals(item.Pattern, Everything, StringComparison.Ordinal))
            ? null
            : ProjectReason.StarMapping;
    }

    // One package of a source of the mapping: a pattern and nothing else.
    private static string? PackageRefusal(XmlElement package)
    {
        if (!string.Equals(package.Name, PackageName, StringComparison.Ordinal))
        {
            return ProjectReason.Element(Config, package.Name);
        }

        return ProjectXml.AttributeRefusal(
                Config, package, ["pattern"], [], static (_, value) => ProjectXml.IsOf(value, _pattern, 1, 100))
            ?? ProjectXml.EmptyChildrenRefusal(Config, package);
    }

    // A section takes no attribute and no text, and its first element is an empty clear.
    // The root takes the same rule but for the clear.
    private static string? SectionRefusal(XmlElement section)
    {
        string? refusal = ProjectXml.AttributeRefusal(Config, section, [], [], static (_, _) => false);
        if (refusal is not null)
        {
            return refusal;
        }

        if (ProjectXml.HasText(section))
        {
            return ProjectReason.NotPlainXml(Config);
        }

        if (section.ParentNode is XmlDocument)
        {
            return null;
        }

        XmlElement? first = ProjectXml.Elements(section).FirstOrDefault();
        if (first is null || !string.Equals(first.Name, ClearName, StringComparison.Ordinal))
        {
            return ProjectReason.ClearFirst;
        }

        return ProjectXml.EmptyRefusal(Config, first);
    }

    // The attributes of a source: a plain key, any value (looked at on its own) and the
    // version 3 of the protocol.
    private static bool IsValidAdd(string attribute, string value)
    {
        return attribute switch
        {
            "key" => ProjectXml.IsOf(value, _key, 1, 64),
            "value" => true,
            "protocolVersion" => value is "3",
            _ => false,
        };
    }

    // A local folder: a path relative to the directory of the park (where nuget.config lies),
    // so that the copied file names the copied folder; it must lie inside the directory of
    // the park, be there and have no link on the way. Its whole path comes out.
    private static string? FolderRefusal(string value, string parkDir, out string? full)
    {
        full = FolderPath(value, parkDir, out bool isRooted);
        if (isRooted)
        {
            return ProjectReason.SourceNotRelative;
        }

        if (full is null)
        {
            return ProjectReason.SourceNotAllowed;
        }

        if (!IsBelow(full, parkDir))
        {
            return ProjectReason.SourceOutside;
        }

        if (ParkDirGuard.HasLinkOnTheWay(full))
        {
            return ProjectReason.SourceLink;
        }

        return Directory.Exists(full) ? null : ProjectReason.SourceMissing;
    }

    // The whole path of a local folder relative to the directory of the park, or null when
    // the value is a URL, a share, a variable, a path that is not plain relative (isRooted
    // then tells) or holds a character no folder of the park holds.
    private static string? FolderPath(string value, string parkDir, out bool isRooted)
    {
        isRooted = false;
        if (value.Length is 0 or > MaxFolder || value.AsSpan().ContainsAny(_notInFolder)
            || value.Any(character => char.IsControl(character)) || value.StartsWith('~'))
        {
            return null;
        }

        // NuGet takes either separator; the look takes the one that can climb out.
        string path = OperatingSystem.IsWindows() ? value : value.Replace('\\', '/');
        if (path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith("\\\\", StringComparison.Ordinal))
        {
            return null;
        }

        // A colon is a scheme of a URL, but for the drive of a rooted path on Windows.
        int colon = path.IndexOf(':', StringComparison.Ordinal);
        bool isDrive = OperatingSystem.IsWindows() && colon is 1 && char.IsAsciiLetter(path[0]);
        if (colon >= 0 && !isDrive)
        {
            return null;
        }

        // A plain relative path names the same folder whether the park anchors it or it is
        // only put below the park. A fully qualified path does not, and neither does one
        // relative to a drive (C:x) or to the root of the current drive (\x) on Windows: they
        // are read from a drive or a root of their own, and would name the folder of the park
        // from the copy too, even where they land inside the park.
        string anchored = Path.GetFullPath(path, parkDir);
        isRooted = Path.IsPathFullyQualified(path)
            || !string.Equals(anchored, Path.GetFullPath(Path.Join(parkDir, path)), StringComparison.Ordinal);
        return isRooted ? null : Path.TrimEndingDirectorySeparator(anchored);
    }

    // The comparer of two folders, the way IsBelow compares the names.
    private static StringComparer FolderComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // Tells whether the path lies below the directory, not on it. Both are whole paths; on
    // Windows the names compare without regard to case.
    private static bool IsBelow(string path, string directory)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string prefix = Path.EndsInDirectorySeparator(directory)
            ? directory
            : directory + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, comparison);
    }
}
