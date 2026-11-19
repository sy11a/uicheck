using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A short state directory for a test: a Unix socket path is limited to 107 bytes, so the
// directory sits directly under /tmp on Unix. Mode 0700; deleted on dispose.
internal sealed class TempState : IDisposable
{
    private static readonly TimeSpan _staleAfter = TimeSpan.FromDays(1);

    // Dirs a test process killed before dispose left behind (#177): swept once per test process.
    private static readonly Lazy<bool> _swept = new(
        () =>
        {
            _ = SweepStale(OperatingSystem.IsWindows() ? System.IO.Path.GetTempPath() : "/tmp", DateTime.UtcNow);
            return true;
        },
        LazyThreadSafetyMode.ExecutionAndPublication);

    public TempState()
    {
        _ = _swept.Value;
        string name = "uct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        Path = OperatingSystem.IsWindows()
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), name)
            : System.IO.Path.Combine("/tmp", name);
        Paths = new HostPaths(Path, "default");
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

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // A test directory that stays is not a failure of the test.
        }
    }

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
