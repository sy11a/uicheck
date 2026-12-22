using System.CommandLine;
using System.Runtime.InteropServices;
using Uicheck.Core.Check;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Cli;

// The check command: check run <file> [--site <name>] and check report <id> [--site <name>]
// [--lint] [--md <file>]. The check is data: it is read and validated whole by the core, its
// plan is compiled by the plan compiler, and its attempts run through the host of the site in the
// sessions check-<id>-<n>, each ended before and after it. Wired as plan run is: outside the
// pipeline of the command line, the signals cancel the run, the files are written before the exit.
internal static class CheckCommand
{
    // The line of a command line that names its own session.
    internal const string OwnSession = "check run takes no --session: the session is check-<id>-<n>";

    // Adds the check command and its run subcommand to the root command.
    internal static CheckRunCommand Add(RootCommand rootCommand, PlanCommand.PlanParser parser)
    {
        Argument<string> file = new("file") { Description = "The check file (uicheck-check/1, at most 64 KB)." };
        Command run = new("run") { Description = "Runs a check: its plan, its verdict file." };
        run.Add(file);
        Argument<string> id = new("id") { Description = "The id of the check." };
        Option<bool> lint = new("--lint") { Description = "Checks the journal lines, the paths and the hashes again." };
        Option<string> md = new("--md") { Description = "Also writes the uncapped Markdown report to this file, with the pictures of the evidence beside it under shots/." };
        Program.NeedsItsValue(md, "--md needs a path");
        Command report = new("report") { Description = "Reports the latest verdict of a check in one block." };
        report.Add(id);
        report.Add(lint);
        report.Add(md);
        report.SetAction(result => RunReport(
            result.GetValue(parser.Site) ?? Program.DefaultSite,
            result.GetValue(id) ?? string.Empty,
            result.GetValue(lint),
            result.GetValue(md)));
        Command check = new("check")
        {
            Description = "Runs a check around a plan and writes its verdict; reports it.",
        };
        check.Add(run);
        check.Add(report);
        rootCommand.Add(check);
        return new CheckRunCommand(run, parser, file);
    }

    // check report <id> [--site <name>] [--lint] [--md <file>]: the block of the latest verdict
    // of the id, then the lint lines, then the line of the md file written when one was asked
    // for. Exit 0 (lint clean), 1 (lint findings, an unreadable verdict), 2 (no verdict for the
    // id, a bad id, a bad md path, an md file not written).
    private static int RunReport(string site, string id, bool lint, string? markdown)
    {
        string? stateDirectory = Program.StateDirectory(site);
        if (stateDirectory is null)
        {
            RunCommand.Say(Program.NoHomeDirectory);
            return (int)ExitCode.Usage;
        }

        // The guard runs first: the verdicts live in the state directory of the site, and that
        // directory belongs to the user alone.
        StateDirectoryCheck guard = StateDirectoryGuard.Prepare(
            stateDirectory, Environment.IsPrivilegedProcess, StateDirectoryOwner.Instance);
        if (!guard.IsReady)
        {
            RunCommand.Say(guard.Message);
            return (int)guard.Code;
        }

        CheckOutcome outcome = CheckReport.Run(stateDirectory, id, lint, markdown);
        foreach (string line in outcome.Lines)
        {
            RunCommand.Say(line);
        }

        return outcome.Exit;
    }

    // The preparation of a check run: its file read and validated, its state directory guarded,
    // before any signal is taken. Null with the exit when it is refused (exit 2) or the state
    // directory is not ready.
    private static PreparedCheck? Prepare(ParseResult result, PlanCommand.PlanParser parser, string file, out int refused)
    {
        refused = (int)ExitCode.Usage;
        if (result.GetResult(parser.Session) is { Implicit: false })
        {
            RunCommand.Say(OwnSession);
            return null;
        }

        byte[]? bytes = PlanCommand.Read(file, CheckContract.MaxCheckBytes, "check", out string? unread);
        if (bytes is null)
        {
            RunCommand.Say("check refused: " + unread);
            return null;
        }

        string? site = result.GetResult(parser.Site) is { Implicit: false } ? result.GetValue(parser.Site) : null;
        CheckReadResult read = CheckJson.Read(bytes, site, TimeProvider.System.GetUtcNow(), parser, file: Path.GetFullPath(file));
        if (read.Check is not { } check)
        {
            RunCommand.Say(read.Refusal ?? string.Empty);
            return null;
        }

        string? stateDirectory = Program.StateDirectory(check.Site);
        if (stateDirectory is null)
        {
            RunCommand.Say(Program.NoHomeDirectory);
            return null;
        }

        // The guard runs first: the results and the verdicts live in the state directory of the
        // site, and that directory belongs to the user alone.
        StateDirectoryCheck guard = StateDirectoryGuard.Prepare(
            stateDirectory, Environment.IsPrivilegedProcess, StateDirectoryOwner.Instance);
        if (!guard.IsReady)
        {
            RunCommand.Say(guard.Message);
            refused = (int)guard.Code;
            return null;
        }

        return new PreparedCheck(stateDirectory, check);
    }

