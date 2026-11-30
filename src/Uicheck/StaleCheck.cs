using Uicheck.Core.Output;
using Uicheck.Core.Run;

namespace Uicheck.Cli;

// The end of the stale check of a run: the freshness the run goes on with, or the answer
// that ends it before a build.
internal sealed class StaleCheck
{
    private StaleCheck(RunFreshness fresh, Answer? end)
    {
        Fresh = fresh;
        End = end;
    }

    // The freshness the answer of the run shows.
    internal RunFreshness Fresh { get; }

    // The answer that ends the run before a build; null when the run goes on.
    internal Answer? End { get; }

    // The run goes on with the freshness.
    internal static StaleCheck Passed(RunFreshness fresh) => new(fresh, end: null);

    // The run ends with the answer.
    internal static StaleCheck Ended(Answer end) => new(RunFreshness.Unknown, end);
}
