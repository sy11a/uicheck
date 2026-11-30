using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Run;

// The categories of one run, one dotnet test each, in order, on the private copy: the first
// builds and restores, the others run on its build. Each test results file is deleted before
// its start and read as it comes; a category whose results are not all of its parked tests
// ends the run, unless it simply has no parked test. The lock names each child while it runs.
internal sealed class RunCategories
{
    private readonly ITestRunner _runner;
    private readonly RunRequest _request;
    private readonly string _dotnet;
    private readonly string _run;
    private readonly string _copy;
    private readonly RunLock _lock;
    private readonly List<RunCategory> _results = [];

    internal RunCategories(ITestRunner runner, RunRequest request, string dotnet, string run, string copy, RunLock held)
    {
        _runner = runner;
        _request = request;
        _dotnet = dotnet;
        _run = run;
        _copy = copy;
        _lock = held;
    }

    // The results of the categories that ran, in their order.
    internal IReadOnlyList<RunCategory> Results => _results;

    // The log of the run.
    private string LogPath => Path.Combine(_run, RunExecution.LogName);

    // Runs every category; null when each one brought its results, else the answer that ended
    // the run: the timeout or the stop (made by the caller from the tests done, the tests
    // known and whether a child was killed), no dotnet, a failed build, no results.
    internal async Task<Answer?> RunAsync(
        IReadOnlyDictionary<string, string> environment, Func<int, int, bool, Answer> stopped, CancellationToken stop)
    {
        // The tests per category of the copy, by class: each must have its one result, and
        // the counts are the total of the timeout line.
        Dictionary<string, List<string>>? classes = RunTargets.ClassesPerCategory(_copy);
        Dictionary<string, int>? counts = classes?.ToDictionary(
            pair => pair.Key, pair => pair.Value.Count, StringComparer.Ordinal);
        for (int index = 0; index < _request.Categories.Count; index++)
        {
            string category = _request.Categories[index];
            if (stop.IsCancellationRequested)
            {
                return Stopped(stopped, counts, index, killed: false); // No child runs: none is killed.
            }

            // The results file of the category is this start's alone: a file left there (the
            // one of a category of the same name in another case) is never read as its own.
            string trx = Path.Combine(_run, RunArguments.TrxFileName(category));
            if (!DeleteFile(trx))
            {
                return new Answer(RunAnswer.NoRunDirectory, ExitCode.Unavailable);
            }

            TestRunOutcome outcome = await TestAsync(category, index, trx, environment, stop).ConfigureAwait(false);
            if (outcome.Unbound)
            {
                // A child the run cannot take down with it never runs: the runner killed it.
                return new Answer(RunAnswer.ChildUnbound, ExitCode.Unavailable);
            }

            if (outcome.Killed)
            {
                return Stopped(stopped, counts, index, killed: true);
            }

            if (!outcome.Started)
            {
                return new Answer(RunAnswer.NoDotnet, ExitCode.Usage);
            }

            Answer? refusal = Read(category, outcome, classes);
            if (refusal is not null)
            {
                return refusal;
            }
        }

        return null;
    }

    // Runs the tests of one category: the lock names the child while it runs, and no child
    // after it.
    private async Task<TestRunOutcome> TestAsync(
        string category, int index, string trx, IReadOnlyDictionary<string, string> environment, CancellationToken stop)
    {
        TestRunRequest test = new(
            _dotnet,
            RunArguments.For(_copy, _run, category, first: index is 0, _request.TimeoutSeconds),
            _copy,
            environment,
            LogPath,
            trx)
        {
            Started = child => _lock.Name(child),
        };
        try
        {
            return await _runner.RunAsync(test, stop).ConfigureAwait(false);
        }
        finally
        {
            _lock.Name(child: null);
        }
    }

    // Reads the test results of one category. A file with results is taken only when its
    // results match the parked tests of the category in the copy one to one, by class, and
    // the runner ended with 0 or a failed test explains its failure (a failed test fails the
    // runner too); else the run is incomplete, never a pass: a test that crashed the host or
    // was never found has no result, and a result of no parked test or a second one of the
    // same test cannot stand in for it. Without results: the errors of the build when the
    // runner failed, else nothing when the category has no parked test (NONE), else no
    // results (a missing or unreadable file, or a project that ran no test).
    private Answer? Read(string category, TestRunOutcome outcome, Dictionary<string, List<string>>? classes)
    {
        TrxReport report = TrxReader.Read(outcome.TrxPath);
        if (report.Results.Count > 0)
        {
            // Tests that could not be listed leave nothing to compare with: incomplete.
            bool all = classes is not null && OneToOne(report.Results, classes.GetValueOrDefault(category));
            bool explained = outcome.ExitCode is 0
                || report.Results.Any(result => result.Outcome is TrxOutcome.Failed);
            if (!all || !explained)
            {
                return RunAnswer.Incomplete(LogPath);
            }

            _results.Add(new RunCategory(category, report.Results));
            return null;
        }

        if (outcome.ExitCode is not 0)
        {
            BuildErrors? errors = ReadErrors();
            if (errors is { Count: > 0 })
            {
                return RunAnswer.BuildFailed(errors, LogPath);
            }
        }

        // Tests that could not be listed are unknown, never none: the category then has tests.
        bool hasTests = classes is null || classes.GetValueOrDefault(category) is { Count: > 0 };
        if (hasTests)
        {
            return RunAnswer.NoResults(LogPath);
        }

        _results.Add(new RunCategory(category, []));
        return null;
    }

    // Tells whether each parked class of the category has exactly one result and each result
    // is the one of a parked class: a result without the name of a class (test<n>), of a
    // class that is not parked in the category, or a second one of the same class fails it.
    private static bool OneToOne(IReadOnlyList<TrxResult> results, List<string>? parked)
    {
        if (parked is null || results.Count != parked.Count)
        {
            return false;
        }

        HashSet<string> waiting = new(parked, StringComparer.Ordinal);
        if (waiting.Count != parked.Count)
        {
            return false;
        }

        foreach (TrxResult result in results)
        {
            if (!result.HasClassName || !waiting.Remove(result.Name))
            {
                return false;
            }
        }

        return waiting.Count is 0;
    }

    // Deletes a file of the run directory, a link itself and not its target; false when
    // anything of the name is still there.
    private static bool DeleteFile(string path)
    {
        try
        {
            if (Directory.Exists(path) && !ParkFile.IsLink(path))
            {
                return false;
            }

            File.Delete(path);
            return !File.Exists(path) && !ParkFile.IsLink(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The errors of the build in the log, the files under the parked/ of the copy shown
    // relative to it; null when the log cannot be read.
    private BuildErrors? ReadErrors()
    {
        try
        {
            using FileStream log = new(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return BuildErrors.Read(log, _copy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The line of a stopped run: the tests that had a result, of the tests known so far and
    // still to come (the categories from the one that was stopped on).
    private Answer Stopped(Func<int, int, bool, Answer> stopped, Dictionary<string, int>? counts, int index, bool killed)
    {
        int done = _results.Sum(category => category.Results.Count);
        int coming = counts is null
            ? 0
            : _request.Categories.Skip(index).Sum(category => counts.GetValueOrDefault(category));
        return stopped(done, Math.Max(done, done + coming), killed);
    }
}
