namespace Uicheck.Cli.Fault.Tests;

// The answers of the tool, read from an exported record of the session: a step line (StepPattern, group "command")
// followed by a line that starts with AnswerPrefix.
internal sealed class DogfoodAnswers
{
    public required string ExportFile { get; init; }

    public required IReadOnlyList<string> ExportArgs { get; init; }

    public required string StepPattern { get; init; }

    public required string AnswerPrefix { get; init; }

    public required IReadOnlyList<AnswerPin> Pins { get; init; }
}
