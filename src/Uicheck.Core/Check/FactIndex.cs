using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// The fact index of a site: <state>/checks/facts.jsonl,
// append-only, made for the user alone, every read and write under checks/checks.lock (the
// pattern of asks.lock: opened with no sharing, waiting up to 5 s). A run writes an open line
// before its attempts and, after its verdict, one verdict line per judged main step of its last
// attempt (none judged: one closing verdict line with no fact). A fact is keyed by plan text, the
// screen of the plan's last open before the step, the command, the address text (one field
// addressed two ways is two facts) and the scope: the tab and frame the step reads in, set on a
// line only when it is not t1 at top (see CheckScope). Lines hold plan text alone, never page text. A line that does
// not read is skipped and counted, never fatal; a lock that stays taken or a disk that fails
// leaves the index as it is and the run goes on. At 4 MB the index rolls to facts.1.jsonl (one
// generation): the new file keeps the latest verdict line of every fact, and the latest open line
// of a check id that has no verdict line yet (a crash still to be reported).
internal sealed class FactIndex
{
    // The names of the index, of its rolled generation and of its lock in <state>/checks.
    internal const string FileName = "facts.jsonl";
    internal const string RolledName = "facts.1.jsonl";
    internal const string LockName = "checks.lock";

    // The size the index rolls at, unless the index is made with another (a test rolls small).
    internal const long MaxBytes = 4L * 1024 * 1024;

    // The kinds of a line.
    internal const string OpenKind = "open";
    internal const string VerdictKind = "verdict";

    // The most characters of one line that is read; a longer one is skipped.
    private const int MaxLineChars = 16 * 1024;

    // What the run says when the index could not be used: its lock stayed taken, or the disk failed.
    private const string Busy = "busy";
    private const string Failed = "failed";

    // What the run says when the index was over twice its cap: it was moved aside unread as
    // facts.1.jsonl and the index starts empty.
    private const string RolledUnread = "rolled-unread";

    // The wait for the lock, and the time between two tries. The close waits longer: it is the
    // last step of the run, nothing waits on it, and an open line left unclosed reads as a crash.
    private static readonly TimeSpan _lockWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _closeWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _lockPoll = TimeSpan.FromMilliseconds(50);

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly string _stateDirectory;
    private readonly TimeProvider _time;
    private readonly long _maxBytes;

    // The index of a state directory; it rolls at maxBytes (4 MB unless a test gives another).
    internal FactIndex(string stateDirectory, TimeProvider time, long maxBytes = MaxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _stateDirectory = stateDirectory;
        _time = time;
        _maxBytes = maxBytes;
    }

    // The facts a check asserts: every main step with an expectation, in the order of pre and
    // steps, with its key, its expectation (without its wait) and the basis of its premise.
    internal static IReadOnlyList<Fact> FactsOf(CompiledCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        List<Fact> facts = [];
        IReadOnlyList<string?> scopes = CheckValidator.FactScopes(check, text => Unfilled(text, check.Plan));
        IReadOnlyList<string> tabs = CheckValidator.Tabs(check);
        int index = 0;
        foreach (PlanStep step in check.Plan.Pre.Concat(check.Plan.Steps))
        {
            string? scope = scopes[index++];
            if (CheckValidator.IsJudged(step))
            {
                facts.Add(FactOf(check, step, scope, tabs));
            }
        }

        return facts;
    }

