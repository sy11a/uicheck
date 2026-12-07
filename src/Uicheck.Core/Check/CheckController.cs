using System.Globalization;
using System.Security.Cryptography;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

/// <summary>
/// The run of a compiled check: attempts
/// 1..<c>limits.attempts</c>, each in its own session <c>check-&lt;id&gt;-&lt;n&gt;</c>, ended before its
/// first step and at its end. The class of the reason of the first non-pass decides, by fixed
/// rules and no model: env-transient runs the check again after a backoff while the write guard
/// allows it; env-terminal is blocked; grounding is blocked on its ask; a prediction miss goes
/// through triage. One run of a check id at a time (its lock); the verdict file and the stdout.
/// </summary>
public static class CheckController
{
    /// <summary>
    /// The waits of a clock: a check run outside a test waits on its own clock.
    /// </summary>
    /// <param name="time">The clock.</param>
    /// <returns>The waits.</returns>
    public static ICheckDelay DelayOf(TimeProvider time) => new ClockDelay(time);

    /// <summary>
    /// A random number from 0 to 1 for the jitter of the backoff (no secret rests on it).
    /// </summary>
    /// <returns>The number.</returns>
    public static double RandomJitter() => RandomNumberGenerator.GetInt32(0, 1_000_001) / 1_000_000d;

    /// <summary>
    /// Runs the check and writes its files.
    /// </summary>
    /// <param name="check">The compiled check.</param>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="hostFor">The host of the site for a session.</param>
    /// <param name="time">The clock of the run.</param>
    /// <param name="delay">The waits of the run: the backoff, the pause between two ends.</param>
    /// <param name="jitter">The source of the jitter of the backoff: a number from 0 to 1.</param>
    /// <param name="asks">The ask queue of the site; null when the profile has the asks off.</param>
    /// <param name="cancellationToken">The token of the run: a cancel stops it as an interrupt.</param>
    /// <returns>The outcome: the exit, the stdout lines and the verdict file.</returns>
    public static async Task<CheckOutcome> RunAsync(
        CompiledCheck check,
        string stateDirectory,
        Func<string, IPlanHost> hostFor,
        TimeProvider time,
        ICheckDelay delay,
        Func<double> jitter,
        IAskStore? asks,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(hostFor);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(delay);
        ArgumentNullException.ThrowIfNull(jitter);

        // Every path of the run is built from the state directory in full form: the verdict
        // stores them, and the lint takes only a path in its own full form.
        stateDirectory = HostPaths.NormaliseStateDirectory(stateDirectory);

        // One run of a check id at a time: a second one runs nothing.
        using CheckLock? held = CheckLock.TryTake(stateDirectory, check.Id);
        if (held is null)
        {
            return new CheckOutcome((int)ExitCode.Timeout, [CheckContract.BusyHead + check.Id], verdictPath: null);
        }

        // The fact index: every asserted fact looked up and the open line written
        // before the first attempt; the verdict lines after the verdict file. Never fatal.
        FactIndex index = new(stateDirectory, time);
        FactIndex.Lookup facts = await index.OpenAsync(check, cancellationToken).ConfigureAwait(false);

        CheckRun run = new(check, stateDirectory, hostFor, time, delay, jitter, asks);
        CheckVerdict verdict = await run.DecideAsync(cancellationToken).ConfigureAwait(false);
        verdict = verdict with
        {
            Triage = run.Triage,
            Flags = facts.Flags,
            ExpectChangedAfter = facts.ExpectChangedAfter,
            Leftovers = run.Leftovers,
        };
        IReadOnlyList<CheckAttempt> attempts = run.Attempts;
        string? unwritten = VerdictFile.Write(stateDirectory, check, verdict, attempts, facts, out string? verdictPath);
        string? unclosed = await index.CloseAsync(
            check,
            verdict,
            attempts.LastOrDefault(attempt => attempt.Result is not null),
            verdictPath is null ? null : Path.GetFileName(verdictPath))
            .ConfigureAwait(false);
        IReadOnlyList<string> lines = CheckStdout.Lines(check, verdict, attempts, verdictPath, unwritten, unclosed);
        return new CheckOutcome(verdict.Exit, lines, verdictPath);
    }

    // The waits of the clock of the run.
    private sealed class ClockDelay(TimeProvider time) : ICheckDelay
    {
        public async Task DelayAsync(TimeSpan span, CancellationToken cancellationToken) =>
            await Task.Delay(span, time, cancellationToken).ConfigureAwait(false);
    }

