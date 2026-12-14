using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Cli.Fault.Tests;

// The universal engine of a dogfood: a headless agent (the real `claude -p`, one invocation, no retry) follows a guide
// against a tool, and the outcome is judged by contracts that are data (DogfoodConfig). The engine knows the env gate, the
// clean skip, the invocation (prompt template with holes, allowed tools, budget, transcript capture, limit, kill of the
// process tree, sanitized MSBuild environment), the artifacts, the contract checks and the failure hygiene (artifacts are
// kept and named on failure; the transcript body is never printed). What the tool is, how it is set up and what the
// scenario asks lives in the config and the guide, never here.
internal sealed class AgentDogfoodEngine
{
    private const string Agent = "claude";
    private readonly AgentDogfoodConfig _config;
    private readonly string? _agent;
    private readonly TimeSpan _limit;

    public AgentDogfoodEngine(AgentDogfoodConfig config, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        RepositoryRoot = repositoryRoot;
        _limit = TimeSpan.FromMinutes(config.LimitMinutes);
        _agent = FindOnPath(Agent);
    }

    // The env gate: the dogfood runs only when the variable of the config is "1".
    public bool IsEnabled => Environment.GetEnvironmentVariable(_config.GateVariable) is "1";

    // The clean skip: why this machine cannot run the agent (null when it can).
    public string? SkipReason => _agent is null ? "the " + Agent + " binary is not on the PATH" : null;

    public string GuidePath => Path.GetFullPath(Path.Combine(RepositoryRoot, _config.Guide));

    private string RepositoryRoot { get; }

    // The guide must exist (asserted; the adapter calls it early, RunAsync again).
    public void EnsureGuide() => Assert.True(File.Exists(GuidePath), "the guide is missing: " + GuidePath);

    // The directories of one run (created): artifacts (kept on failure), work, the vault, bin (for a launcher the adapter writes).
    public DogfoodPaths CreatePaths()
    {
        string artifacts = Path.Combine(Path.GetTempPath(), _config.ArtifactPrefix + Guid.NewGuid().ToString("N"));
        DogfoodPaths paths = new(
            artifacts,
            Path.Combine(artifacts, "work"),
            Path.Combine(artifacts, _config.VaultDirectory),
            Path.Combine(artifacts, "bin"),
            Path.Combine(artifacts, "transcript.jsonl"));
        _ = Directory.CreateDirectory(paths.Work);
        _ = Directory.CreateDirectory(paths.Vault);
        _ = Directory.CreateDirectory(paths.Bin);
        return paths;
    }

    // The one invocation, then the contracts, then the teardown; the artifacts are deleted when all held, else kept and named.
    public async Task<DogfoodResult> RunAsync(DogfoodPaths paths, DogfoodTool tool)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(tool);
        EnsureGuide();
        Run run = new(paths, tool, new Dictionary<string, string>(_config.Variables, StringComparer.Ordinal)
        {
            ["guide"] = GuidePath,
            ["vault"] = paths.Vault,
            ["work"] = paths.Work,
            ["artifacts"] = paths.Artifacts,
        });
        Stopwatch clock = Stopwatch.StartNew();
        int exit = -1;
        int turns = 0;
        string? failure = null;
        bool passed = false;
        try
        {
            string prompt = Fill(_config.Prompt, run.Holes);
            (exit, string agentError) = await RunProcessAsync(
                _agent!,
                run,
                paths.Transcript,
                [
                    "-p", prompt, "--output-format", "stream-json", "--verbose", "--allowedTools", _config.AllowedTools,
                    "--add-dir", paths.Vault, "--max-budget-usd", _config.MaxBudgetUsd.ToString(CultureInfo.InvariantCulture),
                ]);
            turns = CountTurns(paths.Transcript);
            failure = exit is 0
                ? await CheckAsync(run)
                : "claude -p exited " + exit.ToString(CultureInfo.InvariantCulture) + run.Where + "; stderr: " + agentError;
            passed = failure is null;
        }
        finally
        {
            _ = await RunProcessAsync(tool.Launcher, run, stdoutFile: null, Fill(_config.TeardownArgs, run.Holes));
            if (passed)
            {
                Directory.Delete(paths.Artifacts, recursive: true);
            }
            else
            {
                TestContext.Current.SendDiagnosticMessage("dogfood artifacts kept: " + paths.Artifacts + run.Where);
            }
        }