    // Looks up every fact the check asserts, then writes the open line of the run:
    // the flags (crashed first, then per fact in plan order follows=, expect-changed,
    // basis-changed, each once) and the age of the index as it was before the open line.
    internal async Task<Lookup> OpenAsync(CompiledCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        FileStream? held = null;
        try
        {
            string directory = CheckLock.MakeDirectory(_stateDirectory);
            held = await LockAsync(directory, _lockWait, cancellationToken).ConfigureAwait(false);
            if (held is null)
            {
                return Lookup.Unread(Busy);
            }

            Contents contents = Read(directory);
            Lookup lookup = Flags(check, contents);
            Append(directory, contents, [OpenLine(check)]);
            return contents.MovedAside ? lookup with { Error = RolledUnread } : lookup;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Lookup.Unread(Failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Lookup.Unread(Busy);
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // Writes the verdict lines of the run: one per judged main step of the last attempt that
    // ran, else one closing line with no fact. Null when they were written; busy or failed
    // otherwise. The wait for the lock is not cut short by a cancel: the verdict lines close the
    // open line.
    internal async Task<string?> CloseAsync(CompiledCheck check, CheckVerdict verdict, CheckAttempt? last, string? verdictName)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(verdict);
        FileStream? held = null;
        try
        {
            string directory = CheckLock.MakeDirectory(_stateDirectory);
            held = await LockAsync(directory, _closeWait, CancellationToken.None).ConfigureAwait(false);
            if (held is null)
            {
                return Busy;
            }

            Contents contents = Read(directory);
            Append(directory, contents, VerdictLines(check, verdict, last, verdictName));
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failed;
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // The fact of one judged step that reads in the scope given (null for t1 at top); its screen
    // is the last open that ran in its tab (tabs: the tab of every main step).
    private static Fact FactOf(CompiledCheck check, PlanStep step, string? scope, IReadOnlyList<string> tabs)
    {
        string addr = step.Command is "net" && step.Path is { } path
            ? (step.Glob ?? string.Empty) + " " + path
            : step.Addr ?? step.Glob ?? step.Value ?? string.Empty;
        string? basis = check.Premises.FirstOrDefault(premise => string.Equals(premise.Id, step.Premise, StringComparison.Ordinal))?.Basis;
        CompiledPlan plan = check.Plan;
        return new Fact(
            step.Id,
            Unfilled(PlanRunner.ScreenOf(plan, step, tabs), plan),
            step.Command,
            Unfilled(addr, plan),
            Unfilled(ExpectJson(step.Expect), plan),
            basis)
        {
            Scope = scope,
        };
    }

    // A text of a step as the plan wrote it again: the run id and the nonce of this run back to
    // {run} and {nonce}, so one fact keeps its key and its expectation from run to run.
    private static string Unfilled(string text, CompiledPlan plan)
    {
        foreach (string name in (string[])["run", "nonce"])
        {
            if (plan.Values.TryGetValue(name, out string? value) && value.Length > 0)
            {
                text = text.Replace(value, "{" + name + "}", StringComparison.Ordinal);
            }
        }

        return text;
    }

    // The expectation of a fact as the index keeps it: the plan's keys that are set, without the
    // wait (a longer within_s says nothing new of the fact).
    private static string ExpectJson(PlanExpect expect)
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            VerdictFile.ExpectKeys(json, expect with { WithinSeconds = null });
            json.WriteEndObject();
        }

        return _utf8.GetString(memory.ToArray());
    }

    // The flags of the run from the index as it is.
    private static Lookup Flags(CompiledCheck check, Contents contents)
    {
        List<string> flags = [];
        string? after = null;
        if (contents.LatestOpen.TryGetValue(check.Id, out Line? open) && !contents.Closed.Contains((open.Check, open.Run)))
        {
            flags.Add(CheckContract.FlagCrashed);
        }

        foreach (Fact fact in FactsOf(check))
        {
            if (!contents.Latest.TryGetValue(fact.Key, out Line? earlier))
            {
                continue;
            }

            if (!string.Equals(earlier.Verdict, CheckContract.VerifiedPass, StringComparison.Ordinal))
            {
                AddOnce(flags, CheckContract.FlagFollows + earlier.Verdict + "@" + (earlier.File ?? "-"));
            }

            if (!string.Equals(earlier.Expect, fact.Expect, StringComparison.Ordinal))
            {
                AddOnce(flags, CheckContract.FlagExpectChanged);
                after ??= earlier.Verdict;
            }

            if (!string.Equals(earlier.Basis, fact.Basis, StringComparison.Ordinal))
            {
                AddOnce(flags, CheckContract.FlagBasisChanged);
            }
        }

        return new Lookup(flags, after, contents.First, contents.Count, contents.Skipped, Error: null);
    }

    // Adds a flag that is not there yet.
    private static void AddOnce(List<string> flags, string flag)
    {
        if (flags.Contains(flag, StringComparer.Ordinal))
        {
            return;
        }

        flags.Add(flag);
    }

    // The open line of a run.
    private string OpenLine(CompiledCheck check) => Json(json => Head(json, OpenKind, check));

    // The verdict lines of a run.
    private List<string> VerdictLines(CompiledCheck check, CheckVerdict verdict, CheckAttempt? last, string? verdictName)
    {
        List<string> lines = [];
        Dictionary<string, Fact> facts = FactsOf(check).ToDictionary(fact => fact.Step, StringComparer.Ordinal);
        foreach (StepRecord record in last?.Main ?? [])
        {
            if (record.Status is StepStatus.Skipped || !facts.TryGetValue(record.Step.Id, out Fact? fact))
            {
                continue;
            }

            lines.Add(Json(json =>
            {
                Head(json, VerdictKind, check);
                json.WriteString("step", fact.Step);
                json.WriteString("screen", fact.Screen);
                json.WriteString("cmd", fact.Command);
                json.WriteString("addr", fact.Addr);
                if (fact.Scope is { } scope)
                {
                    json.WriteString("scope", scope);
                }

                json.WritePropertyName("expect");
                json.WriteRawValue(fact.Expect, skipInputValidation: false);
                Nullable(json, "basis", fact.Basis);
                json.WriteString("status", PlanRunner.Status(record.Status));
                json.WriteString("verdict", verdict.Verdict);
                Nullable(json, "file", verdictName);
            }));
        }

        if (lines.Count is 0)
        {
            // No judged step ran: the line that closes the open line, with no fact.
            lines.Add(Json(json =>
            {
                Head(json, VerdictKind, check);
                json.WriteNull("step");
                json.WriteString("verdict", verdict.Verdict);
                Nullable(json, "file", verdictName);
            }));
        }

        return lines;
    }

    // The keys every line starts with.
    private void Head(Utf8JsonWriter json, string kind, CompiledCheck check)
    {
        json.WriteString("t", kind);
        json.WriteString("time", _time.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        json.WriteString("check", check.Id);
        json.WriteString("checkSha256", check.Sha256);
        json.WriteString("run", check.Plan.RunId);
    }

    // One JSON object as one line.
    private static string Json(Action<Utf8JsonWriter> body)
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            body(json);
            json.WriteEndObject();
        }

        return _utf8.GetString(memory.ToArray());
    }

    // A string, or null.
    private static void Nullable(Utf8JsonWriter json, string name, string? value)
    {
        if (value is null)
        {
            json.WriteNull(name);
        }
        else
        {
            json.WriteString(name, value);
        }
    }

    // The lines of the index, read whole under the lock, its stale temp files removed first. A
    // missing index is read from facts.1.jsonl when that is there (a roll cut short by a crash of
    // an earlier binary), else it is empty. An index over twice its cap is moved aside unread as
    // facts.1.jsonl and the index starts empty.
    private Contents Read(string directory)
    {
        Sweep(directory);
        string path = Path.Combine(directory, FileName);
        string rolled = Path.Combine(directory, RolledName);
        if (ParkFile.IsLink(path) || ParkFile.IsLink(rolled))
        {
            throw new IOException("a link stands where the fact index goes");
        }

        if (LengthOf(path) is { } length)
        {
            if (length > 2 * _maxBytes)
            {
                File.Move(path, rolled, overwrite: true);
                return new Contents { MovedAside = true };
            }

            return ReadFile(path);
        }

        if (LengthOf(rolled) is not { } rolledLength || rolledLength > 2 * _maxBytes)
        {
            return new Contents();
        }

        Contents restored = ReadFile(rolled);
        restored.FromRolled = true;
        return restored;
    }

    // The bytes of a file of the index, looked at and never opened; null when nothing stands
    // there. Only a regular file is ever read: a link or a directory throws,
    // untouched, and the index is failed. An entry that shows no size (an empty file, or a FIFO, a
    // socket or a device: .NET never tells them apart without an open) is unlinked under the lock
    // and reads as absent, so an empty index never fails every run; File.Delete never opens it.
    // A delete that throws leaves the index failed.
    private static long? LengthOf(string path)
    {
        if (ParkFile.RegularLength(path, allowEmpty: true) is not { } length)
        {
            return null;
        }

        if (length > 0)
        {
            return length;
        }

        File.Delete(path);
        return null;
    }

    // The lines of one file of the index.
    private static Contents ReadFile(string path)
    {
        Contents contents = new();
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        contents.Length = stream.Length;
        if (stream.Length > 0)
        {
            _ = stream.Seek(-1, SeekOrigin.End);
            contents.EndsWithNewline = stream.ReadByte() == '\n';
            _ = stream.Seek(0, SeekOrigin.Begin);
        }
        else
        {
            contents.EndsWithNewline = true;
        }

        using StreamReader reader = new(stream, _utf8, detectEncodingFromByteOrderMarks: false);
        int number = 0;
        while (reader.ReadLine() is { } text)
        {
            if (text.Length is 0)
            {
                continue;
            }

            contents.Count++;
            Line? line = text.Length > MaxLineChars ? null : Parse(text, number++);
            if (line is null)
            {
                contents.Skipped++;
                continue;
            }

            contents.Add(line);
        }

        return contents;
    }

    // One line of the index, or null when it does not read as one.
    private static Line? Parse(string text, int number)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
            JsonElement root = document.RootElement;
            if (root.ValueKind is not JsonValueKind.Object
                || Text(root, "t") is not { } kind || Text(root, "time") is not { } time
                || Text(root, "check") is not { } check || Text(root, "run") is not { } run)
            {
                return null;
            }

            Line head = new(number, text, kind, time, check, run);
            return kind switch
            {
                OpenKind => head,
                VerdictKind => Verdict(root, head),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A verdict line: its verdict and file, then its fact; a closing line has a null step. The
    // verdict and the file reach line 1 of a later run (follows=, expect-changed after): a verdict
    // word of the contract and a verdict file name alone are taken.
    private static Line? Verdict(JsonElement root, Line head)
    {
        if (Text(root, "verdict") is not { } verdict || !StringOrNull(root, "file", out string? file)
            || !root.TryGetProperty("step", out JsonElement step)
            || !CheckContract.Verdicts.Contains(verdict, StringComparer.Ordinal)
            || (file is not null && !IsVerdictName(file)))
        {
            return null;
        }

        Line closing = head with { Verdict = verdict, File = file };
        return step.ValueKind switch
        {
            JsonValueKind.Null => closing,
            JsonValueKind.String => WithFact(root, closing),
            _ => null,
        };
    }

    // Tells whether a text has the shape of a verdict file name (<id>-<yyyyMMdd>-<HHmmssfff>-
    // <nonce>.json): 1-100 of [a-z0-9-] and .json, so no space, no line feed, no character that
    // could forge a word of line 1.
    private static bool IsVerdictName(string file)
    {
        string stem = file.EndsWith(".json", StringComparison.Ordinal) ? file[..^".json".Length] : string.Empty;
        return stem.Length is > 0 and <= 100 && stem[0] is not '-'
            && stem.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-');
    }

    // A verdict line with its fact: the key, the expectation and the basis. A line with no scope
    // is a fact of t1 at top.
    private static Line? WithFact(JsonElement root, Line line)
    {
        if (Text(root, "screen") is not { } screen || Text(root, "cmd") is not { } command || Text(root, "addr") is not { } addr
            || !root.TryGetProperty("expect", out JsonElement expect) || expect.ValueKind is not JsonValueKind.Object
            || !StringOrNull(root, "basis", out string? basis))
        {
            return null;
        }

        string? scope = null;
        if (root.TryGetProperty("scope", out JsonElement element))
        {
            if (element.ValueKind is not JsonValueKind.String)
            {
                return null;
            }

            scope = element.GetString();
        }

        return line with { Key = (screen, command, addr, scope), Expect = expect.GetRawText(), Basis = basis };
    }

    // A string key of a line, or null.
    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // A key of a line that holds a string or null; false when it is missing or holds another kind.
    private static bool StringOrNull(JsonElement root, string name, out string? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out JsonElement element) || element.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            return false;
        }

        value = element.GetString();
        return true;
    }

