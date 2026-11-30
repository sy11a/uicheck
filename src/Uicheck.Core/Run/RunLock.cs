using System.Globalization;
using System.Text;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// The lock of the runs of a site: <c>&lt;state&gt;/run.lock</c>, held open with no sharing
/// for the whole run. The operating system frees it when the run dies, so a second run finds
/// it taken and answers busy at once, and the lock of a dead run is simply taken over. The
/// time the run started is the time the file was last written: it is read without an open, and
/// the run keeps it when it writes the lock again. While a child runs, the lock also names it
/// (its process id, its start and, on Linux, the boot of the system): the system frees the lock
/// when the run dies, not when its child does, so a run that finds the named child still
/// running (the same boot, the same id and the same start) answers busy with the id of the
/// child and starts nothing; otherwise it takes the lock over. Nothing is ever
/// killed on the word of the lock: it lies in a folder the agent's user can write, and a
/// forged lock naming any process of the user (the session, the editor) would turn a kill into
/// a kill of that tree. A forged lock costs only a refusal, ended by deleting
/// <c>run.lock</c>. A run ended by a signal of the system leaves its tree; the run command
/// handles those signals (it cancels the run, which kills the tree).
/// </summary>
public sealed class RunLock : IDisposable
{
    /// <summary>
    /// The name of the lock in the state directory.
    /// </summary>
    public const string FileName = "run.lock";

    // The most bytes of a lock that are read: a time and a child.
    private const int MaxBytes = 256;

    // The id of the boot of the system on Linux: the lock names its child within one boot.
    private const string BootIdPath = "/proc/sys/kernel/random/boot_id";

    // The codes of a lock held by another process: a sharing or lock violation on Windows,
    // EWOULDBLOCK of flock on Linux (11) and on macOS and the BSDs (35).
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;

    private readonly FileStream _stream;
    private readonly string _since;
    private readonly DateTime _written;

    private RunLock(FileStream stream, string since, DateTime written)
    {
        _stream = stream;
        _since = since;
        _written = written;
    }

    /// <summary>
    /// Takes the lock of the runs of the site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="clock">The clock of the run: its time goes into the lock.</param>
    /// <returns>The lock, or null when another run holds it (or it cannot be had).</returns>
    public static RunLock? TryAcquire(string stateDirectory, TimeProvider clock) =>
        TryAcquire(stateDirectory, clock, isRunning: null, out _, out _);

    /// <summary>
    /// Takes the lock of the runs of the site, and tells a lock another run holds from a lock
    /// that cannot be had at all (a link, a missing folder, a denied open, a full disk). When
    /// the lock names the child of the run that held it before and died, and that child still
    /// runs, the run is still held: the lock is left as it is.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="clock">The clock of the run: its time goes into the lock.</param>
    /// <param name="isRunning">Tells whether a named child still runs; null sees none running.</param>
    /// <param name="held">True when the lock is null because another run or its child holds it.</param>
    /// <param name="child">The named child that still runs when it is what holds the run; else null.</param>
    /// <returns>The lock, or null.</returns>
    internal static RunLock? TryAcquire(
        string stateDirectory,
        TimeProvider clock,
        Func<TestRunChild, bool>? isRunning,
        out bool held,
        out TestRunChild? child)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(clock);

