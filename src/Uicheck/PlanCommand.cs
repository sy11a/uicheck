using System.CommandLine;
using System.Runtime.InteropServices;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Cli;

// The plan command: plan run <file> [--from <stepId>] [--site <name>] [--ctrf <path>]. The plan
// is data: it is validated whole by the core, its steps pass the parser of the command line as do checks them, and they run through
// the host of the site with each answer captured instead of printed. Nothing goes through a shell.
internal static class PlanCommand
{
    // The line of a command line that names its own session.
    internal const string OwnSession = "plan run takes no --session: the session is plan-<id>";

    // Adds the plan command and its run subcommand to the root command. The run subcommand has
    // no action of its own: it runs outside the pipeline of the command line, as the
    // run command does, and it keeps the options it takes.
    internal static PlanRunCommand Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        Argument<string> file = new("file") { Description = "The plan file (uicheck-plan/1, at most 64 KB)." };
        Option<string> from = new("--from") { Description = "Resumes on the live page from this step of steps." };
        Program.NeedsItsValue(from, "--from needs a step");
        Option<string> ctrf = new("--ctrf") { Description = "Also writes a CTRF report to this path." };
        Program.NeedsItsValue(ctrf, "--ctrf needs a path");
        Command run = new("run") { Description = "Runs a plan: its steps, its expectations, its result file." };
        run.Add(file);
        run.Add(from);
        run.Add(ctrf);

        PlanParser parser = new(rootCommand, site, session, browser);
        PlanRunCommand planRun = new(run, parser, file, from, ctrf);

