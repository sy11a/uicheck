namespace Uicheck.Cli.Fault.Tests;

// The answer of the first step whose command starts with Prefix (and holds Word, when given) must equal Exact, or match
// Pattern (an unanchored regex): exactly one of the two is set.
internal sealed class AnswerPin
{
    public required string Prefix { get; init; }

    public string? Word { get; init; }

    public string? Exact { get; init; }

    public string? Pattern { get; init; }
}
