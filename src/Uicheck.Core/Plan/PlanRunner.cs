using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Plan;

/// <summary>
/// The run of a compiled plan (section 5): pre, steps, evidence, cleanup, through the commands of
/// the host, with no model in the loop. A read may retry through <c>within_s</c>; nothing else
/// retries. <c>on_fail</c> stop ends the main phases at the first non-pass, continue goes on until
/// 3 errors; exit 3 stops everything and skips cleanup; evidence and cleanup failures are warnings.
/// </summary>
public sealed class PlanRunner
{
    private readonly CompiledPlan _plan;
    private readonly IPlanHost _host;
    private readonly TimeProvider _time;
    private readonly IAskStore? _asks;
    private readonly List<StepRecord> _records = [];
    private readonly List<string> _warnings = [];
    private bool _markTaken;
    private bool _siteGone;
    private string? _build;
    private Func<PlanRunner, StepRecord?, CancellationToken, Task>? _afterStep;
    private long _pausedTicks;
    private bool _inShot;
    private bool _restartPending;

    private PlanRunner(CompiledPlan plan, IPlanHost host, TimeProvider time, IAskStore? asks)
    {
        _plan = plan;
        _host = host;
        _time = time;
        _asks = asks;
    }

    /// <summary>
    /// Runs the plan. A step of pre or steps whose final verdict is a miss or a hidden address
    /// files an ask in the queue, when there is one (section 5.1); the run never waits for it.
    /// </summary>
    /// <param name="plan">The compiled plan.</param>
    /// <param name="host">The commands of the host.</param>
    /// <param name="time">The clock of the run.</param>
    /// <param name="asks">The ask queue of the site; null when the profile has the asks off.</param>
    /// <param name="cancellationToken">The token of the run: a cancel stops it like a lost site.</param>
    /// <returns>The outcome of the run.</returns>
    public static async Task<PlanRunResult> RunAsync(
        CompiledPlan plan, IPlanHost host, TimeProvider time, IAskStore? asks, CancellationToken cancellationToken)
    {
        PlanRunResult result = await RunAsync(plan, host, time, asks, afterMain: null, afterStep: null, cancellationToken).ConfigureAwait(false);
        return result;
    }

