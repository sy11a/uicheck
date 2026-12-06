using System.Globalization;

namespace Uicheck.Core.Park;

// The net step: the count of the matches, then per listed match the method, the status
// and, when a JSON path was given, the value. URL and size are not asserted. A spilled
// answer asserts the count and the listed matches only.
internal static class NetCall
{
    // The name of the command in the fixed list.
    internal const string Command = "net";

    // The option of a net step that read every tab: a parked test reads the net of its current
    // tab only.
    private const string AllTabs = "--all-tabs";

    // The call of a net step; an answer that cannot be read whole, or that cut a value, refuses
    // the step. A net step that read every tab is skipped. The notes of the tabs at the end of
    // the answer are left out.
    internal static StepCall Of(ParkStep step)
    {
        if (step.Args.Contains(AllTabs, StringComparer.Ordinal))
        {
            return StepCall.Skip;
        }

        if (step.Args.Count is 0)
        {
            return StepCall.Unreadable(step);
        }

        string? path = step.Args.Count > 1 ? step.Args[1] : null;
        // A value the answer cut shows its start only: like a pending request, it is no answer
        // to assert, so the step is refused rather than parked with that start.
        NetReading? reading = NetAnswerReader.Read(TabNoteReader.Without(step.Answer), path);
        if (reading is null || HoldsCut(reading))
        {
            return StepCall.Unreadable(step);
        }

        CallText call = new CallText("ExpectNetAsync").Text(step.Args[0]).TextOrNull(path).Number(reading.Count);
        foreach (NetReading.Match match in reading.Matches)
        {
            CallText expect = new CallText("new NetExpect").Text(match.Method).Number(match.Status);
            if (match.Value is not null)
            {
                _ = expect.Text(match.Value);
            }

            _ = call.Call(expect.Build());
        }

        return StepCall.Of(step, Command, call.Build(), isAssert: true);
    }

    // Tells whether the answer cut the value of a listed match.
    private static bool HoldsCut(NetReading reading) =>
        reading.Matches.Any(match => match.Value is { } value && NetWords.IsCut(value));

    // The line that refuses a range whose first net step would count requests the test never
    // sees: the net of the host held the requests since the last mark, cache clear or restart
    // of the host (an open does not empty it), the net of the test holds those since its first
    // open. A mark or a cache clear in the range before the net step is replayed and empties
    // both; else the steps before the range, back to the last mark or cache clear, must hold
    // no open. Null when the net step can hold.
    internal static string? RangeRefusal(IReadOnlyList<ParkStep> journal, IReadOnlyList<ParkStep> range)
    {
        if (range.Count is 0)
        {
            return null;
        }

        foreach (ParkStep step in range)
        {
            if (MarkCall.IsReset(step))
            {
                return null;
            }

            if (string.Equals(step.Command, Command, StringComparison.Ordinal))
            {
                return OpenBefore(journal, range[0].Number) ? NeedsSteps(step) : null;
            }
        }

        return null;
    }

    // Tells whether an open comes before the step of that number with no mark or cache clear
    // in between.
    private static bool OpenBefore(IReadOnlyList<ParkStep> journal, int number)
    {
        for (int index = journal.Count - 1; index >= 0; index--)
        {
            ParkStep step = journal[index];
            if (step.Number >= number)
            {
                continue;
            }

            if (MarkCall.IsReset(step))
            {
                return false;
            }

            if (string.Equals(step.Command, "open", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // The refusal of a net step that needs the steps before the range.
    private static string NeedsSteps(ParkStep step) =>
        string.Create(CultureInfo.InvariantCulture, $"step {step.Number} net needs the steps since the last mark");
}
