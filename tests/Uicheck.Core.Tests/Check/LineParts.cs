namespace Uicheck.Core.Tests.Check;

// Line 1 of a check run in its parts (CheckRunKit.Parse).
internal sealed record LineParts(
    string Id, string Verdict, string? After, string? Step, string? Kind, string? Reason, string Attempts, string Next, string? Flags, string Path)
{
    // The flags of the line, in their order; none without flags=.
    internal string[] FlagList => Flags is null ? [] : Flags.Split(',');
}
