using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// The verdict file uicheck-verdict/1 of a check run (docs/cases/0003-feedback-loop, section 2.7):
// <state>/checks/results/<id>-<ts>.json, made new for the user alone, at most 64 KB. It holds
// the claim and the premises (their only echo besides the report), the verdict, per attempt the
// plan's result file with its SHA-256 and its backoff, per judged step want (on a pass too), got
// (page text still quoted), polls and waited ms, per verify route its kind and its last run, the
// flags of the fact index and its age, the triage steps taken, and the notes of write-ran, flaky
// and verified-mismatch. When the
// cap is reached, trailing passing step records go first, then the rest, and the file says how many.
internal static class VerdictFile
{
    // Writes the verdict file under the state directory of the site.
    internal static string? Write(
        string stateDirectory,
        CompiledCheck check,
        CheckVerdict verdict,
        IReadOnlyList<CheckAttempt> attempts,
        FactIndex.Lookup facts,
        out string? path)
    {
        string name = Stem(check) + ".json";
        byte[] bytes = Bytes(check, verdict, attempts, facts);
        if (bytes.Length > CheckContract.MaxVerdictBytes)
        {
            // Over its cap with every cut made: check report could not read it, so it is not written.
            path = null;
            return CheckContract.VerdictOverCap;
        }

        return PlanResultFile.WriteNew(stateDirectory, "checks", name, bytes, "verdict", out path);
    }

    // The name of the verdict file of a check run without its .json: <id>-<ts> (the directory
    // of its evidence pictures, section 2.9).
    internal static string Stem(CompiledCheck check) => check.Id + "-" + check.Plan.RunId["r-".Length..];

    // The JSON of the verdict, within its cap.
    internal static byte[] Bytes(CompiledCheck check, CheckVerdict verdict, IReadOnlyList<CheckAttempt> attempts, FactIndex.Lookup facts)
    {
        List<(CheckAttempt Attempt, StepRecord Record)> kept =
        [
            .. attempts.SelectMany(attempt => (attempt.Result?.Records ?? [])
                .Where(record => record.IsMain && (CheckValidator.IsJudged(record.Step) || record.Status is not StepStatus.Pass))
                .Select(record => (attempt, record))),
        ];
        int dropped = 0;
        byte[] bytes = Serialize(check, verdict, attempts, facts, kept, dropped, RouteCut.None);
        while (bytes.Length > CheckContract.MaxVerdictBytes && kept.Count > 0)
        {
            int index = kept.FindLastIndex(item => item.Record.Status is StepStatus.Pass);
            kept.RemoveAt(index >= 0 ? index : kept.Count - 1);
            dropped++;
            bytes = Serialize(check, verdict, attempts, facts, kept, dropped, RouteCut.None);
        }

        // The steps gone and still over (a page of non-ASCII text escapes to 6 bytes a character):
        // the lines of the route reads go, then the reads (review 2, finding 9).
        for (RouteCut cut = RouteCut.Lines; bytes.Length > CheckContract.MaxVerdictBytes && cut <= RouteCut.Reads; cut++)
        {
            bytes = Serialize(check, verdict, attempts, facts, kept, dropped, cut);
        }

        return bytes;
    }

    // What of the route reads is cut to fit the cap: nothing, the line of every read, every read.
    private enum RouteCut
    {
        None,
        Lines,
        Reads,
    }

