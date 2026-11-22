using System.CommandLine;

namespace Uicheck.Cli;

// The commands that run several commands of the browser in one call: do (issue #119), plan run
// (docs/cases/0002-execution-contract) and check run (docs/cases/0003-feedback-loop). All check
// their steps with the same parser, and every parse of the command line goes through Parse. The
// plan run and the check run run outside the pipeline of the command line (issue #151): the
// instance keeps them.
internal sealed class StepCommands
{
    private readonly PlanCommand.PlanRunCommand _planRun;
    private readonly CheckCommand.CheckRunCommand _checkRun;

    private StepCommands(PlanCommand.PlanRunCommand planRun, CheckCommand.CheckRunCommand checkRun)
    {
        _planRun = planRun;
        _checkRun = checkRun;
    }

    // Adds do, plan and check to the root command, with the commands of the browser by name.
    internal static StepCommands Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        DoCommand.Add(rootCommand, site, session, browser);
        PlanCommand.PlanRunCommand planRun = PlanCommand.Add(rootCommand, site, session, browser);
        CheckCommand.CheckRunCommand checkRun = CheckCommand.Add(rootCommand, planRun.Parser);

        // The asks a plan run files, and their answers (contract section 5.1).
        AskCommand.Add(rootCommand, site);
        return new StepCommands(planRun, checkRun);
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

    // Tells whether the command line asked for a check run.
    internal bool MatchesCheckRun(ParseResult parseResult) => _checkRun.Matches(parseResult);

    // Runs the check outside the pipeline and waits for its verdict file (CheckCommand.CheckRunCommand).
    internal int RunCheck(ParseResult parseResult) => _checkRun.Run(parseResult);
}
