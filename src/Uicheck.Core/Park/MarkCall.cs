namespace Uicheck.Core.Park;

// The mark step: the mark of the host empties the net of the session, so a mark that a net
// step of the range follows is replayed as the reset of the net of the test. A mark that no
// net step follows is skipped: nothing reads what it emptied. A cache clear empties the net
// of the session as a mark does and is replayed the same way: a parked test starts on a
// fresh context, so the reset of the net is the whole effect it has in the test.
internal static class MarkCall
{
    // The name of the command in the fixed list.
    internal const string Command = "mark";

    // The argument of the cache step that clears.
    private const string Clear = "clear";

    // The second argument of the clear that leaves the page on about:blank.
    private const string Blank = "blank";

    // Tells whether the step empties the net of the session: a mark, or a cache clear.
    internal static bool IsReset(ParkStep step) =>
        string.Equals(step.Command, Command, StringComparison.Ordinal) || IsCacheClear(step);

    // The call of a mark or a cache clear step at that index of the steps of the range. The
    // comment names the command of the fixed list; no argument of the step reaches the source.
    internal static StepCall Of(IReadOnlyList<ParkStep> steps, int index)
    {
        string command = IsCacheClear(steps[index]) ? CacheCall.Command : Command;
        for (int later = index + 1; later < steps.Count; later++)
        {
            if (string.Equals(steps[later].Command, NetCall.Command, StringComparison.Ordinal))
            {
                return StepCall.Of(steps[index], command, new CallText("MarkAsync").Build(), isAssert: false);
            }
        }

        return StepCall.Skip;
    }

    // Tells whether the step is a cache clear: a cache step whose arguments are exactly the clear,
    // or the clear and the blank. Both empty the net of the session the same way.
    private static bool IsCacheClear(ParkStep step)
    {
        return string.Equals(step.Command, CacheCall.Command, StringComparison.Ordinal)
            && step.Args is [Clear] or [Clear, Blank];
    }
}