        return new DogfoodResult(exit, turns, clock.Elapsed, paths.Artifacts, !passed, failure);
    }

    private async Task<string?> CheckAsync(Run run)
    {
        string[] reports = Directory.GetFiles(run.Paths.Vault, _config.Report.Glob, SearchOption.AllDirectories);
        if (reports.Length is not 1)
        {
            return _config.Report.Glob + " files in the vault: " + reports.Length.ToString(CultureInfo.InvariantCulture) + run.Where;
        }

        run.Report = reports[0];
        return await CheckAnswersAsync(run) ?? await CheckReportAsync(run) ?? await CheckPlanAsync(run);
    }

    // The answers of the tool, from the exported record of the session.
    private async Task<string?> CheckAnswersAsync(Run run)
    {
        DogfoodAnswers answers = _config.Answers;
        string record = Path.Combine(run.Paths.Artifacts, answers.ExportFile);
        run.Holes["record"] = record;
        (int exportCode, string exportOut) = await RunProcessAsync(run.Tool.Launcher, run, stdoutFile: null, Fill(answers.ExportArgs, run.Holes));
        if (exportCode is not 0)
        {
            return "record export: " + exportOut + run.Where;
        }

        string[] lines = (await File.ReadAllTextAsync(record, TestContext.Current.CancellationToken)).Split('\n');
        Regex step = new(answers.StepPattern, RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(10));
        foreach (AnswerPin pin in answers.Pins)
        {
            string name = pin.Prefix + pin.Word;
            string? actual = AnswerOf(lines, step, answers.AnswerPrefix, pin);
            if (actual is null)
            {
                return "the record has no answered step '" + name + "'" + run.Where;
            }

            if (pin.Exact is not null && !string.Equals(pin.Exact, actual, StringComparison.Ordinal))
            {
                return "the answer of '" + name + "' is '" + actual + "', expected '" + pin.Exact + "'" + run.Where;
            }

            if (pin.Pattern is not null && !Regex.IsMatch(actual, pin.Pattern, RegexOptions.None, TimeSpan.FromSeconds(10)))
            {
                return "the answer of '" + name + "' is '" + actual + "', expected to match '" + pin.Pattern + "'" + run.Where;
            }
        }

        return null;
    }

    // The answer of the first step whose command starts with the prefix (and holds the word, when one is given).
    private static string? AnswerOf(string[] lines, Regex step, string answerPrefix, AnswerPin pin)
    {
        for (int index = 0; index < lines.Length; index++)
        {
            Match match = step.Match(lines[index]);
            if (!match.Success || !match.Groups["command"].Value.StartsWith(pin.Prefix, StringComparison.Ordinal) ||
                (pin.Word is not null && !match.Groups["command"].Value.Contains(pin.Word, StringComparison.Ordinal)))
            {
                continue;
            }

            for (int next = index + 1; next < lines.Length && !step.IsMatch(lines[next]); next++)
            {
                if (lines[next].StartsWith(answerPrefix, StringComparison.Ordinal))
                {
                    return lines[next][answerPrefix.Length..];
                }
            }
        }

        return null;
    }

    // The shape of the report (the must-contain parts, every link resolves) and the words of the picture in its own lines.
    private async Task<string?> CheckReportAsync(Run run)
    {
        DogfoodReport spec = _config.Report;
        string text = await File.ReadAllTextAsync(run.Report, TestContext.Current.CancellationToken);
        foreach (string part in spec.MustContain)
        {
            if (!Regex.IsMatch(text, "(?im)^.*" + part + ".*$", RegexOptions.None, TimeSpan.FromSeconds(5)))
            {
                return "the report has no '" + part + "' part" + run.Where;
            }
        }

        Regex links = new(spec.LinkPattern, RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(10));
        string[] targets = [.. links.Matches(text).Select(match => match.Groups["target"].Value)];
        string[] local = [.. targets.Where(target => !target.Contains("://", StringComparison.Ordinal))];
        if (!local.Any(link => link.EndsWith(spec.RequireLinkExtension, StringComparison.OrdinalIgnoreCase)))
        {
            return "the report links no picture" + run.Where;
        }

        foreach (string link in local)
        {
            string path = Path.Combine(Path.GetDirectoryName(run.Report)!, Uri.UnescapeDataString(link.Split('#')[0]));
            if (!File.Exists(path))
            {
                return "the picture link '" + link + "' does not resolve" + run.Where;
            }
        }

        string prose = links.Replace(text, "${label}");
        foreach (string word in spec.MustName)
        {
            if (!prose.Contains(word, StringComparison.Ordinal))
            {
                return "the report never names '" + word + "' from the picture" + run.Where;
            }
        }

        return null;
    }

    // The exported plan exists and its run exits 0.
    private async Task<string?> CheckPlanAsync(Run run)
    {
        string plan = Path.Combine(run.Paths.Work, _config.Plan.File);
        if (!File.Exists(plan))
        {
            return "the agent exported no plan: " + plan + run.Where;
        }

        run.Holes["plan"] = plan;
        (int code, string output) = await RunProcessAsync(run.Tool.Launcher, run, stdoutFile: null, Fill(_config.Plan.RunArgs, run.Holes));
        return code is 0 ? null : "plan run exit " + code.ToString(CultureInfo.InvariantCulture) + ": " + output + run.Where;
    }

    // The turns of the agent: the assistant messages of the stream-json transcript.
    private static int CountTurns(string transcript)
    {
        if (!File.Exists(transcript))
        {
            return 0;
        }

        return File.ReadLines(transcript).Count(line => IsAssistantLine(line));
    }

    // A line that is no JSON is no turn.
    private static bool IsAssistantLine(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind is JsonValueKind.Object &&
                document.RootElement.TryGetProperty("type", out JsonElement type) &&
                type.ValueKind is JsonValueKind.String && type.GetString() is "assistant";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string Fill(string template, Dictionary<string, string> holes)
    {
        string result = template;
        foreach ((string name, string value) in holes)
        {
            result = result.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        return result;
    }

    private static string[] Fill(IReadOnlyList<string> templates, Dictionary<string, string> holes)
        => [.. templates.Select(template => Fill(template, holes))];

    private static string? FindOnPath(string name)
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    // Runs a child to its end (killed with its tree after the limit); stdout goes to the file when one is given (the result
    // then holds stderr), else the result holds both. The MSBuild variables of the outer run are removed from the child.
    private async Task<(int Code, string Output)> RunProcessAsync(string file, Run run, string? stdoutFile, string[] arguments)
    {
        ProcessStartInfo start = new(file)
        {
            WorkingDirectory = run.Paths.Work,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string name in start.Environment.Keys.ToArray())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || name.StartsWith("MSBUILD_", StringComparison.OrdinalIgnoreCase))
            {
                _ = start.Environment.Remove(name);
            }
        }

        foreach ((string name, string value) in run.Tool.Environment)
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("cannot start " + file);
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(_limit);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }

        string standard = await output;
        string errors = await error;
        if (stdoutFile is not null)
        {
            await File.WriteAllTextAsync(stdoutFile, standard, CancellationToken.None);
            return (process.ExitCode, errors);
        }

        return (process.ExitCode, standard + errors);
    }

    // The state of one run; Where names the files to look at when it fails (never the transcript body).
    private sealed class Run(DogfoodPaths paths, DogfoodTool tool, Dictionary<string, string> holes)
    {
        public DogfoodPaths Paths { get; } = paths;

        public DogfoodTool Tool { get; } = tool;

        public Dictionary<string, string> Holes { get; } = holes;

        public string Report { get; set; } = string.Empty;

        public string Where => "; transcript: " + Paths.Transcript + "; report: " + (Report.Length > 0 ? Report : Paths.Vault);
    }
}
