using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Browser.Tests;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A short state directory for a test: a Unix socket path is limited to 107 bytes, so the
// directory sits in a folder of the short root of the labs (LabRoot) claimed for this test process. Mode 0700 when
// made; the folder is deleted on dispose.
internal sealed class TempState : IDisposable
{
    private static readonly TimeSpan _staleAfter = TimeSpan.FromDays(1);

    // Dirs a test process killed before dispose left behind: swept once per test process.
    private static readonly Lazy<bool> _swept = new(
        () =>
        {
            _ = SweepStale(LabRoot.Path, DateTime.UtcNow);
            return true;
        },
        LazyThreadSafetyMode.ExecutionAndPublication);

    public TempState()
    {
        _ = _swept.Value;
        Path = System.IO.Path.Combine(LabRoot.Claim(), "s");
        Paths = new HostPaths(Path, "default");
        _ = LabRoot.Fitting(Paths.SocketPath);
    }

    public string Path { get; }

    public HostPaths Paths { get; }

    // Makes the directory ahead of the host, owner-only.
    public void Create()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(Path);
            return;
        }

        CreateOwnerOnly();
    }

    public void Dispose() => LabRoot.Release(System.IO.Path.GetDirectoryName(Path)!);

    // Deletes the uct-* directories of the root that are older than a day, not links, owned by the current user, and
    // whose host.pid (when there is one) names no live process. Younger ones may belong to a test run elsewhere.
    // Returns the number deleted. A directory that cannot be read or deleted is skipped.
    internal static int SweepStale(string root, DateTime nowUtc)
    {
        int deleted = 0;
        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateDirectories(root, "uct-*").ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        foreach (string candidate in candidates)
        {
            try
            {
                DirectoryInfo info = new(candidate);
                if (info.LinkTarget is not null
                    || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || nowUtc - info.LastWriteTimeUtc < _staleAfter
                    || !OwnedByCurrentUser(candidate)
                    || PidAlive(System.IO.Path.Combine(candidate, "host.pid")))
                {
                    continue;
                }

                Directory.Delete(candidate, recursive: true);
                deleted++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Left for the next sweep.
            }
        }

        return deleted;
    }

    // Unix: the owner by stat (no link followed) against the user of id; a failed read is no proof, so no delete.
    private static bool OwnedByCurrentUser(string path)
    {
        return OperatingSystem.IsWindows()
            || (Output("stat", "-c", "%u", "--", path) is { } owner && owner == Output("id", "-u"));
    }

    private static string? Output(string tool, params string[] arguments)
    {
        ProcessStartInfo start = new(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using Process? process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            string text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode is 0 ? text : null;
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    // A host.pid that names a live process (or that cannot be read as one: the directory stays then).
    private static bool PidAlive(string file)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(file).Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
        {
            return false;
        }

        try
        {
            using Process process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [UnsupportedOSPlatform("windows")]
    private void CreateOwnerOnly() =>
        _ = Directory.CreateDirectory(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
}
