using System.Runtime.Versioning;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The file with the state of the login: a secret of the user alone (decision 0002 B4).
public sealed class StorageStateTests : IDisposable
{
    private const UnixFileMode OwnerReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_MakesTheFileOwnerOnlyAndLeavesNoTempFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = Paths();

        bool saved = StorageState.Save(paths, "{\"cookies\":[]}");

        Assert.True(saved);
        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(paths.StorageStatePath));
        Assert.Equal("{\"cookies\":[]}", File.ReadAllText(paths.StorageStatePath));
        Assert.Equal([paths.StorageStatePath], Directory.GetFileSystemEntries(paths.StateDirectory));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_Overwrite_KeepsTheModeAndReplacesTheContent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = Paths();

        Assert.True(StorageState.Save(paths, "first"));
        Assert.True(StorageState.Save(paths, "second"));

        Assert.Equal("second", File.ReadAllText(paths.StorageStatePath));
        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(paths.StorageStatePath));
        Assert.Equal([paths.StorageStatePath], Directory.GetFileSystemEntries(paths.StateDirectory));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_OverAFileWithGroupAndOtherBits_ReplacesItWithAnOwnerOnlyFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = Paths();
        File.WriteAllText(paths.StorageStatePath, "old");
        File.SetUnixFileMode(paths.StorageStatePath, OwnerReadWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Assert.True(StorageState.Save(paths, "new"));

        Assert.Equal("new", File.ReadAllText(paths.StorageStatePath));
        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(paths.StorageStatePath));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_IntoAMissingDirectory_ReturnsFalseAndLeavesNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = new(Path.Combine(_temp.Path, "nowhere"), "lab");

        Assert.False(StorageState.Save(paths, "x"));
        Assert.False(Directory.Exists(paths.StateDirectory));
    }

    // Two sites below one root of the state (#32): each login is saved in the directory of its site, owner-only, with
    // no temporary file left beside either, and nothing in the root itself.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_TwoSitesBelowOneRoot_EachFileIsOwnerOnlyInItsOwnDirectoryWithNoTempFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string root = Path.Combine(_temp.Path, "root");
        HostPaths lab = new(Directory.CreateDirectory(Path.Combine(root, "lab")).FullName, "lab");
        HostPaths alt = new(Directory.CreateDirectory(Path.Combine(root, "alt")).FullName, "alt");

        Assert.True(StorageState.Save(lab, "{\"cookies\":[\"lab\"]}"));
        Assert.True(StorageState.Save(alt, "{\"cookies\":[\"alt\"]}"));

        Assert.Equal("{\"cookies\":[\"lab\"]}", File.ReadAllText(lab.StorageStatePath));
        Assert.Equal("{\"cookies\":[\"alt\"]}", File.ReadAllText(alt.StorageStatePath));
        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(lab.StorageStatePath));
        Assert.Equal(OwnerReadWrite, File.GetUnixFileMode(alt.StorageStatePath));
        Assert.Equal([lab.StorageStatePath], Directory.GetFileSystemEntries(lab.StateDirectory));
        Assert.Equal([alt.StorageStatePath], Directory.GetFileSystemEntries(alt.StateDirectory));
        string[] entries = [.. Directory.GetFileSystemEntries(root).Order(StringComparer.Ordinal)];
        Assert.Equal([alt.StateDirectory, lab.StateDirectory], entries);
    }

    // A directory the file cannot be made in: false, and no temporary file is left.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_IntoAReadOnlyDirectory_ReturnsFalseAndLeavesNoTempFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        Assert.SkipWhen(Environment.UserName is "root", "root writes into a read-only directory");
        HostPaths paths = Paths();
        File.SetUnixFileMode(paths.StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.False(StorageState.Save(paths, "{\"cookies\":[]}"));
        }
        finally
        {
            File.SetUnixFileMode(paths.StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Empty(Directory.GetFileSystemEntries(paths.StateDirectory));
    }

    // The sync of the directory after the rename fails (the directory cannot be opened for reading, mode 0300): the
    // state may not survive a crash, so Save says false; no temporary file is left.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Save_WhenTheDirectoryCannotBeSynced_ReturnsFalseAndLeavesNoTempFile()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the directory is synced on Linux only");
        Assert.SkipWhen(Environment.UserName is "root", "root opens a directory without the read bit");
        HostPaths paths = Paths();
        File.SetUnixFileMode(paths.StateDirectory, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        bool saved;
        try
        {
            saved = StorageState.Save(paths, "{\"cookies\":[]}");
        }
        finally
        {
            File.SetUnixFileMode(paths.StateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.False(saved);
        Assert.DoesNotContain(
            Directory.GetFileSystemEntries(paths.StateDirectory),
            entry => Path.GetFileName(entry).Contains(".new-", StringComparison.Ordinal));
    }

    [Fact]
    public void TryOpenForUse_NoFile_IsNone()
    {
        StorageStateUse use = StorageState.TryOpenForUse(Paths());

        Assert.Equal(StorageStateStatus.None, use.Status);
        Assert.Null(use.Json);
        Assert.Null(use.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TryOpenForUse_OwnerOnlyFile_IsReadyWithTheJson()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = Paths();
        Assert.True(StorageState.Save(paths, "{\"cookies\":[1]}"));

        StorageStateUse use = StorageState.TryOpenForUse(paths);

        Assert.Equal(StorageStateStatus.Ready, use.Status);
        Assert.Equal("{\"cookies\":[1]}", use.Json);
        Assert.Null(use.Message);
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.OtherWrite)]
    [InlineData(UnixFileMode.OtherExecute)]
    [UnsupportedOSPlatform("windows")]
    public void TryOpenForUse_GroupOrOtherBit_IsRefusedAndTheContentIsNotRead(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        HostPaths paths = Paths();
        File.WriteAllText(paths.StorageStatePath, "secret-cookie");
        File.SetUnixFileMode(paths.StorageStatePath, OwnerReadWrite | extra);

        StorageStateUse use = StorageState.TryOpenForUse(paths);

        Assert.Equal(StorageStateStatus.Refused, use.Status);
        Assert.Null(use.Json);
        Assert.Equal("storage state is not owner-only: " + paths.StorageStatePath, use.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TryOpenForUse_Symlink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        HostPaths paths = Paths();
        string target = Path.Combine(_temp.Path, "elsewhere.json");
        File.WriteAllText(target, "secret-cookie");
        File.SetUnixFileMode(target, OwnerReadWrite);
        _ = File.CreateSymbolicLink(paths.StorageStatePath, target);

        StorageStateUse use = StorageState.TryOpenForUse(paths);

        Assert.Equal(StorageStateStatus.Refused, use.Status);
        Assert.Null(use.Json);
        Assert.Equal("storage state is not owner-only: " + paths.StorageStatePath, use.Message);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void TryOpenForUse_DanglingSymlink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        HostPaths paths = Paths();
        _ = File.CreateSymbolicLink(paths.StorageStatePath, Path.Combine(_temp.Path, "nowhere.json"));

        Assert.Equal(StorageStateStatus.Refused, StorageState.TryOpenForUse(paths).Status);
    }

    // The paths of a site whose state directory exists.
    private HostPaths Paths()
    {
        string state = Path.Combine(_temp.Path, "state");
        _ = Directory.CreateDirectory(state);
        return new HostPaths(state, "lab");
    }
}
