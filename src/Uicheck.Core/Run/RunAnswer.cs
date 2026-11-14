using System.Globalization;
using System.Text;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

/// <summary>
/// The answers of <c>uicheck run</c>, each one line (decision 0002 B2): the usage lines, the
/// stale refusal, the failed build, the run without results, the timeout and the result of the
/// tests. Only counts, categories, checked names, durations, the quoted first line of a
/// message, a relative place in a parked file and the paths of the log and of the traces reach
/// a line; never a compiler message, a stack trace, the output of a test or a secret.
/// </summary>
public static class RunAnswer
{
    /// <summary>
    /// The name of the command: it names its spills.
    /// </summary>
    public const string Command = "run";

    /// <summary>
    /// The session whose out directory takes the spills of a run: no session of the host
    /// writes there, and the hint of a spill names it.
    /// </summary>
    public const string Session = "run";

    /// <summary>
    /// The line when neither or both of <c>--screens</c> and <c>--all</c> are given.
    /// </summary>
    public const string TakesScreensOrAll = "run takes --screens or --all";

    /// <summary>
    /// The line when <c>--timeout-seconds</c> lies outside the budget a run may have.
    /// </summary>
    public const string BadTimeout = "--timeout-seconds must be between 30 and 7200";

    /// <summary>
    /// The line when <c>--screens</c> names more than <see cref="RunTargets.MaxScreens"/> screens.
    /// </summary>
    public const string TooManyScreens = "too many screens: at most 20";

    /// <summary>
    /// The line when the site has no layer to tell a screen: its tests carry the site name.
    /// </summary>
    public const string ScreensNeedLayer = "--screens needs a site layer: use --all";

    /// <summary>
    /// The line when the directory of the park holds no test project.
    /// </summary>
    public const string NoTestProject = "no test project in parkDir";

    /// <summary>
    /// The line when no <c>dotnet</c> was found.
    /// </summary>
    public const string NoDotnet = "no dotnet";

    /// <summary>
    /// The line when the run directory, its temporary folder or the package folder could not
    /// be made in the state directory: exit 3.
    /// </summary>
    public const string NoRunDirectory = "test run failed: no run directory";

    /// <summary>
    /// The line when the state directory, the directory of the park or the current directory
    /// holds a character MSBuild reads in a value (<c>; , % $ @ ' "</c>): exit 2, before
    /// anything is made.
    /// </summary>
    public const string PathRefused = "run refused: a path holds a character MSBuild reads";

    /// <summary>
    /// The line when <c>--all</c> finds no category in <c>parked/</c>.
    /// </summary>
    public const string NoParkedFile = "no parked test in: parked";

    /// <summary>
    /// The line of a system on which a run cannot read the owner of an open file or cannot
    /// tie its tests to its own life (macOS and the others): exit 3, before anything happens.
    /// </summary>
    public const string NeedsLinuxOrWindows = "run needs Linux or Windows";

    /// <summary>
    /// The line when the runner could not tie a started child to the life of the run (on
    /// Windows its job object): the child is killed at once and the run refused, exit 3.
    /// </summary>
    public const string ChildUnbound = "run refused: the child could not be bound to the run";

    /// <summary>
    /// The line when <c>--allow-stale</c> comes without a terminal on the standard input: the
    /// operator types it at a terminal. Exit 2.
    /// </summary>
    public const string AllowStaleNeedsTerminal = "--allow-stale needs a terminal";

    // The reason of a directory of the park that could not be listed, as the guard says it.
    internal const string NotLookedAt = "could not be looked at";

    // The number of characters a line may hold.
    private const int Cap = 8000;

    // The longest path a line shows, the one of park.
    private const int MaxShownPath = 4096;

    // The tail of the stale refusal.
    private const string NothingRan = "; nothing ran (--allow-stale runs anyway)";

    // The suffix of the method of a parked test.
    private const string MethodSuffix = "Async";

    /// <summary>
    /// The line of a screen the layer does not know: the item is quoted.
    /// </summary>
    /// <param name="item">The item of <c>--screens</c>.</param>
    /// <returns>The line, for example <c>bad screen: p"x;y"</c>.</returns>
    public static string BadScreen(string? item) => "bad screen: " + PageText.Quote(item);

