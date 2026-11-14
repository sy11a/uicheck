using System.Globalization;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// The directories of the runs of a site: <c>&lt;state&gt;/runs/&lt;yyyyMMddTHHmmssZ&gt;-&lt;n&gt;/</c>,
/// each with its <c>traces/</c>, for the user alone on Unix. A trace holds the cookies of the
/// login, so a run directory lives in the state directory and is kept like it. The sweep keeps
/// the newest runs and deletes only what it made: a name of the pattern, a directory and no
/// link, directly in <c>runs/</c>.
/// </summary>
public static class RunDirectory
{
    /// <summary>
    /// The number of run directories the sweep keeps.
    /// </summary>
    public const int Keep = 5;

    /// <summary>
    /// The most bytes the kept run directories may hold together.
    /// </summary>
    public const long MaxBytes = 500L * 1024 * 1024;

    // The directory of the runs in the state directory, and of the traces in a run.
    private const string RunsName = "runs";
    private const string TracesName = "traces";

    // The suffix of the method of a parked test and the extension of its trace.
    private const string MethodSuffix = "Async";
    private const string TraceExtension = ".zip";
    // The live trace of a run: Playwright writes it while a test runs (the network with its
    // cookies), so it never outlives the run.
    private const string LiveName = "live";

    // The time part of the name of a run directory, and the most runs that start in one second.
    private const string TimeFormat = "yyyyMMdd'T'HHmmss'Z'";
    private const int TimeLength = 16;
    private const int MaxSuffix = 9999;

