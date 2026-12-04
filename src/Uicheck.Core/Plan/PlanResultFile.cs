using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The result file <c>uicheck-result/1</c> of a run: <c>&lt;state&gt;/plans/results/&lt;id&gt;-&lt;ts&gt;.json</c>,
/// made new for the user alone, at most 64 KB. A passing step keeps only its id, status and time
/// unless it asks to keep its answer or is evidence; when the cap is reached, trailing passing
/// records go first, then skipped ones, then the rest, in step order, and the file says how many.
/// </summary>
public static class PlanResultFile
{
    // The mode of a directory of the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The head and the tail of the spill of an answer.
    private const string SpillTail = " … (spilled ";

    // The hint of the command that reads a spill, and of its session.
    private const string MoreHint = "; uicheck more ";
    private const string SessionHint = " --session ";

    /// <summary>
    /// Writes the result file of a run under the state directory of its site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="result">The outcome of the run.</param>
    /// <param name="path">The path of the file written; null when it was not written.</param>
    /// <returns>Null when the file was written; the reason it was not otherwise.</returns>
    public static string? Write(string stateDirectory, PlanRunResult result, out string? path) =>
        Write(stateDirectory, result, out path, out _);

    // Writes the result file of a run, and gives the SHA-256 of the bytes written (lower-case hex;
    // null when the file was not written): the verdict of a check names it.
    internal static string? Write(string stateDirectory, PlanRunResult result, out string? path, out string? sha256)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(result);
        byte[] bytes = Bytes(result);
        string name = result.Plan.Id + "-" + result.Plan.RunId["r-".Length..] + ".json";
        string? unwritten = WriteNew(stateDirectory, "plans", name, bytes, "result", out path);
        sha256 = path is null ? null : Convert.ToHexStringLower(SHA256.HashData(bytes));
        return unwritten;
    }

    // Writes a new file of the user alone, <state>/<area>/results/<name>, never over another:
    // the result file of a run and the verdict file of a check. Null when it was written; the
    // line of the reason otherwise ("<label> file not written: <kind>").
    internal static string? WriteNew(
        string stateDirectory, string area, string name, byte[] bytes, string label, out string? path) =>
        WriteNew(stateDirectory, area, folder: null, name, bytes, label, out path);

    // Writes a new file of the user alone, <state>/<area>/results/[<folder>/]<name>, never over
    // another; the folder is made for the user alone (0700) like the others (the evidence
    // pictures of a check run).
    internal static string? WriteNew(
        string stateDirectory, string area, string? folder, string name, byte[] bytes, string label, out string? path)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(bytes);

        // The path is stored (the verdict names its result and pictures, the lint checks each is
        // its own full form): built from the state directory in full form, never a "//", a "/./",
        // a "/../" or a separator at the end. A canonical directory is unchanged.
        stateDirectory = HostPaths.NormaliseStateDirectory(stateDirectory);
        path = null;
        string? temporary = null;
        try
        {
            string directory = Directory(stateDirectory, area);
            directory = Directory(directory, "results");
            if (folder is not null)
            {
                directory = Directory(directory, folder);
            }

            string target = Path.Combine(directory, name);

            // Made new under a random name no lookup reads (never a <id>-*.json), then renamed to
            // the target without overwrite. FileMode.CreateNew straight at the target refuses a
            // link only on Unix (O_CREAT|O_EXCL fails on any link); on Windows CreateFileW
            // CREATE_NEW follows a dangling link and makes its target. So a link (dangling or not)
            // or a reparse point at the target is refused before the rename, and the rename itself
            // never follows nor replaces what stands there: File.Move with overwrite false is
            // MoveFileEx without MOVEFILE_REPLACE_EXISTING on Windows (fails on any existing entry,
            // a link included) and link(2) then unlink(2) on Unix (EEXIST). The random part is 48
            // bits from the system's CSPRNG (as AskStore's names).
            temporary = Path.Combine(
                directory, "." + name + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp");
            using (FileStream stream = new(temporary, ParkFile.CreateNewOptions()))
            {
                stream.Write(bytes);

                // On the disk before the rename: a crash never leaves an empty file under the
                // final name.
                stream.Flush(flushToDisk: true);
            }

            ParkFile.RefuseLinkOrOther(target);
            File.Move(temporary, target, overwrite: false);
            temporary = null;
            path = target;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return label + " file not written: " + exception.GetType().Name;
        }
        finally
        {
            Remove(temporary);
        }
    }

    // Removes the temporary file of a result that was not renamed; quietly.
    private static void Remove(string? temporary)
    {
        if (temporary is null)
        {
            return;
        }

        try
        {
            File.Delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The name is no result file's: a leftover is never read.
        }
    }

    // The JSON of the result, within its cap.
    internal static byte[] Bytes(PlanRunResult result)
    {
        List<StepRecord> kept = [.. result.Records];
        int dropped = 0;
        byte[] bytes = Serialize(result, kept, dropped);
        while (bytes.Length > PlanContract.MaxResultBytes && kept.Count > 0)
        {
            int index = LastIndex(kept, record => record.Status is StepStatus.Pass);
            index = index >= 0 ? index : LastIndex(kept, record => record.Status is StepStatus.Skipped);
            index = index >= 0 ? index : kept.Count - 1;
            kept.RemoveAt(index);
            dropped++;
            bytes = Serialize(result, kept, dropped);
        }

        return bytes;
    }

    // The directory of the user alone under its parent: made when missing, never a link.
    private static string Directory(string parent, string name)
    {
        string path = Path.Combine(parent, name);
        if (ParkFile.IsLink(path))
        {
            throw new IOException("a link stands where the directory of the results goes");
        }

        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(path);
        }
        else
        {
            System.IO.Directory.CreateDirectory(path, OwnerOnlyDirectory);
            File.SetUnixFileMode(path, OwnerOnlyDirectory);
        }

        return path;
    }

    // The JSON of the result with the kept records.
    private static byte[] Serialize(PlanRunResult result, List<StepRecord> records, int dropped)
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            CompiledPlan plan = result.Plan;
            json.WriteStartObject();
            json.WriteString("contract", PlanContract.ResultContractName);
            json.WriteString("plan", plan.Id);
            json.WriteString("planSha256", plan.Sha256);
            json.WriteString("run", plan.RunId);
            json.WriteString("site", plan.Site);
            json.WriteString("session", plan.Session);
            NullableString(json, "from", plan.From);
            NullableString(json, "resumedFrom", plan.ResumedFrom);
            NullableString(json, "build", result.Build);
            NullableString(json, "briefKey", plan.BriefKey);
            json.WriteStartArray("warnings");
            foreach (string warning in result.Warnings)
            {
                json.WriteStringValue(warning);
            }

            json.WriteEndArray();
            json.WriteNumber("exit", result.Exit);
            json.WriteNumber("ms", result.Ms);
            json.WriteStartObject("counts");
            json.WriteNumber("pass", result.Count(StepStatus.Pass));
            json.WriteNumber("fail", result.Count(StepStatus.Fail));
            json.WriteNumber("error", result.Count(StepStatus.Error));
            json.WriteNumber("skipped", result.Count(StepStatus.Skipped));
            json.WriteEndObject();
            if (dropped > 0)
            {
                json.WriteStartObject("truncated");
                json.WriteNumber("steps", dropped);
                json.WriteEndObject();
            }

            json.WriteStartArray("steps");
            foreach (StepRecord record in records)
            {
                Record(json, record);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return memory.ToArray();
    }

    // One record of a step.
    private static void Record(Utf8JsonWriter json, StepRecord record)
    {
        PlanStep step = record.Step;
        json.WriteStartObject();
        json.WriteString("id", step.Id);
        bool brief = record.Status is StepStatus.Pass && !step.Keep && step.Phase is not PlanPhase.Evidence;
        if (brief)
        {
            json.WriteString("status", "pass");
            json.WriteNumber("ms", record.Ms);
            json.WriteEndObject();
            return;
        }

        json.WriteString("phase", PlanRunner.PhaseName(step.Phase));
        json.WriteString("cmd", step.Command);
        json.WriteString("status", PlanRunner.Status(record.Status));
        NullableString(json, "why", record.Why);
        if (record.Status is not StepStatus.Skipped)
        {
            json.WriteNumber("exit", record.Exit ?? 0);
            json.WriteNumber("ms", record.Ms);
            NullableString(json, "answer", record.Answer is null ? null : Cut(record.Answer, PlanContract.MaxAnswerChars));
            NullableString(json, "want", record.Want is null ? null : Cut(record.Want, PlanContract.MaxWantChars));
            NullableString(json, "src", step.Src);
            NullableString(json, "ask", record.Ask);
            NullableString(json, "shot", step.Command is "shot" && record.Exit is 0 ? FirstWord(record.Answer) : null);
            NullableString(json, "spill", Spill(record.Answer));
        }

        json.WriteEndObject();
    }

    // A string, or null.
    private static void NullableString(Utf8JsonWriter json, string name, string? value)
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

    // The text cut to its cap with …(+N).
    internal static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        string kept = PageText.CutBetweenCodePoints(text, max - 12);
        return kept + "…(+" + (text.Length - kept.Length).ToString(CultureInfo.InvariantCulture) + ")";
    }

    // The spill of an answer: "<path>; uicheck more <seq>"; null when the answer did not spill.
    // Only the tail AnswerWriter appends counts: " … (spilled <path>; uicheck more <seq>[ --session <s>])",
    // outside every quote of page or brief text, at the end of the answer: only the notes of the
    // tabs follow it (TabNoteReader). A "(spilled " inside p"..." is page text and never names a
    // spill.
    private static string? Spill(string? answer)
    {
        if (answer is null)
        {
            return null;
        }

        string own = TabNoteReader.Without(answer);
        int at = UnquotedTail(own);
        if (at < 0 || !own.EndsWith(')'))
        {
            return null;
        }

        string rest = own[(at + SpillTail.Length)..^1];
        int more = rest.LastIndexOf(MoreHint, StringComparison.Ordinal);
        if (more <= 0 || rest[..more].Contains('"', StringComparison.Ordinal) || !IsMoreHint(rest[(more + MoreHint.Length)..]))
        {
            return null;
        }

        return Cut(rest, PlanContract.MaxAnswerChars);
    }

    // The index of the last spill tail outside the quotes of page and brief text; -1 when there is
    // none, or when a quote does not close.
    private static int UnquotedTail(string answer)
    {
        int last = -1;
        int index = 0;
        while (index < answer.Length)
        {
            if (index + 1 < answer.Length && answer[index] is 'p' or 'b' && answer[index + 1] is '"')
            {
                index = QuoteEnd(answer, index + 2);
                if (index < 0)
                {
                    return -1;
                }

                continue;
            }

            if (answer.AsSpan(index).StartsWith(SpillTail, StringComparison.Ordinal))
            {
                last = index;
            }

            index++;
        }

        return last;
    }

    // The index after the closing quote of a quote whose body starts at the index; -1 when it does
    // not close. The escapes of the quote are skipped.
    private static int QuoteEnd(string answer, int index)
    {
        while (index < answer.Length)
        {
            if (answer[index] is '"')
            {
                return index + 1;
            }

            index += answer[index] is '\\' ? 2 : 1;
        }

        return -1;
    }

    // Tells whether the text after "; uicheck more " is the sequence of a spill and maybe the hint
    // of its session: <digits>[ --session <name>].
    private static bool IsMoreHint(string hint)
    {
        int space = hint.IndexOf(' ', StringComparison.Ordinal);
        string sequence = space < 0 ? hint : hint[..space];
        if (sequence.Length is 0 || sequence.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        return space < 0 || (hint[space..].StartsWith(SessionHint, StringComparison.Ordinal)
            && HostSession.IsValidName(hint[(space + SessionHint.Length)..]));
    }

    // The first word of an answer: the path of a shot.
    private static string? FirstWord(string? answer)
    {
        if (answer is null)
        {
            return null;
        }

        int space = answer.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? answer : answer[..space];
    }

    // The index of the last item that matches; -1 when none does.
    private static int LastIndex(List<StepRecord> records, Func<StepRecord, bool> match)
    {
        for (int index = records.Count - 1; index >= 0; index--)
        {
            if (match(records[index]))
            {
                return index;
            }
        }

        return -1;
    }
}
