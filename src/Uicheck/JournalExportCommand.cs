using System.CommandLine;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Cli;

// The journal export command: the steps of a session become a Markdown record, and maybe
// a plan to replay. The command runs in the client itself: it reads the files of the state
// alone, and the only word it has with the host is the one that refuses a busy session.
internal static class JournalExportCommand
{
    // The line of a failure the command did not foresee: it never holds the reason.
    internal const string Failed = "export failed";

    // Adds the journal command and its export subcommand to the root command.
    internal static void Add(RootCommand rootCommand, Option<string> site, Option<string> session)
    {
        Option<int?> fromMark = new("--from-mark") { Description = "The first mark of the span of the journal, from 1." };
        Option<int?> toMark = new("--to-mark") { Description = "The last mark of the span of the journal." };
        Option<string> md = new("--md") { Description = "The Markdown record to write.", Required = true };
        Program.NeedsItsValue(md, "--md needs a path");
        Option<string> plan = new("--plan") { Description = "Also writes a plan (uicheck-plan/1) to replay, to this path." };
        Program.NeedsItsValue(plan, "--plan needs a path");

        Command journal = new("journal") { Description = "Works on the journal of a session." };
        Command export = new("export")
        {
            Description = "Writes the steps of a session as a Markdown record, and maybe a plan to replay.",
        };
        export.Add(fromMark);
        export.Add(toMark);
        export.Add(md);
        export.Add(plan);
        journal.Add(export);
        rootCommand.Add(journal);
        export.SetAction(async (result, cancellationToken) =>
            await RunAsync(result, site, session, fromMark, toMark, md, plan, cancellationToken).ConfigureAwait(false));
    }

    // The export command: the last resort catches every failure, so that no word of an
    // exception ever reaches the console.
    private static async Task<int> RunAsync(
        ParseResult result,
        Option<string> site,
        Option<string> session,
        Option<int?> fromMark,
        Option<int?> toMark,
        Option<string> md,
        Option<string> plan,
        CancellationToken cancellationToken)
    {
        Answer answer;
        try
        {
            answer = await ExportAsync(result, site, session, fromMark, toMark, md, plan, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The last resort: the reason of the failure never reaches the console.
            answer = new Answer(Failed, ExitCode.Unavailable);
        }

        await Console.Out.WriteLineAsync(answer.Line).ConfigureAwait(false);
        return (int)answer.Code;
    }

    // The body of the export command: the state directory, the question about a busy
    // session, then the core.
    private static async Task<Answer> ExportAsync(
        ParseResult result,
        Option<string> site,
        Option<string> session,
        Option<int?> fromMark,
        Option<int?> toMark,
        Option<string> md,
        Option<string> plan,
        CancellationToken cancellationToken)
    {
        string siteName = result.GetValue(site) ?? Program.DefaultSite;
        string sessionName = result.GetValue(session) ?? Program.DefaultSession;
        if (!HostSession.IsValidName(sessionName))
        {
            // The name of a session is the name of a directory of the state: a fixed
            // line, and the name itself never reaches the console.
            return new Answer(Program.BadSessionName, ExitCode.Usage);
        }

        string? stateDirectory = Program.StateDirectory(siteName);
        if (stateDirectory is null)
        {
            return new Answer(Program.NoHomeDirectory, ExitCode.Usage);
        }

        HostPaths paths = new(stateDirectory, siteName);

        // The guard runs first: the journal and the pictures live in the state directory
        // of the site, and that directory belongs to the user alone.
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            return new Answer(check.Message, check.Code);
        }

        // A busy session is refused with the answer of the host. No host is started for
        // the question, and a session that no host holds exports at once.
        HostClient client = new(paths, sessionName);
        HostReply reply = await Program
            .SendCapturedAsync(client, "ping", [], startIfMissing: false, cancellationToken)
            .ConfigureAwait(false);
        if (reply.Code is (int)ExitCode.Timeout)
        {
            return new Answer(reply.Line, ExitCode.Timeout);
        }

        JournalExportArguments arguments = new()
        {
            Site = siteName,
            Session = sessionName,
            StateDirectory = paths.StateDirectory,
            JournalPath = Path.Combine(paths.StateDirectory, "journal", HostPaths.SafeName(sessionName) + ".jsonl"),
            FromMark = result.GetValue(fromMark),
            ToMark = result.GetValue(toMark),
            MarkdownPath = result.GetValue(md) ?? string.Empty,
            PlanPath = result.GetValue(plan),
            PlanBuilder = (site, session, steps) => JournalPlanBuilder.Build(site, session, steps),
        };
        return JournalExport.Run(arguments);
    }
}
