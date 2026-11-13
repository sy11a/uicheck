namespace Uicheck.Core.Park;

// The open, set and act steps: the step is replayed with its arguments, in order. The
// logical address is replayed, never the locator: the layer resolves it again at run time.
internal static class ReplayCall
{
    // The call of a replayed step: the helper gets every argument of the step as a text.
    internal static StepCall Of(ParkStep step, string command, string method, int needed)
    {
        if (step.Args.Count < needed)
        {
            return StepCall.Unreadable(step);
        }

        string? call = new CallText(method).Texts(step.Args).Build();
        return StepCall.Of(step, command, call, isAssert: false);
    }
}
