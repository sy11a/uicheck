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

    private PlanRunner(CompiledPlan plan, IPlanHost host, TimeProvider time, IAskStore? asks)
    {
        _plan = plan;
        _host = host;
        _time = time;
        _asks = asks;
    }

    /// <summary>
    /// Runs the plan with the asks off.
    /// </summary>
    /// <param name="plan">The compiled plan.</param>
    /// <param name="host">The commands of the host.</param>
    /// <param name="time">The clock of the run.</param>
    /// <param name="cancellationToken">The token of the run: a cancel stops it like a lost site.</param>
    /// <returns>The outcome of the run.</returns>
    public static async Task<PlanRunResult> RunAsync(
        CompiledPlan plan, IPlanHost host, TimeProvider time, CancellationToken cancellationToken) =>
        await RunAsync(plan, host, time, asks: null, cancellationToken).ConfigureAwait(false);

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
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(time);

        PlanRunner runner = new(plan, host, time, asks);
        long start = time.GetTimestamp();
        await runner.MainAsync(start, cancellationToken).ConfigureAwait(false);
        await runner.SideAsync(plan.Evidence, start, plan.RunTime, cancellationToken).ConfigureAwait(false);
        await runner.SideAsync(
            plan.Cleanup, time.GetTimestamp(), TimeSpan.FromSeconds(PlanContract.CleanupSeconds), cancellationToken)
            .ConfigureAwait(false);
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
            if (stop is null && _time.GetElapsedTime(start) >= _plan.RunTime)
            {
                stop = "run-time";
            }

            if (stop is not null)
            {
                // The steps the run time left out weigh as a timeout of the run (section 4).
                _records.Add(new StepRecord
                {
                    Step = step,
                    Status = StepStatus.Skipped,
                    Why = stop,
                    Severity = stop is "run-time" ? (int)ExitCode.Timeout : 0,
                });
                continue;
            }

            long deadline = start + Ticks(_plan.RunTime);
            StepRecord record = await StepAsync(step, deadline, cancellationToken).ConfigureAwait(false);
            await AskAsync(record, deadline, cancellationToken).ConfigureAwait(false);
            _records.Add(record);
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

    // The screen of a step: the address of the plan's last open before it, in the order of pre
    // and steps, up to its '?'; empty when there is none. Plan text, never page text.
    private string Screen(PlanStep step)
    {
        string screen = string.Empty;
        foreach (PlanStep earlier in _plan.Pre.Concat(_plan.Steps))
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
        while (true)
        {
            HostReply reply;
            try
            {
                reply = await _host.SendAsync(step.Command, step.Args, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Interrupted(step, start);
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
                return Record(step, StepVerdict.Error("judge"), reply, reply.Line, start);
            }

            bool again = verdict.Status is not StepStatus.Pass && step.Expect.WithinSeconds is not null
                && reply.Code is not (int)ExitCode.Unavailable && verdict.Why is not "restart"
                && _time.GetElapsedTime(start) + retry <= within
                && _time.GetTimestamp() + Ticks(retry) < deadline;
            if (!again)
            {
                return Record(step, verdict, reply, line, start);
            }

            try
            {
                await Task.Delay(retry, _time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Interrupted(step, start);
            }
        }
    }

    // The record of a step the run was stopped in from outside: nothing more runs, the result is
    // still written.
    private StepRecord Interrupted(PlanStep step, long start)
    {
        _siteGone = true;
        _warnings.Add("interrupted");
        return new StepRecord
        {
            Step = step,
            Status = StepStatus.Error,
            Why = "stopped",
            Severity = (int)ExitCode.Timeout,
            Ms = Ms(start),
        };
    }

    // The verdict of one reply: a restart of the browser after a mark of this run is an error that
    // stops the run (its marks are lost); before any mark it is a warning.
    private StepVerdict Verdict(PlanStep step, HostReply reply, out string line)
    {
        line = AnswerReading.WithoutRestart(reply.Line, out bool restarted);
        if (restarted && _markTaken)
        {
            return StepVerdict.Error("restart");
        }

        if (restarted)
        {
            _warnings.Add("restarted at " + step.Id);
        }

        return StepJudge.Judge(step, reply.Code, line);
    }

    // The record of a step that ran, and what it tells the rest of the run.
    private StepRecord Record(PlanStep step, StepVerdict verdict, HostReply reply, string line, long start)
    {
        // A judge error is the reader's, never the site's: it never ends the run as a lost site.
        bool siteError = verdict.Status is StepStatus.Error && verdict.Why is not "judge"
            && reply.Code is (int)ExitCode.Unavailable;
        if (siteError)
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
