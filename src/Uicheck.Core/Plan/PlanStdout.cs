using System.Globalization;
using System.Text;
using Uicheck.Core.Output;

namespace Uicheck.Core.Plan;

/// <summary>
/// The stdout of a run (section 3), TAP14-shaped: the summary line (at most 200 characters), then
/// one line per failed or errored step of pre and steps (at most 300 characters each, at most 5),
/// then <c>+N more: &lt;path&gt;</c>; the whole capped by <c>limits.out_chars</c>.
/// </summary>
public static class PlanStdout
{
    /// <summary>
    /// The lines of the stdout of a run.
    /// </summary>
    /// <param name="result">The outcome of the run.</param>
    /// <param name="resultPath">The path of the result file; null when it was not written.</param>
    /// <returns>The lines, the summary first.</returns>
    public static IReadOnlyList<string> Lines(PlanRunResult result, string? resultPath)
    {
        List<StepRecord> nonPass =
            [.. result.Records.Where(record => record.IsMain && record.Status is StepStatus.Fail or StepStatus.Error)];
        List<string> lines = [Summary(result, nonPass, resultPath)];
        int used = lines[0].Length;
        int limit = result.Plan.OutChars;
        string where = resultPath is null ? "result not written" : PageText.LocalPath(resultPath, 200);
        int shown = 0;
        foreach (StepRecord record in nonPass)
        {
            string line = Line(record);
            string more = MoreLine(nonPass.Count - shown - 1, where);
            bool last = shown + 1 == nonPass.Count;
            int need = used + 1 + line.Length + (last ? 0 : 1 + more.Length);
            if (shown >= PlanContract.MaxNonPassLines || need > limit)
            {
                break;
            }

            lines.Add(line);
            used += 1 + line.Length;
            shown++;
        }

        if (shown < nonPass.Count)
        {
            lines.Add(MoreLine(nonPass.Count - shown, where));
        }

        return lines;
    }

    // The summary line: plan <id>: P/T pass F fail (s5 value) [E error] S skip 14.2s exit 1 [W warn] result <path>.
    private static string Summary(PlanRunResult result, List<StepRecord> nonPass, string? resultPath)
    {
        int pass = result.Count(StepStatus.Pass);
        int fail = result.Count(StepStatus.Fail);
        int error = result.Count(StepStatus.Error);
        int skip = result.Count(StepStatus.Skipped);
        int total = pass + fail + error + skip;
        string first = nonPass.Count is 0 ? string.Empty : " (" + nonPass[0].Step.Id + " " + nonPass[0].Why + ")";
        StringBuilder head = new();
        head.Append(CultureInfo.InvariantCulture, $"plan {result.Plan.Id}: {pass}/{total} pass {fail} fail");
        string tail = (error > 0 ? string.Create(CultureInfo.InvariantCulture, $" {error} error") : string.Empty)
            + string.Create(CultureInfo.InvariantCulture, $" {skip} skip {result.Ms / 1000.0:0.0}s exit {result.Exit}")
            + (result.Warnings.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $" {result.Warnings.Count} warn") : string.Empty)
            + (result.Plan.From is { } from ? " from " + from : string.Empty);
        string where = resultPath is null ? " result not written" : " result " + PageText.LocalPath(resultPath, 200);
        string line = head + first + tail + where;
        if (line.Length > PlanContract.MaxSummaryChars && resultPath is not null)
        {
            // A path too long for the line (a Windows path under AppData often is): the name of the
            // file alone, under <state>/<site>/plans/results; the first non-pass step stays.
            where = " result " + PageText.LocalPath(Path.GetFileName(resultPath), 80);
            line = head + first + tail + where;
        }

        if (line.Length > PlanContract.MaxSummaryChars)
        {
            // Still too long: the first non-pass step goes, which the lines below show anyway.
            line = head + tail + where;
        }

        return PageText.CutBetweenCodePoints(line, PlanContract.MaxSummaryChars);
    }

    // One non-pass line: s5 get Document.Status fail value: want "Open" got p"On Hold" 10.0s,
    // then what the ask queue did ("; asked q7"), which is never cut: the answer is.
    private static string Line(StepRecord record)
    {
        string head = record.Step.Id + " " + record.Step.Command
            + (record.Target.Length is 0 ? string.Empty : " " + Own(record.Target, 60))
            + " " + PlanRunner.Status(record.Status) + " " + record.Why + ": ";
        string want = record.Want is null ? string.Empty : "want " + PageText.QuoteOwn(record.Want, 60) + " got ";
        string time = string.Create(CultureInfo.InvariantCulture, $" {record.Ms / 1000.0:0.0}s");
        string suffix = record.AskSuffix ?? string.Empty;
        string answer = record.Answer ?? string.Empty;
        int room = PlanContract.MaxLineChars - head.Length - want.Length - time.Length - suffix.Length;
        if (answer.Length > room)
        {
            answer = PageText.CutBetweenCodePoints(answer, Math.Max(room - 1, 0)) + "…";
        }

        string body = head + want + answer;
        int bodyRoom = PlanContract.MaxLineChars - time.Length - suffix.Length;
        if (suffix.Length > 0 && body.Length > bodyRoom)
        {
            // Still too long with the answer cut away: the rest of the head goes, never the suffix.
            body = PageText.CutBetweenCodePoints(body, Math.Max(bodyRoom - 1, 0)) + "…";
        }

        return body + time + suffix;
    }

    // The line of the non-pass steps the stdout does not show.
    private static string MoreLine(int rest, string where) =>
        string.Create(CultureInfo.InvariantCulture, $"+{rest} more: {where}");

    // The plan's own text as a line shows it: as it is when it is one plain word, quoted otherwise.
    internal static string Own(string text, int max)
    {
        bool plain = text.Length <= max && !text.Any(character => character is ' ' or '"' || char.IsWhiteSpace(character));
        return plain ? text : PageText.QuoteOwn(text, max);
    }
}