    // Appends lines to the index, rolling it first when they would take it over its cap. A last
    // line cut by a crash gets its end first, so a new line is never glued to it.
    private void Append(string directory, Contents contents, IReadOnlyList<string> lines)
    {
        string path = Path.Combine(directory, FileName);
        byte[] bytes = _utf8.GetBytes(string.Concat(lines.Select(line => line + "\n")));
        if (contents.FromRolled || (contents.Length > 0 && contents.Length + bytes.Length > _maxBytes))
        {
            // An index read from facts.1.jsonl gets its kept lines back under its own name first.
            Roll(directory, contents);
            contents = ReadFile(path);
        }

        ParkFile.RefuseLinkOrOther(path);
        FileStreamOptions options = new()
        {
            Mode = FileMode.Append,
            Access = FileAccess.Write,
            Share = FileShare.Read,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream stream = new(path, options);
        if (!contents.EndsWithNewline)
        {
            stream.WriteByte((byte)'\n');
        }

        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // The roll of the index: a new file with the kept lines, made for the user alone; a copy of
    // the old file becomes facts.1.jsonl (the generation before goes); then the new file takes
    // the index's name in one rename over it. facts.jsonl is there with its lines at every
    // instant; a crash leaves at most a temp file, swept under the lock.
    private static void Roll(string directory, Contents contents)
    {
        string path = Path.Combine(directory, FileName);
        string rolled = Path.Combine(directory, RolledName);
        string? temp = TempName(directory, FileName);
        string? copy = null;
        try
        {
            using (FileStream stream = new(temp, ParkFile.CreateNewOptions()))
            {
                stream.Write(_utf8.GetBytes(string.Concat(contents.Kept().Select(line => line.Text + "\n"))));
                stream.Flush(flushToDisk: true);
            }

            ParkFile.RefuseLinkOrOther(rolled);
            if (File.Exists(path))
            {
                copy = TempName(directory, RolledName);
                using (FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream target = new(copy, ParkFile.CreateNewOptions()))
                {
                    source.CopyTo(target);
                    target.Flush(flushToDisk: true);
                }

                File.Move(copy, rolled, overwrite: true);
                copy = null;
            }

            ParkFile.RefuseLinkOrOther(path);
            File.Move(temp, path, overwrite: true);
            temp = null;
        }
        finally
        {
            foreach (string? left in (string?[])[temp, copy])
            {
                if (left is not null)
                {
                    TryDelete(left);
                }
            }
        }
    }

    // A temp file name of the index folder: a dot file no lookup reads as the index.
    private static string TempName(string directory, string name) =>
        Path.Combine(directory, "." + name + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp");

    // Removes the temp files a crashed roll left; only the holder of the lock makes them, so any
    // that is there under the lock is stale.
    private static void Sweep(string directory)
    {
        foreach (string pattern in (string[])["." + FileName + ".*.tmp", "." + RolledName + ".*.tmp"])
        {
            foreach (string stale in Directory.EnumerateFiles(directory, pattern))
            {
                TryDelete(stale);
            }
        }
    }

    // Deletes a temp file that was not renamed; its name is never read as the index.
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A dot file of its own name: no lookup reads it.
        }
    }

    // The lock of the index, held with no sharing; null when another run held it through the
    // whole wait.
    private async Task<FileStream?> LockAsync(string directory, TimeSpan wait, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, LockName);
        if (ParkFile.IsLink(path))
        {
            throw new IOException("a link stands where the lock of the fact index goes");
        }

        long start = _time.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(path, AskStore.LockOptions());
            }
            catch (IOException exception) when (AskStore.IsHeld(exception))
            {
                if (_time.GetElapsedTime(start) + _lockPoll > wait)
                {
                    return null;
                }
            }

