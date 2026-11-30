using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Run;

/// <summary>
/// One run of the parked tests, after the stale check: takes the run lock, finds
/// <c>dotnet</c>, makes the run directory and sweeps the old ones, copies the checked test
/// project into <c>&lt;run&gt;/build</c>, runs one <c>dotnet test</c> per category within one
/// budget, and reads the test results and the errors of the build. The copy, the temporary
/// folder, the live trace, the home of the child and the attachment folders of the test
/// platform are deleted at the end; the test results,
/// the log and the traces stay for the sweep.
/// </summary>
public sealed class RunExecution
{
    /// <summary>
    /// The budget of a run when none is given, in seconds.
    /// </summary>
    public const int DefaultTimeoutSeconds = 900;

    /// <summary>
    /// The smallest budget of a run, in seconds.
    /// </summary>
    public const int MinTimeoutSeconds = 30;

    /// <summary>
    /// The largest budget of a run, in seconds.
    /// </summary>
    public const int MaxTimeoutSeconds = 7200;

    /// <summary>
    /// The name of the log of the run in the run directory.
    /// </summary>
    public const string LogName = "dotnet.log";

    /// <summary>
    /// The name of the private copy of the test project in the run directory.
    /// </summary>
    public const string CopyName = "build";

    // The file the run writes into the copy to end the upward search for an SDK.
    private const string GlobalJsonName = "global.json";

    // The tries of the delete of a folder of the run on Windows, and the first wait between
    // two of them; each wait is longer by as much (100, 200, 300, 400 ms: one second at most).
    private const int DeleteTries = 5;
    private static readonly TimeSpan _deleteBackoff = TimeSpan.FromMilliseconds(100);

    private readonly ITestRunner _runner;
    private readonly IUserEnvironment _environment;
    private readonly TimeProvider _clock;
    private readonly IStateDirectoryOwner? _owner;

    /// <summary>
    /// Makes the run.
    /// </summary>
    /// <param name="runner">The runner of <c>dotnet test</c>.</param>
    /// <param name="environment">The environment of the user.</param>
    /// <param name="clock">The clock of the run and of its budget.</param>
    /// <param name="owner">The proof of the owner of a file of the park; null takes its mode.</param>
    [CLSCompliant(false)]
    public RunExecution(ITestRunner runner, IUserEnvironment environment, TimeProvider clock, IStateDirectoryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(clock);

        _runner = runner;
        _environment = environment;
        _clock = clock;
        _owner = owner;
    }

