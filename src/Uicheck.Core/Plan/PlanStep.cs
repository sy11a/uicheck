namespace Uicheck.Core.Plan;

// One step of a plan, after the validation: the command of the allow-list, its fields with the
// placeholders filled in, and the words the parser of the command line forwards to the host.
internal sealed class PlanStep
{
    internal string Id { get; init; } = string.Empty;

    internal PlanPhase Phase { get; init; }

    internal string Command { get; init; } = string.Empty;

    internal string? Addr { get; set; }

    internal string? Value { get; set; }

    internal string? Glob { get; set; }

    internal string? Path { get; set; }

    internal PlanExpect Expect { get; set; } = PlanExpect.None;

    internal string? Src { get; init; }

    // The step keeps its answer in the result file even when it passes.
    internal bool Keep { get; init; }

    // The words the host gets, as the parser of the command line forwards them.
    internal string[] Args { get; set; } = [];

    // Tells whether the step only reads.
    internal bool IsRead => PlanContract.Reads.Contains(Command, StringComparer.Ordinal);

    // The words of the step as a command line: the command, then "--" and the fields, so no
    // field is ever read as an option.
    internal string[] Words()
    {
        List<string> fields = [];
        switch (Command)
        {
            case "net":
                {
                    fields.Add(Glob!);
                    if (Path is not null)
                    {
                        fields.Add(Path);
                    }

                    break;
                }

            case "find":
                {
                    fields.Add(Value!);
                    break;
                }

            case "set":
                {
                    fields.Add(Addr!);
                    fields.Add(Value!);
                    break;
                }

            default:
                {
                    if (Addr is not null)
                    {
                        fields.Add(Addr);
                    }

                    break;
                }
        }

        return fields.Count is 0 ? [Command] : [Command, "--", .. fields];
    }
}
