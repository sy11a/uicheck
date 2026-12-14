namespace Uicheck.Cli.Fault.Tests;

// The plan the agent exports (a file in the work directory) and the arguments that run it, which must exit 0.
internal sealed class DogfoodPlan
{
    public required string File { get; init; }

    public required IReadOnlyList<string> RunArgs { get; init; }
}