    /// <summary>
    /// Runs the parked tests of the categories.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">The stop of the user: it kills the run as its budget does.</param>
    /// <returns>The results per category, or the answer of the first refusal.</returns>
    public async Task<RunOutcome> RunAsync(RunRequest request, CancellationToken cancellationToken)
    {
        long start = _clock.GetTimestamp();
        using RunLock? held = TakeLock(request, out Answer? locked);
        if (held is null)
        {
            return Refused(locked!, start);
        }

        return await RunAsync(request, held, start, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes the run lock for the request, before anything else of the run happens (the stale
    /// check of the run command included): the caller owns the lock it gets, holds it through
    /// <see cref="RunAsync(RunRequest, RunLock, long, CancellationToken)"/> and disposes it. A
    /// request whose paths hold a character MSBuild reads is refused first, before the lock
    /// is made.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="refusal">The answer when no lock is given: the refused path, busy, or no run directory.</param>
    /// <returns>The lock, or null with the refusal.</returns>
    public RunLock? TakeLock(RunRequest request, out Answer? refusal)
    {
        Validate(request);
        if (MsBuildReads(request))
        {
            refusal = new Answer(RunAnswer.PathRefused, ExitCode.Usage);
            return null;
        }

        return TakeLock(request.StateDirectory, out refusal);
    }

    /// <summary>
    /// Runs the parked tests of the categories under a lock the caller took with
    /// <see cref="TakeLock(RunRequest, out Answer?)"/>; the budget of the request counts from
    /// the start the caller gives, so what the caller did before (the stale check) is spent.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="held">The run lock, held by the caller until the run ends.</param>
    /// <param name="start">The start of the run, a timestamp of the clock of the run.</param>
    /// <param name="cancellationToken">The stop of the user: it kills the run as its budget does.</param>
    /// <returns>The results per category, or the answer of the first refusal.</returns>
    public async Task<RunOutcome> RunAsync(
        RunRequest request, RunLock held, long start, CancellationToken cancellationToken)
    {
        Validate(request);
        ArgumentNullException.ThrowIfNull(held);

        TimeSpan left = TimeSpan.FromSeconds(request.TimeoutSeconds) - _clock.GetElapsedTime(start);
        using CancellationTokenSource budget = new(left > TimeSpan.Zero ? left : TimeSpan.Zero, _clock);
        if (left <= TimeSpan.Zero)
        {
            // The caller spent the whole budget already.
            await budget.CancelAsync().ConfigureAwait(false);
        }

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);

        string? dotnet = DotnetLocator.Find(
            _environment, [request.ParkDir, request.StateDirectory, request.WorkingDirectory]);
        if (dotnet is null)
        {
            return Refused(new Answer(RunAnswer.NoDotnet, ExitCode.Usage), start);
        }

        string? run = Prepare(request.StateDirectory);
        if (run is null)
        {
            return Refused(new Answer(RunAnswer.NoRunDirectory, ExitCode.Unavailable), start);
        }

        string copy = Path.Combine(run, CopyName);
        try
        {
            Answer? notCopied = Copy(request.ParkDir, copy);
            if (notCopied is not null)
            {
                return Refused(notCopied, start);
            }

            RunCategories categories = new(_runner, request, dotnet, run, copy, held);
            Answer? refusal = await categories
                .RunAsync(
                    RunEnvironment.For(_environment, request, run, dotnet),
                    (done, total, killed) => Stopped(budget.IsCancellationRequested, request, start, done, total, killed),
                    stop.Token)
                .ConfigureAwait(false);
            return refusal is null
                ? RunOutcome.Completed(categories.Results, RunDirectory.TracesDirectory(run), _clock.GetElapsedTime(start))
                : Refused(refusal, start);
        }
        finally
        {
            // None of them stays (see TransientDirectories, CollectorDirectories); the sweep
            // takes a failed delete. A run that is stopping (a signal, a spent budget) does not
            // wait on a locked folder: each delete is tried once.
            foreach (string transient in RunDirectory.TransientDirectories(run).Concat(RunDirectory.CollectorDirectories(run)))
            {
                await DeleteAsync(transient, stop.Token).ConfigureAwait(false);
            }
        }
    }

    // The test runner hands the run directory to MSBuild unescaped, and a value that holds one
    // of the characters MSBuild reads splits or reads as MSBuild: such a run is refused before
    // anything is made.
    private static bool MsBuildReads(RunRequest request)
    {
        return RunArguments.HoldsMsBuildCharacter(request.StateDirectory)
            || RunArguments.HoldsMsBuildCharacter(request.ParkDir)
            || RunArguments.HoldsMsBuildCharacter(request.WorkingDirectory);
    }

    // Takes the run lock; null with the answer when another run holds it (busy) or it cannot
    // be had at all (no run directory). A child the run before left running when it died
    // still holds the run: busy with its own line (its id and the way out), and nothing is
    // killed (see RunLock).
    private RunLock? TakeLock(string stateDirectory, out Answer? refusal)
    {
        RunLock? held = RunLock.TryAcquire(
            stateDirectory, _clock, child => _runner.IsRunning(child), out bool busy, out TestRunChild? survivor);
        if (held is not null)
        {
            refusal = null;
        }
        else if (!busy)
        {
            refusal = new Answer(RunAnswer.NoRunDirectory, ExitCode.Unavailable);
        }
        else
        {
            refusal = survivor is null
                ? RunAnswer.Busy(RunLock.Since(stateDirectory, _clock))
                : RunAnswer.BusyChild(survivor.ProcessId);
        }

        return held;
    }

    // Copies the checked test project into the build folder and ends the search for an SDK
    // in it; null when done, else the answer. The copy never takes a global.json (the guard
    // refuses one at the root of the park), so the write fails only on a failure of the disk
    // or a file put into the copy meanwhile: the copy then failed, as any failed copy answers.
    private Answer? Copy(string parkDir, string copy)
    {
        ParkProjectCopyResult copied = ParkProjectCopy.Copy(parkDir, copy, _owner);
        return copied.Refusal
            ?? (WriteGlobalJson(copy)
                ? null
                : new Answer(RunAnswer.TestProjectRefused(ProjectReason.NotCopied), ExitCode.Usage));
    }

    // The request as the run needs it: whole paths, a budget in its range, checked categories.
    private static void Validate(RunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.TimeoutSeconds, MinTimeoutSeconds, nameof(request));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.TimeoutSeconds, MaxTimeoutSeconds, nameof(request));
        bool whole = Path.IsPathFullyQualified(request.ParkDir)
            && Path.IsPathFullyQualified(request.StateDirectory)
            && Path.IsPathFullyQualified(request.ConfigDirectory)
            && Path.IsPathFullyQualified(request.WorkingDirectory);
        bool valid = whole && SiteName.IsValid(request.Site) && request.Categories.Count is not 0
            && request.Categories.All(category => ParkName.IsCategory(category));
        if (valid)
        {
            return;
        }

        throw new ArgumentException("The run needs whole paths, a site and checked categories.", nameof(request));
    }

