using System.CommandLine;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;

namespace Uicheck.Cli;

// The plan command: plan run <file> [--from <stepId>] [--site <name>] [--ctrf <path>]
// (docs/cases/0002-execution-contract, decision Q-A). The plan is data: it is validated whole by
// the core, its steps pass the parser of the command line as do checks them, and they run through
// the host of the site with each answer captured instead of printed. Nothing goes through a shell.
internal static class PlanCommand
{
    // The line of a command line that names its own session.
    internal const string OwnSession = "plan run takes no --session: the session is plan-<id>";

    // Adds the plan command and its run subcommand to the root command.
    internal static void Add(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser)
    {
        Argument<string> file = new("file") { Description = "The plan file (uicheck-plan/1, at most 64 KB)." };
        Option<string> from = new("--from") { Description = "Resumes on the live page from this step of steps." };
        Option<string> ctrf = new("--ctrf") { Description = "Also writes a CTRF report to this path." };
        Command run = new("run") { Description = "Runs a plan: its steps, its expectations, its result file." };
        run.Add(file);
        run.Add(from);
        run.Add(ctrf);

        PlanParser parser = new(rootCommand, site, session, browser);
        run.SetAction(async (result, cancellationToken) =>
            await RunAsync(
                result,
                parser,
                new PlanArguments(result.GetValue(file)!, result.GetValue(from), result.GetValue(ctrf)),
                cancellationToken)
                .ConfigureAwait(false));

        // Hidden until the skill names it (contract section 9, item 4: one skill line): the skill
        // names every command the help lists.
        Command plan = new("plan")
        {
            Description = "Runs a compiled plan of checks with no model in the loop.",
            Hidden = true,
        };
        plan.Add(run);
        rootCommand.Add(plan);
    }

    // The run of a plan: refused whole (exit 2) or run, then its result file, its stdout and its
    // CTRF report; the exit is the run's.
    private static async Task<int> RunAsync(
        ParseResult result, PlanParser parser, PlanArguments arguments, CancellationToken cancellationToken)
    {
        if (result.GetResult(parser.Session) is { Implicit: false })
        {
            await Console.Out.WriteLineAsync(OwnSession).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        byte[]? bytes = Read(arguments.File, out string? unread);
        if (bytes is null)
        {
            await Console.Out.WriteLineAsync("plan refused: " + unread).ConfigureAwait(false);
            return (int)ExitCode.Usage;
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
            await Console.Out.WriteLineAsync(compiled.Refusal).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        string? stateDirectory = Program.StateDirectory(plan.Site);
        if (stateDirectory is null)
        {
            await Console.Out.WriteLineAsync(Program.NoHomeDirectory).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        // The guard runs first: the results live in the state directory of the site, and that
        // directory belongs to the user alone.
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            stateDirectory, Environment.IsPrivilegedProcess, StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            await Console.Out.WriteLineAsync(check.Message).ConfigureAwait(false);
            return (int)check.Code;
        }

        // A resume reuses the nonce of the previous run of the same plan bytes.
        if ((plan.From is null ? plan : Resume(bytes, options, parser, stateDirectory, plan)) is not { } runs)
        {
            await Console.Out.WriteLineAsync(PlanResume.NoPreviousRun).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        return await RunAndWriteAsync(stateDirectory, runs, arguments.Ctrf, now, cancellationToken).ConfigureAwait(false);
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

    // The run, then its result file, its stdout and its CTRF report. No exception leaves as a stack
    // trace: a failure nobody foresaw is one fixed line, and the exit is the run's when the run
    // ended, else 3 (as the host that failed). Its text never reaches the console.
    private static async Task<int> RunAndWriteAsync(
        string stateDirectory, CompiledPlan plan, string? ctrf, DateTimeOffset now, CancellationToken cancellationToken)
    {
        PlanRunResult? outcome = null;
        try
        {
            HostClient client = new(new HostPaths(stateDirectory, plan.Site), plan.Session);

            // The asks are the profile's choice (section 5.1): off unless the site says "ask": true.
            IAskStore? asks = AsksOn(plan.Site) ? new AskStore(stateDirectory, TimeProvider.System) : null;
            outcome = await PlanRunner.RunAsync(plan, new PlanSender(client), TimeProvider.System, asks, cancellationToken)
                .ConfigureAwait(false);
            await WriteAsync(stateDirectory, outcome, ctrf, now).ConfigureAwait(false);
            return outcome.Exit;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await Console.Out.WriteLineAsync("plan failed: " + exception.GetType().Name).ConfigureAwait(false);
            return outcome?.Exit ?? (int)ExitCode.Unavailable;
        }
    }

    // Tells whether the profile of the site turns the asks on. The file of the sites already
    // loaded once for the command line; a site with no profile has them off.
    private static bool AsksOn(string site) =>
        SiteConfig.Load().Profiles?.Find(site) is { Ask: true };

    // The result file, the stdout and the CTRF report of a run.
    private static async Task WriteAsync(string stateDirectory, PlanRunResult outcome, string? ctrf, DateTimeOffset now)
    {
        string? unwritten = PlanResultFile.Write(stateDirectory, outcome, out string? path);
        foreach (string line in PlanStdout.Lines(outcome, path))
        {
            await Console.Out.WriteLineAsync(line).ConfigureAwait(false);
        }

        if (unwritten is not null)
        {
            await Console.Out.WriteLineAsync(unwritten).ConfigureAwait(false);
        }

        if (ctrf is null || CtrfReport.Write(ctrf, outcome, now) is not { } notWritten)
        {
            return;
        }

        await Console.Out.WriteLineAsync(notWritten).ConfigureAwait(false);
    }

    // The bytes of the plan file, read once: null with the reason when it cannot be read or is
    // over the cap.
    private static byte[]? Read(string file, out string? reason)
    {
        reason = null;
        try
        {
            using FileStream stream = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buffer = new byte[PlanContract.MaxPlanBytes + 1];
            int length = 0;
            int read;
            while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;
            }

            if (length > PlanContract.MaxPlanBytes)
            {
                reason = "the plan is over 64 KB";
                return null;
            }

            return buffer[..length];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            reason = "plan file not read: " + exception.GetType().Name;
            return null;
        }
    }

    // The arguments of a plan run.
    private sealed record PlanArguments(string File, string? From, string? Ctrf);

    // The parser of the command line, as the plan's steps pass it: the words of a step are checked
    // exactly as do checks a step (DoCommand.ParseWords).
    private sealed class PlanParser : IPlanParser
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
            return await Program.SendCapturedAsync(client, command, [.. args], startIfMissing: true, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
