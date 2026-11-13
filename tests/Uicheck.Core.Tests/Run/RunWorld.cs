using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// One test's world of a run: the good parkDir (GoodParkDir) with two parked tests in two categories, a state
// directory, a config directory, a working directory, a home, and a stand-in dotnet (a plain file, never run) in a
// folder of its own on the PATH. Everything lies in the temp root of the parkDir, outside the repository.
internal sealed class RunWorld : IDisposable
{
    public const string First = "SO301000";
    public const string Second = "SO302000";
    public const string Missing = "SO309999";

    public RunWorld()
    {
        Park.Write("parked/One.cs", "namespace Parked;\n\n[Category(\"" + First + "\")]\npublic sealed class One\n{\n}\n");
        Park.Write("parked/Two.cs", "namespace Parked;\n\n[Category(\"" + Second + "\")]\npublic sealed class Two\n{\n}\n");
        foreach (string directory in new[] { State, Config, Work, Home, Bin })
        {
            _ = Directory.CreateDirectory(directory);
        }

        File.WriteAllText(Dotnet, "#!/bin/sh\nexit 99\n");
        Environment = new MapEnvironment { ["PATH"] = Bin, ["HOME"] = Home };
    }

    public GoodParkDir Park { get; } = new();

    public string State => Path.Combine(Park.Root, "state");

    public string Config => Path.Combine(Park.Root, "config");

    public string Work => Path.Combine(Park.Root, "work");

    public string Home => Path.Combine(Park.Root, "home");

    public string Bin => Path.Combine(Park.Root, "bin");

    public string Dotnet => Path.Combine(Bin, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");

    public MapEnvironment Environment { get; }

    public RunRequest Request(int timeoutSeconds = RunExecution.DefaultTimeoutSeconds, params string[] categories) =>
        new("lab", Park.ParkDir, State, Config, Work, categories.Length is 0 ? [First, Second] : categories, timeoutSeconds);

    public RunExecution Execution(ITestRunner runner, ManualClock clock) => new(runner, Environment, clock, owner: null);

    // One run on a clock of its own that never moves.
    public async Task<RunOutcome> RunAsync(ITestRunner runner, RunRequest? request = null) =>
        await Execution(runner, new ManualClock()).RunAsync(request ?? Request(), TestContext.Current.CancellationToken);

    // The one run directory of the state.
    public string OnlyRun() => Assert.Single(Directory.GetDirectories(RunDirectory.RunsDirectory(State)));

    public void Dispose() => Park.Dispose();
}
