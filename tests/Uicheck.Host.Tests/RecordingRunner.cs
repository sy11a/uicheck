using System.Diagnostics;
using System.Reflection;
using Uicheck.Core.Run;

namespace Uicheck.Host.Tests;

// A runner of `dotnet test` for the run tests: the real one of the executable with each call kept (its outcome, its
// time and whether its TRX was there after it), or, without an inner runner, one that must never be called. With a
// fake behaviour the calls are answered by it, while the look at a child a run lock names is still the real one
// (it only looks: the runner has no kill of such a child). Each look the run asks for is kept with its answer.
internal sealed class RecordingRunner(ITestRunner? inner, Func<TestRunRequest, TestRunOutcome>? fake = null) : ITestRunner
{
    private readonly Lock _gate = new();
    private readonly List<Call> _calls = [];
    private readonly List<(TestRunChild Child, bool Running)> _looks = [];

    public IReadOnlyList<Call> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    // The children of a run lock the run asked about, with the answer, in their order.
    public IReadOnlyList<(TestRunChild Child, bool Running)> Looks
    {
        get
        {
            lock (_gate)
            {
                return [.. _looks];
            }
        }
    }

    // The runner of the executable: DotnetProcess is internal to uicheck.dll, so it is made by reflection from the
    // built file. The core of this process is the one uicheck.dll binds to, so the interface is the same type.
    public static RecordingRunner Real() => new(Executable());

    // The real look at a child a run lock names, with calls the fake answers: nothing is started.
    public static RecordingRunner RealLook(Func<TestRunRequest, TestRunOutcome> fake) => new(Executable(), fake);

    // The real runner whose children get the hang limit given instead of the one of the run (the budget): the switch
    // of the test platform is the real one, only its value is smaller than the budget.
    public static RecordingRunner RealWithHangLimit(string limit) => new(Executable()) { HangLimit = limit };

    // The value that replaces the one after --blame-hang-timeout; null keeps the arguments of the run.
    public string? HangLimit { get; init; }

    public async Task<TestRunOutcome> RunAsync(TestRunRequest request, CancellationToken cancellationToken)
    {
        if (inner is null)
        {
            throw new InvalidOperationException("a run that must not start dotnet started it");
        }

        if (HangLimit is not null)
        {
            List<string> arguments = [.. request.Arguments];
            int hang = arguments.IndexOf("--blame-hang-timeout");
            if (hang < 0)
            {
                throw new InvalidOperationException("the run gave no hang limit");
            }

            arguments[hang + 1] = HangLimit;
            request = request with { Arguments = arguments };
        }

        long start = Stopwatch.GetTimestamp();
        TestRunOutcome outcome = fake is null ? await inner.RunAsync(request, cancellationToken) : fake(request);
        lock (_gate)
        {
            _calls.Add(new Call(request, outcome, Stopwatch.GetElapsedTime(start), File.Exists(request.TrxPath)));
        }

        return outcome;
    }

    public bool IsRunning(TestRunChild child)
    {
        bool running = inner?.IsRunning(child) ?? false;
        lock (_gate)
        {
            _looks.Add((child, running));
        }

        return running;
    }

    private static ITestRunner Executable()
    {
        Assembly cli = Assembly.LoadFrom(Path.Combine(UicheckOutputDir(), "uicheck.dll"));
        Type type = cli.GetType("Uicheck.Cli.DotnetProcess", throwOnError: true)!;
        return (ITestRunner)Activator.CreateInstance(type, nonPublic: true)!;
    }

    // Where the referenced project built uicheck.dll (the metadata of the project file).
    private static string UicheckOutputDir()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(RecordingRunner).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }

    internal sealed record Call(TestRunRequest Request, TestRunOutcome Outcome, TimeSpan Elapsed, bool TrxThere);
}
