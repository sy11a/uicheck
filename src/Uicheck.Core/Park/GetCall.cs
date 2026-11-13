namespace Uicheck.Core.Park;

// The get step: the answer line of the journal is the expected answer, carried whole as one
// literal; the helper compares the answer line of the command to it.
internal static class GetCall
{
    // The name of the command in the fixed list.
    internal const string Command = "get";

    // The call of a get step.
    internal static StepCall Of(ParkStep step)
    {
        if (step.Args.Count is 0)
        {
            return StepCall.Unreadable(step);
        }

        string? call = new CallText("ExpectGetAsync").Text(step.Answer).Texts(step.Args).Build();
        return StepCall.Of(step, Command, call, isAssert: true);
    }
}
