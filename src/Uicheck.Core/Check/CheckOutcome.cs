namespace Uicheck.Core.Check;

/// <summary>
/// The outcome of a check run or a check report: its exit, its stdout lines and the path of its
/// verdict file.
/// </summary>
public sealed class CheckOutcome
{
    // Starts the outcome of a check run or a report; the controller and the report alone make one.
    internal CheckOutcome(int exit, IReadOnlyList<string> lines, string? verdictPath)
    {
        Exit = exit;
        Lines = lines;
        VerdictPath = verdictPath;
    }

    /// <summary>
    /// The exit code of the check run.
    /// </summary>
    public int Exit { get; }

    /// <summary>
    /// The lines of the stdout: the verdict line first, then the plan's non-pass lines.
    /// </summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>
    /// The path of the verdict file; null when it was not written.
    /// </summary>
    public string? VerdictPath { get; }
}
