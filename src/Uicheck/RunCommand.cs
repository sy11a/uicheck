using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Run;
using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The run command: the parked tests of the screens, or of all of them, after the stale check.
// It runs outside the pipeline of the command line, as the host does: the pipeline takes
// the signals of the terminal itself and ends the process two seconds after them, and a run
// must kill its tests and delete its transient folders before the process leaves.
internal sealed class RunCommand
{
    // The line of a failure the command did not foresee: it never holds the reason.
    internal const string Failed = "run failed";

    // The signals that stop a run: each one cancels it, and the process waits for its cleanup.
    private static readonly PosixSignal[] _stopSignals =
        [PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT];

    private readonly Command _command;
    private readonly Option<string> _site;
    private readonly Option<string> _screens;
    private readonly Option<bool> _all;
    private readonly Option<bool> _allowStale;
    private readonly Option<int> _timeoutSeconds;

    private RunCommand(
        Command command,
        Option<string> site,
        Option<string> screens,
        Option<bool> all,
        Option<bool> allowStale,
        Option<int> timeoutSeconds)
    {
        _command = command;
        _site = site;
        _screens = screens;
        _all = all;
        _allowStale = allowStale;
        _timeoutSeconds = timeoutSeconds;
    }

    // Adds the run command to the root command. The command has no action of its own: it runs
    // outside the pipeline of the command line, and it keeps the options it takes.
    internal static RunCommand Add(RootCommand rootCommand, Option<string> site)
    {
        Option<string> screens = new("--screens") { Description = "The screens to run, a comma list (at most 20)." };
        Program.NeedsItsValue(screens, "--screens needs a comma list of screens");
        Option<bool> all = new("--all")
        {
            Description = "Runs every category of the accepted tests.",
            DefaultValueFactory = _ => false,
        };
        Option<bool> allowStale = new("--allow-stale")
        {
            Description = "The operator's switch: runs even when a screen is stale.",
            DefaultValueFactory = _ => false,
        };
        Option<int> timeoutSeconds = new("--timeout-seconds")
        {
            Description = "The budget of the whole run, in seconds (30 to 7200).",
            DefaultValueFactory = _ => RunExecution.DefaultTimeoutSeconds,
        };

        Command command = new("run") { Description = "Runs the parked tests of screens after the stale check." };
        command.Add(screens);
        command.Add(all);
        command.Add(allowStale);
        command.Add(timeoutSeconds);
        rootCommand.Add(command);

        return new RunCommand(command, site, screens, all, allowStale, timeoutSeconds);
    }

    // Tells whether the command line asked for a run.
    internal bool Matches(ParseResult parseResult) => parseResult.CommandResult?.Command == _command;

    // Runs the tests and waits for the run: a signal cancels it, and the process leaves only
    // after the cleanup of the run, with the answer of the run.
    internal int Run(ParseResult parseResult, SiteProfile? profile)
    {
        using CancellationTokenSource stop = new();
        List<PosixSignalRegistration> signals = TakeSignals(stop);
        try
        {
            using ManualResetEventSlim finished = new();
            Answer answer = new(Failed, ExitCode.Unavailable);
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        answer = await AnswerAsync(parseResult, profile, stop.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        finished.Set();
                    }
                },
                CancellationToken.None);

