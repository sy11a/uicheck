using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;

namespace Uicheck.Host.Tests;

// The processes of this user that belong to a run directory: its path in their command line or their environment
// (a descendant of the run inherits UICHECK_TRACE_DIR and TMPDIR, which hold it). The environment of a process of
// another user cannot be read, and such a process is never taken. The scan only reads /proc.
[SupportedOSPlatform("linux")]
internal static class RunProcessScan
{
    // Each process of the run: its id and the start of its command line.
    public static List<string> Of(string run)
    {
        List<string> found = [];
        foreach (string directory in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
                || pid == Environment.ProcessId)
            {
                continue;
            }

            string? environ = Read(Path.Combine(directory, "environ"));
            string? command = Read(Path.Combine(directory, "cmdline"));
            if (environ is null || command is null)
            {
                continue;
            }

            if (command.Contains(run, StringComparison.Ordinal) || environ.Contains(run, StringComparison.Ordinal))
            {
                string shown = command.Replace('\0', ' ');
                found.Add(pid.ToString(CultureInfo.InvariantCulture) + " " + (shown.Length > 300 ? shown[..300] : shown));
            }
        }

        return found;
    }

    // The processes a failed assert found are not left behind by the test.
    public static void Kill(IEnumerable<string> survivors)
    {
        foreach (string survivor in survivors)
        {
            try
            {
                using Process process = Process.GetProcessById(int.Parse(survivor.Split(' ')[0], CultureInfo.InvariantCulture));
                process.Kill();
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It ended on its own.
            }
        }
    }

    private static string? Read(string path)
    {
        try
        {
            return Encoding.UTF8.GetString(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
