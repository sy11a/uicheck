namespace Uicheck.Core.Park;

// The get step: the answer line of the journal, without the notes of the tabs at its end, is
// the expected answer, carried whole as one literal; the helper compares the answer line of the
// command to it.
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

        // The answer is the value of the element alone, never the address: a ref replaced by
        // its locator keeps the expected answer of the step.
        IReadOnlyList<string>? args = RefAddress.Args(step);
        if (args is null)
        {
            return StepCall.NoLocator(step);
        }

        // The notes of the tabs at the end of the answer are the session's, not the value's.
        string? call = new CallText("ExpectGetAsync").Text(TabNoteReader.Without(step.Answer)).Texts(args).Build();
        return StepCall.Of(step, Command, call, isAssert: true);
    }
}
