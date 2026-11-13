using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Uicheck.Testing.Tests;

// Decision 0002 B10/B11: the NUnit side (Uicheck.Testing) and the executable side do not leak into each other.
public sealed class BoundaryTests
{
    private static string[] References(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(r => r.Name!)];

    [Fact]
    public void Testing_ReferencesNoVerifyArgonOrDiffEngine()
    {
        // A licence decision is open: these must not come back silently.
        string[] found =
        [
            .. References(typeof(ParkedTest).Assembly)
                .Where(n => n.StartsWith("Verify", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("Argon", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("DiffEngine", StringComparison.OrdinalIgnoreCase)),
        ];

        Assert.Empty(found);
    }

    // Reached through a public type, not by file name.
    public static TheoryData<string> ProductAssemblies =>
        [typeof(Core.ISiteLayer).Assembly.GetName().Name!, typeof(Acuui.AcuuiLayer).Assembly.GetName().Name!];

    private static JsonElement DepsJson()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Uicheck.Testing.Tests.deps.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    private static string[] LibraryIds() =>
        [.. DepsJson().GetProperty("libraries").EnumerateObject().Select(p => p.Name.Split('/')[0])];

    private static string[] LibraryDependencies(string library)
    {
        JsonElement targets = DepsJson().GetProperty("targets");
        foreach (JsonProperty target in targets.EnumerateObject())
        {
            foreach (JsonProperty entry in target.Value.EnumerateObject())
            {
                if (entry.Name.Split('/')[0] == library && entry.Value.TryGetProperty("dependencies", out JsonElement deps))
                {
                    return [.. deps.EnumerateObject().Select(d => d.Name)];
                }
            }
        }

        return [];
    }

    [Fact]
    public void Closure_HasNoVerifyArgonDiffEngineEmptyFilesOrSimpleInfoName()
    {
        string[] found =
        [
            .. LibraryIds().Where(id => id.StartsWith("Verify", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Argon", StringComparison.OrdinalIgnoreCase)
                || id.Equals("DiffEngine", StringComparison.OrdinalIgnoreCase)
                || id.Equals("EmptyFiles", StringComparison.OrdinalIgnoreCase)
                || id.Equals("SimpleInfoName", StringComparison.OrdinalIgnoreCase)),
        ];

        Assert.Empty(found);
    }

    [Fact]
    public void Closure_ReallyListsNUnit_SoTheCheckAboveCanFail()
        => Assert.Contains(LibraryIds(), id => id.Equals("NUnit", StringComparison.OrdinalIgnoreCase));

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void ProductLibraries_DeclareNoNUnitPlaywrightNUnitTestSdkOrTestingDependency(string name)
    {
        string[] dependencies = LibraryDependencies(name);

        string[] found =
        [
            .. dependencies.Where(n => n.StartsWith("NUnit", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("Microsoft.Playwright.NUnit", StringComparison.OrdinalIgnoreCase)
                || n.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)
                || n.Equals("Uicheck.Testing", StringComparison.OrdinalIgnoreCase)),
        ];

        Assert.Empty(found);
    }

    [Fact]
    public void ProductLibraries_ReallyListDependencies_SoTheCheckAboveCanFail()
    {
        Assert.Contains("Microsoft.Playwright", LibraryDependencies(typeof(Core.ISiteLayer).Assembly.GetName().Name!), StringComparer.Ordinal);
        Assert.Contains("Uicheck.Core", LibraryDependencies(typeof(Acuui.AcuuiLayer).Assembly.GetName().Name!), StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void ExecutableSide_ReferencesNoNUnitPlaywrightNUnitOrTesting(string name)
    {
        Assembly assembly = Assembly.Load(name);

        string[] found =
        [
            .. References(assembly)
                .Where(n => n.StartsWith("nunit", StringComparison.OrdinalIgnoreCase)
                    || n.StartsWith("Microsoft.Playwright.NUnit", StringComparison.OrdinalIgnoreCase)
                    || n.Equals("Uicheck.Testing", StringComparison.OrdinalIgnoreCase)),
        ];

        Assert.Empty(found);
    }

    [Fact]
    public void Testing_ReallyReferencesPlaywrightNUnit_SoTheCheckAboveCanFail()
    {
        Assert.Contains(References(typeof(ParkedTest).Assembly),
            n => n.Equals("Microsoft.Playwright.NUnit", StringComparison.Ordinal));
    }

    private static bool IsVerifyFamily(string id)
    {
        return id.StartsWith("Verify", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("Argon", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("DiffEngine", StringComparison.OrdinalIgnoreCase);
    }

    // Every id the deps.json of this test project names: the libraries, the entries of every target and the
    // dependencies of each entry.
    private static string[] AllDepsIds()
    {
        JsonElement deps = DepsJson();
        List<string> ids = [.. LibraryIds()];
        foreach (JsonProperty target in deps.GetProperty("targets").EnumerateObject())
        {
            foreach (JsonProperty entry in target.Value.EnumerateObject())
            {
                ids.Add(entry.Name.Split('/')[0]);
                if (entry.Value.TryGetProperty("dependencies", out JsonElement dependencies))
                {
                    ids.AddRange(dependencies.EnumerateObject().Select(d => d.Name));
                }
            }
        }

        return [.. ids.Distinct(StringComparer.Ordinal)];
    }

    // The review of #42: no id of the Verify family in the test project's own deps.json, as a library, a
    // target entry or a dependency of one (by prefix: Argon.*, DiffEngine.* too).
    [Fact]
    public void OwnDepsJson_NamesNoVerifyArgonOrDiffEngineId()
    {
        string[] ids = AllDepsIds();

        Assert.Contains(ids, id => id.Equals("Uicheck.Testing", StringComparison.Ordinal));
        Assert.DoesNotContain(ids, id => IsVerifyFamily(id));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Uicheck.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Uicheck.slnx was not found above " + AppContext.BaseDirectory);
    }

    // Every package or project id a packages.lock.json names: the entries of each target and their dependencies.
    private static string[] LockIds(string project)
    {
        string path = Path.Combine(FindRepositoryRoot(), "src", project, "packages.lock.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        List<string> ids = [];
        foreach (JsonProperty target in doc.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            foreach (JsonProperty entry in target.Value.EnumerateObject())
            {
                ids.Add(entry.Name);
                if (entry.Value.TryGetProperty("dependencies", out JsonElement dependencies))
                {
                    ids.AddRange(dependencies.EnumerateObject().Select(d => d.Name));
                }
            }
        }

        return [.. ids.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // The executable side (the core, the layer and the executable uicheck), by the lock files: the review of
    // #42 asked for the executable too, which this project cannot load.
    public static TheoryData<string> ExecutableSideProjects => ["Uicheck.Core", "Uicheck.Acuui", "Uicheck"];

    [Theory]
    [MemberData(nameof(ExecutableSideProjects))]
    public void ExecutableSideLockFiles_HoldNoNUnitOrTestingId(string project)
    {
        string[] found =
        [
            .. LockIds(project).Where(id => id.StartsWith("nunit", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("Microsoft.Playwright.NUnit", StringComparison.OrdinalIgnoreCase)
                || id.Equals("Uicheck.Testing", StringComparison.OrdinalIgnoreCase)),
        ];

        Assert.Empty(found);
    }

    [Fact]
    public void LockFiles_ReallyListIds_SoTheCheckAboveCanFail()
    {
        Assert.Contains("Microsoft.Playwright", LockIds("Uicheck"), StringComparer.OrdinalIgnoreCase);
        Assert.Contains("uicheck.core", LockIds("Uicheck"), StringComparer.OrdinalIgnoreCase);
        Assert.Contains("NUnit", LockIds("Uicheck.Testing"), StringComparer.OrdinalIgnoreCase);
    }
}
