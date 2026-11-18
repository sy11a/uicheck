using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The ask queue of a site (execution contract, section 5.1): <c>&lt;state&gt;/asks/q-&lt;n&gt;.json</c>,
/// the directory for the user alone, each file made for the user alone and written whole (a temp
/// file, then a rename). Every read-modify-write holds <c>asks.lock</c>, opened with no sharing
/// (the pattern of the run lock), waiting up to 5 s; a new ask takes the number max(mark, max(n))+1
/// under the lock, where the mark <c>next</c> holds the highest number given and only goes up (a
/// number is never given twice, a cancelled one included), and is created new, never over another
/// file. At most 100 open asks and 500 ask files. A
/// file over 4 KB or not <c>uicheck-ask/1</c> is ignored by lookups and listed as bad.
/// </summary>
public sealed class AskStore : IAskStore
{
    /// <summary>
    /// The contract of an ask file.
    /// </summary>
    public const string ContractName = "uicheck-ask/1";

    /// <summary>
    /// The name of the directory of the asks in the state directory of the site.
    /// </summary>
    public const string DirectoryName = "asks";

    /// <summary>
    /// The name of the lock of the queue in the directory of the asks.
    /// </summary>
    public const string LockName = "asks.lock";

    /// <summary>
    /// The line of a listing with no open ask.
    /// </summary>
    public const string NoOpenAsks = "no open asks";

    /// <summary>
    /// The line of a queue whose lock stayed taken through the wait.
    /// </summary>
    public const string BusyLine = "ask queue busy";

    /// <summary>
    /// The most bytes of an entry file of an answer.
    /// </summary>
    public const int MaxEntryBytes = 1024;

    // The caps of the queue, and the most asks a listing shows.
    internal const int MaxOpen = 100;
    internal const int MaxFiles = 500;
    internal const int MaxListed = 20;

    // The highest number of an ask: its id is q followed by 1 to 6 digits.
    internal const int MaxNumber = 999_999;

    // The name of the mark of the highest number given, in the directory of the asks, and the
    // most bytes it is read to.
    internal const string MarkName = "next";
    private const int MaxMarkBytes = 6;

    // The mode of a directory of the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The codes of a lock held by another process (as the run lock reads them): a sharing or lock
    // violation on Windows, EWOULDBLOCK of flock on Linux (11) and on macOS and the BSDs (35).
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int LinuxWouldBlock = 11;
    private const int BsdWouldBlock = 35;

    // The wait for the lock, and the time between two tries.
    private static readonly TimeSpan _lockWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _lockPoll = TimeSpan.FromMilliseconds(50);

    private readonly string _directory;
    private readonly TimeProvider _time;

    /// <summary>
    /// Starts the queue of a site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="time">The clock: the wait for the lock and the times of the asks.</param>
    public AskStore(string stateDirectory, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(time);
        _directory = Path.Combine(stateDirectory, DirectoryName);
        _time = time;
    }

    /// <summary>
    /// The id of an ask: <c>q&lt;n&gt;</c>.
    /// </summary>
    /// <param name="number">The number of the ask.</param>
    /// <returns>The id.</returns>
    public static string IdOf(int number) => "q" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The number of an ask id that matches <c>q[0-9]{1,6}</c>; null for any other text.
    /// </summary>
    /// <param name="id">The id as the command line gave it.</param>
    /// <returns>The number, or null.</returns>
    public static int? NumberOf(string? id)
    {
        if (id is null || id.Length is < 2 or > 7 || !id.StartsWith('q') || id.AsSpan(1).ContainsAnyExceptInRange('0', '9'))
        {
            return null;
        }

        return int.Parse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Tells why a text may not be the address of an answer: the plan schema's rule for an
    /// address (1 to 256 characters, no control or format character, no leading '@').
    /// </summary>
    /// <param name="addr">The address.</param>
    /// <returns>Null when the address is taken; a short reason otherwise, without the address.</returns>
    public static string? AddressRefusal(string addr)
    {
        ArgumentNullException.ThrowIfNull(addr);
        if (addr.Length is 0 or > PlanContract.MaxFieldChars)
        {
            return "addr takes 1 to 256 characters";
        }

        if (!PlanJson.IsPlainText(addr))
        {
            return "addr holds a control character";
        }

        return addr.StartsWith('@') ? "addr may not start with '@'" : null;
    }

    /// <summary>
    /// The address of an entry file of an answer: a flat object with the one key <c>addr</c>, a
    /// string the plan schema takes as an address, at most 1 KB.
    /// </summary>
    /// <param name="bytes">The bytes of the entry file.</param>
    /// <param name="refusal">Null when the entry is taken; a short reason otherwise, without its text.</param>
    /// <returns>The address, or null when the entry is refused.</returns>
    public static string? EntryAddr(ReadOnlyMemory<byte> bytes, out string? refusal)
    {
        refusal = "the entry is a flat object with the one key addr";
        if (bytes.Length > MaxEntryBytes)
        {
            refusal = "the entry is over 1 KB";
            return null;
        }

        // The mark of the byte order is not JSON.
        ReadOnlyMemory<byte> json = bytes.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2 });
            JsonElement root = document.RootElement;
            List<JsonProperty> properties = root.ValueKind is JsonValueKind.Object ? [.. root.EnumerateObject()] : [];
            if (properties.Count is not 1 || !string.Equals(properties[0].Name, "addr", StringComparison.Ordinal)
                || properties[0].Value.ValueKind is not JsonValueKind.String)
            {
                return null;
            }

