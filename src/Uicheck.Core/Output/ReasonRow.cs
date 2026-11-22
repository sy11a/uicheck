namespace Uicheck.Core.Output;

/// <summary>
/// One row of the reason table (docs/cases/0003-feedback-loop, section 2.1): the producer (an
/// answer prefix or suffix and the exit it comes with, or a producer of the judge and the runner),
/// the reason word and its class. A row that is <see cref="CheckOnly"/> names its word inside a
/// check alone: plan run keeps the word it printed before for that answer.
/// </summary>
/// <param name="Producer">The answer prefix or suffix, or the name of the producer.</param>
/// <param name="Match">How the producer meets the answer.</param>
/// <param name="Exit">The exit code the answer comes with; null for any.</param>
/// <param name="Word">The reason word.</param>
/// <param name="Class">The class of the word.</param>
/// <param name="CheckOnly">Tells whether the row holds inside a check alone.</param>
public sealed record ReasonRow(string Producer, ReasonMatch Match, int? Exit, string Word, ReasonClass Class, bool CheckOnly);