    // Makes the run directory, sweeps the old ones (never this one), and makes the temporary
    // folder and the private home of the run and the package folder of the site, each for
    // the user alone; null when one cannot be made.
    private string? Prepare(string stateDirectory)
    {
        string? run = RunDirectory.Create(stateDirectory, _clock);
        if (run is null)
        {
            return null;
        }

        RunDirectory.Sweep(stateDirectory, run);
        try
        {
            return RunDirectory.MakeOwnerOnly(RunEnvironment.TempDirectory(run))
                && RunDirectory.MakeOwnerOnly(RunEnvironment.HomeDirectory(run))
                && RunDirectory.MakeOwnerOnly(RunEnvironment.PluginsDirectory(run))
                && RunDirectory.MakeOwnerOnly(RunEnvironment.PackagesDirectory(stateDirectory))
                ? run
                : null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // Writes a global.json without an sdk section into the copy: the host and the SDK resolver
    // stop their upward search at the first global.json they find, and one without an sdk
    // section pins nothing, so no global.json planted above the copy later (after the check
    // of its ancestors at the copy) chooses the SDK of a category. False when it cannot be
    // written (never over a file or through a link).
    private static bool WriteGlobalJson(string copy)
    {
        try
        {
            using FileStream stream = new(Path.Combine(copy, GlobalJsonName), ParkFile.CreateNewOptions());
            stream.Write("{\n}\n"u8);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The line of a run that was stopped: the timeout line with the budget when the budget ran
    // out (it counts from the start of the run, so that is the time the run took), else the
    // stopped line of a signal with the time so far.
    private Answer Stopped(bool budgetRanOut, RunRequest request, long start, int done, int total, bool killed)
    {
        if (budgetRanOut)
        {
            return RunAnswer.Timeout(request.TimeoutSeconds, done, total, killed);
        }

        int seconds = (int)Math.Round(_clock.GetElapsedTime(start).TotalSeconds, MidpointRounding.AwayFromZero);
        return RunAnswer.Stopped(seconds, done, total, killed);
    }

    // The answer of a refusal, with the time the run took.
    private RunOutcome Refused(Answer answer, long start) => RunOutcome.Refused(answer, _clock.GetElapsedTime(start));

    // Deletes a folder the run made, never through a link (looked at again before each try); a
    // delete that still fails is left to the sweep of the run directory. On Windows the handles
    // of a child that just ended can close a moment after it exits, and a file still open
    // cannot be deleted: the delete is tried again after a short wait, real time, whatever the
    // clock of the run says. Elsewhere an open file is no hindrance, so it is tried once. Once
    // the run is stopping, no wait: the delete is tried once, and a stop during a wait ends it.
    private static async Task DeleteAsync(string directory, CancellationToken stopping)
    {
        int tries = OperatingSystem.IsWindows() && !stopping.IsCancellationRequested ? DeleteTries : 1;
        for (int attempt = 1; attempt <= tries; attempt++)
        {
            try
            {
                if (!ParkFile.IsLink(directory) && Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The last failure goes to the sweep, which takes the whole run directory later.
                if (attempt == tries)
                {
                    return;
                }
            }

            try
            {
                await Task.Delay(_deleteBackoff * attempt, TimeProvider.System, stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Stopped while waiting: the sweep takes the folder.
                return;
            }
        }
    }
}
