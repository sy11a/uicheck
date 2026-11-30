using System.Globalization;

namespace Uicheck.Core.Run;

// The reasons the guard of the test project and its copy refuse it: fixed short phrases. A
// reason names at most one of the files of the root by its fixed name, a fixed label of the
// other files, and the name of an element or an attribute only when that name is one of a
// fixed vocabulary; never a value, a path, a name of a file of the operator or other text of a
// file.
internal static class ProjectReason
{
    // The five files of the template, in the root of the directory of the park.
    internal const string ProjectFile = "Parked.csproj";
    internal const string BuildProps = "Directory.Build.props";
    internal const string BuildTargets = "Directory.Build.targets";
    internal const string PackagesProps = "Directory.Packages.props";
    internal const string NuGetConfig = "nuget.config";

    // The lock file of the restore, beside the template.
    internal const string LockFile = "packages.lock.json";

    // The labels of the other files the copy takes: a reason names them by the label alone.
    internal const string ParkedFile = "parked file";
    internal const string Baseline = "baseline";
    internal const string Package = "package";

    // The files of the root that MSBuild, the SDK or the test runner read on their own.
    internal const string TwoProjects = "two project files";
    internal const string Solution = "solution file";
    internal const string User = "user file";
    internal const string Response = "response file";
    internal const string GlobalJson = "global.json";
    internal const string RunSettings = "runsettings file";
    internal const string TestSettings = "testsettings file";
    internal const string RuntimeConfig = "runtimeconfig.template.json";
    internal const string DotnetConfig = "dotnet.config";
    internal const string TestConfig = "testconfig.json";
    internal const string AppConfig = "app.config";

    // The directory of the accepted tests.
    internal const string ParkedLink = "parked is a link";
    internal const string ParkedProject = "parked: project file";
    internal const string TooManyTests = "parked: more than 500 tests";
    internal const string TooManyBaselines = "parked: more than 1000 baselines";
    internal const string ParkedTooLarge = "parked: larger than 200 MB in total";

    // The packages of the folder sources.
    internal const string TooManyPackages = "packages: more than 100";
    internal const string PackagesTooLarge = "packages: larger than 200 MB in total";

    // The rules of the project file itself.
    internal const string NoDefaultItemsOff = ProjectFile + ": no EnableDefaultItems";
    internal const string NoDefaultCompileItemsOff = ProjectFile + ": no EnableDefaultCompileItems";
    internal const string NoCompile = ProjectFile + ": no Compile item";
    internal const string TwoCompiles = ProjectFile + ": two Compile items";

    // The rules of the configuration of NuGet.
    internal const string ClearFirst = NuGetConfig + ": clear not first";
    internal const string SourceNotAllowed = NuGetConfig + ": source not allowed";
    internal const string SourceNotRelative = NuGetConfig + ": source not relative";
    internal const string SourceOutside = NuGetConfig + ": source outside parkDir";
    internal const string SourceLink = NuGetConfig + ": source through a link";
    internal const string SourceMissing = NuGetConfig + ": source folder missing";
    internal const string TwoSources = NuGetConfig + ": two sources of one key";
    internal const string UnknownSource = NuGetConfig + ": mapping of unknown source";
    internal const string TestingMapping = NuGetConfig + ": Uicheck.Testing not mapped to a folder only";
    internal const string FolderPattern = NuGetConfig + ": folder source maps more than Uicheck.Testing";
    internal const string StarMapping = NuGetConfig + ": * not mapped to nuget.org";
    internal const string SourceNotMapped = NuGetConfig + ": source not mapped";

    // The copy: a file that could not be read or written, and the build folder itself.
    internal const string NotCopied = "could not be copied";
    internal const string BuildFolderExists = "build folder exists";
    internal const string BuildFolderLink = "build folder through a link";

    // The bytes of one megabyte.
    private const long Megabyte = 1024 * 1024;

