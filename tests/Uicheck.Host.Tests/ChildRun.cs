using System.Diagnostics;
using System.Text;
using Xunit;

namespace Uicheck.Host.Tests;

// One child process of a test: stdout and stderr in one text in the order they came, a time limit after which
// the whole process tree is killed, and the time it took.
internal static class ChildRun
{
    internal sealed record Result(int Code, string Output, TimeSpan Elapsed);

    // Skips the test when the shell that runs a script of scripts/ (sh, bash) is not on the PATH: a stock Windows
    // has neither.
    public static void SkipUnlessShell(string shell) =>
        Assert.SkipUnless(IsOnPath(shell), shell + " is not on the PATH (the script runs in it)");

    // Tells whether a program of that name is in a folder of the PATH (with .exe on Windows).
    private static bool IsOnPath(string program)
    {
        string[] names = OperatingSystem.IsWindows() ? [program + ".exe", program] : [program];
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (folder.Length is 0)
            {
                continue;
            }

            foreach (string name in names)
            {
                if (File.Exists(Path.Combine(folder, name)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The environment of the child is the one of this process, with the variables of the map set (null removes
    // one) and the variables that name the MSBuild of the test host removed, so a child dotnet finds its own SDK.
    public static async Task<Result> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        TimeSpan limit)
    {
        StringBuilder output = new();
        Lock gate = new();
        using Process process = new() { StartInfo = StartInfo(fileName, arguments, workingDirectory, environment) };
        process.OutputDataReceived += (_, line) => Append(output, gate, line.Data);
        process.ErrorDataReceived += (_, line) => Append(output, gate, line.Data);
        Stopwatch watch = Stopwatch.StartNew();
        if (!process.Start())
        {
            throw new InvalidOperationException(fileName + " did not start");
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            // Returns after the exit and the end of both redirected streams.
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            lock (gate)
            {
                Assert.Fail($"the child '{string.Join(' ', arguments)}' did not end in {limit} and its process tree was killed; its output:\n{output}");
            }
        }

        watch.Stop();
        lock (gate)
        {
            return new Result(process.ExitCode, output.ToString(), watch.Elapsed);
        }
    }

    private static ProcessStartInfo StartInfo(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment)
    {
        ProcessStartInfo start = new(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (string name in start.Environment.Keys.ToArray())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("MSBUILD_", StringComparison.OrdinalIgnoreCase))
            {
                _ = start.Environment.Remove(name);
            }
        }

        foreach ((string name, string? value) in environment)
        {
            if (value is null)
            {
                _ = start.Environment.Remove(name);
            }
            else
            {
                start.Environment[name] = value;
            }
        }

        return start;
    }

    private static void Append(StringBuilder output, Lock gate, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (gate)
        {
            _ = output.Append(line).Append('\n');
        }
    }
}
