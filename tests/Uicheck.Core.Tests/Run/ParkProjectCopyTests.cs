using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The copy of the checked test project into a new private build folder (M3): exactly the checked files, byte for
// byte, at the same relative paths, nothing else; the limits of the guard; the target rules.
public sealed class ParkProjectCopyTests : IDisposable
{
    private const long MB = 1024 * 1024;

    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // The reason of the skip of a test whose change comes from the proof of the owner of Unix (OwnerHook): Windows
    // reads the owner through WindowsDacl and never asks the proof, so the change is never made.
    private const string UnixOwnerHook = "the Unix proof of the owner (Windows reads the owner through WindowsDacl)";

    // What the copy of the good parkDir holds, relative, with '/'.
    private static readonly string[] _expected =
    [
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "Parked.csproj",
        "nuget.config",
        "packages.lock.json",
        "packages/Uicheck.Testing.1.2.3.nupkg",
        "parked/One.cs",
        "parked/One.step7.verified.png",
        "parked/One.tree.verified.yml",
        "parked/Two.cs",
    ];

    private readonly GoodParkDir _park = new();

    public void Dispose() => _park.Dispose();

    private string Target => Path.Combine(_park.BuildRoot, "copy");

    [Fact]
    public void Copy_TheGoodParkDir_HoldsExactlyTheCheckedFilesByteForByte()
    {
        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Null(result.Refusal);
        Assert.Equal(2, result.Tests);
        Assert.Equal(2, result.Baselines);
        Assert.Equal(1, result.Packages);
        Assert.Equal(_expected, Tree(Target), StringComparer.Ordinal);
        foreach (string relative in _expected)
        {
            Assert.Equal(File.ReadAllBytes(_park.PathOf(relative)), File.ReadAllBytes(Path.Combine(Target, relative)));
        }

        // The copy is made in a folder beside the target and moved: no such folder is left.
        AssertBuildRootHolds("copy");
    }

    // --- a refusal in the middle of the copy leaves nothing of it: the proof of the owner changes the parkDir
    // between the check and the copy, or between the look at a file and its open (OwnerHook) ---