        held = false;
        child = null;
        string path = Path.Combine(stateDirectory, FileName);
        FileStream? stream = null;
        try
        {
            if (ParkFile.IsLink(path))
            {
                // The lock is never taken through a link.
                return null;
            }

            stream = new FileStream(path, Options());
            TestRunChild? survivor = ChildOf(ReadAll(stream));
            if (survivor is not null && isRunning is not null && isRunning(survivor))
            {
                // The child of a dead run still runs: busy, and the lock keeps its time and
                // its child (the stream is closed unwritten).
                held = true;
                child = survivor;
                return null;
            }

            DateTimeOffset now = clock.GetUtcNow();
            string since = now.ToString("O", CultureInfo.InvariantCulture);
            Write(stream, since);
            RunLock runLock = new(stream, since, now.UtcDateTime);
            stream = null;
            return runLock;
        }
        catch (IOException exception) when (IsHeld(exception))
        {
            // Another run holds the lock; it cannot even be opened while it is held.
            held = true;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The lock cannot be had, and no other run is the cause.
            return null;
        }
        finally
        {
            stream?.Dispose();
        }
    }

    /// <summary>
    /// When the run that holds the lock started, in the local time of the clock: the time the
    /// lock was last written; the time of the clock when that cannot be read.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="clock">The clock of the run.</param>
    /// <returns>The start of the other run.</returns>
    public static DateTimeOffset Since(string stateDirectory, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(clock);

        string path = Path.Combine(stateDirectory, FileName);
        try
        {
            if (File.Exists(path))
            {
                DateTimeOffset written = new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
                return TimeZoneInfo.ConvertTime(written, clock.LocalTimeZone);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The time of the other run is unknown: the clock stands in.
        }

        return clock.GetLocalNow();
    }

    /// <summary>
    /// Names the child that runs now in the lock, or none when it ended; the time the lock was
    /// written stays the start of the run. A lock that cannot be written keeps what it holds.
    /// </summary>
    /// <param name="child">The child; null when it ended.</param>
    public void Name(TestRunChild? child)
    {
        // The boot goes after the start when it is known: "<pid> <start> <boot>".
        string? id = child is null ? null : BootId();
        string boot = id is null ? string.Empty : " " + id;
        string text = child is null
            ? _since
            : string.Create(CultureInfo.InvariantCulture, $"{_since}\n{child.ProcessId} {child.Start}{boot}\n");
        try
        {
            Write(_stream, text);
            File.SetLastWriteTimeUtc(_stream.SafeFileHandle, _written);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The child is not named: a run that comes while it still runs takes the lock over.
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _stream.Dispose();

    // Tells a lock another process holds from any other failure of the open.
    private static bool IsHeld(IOException exception)
    {
        if (exception is FileNotFoundException or DirectoryNotFoundException or PathTooLongException)
        {
            return false;
        }

        int code = exception.HResult;
        if (OperatingSystem.IsWindows())
        {
            return (code & 0xFFFF) is SharingViolation or LockViolation;
        }

        return code == (OperatingSystem.IsLinux() ? LinuxWouldBlock : BsdWouldBlock);
    }

    // The text of the lock: at most MaxBytes; what is past them is not read.
    private static string ReadAll(FileStream stream)
    {
        byte[] buffer = new byte[MaxBytes];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    // The child a lock names on its second line: "<pid> <start>", or "<pid> <start> <boot>"
    // when the boot of the system was known; null for anything else, and null when the lock
    // names another boot than this one (the start on Linux counts from the boot, so after a
    // reboot another process may have the same id and start: the child is gone).
    private static TestRunChild? ChildOf(string text)
    {
        string[] lines = text.Split('\n');
        if (lines.Length < 2)
        {
            return null;
        }

        string[] parts = lines[1].Split(' ');
        if (parts.Length is not (2 or 3)
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int processId)
            || processId <= 0
            || parts[1].Length is 0 or > 64
            || !parts[1].All(character => char.IsAsciiDigit(character)))
        {
            return null;
        }

        if (parts.Length is 3)
        {
            string? boot = BootId();
            if (!IsBootId(parts[2]) || (boot is not null && !string.Equals(parts[2], boot, StringComparison.Ordinal)))
            {
                return null;
            }
        }

        return new TestRunChild(processId, parts[1]);
    }

    // The id of the boot of the system on Linux (/proc/sys/kernel/random/boot_id); null
    // elsewhere or when it cannot be read.
    private static string? BootId()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            string boot = File.ReadAllText(BootIdPath).Trim();
            return IsBootId(boot) ? boot : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Tells whether the text has the shape of a boot id: a UUID in lower-case hex digits.
    private static bool IsBootId(string text)
    {
        return text.Length is 36
            && text.All(character => character is '-' || char.IsAsciiHexDigitLower(character))
            && Guid.TryParseExact(text, "D", out _);
    }

    // Writes the whole lock anew.
    private static void Write(FileStream stream, string text)
    {
        stream.Position = 0;
        stream.SetLength(0);
        stream.Write(Encoding.UTF8.GetBytes(text));
        stream.Flush();
    }

    // The open of the lock: made when missing, for the user alone on Unix, shared with no one.
    private static FileStreamOptions Options()
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }
}
