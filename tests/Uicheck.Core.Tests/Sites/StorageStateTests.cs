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
