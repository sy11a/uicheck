using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Uicheck.Browser.Tests;

// The short root the labs make their state under. A Unix socket path is limited to 107 bytes and the socket of a host
// lies in its state directory, so the state directory of a lab sits a few short names below a short root. The product
// also puts the package folder and the run directories of a site (the copy, its build, the Playwright driver the
// build copies) into that state directory, so a lab cannot keep the bulky part apart from the socket: the whole root
// moves instead. UICHECK_TEST_SHORT_ROOT names it (a whole path, short enough for the socket); unset, it is /tmp on
// Unix and the temp path on Windows (where the pipe name is a hash and the length does not matter).
//
// Each folder a lab takes, "uct-<hex>" (owner-only on Unix), holds the file "owner", put there whole right after the
// folder is made, that names the test process (on Linux: its id, its start time, the boot it started in and its
// namespace of process ids, from /proc); the state of the lab goes below the folder. Once per test process, the
// folders whose process is gone are swept. A folder is swept only when the process its owner file names is provably
// gone (see OwnerGone), so a folder of a test process that runs next to this one is never touched. A folder without
// an owner file (one being made, or of another kind), with one that proves nothing, or a link, is left alone; off
// Linux nothing is swept. No file of the lab lies at the top of the root, where other tests compare the files of the
// temp directory before and after.
internal static class LabRoot
{
    // The variable that moves the short root.
    public const string Variable = "UICHECK_TEST_SHORT_ROOT";

    // The file in a folder that names its test process.
    private const string OwnerName = "owner";

    // The number of bytes the path of a Unix socket may have: the size of sun_path.
    private const int MaxSocketPathBytes = 107;

    // The prefix of every folder a lab takes.
    private const string Prefix = "uct-";

    // The folders of dead test processes are swept once per test process.
    private static readonly Lazy<string> _root = new(
        () =>
        {
            string root = Resolve(Environment.GetEnvironmentVariable(Variable));
            _ = Directory.CreateDirectory(root);
            _ = SweepDead(root);
            return root;
        },
        LazyThreadSafetyMode.ExecutionAndPublication);

    // The short root, the sweep of dead folders done.
    public static string Path => _root.Value;

    // A new folder below the short root, owner-only on Unix, claimed for this process.
    public static string Claim()
    {
        string folder = System.IO.Path.Combine(Path, Prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4)));
        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(folder);
        }
        else
        {
            _ = Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // Written whole under another name, then renamed: a sweep never reads half a line.
        string owner = System.IO.Path.Combine(folder, OwnerName);
        File.WriteAllText(owner + ".new", OwnerLine(Environment.ProcessId) ?? string.Empty, Encoding.ASCII);
        File.Move(owner + ".new", owner);
        return folder;
    }

    // Deletes a claimed folder. A folder that stays is not a failure of the test: the sweep of a later test process
    // takes it once this one is gone.
    public static void Release(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left for the sweep.
        }
    }

    // The socket of a lab fits the 107 bytes of a Unix socket path, or the lab says which root is too long.
    public static string Fitting(string socketPath)
    {
        return OperatingSystem.IsWindows() || Encoding.UTF8.GetByteCount(socketPath) <= MaxSocketPathBytes
            ? socketPath
            : throw new InvalidOperationException(
                "the short root of the labs is too long for a host socket (" + Variable + "): " + socketPath);
    }

    // The short root of the value of the variable: the default when unset; a relative path is refused.
    internal static string Resolve(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return OperatingSystem.IsWindows() ? System.IO.Path.GetTempPath() : "/tmp";
        }

        return System.IO.Path.IsPathFullyQualified(configured)
            ? configured
            : throw new InvalidOperationException(Variable + " must be a whole path: " + configured);
    }

    // Deletes the folders of the root whose test process is provably gone; returns the number deleted. A folder
    // without a readable owner file, a link, or a delete that fails is left alone.
    internal static int SweepDead(string root)
    {
        List<string> folders;
        try
        {
            folders = [.. Directory.EnumerateDirectories(root, Prefix + "*")];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        int swept = 0;
        foreach (string folder in folders)
        {
            try
            {
                string owner = System.IO.Path.Combine(folder, OwnerName);
                if (new DirectoryInfo(folder).LinkTarget is not null
                    || !File.Exists(owner)
                    || new FileInfo(owner).LinkTarget is not null
                    || !OwnerGone(File.ReadAllText(owner, Encoding.ASCII)))
                {
                    continue;
                }

                Directory.Delete(folder, recursive: true);
                swept++;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Left for the next sweep.
            }
        }

        return swept;
    }

    // Tells whether the process a claim names is provably gone. Only Linux proves it (elsewhere a folder stays): a claim
    // of another boot names a process that is gone; a claim of this boot and of the namespace of process ids of this
    // process names a process that is gone when no process has its id or the process with its id started at another
    // time. A claim of another namespace (a container that shares the root) proves nothing: its processes are not
    // seen from here. A claim that is not "<id> <start> <boot> <namespace>" proves nothing.
    internal static bool OwnerGone(string claim)
    {
        string[] parts = claim.Trim().Split(' ');
        if (!OperatingSystem.IsLinux()
            || parts.Length is not 4
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int pid)
            || pid <= 0
            || Boot() is not { } boot
            || Namespace() is not { } space)
        {
            return false;
        }

        if (!string.Equals(parts[2], boot, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.Equals(parts[3], space, StringComparison.Ordinal))
        {
            return false;
        }

        if (!Directory.Exists("/proc/" + parts[0]))
        {
            return true;
        }

        return OwnerLine(pid) is { } now && !string.Equals(now, claim.Trim(), StringComparison.Ordinal);
    }

    // The line of a claim for a process: "<id> <start> <boot> <namespace>" on Linux: the start in clock ticks since
    // boot (field 22 of /proc/<id>/stat, read after the name in brackets, which may hold spaces), the id of the boot (a
    // root that outlives a reboot may see the id again) and the namespace of process ids of this process; "<id>"
    // elsewhere. Null on Linux when one of them cannot be read.
    private static string? OwnerLine(int pid)
    {
        string id = pid.ToString(CultureInfo.InvariantCulture);
        if (!OperatingSystem.IsLinux())
        {
            return id;
        }

        string stat;
        try
        {
            stat = File.ReadAllText("/proc/" + id + "/stat", Encoding.ASCII);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        // After ") " come the fields from the third on: the start time is the 22nd field, so the 20th of these.
        int close = stat.LastIndexOf(')');
        string[] fields = close < 0 ? [] : stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length < 20 || Boot() is not { } boot || Namespace() is not { } space
            ? null
            : id + " " + fields[19] + " " + boot + " " + space;
    }

    // The id of this boot; null when it cannot be read.
    private static string? Boot()
    {
        try
        {
            string boot = File.ReadAllText("/proc/sys/kernel/random/boot_id", Encoding.ASCII).Trim();
            return boot.Length is 0 || boot.Contains(' ', StringComparison.Ordinal) ? null : boot;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The namespace of process ids of this process ("pid:[<inode>]"); null when it cannot be read.
    private static string? Namespace()
    {
        try
        {
            string? space = new FileInfo("/proc/self/ns/pid").LinkTarget;
            return string.IsNullOrEmpty(space) || space.Contains(' ', StringComparison.Ordinal) ? null : space;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