            string addr = properties[0].Value.GetString()!;
            refusal = AddressRefusal(addr);
            return refusal is null ? addr : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            refusal = "the entry is not JSON";
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<AskOutcome> FileAsync(AskRequest request, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        FileStream? held = null;
        try
        {
            MakeDirectory();
            held = await LockAsync(wait < _lockWait ? wait : _lockWait, cancellationToken).ConfigureAwait(false);
            return held is null ? new AskOutcome(AskOutcomeKind.Busy) : FileHeld(request);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new AskOutcome(AskOutcomeKind.Failed);
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The lines of the open asks, oldest first, at most 20, then <c>+N more</c>; a bad ask file
    /// is listed as <c>q&lt;n&gt; bad</c>. Reads only: the files are written whole, so no lock is held.
    /// </summary>
    /// <returns>The lines; <c>no open asks</c> when there is none.</returns>
    /// <exception cref="IOException">The directory of the asks cannot be read, or is a link.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory of the asks cannot be read.</exception>
    public IReadOnlyList<string> ListLines()
    {
        if (ParkFile.IsLink(_directory))
        {
            throw new IOException("a link stands where the directory of the asks goes");
        }

        if (!Directory.Exists(_directory))
        {
            return [NoOpenAsks];
        }

        List<string> lines = [];
        int total = 0;
        foreach (int number in Numbers())
        {
            if (Listed(number) is not { } line)
            {
                continue;
            }

            total++;
            if (lines.Count < MaxListed)
            {
                lines.Add(line);
            }
        }

        if (total is 0)
        {
            return [NoOpenAsks];
        }

        if (total > lines.Count)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"+{total - lines.Count} more"));
        }

