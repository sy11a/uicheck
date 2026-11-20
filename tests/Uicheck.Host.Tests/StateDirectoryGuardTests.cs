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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false, owner: null);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false, owner: null);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner: null);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner: null);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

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
        FakeOwner owner = new FakeOwner().Owning(dir, FakeOwner.Other);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.Equal(StateDirectoryRefusal.ForeignOwner, check.Refusal);
        Assert.Equal("state directory does not belong to the current user: " + dir, check.Message);
        Assert.Equal(3, (int)check.Code);
        Assert.Equal(dir, owner.LastPath);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DirectoryOwnedByRoot_IsRefusedAsForeignOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("rootowned", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(dir, 0));

        Assert.Equal(StateDirectoryRefusal.ForeignOwner, check.Refusal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerOfTheDirectoryUnreadable_IsRefusedAsForeignOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("unreadable", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(dir, owner: null));

        Assert.Equal(StateDirectoryRefusal.ForeignOwner, check.Refusal);
        Assert.Equal("state directory does not belong to the current user: " + dir, check.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentOwnedByAnotherUser_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string parent = MakeDirectory("foreign-parent", OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(parent, FakeOwner.Other));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.Equal("state directory parent belongs to another user: " + dir, check.Message);
        Assert.Equal(3, (int)check.Code);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ParentOwnedByRoot_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string parent = MakeDirectory("root-parent", OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(parent, 0));

        Assert.True(check.IsReady);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerOfTheParentUnreadable_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string parent = MakeDirectory("unreadable-parent", OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(parent, owner: null));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerProofThrowsForTheParent_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string parent = MakeDirectory("broken-parent", OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Throwing(parent, new InvalidOperationException("not an IO failure")));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MissingParents_ParentChecksApplyToTheFirstExistingAncestor()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _ = Directory.CreateDirectory(_root);
        string dir = Path.Combine(_root, "a", "b", "state");

        FakeOwner foreign = new FakeOwner().Owning(_root, FakeOwner.Other);
        StateDirectoryCheck refused = StateDirectoryGuard.Prepare(dir, isPrivileged: false, foreign);

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, refused.Refusal);
        Assert.Equal(_root, foreign.Asked[0]);
        Assert.DoesNotContain(foreign.Asked, path => path == Path.Combine(_root, "a"));
        Assert.False(Directory.Exists(Path.Combine(_root, "a")));

        FakeOwner mine = new();
        StateDirectoryCheck ready = StateDirectoryGuard.Prepare(dir, isPrivileged: false, mine);

        Assert.True(ready.IsReady);
        Assert.Equal(_root, mine.Asked[0]);
        Assert.Contains(mine.Asked, path => path == dir);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ForeignOwnedGrandparent_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string grand = MakeDirectory("grand", OwnerOnly);
        string parent = Path.Combine(grand, "parent");
        _ = Directory.CreateDirectory(parent);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(grand, FakeOwner.Other));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_GroupWritableNonStickyGrandparent_IsRefusedAsForeignParent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string grand = MakeDirectory(
            "grand",
            OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
        string parent = Path.Combine(grand, "parent");
        _ = Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_StickyWorldWritableGrandparent_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string grand = MakeDirectory("grand", AllBits | UnixFileMode.StickyBit);
        string parent = Path.Combine(grand, "parent");
        _ = Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, OwnerOnly);
        string dir = Path.Combine(parent, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MadeComponentThatTheOwnerReportsAsForeign_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        _ = Directory.CreateDirectory(_root);
        string made = Path.Combine(_root, "a");
        string dir = Path.Combine(made, "b", "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Owning(made, FakeOwner.Other));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MadeComponentThatIsALinkAfterMaking_IsRefusedAsSymbolicLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(_root);
        string elsewhere = MakeDirectory("elsewhere", OwnerOnly);
        string made = Path.Combine(_root, "a");
        string dir = Path.Combine(made, "state");
        FakeOwner owner = new FakeOwner().OnFirstAsk(
            made,
            () =>
            {
                Directory.Delete(made);
                _ = Directory.CreateSymbolicLink(made, elsewhere);
            });

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.Equal(StateDirectoryRefusal.SymbolicLink, check.Refusal);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MissingComponents_AreMadeTopDownEachOwnerOnlyAndAskedTwice()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string baseDir = MakeDirectory("base", OwnerOnly);
        string a = Path.Combine(baseDir, "a");
        string b = Path.Combine(a, "b");
        string dir = Path.Combine(b, "state");
        FakeOwner owner = new();

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.True(check.IsReady);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(a));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(b));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(dir));
        Assert.True(owner.Asked.FindIndex(path => path == a) < owner.Asked.FindIndex(path => path == b));
        Assert.Equal(2, owner.Asked.Count(path => path == baseDir));
        Assert.Equal(2, owner.Asked.Count(path => path == a));
        Assert.Equal(2, owner.Asked.Count(path => path == b));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_AncestorLinkToADirectoryOfOurs_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = MakeDirectory("real", OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);
        string dir = Path.Combine(link, "x", "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
        Assert.True(Directory.Exists(Path.Combine(real, "x", "state")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DanglingAncestorLink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(_root);
        string nowhere = Path.Combine(_root, "nowhere");
        string link = Path.Combine(_root, "dangling");
        _ = Directory.CreateSymbolicLink(link, nowhere);
        string dir = Path.Combine(link, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(nowhere));
    }

    // The dangling link is refused for the hole it leaves, not for an owner the proof read: the same reason and line
    // without the proof of the owner, and with a relative target too (#32, review minor 5).
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DanglingAncestorLink_IsRefusedAsForeignParentOwnerWithItsLine(bool relative, bool withProof)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(_root);
        string nowhere = Path.Combine(_root, "nowhere");
        string link = Path.Combine(_root, "dangling");
        _ = Directory.CreateSymbolicLink(link, relative ? "nowhere" : nowhere);
        string dir = Path.Combine(link, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, withProof ? new FakeOwner() : null);

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.Equal("state directory parent belongs to another user: " + dir, check.Message);
        Assert.False(Directory.Exists(nowhere));
    }

    // ---- a ".." in a link whose parent is a link: the real directory, not the text (#32, review minor 2) ----

    // lp -> deep/parent, and parent/L -> ../y/z: through lp/L the system reaches deep/y/z, not the y beside lp that
    // the text names. The real y lets others write: refused, while the y the text names is clean.
    [Theory]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute)]
    [InlineData(UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DotDotLinkBelowALinkedParent_RealYWritableByOthers_IsRefusedAsForeignParent(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        (string link, string realZ, string textZ) = DotDotBelowALinkedParent(realY: OwnerOnly | extra, textY: OwnerOnly);
        string dir = Path.Combine(link, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.Equal("state directory parent is writable by others: " + dir, check.Message);
        Assert.False(Directory.Exists(Path.Combine(realZ, "state")));
        Assert.False(Directory.Exists(Path.Combine(textZ, "state")));
    }

    // The same way with a clean real y: ready, and the state directory is made in the real z, while the y the text
    // names lets everyone write (it is not on the way, so it is no refusal).
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DotDotLinkBelowALinkedParent_CleanRealY_IsReadyAndMadeInTheRealDirectory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        (string link, string realZ, string textZ) = DotDotBelowALinkedParent(realY: OwnerOnly, textY: AllBits);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.Combine(realZ, "state")));
        Assert.False(Directory.Exists(Path.Combine(textZ, "state")));
    }

    // The real y belongs to another user: the owner of the real directory is asked, not the one the text names.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_DotDotLinkBelowALinkedParent_ForeignRealY_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        (string link, string realZ, string _) = DotDotBelowALinkedParent(realY: OwnerOnly, textY: OwnerOnly);
        string realY = Path.GetDirectoryName(realZ)!;
        FakeOwner owner = new FakeOwner().Owning(realY, FakeOwner.Other);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, owner);

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.Contains(realY, owner.Asked, StringComparer.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(realZ, "state")));
    }

    // ---- the real path of a linked ancestor (#32) ----

    // The target of the link is ours and owner-only, but its parent lets the group or everyone write: the
    // lexical walk never sees that parent, the walk of the real path does.
    [Theory]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute)]
    [InlineData(UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)]
    [InlineData(UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetParentIsWritableByOthers_IsRefusedAsForeignParent(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string open = MakeDirectory("open", OwnerOnly | extra);
        string real = Path.Combine(open, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);
        string dir = Path.Combine(link, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.Equal("state directory parent is writable by others: " + dir, check.Message);
        Assert.False(Directory.Exists(Path.Combine(real, "state")));
    }

    // The same without the proof of the owner (the ancestors by their mode alone): still refused.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetParentIsWorldWritable_IsRefusedWithoutAnOwnerProofToo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string open = MakeDirectory("open", AllBits);
        string real = Path.Combine(open, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, owner: null);

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(real, "state")));
    }

    // A sticky world-writable parent of the target (the way /tmp is) is no refusal.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetParentIsStickyWorldWritable_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string sticky = MakeDirectory("sticky", AllBits | UnixFileMode.StickyBit);
        string real = Path.Combine(sticky, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
        Assert.True(Directory.Exists(Path.Combine(real, "state")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetParentIsForeignOwned_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string theirs = MakeDirectory("theirs", OwnerOnly);
        string real = Path.Combine(theirs, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);
        string dir = Path.Combine(link, "state");
        FakeOwner owner = new FakeOwner().Owning(theirs, FakeOwner.Other);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner);

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.Equal("state directory parent belongs to another user: " + dir, check.Message);
        Assert.Contains(theirs, owner.Asked, StringComparer.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(real, "state")));
    }

    // The owner of a parent of the target that cannot be read is no proof either.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetParentOwnerIsUnreadable_IsRefusedAsForeignParentOwner()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string unknown = MakeDirectory("unknown", OwnerOnly);
        string real = Path.Combine(unknown, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            Path.Combine(link, "state"),
            isPrivileged: false,
            new FakeOwner().Owning(unknown, owner: null));

        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
    }

    // The target is reached through a second link on its own way (linked -> hop/real, hop -> open/inner): the
    // real path is open/inner/real, and open lets everyone write. Every lexical name of the way is clean.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkedAncestorWhoseTargetLiesBehindAnotherLinkInAnOpenDirectory_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string open = MakeDirectory("open", AllBits);
        string inner = Path.Combine(open, "inner");
        _ = Directory.CreateDirectory(inner);
        File.SetUnixFileMode(inner, OwnerOnly);
        string real = Path.Combine(inner, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        string hop = Path.Combine(_root, "hop");
        _ = Directory.CreateSymbolicLink(hop, inner);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, Path.Combine(hop, "real"));

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, new FakeOwner());

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(real, "state")));
    }

    // The same through a relative link and a step up (linked -> ../<root>/hop/real): the real path is followed
    // the way the kernel follows it.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_RelativeLinkedAncestorBehindAnotherLinkInAnOpenDirectory_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string open = MakeDirectory("open", AllBits);
        string inner = Path.Combine(open, "inner");
        _ = Directory.CreateDirectory(inner);
        File.SetUnixFileMode(inner, OwnerOnly);
        string real = Path.Combine(inner, "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, OwnerOnly);
        _ = Directory.CreateSymbolicLink(Path.Combine(_root, "hop"), "open/inner");
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, Path.Combine("..", Path.GetFileName(_root), "hop", "real"));

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, new FakeOwner());

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(real, "state")));
    }

    // A clean target several directories deep, reached through a chain of two links: ready, and made at the target.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ChainedLinkedAncestorToACleanNestedDirectory_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string mine = MakeDirectory("mine", OwnerOnly);
        string real = Path.Combine(mine, "deep", "real");
        _ = Directory.CreateDirectory(real);
        File.SetUnixFileMode(Path.Combine(mine, "deep"), OwnerOnly);
        File.SetUnixFileMode(real, OwnerOnly);
        string first = Path.Combine(_root, "first");
        _ = Directory.CreateSymbolicLink(first, real);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, "first");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "lab"), isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.Combine(real, "lab")));
    }

    // The link at the end of a chain points nowhere: refused, and nothing is made where it points.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_AncestorLinkToADanglingLink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = Directory.CreateDirectory(_root);
        string nowhere = Path.Combine(_root, "nowhere");
        string dangling = Path.Combine(_root, "dangling");
        _ = Directory.CreateSymbolicLink(dangling, nowhere);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, dangling);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParentOwner, check.Refusal);
        Assert.False(Directory.Exists(nowhere));
    }

    // The target of the link goes away between the look at its owner and the look at its mode: a parent that is not
    // there is no proof (ParentIsSafe of a missing path is false), so the refusal is the one of the mode.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_LinkTargetThatGoesAwayDuringTheLook_IsRefusedAsForeignParent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = MakeDirectory("real", OwnerOnly);
        string link = Path.Combine(_root, "linked");
        _ = Directory.CreateSymbolicLink(link, real);
        FakeOwner owner = new FakeOwner().OnFirstAsk(real, () => Directory.Delete(real));

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(link, "state"), isPrivileged: false, owner);

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(real));
    }

    // ---- the old layout: UICHECK_STATE_DIR named the state directory of one site (#32) ----

    [Fact]
    public void Prepare_ALoginStateRightInTheRoot_IsTheOldLayoutLineAndNothingIsMade()
    {
        _ = Directory.CreateDirectory(_root);
        string old = Path.Combine(_root, "storage-state.json");
        File.WriteAllText(old, "{\"cookies\":[]}");
        string dir = Path.Combine(_root, "lab");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.OldLayout, check.Refusal);
        Assert.Equal(
            "UICHECK_STATE_DIR is now a root: move " + old + " into " + dir + Path.DirectorySeparatorChar,
            check.Message);
        Assert.Equal(3, (int)check.Code);
        Assert.DoesNotContain('\n', check.Message);
        Assert.False(Directory.Exists(dir));
        Assert.Equal("{\"cookies\":[]}", File.ReadAllText(old));
    }

    [Fact]
    public void OldStorageState_IsTheLoginStateInTheParentOfTheSiteDirectory()
    {
        string dir = Path.Combine(_root, "lab");

        Assert.Equal(Path.Combine(_root, "storage-state.json"), StateDirectoryCheck.OldStorageState(dir));
        _ = Assert.Throws<ArgumentNullException>(() => StateDirectoryCheck.OldStorageState(null!));
    }

    // The login state in the directory of the site itself is the new layout: no refusal.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ALoginStateInTheSiteDirectory_IsReady()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string dir = MakeDirectory("lab", OwnerOnly);
        File.WriteAllText(Path.Combine(dir, "storage-state.json"), "{}");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
    }

    // A directory of that name in the root is no login state: no refusal.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_ADirectoryNamedLikeTheLoginStateInTheRoot_IsNotTheOldLayout()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _ = MakeDirectory("storage-state.json", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(_root, "lab"), isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_MissingParents_AWritableAncestorIsRefusedAsForeignParent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string open = MakeDirectory("open-ancestor", AllBits);
        string dir = Path.Combine(open, "a", "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.Equal(StateDirectoryRefusal.ForeignParent, check.Refusal);
        Assert.False(Directory.Exists(Path.Combine(open, "a")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_GitDirectoryInAnAncestor_IsRefusedWithUsageCode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string repo = MakeDirectory("repo", OwnerOnly);
        _ = Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string dir = Path.Combine(repo, "deep", "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

        Assert.False(check.IsReady);
        Assert.Equal(StateDirectoryRefusal.InsideGitWorkTree, check.Refusal);
        Assert.Equal("state directory is inside a git work tree: " + dir, check.Message);
        Assert.Equal(2, (int)check.Code);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_GitFileInAnAncestor_IsRefusedWithUsageCode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string worktree = MakeDirectory("worktree", OwnerOnly);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: /elsewhere");
        string dir = Path.Combine(worktree, "state");

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner: null);

        Assert.Equal(StateDirectoryRefusal.InsideGitWorkTree, check.Refusal);
        Assert.Equal("state directory is inside a git work tree: " + dir, check.Message);
        Assert.Equal(2, (int)check.Code);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_GitWorkTree_IsReportedBeforeRootAndSymlink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string repo = MakeDirectory("repo", OwnerOnly);
        _ = Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string target = MakeDirectory("target", OwnerOnly);
        string link = Path.Combine(repo, "link");
        _ = Directory.CreateSymbolicLink(link, target);

        Assert.Equal(
            StateDirectoryRefusal.InsideGitWorkTree,
            StateDirectoryGuard.Prepare(link, isPrivileged: true, new FakeOwner()).Refusal);
        Assert.Equal(
            StateDirectoryRefusal.InsideGitWorkTree,
            StateDirectoryGuard.Prepare(link, isPrivileged: false, new FakeOwner()).Refusal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_StateDirectoryBesideTheGitEntryOfAnotherTree_IsNotRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string repo = MakeDirectory("repo", OwnerOnly);
        _ = Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string other = MakeDirectory("other", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(Path.Combine(other, "state"), isPrivileged: false, new FakeOwner());

        Assert.True(check.IsReady);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Prepare_OwnerProofThrows_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        string dir = MakeDirectory("broken", OwnerOnly);

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            dir,
            isPrivileged: false,
            new FakeOwner().Throwing(dir, new IOException("the proof failed")));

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
        FakeOwner owner = new();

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, new FakeOwner());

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
        FakeOwner owner = new FakeOwner().Owning(open, FakeOwner.Other);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: true, owner: null);

        Assert.Equal(StateDirectoryRefusal.Privileged, check.Refusal);
        Assert.Equal("refusing to run as root or elevated: " + dir, check.Message);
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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir, isPrivileged: false, owner: null);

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link, isPrivileged: false, owner: null);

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
            StateDirectoryGuard.Prepare(link, isPrivileged: false, owner: null),
            StateDirectoryGuard.Prepare(open, isPrivileged: false, owner: null),
            StateDirectoryGuard.Prepare(good, isPrivileged: true, owner: null),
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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(link + suffix, isPrivileged: false, new FakeOwner());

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

        StateDirectoryCheck check = StateDirectoryGuard.Prepare(dir + "/", isPrivileged: false, new FakeOwner());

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
            new FakeOwner().Throwing(dir, new InvalidOperationException("not an IO failure")));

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

    // The owner of every path is the current user, unless the test says otherwise per path.
    private sealed class FakeOwner : IStateDirectoryOwner
    {
        public const uint Me = 1000;
        public const uint Other = 2000;

        private readonly Dictionary<string, uint?> _owners = [with(StringComparer.Ordinal)];
        private readonly Dictionary<string, Exception> _failures = [with(StringComparer.Ordinal)];

        private readonly Dictionary<string, Action> _hooks = [with(StringComparer.Ordinal)];

        public uint CurrentUser => Me;

        public string? LastPath { get; private set; }

        public List<string> Asked { get; } = [];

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

        public FakeOwner OnFirstAsk(string path, Action action)
        {
            _hooks[path] = action;
            return this;
        }

        public uint? OwnerOf(string path)
        {
            LastPath = path;
            Asked.Add(path);
            if (_hooks.Remove(path, out Action? hook))
            {
                hook();
            }

            if (_failures.TryGetValue(path, out Exception? failure))
            {
                throw failure;
            }

            return _owners.TryGetValue(path, out uint? owner) ? owner : Me;
        }
    }

    // The way of a ".." below a linked parent: lp -> <root>/deep/parent, parent/L -> ../y/z. The real z is
    // <root>/deep/y/z; the z the text of L names from lp is <root>/y/z. Each directory gets its mode; the path the
    // guard is given goes through lp/L.
    [UnsupportedOSPlatform("windows")]
    private (string Link, string RealZ, string TextZ) DotDotBelowALinkedParent(UnixFileMode realY, UnixFileMode textY)
    {
        string deep = MakeDirectory("deep", OwnerOnly);
        string parent = MakeOwnerOnly(Path.Combine(deep, "parent"));
        string realZ = MakeOwnerOnly(Path.Combine(MakeOwnerOnly(Path.Combine(deep, "y")), "z"));
        File.SetUnixFileMode(Path.Combine(deep, "y"), realY);
        string textZ = MakeOwnerOnly(Path.Combine(MakeDirectory("y", OwnerOnly), "z"));
        File.SetUnixFileMode(Path.Combine(_root, "y"), textY);
        _ = Directory.CreateSymbolicLink(Path.Combine(parent, "L"), Path.Combine("..", "y", "z"));
        string lp = Path.Combine(_root, "lp");
        _ = Directory.CreateSymbolicLink(lp, parent);
        return (Path.Combine(lp, "L"), realZ, textZ);
    }

    [UnsupportedOSPlatform("windows")]
    private static string MakeOwnerOnly(string path)
    {
        _ = Directory.CreateDirectory(path);
        File.SetUnixFileMode(path, OwnerOnly);
        return path;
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