    // The run, then its lines. No exception leaves as a stack trace: a failure nobody foresaw is
    // one fixed line and exit 3. Its text never reaches the console.
    private static async Task<int> RunAndSayAsync(PreparedCheck prepared, CancellationToken cancellationToken)
    {
        CompiledCheck check = prepared.Check;
        HostPaths paths = new(prepared.StateDirectory, check.Site);

        // The asks are the profile's choice: off unless the site says "ask": true.
        IAskStore? asks = PlanCommand.AsksOn(check.Site) ? new AskStore(prepared.StateDirectory, TimeProvider.System) : null;
        CheckOutcome outcome = await CheckController.RunAsync(
                check,
                prepared.StateDirectory,
                session => new CheckSender(new HostClient(paths, session)),
                TimeProvider.System,
                CheckController.DelayOf(TimeProvider.System),
                () => CheckController.RandomJitter(),
                asks,
                cancellationToken)
            .ConfigureAwait(false);
        foreach (string line in outcome.Lines)
        {
            RunCommand.Say(line);
        }

        return outcome.Exit;
    }

    // A check ready to run: its state directory and the check compiled.
    private sealed record PreparedCheck(string StateDirectory, CompiledCheck Check);

    // The run subcommand of the check command: it runs outside the pipeline of the command line,
    // as plan run does, so a signal cancels the run and the verdict is still written.
    internal sealed class CheckRunCommand
    {
        private readonly Command _command;
        private readonly PlanCommand.PlanParser _parser;
        private readonly Argument<string> _file;

        internal CheckRunCommand(Command command, PlanCommand.PlanParser parser, Argument<string> file)
        {
            _command = command;
            _parser = parser;
            _file = file;
        }

        // Tells whether the command line asked for a check run.
        internal bool Matches(ParseResult parseResult) => parseResult.CommandResult?.Command == _command;

        // Prepares the check, then runs it and waits for it, with the signals of plan run.
        internal int Run(ParseResult parseResult)
        {
            PreparedCheck? prepared;
            int refused;
            try
            {
                prepared = Prepare(parseResult, _parser, parseResult.GetValue(_file)!, out refused);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // The last resort: no stack trace, the name of the failure alone. Exit 1: 3 is
                // a blocked verdict alone.
                RunCommand.Say("check failed: " + exception.GetType().Name);
                return (int)ExitCode.CheckFalse;
            }

            if (prepared is null)
            {
                return refused;
            }

            using CancellationTokenSource stop = new();
            List<PosixSignalRegistration> signals = RunCommand.TakeSignals(stop);
            try
            {
                using ManualResetEventSlim finished = new();
                int code = (int)ExitCode.CheckFalse;
                _ = Task.Run(
                    async () =>
                    {
                        try
                        {
                            code = await RunAndSayAsync(prepared, stop.Token).ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        {
                            // The last resort: no stack trace, the name of the failure alone.
                            RunCommand.Say("check failed: " + exception.GetType().Name);
                            code = (int)ExitCode.CheckFalse;
                        }
                        finally
                        {
                            finished.Set();
                        }
                    },
                    CancellationToken.None);

                finished.Wait(CancellationToken.None);
                return code;
            }
            finally
            {
                foreach (PosixSignalRegistration signal in signals)
                {
                    signal.Dispose();
                }
            }
        }
    }

    // The sender of the steps of an attempt: the host of the site and the session of the attempt.
    // The end of the session never starts a host: with none there, there is nothing to end.
    private sealed class CheckSender(HostClient client) : IPlanHost
    {
        public async Task<HostReply> SendAsync(
            string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            bool start = !string.Equals(command, CheckContract.EndCommand, StringComparison.Ordinal);
            return await Program.SendCapturedAsync(client, command, args, start, cancellationToken)
                .ConfigureAwait(false);
        }

        // The top of the session before a run, a route or a phase: no host is started for it, and
        // no host answers "no host", exit 0. Any other reply is the runner's to judge.
        public async Task<HostReply> TopAsync(CancellationToken cancellationToken)
        {
            HostReply reply = await Program
                .SendCapturedAsync(client, PlanContract.TopCommand, [], startIfMissing: false, cancellationToken)
                .ConfigureAwait(false);
            return reply;
        }
    }
}