    // The JSON of the verdict with the kept step records.
    private static byte[] Serialize(
        CompiledCheck check,
        CheckVerdict verdict,
        IReadOnlyList<CheckAttempt> attempts,
        FactIndex.Lookup facts,
        List<(CheckAttempt Attempt, StepRecord Record)> steps,
        int dropped,
        RouteCut cut)
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            json.WriteString("contract", CheckContract.VerdictContractName);
            json.WriteString("check", check.Id);
            json.WriteString("checkSha256", check.Sha256);
            NullableString(json, "checkFile", check.File);
            json.WriteString("site", check.Site);
            json.WriteString("claim", check.Claim);
            NullableString(json, "build", check.Build);
            Premises(json, check);
            json.WriteString("verdict", verdict.Verdict);
            NullableString(json, "reason", verdict.Reason);
            json.WriteString("next", verdict.Next);
            json.WriteNumber("exit", verdict.Exit);
            NullableString(json, "step", verdict.Step);
            NullableString(json, "kind", verdict.Kind);
            Cap(json, check);
            Flags(json, verdict);
            Index(json, facts);
            Attempts(json, attempts);
            Leftovers(json, verdict);
            Truncated(json, dropped, cut);

            json.WriteStartArray("steps");
            foreach ((CheckAttempt attempt, StepRecord record) in steps)
            {
                Step(json, check, attempt, record);
            }

            json.WriteEndArray();
            Routes(json, check, attempts, cut);
            json.WriteStartArray("triage");
            foreach (string taken in verdict.Triage)
            {
                json.WriteStringValue(taken);
            }

