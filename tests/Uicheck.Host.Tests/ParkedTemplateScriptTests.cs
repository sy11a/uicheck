using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Uicheck.Host.Tests;

// scripts/parked-template.sh, the one generator of parked-template/ (decision 0002 B11): its arguments, and the
// properties of the five files that uicheck run (M3) relies on before it builds a parkDir. The script runs as a
// child process: large (R-025).
public sealed partial class ParkedTemplateScriptTests : IDisposable
{
    private static readonly string[] _pinnedIds =
        ["Microsoft.Playwright", "Microsoft.Playwright.NUnit", "NUnit", "NUnit3TestAdapter", "Microsoft.NET.Test.Sdk"];

    private readonly string _root = Directory.CreateTempSubdirectory("uicheck-template-").FullName;
    private readonly string _repository = ParkedTemplate.FindRepositoryRoot();

    // An element that runs or brings in code at build time, or a project reference (<TargetFramework> is not one).
    [GeneratedRegex("<\\s*(Import|Target|Exec|UsingTask|ProjectReference)\\b", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BuildTimeElement { get; }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Generate_AGoodVersion_CreatesTheFolderWithExactlyTheFiveFilesAsync()
    {
        string output = Path.Combine(_root, "not", "there", "yet");

        ChildRun.Result result = await ChildRun.RunAsync(
            "sh", [ParkedTemplate.Script(_repository), "1.2.3", output], _repository, new Dictionary<string, string?>(StringComparer.Ordinal), ParkedTemplate.Limit);

        Assert.True(result.Code is 0, result.Output);
        Assert.Equal(string.Empty, result.Output);
        Assert.Equal(
            ParkedTemplate.FileNames,
            Directory.EnumerateFileSystemEntries(output).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        foreach (string name in ParkedTemplate.FileNames)
        {
            string text = await File.ReadAllTextAsync(Path.Combine(output, name), TestContext.Current.CancellationToken);
            Assert.DoesNotContain('\r', text);
            Assert.EndsWith(">\n", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Generate_ADirtyVersion_ChangesOnlyThePinOfTheTestingPackageAsync()
    {
        string clean = Path.Combine(_root, "clean");
        string dirty = Path.Combine(_root, "dirty");
        await ParkedTemplate.WriteAsync(_repository, "1.2.3", clean);
        await ParkedTemplate.WriteAsync(_repository, "1.2.3-dirty", dirty);

        foreach (string name in ParkedTemplate.FileNames.Where(name => name is not "Directory.Packages.props"))
        {
            Assert.Equal(
                await File.ReadAllBytesAsync(Path.Combine(clean, name), TestContext.Current.CancellationToken),
                await File.ReadAllBytesAsync(Path.Combine(dirty, name), TestContext.Current.CancellationToken));
        }

        XElement props = XElement.Load(Path.Combine(dirty, "Directory.Packages.props"));
        Assert.Equal("[1.2.3-dirty]", PackageVersion(props, "Uicheck.Testing"));
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.3-beta")]
    [InlineData("1.2.3-dirty-dirty")]
    [InlineData("1.2.3\n4.5.6")]
    [InlineData("")]
    public async Task Generate_ABadVersion_ExitsOneAndWritesNothingAsync(string version)
    {
        string output = Path.Combine(_root, "out");

        ChildRun.Result result = await ChildRun.RunAsync(
            "sh", [ParkedTemplate.Script(_repository), version, output], _repository, new Dictionary<string, string?>(StringComparer.Ordinal), ParkedTemplate.Limit);

        Assert.True(result.Code is 1, result.Output);
        Assert.StartsWith("parked-template: the version must be x.y.z or x.y.z-dirty", result.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task Generate_WithoutBothArguments_PrintsTheUsageAsync()
    {
        ChildRun.Result result = await ChildRun.RunAsync(
            "sh", [ParkedTemplate.Script(_repository), "1.2.3"], _repository, new Dictionary<string, string?>(StringComparer.Ordinal), ParkedTemplate.Limit);

        Assert.True(result.Code is 1, result.Output);
        Assert.Equal("parked-template: usage: scripts/parked-template.sh <x.y.z>[-dirty] <out-dir>\n", result.Output);
    }

    // Parked.csproj: no default items, the one Compile item of the accepted tests, nothing that runs code at build
    // time, the lock file, the package (never the project) of Uicheck.Testing, and nothing of the repository.
    [Fact]
    public async Task ParkedCsproj_HasTheOneCompileItemAndNothingThatRunsAtBuildAsync()
    {
        string output = Path.Combine(_root, "out");
        await ParkedTemplate.WriteAsync(_repository, "1.2.3", output);
        string text = await File.ReadAllTextAsync(Path.Combine(output, "Parked.csproj"), TestContext.Current.CancellationToken);
        XElement project = XElement.Parse(text);

        Assert.Equal("Project", project.Name.LocalName);
        Assert.Equal("Microsoft.NET.Sdk", (string?)project.Attribute("Sdk"));
        Assert.Equal(["false"], Values(project, "EnableDefaultCompileItems"), StringComparer.Ordinal);
        Assert.Equal(["true"], Values(project, "RestorePackagesWithLockFile"), StringComparer.Ordinal);
        XElement compile = Assert.Single(project.Descendants("Compile"));
        Assert.Equal(["Include"], compile.Attributes().Select(attribute => attribute.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal("parked/*.cs", (string?)compile.Attribute("Include"));
        Assert.True(compile.IsEmpty);
        _ = Assert.Single(text.Split('\n'), line => line.Contains("<Compile", StringComparison.OrdinalIgnoreCase));
        foreach (string forbidden in (string[])["Import", "Target", "Exec", "UsingTask", "ProjectReference"])
        {
            Assert.DoesNotContain(project.DescendantsAndSelf(), element => element.Name.LocalName.Equals(forbidden, StringComparison.OrdinalIgnoreCase));
        }

        // In the text too, comments included (<TargetFramework> is not <Target).
        Assert.DoesNotMatch(BuildTimeElement, text);

        Assert.Equal(
            ["Microsoft.NET.Test.Sdk", "NUnit", "NUnit3TestAdapter", "Uicheck.Testing"],
            project.Descendants("PackageReference").Select(reference => (string?)reference.Attribute("Include")).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        Assert.DoesNotContain("in-repo", text, StringComparison.Ordinal);
        Assert.DoesNotContain("shipped:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("..", text, StringComparison.Ordinal);
    }

    // Directory.Packages.props: central versions with no override, Uicheck.Testing at the version, and the exact
    // pins of the repository for the packages a parked test uses.
    [Fact]
    public async Task PackagesProps_PinsTheTestingPackageAndTheRepositoryPinsAsync()
    {
        string output = Path.Combine(_root, "out");
        await ParkedTemplate.WriteAsync(_repository, "1.2.3", output);
        XElement props = XElement.Load(Path.Combine(output, "Directory.Packages.props"));

        Assert.Equal(["true"], Values(props, "ManagePackageVersionsCentrally"), StringComparer.Ordinal);
        Assert.Equal(["false"], Values(props, "CentralPackageVersionOverrideEnabled"), StringComparer.Ordinal);
        Assert.Equal(6, props.Descendants("PackageVersion").Count());
        Assert.Equal("[1.2.3]", PackageVersion(props, "Uicheck.Testing"));
        foreach (string id in _pinnedIds)
        {
            Assert.Equal(ParkedTemplate.Pin(_repository, id), PackageVersion(props, id));
        }

        Assert.DoesNotContain(props.DescendantsAndSelf(), element => element.Name.LocalName is "Import" or "Target");
    }

    // nuget.config: <clear /> first in both sections; Uicheck.Testing mapped to the folder source alone, every
    // other package to nuget.org.
    [Fact]
    public async Task NugetConfig_ClearsBothSectionsAndMapsUicheckTestingToTheFolderOnlyAsync()
    {
        string output = Path.Combine(_root, "out");
        await ParkedTemplate.WriteAsync(_repository, "1.2.3", output);
        XElement configuration = XElement.Load(Path.Combine(output, "nuget.config"));

        Assert.Equal(["packageSources", "packageSourceMapping"], configuration.Elements().Select(e => e.Name.LocalName), StringComparer.Ordinal);
        XElement sources = configuration.Element("packageSources")!;
        XElement mapping = configuration.Element("packageSourceMapping")!;
        Assert.Equal(["clear", "add", "add"], sources.Elements().Select(e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal(["clear", "packageSource", "packageSource"], mapping.Elements().Select(e => e.Name.LocalName), StringComparer.Ordinal);
        Assert.Equal(
            ["uicheck=packages", "nuget.org=https://api.nuget.org/v3/index.json"],
            sources.Elements("add").Select(add => (string?)add.Attribute("key") + "=" + (string?)add.Attribute("value")),
            StringComparer.Ordinal);
        Assert.Equal(
            ["uicheck:Uicheck.Testing", "nuget.org:*"],
            mapping.Elements("packageSource").SelectMany(source => source.Elements().Select(package =>
                (string?)source.Attribute("key") + ":" + (string?)package.Attribute("pattern"))),
            StringComparer.Ordinal);
        Assert.All(mapping.Elements("packageSource").Elements(), package => Assert.Equal("package", package.Name.LocalName));
    }

    // Directory.Build.props and Directory.Build.targets: a comment and an empty project, nothing else.
    [Fact]
    public async Task StopFiles_AreACommentAndAnEmptyProjectAsync()
    {
        string output = Path.Combine(_root, "out");
        await ParkedTemplate.WriteAsync(_repository, "1.2.3", output);

        foreach (string name in (string[])["Directory.Build.props", "Directory.Build.targets"])
        {
            Assert.Equal(
                "<!-- Stops the upward search of MSBuild: no " + name + " of a parent folder adds anything to Parked.csproj. -->\n<Project />\n",
                await File.ReadAllTextAsync(Path.Combine(output, name), TestContext.Current.CancellationToken));
        }
    }

    private static string[] Values(XElement root, string name) =>
        [.. root.Descendants(name).Select(element => element.Value)];

    private static string? PackageVersion(XElement props, string id)
    {
        return (string?)Assert.Single(props.Descendants("PackageVersion"), element => (string?)element.Attribute("Include") == id)
            .Attribute("Version");
    }
}