            await Task.Delay(_lockPoll, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    // One fact a check asserts: its step, its key (screen, command, address text, scope), its
    // expectation as the index keeps it, the basis of its premise (null with none).
    internal sealed record Fact(string Step, string Screen, string Command, string Addr, string Expect, string? Basis)
    {
        // The tab and frame the step reads in; null for t1 at top.
        internal string? Scope { get; init; }

        internal (string Screen, string Command, string Addr, string? Scope) Key => (Screen, Command, Addr, Scope);
    }

    // What the lookup found: the flags, the earlier verdict an expect-changed came after (null
    // with none), the time of the first line of the index, its line count and the lines that did
    // not read, and busy or failed when the index could not be read (null when it was).
    internal sealed record Lookup(
        IReadOnlyList<string> Flags, string? ExpectChangedAfter, string? First, int Lines, int Skipped, string? Error)
    {
        internal static Lookup Unread(string error) => new([], ExpectChangedAfter: null, First: null, Lines: 0, Skipped: 0, error);
    }

    // One line that read: its place, its text, its kind and head; a verdict line its verdict
    // and file, and a fact line its key, expectation and basis.
    private sealed record Line(int Number, string Text, string Kind, string Time, string Check, string Run)
    {
        internal string? Verdict { get; init; }

        internal string? File { get; init; }

        internal (string Screen, string Command, string Addr, string? Scope)? Key { get; init; }

        internal string? Expect { get; init; }

        internal string? Basis { get; init; }
    }

    // The index as read: its size, whether it ends with a newline, the count of its lines and of
    // those that did not read, the time of the first line, and the latest lines that matter.
    private sealed class Contents
    {
        private readonly List<Line> _lines = [];

        internal long Length { get; set; }

        internal bool EndsWithNewline { get; set; } = true;

        // Tells whether the lines were read from facts.1.jsonl (the index was missing).
        internal bool FromRolled { get; set; }

        // Tells whether the index was over twice its cap and moved aside unread.
        internal bool MovedAside { get; init; }

        internal int Count { get; set; }

        internal int Skipped { get; set; }

        internal string? First { get; private set; }

        // The latest verdict line of every fact.
        internal Dictionary<(string Screen, string Command, string Addr, string? Scope), Line> Latest { get; } = [];

        // The latest open line of every check id.
        internal Dictionary<string, Line> LatestOpen { get; } = [with(StringComparer.Ordinal)];

        // The runs (check id, run id) a verdict line closed.
        internal HashSet<(string Check, string Run)> Closed { get; } = [];

        internal void Add(Line line)
        {
            _lines.Add(line);
            First ??= line.Time;
            if (line.Kind is OpenKind)
            {
                LatestOpen[line.Check] = line;
                return;
            }

            _ = Closed.Add((line.Check, line.Run));
            if (line.Key is not { } key)
            {
                return;
            }

            Latest[key] = line;
        }

        // The lines a roll keeps, in their order: the latest verdict line of every fact, and the
        // latest open line of a check id whose run no verdict line closed.
        internal IEnumerable<Line> Kept()
        {
            HashSet<int> kept =
            [
                .. Latest.Values.Select(line => line.Number),
                .. LatestOpen.Values.Where(open => !Closed.Contains((open.Check, open.Run))).Select(open => open.Number),
            ];
            return _lines.Where(line => kept.Contains(line.Number));
        }
    }
}
