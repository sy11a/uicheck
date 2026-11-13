namespace Uicheck.Core.Park;

// The net step: the count of the matches, then per listed match the method, the status
// and, when a JSON path was given, the value. URL and size are not asserted. A spilled
// answer asserts the count and the listed matches only.
internal static class NetCall
{
    // The name of the command in the fixed list.
    internal const string Command = "net";

    // The call of a net step; an answer that cannot be read whole refuses the step.
    internal static StepCall Of(ParkStep step)
    {
        if (step.Args.Count is 0)
        {
            return StepCall.Unreadable(step);
        }

        string? path = step.Args.Count > 1 ? step.Args[1] : null;
        NetReading? reading = NetAnswerReader.Read(step.Answer, path);
        if (reading is null)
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
}