    /// <summary>
    /// The line when the profile of the site names no directory of the park.
    /// </summary>
    /// <param name="site">The name of the site, already checked.</param>
    /// <returns>The line.</returns>
    public static string NoParkDir(string site) => "no parkDir for site " + site;

    /// <summary>
    /// The line when the guard of the directory of the park refuses it.
    /// </summary>
    /// <param name="reason">The fixed phrase of the guard.</param>
    /// <returns>The line.</returns>
    public static string ParkDirRefused(string reason) => "parkDir refused: " + reason;

    /// <summary>
    /// The line when the guard of the directory of the park refuses it for a path on its way
    /// (the ancestor others can change), which the line names.
    /// </summary>
    /// <param name="reason">The fixed phrase of the guard.</param>
    /// <param name="path">The path the refusal is about, or null when it is the directory of the park.</param>
    /// <returns>The line.</returns>
    public static string ParkDirRefused(string reason, string? path) =>
        path is null ? ParkDirRefused(reason) : ParkDirRefused(reason) + ": " + PageText.LocalPath(path, MaxShownPath);

    /// <summary>
    /// The line when the guard of the test project refuses it.
    /// </summary>
    /// <param name="reason">The fixed phrase of the guard.</param>
    /// <returns>The line.</returns>
    public static string TestProjectRefused(string reason) => "test project refused: " + reason;

    /// <summary>
    /// The answer when no test carries any category of the run: exit 2.
    /// </summary>
    /// <param name="categories">The categories of the run.</param>
    /// <returns>The answer, for example <c>no parked test in: A,B</c>.</returns>
    public static Answer NoParkedTest(IReadOnlyList<string> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        return new Answer(CutTo("no parked test in: " + string.Join(',', categories), Cap), ExitCode.Usage);
    }

    /// <summary>
    /// The refusal when a screen of the run is stale: nothing was built, exit 1. The cache
    /// lines are joined with <c>; </c> and cut so that the tail keeps its place.
    /// </summary>
    /// <param name="stale">The stale screens, in the order of the run.</param>
    /// <param name="screens">The number of screens of the run.</param>
    /// <returns>
    /// The answer, for example
    /// <c>stale 1 of 2 screens: SO301000 &lt;line&gt;; nothing ran (--allow-stale runs anyway)</c>.
    /// </returns>
    public static Answer Stale(IReadOnlyList<StaleScreen> stale, int screens)
    {
        ArgumentNullException.ThrowIfNull(stale);

        string head = string.Create(CultureInfo.InvariantCulture, $"stale {stale.Count} of {screens} screens: ");
        string body = string.Join("; ", stale.Select(screen => screen.Category + " " + OneLine(screen.CacheLine)));
        string fitted = CutTo(body, Cap - head.Length - NothingRan.Length);
        return new Answer(head + fitted + NothingRan, ExitCode.CheckFalse);
    }

