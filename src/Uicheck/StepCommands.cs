using System.CommandLine;

namespace Uicheck.Cli;

// The commands that run several commands of the browser in one call: do (issue #119) and plan
// run (docs/cases/0002-execution-contract). Both check their steps with the same parser.
internal static class StepCommands
{
    // Adds do and plan to the root command, with the commands of the browser by name.
    internal static void Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        DoCommand.Add(rootCommand, site, session, browser);
        PlanCommand.Add(rootCommand, site, session, browser);

        // The asks a plan run files, and their answers (contract section 5.1).
        AskCommand.Add(rootCommand, site);
    }
}
