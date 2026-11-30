using System.Buffers;
using System.Xml;

namespace Uicheck.Core.Run;

// The allow-list of the four MSBuild files of the template: Parked.csproj and the three
// Directory.*.props/targets files. Each one is a root Project (the project file with
// Sdk="Microsoft.NET.Sdk", the others with no attribute) holding PropertyGroup and ItemGroup
// elements with no attribute; the properties come from a fixed list, the items are the one
// Compile item of the project file, PackageReference and PackageVersion of the packages of the
// template alone (a version pinned exactly), and Using. No other element, no Condition, no
// metadata element. Every value is a short text of a fixed set of characters, so no $(, @( or
// %( of MSBuild, no path and no target can get in.
internal static class MsBuildAllowList
{
    // The names of the elements of the structure.
    private const string ProjectName = "Project";
    private const string PropertyGroupName = "PropertyGroup";
    private const string ItemGroupName = "ItemGroup";

    // The SDK of the project file.
    private const string Sdk = "Microsoft.NET.Sdk";

    // The items the allow-list holds.
    private const string Compile = "Compile";
    private const string PackageReference = "PackageReference";
    private const string PackageVersion = "PackageVersion";
    private const string Using = "Using";

    // The properties that turn the default globs off: of every item (EmbeddedResource and
    // None among them) and of the compiled files. The project file must set both, and
    // nothing may set either on again.
    private const string DefaultItems = "EnableDefaultItems";
    private const string DefaultCompileItems = "EnableDefaultCompileItems";

    // The bits of the two defaults the project file has set off.
    private const int DefaultItemsBit = 1;
    private const int DefaultCompileItemsBit = 2;

    // The longest value of a property.
    private const int MaxPropertyValue = 64;

    // The longest version, the brackets included.
    private const int MaxVersion = 64;

    // The properties the files may set: a fixed value, or null when any short plain value is
    // allowed. Any other name is refused, in particular every name of a target, an import, a
    // path or an event of the build. The central pins of the shipped Directory.Packages.props
    // take no VersionOverride and pin the transitive packages (Microsoft.Playwright through
    // Uicheck.Testing) too.
    private static readonly Dictionary<string, string?> _properties = new(StringComparer.Ordinal)
    {
        ["TargetFramework"] = "net10.0",
        [DefaultItems] = "false",
        [DefaultCompileItems] = "false",
        ["RestorePackagesWithLockFile"] = "true",
        ["ManagePackageVersionsCentrally"] = "true",
        ["CentralPackageVersionOverrideEnabled"] = "false",
        ["CentralPackageTransitivePinningEnabled"] = "true",
        ["IsPackable"] = null,
        ["IsTestProject"] = null,
        ["Nullable"] = null,
        ["LangVersion"] = null,
        ["ImplicitUsings"] = null,
    };

    // The attributes of each item: the required ones, then the optional ones.
    private static readonly Dictionary<string, (string[] Required, string[] Optional)> _items = new(StringComparer.Ordinal)
    {
        [Compile] = (["Include"], []),
        [PackageReference] = (["Include"], ["PrivateAssets", "IncludeAssets", "ExcludeAssets"]),
        [PackageVersion] = (["Include", "Version"], []),
        [Using] = (["Include"], ["Alias", "Static"]),
    };

    // The characters of a plain value and of a package id.
    private static readonly SearchValues<char> _plain =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-");

    // The characters of the assets of a package reference: runtime; build; native.
    private static readonly SearchValues<char> _assets =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz; ");

