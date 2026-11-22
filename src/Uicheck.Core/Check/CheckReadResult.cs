namespace Uicheck.Core.Check;

/// <summary>
/// The outcome of the reading of a check file: the compiled check, or the line of its refusal
/// (exit 2, nothing ran).
/// </summary>
public sealed class CheckReadResult
{
    private CheckReadResult(CompiledCheck? check, string? reason)
    {
        Check = check;
        Refusal = reason is null ? null : "check refused: " + reason;
    }

    /// <summary>
    /// The compiled check; null when the check was refused.
    /// </summary>
    public CompiledCheck? Check { get; }

    /// <summary>
    /// The line of the refusal, <c>check refused: &lt;reason&gt;</c>; null when the check passed.
    /// </summary>
    public string? Refusal { get; }

    // A check that passed.
    internal static CheckReadResult Passed(CompiledCheck check) => new(check, reason: null);

    // A check that was refused, with its reason.
    internal static CheckReadResult Refused(string reason) => new(check: null, reason);
}
