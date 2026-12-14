namespace Uicheck.Cli.Fault.Tests;

// What the engine returns: the agent's exit, its turns (from the transcript), its duration, the artifacts and whether they
// were kept, and the first failed contract (null when all held; the text names the files to look at).
internal sealed record DogfoodResult(int ExitCode, int Turns, TimeSpan Duration, string Artifacts, bool ArtifactsKept, string? Failure)
{
    public bool Passed => Failure is null;
}
