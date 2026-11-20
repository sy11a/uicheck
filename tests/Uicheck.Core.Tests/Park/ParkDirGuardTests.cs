using System.Runtime.Versioning;
using Uicheck.Core.Host;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The guard on the directory of the park (decision 0002 B8): an agent drives the tool that writes there, so every
// doubt is a refusal, and a refused directory is not written to.
public sealed class ParkDirGuardTests : IDisposable
{
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const string Remote = "repository has a remote";

    private readonly ParkWorld _world = new();

    public void Dispose() => _world.Dispose();

    // --- no repository, a local repository ---

    [Fact]
    public void Check_NoRepository_IsReadyWithTheTwoDirectoriesMade()
    {
        _world.SkipInsideRepository();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Null(check.Refusal);
        Assert.Equal(_world.Parked, check.Accepted);
        Assert.Equal(_world.Pending, check.Pending);
        Assert.Equal("none", check.Repository);
        Assert.True(Directory.Exists(_world.Pending));
    }

    [Fact]
    public void Check_AParkDirWithASeparatorAtTheEnd_GivesCleanPaths()
    {
        _world.SkipInsideRepository();

        ParkDirCheck check = Check(_world.ParkDir + Path.DirectorySeparatorChar, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal(_world.Parked, check.Accepted);
    }

    [Fact]
    public void Check_RunTwice_IsReadyBothTimes()
    {
        _world.SkipInsideRepository();

        _ = Check(_world.ParkDir, _world.State);
        ParkDirCheck second = Check(_world.ParkDir, _world.State);

        Assert.True(second.IsAccepted, second.Refusal);
    }

    [Fact]
    public void Check_APlainGitConfig_IsALocalRepository()
    {
        _world.MakeRepository("[core]\n\trepositoryformatversion = 0\n\tbare = false\n[user]\n\tname = x\n");

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal("local", check.Repository);
    }

    [Fact]
    public void Check_AnEmptyGitConfigAndABigButAllowedOne_AreLocal()
    {
        _world.MakeRepository(string.Empty);
        Assert.Equal("local", Check(_world.ParkDir, _world.State).Repository);

        File.WriteAllText(Path.Combine(_world.ParkDir, ".git", "config"), "[core]\n" + new string('#', 900 * 1024) + "\n");
        Assert.Equal("local", Check(_world.ParkDir, _world.State).Repository);
    }

    [Fact]
    public void Check_ADirectoryInsideARepository_LooksAtTheConfigOfTheRepositoryAbove()
    {
        string repo = Path.Combine(_world.Root, "repo");
        _ = Directory.CreateDirectory(Path.Combine(repo, ".git"));
        File.WriteAllText(Path.Combine(repo, ".git", "config"), "[core]\n\tbare = false\n");
        string deep = Path.Combine(repo, "a", "b", "park");
        _ = Directory.CreateDirectory(deep);

        ParkDirCheck check = Check(deep, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal("local", check.Repository);

        File.WriteAllText(Path.Combine(repo, ".git", "config"), "[remote \"origin\"]\n\turl = x\n");
        Assert.Equal(Remote, Check(deep, _world.State).Refusal);
    }

    // --- a repository with a remote, an include, a url, or a config that cannot be trusted ---

    [Theory]
    [InlineData("[remote \"origin\"]\n\turl = https://example.com/x.git\n")]
    [InlineData("[core]\n[remote \"origin\"]\n")]
    [InlineData("[REMOTE \"x\"]\n")]
    [InlineData("[Remote \"x\"]\n")]
    [InlineData("  [remote \"x\"]\n")]
    [InlineData("\t[remote \"x\"]\r\n")]
    [InlineData("[ remote \"x\"]\n")]
    [InlineData("[remote.x]\n")]
    [InlineData("[remote]\n")]
    [InlineData("[include]\n\tpath = ../other\n")]
    [InlineData("[INCLUDE]\n\tpath = ../other\n")]
    [InlineData("[includeIf \"gitdir:/x/\"]\n\tpath = ../other\n")]
    [InlineData("[includeif \"gitdir:/x/\"]\n")]
    [InlineData("[core]\nurl = https://example.com/x.git\n")]
    [InlineData("[core]\n\turl=https://example.com/x.git\n")]
    [InlineData("[core]\n\tURL = https://example.com/x.git\n")]
    [InlineData("[core]\n\tpushurl = https://example.com/x.git\n")]
    [InlineData("[core]\n\tPushUrl=x\n")]
    [InlineData("[core]\n\turl\t= x\n")]
    [InlineData("url = x")]
    [InlineData("[core]\r\n[remote \"x\"]\r\n")]
    public void Check_AConfigThatNamesARemoteOrIncludesAFile_IsRefusedAsHavingARemote(string config)
    {
        _world.MakeRepository(config);

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal(Remote, check.Refusal);
        Assert.Null(check.Accepted);
        Assert.Null(check.Pending);
    }

    [Fact]
    public void Check_AMissingConfig_IsRefusedAsHavingARemote()
    {
        _world.MakeRepository(config: null);

        Assert.Equal(Remote, Check(_world.ParkDir, _world.State).Refusal);
    }

    [Fact]
    public void Check_AConfigThatIsADirectory_IsRefusedAsHavingARemote()
    {
        _world.MakeRepository(config: null);
        _ = Directory.CreateDirectory(Path.Combine(_world.ParkDir, ".git", "config"));

        Assert.Equal(Remote, Check(_world.ParkDir, _world.State).Refusal);
    }

    [Fact]
    public void Check_ATooLargeConfig_IsRefusedAsHavingARemote()
    {
        _world.MakeRepository("[core]\n" + new string('#', (1024 * 1024) + 1));

        Assert.Equal(Remote, Check(_world.ParkDir, _world.State).Refusal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AConfigThatIsASymbolicLink_IsRefusedAsHavingARemote()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _world.MakeRepository(config: null);
        string real = Path.Combine(_world.Root, "real-config");
        File.WriteAllText(real, "[core]\n\tbare = false\n");
        _ = File.CreateSymbolicLink(Path.Combine(_world.ParkDir, ".git", "config"), real);

        Assert.Equal(Remote, Check(_world.ParkDir, _world.State).Refusal);
    }

    [Fact]
    public void Check_AGitFile_IsRefusedAsAWorktreeOrSubmodule()
    {
        File.WriteAllText(Path.Combine(_world.ParkDir, ".git"), "gitdir: /elsewhere/.git/worktrees/x\n");

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.Equal("repository is a worktree or submodule", check.Refusal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AGitEntryThatIsASymbolicLinkToADirectory_IsRefusedLikeAGitFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_world.Root, "real-git");
        _ = Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "config"), "[core]\n\tbare = false\n");
        _ = Directory.CreateSymbolicLink(Path.Combine(_world.ParkDir, ".git"), real);

        Assert.Equal("repository is a worktree or submodule", Check(_world.ParkDir, _world.State).Refusal);
    }

    // --- GitWorkTree ---

    [Fact]
    public void Find_ThePathItselfOrTheNearestAncestorWithAGitEntry()
    {
        string outer = Path.Combine(_world.Root, "outer");
        string inner = Path.Combine(outer, "inner");
        string leaf = Path.Combine(inner, "x", "y");
        _ = Directory.CreateDirectory(Path.Combine(outer, ".git"));
        _ = Directory.CreateDirectory(leaf);

        Assert.Equal(outer, GitWorkTree.Find(leaf));
        Assert.Equal(outer, GitWorkTree.Find(outer));

        File.WriteAllText(Path.Combine(inner, ".git"), "gitdir: x");
        Assert.Equal(inner, GitWorkTree.Find(leaf));
        Assert.Equal(".git", GitWorkTree.EntryName);
    }

    [Fact]
    public void Find_NoRepository_IsNull()
    {
        _world.SkipInsideRepository();

        Assert.Null(GitWorkTree.Find(_world.ParkDir));
    }

    // --- the directory of the park itself ---

    [Fact]
    public void Check_EveryRefusalOfTheDirectory_HasItsFixedReason()
    {
        _world.SkipInsideRepository();
        string file = Path.Combine(_world.Root, "a-file");
        File.WriteAllText(file, "x");

        Assert.Equal("not a rooted path", Check("relative/park", _world.State).Refusal);
        Assert.Equal("not a rooted path", Check(string.Empty, _world.State).Refusal);
        Assert.Equal("does not exist", Check(Path.Combine(_world.Root, "nope"), _world.State).Refusal);
        Assert.Equal("not a directory", Check(file, _world.State).Refusal);
        Assert.Equal("overlaps the state directory", Check(_world.State, _world.State).Refusal);
        Assert.False(Directory.Exists(Path.Combine(_world.Root, "nope")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AParkDirThatIsASymbolicLink_IsRefusedAndTheTargetIsNotWrittenTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = Path.Combine(_world.Root, "target");
        string link = Path.Combine(_world.Root, "link");
        _ = Directory.CreateDirectory(target);
        _ = Directory.CreateSymbolicLink(link, target);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(link, _world.State);

        Assert.Equal("is a symbolic link", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_ADanglingSymbolicLinkAsParkDir_IsRefusedAsALinkAndNothingIsMadeAtItsTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string link = Path.Combine(_world.Root, "link");
        string target = Path.Combine(_world.Root, "nowhere");
        _ = Directory.CreateSymbolicLink(link, target);

        Assert.Equal("is a symbolic link", Check(link, _world.State).Refusal);
        Assert.False(Directory.Exists(target));
    }

    // --- the state directory ---

    [Fact]
    public void Check_AParkDirInsideTheStateDirectory_IsRefused()
    {
        string inside = Path.Combine(_world.State, "park");
        _ = Directory.CreateDirectory(inside);

        ParkDirCheck check = Check(inside, _world.State);

        Assert.Equal("overlaps the state directory", check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(inside, "parked")));
    }

    [Fact]
    public void Check_AParkDirThatHoldsTheStateDirectory_IsRefused()
    {
        ParkDirCheck check = Check(_world.Root, _world.State);

        Assert.Equal("overlaps the state directory", check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(_world.Root, "parked")));
    }

    [Fact]
    public void Check_APathThatReachesTheStateDirectoryThroughDotDot_IsStillOverlapping()
    {
        string sneaky = Path.Combine(_world.Root, "elsewhere", "..", "state");

        Assert.Equal("overlaps the state directory", Check(sneaky, _world.State).Refusal);
        Assert.Equal("overlaps the state directory", Check(_world.ParkDir, Path.Combine(_world.ParkDir, "x", "..")).Refusal);
    }

    [Fact]
    public void Check_ADirectoryWhoseNameOnlyStartsLikeTheStateDirectory_IsNotAnOverlap()
    {
        _world.SkipInsideRepository();
        string sibling = Path.Combine(_world.Root, "state-park");
        _ = Directory.CreateDirectory(sibling);

        ParkDirCheck check = Check(sibling, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
    }

    // --- parked and parked/pending ---

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [UnsupportedOSPlatform("windows")]
    public void Check_ParkedOrPendingThatIsASymbolicLink_IsRefusedAndNothingIsWritten(bool pending, bool toOutside)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = toOutside ? Path.Combine(_world.Root, "outside") : Path.Combine(_world.ParkDir, "inside");
        _ = Directory.CreateDirectory(target);
        if (pending)
        {
            _ = Directory.CreateDirectory(_world.Parked);
            _ = Directory.CreateSymbolicLink(_world.Pending, target);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(_world.Parked, target);
        }

        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.Equal("parked is a symbolic link", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_ADanglingSymbolicLinkForParked_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateSymbolicLink(_world.Parked, Path.Combine(_world.Root, "nowhere"));

        Assert.Equal("parked is a symbolic link", Check(_world.ParkDir, _world.State).Refusal);
        Assert.False(Directory.Exists(Path.Combine(_world.Root, "nowhere")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_ParkedOrPendingThatIsAFile_IsRefusedAndNothingIsWritten(bool pending)
    {
        if (pending)
        {
            _ = Directory.CreateDirectory(_world.Parked);
            File.WriteAllText(_world.Pending, "x");
        }
        else
        {
            File.WriteAllText(_world.Parked, "x");
        }

        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.Equal("parked is not a directory", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_TheDirectoriesItMakes_AreOwnerOnlyAndExistingOnesKeepTheirMode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SkipInsideRepository();

        _ = Check(_world.ParkDir, _world.State);

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(_world.Parked));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(_world.Pending));

        // An existing directory is the user's: its mode is not changed, a directory made inside it is owner-only.
        string other = Path.Combine(_world.Root, "other");
        string parked = Path.Combine(other, "parked");
        _ = Directory.CreateDirectory(parked);
        const UnixFileMode roomy = OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(parked, roomy);

        ParkDirCheck check = Check(other, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal(roomy, File.GetUnixFileMode(parked));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.Combine(parked, "pending")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AParkDirThatCannotBeWrittenTo_IsRefusedWithoutAnExceptionAndNothingIsMade()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "a privileged process ignores the mode");
        _world.SkipInsideRepository();
        File.SetUnixFileMode(_world.ParkDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            ParkDirCheck check = Check(_world.ParkDir, _world.State);

            Assert.Equal("could not be looked at", check.Refusal);
            Assert.Empty(Directory.GetFileSystemEntries(_world.ParkDir));
        }
        finally
        {
            File.SetUnixFileMode(_world.ParkDir, OwnerOnly);
        }
    }

    // --- a refused directory of the park is not written to ---

    public static TheoryData<string> OrdinaryRefusals() =>
        ["remote", "include", "worktree", "gitlink", "parkedlink", "pendinglink", "parkedfile", "pendingfile", "state"];

    [Theory]
    [MemberData(nameof(OrdinaryRefusals))]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnOrdinaryRefusal_LeavesTheWholeTreeByteIdentical(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string stateDir = Arrange(kind);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, stateDir);

        Assert.False(check.IsAccepted);
        Assert.Equal(before, _world.Snapshot());
    }

    private string Arrange(string kind) => _world.Refuse(kind);

    // --- the review fixes: a link anywhere on the way, every repository above, the remotes a scan could miss ---

    private static void MakeGit(string directory, string config)
    {
        string git = Path.Combine(directory, ".git");
        _ = Directory.CreateDirectory(git);
        File.WriteAllText(Path.Combine(git, "config"), config);
    }

    // The byte order mark of UTF-8 where the text says <BOM>.
    private static string WithBom(string text) => text.Replace("<BOM>", ((char)0xFEFF).ToString(), StringComparison.Ordinal);

    // Old code (571393e): only the last component of parkDir was looked at for a link. Fails there (accepted).
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AParkDirReachedThroughASymbolicLinkOfAnAncestor_IsRefusedAsALinkAndNothingIsWritten()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_world.Root, "real");
        _ = Directory.CreateDirectory(Path.Combine(real, "park"));
        string via = Path.Combine(_world.Root, "via");
        _ = Directory.CreateSymbolicLink(via, real);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(Path.Combine(via, "park"), _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal("is a symbolic link", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // Old code: the overlap test was textual, so a path through a link into the state directory passed. Fails there.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Check_AParkDirThatReachesTheStateDirectoryThroughALink_IsRefusedAsALink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(Path.Combine(_world.State, "park"));
        string via = Path.Combine(_world.Root, "via");
        _ = Directory.CreateSymbolicLink(via, _world.State);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(Path.Combine(via, "park"), _world.State);

        Assert.Equal("is a symbolic link", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // The nearest .git is the parent's: refused on 571393e too (pins the behaviour, not a new defect).
    [Fact]
    public void Check_AParentWithARemoteAndNoRepositoryInTheParkDir_IsRefused()
    {
        MakeGit(_world.Root, "[remote \"o\"]\n\turl = x\n");
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.Equal(Remote, check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // Old code stopped at the nearest .git (the clean one of the parkDir). Fails there (accepted as local).
    [Fact]
    public void Check_AParentWithARemoteAboveAParkDirWithItsOwnCleanRepository_IsRefused()
    {
        MakeGit(_world.Root, "[remote \"o\"]\n\turl = x\n");
        _world.MakeRepository("[core]\n\tbare = false\n");
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal(Remote, check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // Old code: only the nearest repository counted. A farther one with an include is refused now. Fails on 571393e.
    [Fact]
    public void Check_AnAncestorTwoLevelsUpWithAnInclude_IsRefusedWhateverIsBetween()
    {
        MakeGit(_world.Root, "[include]\n\tpath = x\n");
        string middle = Path.Combine(_world.ParkDir, "mid");
        _ = Directory.CreateDirectory(middle);
        MakeGit(middle, "[core]\n");
        string deep = Path.Combine(middle, "deep");
        _ = Directory.CreateDirectory(deep);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(deep, _world.State);

        Assert.Equal(Remote, check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // Old code: a BOM kept the first line from being read as a section; two sections or a key after "]" on one line
    // were not seen (the old scan looked at the line start only). Each of these was accepted as local on 571393e.
    [Theory]
    [InlineData("<BOM>[remote \"o\"]\n")]
    [InlineData("<BOM>[remote \"o\"] url = x\n")]
    [InlineData("<BOM>[include]\n\tpath = x\n")]
    [InlineData("[core] [remote \"o\"]\n")]
    [InlineData("[core][remote \"o\"]\n")]
    [InlineData("[core]\t[Remote \"o\"]\n")]
    [InlineData("[core] [INCLUDE]\n")]
    [InlineData("[core] [includeIf \"gitdir:/x/\"]\n")]
    [InlineData("[core] url = x\n")]
    [InlineData("[core] URL = x\n")]
    [InlineData("[core] PUSHURL=x\n")]
    [InlineData("[core] bare = false [x] url = y\n")]
    [InlineData("[core] [REMOTE \"O\"]\n")]
    public void Check_AConfigThatHidesARemoteInTheOldScan_IsRefusedAsHavingARemote(string config)
    {
        _world.MakeRepository(WithBom(config));
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal(Remote, check.Refusal);
        Assert.Null(check.Accepted);
        Assert.Equal(before, _world.Snapshot());
    }

    // The BOM alone is not a reason: stripped, a clean config is local (passes on the old code too).
    [Fact]
    public void Check_ACleanConfigWithAByteOrderMark_IsLocal()
    {
        _world.MakeRepository(WithBom("<BOM>[core]\n\tbare = false\n"));

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal("local", check.Repository);
    }

    // Old code ignored both files: git reads its configuration from elsewhere. Each fails on 571393e (local).
    [Theory]
    [InlineData("commondir")]
    [InlineData("config.worktree")]
    public void Check_AGitDirectoryThatPointsElsewhereForItsConfiguration_IsRefusedAsHavingARemote(string name)
    {
        _world.MakeRepository("[core]\n\tbare = false\n");
        File.WriteAllText(Path.Combine(_world.ParkDir, ".git", name), "../other\n");
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal(Remote, check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    // Old code had no such reason (it never looked at the mode of parked or of pending). Fails on 571393e.
    [Theory]
    [InlineData(false, UnixFileMode.GroupWrite)]
    [InlineData(false, UnixFileMode.OtherWrite)]
    [InlineData(false, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite)]
    [InlineData(true, UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Check_ParkedOrPendingThatOthersCanWriteTo_IsRefusedAndNothingIsWritten(bool pending, UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SkipInsideRepository();
        _ = Directory.CreateDirectory(pending ? _world.Pending : _world.Parked);
        File.SetUnixFileMode(_world.Parked, OwnerOnly | (pending ? UnixFileMode.None : extra));
        if (pending)
        {
            File.SetUnixFileMode(_world.Pending, OwnerOnly | extra);
        }

        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal("parked is writable by others", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
        Assert.Equal(pending, Directory.Exists(_world.Pending));
    }

    // --- StaleEntry: the entries that belong to a test of the name ---

    [Theory]
    [InlineData("SalesOrderSave.cs")]
    [InlineData("salesordersave.cs")]
    [InlineData("SALESORDERSAVE.CS")]
    [InlineData("SalesOrderSave.step7.verified.png")]
    [InlineData("SALESORDERSAVE.STEP7.VERIFIED.PNG")]
    [InlineData("SalesOrderSave.bak")]
    [InlineData("SalesOrderSave.")]
    [InlineData("SalesOrderSave.d")]
    public void StaleEntry_ACsFileOrAnythingThatStartsWithTheNameAndADot_IsFoundWithItsOwnName(string entry)
    {
        // Win32 strips a trailing dot of a name: the file is made as SalesOrderSave, which is no such entry.
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && entry.EndsWith('.'),
            "a name with a trailing dot (Win32 strips it)");
        _ = Directory.CreateDirectory(_world.Pending);
        File.WriteAllText(Path.Combine(_world.Pending, entry), "x");

        Assert.Equal(entry, ParkDirGuard.StaleEntry(_world.Pending, "SalesOrderSave"));
    }

    // Pinned near misses: neither "<Name>.cs" nor "<Name>." in front.
    [Theory]
    [InlineData("SalesOrderSaveX.cs")]
    [InlineData("SalesOrderSav.cs")]
    [InlineData("XSalesOrderSave.cs")]
    [InlineData("SalesOrderSave")]
    [InlineData("Other.cs")]
    [InlineData("SalesOrderSave_step7.png")]
    public void StaleEntry_AnEntryOfAnotherName_IsNotFound(string entry)
    {
        _ = Directory.CreateDirectory(_world.Pending);
        File.WriteAllText(Path.Combine(_world.Pending, entry), "x");

        Assert.Null(ParkDirGuard.StaleEntry(_world.Pending, "SalesOrderSave"));
    }

    [Fact]
    public void StaleEntry_ADirectoryThatCannotBeListed_CountsAsTakenWithTheNameOfTheTestFile() =>
        Assert.Equal("Any.cs", ParkDirGuard.StaleEntry(Path.Combine(_world.Root, "missing"), "Any"));

    // --- AcceptedExists ---

    [Fact]
    public void AcceptedExists_AnEntryOfThatNameInAnyLetterCase_IsFound()
    {
        _ = Directory.CreateDirectory(_world.Parked);
        File.WriteAllText(Path.Combine(_world.Parked, "SalesOrderSave.cs"), "x");
        _ = Directory.CreateDirectory(Path.Combine(_world.Parked, "Folder.cs"));

        Assert.True(ParkDirGuard.AcceptedExists(_world.Parked, "SalesOrderSave.cs"));
        Assert.True(ParkDirGuard.AcceptedExists(_world.Parked, "salesordersave.cs"));
        Assert.True(ParkDirGuard.AcceptedExists(_world.Parked, "SALESORDERSAVE.CS"));
        Assert.True(ParkDirGuard.AcceptedExists(_world.Parked, "FOLDER.cs"));
        Assert.False(ParkDirGuard.AcceptedExists(_world.Parked, "SalesOrder.cs"));
        Assert.False(ParkDirGuard.AcceptedExists(_world.Parked, "SalesOrderSave.cs2"));
    }

    [Fact]
    public void AcceptedExists_OnlyTheNamesInThatDirectory_AreLookedAt()
    {
        _ = Directory.CreateDirectory(_world.Pending);
        File.WriteAllText(Path.Combine(_world.Pending, "Other.cs"), "x");

        Assert.False(ParkDirGuard.AcceptedExists(_world.Parked, "Other.cs"));
        Assert.True(ParkDirGuard.AcceptedExists(_world.Pending, "other.CS"));
    }

    [Fact]
    public void AcceptedExists_ADirectoryThatCannotBeListed_CountsAsTaken() =>
        Assert.True(ParkDirGuard.AcceptedExists(Path.Combine(_world.Root, "missing"), "Any.cs"));

    [Fact]
    public void Check_NullArguments_Throw()
    {
        _ = Assert.Throws<ArgumentNullException>(() => Check(parkDir: null!, _world.State));
        _ = Assert.Throws<ArgumentNullException>(() => Check(_world.ParkDir, stateDirectory: null!));
        _ = Assert.Throws<ArgumentNullException>(() => ParkDirGuard.AcceptedExists(acceptedDir: null!, "x"));
    }

    // --- round 3: the owner of the directories, the wider scan of the configuration ---
    // All of these fail on d-before-fix2 (the commit before "fix: parkDir guard - owner checks..."): the guard had no
    // owner parameter, no reason "is not owned by the user" / "parked is not owned by the user" / "is writable by
    // others", and its scan knew only remote / include sections and url / pushurl keys and no continuation line.

    [Theory]
    [InlineData("park", "is not owned by the user")]
    [InlineData("parked", "parked is not owned by the user")]
    [InlineData("pending", "parked is not owned by the user")]
    [UnsupportedOSPlatform("windows")]
    public void Check_ADirectoryThatTheOwnerReportsAsOwnedByAnotherUser_IsRefusedAndNothingIsWritten(string which, string reason)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _world.SkipInsideRepository();
        _ = Directory.CreateDirectory(_world.Pending);
        string path = which switch { "park" => _world.ParkDir, "parked" => _world.Parked, _ => _world.Pending };
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State, new FakeOwner().Owning(path, FakeOwner.Other));

        Assert.False(check.IsAccepted);
        Assert.Equal(reason, check.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    [Theory]
    [InlineData("park", "is not owned by the user")]
    [InlineData("parked", "parked is not owned by the user")]
    [InlineData("pending", "parked is not owned by the user")]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnOwnerThatCannotTell_IsRefusedLikeAForeignOne(string which, string reason)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _world.SkipInsideRepository();
        _ = Directory.CreateDirectory(_world.Pending);
        string path = which switch { "park" => _world.ParkDir, "parked" => _world.Parked, _ => _world.Pending };
        string[] before = _world.Snapshot();

        ParkDirCheck unknown = Check(_world.ParkDir, _world.State, new FakeOwner().Owning(path, owner: null));
        ParkDirCheck throwing = Check(_world.ParkDir, _world.State, new FakeOwner().Throwing(path, new InvalidOperationException("x")));

        Assert.Equal(reason, unknown.Refusal);
        Assert.Equal(reason, throwing.Refusal);
        Assert.Equal(before, _world.Snapshot());
    }

    [Theory]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.OtherWrite)]
    [InlineData(UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AParkDirThatOthersCanWriteTo_IsRefusedAndNothingIsWritten(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SkipInsideRepository();
        File.SetUnixFileMode(_world.ParkDir, OwnerOnly | extra);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal("is writable by others", check.Refusal);
        Assert.Equal(before, _world.Snapshot());
        Assert.False(Directory.Exists(_world.Parked));
    }

    [Theory]
    [InlineData("[branch \"main\"]\n\tremote = origin\n")]
    [InlineData("[branch \"main\"]\n")]
    [InlineData("[BRANCH \"x\"]\n")]
    [InlineData("[core]\n[ branch \"x\"]\n")]
    [InlineData("[url \"git@x:\"]\n\tinsteadOf = y\n")]
    [InlineData("[URL \"git@x:\"]\n")]
    [InlineData("[submodule \"a\"]\n\tpath = a\n")]
    [InlineData("[Submodule \"a\"]\n")]
    [InlineData("[core]\n\tremote = origin\n")]
    [InlineData("[core]\nREMOTE=origin\n")]
    [InlineData("[core]\n\tpushRemote = x\n")]
    [InlineData("[core]\n\tpushremote=x\n")]
    [InlineData("[core]\n\tpushDefault = x\n")]
    [InlineData("[core]\n\tPUSHDEFAULT=x\n")]
    [InlineData("[core] remote = origin\n")]
    [InlineData("[core] pushRemote = x\n")]
    [InlineData("[core] pushDefault = x\n")]
    [InlineData("[user]\n\tname = x \\\n\turl = y\n")]
    [InlineData("[core]\n\tbare = false\\\n")]
    [InlineData("[core]\n\tbare = false\\   \n")]
    [InlineData("[core]\n\tbare = false \\ \t\r\n")]
    public void Check_AConfigWithABranchUrlSubmoduleRemoteKeyOrContinuation_IsRefusedAsHavingARemoteAndNothingIsWritten(string config)
    {
        _world.MakeRepository(config);
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.False(check.IsAccepted);
        Assert.Equal(Remote, check.Refusal);
        Assert.Null(check.Accepted);
        Assert.Null(check.Pending);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Check_AConfigWithOnlyCoreAndUserKeys_IsStillALocalRepository()
    {
        _world.MakeRepository("[core]\n\trepositoryformatversion = 0\n\tbare = false\n\tfilemode = true\n[user]\n\tname = x\n\temail = x@x\n");

        ParkDirCheck check = Check(_world.ParkDir, _world.State);

        Assert.True(check.IsAccepted, check.Refusal);
        Assert.Equal("local", check.Repository);
    }

    // --- round 4: the ancestors of the directory of the park (the rules of the ancestors of the state directory) ---
    // All of these fail on HEAD~1 (the commit before "fix: the ancestors of parkDir follow the state guard's rules"):
    // ParkDirGuard had no AncestorRefusal, so the reason "has an ancestor others can change" did not exist and a
    // writable or foreign ancestor was accepted. The two "accepted" cases pass there too (they pin the exceptions).

    private const string ForeignAncestor = "has an ancestor others can change";

    // A park directory two levels below the root of the world: its parent is "mid", its grandparent is "top".
    private (string Top, string Mid, string Park) DeepPark()
    {
        string top = Path.Combine(_world.Root, "top");
        string mid = Path.Combine(top, "mid");
        string park = Path.Combine(mid, "park");
        _ = Directory.CreateDirectory(park);
        return (top, mid, park);
    }

    private static string Ancestor(bool grandparent, (string Top, string Mid, string Park) deep) =>
        grandparent ? deep.Top : deep.Mid;

    [Theory]
    [InlineData(false, UnixFileMode.GroupWrite)]
    [InlineData(false, UnixFileMode.OtherWrite)]
    [InlineData(false, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite)]
    [InlineData(true, UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnAncestorThatOthersCanWriteToWithoutTheStickyBit_IsRefusedAndNothingIsWritten(bool grandparent, UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SkipInsideRepository();
        (string Top, string Mid, string Park) deep = DeepPark();
        string ancestor = Ancestor(grandparent, deep);
        File.SetUnixFileMode(ancestor, OwnerOnly | extra);
        try
        {
            string[] before = _world.Snapshot();

            ParkDirCheck check = Check(deep.Park, _world.State);

            Assert.False(check.IsAccepted);
            Assert.Equal(ForeignAncestor, check.Refusal);
            Assert.Equal(ancestor, check.RefusedPath);
            Assert.Null(check.Accepted);
            Assert.Equal(before, _world.Snapshot());
            Assert.False(Directory.Exists(Path.Combine(deep.Park, "parked")));
        }
        finally
        {
            File.SetUnixFileMode(ancestor, OwnerOnly);
        }
    }

    [Theory]
    [InlineData(false, UnixFileMode.GroupWrite)]
    [InlineData(false, UnixFileMode.OtherWrite)]
    [InlineData(false, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite)]
    [InlineData(true, UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnAncestorThatOthersCanWriteToWithTheStickyBit_IsAccepted(bool grandparent, UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SkipInsideRepository();
        (string Top, string Mid, string Park) deep = DeepPark();
        string ancestor = Ancestor(grandparent, deep);
        File.SetUnixFileMode(ancestor, OwnerOnly | extra | UnixFileMode.StickyBit);
        try
        {
            ParkDirCheck check = Check(deep.Park, _world.State);

            Assert.True(check.IsAccepted, check.Refusal);
            Assert.Equal(Path.Combine(deep.Park, "parked"), check.Accepted);
        }
        finally
        {
            File.SetUnixFileMode(ancestor, OwnerOnly);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnAncestorThatTheOwnerReportsAsOwnedByAnotherUser_IsRefusedAndNothingIsWritten(bool grandparent)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _world.SkipInsideRepository();
        (string Top, string Mid, string Park) deep = DeepPark();
        string[] before = _world.Snapshot();

        ParkDirCheck check = Check(deep.Park, _world.State, new FakeOwner().Owning(Ancestor(grandparent, deep), FakeOwner.Other));

        Assert.False(check.IsAccepted);
        Assert.Equal(ForeignAncestor, check.Refusal);
        Assert.Equal(Ancestor(grandparent, deep), check.RefusedPath);
        Assert.Equal(before, _world.Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnAncestorOwnedByRoot_IsAccepted(bool grandparent)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _world.SkipInsideRepository();
        (string Top, string Mid, string Park) deep = DeepPark();

        ParkDirCheck check = Check(deep.Park, _world.State, new FakeOwner().Owning(Ancestor(grandparent, deep), 0));

        Assert.True(check.IsAccepted, check.Refusal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public void Check_AnAncestorWhoseOwnerCannotBeTold_IsRefusedAndNothingIsWritten(bool grandparent)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _world.SkipInsideRepository();
        (string Top, string Mid, string Park) deep = DeepPark();
        string ancestor = Ancestor(grandparent, deep);
        string[] before = _world.Snapshot();

        ParkDirCheck unknown = Check(deep.Park, _world.State, new FakeOwner().Owning(ancestor, owner: null));
        ParkDirCheck throwing = Check(deep.Park, _world.State, new FakeOwner().Throwing(ancestor, new InvalidOperationException("x")));

        Assert.Equal((ForeignAncestor, ancestor), (unknown.Refusal, unknown.RefusedPath));
        Assert.Equal((ForeignAncestor, ancestor), (throwing.Refusal, throwing.RefusedPath));
        Assert.Equal(before, _world.Snapshot());
    }

    // The owner of every path is the current user, unless the test says otherwise per path (the pattern of the
    // tests of the state directory).
    private sealed class FakeOwner : IStateDirectoryOwner
    {
        public const uint Me = 1000;
        public const uint Other = 2000;

        private readonly Dictionary<string, uint?> _owners = [with(StringComparer.Ordinal)];
        private readonly Dictionary<string, Exception> _failures = [with(StringComparer.Ordinal)];

        public uint CurrentUser => Me;

        public FakeOwner Owning(string path, uint? owner)
        {
            _owners[path] = owner;
            return this;
        }

        public FakeOwner Throwing(string path, Exception failure)
        {
            _failures[path] = failure;
            return this;
        }

        public uint? OwnerOf(string path)
        {
            if (_failures.TryGetValue(path, out Exception? failure))
            {
                throw failure;
            }

            return _owners.TryGetValue(path, out uint? owner) ? owner : Me;
        }
    }

    // The guard with an owner that says every path is the user's, unless the test gives another.
    private static ParkDirCheck Check(string parkDir, string stateDirectory, IStateDirectoryOwner? owner = null) =>
        ParkDirGuard.Check(parkDir, stateDirectory, owner ?? new FakeOwner());
}