    // The mode of a directory that belongs to the user alone.
    private const UnixFileMode OwnerOnly =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// The directory of the runs of a site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <returns>The path of <c>runs/</c>.</returns>
    public static string RunsDirectory(string stateDirectory)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        return Path.Combine(stateDirectory, RunsName);
    }

    /// <summary>
    /// The directory of the traces of a run.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The path of <c>traces/</c> in it.</returns>
    public static string TracesDirectory(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        return Path.Combine(runDirectory, TracesName);
    }

    /// <summary>
    /// The file name of the trace of a failed parked test, <c>&lt;Class&gt;.&lt;Class&gt;Async.zip</c>:
    /// the name the answer of the run looks for. The class is a name an answer may show,
    /// <c>^[A-Za-z][A-Za-z0-9_]{0,63}$</c>, and the method is <c>&lt;Class&gt;Async</c>.
    /// </summary>
    /// <param name="className">The simple name of the class of the test.</param>
    /// <param name="methodName">The name of the method of the test.</param>
    /// <returns>The file name; null when either name does not fit.</returns>
    public static string? TraceFileName(string? className, string? methodName)
    {
        if (className is null || !RunName.IsClassName(className) ||
            !string.Equals(methodName, className + MethodSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        return className + "." + methodName + TraceExtension;
    }

    /// <summary>
    /// Tells whether the directory lies below the state directory of the site, not the state
    /// directory itself: both are taken whole and compared the way the guard of the park
    /// compares them. The look is textual; the caller refuses a link on the way first.
    /// </summary>
    /// <param name="directory">The directory, a whole path.</param>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <returns>True when the directory lies below the state directory.</returns>
    public static bool IsBelowState(string directory, string stateDirectory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(stateDirectory);

        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string state = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stateDirectory));
        return ParkDirGuard.IsInside(full, state) && !ParkDirGuard.IsInside(state, full);
    }

    /// <summary>
    /// The directory of the live trace of a run.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The path of <c>live/</c> in it.</returns>
    public static string LiveDirectory(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        return Path.Combine(runDirectory, LiveName);
    }

    /// <summary>
    /// The folders of a run directory that never outlive the run: the copy, the temporary
    /// folder, the live trace and the private home of the child. Only the test results, the
    /// log and <c>traces/</c> stay.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The paths of <c>build/</c>, <c>tmp/</c>, <c>live/</c> and <c>home/</c> in it.</returns>
    public static IReadOnlyList<string> TransientDirectories(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        return
        [
            Path.Combine(runDirectory, RunExecution.CopyName),
            RunEnvironment.TempDirectory(runDirectory),
            LiveDirectory(runDirectory),
            RunEnvironment.HomeDirectory(runDirectory),
        ];
    }

    /// <summary>
    /// The folders the test platform leaves in a run directory: the hang limit of a run
    /// (<c>--blame-hang-timeout</c>) turns on the blame data collector, and the test platform
    /// makes the attachment folder of its session in the results directory (the run directory),
    /// named by the GUID of the session. No dump is taken and nothing reads them, so they never
    /// outlive the run either. Only a directory directly in the run directory, no link, whose
    /// name is a GUID (<c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c>) counts.
    /// </summary>
    /// <param name="runDirectory">The run directory.</param>
    /// <returns>The paths of those folders; empty when there are none or the run directory cannot be listed.</returns>
    public static IReadOnlyList<string> CollectorDirectories(string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(runDirectory);
        List<string> found = [];
        try
        {
            if (ParkFile.IsLink(runDirectory) || !Directory.Exists(runDirectory))
            {
                return found;
            }

            foreach (string entry in Directory.EnumerateDirectories(runDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(entry);
                if (Guid.TryParseExact(name, "D", out _) && !ParkFile.IsLink(entry))
                {
                    found.Add(Path.Combine(runDirectory, name));
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The run directory cannot be listed: nothing is named.
            return [];
        }

        return found;
    }

    /// <summary>
    /// Tells whether the name is the name of a run directory: <c>yyyyMMddTHHmmssZ-&lt;n&gt;</c>,
    /// n from 1 to 9999 without a leading zero.
    /// </summary>
    /// <param name="name">The name of an entry of <c>runs/</c>.</param>
    /// <returns>True when the name is the name of a run directory.</returns>
    public static bool IsRunName(string? name) => SortKey(name) is not null;

    /// <summary>
    /// Makes a new run directory and its <c>traces/</c>, for the user alone on Unix. The name is
    /// the time of the clock in UTC and the first free number; the caller holds the run lock of
    /// the site, so no other run picks the same name.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="clock">The clock of the run.</param>
    /// <returns>The path of the run directory; null when <c>runs/</c> is a link or not a directory, or nothing could be made.</returns>
    public static string? Create(string stateDirectory, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(clock);

        string runs = RunsDirectory(stateDirectory);
        string time = clock.GetUtcNow().ToString(TimeFormat, CultureInfo.InvariantCulture);
        try
        {
            if (!MakeOwnerOnly(runs))
            {
                return null;
            }

            for (int suffix = 1; suffix <= MaxSuffix; suffix++)
            {
                string run = Path.Combine(runs, string.Create(CultureInfo.InvariantCulture, $"{time}-{suffix}"));
                if (Exists(run))
                {
                    continue;
                }

                return MakeOwnerOnly(run) && MakeOwnerOnly(TracesDirectory(run)) ? run : null;
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be made: the run has no place for its files.
            return null;
        }

        return null;
    }

    /// <summary>
    /// Sweeps <c>runs/</c>: keeps the newest <see cref="Keep"/> run directories and at most
    /// <see cref="MaxBytes"/> of them (counted from the newest; the newest is always kept),
    /// and deletes the older ones. Only an entry whose name is a run name, which is a directory
    /// and no link, is ever deleted; a delete that fails is left for the next sweep.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    public static void Sweep(string stateDirectory) => Sweep(stateDirectory, currentRun: null);

    /// <summary>
    /// Sweeps <c>runs/</c> as <see cref="Sweep(string)"/> does, but never the current run, even
    /// when older runs carry later times (the clock went back); of each other run it keeps,
    /// the sweep deletes the folders a failed delete left (<see cref="TransientDirectories"/>,
    /// <see cref="CollectorDirectories"/>).
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="currentRun">The run directory of the run that sweeps; null when none.</param>
    public static void Sweep(string stateDirectory, string? currentRun)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);

        string? current = currentRun is null ? null : Path.GetFileName(Path.TrimEndingDirectorySeparator(currentRun));
        string runs = RunsDirectory(stateDirectory);
        List<(string Key, string Path)> found = [];
        try
        {
            if (ParkFile.IsLink(runs) || !Directory.Exists(runs))
            {
                return;
            }

            foreach (string entry in Directory.EnumerateDirectories(runs, "*", SearchOption.TopDirectoryOnly))
            {
                string? key = SortKey(Path.GetFileName(entry));
                if (key is not null && !ParkFile.IsLink(entry))
                {
                    found.Add((key, Path.Combine(runs, Path.GetFileName(entry))));
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The runs cannot be listed: nothing is deleted.
            return;
        }

        found.Sort((left, right) => string.CompareOrdinal(right.Key, left.Key));
        long bytes = 0;
        for (int index = 0; index < found.Count; index++)
        {
            string path = found[index].Path;
            if (string.Equals(Path.GetFileName(path), current, StringComparison.Ordinal))
            {
                // The current run is never deleted, nor what it is still using.
                continue;
            }

            if (currentRun is not null)
            {
                // What a run left behind goes first: it does not count to the size kept.
                foreach (string transient in TransientDirectories(path).Concat(CollectorDirectories(path)))
                {
                    if (Directory.Exists(transient))
                    {
                        Delete(transient);
                    }
                }
            }

            bytes += SizeOf(path);
            bool keep = index is 0 || (index < Keep && bytes <= MaxBytes);
            if (!keep)
            {
                Delete(path);
            }
        }
    }

    // The key that sorts the run names by time and number, or null for any other name: the
    // time, a dash, and the number padded to four digits.
    private static string? SortKey(string? name)
    {
        if (name is null || name.Length < TimeLength + 2 || name[TimeLength] is not '-')
        {
            return null;
        }

        bool time = DateTime.TryParseExact(
            name[..TimeLength],
            TimeFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out _);
        string number = name[(TimeLength + 1)..];
        bool plain = number.Length is >= 1 and <= 4 && number[0] is not '0'
            && RunName.IsDigits(number);
        return time && plain ? name[..TimeLength] + "-" + number.PadLeft(4, '0') : null;
    }

    // The bytes of the files of a run directory; the walk never enters a link.
    private static long SizeOf(string directory)
    {
        try
        {
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = true,
            };
            long total = 0;
            foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles("*", options))
            {
                total += file.Length;
            }

            return total;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A run that cannot be measured counts as nothing: the count of the runs still
            // bounds it.
            return 0;
        }
    }

    // Deletes a run directory once more found to be no link; a failed delete is ignored.
    private static void Delete(string directory)
    {
        try
        {
            if (!ParkFile.IsLink(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The run stays for the next sweep.
        }
    }

    // Tells whether anything of the name is there, a link included.
    private static bool Exists(string path) =>
        ParkFile.IsLink(path) || File.Exists(path) || Directory.Exists(path);

    // Makes the directory when it is missing, with the mode of the user alone, the way the
    // guard of the state directory makes it; false when it is a link or not a directory.
    // The run makes its temporary and package folders with it too.
    internal static bool MakeOwnerOnly(string directory)
    {
        if (ParkFile.IsLink(directory) || File.Exists(directory))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            Directory.CreateDirectory(directory);
            return true;
        }

        Directory.CreateDirectory(directory, OwnerOnly);
        if (ParkFile.IsLink(directory))
        {
            // Another process put a link in its place: its mode is not set through it.
            return false;
        }

        // The mode of a new directory comes out of the umask of the shell.
        File.SetUnixFileMode(directory, OwnerOnly);
        return true;
    }
}
