using System.CommandLine;

namespace Uicheck.Cli;

// The commands that run several commands of the browser in one call: do (issue #119) and plan
// run (docs/cases/0002-execution-contract). Both check their steps with the same parser, and
// every parse of the command line goes through Parse. The plan run runs outside the pipeline of
// the command line (issue #151): the instance keeps it.
internal sealed class StepCommands
{
    private readonly PlanCommand.PlanRunCommand _planRun;

    private StepCommands(PlanCommand.PlanRunCommand planRun) => _planRun = planRun;

    // Adds do and plan to the root command, with the commands of the browser by name.
    internal static StepCommands Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        DoCommand.Add(rootCommand, site, session, browser);
        PlanCommand.PlanRunCommand planRun = PlanCommand.Add(rootCommand, site, session, browser);

        // The asks a plan run files, and their answers (contract section 5.1).
        AskCommand.Add(rootCommand, site);
        return new StepCommands(planRun);
    }

    // Every parse of the command line, the steps of do and of a plan included (issue #148): a word
    // that starts with '@' is a plain word, never the name of a response file whose content would
    // become words of the command line.
    internal static ParseResult Parse(RootCommand rootCommand, IReadOnlyList<string> words) =>
        rootCommand.Parse(words, new ParserConfiguration { ResponseFileTokenReplacer = null });

    // Tells whether the command line asked for a plan run.
    internal bool MatchesPlanRun(ParseResult parseResult) => _planRun.Matches(parseResult);

    // Runs the plan outside the pipeline and waits for its result file (PlanCommand.PlanRunCommand).
    internal int RunPlan(ParseResult parseResult) => _planRun.Run(parseResult);
}