    // Runs the plan; afterMain, when given, runs in the session of the plan right after the main
    // phases, before the evidence and the cleanup (the second routes of a check, section 2.2 of
    // docs/cases/0003-feedback-loop: the marks and the requests of the main phases are there).
    // afterStep, when given, runs in the session right after each record of pre and steps is
    // judged, whatever its status, and once more with no record when the main phases are over,
    // before afterMain (the evidence shots of a check, section 2.9). Neither adds a record.
    internal static async Task<PlanRunResult> RunAsync(
        CompiledPlan plan,
        IPlanHost host,
        TimeProvider time,
        IAskStore? asks,
        Func<PlanRunner, IReadOnlyList<StepRecord>, CancellationToken, Task>? afterMain,
        Func<PlanRunner, StepRecord?, CancellationToken, Task>? afterStep,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(time);

        PlanRunner runner = new(plan, host, time, asks) { _afterStep = afterStep };
        long start = time.GetTimestamp();
        await runner.MainAsync(start, cancellationToken).ConfigureAwait(false);
        await runner.AfterStepAsync(record: null, cancellationToken).ConfigureAwait(false);

        if (afterMain is not null && !runner._siteGone && !cancellationToken.IsCancellationRequested)
        {
            await afterMain(runner, [.. runner._records], cancellationToken).ConfigureAwait(false);
        }

        await runner.SideAsync(plan.Evidence, start + runner._pausedTicks, plan.RunTime, cancellationToken).ConfigureAwait(false);

        // D4: when no step of pre and steps passed and no write of theirs was sent, nothing ran
        // that the cleanup would undo. A write that was sent and then failed, timed out or had
        // its answer cut may have landed: the cleanup runs. A site that went away skips it as
        // before ("stopped").
        if (runner._siteGone || runner._records.Exists(record => record.IsMain && (record.Status is StepStatus.Pass || record.WriteRan)))
        {
            await runner.SideAsync(
                plan.Cleanup, time.GetTimestamp(), TimeSpan.FromSeconds(PlanContract.CleanupSeconds), cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            runner._records.AddRange(plan.Cleanup.Select(step => StepRecord.Skipped(step, Reason.NoPass)));
        }

        return new PlanRunResult(
            plan, runner._records, runner._warnings, runner._build, (long)time.GetElapsedTime(start).TotalMilliseconds);
    }

    // The main phases: pre (not on a resume), then steps from the resumed one.
    private async Task MainAsync(long start, CancellationToken cancellationToken)
    {
        string? stop = null;
        int errors = 0;
        IEnumerable<PlanStep> pre = _plan.From is null ? _plan.Pre : [];
        IEnumerable<PlanStep> steps = _plan.From is { } from
            ? _plan.Steps.SkipWhile(step => !string.Equals(step.Id, from, StringComparison.Ordinal))
            : _plan.Steps;
        foreach (PlanStep step in pre.Concat(steps))
        {
            if (stop is null && _time.GetElapsedTime(start + _pausedTicks) >= _plan.RunTime)
            {
                stop = Reason.RunTime;
            }

            if (stop is not null)
            {
                // The steps the run time left out weigh as a timeout of the run (section 4).
                StepRecord skipped = new()
                {
                    Step = step,
                    Status = StepStatus.Skipped,
                    Why = stop,
                    Severity = stop is "run-time" ? (int)ExitCode.Timeout : 0,
                };
                _records.Add(skipped);
                await AfterStepAsync(skipped, cancellationToken).ConfigureAwait(false);
                continue;
            }

            long deadline = start + _pausedTicks + Ticks(_plan.RunTime);
            StepRecord record = await StepAsync(step, deadline, cancellationToken).ConfigureAwait(false);
            await AskAsync(record, deadline, cancellationToken).ConfigureAwait(false);
            _records.Add(record);
            await AfterStepAsync(record, cancellationToken).ConfigureAwait(false);
            if (record.Status is StepStatus.Pass)
            {
                continue;
            }

            errors += record.Status is StepStatus.Error ? 1 : 0;
            bool goOn = _plan.Continue && step.Phase is PlanPhase.Steps && !_siteGone
                && record.Why is not ("restart" or "judge") && errors < PlanContract.BreakerErrors;
            stop = goOn ? null : "stopped";
        }
    }

    // What runs right after a record of the main phases is judged (the evidence shots of a check).
    // Its time is not the run's: a slow or failing shot never makes the run time skip a step. No
    // record: the main phases are over.
    private async Task AfterStepAsync(StepRecord? record, CancellationToken cancellationToken)
    {
        if (_afterStep is null)
        {
            return;
        }

        long begin = _time.GetTimestamp();
        _inShot = true;
        try
        {
            await _afterStep(this, record, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _inShot = false;
            _pausedTicks += _time.GetTimestamp() - begin;
        }
    }

    // The ask of a main step whose final verdict missed its address (section 5.1): filed, or
    // found filed before under the same key, once per step; the record ends its line with what
    // the queue did. Evidence and cleanup never ask, and a run with the asks off asks nothing. The
    // wait for the lock of the queue never runs past the deadline of the step; with no time left,
    // nothing is filed.
    private async Task AskAsync(StepRecord record, long deadline, CancellationToken cancellationToken)
    {
        if (_asks is null || !record.IsMain || record.Why is not ("miss" or "hidden") || record.Target.Length is 0)
        {
            return;
        }

        AskRequest request = new()
        {
            Plan = _plan.Id,
            PlanSha256 = _plan.Sha256,
            Run = _plan.RunId,
            Step = record.Step.Id,
            Command = record.Step.Command,
            Addr = record.Target,
            Screen = Screen(record.Step),
            BriefKey = _plan.BriefKey,
            Why = record.Why,
        };
        AskOutcome outcome;
        long left = deadline - _time.GetTimestamp();
        try
        {
            outcome = left <= 0
                ? new AskOutcome(AskOutcomeKind.Failed)
                : await _asks.FileAsync(request, Span(left), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A queue that failed in a way nobody foresaw, or a run stopped from outside while it
            // asked: nothing was filed, and the run goes on as it would have.
            outcome = new AskOutcome(AskOutcomeKind.Failed);
        }

        record.Ask = outcome.Id;
        record.AskKind = outcome.Kind;
        record.AskSuffix = outcome.Kind switch
        {
            AskOutcomeKind.Asked or AskOutcomeKind.AlreadyAsked => "; asked " + outcome.Id,
            AskOutcomeKind.Answered => "; answered " + outcome.Id + ": " + PlanStdout.Own(outcome.Addr ?? string.Empty, 60),
            AskOutcomeKind.Declined => "; declined " + outcome.Id,
            AskOutcomeKind.Busy => "; ask queue busy",
            AskOutcomeKind.Full => "; ask queue full",
            _ => "; ask not filed",
        };
    }

    // A runner of the plan in another session of the host, with no record and no ask: the reopen
    // route of a check runs the plan's first open and its reads there.
    internal static PlanRunner For(CompiledPlan plan, IPlanHost host, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(time);
        return new PlanRunner(plan, host, time, asks: null);
    }

    // The steps of one second route of a check, in the session of the runner, judged by the step
    // judge, within the time of a route; never kept in the records of the run, never asked. The
    // first non-pass decides the route: the steps after it are skipped ("stopped"), as are all
    // when the site went away.
    internal async Task<IReadOnlyList<StepRecord>> RouteAsync(IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(steps);
        List<StepRecord> records = [];
        long start = _time.GetTimestamp();
        TimeSpan limit = TimeSpan.FromSeconds(PlanContract.CleanupSeconds);
        bool stop = false;
        foreach (PlanStep step in steps)
        {
            if (stop || _siteGone || cancellationToken.IsCancellationRequested || _time.GetElapsedTime(start) >= limit)
            {
                records.Add(StepRecord.Skipped(step, stop || _siteGone || cancellationToken.IsCancellationRequested ? Reason.Stopped : Reason.RunTime));
                continue;
            }

            StepRecord record = await StepAsync(step, start + Ticks(limit), cancellationToken).ConfigureAwait(false);
            records.Add(record);
            stop = record.Status is not StepStatus.Pass;
        }

        return records;
    }

    // The screen of a step: the address of the plan's last open before it, in the order of pre
    // and steps, up to its '?'; empty when there is none. Plan text, never page text.
    private string Screen(PlanStep step) => ScreenOf(_plan, step);

    // The screen of a step of a plan (the ask key and the fact key, section 5.1 and section 2.6 of
    // docs/cases/0003-feedback-loop).
    internal static string ScreenOf(CompiledPlan plan, PlanStep step)
    {
        ArgumentNullException.ThrowIfNull(plan);
        string screen = string.Empty;
        foreach (PlanStep earlier in plan.Pre.Concat(plan.Steps))
        {
            if (ReferenceEquals(earlier, step))
            {
                break;
            }

            if (earlier.Command is "open" && earlier.Addr is { } addr)
            {
                int query = addr.IndexOf('?', StringComparison.Ordinal);
                screen = query < 0 ? addr : addr[..query];
            }
        }

        return screen;
    }

    // The evidence or the cleanup: always tried unless the site went away, within their own time;
    // a non-pass is a warning.
    private async Task SideAsync(
        IReadOnlyList<PlanStep> steps, long start, TimeSpan limit, CancellationToken cancellationToken)
    {
        foreach (PlanStep step in steps)
        {
            if (_siteGone || _time.GetElapsedTime(start) >= limit)
            {
                _records.Add(StepRecord.Skipped(step, _siteGone ? "stopped" : "run-time"));
                continue;
            }

            StepRecord record = await StepAsync(step, start + Ticks(limit), cancellationToken).ConfigureAwait(false);
            _records.Add(record);
            if (record.Status is not StepStatus.Pass)
            {
                _warnings.Add(PhaseName(step.Phase) + " " + step.Id + " " + Status(record.Status) + " " + record.Why);
            }
        }
    }

    // One step: sent, judged, and for a read with within_s tried again every 250 ms until it
    // matches, the site goes away, or its time or the run's time is up.
    private async Task<StepRecord> StepAsync(PlanStep step, long deadline, CancellationToken cancellationToken)
    {
        long start = _time.GetTimestamp();
        TimeSpan within = TimeSpan.FromSeconds(step.Expect.WithinSeconds ?? 0);
        TimeSpan retry = TimeSpan.FromMilliseconds(PlanContract.RetryMilliseconds);
        int polls = 0;
        while (true)
        {
            HostReply reply;
            try
            {
                polls++;
                reply = await _host.SendAsync(step.Command, step.Args, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Interrupted(step, start, polls);
            }

            StepVerdict verdict;
            string line;
            try
            {
                verdict = Verdict(step, reply, out line);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A judgement that failed in a way nobody foresaw (page text the readers did not
                // expect): the step is an error, the main phases stop, and evidence, cleanup and
                // the result file still happen. The text of the failure never reaches the output.
                return Record(step, StepVerdict.Error(Reason.Judge), reply, reply.Line, start, polls, ranOut: false);
            }

            bool retries = verdict.Status is not StepStatus.Pass && step.Expect.WithinSeconds is not null
                && reply.Code is not (int)ExitCode.Unavailable && verdict.Why is not Reason.Restart;
            bool inTime = _time.GetElapsedTime(start) + retry <= within;
            bool again = retries && inTime && _time.GetTimestamp() + Ticks(retry) < deadline;
            if (!again)
            {
                // The wait of within_s ran out: the read kept missing until its own time was up.
                return Record(step, verdict, reply, line, start, polls, ranOut: retries && !inTime);
            }

            try
            {
                await Task.Delay(retry, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Interrupted(step, start, polls);
            }
        }
    }

    // The record of a step the run was stopped in from outside: nothing more runs, the result is
    // still written. The step was sent: a write may have landed (the write guard counts it).
    private StepRecord Interrupted(PlanStep step, long start, int polls)
    {
        _siteGone = true;
        _warnings.Add("interrupted");
        return new StepRecord
        {
            Step = step,
            Status = StepStatus.Error,
            Why = Reason.Stopped,
            Severity = (int)ExitCode.Timeout,
            Ms = Ms(start),
            Polls = polls,
            Interrupted = true,
        };
    }

    // The verdict of one reply: a restart of the browser after a mark of this run is an error that
    // stops the run (its marks are lost); before any mark it is a warning.
    private StepVerdict Verdict(PlanStep step, HostReply reply, out string line)
    {
        line = AnswerReading.WithoutRestart(reply.Line, out bool restarted);

        // A restart a shot of a check met is the next step's to meet, as if no shot had run: the
        // shot never changes what the run judges.
        if (_inShot)
        {
            _restartPending |= restarted;
            return StepJudge.Judge(step, reply.Code, line, _plan.InCheck);
        }

        restarted |= _restartPending;
        _restartPending = false;
        if (restarted && _markTaken)
        {
            return StepVerdict.Error(Reason.Restart);
        }

        if (restarted)
        {
            _warnings.Add("restarted at " + step.Id);
        }

        return StepJudge.Judge(step, reply.Code, line, _plan.InCheck);
    }

    // The record of a step that ran, and what it tells the rest of the run.
    private StepRecord Record(
        PlanStep step, StepVerdict verdict, HostReply reply, string line, long start, int polls, bool ranOut)
    {
        // A judge error is the reader's, never the site's: it never ends the run as a lost site.
        bool siteError = verdict.Status is StepStatus.Error && verdict.Why is not Reason.Judge
            && reply.Code is (int)ExitCode.Unavailable;
        // A shot of a check that met a lost site leaves it to the next step to meet.
        if (siteError && !_inShot)
        {
            _siteGone = true;
        }

        if (verdict.Status is StepStatus.Pass && step.Command is "mark")
        {
            _markTaken = true;
        }

        if (step.Command is "open" && AnswerReading.Build(line) is { } build)
        {
            _build = build;
        }

        int severity = verdict.Status switch
        {
            StepStatus.Fail => (int)ExitCode.CheckFalse,
            StepStatus.Error => siteError ? (int)ExitCode.Unavailable : (int)ExitCode.Timeout,
            _ => 0,
        };
        return new StepRecord
        {
            Step = step,
            Status = verdict.Status,
            Why = verdict.Why,
            Want = verdict.Want,
            Exit = reply.Code,
            Answer = Redacted(step, reply.Line),
            Ms = Ms(start),
            Severity = severity,
            Polls = polls,
            RanOut = ranOut,
        };
    }

    // The answer as the stdout and the result file keep it: the answer of a set whose address looks
    // like a secret keeps only the address, never the value (section 7).
    private static string Redacted(PlanStep step, string line)
    {
        return step.Command is "set" && step.Addr is { } addr && PlanPlaceholders.IsSecretLike(addr)
            ? "set " + addr + "=(redacted)"
            : line;
    }

    // The milliseconds since a timestamp of the clock.
    private long Ms(long start) => (long)_time.GetElapsedTime(start).TotalMilliseconds;

    // The ticks of the clock in a span of time.
    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * _time.TimestampFrequency);

    // The span of time of a count of ticks of the clock.
    private TimeSpan Span(long ticks) => TimeSpan.FromSeconds((double)ticks / _time.TimestampFrequency);

    // The name of a phase as the result file writes it.
    internal static string PhaseName(PlanPhase phase)
    {
        return phase switch
        {
            PlanPhase.Pre => "pre",
            PlanPhase.Steps => "steps",
            PlanPhase.Evidence => "evidence",
            _ => "cleanup",
        };
    }

    // The name of a status as the result file writes it.
    internal static string Status(StepStatus status)
    {
        return status switch
        {
            StepStatus.Pass => "pass",
            StepStatus.Fail => "fail",
            StepStatus.Error => "error",
            _ => "skipped",
        };
    }
}
