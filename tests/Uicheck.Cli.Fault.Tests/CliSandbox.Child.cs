using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using Xunit;

namespace Uicheck.Cli.Tests;

// The runs of the entry point in Uicheck.Cli.Fault.Tests: `dotnet <built uicheck.dll> ...` as a child process (the
// entry point of the product is internal to the assembly Uicheck.Cli.Tests; Main is Run). The child gets the
// environment of this process without the variables that name the MSBuild of the test host, with both variables
// pointed at the sandbox and the variables of the test. Nothing process-wide is redirected, so the tests of this
// project need no "console" collection.
internal sealed partial class CliSandbox
{
    private const string SiteVariable = "UICHECK_SITE";

    // A run that takes longer is killed with its tree: the slowest run here waits out two navigations of 30 s.
    private static readonly TimeSpan _childLimit = TimeSpan.FromMinutes(5);

    // Runs the entry point; the result is the exit code and what went to stdout and stderr, each line ended with "\n".
    public (int ExitCode, string Out, string Error) Run(params string[] arguments)
    {
        StringBuilder stdout = new();
        StringBuilder stderr = new();
        Lock gate = new();
        using Process process = new() { StartInfo = StartInfo(arguments) };
        process.OutputDataReceived += (_, line) => Append(stdout, gate, line.Data);
        process.ErrorDataReceived += (_, line) => Append(stderr, gate, line.Data);
        Assert.True(process.Start(), "uicheck did not start");
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(_childLimit))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            lock (gate)
            {
                Assert.Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"uicheck {string.Join(' ', arguments)} did not end in {_childLimit.TotalMinutes} min; its output:\n{stdout}{stderr}"));
            }
        }

        // The wait without a limit returns after the end of both redirected streams.
        process.WaitForExit();
        lock (gate)
        {
            return (process.ExitCode, stdout.ToString(), stderr.ToString());
        }
    }

    private ProcessStartInfo StartInfo(IReadOnlyList<string> arguments)
    {
        ProcessStartInfo start = new(Dotnet())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = Root,
        };
        start.ArgumentList.Add(Path.Combine(UicheckOutputDirectory(), "uicheck.dll"));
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

        start.Environment[StateVariable] = StateRoot;
        start.Environment[ConfigVariable] = ConfigPath;
        _ = start.Environment.Remove(SiteVariable);
        if (AllowHeadless)
        {
            start.Environment[HeadlessVariable] = "1";
        }
        else
        {
            _ = start.Environment.Remove(HeadlessVariable);
        }

        foreach ((string name, string? value) in Variables)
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

    // The dotnet of the outer run: the one the SDK names, else the one on the search path.
    private static string Dotnet()
    {
        return Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host)
            ? host
            : "dotnet";
    }

    // Where the referenced project built uicheck.dll.
    private static string UicheckOutputDirectory()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(CliSandbox).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }
}