    // The names of elements and attributes a reason may show: those of MSBuild the guard
    // names, the properties of the allow-list and the elements and attributes of nuget.config.
    // Any other name is unknown.
    private static readonly HashSet<string> _vocabulary =
    [
        with(StringComparer.Ordinal),
        "Project", "PropertyGroup", "ItemGroup", "Target", "Import", "ImportGroup", "UsingTask",
        "Exec", "Sdk", "Condition", "Label", "InitialTargets", "DefaultTargets", "TreatAsLocalProperty",
        "Choose", "When", "Otherwise", "ItemDefinitionGroup", "ProjectExtensions", "Compile",
        "PackageReference", "PackageVersion", "Using", "ProjectReference", "Reference", "None",
        "Content", "EmbeddedResource", "Include", "Exclude", "Remove", "Update", "Version",
        "PrivateAssets", "IncludeAssets", "ExcludeAssets", "Alias", "Static",
        "TargetFramework", "EnableDefaultItems", "EnableDefaultCompileItems",
        "RestorePackagesWithLockFile", "ManagePackageVersionsCentrally",
        "CentralPackageVersionOverrideEnabled", "CentralPackageTransitivePinningEnabled", "IsPackable",
        "IsTestProject", "Nullable", "LangVersion", "ImplicitUsings",
        "configuration", "packageSources", "packageSourceMapping", "clear", "add",
        "packageSource", "package", "key", "value", "protocolVersion", "pattern", "config",
        "packageSourceCredentials", "apikeys", "disabledPackageSources", "trustedSigners",
        "fallbackPackageFolders", "packageRestore", "bindingRedirects", "packageManagement",
        "activePackageSource", "auditSources",
    ];

    // A file of the root that is not there.
    internal static string Missing(string file) => "missing " + file;

    // A second file of the name of a file of the root, in another case.
    internal static string OtherCase(string file) => file + ": second file in other case";

    // A file that is a link, a directory or no regular file.
    internal static string NotRegular(string file) => file + ": not a regular file";

    // A file that another user owns.
    internal static string NotOwned(string file) => file + ": not owned by the user";

    // A file the group or the others may write.
    internal static string Writable(string file) => file + ": writable by others";

    // A file with no bytes: a pipe shows none either, and is never opened.
    internal static string Empty(string file) => file + ": empty";

    // A file over its limit.
    internal static string TooLarge(string file, long maxBytes) =>
        file + string.Create(CultureInfo.InvariantCulture, $": larger than {maxBytes / Megabyte} MB");

    // A file that is no plain XML: a DTD, an entity, a processing instruction, character
    // data, a namespace, text where none belongs or a depth over the limit.
    internal static string NotPlainXml(string file) => file + ": not plain XML";

    // A file MSBuild, the dotnet host or NuGet look for above the build folder of the copy.
    internal static string BuildFolderUnder(string file) => "build folder under a " + file;

    // An element the allow-list does not hold at its place.
    internal static string Element(string file, string name) =>
        file + (IsShowable(name) ? ": element " + name : ": unknown element");

    // An attribute the allow-list does not hold on its element.
    internal static string Attribute(string file, string name) =>
        file + (IsShowable(name) ? ": attribute " + name : ": unknown attribute");

    // An attribute the allow-list wants that is not there; the name is the element and the
    // attribute, for example Project.Sdk.
    internal static string NoAttribute(string file, string name) =>
        file + (IsShowable(name) ? ": no " + name : ": unknown attribute");

    // A value outside the form the allow-list gives to the property or the attribute.
    internal static string Value(string file, string name) =>
        file + (IsShowable(name) ? ": value of " + name : ": unknown attribute");

    // A package reference or pin of a package the template does not name, or named twice.
    internal static string NotInTemplate(string file) => file + ": package not in the template";

    // A section of the configuration of NuGet that is not there.
    internal static string NoSection(string name) => NuGetConfig + ": no " + name;

    // A section of the configuration of NuGet that is there twice.
    internal static string TwoSections(string name) => NuGetConfig + ": two " + name;

    // Tells whether a reason may show the name: a name of the vocabulary, or an element and
    // an attribute of it joined by a dot.
    private static bool IsShowable(string name)
    {
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot < 0
            ? _vocabulary.Contains(name)
            : _vocabulary.Contains(name[..dot]) && _vocabulary.Contains(name[(dot + 1)..]);
    }
}
