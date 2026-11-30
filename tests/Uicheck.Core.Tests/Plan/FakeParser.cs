using Uicheck.Core.Plan;

namespace Uicheck.Core.Tests.Plan;

// The parser of the command line, faked: the words after "--" are forwarded; a refused command answers "bad arguments".
internal sealed class FakeParser : IPlanParser
{
    // The words every step was checked with, joined by '|'.
    public List<string> Checked { get; } = [];

    // A predicate over the joined words that refuses the step.
    public Func<string, bool> Refuse { get; init; } = _ => false;

    public string? Check(IReadOnlyList<string> words, out IReadOnlyList<string> args)
    {
        string joined = string.Join('|', words);
        Checked.Add(joined);
        int dash = words.ToList().IndexOf("--");
        args = dash < 0 ? [] : [.. words.Skip(dash + 1)];
        return Refuse(joined) ? "bad arguments" : null;
    }
}