        // Listed by the help: the skill names it (one skill line), as it
        // names every command the help lists.
        Command plan = new("plan")
        {
            Description = "Runs a compiled plan of checks with no model in the loop.",
        };
        plan.Add(run);
        rootCommand.Add(plan);
        return planRun;
    }

    // The preparation of a run of a plan: its file read, compiled and resumed, before any signal is
    // taken (a plan file that blocks its open, a FIFO with no writer, stays stoppable). Null with
    // the exit when the plan is refused whole (exit 2) or its state directory is not ready.
    private static PreparedRun? Prepare(
        ParseResult result, PlanParser parser, PlanArguments arguments, out int refused)
    {
        refused = (int)ExitCode.Usage;
        if (result.GetResult(parser.Session) is { Implicit: false })
        {
            RunCommand.Say(OwnSession);
            return null;
        }

        byte[]? bytes = Read(arguments.File, out string? unread);
        if (bytes is null)
        {
            RunCommand.Say("plan refused: " + unread);
            return null;
        }

        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        PlanCompileOptions options = new()
        {
            Site = result.GetResult(parser.Site) is { Implicit: false } ? result.GetValue(parser.Site) : null,
            From = arguments.From,
            Now = now,
        };
        PlanCompileResult compiled = PlanCompiler.Compile(bytes, options, parser);
        if (compiled.Plan is not { } plan)
        {
            RunCommand.Say(compiled.Refusal ?? string.Empty);
            return null;
        }

        string? stateDirectory = Program.StateDirectory(plan.Site);
        if (stateDirectory is null)
        {
            RunCommand.Say(Program.NoHomeDirectory);
            return null;
        }

        // The guard runs first: the results live in the state directory of the site, and that
        // directory belongs to the user alone.
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            stateDirectory, Environment.IsPrivilegedProcess, StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            RunCommand.Say(check.Message);
            refused = (int)check.Code;
            return null;
        }

        // A resume reuses the nonce of the previous run of the same plan bytes.
        if ((plan.From is null ? plan : Resume(bytes, options, parser, stateDirectory, plan)) is not { } runs)
        {
            RunCommand.Say(PlanResume.NoPreviousRun);
            return null;
        }

        return new PreparedRun(stateDirectory, runs, now);
    }

    // The plan compiled again with the nonce of its previous run; null when there is no previous run
    // of the same plan bytes.
    private static CompiledPlan? Resume(
        byte[] bytes, PlanCompileOptions options, PlanParser parser, string stateDirectory, CompiledPlan plan)
    {
        string? previous = PlanResume.PreviousRun(stateDirectory, plan.Id, plan.Sha256);
        if (previous is null || PlanResume.Nonce(previous) is not { } nonce)
        {
            return null;
        }

        PlanCompileOptions resumed = new()
        {
            Site = options.Site,
            From = options.From,
            Now = options.Now,
            Nonce = nonce,
            ResumedFrom = previous,
        };
        return PlanCompiler.Compile(bytes, resumed, parser).Plan;
    }

    // The run, then its result file, its CTRF report and its stdout. No exception leaves as a stack
    // trace: a failure nobody foresaw is one fixed line, and the exit is the run's when the run
    // ended, else 3 (as the host that failed). Its text never reaches the console.
    private static async Task<int> RunAndWriteAsync(
        string stateDirectory, CompiledPlan plan, string? ctrf, DateTimeOffset now, CancellationToken cancellationToken)
    {
        PlanRunResult? outcome = null;
        try
        {
            HostClient client = new(new HostPaths(stateDirectory, plan.Site), plan.Session);

            // The asks are the profile's choice: off unless the site says "ask": true.
            IAskStore? asks = AsksOn(plan.Site) ? new AskStore(stateDirectory, TimeProvider.System) : null;
            outcome = await PlanRunner.RunAsync(plan, new PlanSender(client), TimeProvider.System, asks, cancellationToken)
                .ConfigureAwait(false);
            Write(stateDirectory, outcome, ctrf, now);
            return outcome.Exit;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            RunCommand.Say("plan failed: " + exception.GetType().Name);
            return outcome?.Exit ?? (int)ExitCode.Unavailable;
        }
    }

    // Tells whether the profile of the site turns the asks on. The file of the sites already
    // loaded once for the command line; a site with no profile has them off.
    internal static bool AsksOn(string site) =>
        SiteConfig.Load().Profiles?.Find(site) is { Ask: true };

    // The result file, the CTRF report and the stdout of a run. Both files are written before the
    // first console line: after a hangup the terminal may be gone, and a line that cannot be
    // written is dropped without cutting a file or changing the exit.
    private static void Write(string stateDirectory, PlanRunResult outcome, string? ctrf, DateTimeOffset now)
    {
        string? unwritten = PlanResultFile.Write(stateDirectory, outcome, out string? path);
        string? notWritten = ctrf is null ? null : CtrfReport.Write(ctrf, outcome, now);
        foreach (string line in PlanStdout.Lines(outcome, path))
        {
            RunCommand.Say(line);
        }

        if (unwritten is not null)
        {
            RunCommand.Say(unwritten);
        }

        if (notWritten is null)
        {
            return;
        }

        RunCommand.Say(notWritten);
    }

    // The bytes of the plan file, read once: null with the reason when it cannot be read or is
    // over the cap.
    private static byte[]? Read(string file, out string? reason) =>
        Read(file, PlanContract.MaxPlanBytes, "plan", out reason);

    // The bytes of a plan or check file, read once: null with the reason when it cannot be read
    // or is over its cap (64 KB for both).
    internal static byte[]? Read(string file, int max, string what, out string? reason)
    {
        reason = null;
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buffer = new byte[max + 1];
            int length = 0;
            int read;
            while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;
            }

            if (length > max)
            {
                reason = "the " + what + " is over 64 KB";
                return null;
            }

            return buffer[..length];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            reason = what + " file not read: " + exception.GetType().Name;
            return null;
        }
    }

    // The arguments of a plan run.
    private sealed record PlanArguments(string File, string? From, string? Ctrf);

    // A plan ready to run: its state directory, the plan compiled (and resumed) and the time of
    // its compile.
    private sealed record PreparedRun(string StateDirectory, CompiledPlan Plan, DateTimeOffset Now);

    // The run subcommand of the plan command: it runs outside the pipeline of the command line,
    // because the pipeline ends the process two seconds after Ctrl+C or SIGTERM, before a slow
    // interrupted step has ended and the result file is written. The signals of the
    // run command cancel the run instead (RunCommand.TakeSignals); the runner turns the cancel
    // into an interrupted run, and the process leaves only after the result file is written.
    internal sealed class PlanRunCommand
    {
        private readonly Command _command;
        private readonly Argument<string> _file;
        private readonly Option<string> _from;
        private readonly Option<string> _ctrf;

        internal PlanRunCommand(
            Command command, PlanParser parser, Argument<string> file, Option<string> from, Option<string> ctrf)
        {
            _command = command;
            Parser = parser;
            _file = file;
            _from = from;
            _ctrf = ctrf;
        }

        // The parser of the command line the steps of a plan pass; a check run passes its plan's too.
        internal PlanParser Parser { get; }

        // Tells whether the command line asked for a plan run.
        internal bool Matches(ParseResult parseResult) => parseResult.CommandResult?.Command == _command;

        // Prepares the plan, then runs it and waits for it. The preparation keeps the default
        // action of every signal (a plan file whose open blocks is stopped as any command is).
        // Around the run the first signal cancels it, every signal keeps its default action away
        // (the process is not ended by it), and a further signal only cancels again, so that it
        // never cuts the write of the result file. The exit is the run's.
        internal int Run(ParseResult parseResult)
        {
            PlanArguments arguments = new(
                parseResult.GetValue(_file)!, parseResult.GetValue(_from), parseResult.GetValue(_ctrf));
            PreparedRun? prepared;
            int refused;
            try
            {
                prepared = Prepare(parseResult, Parser, arguments, out refused);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // The last resort: no stack trace, the name of the failure alone.
                RunCommand.Say("plan failed: " + exception.GetType().Name);
                return (int)ExitCode.Unavailable;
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
                int code = (int)ExitCode.Unavailable;
                _ = Task.Run(
                    async () =>
                    {
                        try
                        {
                            code = await RunAndWriteAsync(
                                    prepared.StateDirectory, prepared.Plan, arguments.Ctrf, prepared.Now, stop.Token)
                                .ConfigureAwait(false);
                        }
                        catch (Exception exception) when (exception is not OutOfMemoryException)
                        {
                            // The last resort: no stack trace, the name of the failure alone.
                            RunCommand.Say("plan failed: " + exception.GetType().Name);
                            code = (int)ExitCode.Unavailable;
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

    // The parser of the command line, as the plan's steps pass it: the words of a step are checked
    // exactly as do checks a step (DoCommand.ParseWords).
    internal sealed class PlanParser : IPlanParser
    {
        private readonly RootCommand _rootCommand;
        private readonly IReadOnlyDictionary<string, Func<ParseResult, string[]>> _browser;

        internal PlanParser(
            RootCommand rootCommand,
            Option<string> site,
            Option<string> session,
            IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
        {
            _rootCommand = rootCommand;
            Site = site;
            Session = session;
            _browser = browser;
        }

        internal Option<string> Site { get; }

        internal Option<string> Session { get; }

        public string? Check(IReadOnlyList<string> words, out IReadOnlyList<string> args)
        {
            string? refusal = DoCommand.ParseWords(
                _rootCommand, Site, Session, _browser, [.. words], out _, out string[] forwarded);
            args = forwarded;
            return refusal;
        }
    }

    // The sender of the steps of a run: the host of the site and the session of the plan.
    private sealed class PlanSender(HostClient client) : IPlanHost
    {
        public async Task<HostReply> SendAsync(
            string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            return await Program.SendCapturedAsync(client, command, args, startIfMissing: true, cancellationToken)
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
