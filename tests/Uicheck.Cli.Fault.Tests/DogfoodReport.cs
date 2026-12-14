namespace Uicheck.Cli.Fault.Tests;

// The shape of the report: a line for each MustContain regex fragment, every MustName word in the prose (the link targets
// cut out), every non-URL link resolves to a file beside the report, and one link ends with RequireLinkExtension.
// LinkPattern has the groups "label" and "target".
internal sealed class DogfoodReport
{
    public required string Glob { get; init; }

    public required IReadOnlyList<string> MustContain { get; init; }

    public required IReadOnlyList<string> MustName { get; init; }

    public required string LinkPattern { get; init; }

    public required string RequireLinkExtension { get; init; }
}
