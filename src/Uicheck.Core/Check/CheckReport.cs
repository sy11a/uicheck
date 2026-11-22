using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

/// <summary>
/// The report of a check (docs/cases/0003-feedback-loop, section 2.7): the latest verdict file of
/// a check id as one fixed block of at most 2,000 characters, and its lint: every seen line is in
/// the journal of its attempt's session within that attempt's own part of it, every path exists,
/// every SHA-256 matches. No model, no page: the verdict file, the result files, the pictures and
/// the journal alone. Page text keeps its <c>p"..."</c> quoting; the author's texts are quoted as
/// the agent's own.
/// </summary>
public static partial class CheckReport
{
    // The most bytes of the part of a journal the lint reads for one attempt.
    private const long MaxJournalBytes = 16L * 1024 * 1024;

    // The most characters of one item of the block: a seen line whole (400) with its head.
    private const int MaxItemChars = 700;

    // The text of a route that read the same server response as the main read.
    private const string SameResponse = ": same server response as the main read";

    // The order the sections are cut in when the block is over its cap, by title.
    private static readonly string[] _cutOrder =
        ["predicted vs seen:", "evidence:", "how verified:", "premises:", "attempts:", "paths:", "unknown:"];

    /// <summary>
    /// Reports the latest verdict of a check id of the site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="id">The id of the check.</param>
    /// <param name="lint">Tells whether the paths, the hashes and the journal are checked again.</param>
    /// <returns>The outcome: exit 0 (and with the lint clean), 1 with lint findings or an unreadable verdict, 2 when no verdict is found.</returns>
    public static CheckOutcome Run(string stateDirectory, string id, bool lint)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(id);
        if (!PlanCompiler.IsPlanId(id))
        {
            return new CheckOutcome((int)ExitCode.Usage, [CheckContract.ReportBadId], verdictPath: null);
        }

        string? path = Latest(stateDirectory, id);
        if (path is null)
        {
            return new CheckOutcome((int)ExitCode.Usage, [CheckContract.ReportNoVerdict + id], verdictPath: null);
        }

