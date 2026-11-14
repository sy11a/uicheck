using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The proof that the root of a whole path on Windows is the root of a local volume (the relaxed root rule):
// the answers of Windows are given as plain values, so the decision runs on every system.
public sealed class ParkDirGuardVolumeRootTests
{
    private const uint Unknown = 0;
    private const uint NoRoot = 1;
    private const uint Removable = 2;
    private const uint Fixed = 3;
    private const uint Remote = 4;
    private const uint CdRom = 5;
    private const uint RamDisk = 6;

    private const string Disk = @"\Device\HarddiskVolume3";
    private const string Volume = @"\\?\Volume{3f2504e0-4f89-11d3-9a0c-0305e82c3301}\";

    [Theory]
    [InlineData(@"C:\", @"C:\", Fixed, Disk)]
    [InlineData(@"E:\", @"E:\", Removable, @"\Device\HarddiskVolume7")]
    [InlineData(@"C:\", @"C:\", Fixed, @"\Device\HarddiskVolume3\")]
    [InlineData(@"c:\", @"C:\", Fixed, Disk)]
    [InlineData(@"C:\", @"c:\", Fixed, Disk)]
    [InlineData(@"\\?\C:\", @"\\?\C:\", Fixed, Disk)]
    [InlineData(@"\\.\C:\", @"\\.\C:\", Fixed, Disk)]
    [InlineData(Volume, Volume, Fixed, null)]
    [InlineData(Volume, Volume, Removable, null)]
    public void IsConfirmedVolumeRoot_ALocalVolumeRoot_IsConfirmed(
        string root, string volumePath, uint driveType, string? dosDevice) =>
        Assert.True(ParkDirGuard.IsConfirmedVolumeRoot(root, volumePath, driveType, dosDevice));

    [Theory]
    [InlineData(@"Z:\", @"Z:\", Fixed, @"\??\C:\some\folder")]
    [InlineData(@"Z:\", @"Z:\", Remote, @"\Device\LanmanRedirector\;Z:0000000000012345\server\share")]
    [InlineData(@"C:\", @"C:\", CdRom, @"\Device\CdRom0")]
    [InlineData(@"C:\", @"C:\", RamDisk, @"\Device\Ramdisk")]
    [InlineData(@"C:\", @"C:\", Unknown, Disk)]
    [InlineData(@"C:\", @"C:\", NoRoot, Disk)]
    [InlineData(@"C:\", @"C:\x\", Fixed, Disk)]
    [InlineData(@"C:\x\", @"C:\x\", Fixed, Disk)]
    [InlineData(@"C:\", null, Fixed, Disk)]
    [InlineData(@"C:\", @"C:\", Fixed, null)]
    [InlineData(@"C:\", @"C:\", Fixed, @"\??\Device\HarddiskVolume3")]
    [InlineData(@"Z:\", @"Z:\", Fixed, @"\Device\HarddiskVolume3\some\folder")]
    [InlineData("C:", "C:", Fixed, Disk)]
    [InlineData(Volume, Volume, Remote, null)]
    [InlineData(Volume, Volume, CdRom, null)]
    [InlineData(Volume, null, Fixed, null)]
    [InlineData(Volume, @"C:\", Fixed, Disk)]
    [InlineData(@"\\?\Volume{3f2504e0-4f89-11d3-9a0c-0305e82c3301}",
        @"\\?\Volume{3f2504e0-4f89-11d3-9a0c-0305e82c3301}", Fixed, null)]
    [InlineData(@"\\server\share\", @"\\server\share\", Fixed, null)]
    [InlineData(@"\\?\UNC\server\share\", @"\\?\UNC\server\share\", Fixed, null)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\", @"\\?\GLOBALROOT\Device\HarddiskVolume3\", Fixed, null)]
    public void IsConfirmedVolumeRoot_NoProofOfALocalVolumeRoot_IsNotConfirmed(
        string root, string? volumePath, uint driveType, string? dosDevice) =>
        Assert.False(ParkDirGuard.IsConfirmedVolumeRoot(root, volumePath, driveType, dosDevice));
}
