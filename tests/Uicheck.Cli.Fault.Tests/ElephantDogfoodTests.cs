using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Uicheck.Cli.Tests;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Fault.Tests;

// The dogfood of the elephant guide: a headless Claude Code session (the real `claude` binary) follows "The dogfood scenario"
// of docs/elephant-guide.md against the fixture, with the real uicheck executable (its host a child process of that run).
// The guide is the test: the prompt only names the guide, the site and the vault. Run only when UICHECK_DOGFOOD=1 (the
// release gate sets it): one `claude -p` per run of the class, no retry. The assertions are the contract: uicheck's answers
// in the journal, the shape of Report.md, the known words of the picture, the exported plan runs. It lives in this project
// because it starts processes (large tier, R-025).
public sealed partial class ElephantDogfoodTests
{
    private const string GateVariable = "UICHECK_DOGFOOD";
    private const string Site = "lab";
    private const string Session = "dogfood";
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(20);

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task TheElephant_FollowingTheGuide_AnswersReportsAndExportsAPlanThatRunsAsync()
    {
        if (Environment.GetEnvironmentVariable(GateVariable) is not "1")
        {
            return;
        }

        string? claude = FindOnPath("claude");
        Assert.SkipWhen(claude is null, "the claude binary is not on the PATH");
        string guide = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "elephant-guide.md"));
        Assert.True(File.Exists(guide), "the guide is missing: " + guide);

        using CliSandbox sandbox = new();
        Assert.SkipWhen(new HostPaths(sandbox.StateOf(Site), Site).SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        await using FixtureServer fixture = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);
        Scene scene = await SetUpAsync(sandbox, fixture);
        bool passed = false;
        try
        {
            // The one invocation of the pool.
            string prompt = "Follow the section \"The dogfood scenario\" of " + guide + " against the site `" + Site +
                "` (pass --site " + Site + " to uicheck; session " + Session + "). The review vault is " + scene.Vault +
                ", the task key is DOG-1 and the topic is dogfood. Write Report.md per the guide's vault contract.";
            (int claudeCode, string claudeError) = await RunAsync(
                claude, scene, scene.Transcript,
                ["-p", prompt, "--output-format", "stream-json", "--verbose", "--allowedTools", "Bash,Read,Write,Edit", "--add-dir", scene.Vault, "--max-budget-usd", "2"]);
            Assert.True(
                claudeCode is 0,
                "claude -p exited " + claudeCode.ToString(CultureInfo.InvariantCulture) + scene.Where + "; stderr: " + claudeError);

            string[] reports = Directory.GetFiles(scene.Vault, "Report.md", SearchOption.AllDirectories);
            Assert.True(reports.Length is 1, "Report.md files in the vault: " + reports.Length.ToString(CultureInfo.InvariantCulture) + scene.Where);
            scene = scene with { Report = reports[0] };

            await AssertAnswersAsync(scene);
            await AssertReportAsync(scene);
            await AssertPlanRunsAsync(scene);
            passed = true;
        }
        finally
        {
            _ = await RunAsync(scene.Launcher, scene, stdoutFile: null, ["--site", Site, "stop"]);
            if (passed)
            {
                Directory.Delete(scene.Artifacts, recursive: true);
            }
            else
            {
                TestContext.Current.SendDiagnosticMessage("dogfood artifacts kept: " + scene.Artifacts + scene.Where);
            }
        }
    }

    // The sandbox of the run: the sites.json of the fixture, the login, the skill, the launcher of uicheck, the vault.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task<Scene> SetUpAsync(CliSandbox sandbox, FixtureServer fixture)
    {
        string artifacts = Path.Combine(Path.GetTempPath(), "uicheck-dogfood-" + Guid.NewGuid().ToString("N"));
        string bin = Path.Combine(artifacts, "bin");
        Scene scene = new(
            artifacts,
            Path.Combine(artifacts, "work"),
            Path.Combine(artifacts, "vault"),
            Path.Combine(bin, "uicheck"),
            Path.Combine(artifacts, "transcript.jsonl"),
            string.Empty,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["UICHECK_STATE_DIR"] = sandbox.StateRoot,
                ["UICHECK_CONFIG_DIR"] = sandbox.ConfigPath,
                ["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });
        _ = Directory.CreateDirectory(scene.Work);
        _ = Directory.CreateDirectory(scene.Vault);
        _ = Directory.CreateDirectory(bin);
        WriteLauncher(scene.Launcher);

        sandbox.WriteSites("{ \"sites\": { \"" + Site + "\": { \"baseUrl\": \"" + fixture.BaseAddress.AbsoluteUri +
            "\", \"loginUrl\": \"/__login/auto\", \"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" } } } }");
        sandbox.MakeStateDirectory(Site);
        SiteProfile profile = new()
        {
            Name = Site,
            BaseUrl = fixture.BaseAddress,
            LoginUrl = new Uri(fixture.BaseAddress, "/__login/auto"),
            LoginProbe = new SiteLoginProbe { Url = new Uri(fixture.BaseAddress, "/__login/home"), Selector = "#signed-in" },
        };
        Answer login = await SiteLogin.SignInAsync(
            profile, new HostPaths(sandbox.StateOf(Site), Site), TimeSpan.FromSeconds(30), headless: true, TestContext.Current.CancellationToken);
        Assert.Equal("login saved: " + Site, login.Line);

        (int skillCode, string skillOut, string skillError) = sandbox.Run("skill", "install", "--claude", "--dir", scene.Work);
        Assert.True(skillCode is 0, "skill install: " + skillOut + skillError);
        return scene;
    }

    // 1. The answers of uicheck, from the journal of the session (the export is the record).
    private static async Task AssertAnswersAsync(Scene scene)
    {
        string journal = Path.Combine(scene.Artifacts, "journal.md");
        (int exportCode, string exportOut) = await RunAsync(
            scene.Launcher, scene, stdoutFile: null, ["--site", Site, "journal", "export", "--session", Session, "--md", journal]);
        Assert.True(exportCode is 0, "journal export: " + exportOut + scene.Where);
        string[] lines = (await File.ReadAllTextAsync(journal, TestContext.Current.CancellationToken)).Split('\n');
        Assert.Equal("font-size: 16px", AnswerOf(lines, "get css:#cell-inherit@style:font-size", word: null, scene));
        Assert.Equal("font-size: 14px", AnswerOf(lines, "get css:#cell-styled@style:font-size", word: null, scene));
        Assert.Matches("^box x=-?\\d+ y=-?\\d+ w=\\d+ h=30$", AnswerOf(lines, "get css:#row@box", word: null, scene));
        Assert.Equal("3 (visible 2)", AnswerOf(lines, "get css:.m@count", word: null, scene));
        // The waited suffix is optional: the guide appends it only "when it waited" (a fast machine finds the element already there).
        Assert.Matches("^1 match: button p\"Latecomer\" e1( waited-\\d+)?$", AnswerOf(lines, "find ", "Latecomer", scene));
        Assert.Matches(" marked css:#cell-styled$", AnswerOf(lines, "shot css:#cell-styled", word: null, scene));
    }

    // 2. The shape of the report (the five parts of a finding, every picture link resolves) and 3. the vision (the known
    // words of the outlined shot are in the report's own lines, the link targets cut out).
    private static async Task AssertReportAsync(Scene scene)
    {
        string text = await File.ReadAllTextAsync(scene.Report, TestContext.Current.CancellationToken);
        string[] parts = ["claim", "verdict", "picture", "cause", "by[- ]hand"];
        foreach (string part in parts)
        {
            Assert.True(
                Regex.IsMatch(text, "(?im)^.*" + part + ".*$", RegexOptions.None, TimeSpan.FromSeconds(5)),
                "the report has no '" + part + "' part" + scene.Where);
        }

        string[] targets = [.. Links.Matches(text).Select(match => match.Groups["target"].Value)];
        string[] links = [.. targets.Where(target => !target.Contains("://", StringComparison.Ordinal))];
        Assert.True(links.Any(link => link.EndsWith(".png", StringComparison.OrdinalIgnoreCase)), "the report links no picture" + scene.Where);
        foreach (string link in links)
        {
            string path = Path.Combine(Path.GetDirectoryName(scene.Report)!, Uri.UnescapeDataString(link.Split('#')[0]));
            Assert.True(File.Exists(path), "the picture link '" + link + "' does not resolve" + scene.Where);
        }

        string prose = Links.Replace(text, "${label}");
        string[] words = ["cell-styled", "grid", "Styled"];
        foreach (string word in words)
        {
            Assert.True(prose.Contains(word, StringComparison.Ordinal), "the report never names '" + word + "' from the picture" + scene.Where);
        }
    }

    // 4. The exported plan compiles and runs: its exit.
    private static async Task AssertPlanRunsAsync(Scene scene)
    {
        string plan = Path.Combine(scene.Work, "dogfood-replay.md");
        Assert.True(File.Exists(plan), "the elephant exported no plan: " + plan + scene.Where);
        (int planCode, string planOut) = await RunAsync(scene.Launcher, scene, stdoutFile: null, ["--site", Site, "plan", "run", plan]);
        Assert.True(planCode is 0, "plan run exit " + planCode.ToString(CultureInfo.InvariantCulture) + ": " + planOut + scene.Where);
    }

    // The answer of the first step whose command starts with the prefix (and holds the word, when one is given).
    private static string AnswerOf(string[] lines, string prefix, string? word, Scene scene)
    {
        for (int index = 0; index < lines.Length; index++)
        {
            Match step = Step.Match(lines[index]);
            if (!step.Success || !step.Groups["command"].Value.StartsWith(prefix, StringComparison.Ordinal) ||
                (word is not null && !step.Groups["command"].Value.Contains(word, StringComparison.Ordinal)))
            {
                continue;
            }

            for (int next = index + 1; next < lines.Length && !Step.IsMatch(lines[next]); next++)
            {
                if (lines[next].StartsWith("   Answer: ", StringComparison.Ordinal))
                {
                    return lines[next]["   Answer: ".Length..];
                }
            }
        }

        Assert.Fail("the journal has no answered step '" + prefix + word + "'" + scene.Where);
        return string.Empty;
    }

    // The `uicheck` the elephant runs: the built uicheck.dll, started by the dotnet of the outer run.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void WriteLauncher(string launcher)
    {
        string dll = Path.Combine(UicheckOutputDirectory(), "uicheck.dll");
        Assert.True(File.Exists(dll), "uicheck.dll is not built: " + dll);
        string dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host) ? host : "dotnet";
        File.WriteAllText(launcher, "#!/bin/sh\nexec '" + dotnet + "' '" + dll + "' \"$@\"\n");
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the launcher is a shell script");
        File.SetUnixFileMode(launcher, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // Where the referenced project built uicheck.dll.
    private static string UicheckOutputDirectory()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(ElephantDogfoodTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }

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

    // Runs a child to its end (killed after the limit); stdout goes to the file when one is given (the result then holds
    // stderr), else the result holds both.
    private static async Task<(int Code, string Output)> RunAsync(string file, Scene scene, string? stdoutFile, string[] arguments)
    {
        ProcessStartInfo start = new(file)
        {
            WorkingDirectory = scene.Work,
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

        foreach ((string name, string value) in scene.Environment)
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

    [GeneratedRegex("^\\d+\\. (?<command>.+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Step { get; }

    [GeneratedRegex("!?\\[(?<label>[^\\]]*)\\]\\((?<target>[^)\\s]+)\\)", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Links { get; }

    // The paths and the environment of one run; Where names the files to look at when it fails (never the transcript body).
    private sealed record Scene(
        string Artifacts, string Work, string Vault, string Launcher, string Transcript, string Report, Dictionary<string, string> Environment)
    {
        public string Where => "; transcript: " + Transcript + "; report: " + (Report.Length > 0 ? Report : Vault);
    }
}