        JsonDocument? document = Read(path);
        if (document is null)
        {
            return new CheckOutcome(
                (int)ExitCode.CheckFalse, [CheckContract.ReportUnreadable + PageText.LocalPath(Path.GetFileName(path), 120)], path);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            List<string> lines = [.. Block(root, path)];
            if (!lint)
            {
                return new CheckOutcome((int)ExitCode.Ok, lines, path);
            }

            List<string> findings = [];
            List<string> missing = [];
            Lint(root, stateDirectory, findings, missing);
            lines.AddRange(findings);
            lines.AddRange(missing);
            lines.Add(findings.Count is 0
                ? CheckContract.LintClean
                : CheckContract.LintFindings + findings.Count.ToString(CultureInfo.InvariantCulture));
            return new CheckOutcome(findings.Count is 0 ? (int)ExitCode.Ok : (int)ExitCode.CheckFalse, lines, path);
        }
    }

    // The latest verdict file of the id: <state>/checks/results/<id>-<yyyyMMdd>-<HHmmssfff>-<nonce>.json,
    // the greatest name (the time of the run orders the names); null when there is none.
    private static string? Latest(string stateDirectory, string id)
    {
        string directory = Path.Combine(stateDirectory, "checks", "results");
        try
        {
            if (!Directory.Exists(directory) || ParkFile.IsLink(directory))
            {
                return null;
            }

            return Directory.EnumerateFiles(directory, id + "-*.json")
                .Where(file => Path.GetFileName(file) is var name
                    && name.StartsWith(id + "-", StringComparison.Ordinal)
                    && Stamp.IsMatch(name[(id.Length + 1)..]))
                .Order(StringComparer.Ordinal)
                .LastOrDefault();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The verdict file as JSON: a regular file, never a link, within its cap; null otherwise.
    private static JsonDocument? Read(string path)
    {
        try
        {
            FileInfo info = new(path);
            // A FIFO or a device reads as 0 bytes: it is never opened.
            if (ParkFile.IsLink(path) || info.Length is 0 || info.Length > CheckContract.MaxVerdictBytes)
            {
                return null;
            }

            if (ReadCapped(path, CheckContract.MaxVerdictBytes) is not { } bytes)
            {
                return null;
            }

            JsonDocument document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind is JsonValueKind.Object
                && Text(document.RootElement, "contract") is CheckContract.VerdictContractName)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // The block: the verdict line, then the sections, cut to the cap at fixed places.
    private static IEnumerable<string> Block(JsonElement root, string path)
    {
        List<(string Title, List<string> Items)> sections =
        [
            ("claim: " + PageText.QuoteOwn(Text(root, "claim") ?? string.Empty, 200), []),
            ("premises:", Premises(root)),
            ("predicted vs seen:", Seen(root)),
            ("how verified:", Verified(root)),
            ("attempts:", AttemptLines(root)),
            ("evidence:", EvidenceLines(root)),
            ("unknown:", Unknown(root)),
            ("paths:", Paths(root, path)),
        ];
        string head = Head(root);
        int[] cut = new int[sections.Count];
        while (Length(head, sections, cut) > CheckContract.MaxReportChars && FirstCuttable(sections) is >= 0 and var order)
        {
            int index = sections.FindIndex(section => string.Equals(section.Title, _cutOrder[order], StringComparison.Ordinal));
            sections[index].Items.RemoveAt(sections[index].Items.Count - 1);
            cut[index]++;
        }

        List<string> lines = [head];
        for (int index = 0; index < sections.Count; index++)
        {
            lines.Add(sections[index].Title);
            lines.AddRange(sections[index].Items);
            if (cut[index] > 0)
            {
                lines.Add(Marker(cut[index]));
            }
        }

        // The last resort (never reached with the caps of the items): lines go from the end, the
        // verdict line never.
        while (lines.Count > 1 && lines.Sum(line => line.Length + 1) > CheckContract.MaxReportChars)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    // The index in the cut order of the first section that still has an item to cut; -1 with none.
    private static int FirstCuttable(List<(string Title, List<string> Items)> sections)
    {
        for (int order = 0; order < _cutOrder.Length; order++)
        {
            if (sections.Exists(section => string.Equals(section.Title, _cutOrder[order], StringComparison.Ordinal) && section.Items.Count > 0))
            {
                return order;
            }
        }

        return -1;
    }

    // The characters of the block, each line with its line feed.
    private static int Length(string head, List<(string Title, List<string> Items)> sections, int[] cut)
    {
        int length = head.Length + 1;
        for (int index = 0; index < sections.Count; index++)
        {
            length += sections[index].Title.Length + 1 + sections[index].Items.Sum(item => item.Length + 1);
            length += cut[index] > 0 ? Marker(cut[index]).Length + 1 : 0;
        }

        return length;
    }

    // The line that marks the items cut from the end of a section.
    private static string Marker(int count) => "  …(+" + count.ToString(CultureInfo.InvariantCulture) + " cut)";

    // The verdict line as line 1 of check run has it, without the path (paths says it), at most
    // 200 characters: the flags are cut last-first behind +n, then the step and its kind go.
    private static string Head(JsonElement root)
    {
        string verdict = Flat(Text(root, "verdict") ?? "-", 32);
        string head = "check " + Flat(Text(root, "check") ?? "-", 48) + ": " + verdict;
        List<string> flags = [.. Items(root, "flags").Where(flag => flag.ValueKind is JsonValueKind.String).Select(flag => Flat(flag.GetString(), 120))];
        if (verdict is CheckContract.VerifiedPass && Text(root, "expectChangedAfter") is { } after)
        {
            head += " (" + CheckContract.FlagExpectChanged + " after " + Flat(after, 32) + ")";
            _ = flags.Remove(CheckContract.FlagExpectChanged);
        }

        string step = Text(root, "step") is { } id ? " " + Flat(id, 32) + " " + Flat(Text(root, "kind") ?? "-", 32) : string.Empty;
        string reason = Text(root, "reason") is { } word ? " reason=" + Flat(word, 32) : string.Empty;
        string tail = reason + " attempts=" + Items(root, "attempts").Count().ToString(CultureInfo.InvariantCulture)
            + " next=" + Flat(Text(root, "next") ?? "-", 64);
        int kept = flags.Count;
        string line = head + step + tail + Flags(flags, kept);
        while (line.Length > CheckContract.MaxLineChars && kept > 0)
        {
            kept--;
            line = head + step + tail + Flags(flags, kept);
        }

        if (line.Length > CheckContract.MaxLineChars)
        {
            line = head + tail + Flags(flags, kept);
        }

        return PageText.CutBetweenCodePoints(line, CheckContract.MaxLineChars);
    }

    // The flags of the verdict line: the first kept of them, then +n for the ones cut.
    private static string Flags(List<string> flags, int kept)
    {
        if (flags.Count is 0)
        {
            return string.Empty;
        }

        List<string> shown = [.. flags.Take(kept)];
        if (kept < flags.Count)
        {
            shown.Add("+" + (flags.Count - kept).ToString(CultureInfo.InvariantCulture));
        }

        return " flags=" + string.Join(',', shown);
    }

    // The premises: id, basis, src and text (the author's, quoted as the agent's own).
    private static List<string> Premises(JsonElement root)
    {
        List<string> items = [];
        foreach (JsonElement premise in Items(root, "premises"))
        {
            string src = Text(premise, "src") is { Length: > 0 } given ? Flat(given, 160) : "-";
            items.Add(Item("  " + Flat(Text(premise, "id"), 32) + " " + Flat(Text(premise, "basis"), 16) + " src=" + src + " "
                + PageText.QuoteOwn(Text(premise, "text") ?? string.Empty, 200)));
        }

        return items.Count is 0 ? ["  none"] : items;
    }

    // Predicted vs seen, per judged step of every attempt: its status and why, what it wanted, and
    // the tool's answer line (page text still quoted).
    private static List<string> Seen(JsonElement root)
    {
        List<string> items = [];
        foreach (JsonElement step in Items(root, "steps"))
        {
            string why = Text(step, "why") is { } word ? " " + Flat(word, 32) : string.Empty;
            string basis = Text(step, "premise") is { } premise
                ? " premise=" + Flat(premise, 32) + "/" + Flat(Text(step, "basis") ?? "-", 16)
                : string.Empty;
            items.Add(Item("  " + Flat(Text(step, "id"), 32) + " a" + Whole(step, "attempt") + " " + Flat(Text(step, "status"), 16) + why
                + basis + " want=" + (Text(step, "want") is { } want ? PageText.QuoteOwn(want, PlanContract.MaxWantChars + 20) : "-")
                + " seen=" + Flat(Text(step, "got") ?? "-", PlanContract.MaxAnswerChars)));
        }

        return items.Count is 0 ? ["  none"] : items;
    }

    // How it was verified: each route's step, kind and what it said; net and field read the same
    // server response as the main read.
    private static List<string> Verified(JsonElement root)
    {
        List<string> items = [];
        foreach (JsonElement route in Items(root, "routes"))
        {
            string same = Bool(route, "sameResponse") && Bool(route, "ran") ? SameResponse : string.Empty;
            items.Add(Item("  " + Flat(Text(route, "for"), 32) + " " + Flat(Text(route, "kind"), 16) + " "
                + Flat(Text(route, "note") ?? CheckContract.RouteNotRun, 16) + same));
        }

        return items.Count is 0 ? ["  none: " + CheckContract.SingleRoute] : items;
    }

    // The attempts: number, session, reason, exit, backoff, and a failure or a session left.
    private static List<string> AttemptLines(JsonElement root)
    {
        List<string> items = [];
        foreach (JsonElement attempt in Items(root, "attempts"))
        {
            string failure = Text(attempt, "failure") is { } kind ? " failure=" + Flat(kind, 48) : string.Empty;
            string ended = Bool(attempt, "ended") ? string.Empty : " session-not-ended";
            items.Add(Item("  " + Whole(attempt, "n") + " " + Flat(Text(attempt, "session"), 64)
                + " reason=" + Flat(Text(attempt, "reason") ?? "-", 32) + " exit=" + Whole(attempt, "exit")
                + " wait=" + Whole(attempt, "waitMs") + "ms" + failure + ended));
        }

        return items.Count is 0 ? ["  none"] : items;
    }

    // The evidence pictures: their paths and tokens, or why there is none.
    private static List<string> EvidenceLines(JsonElement root)
    {
        List<string> items = [];
        foreach (JsonElement shot in Items(root, "evidence"))
        {
            string head = "  " + Flat(Text(shot, "id"), 32) + " a" + Whole(shot, "attempt") + " after " + Flat(Text(shot, "step"), 32) + " ";
            items.Add(Item(Text(shot, "path") is { } path
                ? head + PageText.LocalPath(path, 200) + " tokens=" + Whole(shot, "tokens")
                : head + "failed " + Flat(Text(shot, "failed") ?? CheckContract.EvidenceNotSaved, 32)));
        }

        return items.Count is 0 ? ["  none"] : items;
    }

    // What is unknown: what was not verified, the cap, the state a write may have left (with the
    // run's nonce to find it by), and the age of the fact index.
    private static List<string> Unknown(JsonElement root)
    {
        List<string> items = [];
        string verdict = Text(root, "verdict") ?? "-";
        items.Add(verdict is CheckContract.VerifiedPass
            ? "  not verified: what no judged step reads"
            : Item("  not verified: the claim (" + Flat(verdict, 32)
                + (Text(root, "reason") is { } reason ? " reason=" + Flat(reason, 32) : string.Empty) + ")"));
        HashSet<string> routed = [with(StringComparer.Ordinal), .. Items(root, "routes").Select(route => Text(route, "for") ?? string.Empty)];
        List<string> single =
        [
            .. Items(root, "steps")
                .Where(step => Text(step, "want") is not null && Text(step, "id") is { } id && !routed.Contains(id))
                .Select(step => Flat(Text(step, "id"), 32))
                .Distinct(StringComparer.Ordinal),
        ];
        if (single.Count > 0)
        {
            items.Add(Item("  " + CheckContract.SingleRoute + ": " + string.Join(", ", single)));
        }

        if (Value(root, "cap", JsonValueKind.Object) is { } cap)
        {
            items.Add(Item("  cap: " + Flat(Text(cap, "reason"), 32) + " at " + Flat(Text(cap, "step") ?? "-", 32)));
        }

        if (Text(root, "reason") is Reason.Login)
        {
            items.Add("  login: a lost login, a session limit and a drifted probe read the same");
        }

        items.Add(StateLeft(root));
        items.Add(Item("  fact index: first " + Flat(Text(root, "indexFirst") ?? "none", 40) + " lines " + Whole(root, "indexLines")
            + ", keyed by address text"));
        return items;
    }

    // The state a write may have left: the attempts whose writes ran, those whose cleanup passed,
    // and the run's nonce to find what it made.
    private static string StateLeft(JsonElement root)
    {
        List<string> wrote = [.. Items(root, "attempts").Where(attempt => Bool(attempt, "wrote")).Select(attempt => Whole(attempt, "n"))];
        List<string> cleaned =
        [
            .. Items(root, "attempts")
                .Where(attempt => Bool(attempt, "wrote") && Bool(attempt, "cleanupPassed"))
                .Select(attempt => Whole(attempt, "n")),
        ];
        string nonce = Items(root, "attempts").Select(attempt => Text(attempt, "run")).FirstOrDefault(id => id is { Length: > 6 }) is { } run
            ? Flat(run[^PlanContract.NonceChars..], PlanContract.NonceChars)
            : "-";
        return wrote.Count is 0
            ? "  state possibly left: no write ran; nonce=" + nonce
            : Item("  state possibly left: writes ran in attempt " + string.Join(", ", wrote) + " (cleanup passed in "
                + (cleaned.Count is 0 ? "none" : string.Join(", ", cleaned)) + "); nonce=" + nonce);
    }

    // The paths: the verdict file, the check file, the result file of each attempt.
    private static List<string> Paths(JsonElement root, string path)
    {
        List<string> items =
        [
            "  verdict " + PageText.LocalPath(path, 200),
            "  check " + (Text(root, "checkFile") is { } file ? PageText.LocalPath(file, 200) : "-"),
        ];
        foreach (JsonElement attempt in Items(root, "attempts"))
        {
            items.Add("  result a" + Whole(attempt, "n") + " " + (Text(attempt, "result") is { } result ? PageText.LocalPath(result, 200) : "-"));
        }

        return items;
    }

    // The lint (section 2.7): the result files, the evidence pictures and the check file (while it
    // is still there) against their SHA-256; every seen line against the journal of its session
    // within its attempt's part (a line not found is journal-missing, never a finding: journal
    // writes are best-effort).
    private static void Lint(JsonElement root, string stateDirectory, List<string> findings, List<string> missing)
    {
        LintFiles(root, stateDirectory, findings);
        Dictionary<string, HashSet<string>?> journals = [with(StringComparer.Ordinal)];
        LintSteps(root, stateDirectory, journals, missing);
        LintRoutes(root, stateDirectory, journals, missing);
    }

    // The files of the verdict against their SHA-256. The paths are data of the verdict file
    // (review 2, finding 4): a result file is read only under <state>/plans/results, a picture
    // only under <state>/checks/results, each only as a regular file within its cap.
    private static void LintFiles(JsonElement root, string stateDirectory, List<string> findings)
    {
        string results = Path.Combine(stateDirectory, "plans", "results");
        foreach (JsonElement attempt in Items(root, "attempts"))
        {
            if (Text(attempt, "result") is { } result)
            {
                Hash(new("result", results, PlanContract.MaxResultBytes, MustExist: true, stateDirectory), result, Text(attempt, "resultSha256"), findings);
            }
        }

        string pictures = Path.Combine(stateDirectory, "checks", "results");
        foreach (JsonElement shot in Items(root, "evidence"))
        {
            if (Text(shot, "path") is { } picture)
            {
                Hash(new("evidence", pictures, CheckContract.MaxEvidenceBytes, MustExist: true, stateDirectory), picture, Text(shot, "sha256"), findings);
            }
        }

        // The check file is checked while it is still there, wherever it is.
        if (Text(root, "checkFile") is not { } file)
        {
            return;
        }

        Hash(new("check", Under: null, CheckContract.MaxCheckBytes, MustExist: false), file, Text(root, "checkSha256"), findings);
    }

    // The seen line of every judged step (a set keeps no value: it is left out) against the
    // journal of its attempt's session, within that attempt's part.
    private static void LintSteps(
        JsonElement root, string stateDirectory, Dictionary<string, HashSet<string>?> journals, List<string> missing)
    {
        foreach (JsonElement step in Items(root, "steps"))
        {
            if (Text(step, "got") is not { } got || Text(step, "cmd") is "set")
            {
                continue;
            }

            string number = Whole(step, "attempt");
            JsonElement? attempt = AttemptOf(root, number);
            HashSet<string>? answers = attempt is { } found
                ? Answers(stateDirectory, Text(found, "session"), Long(found, "journalFrom"), Long(found, "journalTo"), journals)
                : null;
            if (answers?.Contains(got) is not true)
            {
                missing.Add(CheckContract.LintJournalMissing + Flat(Text(step, "id"), 32) + " attempt=" + number);
            }
        }
    }

    // The lines of the reads of every route against the journal of the route's session (the
    // attempt's, or the reopen session's own part).
    private static void LintRoutes(
        JsonElement root, string stateDirectory, Dictionary<string, HashSet<string>?> journals, List<string> missing)
    {
        foreach (JsonElement route in Items(root, "routes"))
        {
            string number = Whole(route, "attempt");
            JsonElement? attempt = AttemptOf(root, number);
            string? session = Text(route, "session");
            bool own = attempt is { } main && !string.Equals(session, Text(main, "session"), StringComparison.Ordinal);
            foreach (JsonElement read in Items(route, "reads"))
            {
                if (Text(read, "line") is not { } line)
                {
                    continue;
                }

                HashSet<string>? answers = attempt is { } found
                    ? Answers(
                        stateDirectory,
                        session,
                        Long(found, own ? "routeJournalFrom" : "journalFrom"),
                        Long(found, own ? "routeJournalTo" : "journalTo"),
                        journals)
                    : null;
                if (answers?.Contains(line) is not true)
                {
                    missing.Add(CheckContract.LintJournalMissing + Flat(Text(read, "id"), 32) + " attempt=" + number);
                }
            }
        }
    }

    // A file against its SHA-256: outside its folder, not a regular file, over its cap, missing
    // (when it must be there) or another hash is a finding. Only a regular file of at least one
    // byte is opened (a FIFO and a device read as 0 bytes), and no more than its cap is read.
    private static void Hash(LintedFile file, string path, string? sha256, List<string> findings)
    {
        string shown = file.Kind + " " + PageText.LocalPath(path, 200);
        string? finding;
        byte[]? bytes = null;
        try
        {
            finding = Refusal(file, path, out string full);
            if (finding is null)
            {
                // What is opened is the checked full path, never the verdict's text (review 3, finding 4).
                bytes = ReadCapped(full, file.MaxBytes);
                finding = bytes is null ? CheckContract.LintTooBig : null;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            finding = CheckContract.LintMissing;
        }

        if (finding is CheckContract.LintMissing && !file.MustExist)
        {
            return;
        }

        if (finding is not null)
        {
            findings.Add(finding + shown);
        }
        else if (bytes is not null && !string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), sha256, StringComparison.Ordinal))
        {
            findings.Add(CheckContract.LintSha256 + shown);
        }
    }

    // Why a path named by the verdict is not read: not its own full form (a "..", a "." or a
    // doubled separator: the kernel would resolve it through a link), outside its folder (or a
    // link on the way from it up to the state directory itself), not a regular file, over its
    // cap, missing; null when it may be read, and then full is what is opened.
    private static string? Refusal(LintedFile file, string path, out string full)
    {
        full = string.Empty;
        if (!Path.IsPathFullyQualified(path))
        {
            return CheckContract.LintOutside;
        }

        string checkedPath = Path.GetFullPath(path);
        if (!string.Equals(checkedPath, path, StringComparison.Ordinal) || Outside(file, checkedPath))
        {
            return CheckContract.LintOutside;
        }

        const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
        FileInfo info = new(checkedPath);
        if (ParkFile.IsLink(checkedPath) || (info.Exists && ((info.Attributes & NotRegular) is not FileAttributes.None || info.Length is 0)))
        {
            return CheckContract.LintNotRegular;
        }

        if (Directory.Exists(checkedPath))
        {
            return CheckContract.LintNotRegular;
        }

        if (!info.Exists)
        {
            return CheckContract.LintMissing;
        }

        if (info.Length > file.MaxBytes)
        {
            return CheckContract.LintTooBig;
        }

        full = checkedPath;
        return null;
    }

    // Tells whether a full path lies outside the folder of its file, or has a link on the way
    // from it up to the state directory itself; a file that may be anywhere is never outside.
    private static bool Outside(LintedFile file, string checkedPath)
    {
        if (file.Under is not { } under)
        {
            return false;
        }

        string root = Path.GetFullPath(under);
        string state = Path.TrimEndingDirectorySeparator(Path.GetFullPath(file.State ?? under));
        if (!checkedPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || !root.StartsWith(state, StringComparison.Ordinal))
        {
            return true;
        }

        for (string? folder = Path.GetDirectoryName(checkedPath); folder is not null && folder.Length >= state.Length; folder = Path.GetDirectoryName(folder))
        {
            if (ParkFile.IsLink(folder))
            {
                return true;
            }
        }

        return false;
    }

    // The bytes of a regular file, at most its cap read; null when it holds more.
    private static byte[]? ReadCapped(string path, long max)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] buffer = new byte[max + 1];
        int read = 0;
        while (read < buffer.Length && stream.Read(buffer, read, buffer.Length - read) is > 0 and var count)
        {
            read += count;
        }

        return read > max ? null : buffer[..read];
    }

    // A file the lint reads: its kind, the folder it must be under (null: anywhere), its cap,
    // whether its absence is a finding, and the state directory the link walk goes up to (null:
    // only up to the folder).
    private readonly record struct LintedFile(string Kind, string? Under, long MaxBytes, bool MustExist, string? State = null);

    // The attempt of a number; null when there is none.
    private static JsonElement? AttemptOf(JsonElement root, string number)
    {
        foreach (JsonElement attempt in Items(root, "attempts"))
        {
            if (Whole(attempt, "n") == number)
            {
                return attempt;
            }
        }

        return null;
    }

    // The answers of the journal of a session between two byte offsets (one attempt's part), as
    // the verdict file cuts them (a journal now shorter than the part, up to its end); null when
    // the part cannot be read (no offsets, a link, over its cap).
    private static HashSet<string>? Answers(
        string stateDirectory, string? session, long? from, long? to, Dictionary<string, HashSet<string>?> read)
    {
        if (session is null || !Host.HostSession.IsValidName(session) || from is not { } start || to is not { } end || start < 0 || end < start
            || end - start > MaxJournalBytes)
        {
            return null;
        }

        string key = session + "\n" + start.ToString(CultureInfo.InvariantCulture) + "\n" + end.ToString(CultureInfo.InvariantCulture);
        if (read.TryGetValue(key, out HashSet<string>? known))
        {
            return known;
        }

        HashSet<string>? answers = null;
        if (Part(CheckContract.JournalPath(stateDirectory, session), start, end) is { } part)
        {
            answers = [with(StringComparer.Ordinal)];
            foreach (string line in part.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (JournalAnswer(line) is { } answer)
                {
                    _ = answers.Add(PlanResultFile.Cut(answer, PlanContract.MaxAnswerChars));
                }
            }
        }

        read[key] = answers;
        return answers;
    }

    // The text of a journal between two byte offsets, cut at its end when it is now shorter; null
    // when the journal is not there or is a link.
    private static string? Part(string path, long start, long end)
    {
        try
        {
            if (ParkFile.IsLink(path) || !File.Exists(path))
            {
                return null;
            }

            // A journal now shorter than the part is read up to its end: only the lines that are
            // gone are then missing (bytes before the start, an earlier run's, are never read).
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long stop = Math.Min(end, stream.Length);
            if (stop <= start)
            {
                return string.Empty;
            }

            byte[] bytes = new byte[stop - start];
            stream.Position = start;
            stream.ReadExactly(bytes);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // The answer of one line of the journal; null when the line is not one.
    private static string? JournalAnswer(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind is JsonValueKind.Object ? Text(document.RootElement, "answer") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // An item of the block within its cap.
    private static string Item(string text) => PlanResultFile.Cut(text, MaxItemChars);

    // A text of the verdict file as the block may show it: one line (a character that could break
    // or hide it is a '?'), cut to its cap; "-" for none.
    private static string Flat(string? text, int max)
    {
        if (text is null)
        {
            return "-";
        }

        StringBuilder flat = new(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            bool plain = category is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);
            _ = plain ? flat.Append(rune.ToString()) : flat.Append('?');
        }

        return PlanResultFile.Cut(flat.ToString(), max);
    }

    // A value of an object by its name and its kind; null when it is not there or of another kind.
    private static JsonElement? Value(JsonElement element, string name, JsonValueKind kind)
    {
        return element.ValueKind is JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == kind
            ? value
            : null;
    }

    // A string of an object; null when it is not there or not a string.
    private static string? Text(JsonElement element, string name) => Value(element, name, JsonValueKind.String)?.GetString();

    // A whole number of an object; null when it is not there or not one.
    private static long? Long(JsonElement element, string name) =>
        Value(element, name, JsonValueKind.Number) is { } value && value.TryGetInt64(out long number) ? number : null;

    // A whole number of an object as the block shows it; "-" for none.
    private static string Whole(JsonElement element, string name) =>
        Long(element, name) is { } number ? number.ToString(CultureInfo.InvariantCulture) : "-";

    // A flag of an object: true only when it is true.
    private static bool Bool(JsonElement element, string name) => Value(element, name, JsonValueKind.True) is not null;

    // The items of an array of an object; none when it is not there or not an array.
    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        Value(element, name, JsonValueKind.Array) is { } value ? value.EnumerateArray() : [];

    // The part of a verdict file name after "<id>-": the time of the run and its nonce.
    [GeneratedRegex(@"^[0-9]{8}-[0-9]{9}-[a-z0-9]+\.json$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Stamp { get; }
}
