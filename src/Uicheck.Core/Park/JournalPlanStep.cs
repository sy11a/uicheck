namespace Uicheck.Core.Park;

/// <summary>
/// One step of the plan an export builds: the fields of the command, as the words of the
/// line of the journal gave them, and the line of the journal it came from.
/// </summary>
/// <param name="Id">The id of the step, from the number of the line.</param>
/// <param name="Command">The name of the command.</param>
/// <param name="Addr">The address of the command; null when it takes none.</param>
/// <param name="Value">The value of the command; null when it takes none.</param>
/// <param name="Glob">The glob of a net command; null when it takes none.</param>
/// <param name="Path">The path of a net command; null when it takes none.</param>
/// <param name="Src">The provenance of the step: the session and the line of the journal.</param>
public sealed record JournalPlanStep(
    string Id,
    string Command,
    string? Addr,
    string? Value,
    string? Glob,
    string? Path,
    string Src);
