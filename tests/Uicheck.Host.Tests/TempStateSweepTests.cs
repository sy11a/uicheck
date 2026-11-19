using System.Diagnostics;
using Xunit;

namespace Uicheck.Host.Tests;

// The sweep of stale uct-* directories (#177): only a directory older than a day with no live host.pid goes.
public sealed class TempStateSweepTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("uicheck-sweep-").FullName;

    [Fact]
    public void SweepStale_DeletesOnlyTheOldDirectoryWithADeadPid()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "the owner check is read with stat");
        string stale = Make("uct-aaaa0001", DateTime.UtcNow.AddDays(-3), pid: DeadPid());
        string staleNoPid = Make("uct-aaaa0002", DateTime.UtcNow.AddDays(-3), pid: null);
        string young = Make("uct-aaaa0003", DateTime.UtcNow.AddHours(-2), pid: DeadPid());
        string live = Make("uct-aaaa0004", DateTime.UtcNow.AddDays(-3), pid: Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string other = Make("other-aaaa0005", DateTime.UtcNow.AddDays(-3), pid: DeadPid());
        string target = Make("target", DateTime.UtcNow, pid: null);
        string link = Path.Combine(_root, "uct-aaaa0006");
        _ = Directory.CreateSymbolicLink(link, target);
        Directory.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddDays(-3));

        int deleted = TempState.SweepStale(_root, DateTime.UtcNow);

        Assert.Equal(2, deleted);
        Assert.False(Directory.Exists(stale));
        Assert.False(Directory.Exists(staleNoPid));
        Assert.True(Directory.Exists(young));
        Assert.True(Directory.Exists(live));
        Assert.True(Directory.Exists(other));
        Assert.True(Directory.Exists(target));
        Assert.True(Directory.Exists(link));
    }

    public void Dispose()
    {
        foreach (string entry in Directory.GetFileSystemEntries(_root))
        {
            if (new DirectoryInfo(entry).LinkTarget is not null)
            {
                File.Delete(entry);
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    private static string DeadPid()
    {
        // A process that ran and is gone: its number is dead now.
        using Process process = Process.Start(new ProcessStartInfo("true") { UseShellExecute = false })!;
        process.WaitForExit();
        return process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private string Make(string name, DateTime lastWriteUtc, string? pid)
    {
        string path = Path.Combine(_root, name);
        _ = Directory.CreateDirectory(path);
        if (pid is not null)
        {
            File.WriteAllText(Path.Combine(path, "host.pid"), pid);
        }

        Directory.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }
}
