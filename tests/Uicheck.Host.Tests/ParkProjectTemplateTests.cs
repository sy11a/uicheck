using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// The guard of the test project and its copy (M3) against the real template: the output of
// scripts/parked-template.sh passes the guard (so the guard and the generator cannot change apart), it equals the
// literal text the small tests build their parkDir from, a pipe in place of a file is refused without waiting, and a
// copy of a good parkDir builds with `dotnet build` with everything it writes inside the copy. Child processes:
// large (R-025).
public sealed class ParkProjectTemplateTests(ITestOutputHelper output) : IDisposable
{
    private const string Lock = "{\n  \"version\": 1,\n  \"dependencies\": {}\n}\n";

    private static readonly TimeSpan _buildLimit = TimeSpan.FromMinutes(4);

    private readonly string _root = Directory.CreateTempSubdirectory("uct-guard-").FullName;
    private readonly string _repository = ParkedTemplate.FindRepositoryRoot();

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3-dirty")]
    public async Task Generator_WritesExactlyTheLiteralOfTheSmallTestsAsync(string version)
    {
        string parkDir = Path.Combine(_root, "park");
        await ParkedTemplate.WriteAsync(_repository, version, parkDir);

        Assert.Equal(ParkedTemplate.FileNames, ParkedTemplateText.FileNames, StringComparer.Ordinal);
        foreach (string name in ParkedTemplateText.FileNames)
        {
            Assert.Equal(
                ParkedTemplateText.Text(name, version),
                await File.ReadAllTextAsync(Path.Combine(parkDir, name), TestContext.Current.CancellationToken));
        }
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3-dirty")]
    public async Task Check_TheGeneratorOutputWithItsFolders_PassesAndCopiesAsync(string version)
    {
        string parkDir = await GoodParkDirAsync(version);

        Assert.Null(ParkProjectGuard.Check(parkDir));

        ParkProjectCopyResult copy = ParkProjectCopy.Copy(parkDir, Path.Combine(_root, "build", "copy"));
        Assert.True(copy.IsCopied, copy.Refusal?.Line);
        Assert.Equal((1, 0, 1), (copy.Tests, copy.Baselines, copy.Packages));
    }

    [Theory]
    [InlineData("packages.lock.json", "packages.lock.json")]
    [InlineData("nuget.config", "nuget.config")]
    [InlineData("parked/Fifo.cs", "parked file")]
    [InlineData("parked/Fifo.verified.png", "baseline")]
    [InlineData("packages/Fifo.nupkg", "package")]
    public async Task Check_APipeInPlaceOfAFile_IsRefusedWithoutWaitingAsync(string relative, string label)
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("mkfifo on Linux");
            return;
        }

        string parkDir = await GoodParkDirAsync("1.2.3");
        string path = Path.Combine(parkDir, relative);
        File.Delete(path);
        ChildRun.Result made = await ChildRun.RunAsync(
            "mkfifo", ["-m", "600", path], _root, new Dictionary<string, string?>(StringComparer.Ordinal), TimeSpan.FromSeconds(30));
        Assert.True(made.Code is 0, made.Output);

        Task<Answer?> check = Task.Run(() => ParkProjectGuard.Check(parkDir), TestContext.Current.CancellationToken);
        Task done = await Task.WhenAny(check, Task.Delay(TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken));

        Assert.Same(check, done);
        Answer? answer = await check;
        Assert.NotNull(answer);
        // A pipe shows no length: the look refuses it as empty before any open, which would wait for a writer.
        Assert.Equal("test project refused: " + label + ": empty", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        output.WriteLine(relative + ": " + answer.Line);
    }