    // The packages a PackageReference may name: those of the project file of the template. A
    // package of nuget.org brings its build/*.targets, its analyzers and its source generators
    // into the build, so no other id passes. NuGet compares ids without regard to case.
    private static readonly HashSet<string> _references =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "Uicheck.Testing", "NUnit", "NUnit3TestAdapter", "Microsoft.NET.Test.Sdk",
    ];

    // The packages a PackageVersion may pin: those of the template, the transitive Playwright
    // packages of Uicheck.Testing among them.
    private static readonly HashSet<string> _versions =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "Uicheck.Testing", "NUnit", "NUnit3TestAdapter", "Microsoft.NET.Test.Sdk",
        "Microsoft.Playwright", "Microsoft.Playwright.NUnit",
    ];

    // The characters of the suffix of a pinned version: [1.2.3-dirty], [1.2.3-beta.1].
    private static readonly SearchValues<char> _suffix =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.-");

    // The characters of a namespace and of an alias of a global using.
    private static readonly SearchValues<char> _namespace =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._");

    private static readonly SearchValues<char> _identifier =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>
    /// The refusal of one MSBuild file of the template.
    /// </summary>
    /// <param name="file">The name of the file, one of the template.</param>
    /// <param name="document">The plain XML of the file.</param>
    /// <returns>The reason, or null when the file passes.</returns>
    internal static string? Refusal(string file, XmlDocument document)
    {
        bool isProject = string.Equals(file, ProjectReason.ProjectFile, StringComparison.Ordinal);
        XmlElement root = document.DocumentElement!;
        if (!string.Equals(root.Name, ProjectName, StringComparison.Ordinal))
        {
            return ProjectReason.Element(file, root.Name);
        }

        string? refusal = isProject
            ? ProjectXml.AttributeRefusal(file, root, ["Sdk"], [], static (_, value) => string.Equals(value, Sdk, StringComparison.Ordinal))
            : ProjectXml.AttributeRefusal(file, root, [], [], static (_, _) => false);
        if (refusal is not null)
        {
            return refusal;
        }

        if (ProjectXml.HasText(root))
        {
            return ProjectReason.NotPlainXml(file);
        }

        int compiles = 0;
        int defaultsOff = 0;
        HashSet<string> packages = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (XmlElement group in ProjectXml.Elements(root))
        {
            refusal = group.Name switch
            {
                PropertyGroupName => PropertyGroupRefusal(file, group, ref defaultsOff),
                ItemGroupName => ItemGroupRefusal(file, group, isProject, packages, ref compiles),
                _ => ProjectReason.Element(file, group.Name),
            };
            if (refusal is not null)
            {
                return refusal;
            }
        }

        if (!isProject)
        {
            return null;
        }

        if ((defaultsOff & DefaultItemsBit) is 0)
        {
            return ProjectReason.NoDefaultItemsOff;
        }

        if ((defaultsOff & DefaultCompileItemsBit) is 0)
        {
            return ProjectReason.NoDefaultCompileItemsOff;
        }

        return compiles switch
        {
            0 => ProjectReason.NoCompile,
            1 => null,
            _ => ProjectReason.TwoCompiles,
        };
    }

    // A group of properties: no attribute, no text; each property of the list, with no
    // attribute and no child element, and a value of its form. The bits of the two defaults
    // set off are added to defaultsOff.
    private static string? PropertyGroupRefusal(string file, XmlElement group, ref int defaultsOff)
    {
        string? refusal = GroupRefusal(file, group);
        if (refusal is not null)
        {
            return refusal;
        }

        foreach (XmlElement property in ProjectXml.Elements(group))
        {
            string name = property.Name;
            if (!_properties.TryGetValue(name, out string? fixedValue))
            {
                return ProjectReason.Element(file, name);
            }

            refusal = ProjectXml.AttributeRefusal(file, property, [], [], static (_, _) => false)
                ?? ProjectXml.ChildRefusal(file, property);
            if (refusal is not null)
            {
                return refusal;
            }

            string value = property.InnerText;
            bool valid = fixedValue is null
                ? ProjectXml.IsOf(value, _plain, 0, MaxPropertyValue)
                : string.Equals(value, fixedValue, StringComparison.Ordinal);
            if (!valid)
            {
                return ProjectReason.Value(file, name);
            }

            defaultsOff |= name switch
            {
                DefaultItems => DefaultItemsBit,
                DefaultCompileItems => DefaultCompileItemsBit,
                _ => 0,
            };
        }

        return null;
    }

    // A group of items: no attribute, no text; each item of the list, with its attributes,
    // no metadata element and no text. Compile is the project file's alone. A package item
    // names a package of the template, each one once in the file (packages takes the
    // items already seen).
    private static string? ItemGroupRefusal(
        string file, XmlElement group, bool isProject, HashSet<string> packages, ref int compiles)
    {
        string? refusal = GroupRefusal(file, group);
        if (refusal is not null)
        {
            return refusal;
        }

        foreach (XmlElement item in ProjectXml.Elements(group))
        {
            string name = item.Name;
            bool isCompile = string.Equals(name, Compile, StringComparison.Ordinal);
            if (!_items.TryGetValue(name, out (string[] Required, string[] Optional) attributes) || (isCompile && !isProject))
            {
                return ProjectReason.Element(file, name);
            }

            refusal = ProjectXml.AttributeRefusal(
                    file,
                    item,
                    attributes.Required,
                    attributes.Optional,
                    (attribute, value) => IsValid(name, attribute, value))
                ?? ProjectXml.ChildRefusal(file, item);
            if (refusal is not null)
            {
                return refusal;
            }

            if (ProjectXml.HasText(item))
            {
                return ProjectReason.NotPlainXml(file);
            }

            if (!IsTemplatePackage(name, item.GetAttribute("Include"), packages))
            {
                return ProjectReason.NotInTemplate(file);
            }

            compiles += isCompile ? 1 : 0;
        }

        return null;
    }

    // A group takes no attribute (no Condition, no Label) and no text.
    private static string? GroupRefusal(string file, XmlElement group)
    {
        string? refusal = ProjectXml.AttributeRefusal(file, group, [], [], static (_, _) => false);
        return refusal ?? (ProjectXml.HasText(group) ? ProjectReason.NotPlainXml(file) : null);
    }

    // Tells whether the value of the attribute of the item is of its form. The one compiled
    // glob is the top of parked/, never parked/pending/.
    private static bool IsValid(string item, string attribute, string value)
    {
        return (item, attribute) switch
        {
            (Compile, "Include") => value is "parked/*.cs" or "parked\\*.cs",
            (PackageReference or PackageVersion, "Include") => ProjectXml.IsOf(value, _plain, 1, 100),
            (PackageReference, _) => ProjectXml.IsOf(value, _assets, 1, 128),
            (PackageVersion, "Version") => IsExactVersion(value),
            (Using, "Include") => ProjectXml.IsOf(value, _namespace, 1, 200),
            (Using, "Alias") => ProjectXml.IsOf(value, _identifier, 1, 64),
            (Using, "Static") => value is "true" or "false",
            _ => false,
        };
    }

    // Tells whether the item is no package item, or a package item of a package of the
    // template that the file has not named before for the same item.
    private static bool IsTemplatePackage(string item, string id, HashSet<string> packages)
    {
        HashSet<string>? allowed = item switch
        {
            PackageReference => _references,
            PackageVersion => _versions,
            _ => null,
        };
        return allowed is null || (allowed.Contains(id) && packages.Add(item + " " + id));
    }

    // Tells whether the version is one exact version in brackets: [x.y.z] or
    // [x.y.z-suffix]. A plain version is a lower bound to NuGet, and a range or a floating
    // version lets the restore take another package.
    private static bool IsExactVersion(string value)
    {
        if (value.Length is < 7 or > MaxVersion || value[0] is not '[' || value[^1] is not ']')
        {
            return false;
        }

        string inner = value[1..^1];
        int dash = inner.IndexOf('-', StringComparison.Ordinal);
        string[] numbers = (dash < 0 ? inner : inner[..dash]).Split('.');
        bool isNumbered = numbers.Length is 3
            && Array.TrueForAll(numbers, number => number.Length is > 0 and <= 9 && number.All(character => char.IsAsciiDigit(character)));
        return isNumbered && (dash < 0 || ProjectXml.IsOf(inner[(dash + 1)..], _suffix, 1, MaxVersion));
    }
}