            json.WriteEndArray();
            Evidence(json, check, attempts);
            Notes(json, verdict);
            json.WriteEndObject();
        }

        return memory.ToArray();
    }

    // The sessions of an earlier run the sweep before attempt 1 could not end (review 2, finding 10).
    private static void Leftovers(Utf8JsonWriter json, CheckVerdict verdict)
    {
        json.WriteStartArray("leftovers");
        foreach (string session in verdict.Leftovers)
        {
            json.WriteStringValue(session);
        }

        json.WriteEndArray();
    }

    // What was cut to fit the cap: the step records dropped, and the route reads' lines or reads.
    private static void Truncated(Utf8JsonWriter json, int dropped, RouteCut cut)
    {
        if (dropped is 0 && cut is RouteCut.None)
        {
            return;
        }

        json.WriteStartObject("truncated");
        json.WriteNumber("steps", dropped);
        if (cut is not RouteCut.None)
        {
            json.WriteString("routes", cut is RouteCut.Lines ? "lines" : "reads");
        }

        json.WriteEndObject();
    }

    // The notes of the verdict: the write that stopped a rerun, the two runs of a flaky step, the
    // two sides of a stable mismatch; null when the verdict has none.
    private static void Notes(Utf8JsonWriter json, CheckVerdict verdict)
    {
        if (verdict.Write is { } write)
        {
            json.WriteStartObject("write");
            json.WriteNumber("attempt", write.Attempt);
            json.WriteString("step", write.Step);
            json.WriteString("cmd", write.Command);
            json.WriteString("status", write.Status);
            NullableString(json, "readStep", write.ReadStep);
            NullableString(json, "read", write.ReadAnswer is null ? null : PlanResultFile.Cut(write.ReadAnswer, PlanContract.MaxAnswerChars));
            json.WriteEndObject();
        }
        else
        {
            json.WriteNull("write");
        }

        if (verdict.Flaky is { } flaky)
        {
            json.WriteStartObject("flaky");
            json.WriteString("step", flaky.Step);
            json.WriteNumber("failing", flaky.Failing);
            json.WriteNumber("passing", flaky.Passing);
            json.WriteNumber("polls", flaky.Polls);
            json.WriteNumber("waitedMs", flaky.WaitedMs);
            json.WriteBoolean("ranOut", flaky.RanOut);
            json.WriteEndObject();
        }
        else
        {
            json.WriteNull("flaky");
        }

        if (verdict.Mismatch is { } mismatch)
        {
            json.WriteStartObject("mismatch");
            json.WriteString("step", mismatch.Step);
            NullableString(json, "want", mismatch.Want is null ? null : PlanResultFile.Cut(mismatch.Want, PlanContract.MaxWantChars));
            NullableString(json, "got", mismatch.Got is null ? null : PlanResultFile.Cut(mismatch.Got, PlanContract.MaxAnswerChars));
            NullableString(json, "premise", mismatch.Premise);
            NullableString(json, "basis", mismatch.Basis);
            NullableString(json, "src", mismatch.Src);
            json.WriteEndObject();
        }
        else
        {
            json.WriteNull("mismatch");
        }
    }

    // The flags of the fact index, and the earlier verdict of a changed expectation.
    private static void Flags(Utf8JsonWriter json, CheckVerdict verdict)
    {
        json.WriteStartArray("flags");
        foreach (string flag in verdict.Flags)
        {
            json.WriteStringValue(flag);
        }

        json.WriteEndArray();
        NullableString(json, "expectChangedAfter", verdict.ExpectChangedAfter);
    }

    // The premises, as the check gives them.
    private static void Premises(Utf8JsonWriter json, CompiledCheck check)
    {
        json.WriteStartArray("premises");
        foreach (CheckPremise premise in check.Premises)
        {
            json.WriteStartObject();
            json.WriteString("id", premise.Id);
            json.WriteString("text", premise.Text);
            json.WriteString("basis", premise.Basis);
            json.WriteString("src", premise.Src);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // The cap of the best verdict, or null.
    private static void Cap(Utf8JsonWriter json, CompiledCheck check)
    {
        if (check.Cap is null)
        {
            json.WriteNull("cap");
            return;
        }

        json.WriteStartObject("cap");
        json.WriteString("reason", check.Cap);
        NullableString(json, "step", check.CapStep);
        json.WriteEndObject();
    }

    // The attempts: session, run, result file and its SHA-256, exit and reason of each.
    private static void Attempts(Utf8JsonWriter json, IReadOnlyList<CheckAttempt> attempts)
    {
        json.WriteStartArray("attempts");
        foreach (CheckAttempt attempt in attempts)
        {
            json.WriteStartObject();
            json.WriteNumber("n", attempt.Number);
            json.WriteString("session", attempt.Session);
            NullableString(json, "run", attempt.Result?.Plan.RunId);
            NullableString(json, "result", attempt.ResultPath);
            NullableString(json, "resultSha256", attempt.ResultSha256);
            if (attempt.Result is { } result)
            {
                json.WriteNumber("exit", result.Exit);
            }
            else
            {
                json.WriteNull("exit");
            }

            NullableString(json, "reason", attempt.NotStarted ? Reason.Busy : attempt.FirstNonPass?.Why);
            NullableString(json, "failure", attempt.Failure);
            json.WriteBoolean("started", !attempt.NotStarted);
            json.WriteNumber("waitMs", attempt.WaitMs);
            json.WriteBoolean("ended", attempt.Ended);
            json.WriteBoolean("wrote", attempt.LastWrite is not null);
            json.WriteBoolean("cleanupPassed", attempt.CleanupPassed);
            NullableWhole(json, "journalFrom", attempt.JournalFrom);
            NullableWhole(json, "journalTo", attempt.JournalTo);
            NullableWhole(json, "routeJournalFrom", attempt.RouteJournalFrom);
            NullableWhole(json, "routeJournalTo", attempt.RouteJournalTo);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // One judged step: what it expected, what the tool answered (page text still quoted).
    private static void Step(Utf8JsonWriter json, CompiledCheck check, CheckAttempt attempt, StepRecord record)
    {
        PlanStep step = record.Step;
        json.WriteStartObject();
        json.WriteString("id", step.Id);
        json.WriteNumber("attempt", attempt.Number);
        json.WriteString("phase", PlanRunner.PhaseName(step.Phase));
        json.WriteString("cmd", step.Command);
        json.WriteString("status", PlanRunner.Status(record.Status));
        NullableString(json, "why", record.Why);
        NullableString(json, "premise", step.Premise);
        NullableString(
            json,
            "basis",
            check.Premises.FirstOrDefault(premise => string.Equals(premise.Id, step.Premise, StringComparison.Ordinal))?.Basis);
        Expect(json, step.Expect);
        string? want = record.Want ?? (CheckValidator.IsJudged(step) ? StepJudge.Want(step) : null);
        NullableString(json, "want", want is null ? null : PlanResultFile.Cut(want, PlanContract.MaxWantChars));
        NullableString(json, "got", record.Answer is null ? null : PlanResultFile.Cut(record.Answer, PlanContract.MaxAnswerChars));
        json.WriteNumber("ms", record.Ms);

        // How a within_s wait went (objection 19): the sends, the time from the first to the
        // last answer, and whether the wait ran out with the read still missing.
        json.WriteNumber("polls", record.Polls);
        json.WriteNumber("waitedMs", record.Ms);
        json.WriteBoolean("ranOut", record.RanOut);
        NullableString(json, "src", step.Src);
        json.WriteEndObject();
    }

    // The expectation of a step as the plan wrote it: its keys that are set.
    private static void Expect(Utf8JsonWriter json, PlanExpect expect)
    {
        json.WriteStartObject("expect");
        ExpectKeys(json, expect);
        json.WriteEndObject();
    }

    // The keys of an expectation that are set, in a fixed order (the fact index keeps them too).
    internal static void ExpectKeys(Utf8JsonWriter json, PlanExpect expect)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(expect);
        WholeIf(json, "exit", expect.Exit);
        StringIf(json, "value", expect.Value);
        StringIf(json, "not", expect.Not);
        if (expect.Num is { } num)
        {
            json.WriteNumber("num", num);
            json.WriteNumber("tol", expect.Tol);
        }

        WholeIf(json, "rows", expect.Rows);
        WholeIf(json, "min_rows", expect.MinRows);
        WholeIf(json, "status", expect.Status);
        WholeIf(json, "count", expect.Count);
        WholeIf(json, "min", expect.Min);
        WholeIf(json, "console", expect.Console);
        WholeIf(json, "page", expect.Page);
        StringIf(json, "stale", expect.Stale);
        if (expect.WithinSeconds is not { } within)
        {
            return;
        }

        json.WriteNumber("within_s", within);
    }

    // The fact index as the run found it before its open line (section 2.6): the time of its
    // first line, its line count, the lines that did not read, and busy or failed when it could
    // not be read (it does not survive a delete; the report shows its age).
    private static void Index(Utf8JsonWriter json, FactIndex.Lookup facts)
    {
        NullableString(json, "indexFirst", facts.First);
        json.WriteNumber("indexLines", facts.Lines);
        json.WriteNumber("indexSkipped", facts.Skipped);
        NullableString(json, "indexError", facts.Error);
    }

    // The verify routes: their kind, the step they stand for, their steps, and their last run:
    // the attempt and the session, whether it ran, what it says (agree, differ, miss, or not
    // run), the line of its deciding step, whether it read the same server response as the main
    // read (net and field), and each step's status, why and line (page text still quoted).
    private static void Routes(Utf8JsonWriter json, CompiledCheck check, IReadOnlyList<CheckAttempt> attempts, RouteCut cut)
    {
        json.WriteStartArray("routes");
        foreach (CheckRoute route in check.Routes)
        {
            json.WriteStartObject();
            json.WriteString("for", route.For);
            json.WriteString("kind", route.Kind);
            json.WriteStartArray("steps");
            foreach (PlanStep step in route.Steps)
            {
                json.WriteStringValue(step.Id);
            }

            json.WriteEndArray();
            json.WriteBoolean("sameResponse", route.Kind is not CheckContract.RouteReopen);
            CheckAttempt? attempt = attempts.LastOrDefault(attempt => attempt.Routes.Any(run => ReferenceEquals(run.Route, route)));
            RouteRun(json, attempt, attempt?.Routes.Last(run => ReferenceEquals(run.Route, route)), cut);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // The last run of a route: its attempt, its session, what it says, the line of its deciding
    // step, the end of its own session (reopen), and its reads; "not run" with none.
    private static void RouteRun(Utf8JsonWriter json, CheckAttempt? attempt, CheckRouteRun? run, RouteCut cut)
    {
        json.WriteBoolean("ran", run?.Records.Any(record => record.Status is not StepStatus.Skipped) is true);
        if (attempt is null || run is null)
        {
            json.WriteNull("attempt");
            json.WriteNull("session");
            json.WriteString("note", CheckContract.RouteNotRun);
            json.WriteNull("line");
            json.WriteNull("ended");
            json.WriteStartArray("reads");
            json.WriteEndArray();
            return;
        }

        json.WriteNumber("attempt", attempt.Number);
        json.WriteString("session", run.Session);
        json.WriteString("note", run.Outcome);
        NullableString(json, "line", Line(run.Deciding));
        if (run.Ended is { } ended)
        {
            json.WriteBoolean("ended", ended);
        }
        else
        {
            json.WriteNull("ended");
        }

        json.WriteStartArray("reads");
        foreach (StepRecord record in cut is RouteCut.Reads ? [] : run.Records)
        {
            json.WriteStartObject();
            json.WriteString("id", record.Step.Id);
            json.WriteString("cmd", record.Step.Command);
            json.WriteString("status", PlanRunner.Status(record.Status));
            NullableString(json, "why", record.Why);
            string? want = record.Want ?? StepJudge.Want(record.Step);
            NullableString(json, "want", want is null ? null : PlanResultFile.Cut(want, PlanContract.MaxWantChars));
            NullableString(json, "line", cut is RouteCut.None ? Line(record) : null);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // The answer line of a record, cut to its cap; null when the step did not run.
    private static string? Line(StepRecord? record) =>
        record?.Answer is { } answer ? PlanResultFile.Cut(answer, PlanContract.MaxAnswerChars) : null;

    // The evidence shots (section 2.9): for every attempt, every shot of the check in the order of
    // the check: the picture kept with its SHA-256, bytes, size and tokens; or failed with its
    // reason word (not-run when the attempt never took it). Never a basis of the verdict.
    private static void Evidence(Utf8JsonWriter json, CompiledCheck check, IReadOnlyList<CheckAttempt> attempts)
    {
        json.WriteStartArray("evidence");
        foreach (CheckAttempt attempt in attempts)
        {
            foreach (CheckEvidence evidence in check.Evidence)
            {
                CheckShot? shot = attempt.Shots.FirstOrDefault(taken => ReferenceEquals(taken.Evidence, evidence));
                json.WriteStartObject();
                json.WriteString("id", evidence.Id);
                json.WriteString("step", evidence.After);
                json.WriteString("addr", evidence.Addr);
                json.WriteNumber("attempt", attempt.Number);
                NullableString(json, "path", shot?.Path);
                NullableString(json, "sha256", shot?.Sha256);
                NullableWhole(json, "bytes", shot?.Path is null ? null : shot.Bytes);
                NullableString(json, "size", shot?.Path is null ? null : shot.Size);
                NullableWhole(json, "tokens", shot?.Path is null ? null : shot.Tokens);
                NullableString(json, "failed", shot is null ? CheckContract.EvidenceNotRun : shot.Failed);
                json.WriteEndObject();
            }
        }

        json.WriteEndArray();
    }

    // A whole number, or null.
    private static void NullableWhole(Utf8JsonWriter json, string name, long? value)
    {
        if (value is { } number)
        {
            json.WriteNumber(name, number);
        }
        else
        {
            json.WriteNull(name);
        }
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

    // A string only when it is set.
    private static void StringIf(Utf8JsonWriter json, string name, string? value)
    {
        if (value is null)
        {
            return;
        }

        json.WriteString(name, value);
    }

    // A whole number only when it is set.
    private static void WholeIf(Utf8JsonWriter json, string name, int? value)
    {
        if (value is not { } number)
        {
            return;
        }

        json.WriteNumber(name, number);
    }
}