    // A good parkDir with a Directory.Build.targets that runs a target is refused before any process starts: the copy
    // is never made.
    [Fact]
    public async Task Copy_ATargetInDirectoryBuildTargets_IsRefusedBeforeAnyBuildAsync()
    {
        string parkDir = await GoodParkDirAsync("1.2.3");
        string marker = Path.Combine(_root, "ran");
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "Directory.Build.targets"),
            "<Project>\n  <Target Name=\"Planted\" BeforeTargets=\"Restore;Build\">\n    <Touch Files=\"" + marker + "\" AlwaysCreate=\"true\" />\n  </Target>\n</Project>\n",
            TestContext.Current.CancellationToken);
        string target = Path.Combine(_root, "build", "copy");

        ParkProjectCopyResult copy = ParkProjectCopy.Copy(parkDir, target);

        Assert.Equal("test project refused: Directory.Build.targets: element Target", copy.Refusal?.Line);
        Assert.False(Directory.Exists(target));
        Assert.False(File.Exists(marker));
    }

    // The copy of a good parkDir (the shipped files, without the reference to Uicheck.Testing so no package of this
    // repository is needed) builds; obj/ and bin/ are made in the copy, never in the parkDir.
    [Fact]
    public async Task Copy_OfAGoodParkDir_BuildsInTheCopyAndWritesNothingInTheParkDirAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the build of the copy runs on Linux");
            return;
        }

        string parkDir = await GoodParkDirAsync("1.2.3");
        string csproj = Path.Combine(parkDir, "Parked.csproj");
        string text = await File.ReadAllTextAsync(csproj, TestContext.Current.CancellationToken);
        Assert.Contains("    <PackageReference Include=\"Uicheck.Testing\" />\n", text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(
            csproj,
            text.Replace("    <PackageReference Include=\"Uicheck.Testing\" />\n", string.Empty, StringComparison.Ordinal),
            TestContext.Current.CancellationToken);
        string[] before = Tree(parkDir);
        string target = Path.Combine(_root, "build", "copy");

        ParkProjectCopyResult copy = ParkProjectCopy.Copy(parkDir, target);
        Assert.True(copy.IsCopied, copy.Refusal?.Line);

        ChildRun.Result build = await DotnetAsync(target, "build", "Parked.csproj", "-m:1", "-nodeReuse:false");

        Assert.True(build.Code is 0, build.Output);
        Assert.True(File.Exists(Path.Combine(target, "bin", "Debug", "net10.0", "Parked.dll")), build.Output);
        Assert.True(File.Exists(Path.Combine(target, "obj", "project.assets.json")));
        Assert.Equal(before, Tree(parkDir), StringComparer.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(parkDir, "obj")));
    }

    // The five files of the generator, a fake package in the folder source, a lock file and one test.
    private async Task<string> GoodParkDirAsync(string version)
    {
        string parkDir = Path.Combine(_root, "park");
        await ParkedTemplate.WriteAsync(_repository, version, parkDir);
        _ = Directory.CreateDirectory(Path.Combine(_root, "build"));
        _ = Directory.CreateDirectory(Path.Combine(parkDir, "packages"));
        _ = Directory.CreateDirectory(Path.Combine(parkDir, "parked"));
        await File.WriteAllBytesAsync(
            Path.Combine(parkDir, "packages", "Uicheck.Testing." + version + ".nupkg"),
            [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(parkDir, "packages.lock.json"), Lock, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "parked", "One.cs"),
            "namespace Parked;\n\npublic sealed class One\n{\n    [NUnit.Framework.Test]\n    public void Passes() => NUnit.Framework.Assert.Pass();\n}\n",
            TestContext.Current.CancellationToken);
        return parkDir;
    }

    private async Task<ChildRun.Result> DotnetAsync(string directory, params string[] arguments)
    {
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)
            ? host
            : "dotnet";
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        ChildRun.Result result = await ChildRun.RunAsync(dotnet, arguments, directory, environment, _buildLimit);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"child dotnet {string.Join(' ', arguments)}: exit {result.Code} in {result.Elapsed.TotalSeconds:F1} s"));
        return result;
    }

    private static string[] Tree(string root)
    {
        return [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Select(entry => Path.GetRelativePath(root, entry))
            .Order(StringComparer.Ordinal),];
    }
}