    // One run of a check: its attempts, its triage steps, and the decision.
    private sealed class CheckRun(
        CompiledCheck check,
        string stateDirectory,
        Func<string, IPlanHost> hostFor,
        TimeProvider time,
        ICheckDelay delay,
        Func<double> jitter,
        IAskStore? asks)
    {
        private readonly List<CheckAttempt> _attempts = [];
        private readonly List<string> _triage = [];
        private readonly List<string> _leftovers = [];
        private DateTime _stamp = FirstStamp(check.Plan.RunId, time);

        internal IReadOnlyList<CheckAttempt> Attempts => _attempts;

        internal IReadOnlyList<string> Triage => [.. _triage];

        internal IReadOnlyList<string> Leftovers => [.. _leftovers];

        // The attempts and the verdict, the write guard and the triage.
        internal async Task<CheckVerdict> DecideAsync(CancellationToken cancellationToken)
        {
            await SweepAsync().ConfigureAwait(false);
            StepRecord? missed = null;
            long waited = 0;
            for (int number = 1; ; number++)
            {
                // The triage rerun runs no second route: its outcome is read against the miss alone.
                CheckAttempt attempt = await AttemptAsync(number, routes: missed is null, cancellationToken).ConfigureAwait(false);
                attempt.WaitMs = waited;
                waited = 0;
                _attempts.Add(attempt);
                if (cancellationToken.IsCancellationRequested || attempt.InterruptedRecord is not null)
                {
                    return Interrupted(attempt.InterruptedRecord);
                }

                if (missed is not null)
                {
                    return AfterRerun(attempt, missed);
                }

                Turn turn = Judge(attempt);
                if (turn.Verdict is { } verdict)
                {
                    return verdict;
                }

                missed = turn.Missed;
                if (turn.Backoff is not { } backoff)
                {
                    continue;
                }

                try
                {
                    await delay.DelayAsync(backoff, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return Interrupted(record: null);
                }

                waited = (long)backoff.TotalMilliseconds;
            }
        }

        // The sessions an earlier run of the id may have left (killed in attempt 2 or 3, or its
        // last end failed), ended before attempt 1 under the lock of the id: check-<id>-1-v,
        // then check-<id>-<n> and its -v for n = 2..3. Attempt 1 ends its own
        // session itself. An end never starts a host; the sessions not ended are recorded.
        private async Task SweepAsync()
        {
            for (int number = 1; number <= CheckContract.MaxAttempts; number++)
            {
                string[] sessions = number is 1
                    ? [CheckContract.RouteSession(check.Id, number)]
                    : [CheckContract.Session(check.Id, number), CheckContract.RouteSession(check.Id, number)];
                foreach (string session in sessions)
                {
                    if (!await EndAsync(hostFor(session)).ConfigureAwait(false))
                    {
                        _leftovers.Add(session);
                    }
                }
            }
        }

        // What one attempt (not a triage rerun) leads to: a verdict, a backoff and the next
        // attempt, or the triage rerun of a missed step. The class of the first non-pass decides.
        private Turn Judge(CheckAttempt attempt)
        {
            if (attempt.NotStarted)
            {
                return Transient(attempt, Reason.Busy, record: null);
            }

            StepRecord? first = attempt.FirstNonPass;
            if (attempt.Result is null)
            {
                return new Turn(Verdict(CheckContract.Unverified, CheckContract.Untriaged, CheckContract.NextHuman, ExitCode.CheckFalse, record: null));
            }

            if (first is null)
            {
                return AllPass(attempt);
            }

            string word = first.Why ?? CheckContract.Untriaged;

            // A native dialog no arm answered is the page's own behaviour, not a reading of the
            // fact: no triage and no rerun would tell more. The check is unverified.
            if (word is Reason.Dialog)
            {
                return new Turn(Verdict(CheckContract.Unverified, word, CheckContract.NextHuman, ExitCode.CheckFalse, first));
            }

            return Reason.ClassOf(word) switch
            {
                ReasonClass.EnvTransient => Transient(attempt, word, first),
                ReasonClass.EnvTerminal => new Turn(Verdict(CheckContract.Blocked, word, CheckContract.NextHuman, ExitCode.Unavailable, first)),
                ReasonClass.Grounding => new Turn(Verdict(CheckContract.Blocked, word, NextOfAsk(first), ExitCode.CheckFalse, first)),
                ReasonClass.Caller => new Turn(Verdict(CheckContract.Unverified, word, CheckContract.NextRevise, ExitCode.CheckFalse, first)),
                ReasonClass.Prediction => TriageToRerun(attempt, first),
                _ => new Turn(Verdict(CheckContract.Unverified, word, CheckContract.NextHuman, ExitCode.CheckFalse, first)),
            };
        }

        // An env-transient reason: the write guard first, then the attempts that are left.
        private Turn Transient(CheckAttempt attempt, string word, StepRecord? record)
        {
            if (Guard() is { } refused)
            {
                return new Turn(refused);
            }

            return attempt.Number >= check.Attempts ? new Turn(UsedUp(word, record)) : new Turn(Verdict: null, Backoff(attempt.Number));
        }

        // Triage of a prediction miss up to its rerun: the environment, the second
        // route, then the rerun once when the write guard allows it and an attempt is left. A
        // turn with no verdict and the missed step when the rerun is to run.
        private Turn TriageToRerun(CheckAttempt attempt, StepRecord missed)
        {
            _triage.Add(CheckContract.TriageEnvironment);
            if (Environment(attempt) is { } environment)
            {
                return new Turn(Verdict(CheckContract.Unverified, environment, CheckContract.NextHuman, ExitCode.CheckFalse, missed));
            }

            if (SecondRoute(attempt, missed) is { } routed)
            {
                return routed;
            }

            if (Guard() is { } refused)
            {
                return new Turn(refused);
            }

            if (attempt.Number >= check.Attempts)
            {
                return new Turn(Verdict(CheckContract.Unverified, CheckContract.NoRerun, CheckContract.NextHuman, ExitCode.CheckFalse, missed));
            }

            _triage.Add(CheckContract.TriageRerun);
            return new Turn(Verdict: null, Missed: missed);
        }

        // Triage step 1: the plan's cache said stale; its errors were over 0 with no step that
        // expects any; the build the run met is not the check's (none met counts as another).
        private string? Environment(CheckAttempt attempt)
        {
            List<StepRecord> main = [.. attempt.Main];
            if (main.Exists(record => record.Step.Command is "cache" && record.Answer is { } answer
                && AnswerReading.Stale(AnswerReading.Own(answer, out _)) is "yes"))
            {
                return Reason.Stale;
            }

            bool expected = check.Plan.Pre.Concat(check.Plan.Steps)
                .Any(step => step.Command is "errors" && (step.Expect.Console > 0 || step.Expect.Page > 0));
            bool errors = main.Exists(record => record.Step.Command is "errors" && record.Answer is { } answer
                && AnswerReading.Errors(AnswerReading.Own(answer, out _)) is { } counts
                && counts.Console + counts.Page > 0);
            if (!expected && errors)
            {
                return Reason.Errors;
            }

            return check.Build is { } build && !string.Equals(attempt.Result?.Build, build, StringComparison.Ordinal)
                ? CheckContract.BuildDiffers
                : null;
        }

        // Triage step 2: the second routes of the missed step, when it has any (they ran in the
        // attempt). A route that agrees with the expectation while the main read does not is a
        // reading problem: routes-differ. A route that could not be read (or did not run) leaves
        // the miss unverified: route-miss, never a mismatch, unless a host that was busy kept it
        // from being read: then the attempt is busy, as for a main step that met it. Routes that
        // missed as the main read did let the triage go on.
        private Turn? SecondRoute(CheckAttempt attempt, StepRecord missed)
        {
            int defined = check.Routes.Count(route => string.Equals(route.For, missed.Step.Id, StringComparison.Ordinal));
            if (defined is 0)
            {
                return null;
            }

            _triage.Add(CheckContract.TriageRoute);
            List<CheckRouteRun> runs = [.. attempt.Routes.Where(run => string.Equals(run.Route.For, missed.Step.Id, StringComparison.Ordinal))];
            if (runs.Exists(run => run.Outcome is CheckContract.RouteAgree))
            {
                return new Turn(Verdict(CheckContract.Unverified, CheckContract.RoutesDiffer, CheckContract.NextHuman, ExitCode.CheckFalse, missed));
            }

            if (BusyRoute(runs) is { } busy)
            {
                attempt.RouteBusy = true;
                return Transient(attempt, Reason.Busy, busy);
            }

            CheckRouteRun? unread = runs.Find(run => run.Outcome is CheckContract.RouteMissed);
            return unread is not null || runs.Count < defined
                ? new Turn(Verdict(CheckContract.Unverified, CheckContract.RouteMiss, CheckContract.NextRevise, ExitCode.CheckFalse, unread?.Deciding ?? missed))
                : null;
        }

        // The record of a host that was busy and kept a route from being read: the deciding
        // record of the first route that met it; null when none did.
        private static StepRecord? BusyRoute(IEnumerable<CheckRouteRun> runs) =>
            runs.Select(run => run.Deciding).FirstOrDefault(record => record is { Status: StepStatus.Error, Why: Reason.Busy });

        // An attempt whose main steps all passed: with no second route the best is
        // single-route; a route that answered other than its expectation is routes-differ; a
        // route that a busy host kept from being read makes the attempt busy, as for a main step
        // that met it; a route that could not be read otherwise (or did not run) is route-miss;
        // every route agreeing is verified-pass, unless the no-before cap holds the check below it.
        private Turn AllPass(CheckAttempt attempt)
        {
            if (check.Routes.Count is 0)
            {
                return new Turn(Verdict(CheckContract.Unverified, check.Cap ?? CheckContract.SingleRoute, CheckContract.NextHuman, ExitCode.CheckFalse, record: null));
            }

            if (attempt.Routes.FirstOrDefault(run => run.Outcome is CheckContract.RouteDiffer) is { } differs)
            {
                return new Turn(Verdict(CheckContract.Unverified, CheckContract.RoutesDiffer, CheckContract.NextHuman, ExitCode.CheckFalse, differs.Deciding));
            }

            if (BusyRoute(attempt.Routes) is { } busy)
            {
                attempt.RouteBusy = true;
                return Transient(attempt, Reason.Busy, busy);
            }

            CheckRouteRun? unread = attempt.Routes.FirstOrDefault(run => run.Outcome is CheckContract.RouteMissed);
            if (unread is not null || attempt.Routes.Count < check.Routes.Count)
            {
                return new Turn(Verdict(CheckContract.Unverified, CheckContract.RouteMiss, CheckContract.NextRevise, ExitCode.CheckFalse, unread?.Deciding));
            }

            return check.Cap is { } cap
                ? new Turn(Verdict(CheckContract.Unverified, cap, CheckContract.NextHuman, ExitCode.CheckFalse, record: null))
                : new Turn(new CheckVerdict(CheckContract.VerifiedPass, Reason: null, CheckContract.NextDone, (int)ExitCode.Ok, Step: null, Kind: null));
        }

        // The second routes an attempt runs right after its main phases: every route when every
        // main step passed; the routes of the first non-pass when it is a prediction miss other than
        // a native dialog (triage step 2); none otherwise. net and field read in the attempt's session; reopen in its own.
        private async Task<IReadOnlyList<CheckRouteRun>> RoutesAsync(
            int number, PlanRunner runner, IReadOnlyList<StepRecord> records, CompiledPlan plan, CancellationToken cancellationToken)
        {
            List<StepRecord> main = [.. records.Where(record => record.IsMain)];
            StepRecord? first = main.Find(record => record.Status is StepStatus.Fail or StepStatus.Error)
                ?? main.Find(record => record.Status is StepStatus.Skipped && record.Severity > 0);
            IEnumerable<CheckRoute> routes = first switch
            {
                null => check.Routes,
                { Status: StepStatus.Fail, Why: var why, Step: var missed } when Reason.ClassOf(why) is ReasonClass.Prediction && why is not Reason.Dialog =>
                    check.Routes.Where(route => string.Equals(route.For, missed.Id, StringComparison.Ordinal)),
                _ => [],
            };
            List<CheckRouteRun> runs = [];
            foreach (CheckRoute route in routes)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                runs.Add(route.Kind is CheckContract.RouteReopen
                    ? await ReopenAsync(number, route, plan, cancellationToken).ConfigureAwait(false)
                    : new CheckRouteRun(route, await runner.SecondRouteAsync(route.Steps, cancellationToken).ConfigureAwait(false), plan.Session));
            }

            return runs;
        }

        // A reopen route: the plan's first open again in the fresh session check-<id>-<n>-v
        // (a leftover of its name ended first), then the route's reads; the session is ended
        // whatever happened. A plan with no open, a session that could not be started, or a
        // run that threw reads nothing: the route missed.
        private async Task<CheckRouteRun> ReopenAsync(int number, CheckRoute route, CompiledPlan plan, CancellationToken cancellationToken)
        {
            string session = CheckContract.RouteSession(check.Id, number);
            PlanStep? open = plan.Pre.Concat(plan.Steps).FirstOrDefault(step => step.Command is "open");
            if (open is null)
            {
                return new CheckRouteRun(route, [], session) { Ended = true };
            }

            IPlanHost host = hostFor(session);
            if (!await EndAsync(host).ConfigureAwait(false))
            {
                return new CheckRouteRun(route, [], session);
            }

            IReadOnlyList<StepRecord> records;
            bool ended;
            try
            {
                records = await PlanRunner.For(plan, host, time).SecondRouteAsync([open, .. route.Steps], cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A run that failed in a way nobody foresaw: the route read nothing.
                records = [];
            }
            finally
            {
                ended = await EndAsync(host).ConfigureAwait(false);
            }

            return new CheckRouteRun(route, records, session) { Ended = ended };
        }

        // Triage step 3 after the rerun: state left by a write, a flaky step, a stable miss; any
        // other outcome of the rerun leaves the miss untriaged under the reason of the rerun.
        private CheckVerdict AfterRerun(CheckAttempt rerun, StepRecord missed)
        {
            bool wrote = _attempts.Take(_attempts.Count - 1).Any(attempt => attempt.LastWrite is not null);
            StepRecord? pre = rerun.Main.FirstOrDefault(record => record.Step.Phase is PlanPhase.Pre && record.Status is not StepStatus.Pass);
            if (pre is not null && wrote)
            {
                return Verdict(CheckContract.Unverified, CheckContract.StateLeft, CheckContract.NextHuman, ExitCode.CheckFalse, pre);
            }

            StepRecord? first = rerun.FirstNonPass;
            if (OfTheMiss(rerun, missed, first) is { } read)
            {
                return read;
            }

            string word = rerun.NotStarted ? Reason.Busy : first?.Why ?? CheckContract.Untriaged;
            return Reason.ClassOf(word) is ReasonClass.EnvTransient
                ? UsedUp(word, first)
                : Verdict(CheckContract.Unverified, word, CheckContract.NextHuman, ExitCode.CheckFalse, first);
        }

        // What the rerun says of the missed step itself; null when it says nothing of it. Flaky
        // only when the whole rerun passed, stable only when the miss is the rerun's own first
        // non-pass: a miss after another step failed says nothing of the
        // fact. The environment of the rerun is triaged as the failing attempt's was.
        private CheckVerdict? OfTheMiss(CheckAttempt rerun, StepRecord missed, StepRecord? first)
        {
            StepRecord? again = rerun.RecordOf(missed.Step.Id);
            bool clean = !rerun.NotStarted && rerun.Result is not null
                && (first is null ? again is { Status: StepStatus.Pass } : ReferenceEquals(again, first));
            if (!clean || again is null)
            {
                return null;
            }

            if (Environment(rerun) is { } environment)
            {
                return Verdict(CheckContract.Unverified, environment, CheckContract.NextHuman, ExitCode.CheckFalse, first ?? missed);
            }

            if (first is null)
            {
                CheckAttempt failing = _attempts[^2];
                return new CheckVerdict(CheckContract.Flaky, Reason: null, CheckContract.NextHuman, (int)ExitCode.CheckFalse, missed.Step.Id, missed.Why)
                {
                    Flaky = new CheckVerdict.FlakyNote(missed.Step.Id, failing.Number, rerun.Number, missed.Polls, missed.Ms, missed.RanOut),
                };
            }

            if (again.Status != missed.Status || !string.Equals(again.Why, missed.Why, StringComparison.Ordinal))
            {
                return null;
            }

            _triage.Add(CheckContract.TriageStable);
            return Stable(again);
        }

        // Triage step 4: a stable miss. A premise of basis guess is observed first; any other
        // basis, or none, is a mismatch for the human with both sides.
        private CheckVerdict Stable(StepRecord missed)
        {
            PlanStep step = missed.Step;
            CheckPremise? premise = check.Premises.FirstOrDefault(
                premise => string.Equals(premise.Id, step.Premise, StringComparison.Ordinal));
            if (premise is { Basis: "guess" })
            {
                return new CheckVerdict(
                    CheckContract.PremiseUnconfirmed,
                    Reason: null,
                    CheckContract.NextObserve + premise.Id,
                    (int)ExitCode.CheckFalse,
                    step.Id,
                    missed.Why);
            }

            return new CheckVerdict(CheckContract.VerifiedMismatch, Reason: null, CheckContract.NextHuman, (int)ExitCode.CheckFalse, step.Id, missed.Why)
            {
                Mismatch = new CheckVerdict.MismatchNote(
                    step.Id, missed.Want ?? StepJudge.Want(step), missed.Answer, premise?.Id, premise?.Basis, premise?.Src),
            };
        }

        // The write guard: a rerun is refused when a write step ran in an attempt
        // so far, unless the check says "rerun": "safe" and every cleanup step of that attempt
        // passed. The refusal names the last write and what the last read after it said.
        private CheckVerdict? Guard()
        {
            CheckAttempt? blocking = _attempts.LastOrDefault(
                attempt => attempt.LastWrite is not null && !(check.RerunSafe && attempt.CleanupPassed));
            if (blocking?.LastWrite is not { } write)
            {
                return null;
            }

            StepRecord? read = LastReadAfter(blocking, write);
            return new CheckVerdict(
                CheckContract.Unverified, CheckContract.WriteRan, CheckContract.NextHuman, (int)ExitCode.CheckFalse, write.Step.Id, write.Step.Command)
            {
                Write = new CheckVerdict.WriteNote(
                    blocking.Number, write.Step.Id, write.Step.Command, PlanRunner.Status(write.Status), read?.Step.Id, read?.Answer),
            };
        }

        // The last read that answered after the write, in any phase of the attempt; null when none did.
        // A switch of the tab or of the frame reads no fact: it is never that read.
        private static StepRecord? LastReadAfter(CheckAttempt attempt, StepRecord write)
        {
            IReadOnlyList<StepRecord> records = attempt.Result!.Records;
            int index = records.ToList().IndexOf(write);
            return records.Skip(index + 1).LastOrDefault(
                record => record.Step.IsRead && record.Step.Command is not ("tab" or "frame")
                    && record.Status is not StepStatus.Skipped && record.Answer is not null);
        }

        // The attempts are used up on an env-transient reason: a site that kept timing out,
        // refusing or failing is site-down; any other word is itself. Trying later is right.
        private static CheckVerdict UsedUp(string word, StepRecord? record)
        {
            string reason = word is Reason.SiteTimeout or Reason.SiteRefused or Reason.SiteError ? CheckContract.SiteDown : word;
            return Verdict(CheckContract.Unverified, reason, CheckContract.NextWait, ExitCode.Timeout, record, word);
        }

        // The next word of a grounding miss: the ask to answer; revise when it was declined or
        // already answered; the human when no ask was filed (asks off, queue busy or full).
        private static string NextOfAsk(StepRecord record)
        {
            return record.AskKind switch
            {
                AskOutcomeKind.Asked or AskOutcomeKind.AlreadyAsked when record.Ask is { } ask => CheckContract.NextAnswer + ask,
                AskOutcomeKind.Declined or AskOutcomeKind.Answered => CheckContract.NextRevise,
                _ => CheckContract.NextHuman,
            };
        }

        // The run stopped from outside: what was sent may have landed.
        private static CheckVerdict Interrupted(StepRecord? record) =>
            Verdict(CheckContract.Unverified, CheckContract.Interrupted, CheckContract.NextHuman, ExitCode.CheckFalse, record);

        // A verdict that names the record's step and its why.
        private static CheckVerdict Verdict(string verdict, string reason, string next, ExitCode exit, StepRecord? record, string? kind = null) =>
            new(verdict, reason, next, (int)exit, record?.Step.Id, record is null ? null : kind ?? record.Why);

        // The backoff before attempt n+1: backoff_s * 2^(n-1), plus a jitter of 0-20 %.
        private TimeSpan Backoff(int number)
        {
            double share = Math.Clamp(jitter(), 0d, 1d) * CheckContract.MaxJitter;
            return TimeSpan.FromSeconds(check.BackoffSeconds * Math.Pow(2, number - 1) * (1 + share));
        }

        // One attempt: a leftover session of its name ended first (a run killed before its end),
        // then the plan in its session, and the session ended whatever happened. A run that
        // throws is recorded by the kind of its failure alone.
        private async Task<CheckAttempt> AttemptAsync(int number, bool routes, CancellationToken cancellationToken)
        {
            CompiledPlan plan = PlanFor(number);
            string session = plan.Session;
            IPlanHost host = hostFor(session);
            if (!await EndAsync(host).ConfigureAwait(false))
            {
                return new CheckAttempt { Number = number, Session = session, NotStarted = true };
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new CheckAttempt { Number = number, Session = session, Ended = true };
            }

            PlanRunResult? result = null;
            string? failure = null;
            bool ended;
            IReadOnlyList<CheckRouteRun> runs = [];
            List<CheckShot> shots = [];
            string routeSession = CheckContract.RouteSession(check.Id, number);
            long? journalFrom = JournalLength(session);
            long? routeJournalFrom = JournalLength(routeSession);
            try
            {
                result = await PlanRunner.RunAsync(
                    plan,
                    host,
                    time,
                    asks,
                    routes && check.Routes.Count > 0
                        ? async (runner, records, token) => runs = await RoutesAsync(number, runner, records, plan, token).ConfigureAwait(false)
                        : null,
                    Shooter(number, shots),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                failure = exception.GetType().Name;
            }
            finally
            {
                ended = await EndAsync(host).ConfigureAwait(false);
            }

            return WithResultFile(new CheckAttempt
            {
                Number = number,
                Session = session,
                Result = result,
                Failure = failure,
                Ended = ended,
                Routes = runs,
                Shots = [.. shots],
                JournalFrom = journalFrom,
                JournalTo = JournalLength(session),
                RouteJournalFrom = routeJournalFrom,
                RouteJournalTo = JournalLength(routeSession),
            });
        }

        // The attempt with the result file of its run written (when it ran), its path and SHA-256.
        private CheckAttempt WithResultFile(CheckAttempt attempt)
        {
            if (attempt.Result is { } result)
            {
                attempt.ResultUnwritten = PlanResultFile.Write(
                    stateDirectory, result, out string? resultPath, out string? resultSha256);
                attempt.ResultPath = resultPath;
                attempt.ResultSha256 = resultSha256;
            }

            return attempt;
        }

        // What runs after each judged main step of an attempt: its evidence shots; null when the
        // check has none.
        private Func<PlanRunner, StepRecord?, CancellationToken, Task>? Shooter(int number, List<CheckShot> shots)
        {
            return check.Evidence.Count is 0
                ? null
                : async (runner, record, token) => await ShootAsync(number, runner, record, shots, token).ConfigureAwait(false);
        }

        // The evidence shots that follow a record of the main phases (or, with none, the end of
        // them), in the order of the check. A step that was never sent (skipped, or not sent
        // because the host did not set the session at the top) leaves its shots not-run: the page
        // is not the one after it; so does the end of main phases that sent no step.
        private async Task ShootAsync(int number, PlanRunner runner, StepRecord? record, List<CheckShot> shots, CancellationToken cancellationToken)
        {
            string after = record?.Step.Id ?? CheckContract.EvidenceEnd;
            bool notRun = record is null ? !runner.MainStarted : record.Polls is 0;
            foreach (CheckEvidence evidence in check.Evidence.Where(shot => string.Equals(shot.After, after, StringComparison.Ordinal)))
            {
                shots.Add(notRun
                    ? new CheckShot(evidence, number) { Failed = CheckContract.EvidenceNotRun }
                    : await ShotAsync(number, runner, evidence, cancellationToken).ConfigureAwait(false));
            }
        }

        // One evidence shot: the shot command in the session of the attempt, then its picture
        // copied as bytes (never opened) to <state>/checks/results/<verdict name>/<id>-<n>.png,
        // made new for the user alone. A shot that did not pass keeps the why of its step; one
        // whose picture could not be read or written is not-saved.
        private async Task<CheckShot> ShotAsync(int number, PlanRunner runner, CheckEvidence evidence, CancellationToken cancellationToken)
        {
            IReadOnlyList<StepRecord> records;
            try
            {
                records = await runner.RouteAsync([evidence.Step], cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException
                && !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                // A shot changes nothing of the verdict.
                return new CheckShot(evidence, number) { Failed = CheckContract.EvidenceNotSaved };
            }

            StepRecord shot = records[0];
            if (shot.Status is not StepStatus.Pass || shot.Answer is null)
            {
                return new CheckShot(evidence, number) { Failed = shot.Why ?? CheckContract.EvidenceNotSaved };
            }

            string answer = AnswerReading.Own(shot.Answer, out _);
            string pictures = Path.Combine(stateDirectory, "out", HostPaths.SafeName(CheckContract.Session(check.Id, number)));
            if (!ShotAnswer(answer, out string source, out string size, out long tokens) || Picture(source, pictures) is not { } bytes)
            {
                return new CheckShot(evidence, number) { Failed = CheckContract.EvidenceNotSaved };
            }

            string name = evidence.Id + "-" + number.ToString(CultureInfo.InvariantCulture) + ".png";
            string? unwritten = PlanResultFile.WriteNew(
                stateDirectory, "checks", VerdictFile.Stem(check), name, bytes, "evidence", out string? kept);
            if (unwritten is not null || kept is null)
            {
                return new CheckShot(evidence, number) { Failed = CheckContract.EvidenceNotSaved };
            }

            return new CheckShot(evidence, number)
            {
                Path = kept,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                Bytes = bytes.LongLength,
                Size = size,
                Tokens = tokens,
            };
        }

        // The answer of a shot: "<path> <w>x<h> tokens=<n>", read from its end (a path may hold a
        // space). False when it is not that.
        private static bool ShotAnswer(string answer, out string path, out string size, out long tokens)
        {
            path = string.Empty;
            size = string.Empty;
            tokens = 0;
            int last = answer.LastIndexOf(' ');
            int middle = last <= 0 ? -1 : answer.LastIndexOf(' ', last - 1);
            if (middle <= 0)
            {
                return false;
            }

            string tail = answer[(last + 1)..];
            size = answer[(middle + 1)..last];
            path = answer[..middle];
            int cross = size.IndexOf('x', StringComparison.Ordinal);
            return tail.StartsWith("tokens=", StringComparison.Ordinal)
                && long.TryParse(tail["tokens=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out tokens)
                && cross > 0
                && int.TryParse(size[..cross], NumberStyles.None, CultureInfo.InvariantCulture, out _)
                && int.TryParse(size[(cross + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _)
                && Path.IsPathFullyQualified(path);
        }

        // The bytes of the picture a shot wrote: a regular file of at least one byte (a FIFO and a
        // device read as 0) under the out directory of the attempt's session, no link on the way,
        // within its cap; null otherwise. Copied and hashed, never decoded.
        private static byte[]? Picture(string path, string outDirectory)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetFullPath(outDirectory);
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    return null;
                }

                for (string? folder = Path.GetDirectoryName(full); folder is not null && folder.Length >= root.Length; folder = Path.GetDirectoryName(folder))
                {
                    if (ParkFile.IsLink(folder))
                    {
                        return null;
                    }
                }

                const FileAttributes NotRegular = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
                FileInfo info = new(full);
                if (ParkFile.IsLink(full) || !info.Exists || (info.Attributes & NotRegular) is not FileAttributes.None
                    || info.Length is 0 || info.Length > CheckContract.MaxEvidenceBytes)
                {
                    return null;
                }

                using FileStream stream = new(full, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] buffer = new byte[info.Length + 1];
                int read = 0;
                while (read < buffer.Length && stream.Read(buffer, read, buffer.Length - read) is > 0 and var count)
                {
                    read += count;
                }

                // A file that grew after its length was read is not the picture the shot wrote.
                return read <= info.Length ? buffer[..read] : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        // The length of the journal file of a session: 0 when there is none; null when it could
        // not be had.
        private long? JournalLength(string session)
        {
            try
            {
                FileInfo info = new(CheckContract.JournalPath(stateDirectory, session));
                return info.Exists ? info.Length : 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        }

        // The plan of an attempt: the first one as compiled; a later one in its own session with
        // a run id of its own (same nonce, a later millisecond, so its result file is new).
        private CompiledPlan PlanFor(int number)
        {
            if (number is 1)
            {
                return check.Plan;
            }

            DateTime now = time.GetUtcNow().UtcDateTime;
            now = new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
            _stamp = now > _stamp ? now : _stamp.AddMilliseconds(1);
            string nonce = check.Plan.RunId[^PlanContract.NonceChars..];
            string runId = "r-" + _stamp.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + "-" + nonce;
            return check.Plan.ForAttempt(CheckContract.Session(check.Id, number), runId);
        }

        // The time of the run id of the first attempt.
        private static DateTime FirstStamp(string runId, TimeProvider time)
        {
            if (runId.Length > 20 && DateTime.TryParseExact(
                runId[2..20],
                "yyyyMMdd-HHmmssfff",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTime stamp))
            {
                return stamp;
            }

            return time.GetUtcNow().UtcDateTime;
        }

        // Ends the session of the attempt: sent again while the host answers busy,
        // up to a deadline longer than the longest step; never starts a host. True when the
        // session is gone: the host said "ended", or the host itself is gone (no host, no answer).
        private async Task<bool> EndAsync(IPlanHost host)
        {
            long start = time.GetTimestamp();
            for (int send = 0; send < CheckContract.MaxEndSends; send++)
            {
                TimeSpan left = CheckContract.EndTimeout - time.GetElapsedTime(start);
                if (left <= TimeSpan.Zero)
                {
                    return false;
                }

                HostReply reply;
                try
                {
                    using CancellationTokenSource deadline = new(left, time);
                    reply = await host.SendAsync(CheckContract.EndCommand, [], deadline.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // A host that failed in a way nobody foresaw or did not answer in time.
                    return false;
                }

                if (reply.Code is (int)ExitCode.Ok or (int)ExitCode.Unavailable)
                {
                    return true;
                }

                if (reply.Code is not (int)ExitCode.Timeout)
                {
                    return false;
                }

                await delay.DelayAsync(CheckContract.EndPause, CancellationToken.None).ConfigureAwait(false);
            }

            return false;
        }

        // What one attempt leads to: a verdict; else a backoff before the next attempt, or the
        // missed step of a prediction miss whose triage rerun comes next.
        private readonly record struct Turn(CheckVerdict? Verdict, TimeSpan? Backoff = null, StepRecord? Missed = null);
    }
}