        return lines;
    }

    /// <summary>
    /// Answers an open ask: accepted with the address, or declined when the address is null.
    /// </summary>
    /// <param name="number">The number of the ask.</param>
    /// <param name="addr">The address of the answer, already checked; null to decline.</param>
    /// <param name="cancellationToken">The token of the command.</param>
    /// <returns>The line and the exit code of the command.</returns>
    public async Task<Answer> AnswerAsync(int number, string? addr, CancellationToken cancellationToken)
    {
        string decision = addr is null ? AskFile.Declined : AskFile.Accepted;
        return await DecideAsync(number, decision, addr, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels an open ask: its file is deleted, and nothing is kept.
    /// </summary>
    /// <param name="number">The number of the ask.</param>
    /// <param name="cancellationToken">The token of the command.</param>
    /// <returns>The line and the exit code of the command.</returns>
    public async Task<Answer> CancelAsync(int number, CancellationToken cancellationToken) =>
        await DecideAsync(number, decision: null, addr: null, cancellationToken).ConfigureAwait(false);

    // The line of an open ask: q7 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss.
    private static string ListLine(AskFile ask)
    {
        string screen = ask.Screen.Length is 0 ? "\"\"" : PlanStdout.Own(ask.Screen, 60);
        return IdOf(ask.Number) + " plan " + PlanStdout.Own(ask.Plan, 48) + " " + PlanStdout.Own(ask.Step, 32)
            + " " + PlanStdout.Own(ask.Command, 16) + " " + PlanStdout.Own(ask.Addr, 60) + " screen " + screen
            + " " + PlanStdout.Own(ask.Why, 16);
    }

    // The number of an ask file by its name: q-<n>.json, n of 1 to 6 digits with no leading zero;
    // null for any other name.
    private static int? NumberOfFile(string name)
    {
        if (!name.StartsWith("q-", StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal))
        {
            return null;
        }

        string digits = name["q-".Length..^".json".Length];
        if (digits.Length is 0 or > 6 || digits.StartsWith('0') || digits.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            return null;
        }

        return int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    }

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

    // The open of the lock: made when missing, for the user alone on Unix, shared with no one.
    private static FileStreamOptions LockOptions()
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

    // Deletes a temp file that was not renamed; one that stays is ignored by every lookup.
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The name is not an ask file's: lookups never read it.
        }
    }

    // The line a listing shows for an ask file: its line when it is open, "q<n> bad" when it is
    // bad; null when it is answered or went away.
    private string? Listed(int number)
    {
        AskFile? ask = AskFile.Read(PathOf(number), number, out bool missing);
        if (ask is null)
        {
            return missing ? null : IdOf(number) + " bad";
        }

        return ask.State is AskFile.Open ? ListLine(ask) : null;
    }

    // The ask of a step under the lock: the one with the same key when there is one, else a new
    // one within the caps.
    private AskOutcome FileHeld(AskRequest request)
    {
        List<int> numbers = Numbers();
        AskFile? match = null;
        int open = 0;
        foreach (int number in numbers)
        {
            AskFile? ask = AskFile.Read(PathOf(number), number, out _);
            if (ask is null)
            {
                continue;
            }

            open += ask.State is AskFile.Open ? 1 : 0;
            if (ask.Matches(request))
            {
                // The numbers go up: the latest ask of the key wins.
                match = ask;
            }
        }

        if (match is not null)
        {
            return match.State switch
            {
                AskFile.Accepted => new AskOutcome(AskOutcomeKind.Answered, match.Number, match.Answer),
                AskFile.Declined => new AskOutcome(AskOutcomeKind.Declined, match.Number),
                _ => new AskOutcome(AskOutcomeKind.AlreadyAsked, match.Number),
            };
        }

        // A number is never given twice: the mark of the highest number given only goes up, and a
        // cancelled ask whose file went away keeps its number taken. A mark that is there but
        // cannot be read files no ask and leaves the mark as it is.
        if (!TryReadMark(out int mark))
        {
            return new AskOutcome(AskOutcomeKind.Failed);
        }

        int next = Math.Max(mark, numbers.Count is 0 ? 0 : numbers[^1]) + 1;
        if (numbers.Count >= MaxFiles || open >= MaxOpen || next > MaxNumber)
        {
            return new AskOutcome(AskOutcomeKind.Full);
        }

        // Never a file the reader would call bad.
        byte[] bytes = AskFile.New(next, request, Now()).Bytes();
        if (AskFile.FromBytes(bytes, next) is null)
        {
            return new AskOutcome(AskOutcomeKind.Failed);
        }

        Write(MarkPath(), Encoding.ASCII.GetBytes(next.ToString(CultureInfo.InvariantCulture)), replace: true);
        Write(PathOf(next), bytes, replace: false);
        return new AskOutcome(AskOutcomeKind.Asked, next);
    }

    // The mark of the highest number given: 1 to 6 digits with no leading zero. True with 0 only
    // when the mark is not there (a fresh queue: the files decide then). False when it is there
    // but is a link, no regular file, malformed, or cannot be read: the caller files nothing.
    // The kind is looked at before the open, without following a link; a pipe or a device
    // shows no size, so a mark of size 0 is never opened and the open never waits on a pipe.
    private bool TryReadMark(out int mark)
    {
        mark = 0;
        string path = MarkPath();
        byte[]? bytes;
        try
        {
            FileInfo info = new(path);
            if (info.LinkTarget is not null)
            {
                return false;
            }

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return true;
            }

            if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Directory))
            {
                return false;
            }

            info.Refresh();
            long length = info.Length;
            if (length is <= 0 or > MaxMarkBytes)
            {
                return false;
            }

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = AskFile.ReadCapped(stream, MaxMarkBytes);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        if (bytes is null || bytes.Length is 0 or > 6 || bytes[0] is (byte)'0'
            || bytes.AsSpan().ContainsAnyExceptInRange((byte)'0', (byte)'9'))
        {
            return false;
        }

        mark = int.Parse(bytes, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }

    // The path of the mark of the highest number given.
    private string MarkPath() => Path.Combine(_directory, MarkName);

    // An answer or a cancel of an open ask, under the lock.
    private async Task<Answer> DecideAsync(int number, string? decision, string? addr, CancellationToken cancellationToken)
    {
        if (number < 1)
        {
            return new Answer("no ask " + IdOf(number), ExitCode.CheckFalse);
        }

        FileStream? held = null;
        try
        {
            MakeDirectory();
            held = await LockAsync(_lockWait, cancellationToken).ConfigureAwait(false);
            return held is null ? new Answer(BusyLine, ExitCode.Timeout) : DecideHeld(number, decision, addr);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Answer("ask queue failed: " + exception.GetType().Name, ExitCode.Unavailable);
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // An answer or a cancel under the lock: only an open ask is answered or cancelled.
    private Answer DecideHeld(int number, string? decision, string? addr)
    {
        string id = IdOf(number);
        string path = PathOf(number);
        AskFile? ask = AskFile.Read(path, number, out bool missing);
        if (ask is null)
        {
            return new Answer(missing ? "no ask " + id : id + " is bad", ExitCode.CheckFalse);
        }

        if (ask.State is not AskFile.Open)
        {
            return new Answer(id + " is " + ask.State, ExitCode.CheckFalse);
        }

        if (decision is null)
        {
            File.Delete(path);
            return new Answer(id + " cancelled", ExitCode.Ok);
        }

        byte[] bytes = (ask with { State = decision, Answer = addr, Answered = Now() }).Bytes();
        if (bytes.Length > AskFile.MaxBytes)
        {
            return new Answer(id + " not answered: the answer is too long", ExitCode.Usage);
        }

        Write(path, bytes, replace: true);
        return new Answer(id + " " + decision, ExitCode.Ok);
    }

    // The lock of the queue, held with no sharing; null when another process held it through the
    // whole wait (one try with no wait). A lock that cannot be had for another cause throws.
    private async Task<FileStream?> LockAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory, LockName);
        if (ParkFile.IsLink(path))
        {
            throw new IOException("a link stands where the lock of the asks goes");
        }

        long start = _time.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(path, LockOptions());
            }
            catch (IOException exception) when (IsHeld(exception))
            {
                if (_time.GetElapsedTime(start) + _lockPoll > wait)
                {
                    return null;
                }
            }

            await Task.Delay(_lockPoll, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The directory of the asks, for the user alone: made when missing, never a link.
    private void MakeDirectory()
    {
        if (ParkFile.IsLink(_directory))
        {
            throw new IOException("a link stands where the directory of the asks goes");
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, OwnerOnlyDirectory);
            File.SetUnixFileMode(_directory, OwnerOnlyDirectory);
        }
    }

    // The numbers of the ask files of the directory, in order.
    private List<int> Numbers()
    {
        List<int> numbers = [];
        foreach (string path in Directory.EnumerateFiles(_directory, "q-*.json"))
        {
            if (NumberOfFile(Path.GetFileName(path)) is { } number)
            {
                numbers.Add(number);
            }
        }

        numbers.Sort();
        return numbers;
    }

    // Writes an ask file whole: a temp file made new for the user alone, then a rename. A new ask
    // never replaces a file of its name; an answer replaces its ask.
    private void Write(string target, byte[] bytes, bool replace)
    {
        string? temp = Path.Combine(
            _directory, "." + Path.GetFileName(target) + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp");
        try
        {
            using (FileStream stream = new(temp, ParkFile.CreateNewOptions()))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            // A link (dangling or not) or an entry that is no regular file at the target is never
            // replaced nor written through, on every system (see ParkFile.RefuseLinkOrOther); a
            // rename without overwrite also refuses a regular file there.
            ParkFile.RefuseLinkOrOther(target);
            File.Move(temp, target, overwrite: replace);
            temp = null;
        }
        finally
        {
            if (temp is not null)
            {
                TryDelete(temp);
            }
        }
    }

    // The path of the file of an ask.
    private string PathOf(int number) =>
        Path.Combine(_directory, "q-" + number.ToString(CultureInfo.InvariantCulture) + ".json");

    // The time of the clock as an ask file writes it: UTC, to the second.
    private string Now() =>
        _time.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
