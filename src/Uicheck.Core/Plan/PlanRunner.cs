using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The run of a compiled plan: pre, steps, evidence, cleanup, through the commands of
/// the host, with no model in the loop. A read may retry through <c>within_s</c>; nothing else
/// retries. <c>on_fail</c> stop ends the main phases at the first non-pass, continue goes on until
/// 3 errors; exit 3 stops everything and skips cleanup; evidence and cleanup failures are warnings.
/// </summary>
public sealed class PlanRunner
{
    private readonly CompiledPlan _plan;
    private readonly IPlanHost _host;

    // The want of a step whose answer said a native dialog no arm answered.
    private const string NoDialog = "no dialog";

    // The answer of TopAsync when the run was stopped from outside while the host was asked.
    private static readonly HostReply _stoppedTop = new(Reason.Stopped, (int)ExitCode.Timeout);
    private readonly TimeProvider _time;
    private readonly IAskStore? _asks;
    private readonly List<StepRecord> _records = [];
    private readonly List<string> _warnings = [];

    // Tells whether the run is of a check whose main steps switch a tab or a frame: a restart
    // numbers the tabs from t1 again and puts each at its top, so the tab and the frame the check
    // took for a later read may not be the one it runs in.
    private readonly bool _scoped;

    private bool _markTaken;
    private bool _siteGone;
    private string? _build;
    private Func<PlanRunner, StepRecord?, CancellationToken, Task>? _afterStep;
    private long _pausedTicks;
    private bool _inShot;
    private bool _restartPending;

    // A native dialog no arm answered that a shot of a check met: the next step meets it.
    private bool _dialogPending;

    // The arm a plan dialog step set may still be on the session: it covers the run of the step
    // that follows it (never the run of a shot); it is gone when that run ends, whatever its
    // verdict, and one still set at the end of the main phases or of the run is dropped there.
    private bool _planArm;

    // The site of the run went away in a step (exit 3), not a stop from outside: its host holds no
    // arm, and no drop is sent to it (a send could start a new host or browser).
    private bool _hostLost;

    // The polls of the step being sent and the exit code of its last send (below 0 when none came
    // back): what the end of a step's run reads, however the send loop ended.
    private int _sentPolls;
    private int _sentCode = -1;

    // The time a drop of a plan arm may take: its own, never the run's, so a stop of the run still
    // drops the arm and a host that vanished cannot hang the stop.
    private static readonly TimeSpan _dropTime = TimeSpan.FromSeconds(5);

    private PlanRunner(CompiledPlan plan, IPlanHost host, TimeProvider time, IAskStore? asks)
    {
        _plan = plan;
        _host = host;
        _time = time;
        _asks = asks;
        _scoped = plan.InCheck && plan.Pre.Concat(plan.Steps).Any(step => step.Command is "tab" or "frame");
    }

    /// <summary>
    /// Runs the plan. A step of pre or steps whose final verdict is a miss or a hidden address
    /// files an ask in the queue, when there is one; the run never waits for it.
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
    // phases, before the evidence and the cleanup (the second routes of a check: the marks and
    // the requests of the main phases are there).
    // afterStep, when given, runs in the session right after each record of pre and steps is
    // judged, whatever its status, and once more with no record when the main phases are over,
    // before afterMain (the evidence shots of a check). Neither adds a record.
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
        long start;
        try
        {
            start = await runner.PhasesAsync(afterMain, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The end of the run, however it ends (a stop from outside, a failure nobody foresaw):
            // a plan arm still set (a dialog step of the evidence or the cleanup whose step never
            // ran, or one a stop left) is dropped here.
            await runner.DropPlanArmAsync("run").ConfigureAwait(false);
        }

        return new PlanRunResult(
            plan, runner._records, runner._warnings, runner._build, (long)time.GetElapsedTime(start).TotalMilliseconds);
    }

