namespace Uicheck.Core.Park;

/// <summary>
/// The arguments of the export command, as the command line gave them. Every text here is
/// a user argument: it reaches an answer only through <see cref="Output.PageText"/> or the
/// checks of a name.
/// </summary>
public sealed class JournalExportArguments
{
    /// <summary>
    /// The name of the site.
    /// </summary>
    public required string Site { get; init; }

    /// <summary>
    /// The name of the session the journal belongs to.
    /// </summary>
    public required string Session { get; init; }

    /// <summary>
    /// The state directory of the site.
    /// </summary>
    public required string StateDirectory { get; init; }

    /// <summary>
    /// The path of the journal of the session.
    /// </summary>
    public required string JournalPath { get; init; }

    /// <summary>
    /// The least mark of the span; null for the first line of the journal.
    /// </summary>
    public int? FromMark { get; init; }

    /// <summary>
    /// The greatest mark of the span; null for the last line of the journal.
    /// </summary>
    public int? ToMark { get; init; }

    /// <summary>
    /// The path of the Markdown record; never empty.
    /// </summary>
    public required string MarkdownPath { get; init; }

    /// <summary>
    /// The path of the plan to replay; null when no plan was asked for.
    /// </summary>
    public string? PlanPath { get; init; }

    /// <summary>
    /// The builder of the plan, as the side that owns the contract of the plan gives it;
    /// null when no plan was asked for.
    /// </summary>
    public JournalPlan.Builder? PlanBuilder { get; init; }
}
