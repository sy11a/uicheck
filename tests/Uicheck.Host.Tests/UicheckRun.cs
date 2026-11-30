using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// One `dotnet <built uicheck.dll> run ...` of the end-to-end test of `uicheck run` (RunExitTests): stdout and stderr
// apart, the environment of the test with the state and config directories of the scene, a time limit after which the
// tree is killed, and a hook that runs while the process runs (it gets the id of the process and a token that fires
// once it has exited).
internal static class UicheckRun
{
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(8);

    // One answer of `uicheck run`: its code, stdout, stderr, and when the process ended.
    internal sealed record Answered(int Code, string Output, string Error, DateTimeOffset Ended)
    {
        public string Line => Output.TrimEnd('\n');

        public string Describe() =>
            string.Create(CultureInfo.InvariantCulture, $"exit {Code}\nstdout: {Output}\nstderr: {Error}");
    }

    public static async Task<Answered> RunAsync(
        string stateDirectory,
        string configDirectory,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Func<int, CancellationToken, Task>? during,
        ITestOutputHelper output,
        string label)
    {
        StringBuilder stdout = new();
        StringBuilder stderr = new();
        Lock gate = new();
        Stopwatch watch = Stopwatch.StartNew();
        using Process process = new() { StartInfo = StartInfo(stateDirectory, configDirectory, workingDirectory, arguments) };
        process.OutputDataReceived += (_, line) => Append(stdout, gate, line.Data);
        process.ErrorDataReceived += (_, line) => Append(stderr, gate, line.Data);
        Assert.True(process.Start(), "uicheck did not start");
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(_limit);
        using CancellationTokenSource exited = new();
        Task watching = during is null ? Task.CompletedTask : during(process.Id, exited.Token);
        try
        {
            await process.WaitForExitAsync(limit.Token);
            await exited.CancelAsync();
        }
        catch (OperationCanceledException)
        {
            await exited.CancelAsync();
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            Assert.Fail(string.Create(CultureInfo.InvariantCulture, $"uicheck run ({label}) did not end in {_limit.TotalMinutes} min; its output:\n{stdout}{stderr}"));
        }

        DateTimeOffset ended = DateTimeOffset.UtcNow;
        watch.Stop();
        await watching;
        lock (gate)
        {
            Answered answered = new(process.ExitCode, stdout.ToString(), stderr.ToString(), ended);
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"uicheck run ({label}): exit {answered.Code} in {watch.Elapsed.TotalSeconds:F1} s: {answered.Line}"));
            return answered;
        }
    }

    // The environment of the test without the variables that name the MSBuild of the test host, with the directories
    // of the scene and the browsers of this machine.
    private static ProcessStartInfo StartInfo(string stateDirectory, string configDirectory, string workingDirectory, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(ParkedPackage.Dotnet())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        start.ArgumentList.Add(Path.Combine(OutputDirectory(), "uicheck.dll"));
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

        // UICHECK_STATE_DIR is the root of the state of the sites: the state directory of the site is the
        // directory of its name below it, so the root is its parent.
        start.Environment["UICHECK_STATE_DIR"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(stateDirectory));
        start.Environment["UICHECK_CONFIG_DIR"] = configDirectory;
        _ = start.Environment.Remove("UICHECK_SITE");
        start.Environment[RunEnvironment.BrowsersPathVariable] = ParkedPackage.BrowsersPath();
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return start;
    }

    private static void Append(StringBuilder text, Lock gate, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (gate)
        {
            _ = text.Append(line).Append('\n');
        }
    }

    // Where the referenced project built uicheck.dll.
    private static string OutputDirectory()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(UicheckRun).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }
}
