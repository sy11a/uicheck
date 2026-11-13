namespace Uicheck.Core.Park;

// The cache step: a fresh page (stale=no) becomes the assert that the page is fresh; any
// other cache step is skipped (an unknown verdict, or cache clear).
internal static class CacheCall
{
    // The name of the command in the fixed list.
    internal const string Command = "cache";

    // The call of a cache step.
    internal static StepCall Of(ParkStep step)
    {
        if (step.Args.Count is not 0 || !IsFresh(step.Answer))
        {
            return StepCall.Skip;
        }

        return StepCall.Of(step, Command, new CallText("ExpectFreshAsync").Build(), isAssert: true);
    }

    // Tells whether the answer says the page is fresh, read the way the cache command
    // writes it: build=<b> page=<b> stale=no, then the timing.
    private static bool IsFresh(string answer)
    {
        AnswerScanner scanner = new(answer);
        return scanner.Take("build=") && Build(scanner)
            && scanner.Take(" page=") && Build(scanner)
            && scanner.Take(" stale=no")
            && (scanner.AtEnd || scanner.Take(" "));
    }

    // Reads one build: a quote of page text, or unknown.
    private static bool Build(AnswerScanner scanner) =>
        scanner.AtQuote ? scanner.Quote() is not null : scanner.Take("unknown");
}
