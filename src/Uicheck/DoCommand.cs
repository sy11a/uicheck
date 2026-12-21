using System.CommandLine;
using System.CommandLine.Help;
using System.Globalization;
using System.Text;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The do command: several commands of the browser in one call. Each step is
// one argument that holds a command of the browser with its words, and the steps run in
// order through the path of a single command.
internal static class DoCommand
{
    // The most steps one do command runs.
    internal const int MaxSteps = 20;

    // The line of a do command with no step or with too many of them.
    internal const string TakesSteps = "do takes 1 to 20 steps";

    // The reason of a step whose first word is not a command of the browser, or that is empty.
    internal const string NotBrowser =
        "not a browser command (open get set act press hover tab tabs frame frames dialog mark find tree net errors cache shot map)";

    // The reason of a step with a quote that does not close.
    internal const string UnbalancedQuote = "unbalanced quote";

    // The reason of a step whose words the command it names does not take, or that names
    // its own site or session.
    internal const string BadArguments = "bad arguments";

    // Adds the do command to the root command: the commands of the browser come by name,
    // each with the words it forwards to the host.
    internal static void Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        Argument<string[]> steps = new("steps")
        {
            Description = "The steps: each one argument that holds a command of the browser with its words.",
            Arity = ArgumentArity.ZeroOrMore,
        };
        Command command = new("do") { Description = "Runs several commands of the browser in order, in one call." };
        command.Add(steps);
        command.SetAction(async (result, cancellationToken) =>
            await RunAsync(
                result, rootCommand, site, session, browser, result.GetValue(steps) ?? [], cancellationToken)
                .ConfigureAwait(false));
        rootCommand.Add(command);
    }

    // The words of a step, split the way a POSIX shell splits them: whitespace separates
    // the words, '...' is literal, "..." takes \" and \\, and a backslash outside the
    // quotes takes the next character as it is. Null when a quote does not close.
    internal static string[]? Split(string step)
    {
        List<string> words = [];
        StringBuilder word = new();
        bool inWord = false;
        for (int index = 0; index < step.Length; index++)
        {
            char c = step[index];
            if (char.IsWhiteSpace(c))
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    _ = word.Clear();
                    inWord = false;
                }

                continue;
            }

            inWord = true;
            if (c is '\'' or '"')
            {
                index = ReadQuoted(step, index + 1, c, word);
                if (index < 0)
                {
                    return null;
                }
            }
            else if (c is '\\' && index + 1 < step.Length)
            {
                index++;
                _ = word.Append(step[index]);
            }
            else
            {
                _ = word.Append(c);
            }
        }

        if (inWord)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }

    // The do command: every step is checked before the first one runs, so that a wrong
    // step runs nothing. The steps then run in order, one after the other, through the
    // path of a single command, and the first step that does not answer 0 stops them.
    private static async Task<int> RunAsync(
        ParseResult result,
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser,
        string[] steps,
        CancellationToken cancellationToken)
    {
        if (steps.Length is 0 or > MaxSteps)
        {
            await Console.Out.WriteLineAsync(TakesSteps).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        List<(string Command, string[] Args)> parsed = [];
        foreach (string step in steps)
        {
            // The line names the step by its number alone: the text of a step never
            // reaches the console.
            if (Parse(rootCommand, site, session, browser, step, out string command, out string[] args)
                is { } refusal)
            {
                await Console.Out.WriteLineAsync(string.Create(
                    CultureInfo.InvariantCulture, $"bad step {parsed.Count + 1}: {refusal}")).ConfigureAwait(false);
                return (int)ExitCode.Usage;
            }

            parsed.Add((command, args));
        }

        HostClient? client = await Program.ClientAsync(result, site, session).ConfigureAwait(false);
        if (client is null)
        {
            return (int)ExitCode.Usage;
        }

        for (int index = 0; index < parsed.Count; index++)
        {
            (string command, string[] args) = parsed[index];
            int code = await Program.SendAsync(client, command, args, startIfMissing: true, cancellationToken)
                .ConfigureAwait(false);
            if (code != (int)ExitCode.Ok)
            {
                await Console.Out.WriteLineAsync(string.Create(
                    CultureInfo.InvariantCulture, $"stopped at step {index + 1} of {parsed.Count}"))
                    .ConfigureAwait(false);
                return code;
            }
        }

        return (int)ExitCode.Ok;
    }

    // One step: its words go through the parser of the command line, so that the host gets
    // the very words the single command would forward. Returns the reason the step is
    // refused, or null with the command and the words it forwards.
    private static string? Parse(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser,
        string step,
        out string command,
        out string[] args)
    {
        command = string.Empty;
        args = [];
        string[]? words = Split(step);
        return words is null
            ? UnbalancedQuote
            : ParseWords(rootCommand, site, session, browser, words, out command, out args);
    }

    // The words of one step, already split: they go through the parser of the command line,
    // so that the host gets the very words the single command would forward. The plan run
    // checks its steps here too. Returns the reason the words are refused, or null with the command and the words it forwards.
    internal static string? ParseWords(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser,
        string[] words,
        out string command,
        out string[] args)
    {
        command = string.Empty;
        args = [];

        // Only a command of the browser: the first word is checked before the parser sees
        // the words, so that no other command, directive or option starts the step.
        if (words.Length is 0 || !browser.TryGetValue(words[0], out Func<ParseResult, string[]>? forward))
        {
            return NotBrowser;
        }

        // The site and the session belong to the do command: a step does not name its own.
        // A word that starts with '@' stays a plain word: no response file is read.
        ParseResult parsed = StepCommands.Parse(rootCommand, words);
        if (parsed.Errors.Count > 0 ||
            parsed.Action is HelpAction ||
            !string.Equals(parsed.CommandResult.Command.Name, words[0], StringComparison.Ordinal) ||
            parsed.GetResult(site) is { Implicit: false } ||
            parsed.GetResult(session) is { Implicit: false })
        {
            return BadArguments;
        }

        command = words[0];
        args = forward(parsed);

        // The count of the words of a command of an element is strict: a step with more of
        // them is refused here, before the first step runs. The lookup and the line come
        // from the core, where the commands keep them. The options the commands read out of
        // their words are read out first, the way the host counts: the words a step forwards
        // keep the option words, and the host reads them out of them again.
        string[] counted = command is "shot"
            ? ShotCommand.WithoutOptions(args, out _, out _, out _)
            : Within.WithoutOption(args, out _);
        return ElementCommand.TooManyLine(command, counted.Length);
    }

    // The text of a quote up to its closing quote: '...' is literal, and "..." takes \"
    // and \\. Returns the index of the closing quote, or -1 when the quote does not close.
    private static int ReadQuoted(string step, int start, char quote, StringBuilder word)
    {
        for (int index = start; index < step.Length; index++)
        {
            char c = step[index];
            if (c == quote)
            {
                return index;
            }

            if (quote is '"' && c is '\\' && index + 1 < step.Length && step[index + 1] is '"' or '\\')
            {
                index++;
                c = step[index];
            }

            _ = word.Append(c);
        }

        return -1;
    }
}