    /// <summary>
    /// The answer of a build that failed: exit 3, the operator fixes parked code.
    /// </summary>
    /// <param name="errors">The errors of the log.</param>
    /// <param name="logPath">The path of the log of the run.</param>
    /// <returns>
    /// The answer, for example
    /// <c>build failed: 2 errors, first parked/A.cs(12,5) CS0103; log &lt;runDir&gt;/dotnet.log</c>.
    /// </returns>
    public static Answer BuildFailed(BuildErrors errors, string logPath)
    {
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(logPath);

        string count = errors.Count is 1
            ? "1 error"
            : string.Create(CultureInfo.InvariantCulture, $"{errors.Count} errors");
        string first = errors.First is null ? string.Empty : ", first " + errors.First;
        return new Answer(CutTo($"build failed: {count}{first}; log {logPath}", Cap), ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a run of the test runner that left no results: exit 3.
    /// </summary>
    /// <param name="logPath">The path of the log of the run.</param>
    /// <returns>The answer, <c>test run failed: no results; log &lt;runDir&gt;/dotnet.log</c>.</returns>
    public static Answer NoResults(string logPath)
    {
        ArgumentNullException.ThrowIfNull(logPath);
        return new Answer(CutTo("test run failed: no results; log " + logPath, Cap), ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a category whose results cannot be all of its tests: fewer or more
    /// results than parked tests, or a runner that failed with no failed test: exit 3, never
    /// a pass.
    /// </summary>
    /// <param name="logPath">The path of the log of the run.</param>
    /// <returns>The answer, <c>test run failed: incomplete; log &lt;runDir&gt;/dotnet.log</c>.</returns>
    public static Answer Incomplete(string logPath)
    {
        ArgumentNullException.ThrowIfNull(logPath);
        return new Answer(CutTo("test run failed: incomplete; log " + logPath, Cap), ExitCode.Unavailable);
    }

    /// <summary>
    /// The answer of a run that ran out of its time and was killed: exit 4.
    /// </summary>
    /// <param name="seconds">The budget of the run in seconds.</param>
    /// <param name="done">The tests that had a result.</param>
    /// <param name="total">The tests of the run, as far as they are known.</param>
    /// <returns>The answer, for example <c>timeout: run after 900s, 3 of 5 tests done; killed</c>.</returns>
    public static Answer Timeout(int seconds, int done, int total) => Timeout(seconds, done, total, killed: true);

    /// <summary>
    /// The answer of a run that ran out of its time: exit 4; <c>; killed</c> only when a test
    /// process was really killed.
    /// </summary>
    /// <param name="seconds">The budget of the run in seconds.</param>
    /// <param name="done">The tests that had a result.</param>
    /// <param name="total">The tests of the run, as far as they are known.</param>
    /// <param name="killed">True when a test process was killed.</param>
    /// <returns>The answer, for example <c>timeout: run after 900s, 3 of 5 tests done; killed</c>.</returns>
    public static Answer Timeout(int seconds, int done, int total, bool killed) =>
        new(Ended("timeout", seconds, done, total, killed), ExitCode.Timeout);

    /// <summary>
    /// The answer of a run a signal stopped (Ctrl+C, a hangup, a termination): exit 4, the
    /// time so far; <c>; killed</c> only when a test process was really killed.
    /// </summary>
    /// <param name="seconds">The time the run took until the stop, in seconds.</param>
    /// <param name="done">The tests that had a result.</param>
    /// <param name="total">The tests of the run, as far as they are known.</param>
    /// <param name="killed">True when a test process was killed.</param>
    /// <returns>The answer, for example <c>stopped: run after 12s, 0 of 5 tests done</c>.</returns>
    public static Answer Stopped(int seconds, int done, int total, bool killed) =>
        new(Ended("stopped", seconds, done, total, killed), ExitCode.Timeout);

    /// <summary>
    /// The answer when the page of the stale check left the screen it was opened on before
    /// its build was judged: exit 3, nothing ran.
    /// </summary>
    /// <param name="screen">The category whose page was checked, already checked.</param>
    /// <returns>The answer, for example <c>stale check failed: the page left SO301000</c>.</returns>
    public static Answer StaleCheckFailed(string screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return new Answer("stale check failed: the page left " + screen, ExitCode.Unavailable);
    }

    // The line of a run that ended before its tests did.
    private static string Ended(string word, int seconds, int done, int total, bool killed)
    {
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{word}: run after {seconds}s, {done} of {total} tests done");
        return killed ? line + "; killed" : line;
    }

    /// <summary>
    /// The answer when another run of the site holds the run lock: exit 4.
    /// </summary>
    /// <param name="since">When the other run started.</param>
    /// <returns>The answer, for example <c>busy: run since 14:02:07</c>.</returns>
    public static Answer Busy(DateTimeOffset since) =>
        new(string.Create(CultureInfo.InvariantCulture, $"busy: run since {since:HH:mm:ss}"), ExitCode.Timeout);

    /// <summary>
    /// The answer when no run holds the run lock but the tests an earlier run started, as the
    /// lock names them, still run: exit 4. The lock is only looked at, never acted on: the
    /// user stops them, or deletes the lock when it names something else.
    /// </summary>
    /// <param name="processId">The id of the process the lock names, as read from it.</param>
    /// <returns>
    /// The answer, for example
    /// <c>busy: an earlier run's tests are still running (pid 4242); stop them or delete run.lock</c>.
    /// </returns>
    public static Answer BusyChild(int processId)
    {
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"busy: an earlier run's tests are still running (pid {processId}); stop them or delete {RunLock.FileName}");
        return new Answer(line, ExitCode.Timeout);
    }

    /// <summary>
    /// The result of the tests, as a list (decision 0002 B2): the summary, then one item per
    /// test, the failures first and then the order of the run (a category without a test is
    /// one <c>NONE &lt;c&gt;</c> item in its place). The top items show, the rest spill, one line
    /// per item. Exit 0 when every test passed, 1 otherwise; when no category has a test, the
    /// answer is <see cref="NoParkedTest"/>.
    /// </summary>
    /// <param name="writer">
    /// The writer of the out directory of <see cref="Session"/>, started with that session so
    /// that its hint reads <c>uicheck more &lt;seq&gt; --session run --from 10</c>.
    /// </param>
    /// <param name="categories">The results per category, in the order of the run.</param>
    /// <param name="fresh">What the stale check found.</param>
    /// <param name="elapsed">The time the whole run took.</param>
    /// <param name="traceDirectory">The directory of the traces of the run; null when there is none.</param>
    /// <returns>The answer.</returns>
    public static Answer Result(
        AnswerWriter writer,
        IReadOnlyList<RunCategory> categories,
        RunFreshness fresh,
        TimeSpan elapsed,
        string? traceDirectory)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(categories);

        List<string> failures = [];
        List<string> others = [];
        int total = 0;
        int passed = 0;
        int failed = 0;
        foreach (RunCategory category in categories)
        {
            if (category.Results.Count is 0)
            {
                others.Add("NONE " + category.Category);
                continue;
            }

            foreach (TrxResult result in category.Results)
            {
                total++;
                switch (result.Outcome)
                {
                    case TrxOutcome.Failed:
                        {
                            failed++;
                            failures.Add(FailItem(category.Category, result, traceDirectory));
                            break;
                        }

                    case TrxOutcome.Passed:
                        {
                            passed++;
                            others.Add(Item("PASS", category.Category, result));
                            break;
                        }

                    default:
                        {
                            others.Add(Item("SKIP", category.Category, result));
                            break;
                        }
                }
            }
        }

        if (total is 0)
        {
            return NoParkedTest([.. categories.Select(category => category.Category)]);
        }

        string head = string.Create(
            CultureInfo.InvariantCulture,
            $"{total} tests: {passed} passed {failed} failed {total - passed - failed} skipped"
            + $" screens={categories.Count} fresh={FreshText(fresh)} {elapsed.TotalSeconds:0}s");
        ExitCode code = passed == total ? ExitCode.Ok : ExitCode.CheckFalse;
        return writer.Items(Command, head, [.. failures, .. others], code);
    }

    // The item of a test that passed or was skipped.
    private static string Item(string mark, string category, TrxResult result)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{mark} {category} {result.Name} {result.Duration.TotalSeconds:0.0}s");
    }

    // The item of a test that failed: the quoted first line of its message, and the path of
    // its trace when the trace is there.
    private static string FailItem(string category, TrxResult result, string? traceDirectory)
    {
        StringBuilder item = new(Item("FAIL", category, result));
        item.Append(' ').Append(PageText.Quote(result.Message));
        string? trace = TracePath(result, traceDirectory);
        if (trace is not null)
        {
            item.Append(" trace=").Append(trace);
        }

        return item.ToString();
    }

    // The trace of a failed test: <dir>/<Class>.<Class>Async.zip, as the parked test names it,
    // when it is a file and no link. A test without a class name has none.
    private static string? TracePath(TrxResult result, string? traceDirectory)
    {
        string? fileName = RunDirectory.TraceFileName(result.Name, result.Name + MethodSuffix);
        if (traceDirectory is null || !result.HasClassName || fileName is null)
        {
            return null;
        }

        string path = Path.Combine(traceDirectory, fileName);
        try
        {
            return File.Exists(path) && !ParkFile.IsLink(path) ? path : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The word of the freshness in the summary.
    private static string FreshText(RunFreshness fresh)
    {
        return fresh switch
        {
            RunFreshness.Yes => "yes",
            RunFreshness.Allowed => "allowed",
            _ => "unknown",
        };
    }

    // The text on one line: a line break becomes a space.
    private static string OneLine(string text) =>
        text.Replace('\r', ' ').Replace('\n', ' ');

    // Cuts the text to the limit between two code points, with a mark that says it was cut.
    private static string CutTo(string text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        if (limit <= 0)
        {
            return string.Empty;
        }

        return PageText.CutBetweenCodePoints(text, limit - 1) + "…";
    }
}
