using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// The stdout of a check run (section 2.3): line 1, at most 200 characters,
// check <id>: <verdict> [<step> <kind>] reason=<word> attempts=<n> next=<word> [flags=<f>,...] verdict <path>
// (reason= left out where the verdict needs none: verified-pass, verified-mismatch, flaky,
// premise-unconfirmed),
// then the non-pass lines of the plan of the last attempt exactly as plan run prints them (page
// text keeps its p"..." quoting), then one line per evidence shot of the last attempt. The claim
// and the premises never reach the stdout.
internal static class CheckStdout
{
    // The lines of the stdout of a check run.
    internal static IReadOnlyList<string> Lines(
        CompiledCheck check,
        CheckVerdict verdict,
        IReadOnlyList<CheckAttempt> attempts,
        string? verdictPath,
        string? verdictUnwritten,
        string? indexUnclosed = null)
    {
        CheckAttempt last = attempts[^1];
        List<string> lines = [First(check, verdict, attempts.Count, verdictPath)];
        if (last.Result is { } result)
        {
            lines.AddRange(PlanStdout.Lines(result, last.ResultPath).Skip(1));
        }
        else if (last.Failure is { } failure)
        {
            lines.Add("check failed: " + failure);
        }

        // The evidence shots of the last attempt (section 2.9), one line each in the order of
        // the check: evidence <id> <path> tokens=<n>, or evidence <id> failed <reason>.
        foreach (CheckEvidence evidence in check.Evidence)
        {
            CheckShot? shot = last.Shots.FirstOrDefault(taken => ReferenceEquals(taken.Evidence, evidence));
            lines.Add(shot is { Path: { } path }
                ? CheckContract.EvidenceHead + evidence.Id + " " + PageText.LocalPath(path, 160)
                    + " tokens=" + (shot.Tokens ?? 0).ToString(CultureInfo.InvariantCulture)
                : CheckContract.EvidenceHead + evidence.Id + " failed " + (shot?.Failed ?? CheckContract.EvidenceNotRun));
        }

        if (last.ResultUnwritten is { } resultUnwritten)
        {
            lines.Add(resultUnwritten);
        }

        if (verdictUnwritten is not null)
        {
            lines.Add(verdictUnwritten);
        }

        // The verdict lines could not close the open line (its lock stayed taken, the disk
        // failed): the next run of the id will say crashed (review 2, finding 7).
        if (indexUnclosed is not null)
        {
            lines.Add(CheckContract.IndexNotClosed + indexUnclosed);
        }

        return lines;
    }

    // Line 1. The flags of the fact index follow next= as flags=a,b (a pass whose expectation
    // changed says so after its verdict word instead: verified-pass (expect-changed after
    // <earlier verdict>)). A path too long for the line keeps the name of the file alone (under
    // <state>/checks/results); still too long, the flags are cut last-first behind a +n marker
    // (flags=a,+2, then flags=+3); still too long, the step and its kind go, which the lines
    // below show. The verdict word is never cut.
    private static string First(CompiledCheck check, CheckVerdict verdict, int attempts, string? verdictPath)
    {
        string head = "check " + check.Id + ": " + verdict.Verdict;
        List<string> flags = [.. verdict.Flags];
        if (verdict.Verdict is CheckContract.VerifiedPass && verdict.ExpectChangedAfter is { } after)
        {
            head += " (" + CheckContract.FlagExpectChanged + " after " + after + ")";
            _ = flags.Remove(CheckContract.FlagExpectChanged);
        }

        string step = verdict.Step is null ? string.Empty : " " + verdict.Step + " " + verdict.Kind;
        string reason = verdict.Reason is null ? string.Empty : " reason=" + verdict.Reason;
        string tail = reason
            + " attempts=" + attempts.ToString(CultureInfo.InvariantCulture)
            + " next=" + verdict.Next;
        string where = verdictPath is null ? " verdict not written" : " verdict " + PageText.LocalPath(verdictPath, 200);
        int kept = flags.Count;
        string line = head + step + tail + Flags(flags, kept) + where;
        if (line.Length > CheckContract.MaxLineChars && verdictPath is not null)
        {
            where = " verdict " + PageText.LocalPath(Path.GetFileName(verdictPath), 80);
            line = head + step + tail + Flags(flags, kept) + where;
        }

        while (line.Length > CheckContract.MaxLineChars && kept > 0)
        {
            kept--;
            line = head + step + tail + Flags(flags, kept) + where;
        }

        if (line.Length > CheckContract.MaxLineChars)
        {
            line = head + tail + Flags(flags, kept) + where;
        }

        return PageText.CutBetweenCodePoints(line, CheckContract.MaxLineChars);
    }

    // The flags of line 1: the first kept of them, then +n for the ones cut; empty with none.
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
}
