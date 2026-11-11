using System.Runtime.Versioning;
using System.Security.Cryptography;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// The guard on the state directory, in process: symbolic link, mode, owner, root (decision 0002 B4).
public sealed class StateDirectoryGuardTests : IDisposable
{
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode AllBits = OwnerOnly |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private readonly string _root = Path.Combine(
        OperatingSystem.IsWindows() ? Path.GetTempPath() : "/tmp",
        "ucg-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A test directory that stays is not a failure of the test.
        }
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_SymlinkToAnOwnerOnlyDirectory_IsRefusedAsSymbolicLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = MakeDirectory("target", OwnerOnly);
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, target);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false);

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.SymbolicLink, check.Refusal);
        Assert.Equal("state directory is a symbolic link: " + link, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DanglingSymlink_IsRefusedAndNothingIsCreatedAtTheTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(_root);
        string target = Path.Combine(_root, "nowhere");
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, target);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false);

        Assert.Equal(StateDirectoryRefusal.SymbolicLink, check.Refusal);
        Assert.Contains(link, check.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(target));
        Assert.False(File.Exists(target));
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.GroupExecute)]
    [InlineData(UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.GroupWrite | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_GroupOrOtherBits_IsRefusedAsNotOwnerOnly(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string dir = MakeDirectory("open", OwnerOnly | extra);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false);

        Assert.Equal(StateDirectoryRefusal.NotOwnerOnly, check.Refusal);
        Assert.Equal("state directory is not owner-only: " + dir, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MissingDirectory_IsCreatedOwnerOnlyAndReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _ = Directory.CreateDirectory(_root);
        string dir = Path.Combine(_root, "fresh");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false);

        Assert.True(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.None, check.Refusal);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
        Assert.Empty(Directory.GetFileSystemEntries(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ExistingOwnerOnlyDirectory_IsReadyAndItsContentsAndModeAreUnchanged()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string dir = MakeDirectory("mine", OwnerOnly);
        string file = Path.Combine(dir, "keep.txt");
        File.WriteAllText(file, "x");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner(ours: true));

        Assert.True(check.IsReady);
        Assert.Equal([file], Directory.GetFileSystemEntries(dir));
        Assert.Equal("x", File.ReadAllText(file));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerProofSaysNotOurs_IsRefusedAsForeignOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("theirs", OwnerOnly);
        FakeOwner owner = new(ours: false);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.Equal(StateDirectoryRefusal.ForeignOwner, check.Refusal);
        Assert.Equal("state directory does not belong to the current user: " + dir, check.Message);
        Assert.Equal(dir, owner.LastPath);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerProofThrows_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("broken", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner(ours: true, throws: true));

        Assert.False(check.IsReady);
        Assert.NotEqual(StateDirectoryRefusal.None, check.Refusal);
        Assert.NotEmpty(check.Message);
        Assert.EndsWith(dir, check.Message, StringComparison.Ordinal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MissingDirectory_OwnerProofIsAskedAfterTheDirectoryIsMade()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _ = Directory.CreateDirectory(_root);
        string dir = Path.Combine(_root, "fresh");
        FakeOwner owner = new(ours: true);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.True(check.IsReady);
        Assert.Equal(dir, owner.LastPath);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentWritableByEveryoneWithoutSticky_IsRefusedAsForeignParent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string parent = MakeDirectory("open-parent", AllBits);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner(ours: true));

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.Equal("state directory parent is writable by others: " + dir, check.Message);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentWritableByGroup_IsRefusedAsForeignParent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string parent = MakeDirectory(
            "group-parent",
            OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner(ours: true));

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.Equal("state directory parent is writable by others: " + dir, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentWritableByEveryoneWithSticky_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string parent = MakeDirectory("sticky-parent", AllBits | UnixFileMode.StickyBit);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner(ours: true));

        Assert.True(check.IsReady);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_Privileged_IsReportedBeforeEveryOtherRefusal()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string open = MakeDirectory("open", OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, open);
        string openParent = MakeDirectory("open-parent", AllBits);
        FakeOwner owner = new(ours: false);

        Assert.Equal(StateDirectoryRefusal.Privileged, StateDirectoryGuard.Prepare(link, isPrivileged: true, owner).Refusal);
        Assert.Equal(StateDirectoryRefusal.Privileged, StateDirectoryGuard.Prepare(open, isPrivileged: true, owner).Refusal);
        Assert.Equal(
            StateDirectoryRefusal.Privileged,
            StateDirectoryGuard.Prepare(Path.Combine(openParent, "state"), isPrivileged: true, owner).Refusal);
        Assert.Null(owner.LastPath);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_Privileged_IsRefusedAsRoot()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string dir = MakeDirectory("rooted", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: true);

        Assert.Equal(StateDirectoryRefusal.Privileged, check.Refusal);
        Assert.Equal("refusing to run as root: " + dir, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentThatIsASymlink_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string realParent = MakeDirectory("real", OwnerOnly);
        string linkedParent = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(linkedParent, realParent);
        string dir = Path.Combine(linkedParent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false);

        Assert.True(check.IsReady);
        Assert.True(Directory.Exists(Path.Combine(realParent, "state")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_SymlinkToAGroupReadableDirectory_ReportsTheSymlinkFirst()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = MakeDirectory("open", OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, target);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false);

        Assert.Equal(StateDirectoryRefusal.SymbolicLink, check.Refusal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_EveryRefusal_CarriesThePathOnOneLine()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string good = MakeDirectory("good", OwnerOnly);
        string open = MakeDirectory("open", OwnerOnly | UnixFileMode.OtherRead);
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, good);

        StateDirectoryCheck[] checks =
        [
            StateDirectoryGuard.Prepare(link, isPrivileged: false),
            StateDirectoryGuard.Prepare(open, isPrivileged: false),
            StateDirectoryGuard.Prepare(good, isPrivileged: true),
        ];
        string[] paths = [link, open, good];

        for (int index = 0; index < checks.Length; index++)
        {
            Assert.False(checks[index].IsReady);
            Assert.EndsWith(paths[index], checks[index].Message, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', checks[index].Message);
        }
    }

    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    [InlineData("/./")]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_SymlinkWithTrailingSeparators_IsRefusedAsSymbolicLinkWithoutThem(string suffix)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string target = MakeDirectory("target", OwnerOnly);
        string link = Path.Combine(_root, "link");
        _ = Directory.CreateSymbolicLink(link, target);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link + suffix, isPrivileged: false, new FakeOwner(ours: true));

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.SymbolicLink, check.Refusal);
        Assert.Equal("state directory is a symbolic link: " + link, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_RealDirectoryWithTrailingSlash_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string dir = MakeDirectory("mine", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir + "/", isPrivileged: false, new FakeOwner(ours: true));

        Assert.True(check.IsReady);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerProofThrowsANonIoException_IsRefusedAsForeignOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("broken", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner(ours: true, failure: new InvalidOperationException("not an IO failure")));

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignOwner, check.Refusal);
        Assert.Equal("state directory does not belong to the current user: " + dir, check.Message);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("//")]
    public void HostPaths_StateDirectoryWithTrailingSlash_IsNormalised(string suffix)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket path");
        string state = Path.Combine(_root, "state");

        HostPaths paths = new(state + suffix, "site");

        Assert.Equal(state, paths.StateDirectory);
        Assert.Equal(state + "/host.sock", paths.SocketPath);
    }

    private sealed class FakeOwner(bool ours, bool throws = false, Exception? failure = null) : IStateDirectoryOwner
    {
        public string? LastPath { get; private set; }

        public bool BelongsToCurrentUser(string path)
        {
            LastPath = path;
            if (failure is not null)
            {
                throw failure;
            }

            return throws ? throw new IOException("the proof failed") : ours;
        }
    }

    [UnsupportedOSPlatform("windows")]
    private string MakeDirectory(string name, UnixFileMode mode)
    {
        _ = Directory.CreateDirectory(_root);
        string path = Path.Combine(_root, name);
        _ = Directory.CreateDirectory(path);
        File.SetUnixFileMode(path, mode);
        return path;
    }
}