    // The phases of a run: main, the shots after it, afterMain, evidence, cleanup. Answers the
    // timestamp the run's time counts from.
    private async Task<long> PhasesAsync(
        Func<PlanRunner, IReadOnlyList<StepRecord>, CancellationToken, Task>? afterMain,
        CancellationToken cancellationToken)
    {
        PlanRunner runner = this;
        CompiledPlan plan = _plan;
        TimeProvider time = _time;

        // A run from its first step starts at the main frame of the current tab; a resumed run
        // (--from) goes on in the tab and the frame the session is in.
        HostReply? notTop = plan.From is null ? await runner.TopAsync(cancellationToken).ConfigureAwait(false) : null;

        long start = time.GetTimestamp();
        if (notTop is null)
        {
            await runner.MainAsync(start, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await runner.NotTopAsync(notTop, cancellationToken).ConfigureAwait(false);
        }

        // The main phases are over: a plan arm still set (the step it covers never ran) is
        // dropped here, so no second route of a check meets it.
        await runner.DropPlanArmAsync("main").ConfigureAwait(false);

        await runner.AfterStepAsync(record: null, cancellationToken).ConfigureAwait(false);

        if (afterMain is not null && !runner._siteGone && !cancellationToken.IsCancellationRequested)
        {
            await afterMain(runner, [.. runner._records], cancellationToken).ConfigureAwait(false);
        }

        // The evidence and the cleanup each start at the main frame of the current tab, in every
        // run (see SideAsync), whatever frame the main phases or second routes left current.
        await runner.SideAsync(plan.Evidence, start + runner._pausedTicks, plan.RunTime, cancellationToken).ConfigureAwait(false);

        // When no step of pre and steps passed and no write of theirs was sent, nothing ran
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

        return start;
    }

    // The steps of the main phases: pre (not on a resume), then steps from the resumed one.
    private IEnumerable<PlanStep> MainSteps()
    {
        IEnumerable<PlanStep> pre = _plan.From is null ? _plan.Pre : [];
        IEnumerable<PlanStep> steps = _plan.From is { } from
            ? _plan.Steps.SkipWhile(step => !string.Equals(step.Id, from, StringComparison.Ordinal))
            : _plan.Steps;
        return pre.Concat(steps);
    }

    // The main phases of a run whose host did not set it at the top (notTop, its reply): no step
    // is sent. The first step is recorded with that reply as the error of a host that could not
    // take it, or as interrupted when the run was stopped from outside meanwhile; the others are
    // stopped.
    private async Task NotTopAsync(HostReply notTop, CancellationToken cancellationToken)
    {
        bool first = true;
        foreach (PlanStep step in MainSteps())
        {
            StepRecord unsent = first ? Unsent(step, notTop) : Skipped(step, Reason.Stopped);
            first = false;
            _records.Add(unsent);
            await AfterStepAsync(unsent, cancellationToken).ConfigureAwait(false);
        }
    }

    // The main phases: pre (not on a resume), then steps from the resumed one.
    private async Task MainAsync(long start, CancellationToken cancellationToken)
    {
        string? stop = null;
        int errors = 0;
        foreach (PlanStep step in MainSteps())
        {
            if (stop is null && _time.GetElapsedTime(start + _pausedTicks) >= _plan.RunTime)
            {
                stop = Reason.RunTime;
            }

            if (stop is not null)
            {
                StepRecord skipped = Skipped(step, stop);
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

    // The ask of a main step whose final verdict missed its address: filed, or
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

    // Tells whether a step of the main phases was sent: a main phase that sent none never started.
    internal bool MainStarted => _records.Exists(record => record.IsMain && record.Polls > 0);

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

    // A second route of a check: the steps of the route (RouteAsync) from the main frame of the
    // current tab of the session. An evidence shot of a check is no route: it runs through
    // RouteAsync alone, in the frame the plan is in, and never moves it.
    // A route whose session the host did not set at the top runs no step: its first step is
    // recorded with that reply as the error of a host that could not take it (a busy host is
    // busy, as for the first main step), the others are stopped; when the run was stopped from
    // outside meanwhile, its first step is interrupted.
    internal async Task<IReadOnlyList<StepRecord>> SecondRouteAsync(IReadOnlyList<PlanStep> steps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(steps);
        HostReply? notTop = await TopAsync(cancellationToken).ConfigureAwait(false);
        if (ReferenceEquals(notTop, _stoppedTop))
        {
            return StoppedAt(steps);
        }

        if (notTop is not null)
        {
            return [.. steps.Select((step, index) => index is 0 ? NotTop(step, notTop) : StepRecord.Skipped(step, Reason.Stopped))];
        }

        return await RouteAsync(steps, cancellationToken).ConfigureAwait(false);
    }

    // The records of steps whose first one the run was stopped at from outside before it was
    // sent: that one is interrupted (the run ends as for a stop during a step: nothing more is
    // sent, the result is still written), the others are stopped.
    private List<StepRecord> StoppedAt(IReadOnlyList<PlanStep> steps)
    {
        List<StepRecord> records = [];
        foreach (PlanStep step in steps)
        {
            records.Add(records.Count is 0 ? Interrupted(step, _time.GetTimestamp(), polls: 0) : StepRecord.Skipped(step, Reason.Stopped));
        }

        return records;
    }

    // The record of the first step of a run, never sent, whose host did not set it at the top.
    private StepRecord Unsent(PlanStep step, HostReply notTop) =>
        ReferenceEquals(notTop, _stoppedTop) ? Interrupted(step, _time.GetTimestamp(), polls: 0) : NotTop(step, notTop);

    // A run from its first step, every second route of a check, and the evidence and the cleanup
    // of every run start at the main frame of the current tab of their session, never in a frame
    // an earlier command left current. It is no step and no record. Null when the host did it;
    // otherwise the reply that says why not: a reply other than exit 0, or, for a failure of the
    // request that is not a stop of the run, the answer of a command that failed (exit 3). No
    // step is then sent in that frame. A stop of the run from outside meanwhile answers
    // _stoppedTop: the run ends as for a stop during a step.
    private async Task<HostReply?> TopAsync(CancellationToken cancellationToken)
    {
        HostReply reply;
        try
        {
            reply = await _host.TopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return _stoppedTop;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new HostReply("command failed: " + PlanContract.TopCommand, (int)ExitCode.Unavailable);
        }

        return reply.Code is (int)ExitCode.Ok ? null : reply;
    }

    // The record of a main step the run left out: the steps the run time left out weigh as a
    // timeout of the run.
    private static StepRecord Skipped(PlanStep step, string why)
    {
        return new StepRecord
        {
            Step = step,
            Status = StepStatus.Skipped,
            Why = why,
            Severity = why is "run-time" ? (int)ExitCode.Timeout : 0,
        };
    }

    // The record of the first step of a run whose host did not set it at the top: the step was not
    // sent, and the reply of the host is its answer, an error named as an exit the step did not
    // expect is named (whatever the step expects: nothing was read).
    private StepRecord NotTop(PlanStep step, HostReply reply)
    {
        StepVerdict verdict = StepVerdict.Error(Reason.Of(reply.Code, reply.Line, _plan.InCheck) ?? Reason.Site);
        return Record(step, verdict, reply, reply.Line, _time.GetTimestamp(), polls: 0, ranOut: false);
    }

    // The screen of a step: the address of the plan's last open before it, in the order of pre
    // and steps, up to its '?'; empty when there is none. Plan text, never page text.
    private string Screen(PlanStep step) => ScreenOf(_plan, step);

    // The screen of a step of a plan (the ask key and the fact key). With the tab of every main
    // step given (in the order of pre and steps, as the scope walk of a check tells them), only an
    // open that ran in the step's own tab counts: a read in one tab is never filed under the
    // screen another tab opened. A step that is no main step, or no tabs given, takes the plan's
    // last open before it whatever its tab.
    internal static string ScreenOf(CompiledPlan plan, PlanStep step, IReadOnlyList<string>? tabs = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<PlanStep> main = [.. plan.Pre, .. plan.Steps];
        int at = main.FindIndex(earlier => ReferenceEquals(earlier, step));
        IReadOnlyList<string> kept = tabs ?? [];
        string? tab = at >= 0 && at < kept.Count ? kept[at] : null;
        string screen = string.Empty;
        for (int index = 0; index < (at < 0 ? main.Count : at); index++)
        {
            PlanStep earlier = main[index];
            bool sameTab = tab is null || (index < kept.Count && string.Equals(kept[index], tab, StringComparison.Ordinal));
            if (earlier.Command is "open" && earlier.Addr is { } addr && sameTab)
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
        // The phase starts at the main frame of the current tab; a host that did not set it there
        // runs no step of the phase: each is stopped, a warning (the first is interrupted when the
        // run was stopped from outside meanwhile).
        if (steps.Count > 0 && !_siteGone && _time.GetElapsedTime(start) < limit
            && await TopAsync(cancellationToken).ConfigureAwait(false) is { } notTop)
        {
            IReadOnlyList<StepRecord> unsent = ReferenceEquals(notTop, _stoppedTop)
                ? StoppedAt(steps)
                : [.. steps.Select(step => StepRecord.Skipped(step, Reason.Stopped))];
            foreach (StepRecord record in unsent)
            {
                _records.Add(record);
                _warnings.Add(PhaseName(record.Step.Phase) + " " + record.Step.Id + " " + Status(record.Status) + " " + record.Why);
            }

            return;
        }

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
    // matches, the site goes away, or its time or the run's time is up. The run of the step is
    // what the arm of a plan dialog step before it covers (never the run of a shot): whatever
    // its verdict, the arm is gone when the run ends. A run stopped from outside, or a step whose
    // send or judgement failed in a way nobody foresaw, leaves no arm behind either.
    private async Task<StepRecord> StepAsync(PlanStep step, long deadline, CancellationToken cancellationToken)
    {
        bool covered = !_inShot && _planArm;
        bool finished = false;
        _sentPolls = 0;
        _sentCode = -1;
        try
        {
            StepRecord record = await StepSentAsync(step, deadline, cancellationToken).ConfigureAwait(false);
            finished = true;
            return record;
        }
        finally
        {
            // The end of the run of the step: a dialog step leaves the arm it set to the step that
            // follows (a send with no reply may have set it), and the step a plan arm covered
            // leaves no arm behind.
            bool drop = false;
            if (step.Command is "dialog")
            {
                _planArm = _sentPolls > 0 && _sentCode is (int)ExitCode.Ok or < 0;
            }
            else if (covered)
            {
                _planArm = false;
                drop = true;
            }

            // A stop of the run or a failure of the step: nothing follows that the arm covers.
            if (_planArm && (!finished || cancellationToken.IsCancellationRequested))
            {
                _planArm = false;
                drop = true;
            }

            if (drop && await DropArmAsync().ConfigureAwait(false) is { } dropped)
            {
                _ = AnswerReading.Own(dropped.Line, out bool restarted);
                _restartPending |= restarted;
                _dialogPending |= TabNoteReader.HasUnarmedDialog(dropped.Line);
            }
        }
    }

    // One step sent and judged: for a read with within_s, tried again every 250 ms until it
    // matches, the site goes away, or its time or the run's time is up. The polls the step took
    // and the exit code of its last send (below 0 when none came back) are kept in _sentPolls and
    // _sentCode as they go, so the end of the step reads them however the loop ended.
    private async Task<StepRecord> StepSentAsync(PlanStep step, long deadline, CancellationToken cancellationToken)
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
                _sentPolls = polls;
                _sentCode = -1;
                reply = await _host.SendAsync(step.Command, step.Args, cancellationToken).ConfigureAwait(false);
                _sentCode = reply.Code;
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

            // A dialog the answer said is said once: a read tried again would no longer see it.
            bool retries = verdict.Status is not StepStatus.Pass && step.Expect.WithinSeconds is not null
                && reply.Code is not (int)ExitCode.Unavailable && verdict.Why is not (Reason.Restart or Reason.Dialog);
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

    // The arm the run of a plan set is taken away: the session's dialogs are disarmed, and a
    // dialog or a restart that came since the answer before it (their notes ride the answer of the
    // drop) is the caller's to read. The send never starts a host (the senders of the executable
    // send dialog disarm with no start) and has its own short time, never the run's token: a stop
    // of the run still drops, and a host that vanished cannot hang it. A site the run lost (exit 3)
    // holds no arm and is sent nothing. Best effort: a host that could not take it drops nothing.
    private async Task<HostReply?> DropArmAsync()
    {
        if (_hostLost)
        {
            return null;
        }

        using CancellationTokenSource own = new(_dropTime, _time);
        try
        {
            return await _host.SendAsync("dialog", ["disarm"], own.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    // The backstop drop of a plan arm still set: at the end of the main phases ("main") and at the
    // end of the run ("run"), so no arm the plan set outlives the step it covers. A restart its
    // answer says is the next step's to meet; a native dialog no arm answered that its answer says
    // is a warning of the run.
    private async Task DropPlanArmAsync(string where)
    {
        if (!_planArm)
        {
            return;
        }

        _planArm = false;
        if (await DropArmAsync().ConfigureAwait(false) is not { } dropped)
        {
            return;
        }

        _ = AnswerReading.Own(dropped.Line, out bool restarted);
        _restartPending |= restarted;
        if (!TabNoteReader.HasUnarmedDialog(dropped.Line))
        {
            return;
        }

        _warnings.Add("dialog unarmed at end of " + where);
    }

    // The record of a step the run was stopped in from outside: nothing more runs, the result is
    // still written. A step that was sent may have landed as a write (the write guard counts it);
    // one stopped before it was sent (polls 0) did not.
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
    // stops the run (its marks are lost), as is any restart in the run of a check whose main steps
    // switch a tab or a frame (its tabs are renumbered and at their top); otherwise it is a warning.
    // A native dialog no arm answered, said by the notes of the answer, makes the step a fail
    // (Dialogged); the notes themselves are never judged as the answer.
    private StepVerdict Verdict(PlanStep step, HostReply reply, out string line)
    {
        line = AnswerReading.Own(reply.Line, out bool restarted);
        bool dialog = TabNoteReader.HasUnarmedDialog(reply.Line);

        // A restart or a dialog a shot of a check met is the next step's to meet, as if no shot had
        // run: the shot never changes what the run judges.
        if (_inShot)
        {
            _restartPending |= restarted;
            _dialogPending |= dialog;
            return StepJudge.Judge(step, reply.Code, line, _plan.InCheck);
        }

        restarted |= _restartPending;
        _restartPending = false;
        dialog |= _dialogPending;
        _dialogPending = false;
        if (restarted && (_markTaken || _scoped))
        {
            return StepVerdict.Error(Reason.Restart);
        }

        if (restarted)
        {
            _warnings.Add("restarted at " + step.Id);
        }

        StepVerdict verdict = StepJudge.Judge(step, reply.Code, line, _plan.InCheck);
        return dialog ? Dialogged(verdict) : verdict;
    }

    // The verdict of a step whose answer said a native dialog no arm answered: a fail with the why
    // dialog, whatever else the step expected (the page did what the step did not foresee). An
    // error stays the error it is: exit 3 and 4 decide how the run goes on.
    private static StepVerdict Dialogged(StepVerdict verdict) =>
        verdict.Status is StepStatus.Error ? verdict : StepVerdict.Fail(Reason.Dialog, NoDialog);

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
            _hostLost = true;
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
    // like a secret keeps only the address, never the value.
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
