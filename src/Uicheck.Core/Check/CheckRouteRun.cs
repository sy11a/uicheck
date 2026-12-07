using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// One run of a second route in an attempt: the route, the records of its steps (a reopen's first
// open included), the session it ran in, and what it says of its fact. A route that could not be
// read is a miss, never a mismatch: a step that answered with no matching request, an address that
// missed, any reason that is no prediction, a step that did not run.
internal sealed class CheckRouteRun
{
    internal CheckRouteRun(CheckRoute route, IReadOnlyList<StepRecord> records, string session)
    {
        Route = route;
        Records = records;
        Session = session;
        Outcome = OutcomeOf(records);
    }

    internal CheckRoute Route { get; }

    internal IReadOnlyList<StepRecord> Records { get; }

    // The session the steps ran in: the attempt's (net, field) or check-<id>-<n>-v (reopen).
    internal string Session { get; }

    // agree, differ or miss (CheckContract.RouteAgree, RouteDiffer, RouteMissed).
    internal string Outcome { get; }

    // Tells whether the own session of a reopen route is gone at its end; null for net and
    // field, which read in the attempt's session (ended with the attempt).
    internal bool? Ended { get; init; }

    // Tells whether the route read the same server response as the main read: true for net and
    // field, which read in the attempt's own session after its main phases.
    internal bool SameResponse => Route.Kind is not CheckContract.RouteReopen;

    // The record that decided the route: its first non-pass, else its last step.
    internal StepRecord? Deciding =>
        Records.FirstOrDefault(record => record.Status is not StepStatus.Pass) ?? (Records.Count is 0 ? null : Records[^1]);

    // What the records of a route say: differ when a step that was read answered other than its
    // expectation; miss when a step could not be read or did not run (or no step ran); agree
    // when every step passed.
    private static string OutcomeOf(IReadOnlyList<StepRecord> records)
    {
        if (records.Count is 0)
        {
            return CheckContract.RouteMissed;
        }

        foreach (StepRecord record in records)
        {
            if (record.Status is StepStatus.Pass)
            {
                continue;
            }

            // The open of a reopen is no read of the fact: its non-pass is a miss. So is a step
            // that met a native dialog no arm answered: the page did something else meanwhile.
            return record.Status is StepStatus.Fail && record.Step.IsRead
                && Reason.ClassOf(record.Why) is ReasonClass.Prediction && record.Why is not Reason.Dialog && WasRead(record)
                ? CheckContract.RouteDiffer
                : CheckContract.RouteMissed;
        }

        return CheckContract.RouteAgree;
    }

    // Tells whether the step read its fact: a net found a matching request whose JSON path is
    // there (not missing, not JSON that is no JSON; a value whose body did not come in leaves no
    // reading), and its answer lists every match (a match that spilled was not seen); a switch of the tab or of the frame never; any other read has an answer.
    private static bool WasRead(StepRecord record)
    {
        if (record.Answer is not { } answer)
        {
            return false;
        }

        PlanStep step = record.Step;
        if (step.Command is "tab" or "frame")
        {
            // A switch of the tab or of the frame reads no fact: it only picks what the next
            // steps read.
            return false;
        }

        if (step.Command is not "net")
        {
            return true;
        }

        NetReading? reading = AnswerReading.Net(AnswerReading.Own(answer, out _), step.Path);
        if (reading is not { Whole: true, Count: > 0, Matches.Count: > 0 })
        {
            return false;
        }

        return step.Path is null || reading.Matches.All(match => match.Value is { } token && !NetWords.IsWord(token));
    }
}