    [Fact]
    public void Copy_ABaselineOverItsLimitAsTheLastFileRead_LeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        // Z sorts after every other baseline, and the packages are read after the baselines: the tests, the other
        // baselines and the root files are written when Z is refused on its open file.
        _park.Write("parked/Z.verified.png", "x");
        OwnerHook hook = new(_park.PathOf("parked/Z.verified.png"), 2, () => _park.WriteSparse("parked/Z.verified.png", (32 * MB) + 1));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "baseline: larger than 32 MB");
        Assert.Equal((0, 0, 0), (result.Tests, result.Baselines, result.Packages));
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_APackageOverItsLimitAsTheLastFileRead_LeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 2, () => _park.WriteSparse(GoodParkDir.Package, (64 * MB) + 1));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "package: larger than 64 MB");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_TestsAndBaselinesThatPassTwoHundredMegabytesAtTheCopy_LeaveNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        // The check sees 6 x 32 MB and a baseline of one byte; at the copy the last baseline has 32 MB: the copy sums
        // what it reads on its own. The copy writes about 192 MB before it refuses.
        for (int index = 0; index < 6; index++)
        {
            _park.WriteSparse("parked/A" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".verified.png", 32 * MB);
        }

        _park.Write("parked/Z.verified.png", "x");
        Assert.Null(_park.Check());
        OwnerHook hook = new(_park.PathOf("parked/Z.verified.png"), 2, () => _park.WriteSparse("parked/Z.verified.png", 32 * MB));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "parked: larger than 200 MB in total");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_TestsAndBaselinesOverTwoHundredMegabytes_AreRefusedByTheCheck()
    {
        for (int index = 0; index < 6; index++)
        {
            _park.WriteSparse("parked/A" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".verified.png", 32 * MB);
        }

        _park.WriteSparse("parked/A6.verified.png", 8 * MB);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "parked: larger than 200 MB in total");
        Assert.Equal(_park.Check(), result.Refusal);
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_ATestSwappedForALinkBetweenTheCheckAndTheCopy_LeavesNothing()
    {
        // The package is the last file the check looks at; the copy reads One.cs again and finds the link.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _park.Write("parked/pending/PlantedMarker.cs", "#error not accepted");
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 1, () =>
        {
            _park.Delete("parked/One.cs");
            _ = File.CreateSymbolicLink(_park.PathOf("parked/One.cs"), _park.PathOf("parked/pending/PlantedMarker.cs"));
        });

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "parked file: not a regular file");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_ATestSwappedForALinkBetweenTheLookAndTheOpen_LeavesNothing()
    {
        // The look of the copy at Two.cs passes; before the open Two.cs becomes a link: the open follows it, the look
        // at the path after the open refuses it. One.cs is already written.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _park.Write("parked/pending/PlantedMarker.cs", "#error not accepted");
        OwnerHook hook = new(_park.PathOf("parked/Two.cs"), 2, () =>
        {
            _park.Delete("parked/Two.cs");
            _ = File.CreateSymbolicLink(_park.PathOf("parked/Two.cs"), _park.PathOf("parked/pending/PlantedMarker.cs"));
        });

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "parked file: not a regular file");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_ParkedSwappedForALinkBetweenTheCheckAndTheCopy_LeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "PlantedMarker-parked");
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 1, () =>
        {
            Directory.Move(_park.PathOf("parked"), real);
            _ = Directory.CreateSymbolicLink(_park.PathOf("parked"), real);
        });

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "parked is a link");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_AFolderSourceSwappedForALinkBetweenTheCheckAndTheCopy_LeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "PlantedMarker-packages");
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 1, () =>
        {
            Directory.Move(_park.PathOf("packages"), real);
            _ = Directory.CreateSymbolicLink(_park.PathOf("packages"), real);
        });

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "nuget.config: source through a link");
        AssertBuildRootHolds();
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Copy_AFileMadeWritableByOthersAfterItsOpen_LeavesNothing()
    {
        // Mode bits can be changed without root; a file of another owner cannot be made by this tier.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string path = _park.PathOf("parked/One.tree.verified.yml");
        OwnerHook hook = new(path, 3, () => File.SetUnixFileMode(path, OwnerOnlyFile | UnixFileMode.OtherWrite));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "baseline: writable by others");
        AssertBuildRootHolds();
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Copy_AFileThatCannotBeOpenedAtTheCopy_CouldNotBeCopiedAndLeavesNothing()
    {
        // The open throws: the copy gives its fixed reason and removes what it made.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "a privileged process ignores the mode");
        string path = _park.PathOf("parked/Two.cs");
        OwnerHook hook = new(path, 2, () => File.SetUnixFileMode(path, UnixFileMode.None));
        try
        {
            ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

            Assert.True(hook.Ran);
            _park.AssertRefusal(result.Refusal, "could not be copied");
            AssertBuildRootHolds();
        }
        finally
        {
            File.SetUnixFileMode(path, OwnerOnlyFile);
        }
    }

    [Fact]
    public void Copy_AProofThatGivesAnOpenFileToAnotherUser_LeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 3, () => { }, ownerThen: 2000);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "package: not owned by the user");
        AssertBuildRootHolds();
    }

    [Fact]
    public void Copy_LeavesOutEverythingElse()
    {
        _park.Write("obj/project.assets.json", "{}");
        _park.Write("bin/x.dll", "x");
        _park.Write("parked/pending/Pending.cs", "#error never compiled");
        _park.Write("parked/pending/Pending.verified.png", "x");
        _park.Write("parked/notes.txt", "x");
        _park.Write("parked/One.received.png", "x");
        _park.Write("parked/.hidden.cs", "x");
        _park.Write("parked/.hidden.verified.png", "x");
        _park.Write("parked/sub/Deep.cs", "x");
        _park.Write(".editorconfig", "root = true");
        _park.Write(".hidden", "x");
        _park.Write("README.md", "x");
        _park.Write("packages/readme.txt", "x");
        _park.Write("packages/.hidden.nupkg", "x");
        _park.Write("packages/sub/Deep.nupkg", "x");
        _park.Write("other/Other.nupkg", "x");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Equal(_expected, Tree(Target), StringComparer.Ordinal);
        Assert.Equal((2, 2, 1), (result.Tests, result.Baselines, result.Packages));
    }

    [Fact]
    public void Copy_PackagesOfAFolderSourceDeeperDown_GoToTheSameRelativeFolder()
    {
        Directory.Move(_park.PathOf("packages"), _park.PathOf("feed"));
        _ = Directory.CreateDirectory(_park.PathOf("feed/local"));
        File.Move(_park.PathOf("feed/Uicheck.Testing.1.2.3.nupkg"), _park.PathOf("feed/local/Uicheck.Testing.1.2.3.nupkg"));
        _park.Replace("nuget.config", "value=\"packages\"", "value=\"feed/local\"");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Contains("feed/local/Uicheck.Testing.1.2.3.nupkg", Tree(Target), StringComparer.Ordinal);
        Assert.DoesNotContain("packages/Uicheck.Testing.1.2.3.nupkg", Tree(Target), StringComparer.Ordinal);
        Assert.Equal(_park.Read("nuget.config"), File.ReadAllText(Path.Combine(Target, "nuget.config")));
    }

    [Fact]
    public void Copy_AnEmptyFolderSource_IsStillAFolderInTheCopy()
    {
        // The copied nuget.config names packages/: the folder must be there in the copy, as the guard wants it in the
        // parkDir, or the restore of the copy fails on a missing local source.
        _park.Delete(GoodParkDir.Package);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Equal(0, result.Packages);
        Assert.True(Directory.Exists(Path.Combine(Target, "packages")), "the copy has no packages/ for its nuget.config");
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Copy_TheFolderAndFilesAreTheUsersAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        File.SetUnixFileMode(
            _park.PathOf("parked/One.cs"),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        foreach (string directory in (string[])[Target, Path.Combine(Target, "parked"), Path.Combine(Target, "packages")])
        {
            Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(directory));
        }

        foreach (string relative in _expected)
        {
            Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(Path.Combine(Target, relative)));
        }
    }

    [Fact]
    public void Copy_ARefusedParkDir_GivesTheReasonOfTheGuardAndMakesNoFolder()
    {
        _park.Write("Directory.Build.targets", "<Project><Target Name=\"PlantedMarker\" AfterTargets=\"Build\" /></Project>");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.False(result.IsCopied);
        _park.AssertRefusal(result.Refusal, "Directory.Build.targets: element Target");
        Assert.Equal(_park.Check(), result.Refusal);
        Assert.Equal((0, 0, 0), (result.Tests, result.Baselines, result.Packages));
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Copy_NoProjectFile_IsNoTestProject()
    {
        _park.Delete("Parked.csproj");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.Equal("no test project in parkDir", result.Refusal?.Line);
        Assert.False(Directory.Exists(Target));
    }

    // --- the limits, with sparse files ---

    [Theory]
    [InlineData("parked/PlantedMarker.verified.png", (32 * MB) + 1, "baseline: larger than 32 MB")]
    [InlineData("packages/PlantedMarker.nupkg", (64 * MB) + 1, "package: larger than 64 MB")]
    [InlineData("parked/PlantedMarker.cs", MB + 1, "parked file: larger than 1 MB")]
    [InlineData("parked/PlantedMarker.tree.verified.yml", MB + 1, "baseline: larger than 1 MB")]
    [InlineData("packages.lock.json", MB + 1, "packages.lock.json: larger than 1 MB")]
    public void Copy_AFileOverItsLimit_IsRefusedAndMakesNoFolder(string relative, long bytes, string reason)
    {
        _park.WriteSparse(relative, bytes);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, reason);
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Copy_PackagesOverTwoHundredMegabytes_AreRefused()
    {
        _park.WriteSparse("packages/A.nupkg", 64 * MB);
        _park.WriteSparse("packages/B.nupkg", 64 * MB);
        _park.WriteSparse("packages/C.nupkg", 64 * MB);
        _park.WriteSparse("packages/D.nupkg", 8 * MB);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "packages: larger than 200 MB in total");
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Copy_MoreThanAThousandBaselines_AreRefused()
    {
        for (int index = 0; index < 999; index++)
        {
            _park.Write("parked/B" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".verified.png", "x");
        }

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "parked: more than 1000 baselines");
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Copy_AHundredPackages_AreCopiedAndOneMoreIsRefused()
    {
        for (int index = 0; index < 99; index++)
        {
            _park.Write("packages/P" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".nupkg", "x");
        }

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);
        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Equal(100, result.Packages);
        Assert.Equal(100, Directory.GetFiles(Path.Combine(Target, "packages")).Length);

        _park.Write("packages/PlantedMarker.nupkg", "x");
        string second = Path.Combine(_park.BuildRoot, "second");
        ParkProjectCopyResult refused = ParkProjectCopy.Copy(_park.ParkDir, second);
        _park.AssertRefusal(refused.Refusal, "packages: more than 100");
        Assert.False(Directory.Exists(second));
    }

    [Fact]
    public void Copy_AnImageBaselineAtItsLimit_IsCopiedWhole()
    {
        _park.WriteSparse("parked/Big.verified.png", 32 * MB);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        Assert.True(result.IsCopied, result.Refusal?.Line);
        Assert.Equal(3, result.Baselines);
        Assert.Equal(32 * MB, new FileInfo(Path.Combine(Target, "parked", "Big.verified.png")).Length);
    }

    // --- the target ---

    [Fact]
    public void Copy_ATargetThatIsAnEmptyFolder_IsRefusedAndLeftAlone()
    {
        _ = Directory.CreateDirectory(Target);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.True(Directory.Exists(Target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Target));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_ATargetThatIsAFolderWithAFile_IsRefusedAndLeftAlone()
    {
        _ = Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "keep.txt"), "keep");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal(["keep.txt"], Tree(Target), StringComparer.Ordinal);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Target, "keep.txt")));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_ATargetThatIsAFile_IsRefusedAndLeftAlone()
    {
        File.WriteAllText(Target, "keep");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal("keep", File.ReadAllText(Target));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_ATargetThatIsADanglingLink_IsRefusedAndLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string nowhere = Path.Combine(_park.Root, "nowhere");
        _ = Directory.CreateSymbolicLink(Target, nowhere);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal(nowhere, new FileInfo(Target).LinkTarget);
        Assert.False(Directory.Exists(nowhere));
        Assert.False(File.Exists(nowhere));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_ATargetThatIsALinkToAnEmptyFolder_IsRefusedAndTheFolderStaysEmpty()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "real");
        _ = Directory.CreateDirectory(real);
        _ = Directory.CreateSymbolicLink(Target, real);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target);

        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Empty(Directory.EnumerateFileSystemEntries(real));
        AssertBuildRootHolds("copy");
    }

    // The build folder made between the look at the target and the move (the proof of the owner plants it at the
    // last read of the copy): the move does not go onto it, and what was planted stays as it was.
    [Fact]
    public void Copy_AFolderWithAFilePlantedAtTheTargetBeforeTheMove_IsRefusedAndLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 3, () =>
        {
            _ = Directory.CreateDirectory(Target);
            File.WriteAllText(Path.Combine(Target, "keep.txt"), "keep");
        });

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal(["keep.txt"], Tree(Target), StringComparer.Ordinal);
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_AnEmptyFolderPlantedAtTheTargetBeforeTheMove_IsRefusedAndLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 3, () => _ = Directory.CreateDirectory(Target));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Empty(Directory.EnumerateFileSystemEntries(Target));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_AFilePlantedAtTheTargetBeforeTheMove_IsRefusedAndLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), UnixOwnerHook);
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 3, () => File.WriteAllText(Target, "keep"));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal("keep", File.ReadAllText(Target));
        AssertBuildRootHolds("copy");
    }

    [Fact]
    public void Copy_ADanglingLinkPlantedAtTheTargetBeforeTheMove_IsRefusedAndLeftAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string nowhere = Path.Combine(_park.Root, "nowhere");
        OwnerHook hook = new(_park.PathOf(GoodParkDir.Package), 3, () => _ = Directory.CreateSymbolicLink(Target, nowhere));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Target, hook);

        Assert.True(hook.Ran);
        _park.AssertRefusal(result.Refusal, "build folder exists");
        Assert.Equal(nowhere, new FileInfo(Target).LinkTarget);
        Assert.False(Directory.Exists(nowhere));
        AssertBuildRootHolds("copy");
    }

    [Theory]
    [InlineData("via/copy")]
    [InlineData("via/deeper/copy")]
    public void Copy_ALinkOnTheWayToTheTarget_IsRefused(string relative)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "real");
        _ = Directory.CreateDirectory(Path.Combine(real, "deeper"));
        _ = Directory.CreateSymbolicLink(Path.Combine(_park.BuildRoot, "via"), real);

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Path.Combine(_park.BuildRoot, relative));

        _park.AssertRefusal(result.Refusal, "build folder through a link");
        Assert.Equal(["deeper"], Directory.EnumerateFileSystemEntries(real).Select(entry => Path.GetFileName(entry)), StringComparer.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(real, "deeper")));
    }

    [Fact]
    public void Copy_ATargetWithoutItsParent_CouldNotBeCopied()
    {
        string target = Path.Combine(_park.BuildRoot, "missing", "copy");

        _park.AssertRefusal(ParkProjectCopy.Copy(_park.ParkDir, target).Refusal, "could not be copied");
        Assert.False(Directory.Exists(Path.Combine(_park.BuildRoot, "missing")));
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("build/copy")]
    [InlineData("./copy")]
    [InlineData("")]
    public void Copy_ARelativeTarget_CouldNotBeCopied(string target) =>
        _park.AssertRefusal(ParkProjectCopy.Copy(_park.ParkDir, target).Refusal, "could not be copied");

    [Fact]
    public void Copy_ATargetInsideTheParkDir_IsUnderItsBuildFiles()
    {
        // The parkDir holds the five files of the template, so a build folder under it is refused by the ancestor
        // rule; which of the names is given depends on the order of the folder, so only the prefix is fixed.
        _ = Directory.CreateDirectory(_park.PathOf("obj"));

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, _park.PathOf("obj/copy"));

        Assert.NotNull(result.Refusal);
        Assert.StartsWith("test project refused: build folder under a ", result.Refusal.Line, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_park.PathOf("obj/copy")));
    }

    [Theory]
    [InlineData("global.json", "global.json")]
    [InlineData("GLOBAL.JSON", "global.json")]
    [InlineData("Directory.Build.rsp", "Directory.Build.rsp")]
    [InlineData("directory.build.RSP", "Directory.Build.rsp")]
    [InlineData("nuget.config", "nuget.config")]
    [InlineData("NuGet.Config", "nuget.config")]
    [InlineData("NUGET.CONFIG", "nuget.config")]
    [InlineData("Directory.Build.props", "Directory.Build.props")]
    [InlineData("directory.build.props", "Directory.Build.props")]
    [InlineData("Directory.Build.targets", "Directory.Build.targets")]
    [InlineData("DIRECTORY.BUILD.TARGETS", "Directory.Build.targets")]
    [InlineData("Directory.Packages.props", "Directory.Packages.props")]
    [InlineData("directory.packages.props", "Directory.Packages.props")]
    [InlineData("dotnet.config", "dotnet.config")]
    [InlineData("DotNet.Config", "dotnet.config")]
    public void Copy_ABuildFileAboveTheTarget_IsRefused(string name, string reason)
    {
        // Two levels above the target: the build folder lies in build/deeper/.
        string deeper = Path.Combine(_park.BuildRoot, "deeper");
        _ = Directory.CreateDirectory(deeper);
        File.WriteAllText(Path.Combine(_park.BuildRoot, name), "PlantedMarker");
        string target = Path.Combine(deeper, "copy");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, target);

        _park.AssertRefusal(result.Refusal, "build folder under a " + reason);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void Copy_ABuildFileInTheParentOfTheTarget_IsRefused()
    {
        File.WriteAllText(Path.Combine(_park.BuildRoot, "global.json"), "{}");

        _park.AssertRefusal(ParkProjectCopy.Copy(_park.ParkDir, Target).Refusal, "build folder under a global.json");
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void Copy_ABuildFileThatIsAFolderAboveTheTarget_IsRefusedToo()
    {
        _ = Directory.CreateDirectory(Path.Combine(_park.BuildRoot, "nuget.config"));

        _park.AssertRefusal(ParkProjectCopy.Copy(_park.ParkDir, Target).Refusal, "build folder under a nuget.config");
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Copy_AFolderAboveTheTargetThatCannotBeListed_IsProbedByName()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "a privileged process ignores the mode");
        string inner = Path.Combine(_park.BuildRoot, "inner");
        _ = Directory.CreateDirectory(inner);
        File.WriteAllText(Path.Combine(_park.BuildRoot, "NuGet.Config"), "x");
        File.SetUnixFileMode(_park.BuildRoot, UnixFileMode.UserExecute | UnixFileMode.UserWrite);
        try
        {
            ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, Path.Combine(inner, "copy"));

            _park.AssertRefusal(result.Refusal, "build folder under a nuget.config");
        }
        finally
        {
            File.SetUnixFileMode(_park.BuildRoot, OwnerOnlyDirectory);
        }
    }

    [Fact]
    public void Copy_AFileSwappedForALinkBetweenTwoCopies_IsRefusedTheSecondTime()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        ParkProjectCopyResult first = ParkProjectCopy.Copy(_park.ParkDir, Target);
        Assert.True(first.IsCopied, first.Refusal?.Line);

        _park.Write("parked/pending/PlantedMarker.cs", "#error not accepted");
        _park.Delete("parked/One.cs");
        _ = File.CreateSymbolicLink(_park.PathOf("parked/One.cs"), _park.PathOf("parked/pending/PlantedMarker.cs"));
        string second = Path.Combine(_park.BuildRoot, "second");

        ParkProjectCopyResult result = ParkProjectCopy.Copy(_park.ParkDir, second);

        _park.AssertRefusal(result.Refusal, "parked file: not a regular file");
        Assert.False(Directory.Exists(second));
    }

    [Fact]
    public void Copy_TwiceIntoTwoFolders_GivesTwoEqualCopies()
    {
        string second = Path.Combine(_park.BuildRoot, "second");

        Assert.True(ParkProjectCopy.Copy(_park.ParkDir, Target).IsCopied);
        Assert.True(ParkProjectCopy.Copy(_park.ParkDir, second).IsCopied);

        Assert.Equal(Tree(Target), Tree(second), StringComparer.Ordinal);
        AssertBuildRootHolds("copy", "second");
    }

    // The build root holds exactly these names: no folder of the copy is left beside the target.
    private void AssertBuildRootHolds(params string[] names)
    {
        Assert.Equal(
            names.Order(StringComparer.Ordinal),
            Directory.EnumerateFileSystemEntries(_park.BuildRoot).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    // The relative paths of every file and folder under the root, with '/', in ordinal order; folders that hold
    // files show through their files only.
    private static string[] Tree(string root)
    {
        return [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
            .Where(entry => !Directory.Exists(entry) || !Directory.EnumerateFileSystemEntries(entry).Any())
            .Select(entry => Path.GetRelativePath(root, entry).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal),];
    }
}