            // A second signal only cancels again: the wait goes on until the cleanup is done.
            finished.Wait(CancellationToken.None);
            Say(answer.Line);
            return (int)answer.Code;
        }
        finally
        {
            foreach (PosixSignalRegistration signal in signals)
            {
                signal.Dispose();
            }
        }
    }

    // Takes the signals that stop a run: the default action of each goes away (the process
    // is not ended by it), and the run is cancelled instead. A signal the system does not
    // offer is left as it is. The plan run takes the same signals (PlanCommand).
    internal static List<PosixSignalRegistration> TakeSignals(CancellationTokenSource stop)
    {
        List<PosixSignalRegistration> taken = [];
        foreach (PosixSignal signal in _stopSignals)
        {
            try
            {
                taken.Add(PosixSignalRegistration.Create(signal, context => OnSignal(context, stop)));
            }
            catch (PlatformNotSupportedException)
            {
                // The system has no such signal: it stops nothing.
            }
        }

        return taken;
    }

    // A signal of the terminal: the process stays, and the run is cancelled; its cleanup
    // runs to the end, whatever signal comes next.
    private static void OnSignal(PosixSignalContext context, CancellationTokenSource stop)
    {
        context.Cancel = true;
        try
        {
            _ = stop.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // The run has ended already.
        }
    }

    // The answer of the run: the last resort catches every failure, so that no word of an
    // exception ever reaches the console; a cancel is the stopped line of the time so far.
    private async Task<Answer> AnswerAsync(ParseResult result, SiteProfile? profile, CancellationToken stop)
    {
        long start = TimeProvider.System.GetTimestamp();
        try
        {
            return await RunAsync(result, profile, start, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A signal stopped the run before a test ran: nothing was built, nothing killed.
            return RunAnswer.Stopped(SecondsSince(start), done: 0, total: 0, killed: false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The last resort: the reason of the failure never reaches the console.
            return new Answer(Failed, ExitCode.Unavailable);
        }
    }

    // The body of the run: the system, the command line, the place of the run, the categories
    // and the test project, then the run lock, then the stale check under it, then the run
    // itself under it. The budget of the run counts from the start, the stale check included.
    // Nothing in the park is written, its metadata included.
    private async Task<Answer> RunAsync(ParseResult result, SiteProfile? profile, long start, CancellationToken stop)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
        {
            // The owner of an open file is read on Linux alone (Windows keeps it to its own
            // model), and the tests are tied to the life of the run on Linux (the signals) and
            // Windows (a job object) alone.
            return new Answer(RunAnswer.NeedsLinuxOrWindows, ExitCode.Unavailable);
        }

        if (!TryRead(result, profile, out RunTargets? screens, out int timeoutSeconds, out Answer? usage))
        {
            return usage;
        }

        bool allowStale = result.GetValue(_allowStale);
        string site = result.GetValue(_site) ?? Program.DefaultSite;
        if (!TryLocate(site, profile, out RunPlace? place, out Answer? refused))
        {
            return refused;
        }

        RunTargets targets = screens ?? RunTargets.All(place.ParkDir);
        Answer? notRunnable = targets.Refusal ?? ParkProjectGuard.Check(place.ParkDir, StateDirectoryOwner.Instance);
        if (notRunnable is not null)
        {
            return notRunnable;
        }

        RunRequest request = new(
            site,
            place.ParkDir,
            place.Paths.StateDirectory,
            place.ConfigDirectory,
            Environment.CurrentDirectory,
            targets.Categories,
            timeoutSeconds);
        RunExecution execution = new(
            new DotnetProcess(), UserEnvironment.Instance, TimeProvider.System, StateDirectoryOwner.Instance);

        // The run lock first: a second run answers busy before anything happens, and the
        // session of the check is this run's alone until the run ends.
        using RunLock? held = execution.TakeLock(request, out Answer? locked);
        if (held is null)
        {
            return locked!;
        }

        StaleCheck fresh = await CheckStaleAsync(place, request, allowStale, start, stop).ConfigureAwait(false);
        if (fresh.End is { } ended)
        {
            return ended;
        }

        stop.ThrowIfCancellationRequested();
        return await ExecuteAsync(execution, request, held, place.Paths, fresh.Fresh, start, stop).ConfigureAwait(false);
    }

    // Reads the command line: exactly one of --screens and --all, a budget in its range,
    // --allow-stale only from a terminal, and the categories of the screens when they are
    // given. The operator types --allow-stale at a terminal; the shell of an agent has none.
    // That raises the bar only: a program can give a terminal to another.
    private bool TryRead(
        ParseResult result,
        SiteProfile? profile,
        out RunTargets? screens,
        out int timeoutSeconds,
        [NotNullWhen(false)] out Answer? usage)
    {
        screens = null;
        timeoutSeconds = result.GetValue(_timeoutSeconds);
        bool screensGiven = result.GetResult(_screens) is not null;
        if (screensGiven == result.GetValue(_all))
        {
            usage = Usage(RunAnswer.TakesScreensOrAll);
            return false;
        }

        if (timeoutSeconds is < RunExecution.MinTimeoutSeconds or > RunExecution.MaxTimeoutSeconds)
        {
            usage = Usage(RunAnswer.BadTimeout);
            return false;
        }

        if (result.GetValue(_allowStale) && Console.IsInputRedirected)
        {
            usage = Usage(RunAnswer.AllowStaleNeedsTerminal);
            return false;
        }

        if (screensGiven)
        {
            screens = RunTargets.Screens(result.GetValue(_screens), Program.LayerFor(profile) as IParkLayer);
        }

        usage = screens?.Refusal;
        return usage is null;
    }

    // The place of the run: the state directory of the site (guarded), the config directory,
    // and the directory of the park, looked at by every rule of the park but never prepared.
    private static bool TryLocate(
        string site,
        SiteProfile? profile,
        [NotNullWhen(true)] out RunPlace? place,
        [NotNullWhen(false)] out Answer? refused)
    {
        place = null;
        string? stateDirectory = Program.StateDirectory(site);
        string? configDirectory = SiteConfig.Directory();
        if (stateDirectory is null || configDirectory is null)
        {
            refused = Usage(Program.NoHomeDirectory);
            return false;
        }

        HostPaths paths = new(stateDirectory, site);
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            refused = new Answer(check.Message, check.Code);
            return false;
        }

        if (profile?.ParkDir is not { } parkDir)
        {
            refused = Usage(RunAnswer.NoParkDir(site));
            return false;
        }

        ParkDirCheck park = ParkDirGuard.Look(parkDir, paths.StateDirectory, StateDirectoryOwner.Instance);
        if (park.Refusal is { } reason)
        {
            refused = Usage(RunAnswer.ParkDirRefused(reason, park.RefusedPath));
            return false;
        }

        place = new RunPlace(paths, configDirectory, parkDir, profile);
        refused = null;
        return true;
    }

    // The stale check through the warm host, in its own session; the host is started when
    // none runs. Every request of the check is bounded by what is left of the budget of the
    // run: a budget spent here is the timeout line, with nothing run and nothing killed.
    private static async Task<StaleCheck> CheckStaleAsync(
        RunPlace place, RunRequest request, bool allowStale, long start, CancellationToken stop)
    {
        TimeSpan left = TimeSpan.FromSeconds(request.TimeoutSeconds) - TimeProvider.System.GetElapsedTime(start);
        using CancellationTokenSource budget = new(left > TimeSpan.Zero ? left : TimeSpan.Zero, TimeProvider.System);
        if (left <= TimeSpan.Zero)
        {
            await budget.CancelAsync().ConfigureAwait(false);
        }

        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(stop, budget.Token);
        HostClient client = new(place.Paths, RunStaleCheck.Session);
        try
        {
            return await RunStaleCheck
                .RunAsync(
                    async (command, args, token) =>
                        await client.SendAsync(command, args, startIfMissing: true, token).ConfigureAwait(false),
                    request.Categories,
                    Program.LayerFor(place.Profile) as IParkLayer,
                    place.Profile.BaseUrl,
                    allowStale,
                    bounded.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            return StaleCheck.Ended(RunAnswer.Timeout(request.TimeoutSeconds, done: 0, total: 0, killed: false));
        }
    }

    // The run itself with the real runner under the lock the command holds, and its answer:
    // the refusal, or the results, whose spills go to the out directory of the session run,
    // which no session of the host writes.
    private static async Task<Answer> ExecuteAsync(
        RunExecution execution,
        RunRequest request,
        RunLock held,
        HostPaths paths,
        RunFreshness fresh,
        long start,
        CancellationToken stop)
    {
        RunOutcome outcome = await execution.RunAsync(request, held, start, stop).ConfigureAwait(false);
        if (outcome.Refusal is { } refusal)
        {
            return refusal;
        }

        AnswerWriter writer = new(paths.OutputDirectory(RunAnswer.Session), session: RunAnswer.Session);
        return RunAnswer.Result(
            writer, outcome.Categories, fresh, TimeProvider.System.GetElapsedTime(start), outcome.TracesDirectory);
    }

    // A usage answer.
    private static Answer Usage(string line) => new(line, ExitCode.Usage);

    // The whole seconds since the start, rounded.
    private static int SecondsSince(long start) =>
        (int)Math.Round(TimeProvider.System.GetElapsedTime(start).TotalSeconds, MidpointRounding.AwayFromZero);

    // The line of the answer on the console; a console that is gone leaves the code alone.
    // The plan run writes its lines the same way (PlanCommand).
    internal static void Say(string line)
    {
        try
        {
            Console.Out.WriteLine(line);
        }
        catch (IOException)
        {
            // The terminal is gone (a hangup): the run still leaves with its code.
        }
    }

    // Where a run takes place: the paths of the state of the site, the config directory of the
    // user, the directory of the park and the profile of the site.
    private sealed record RunPlace(HostPaths Paths, string ConfigDirectory, string ParkDir, SiteProfile Profile);
}
