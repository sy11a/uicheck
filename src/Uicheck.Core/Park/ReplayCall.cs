namespace Uicheck.Core.Park;

// The open, set, act, press, tab and frame steps: the step is replayed with its arguments, in
// order. The logical address is replayed, never the locator: the layer resolves it again at run
// time.
// A ref is the exception: it names an element of the table of a session, and a parked test
// has none, so the css address of the locator of the journal stands for it (RefAddress).
internal static class ReplayCall
{
    // The call of a replayed step: the helper gets every argument of the step as a text;
    // the first argument of an addressed step is its address.
    internal static StepCall Of(ParkStep step, string command, string method, int needed, bool addressed)
    {
        if (step.Args.Count < needed)
        {
            return StepCall.Unreadable(step);
        }

        IReadOnlyList<string>? args = addressed ? RefAddress.Args(step) : step.Args;
        if (args is null)
        {
            return StepCall.NoLocator(step);
        }

        string? call = new CallText(method).Texts(args).Build();
        return StepCall.Of(step, command, call, isAssert: false);
    }

    // The call of a press step: the key, then the address when the step had one; the key
    // goes first, so the address is the second argument.
    internal static StepCall OfPress(ParkStep step)
    {
        if (step.Args.Count is not (1 or 2))
        {
            return StepCall.Unreadable(step);
        }

        string[] args = [.. step.Args];
        if (args.Length is 2)
        {
            if (RefAddress.Of(step, args[1]) is not { } address)
            {
                return StepCall.NoLocator(step);
            }

            args[1] = address;
        }

        string? call = new CallText("PressAsync").Texts(args).Build();
        return StepCall.Of(step, "press", call, isAssert: false);
    }

    // The call of a tab step: a switch, a new tab or a close, replayed with its words. A tab
    // names no element: the words go as they are.
    internal static StepCall OfTab(ParkStep step)
    {
        if (!TabWords.Fit(step.Args))
        {
            return StepCall.Unreadable(step);
        }

        string? call = new CallText("TabAsync").Texts(step.Args).Build();
        return StepCall.Of(step, "tab", call, isAssert: false);
    }

    // The call of a frame step: the switch of the current frame, replayed with its name. A frame
    // names no element: the name goes as it is.
    internal static StepCall OfFrame(ParkStep step)
    {
        if (!FrameWords.Fit(step.Args))
        {
            return StepCall.Unreadable(step);
        }

        string? call = new CallText("FrameAsync").Texts(step.Args).Build();
        return StepCall.Of(step, "frame", call, isAssert: false);
    }
}
