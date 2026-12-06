using System.Diagnostics;
using System.Globalization;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// A host run in this process on a task, stopped and cleaned up on dispose.
internal sealed class RunningHost : IAsyncDisposable
{
    // How often the wait for the requests the host took looks at its count.
    private static readonly TimeSpan _takenPoll = TimeSpan.FromMilliseconds(15);

    private readonly CancellationTokenSource _cancel = new();
    private readonly HostServer _server;

    private RunningHost(HostPaths paths, HostOptions options, TimeProvider? time)
    {
        Paths = paths;
        _server = new HostServer(paths, options, Environment.ProcessId, time);
        Outcome = Task.Run(async () => await _server.RunAsync(_cancel.Token));
    }

    public HostPaths Paths { get; }

    public Task<HostOutcome> Outcome { get; }

    // Starts a host and waits until it answers (or until it has already left).
    public static async Task<RunningHost> StartAsync(TempState state, HostOptions? options = null)
    {
        RunningHost host = await StartClockedAsync(state, options ?? new HostOptions(), clock: null);
        return host;
    }

    // Starts a host on the clock given (the clock of the system when none) and waits until it answers (or until it has
    // already left).
    public static async Task<RunningHost> StartClockedAsync(TempState state, HostOptions options, TimeProvider? clock)
    {
        RunningHost host = new(state.Paths, options, clock);

        // The pipe client keeps trying to connect until its timeout, so one ping waits for
        // the host to come up; a host that left at once ends the wait early.
        Task<HostReply> ping = Wire.AskAsync(state.Paths, "default", 15_000, "ping");
        _ = await Task.WhenAny(ping, host.Outcome);
        return host;
    }

    // Waits until the host has read and decoded at least the given number of requests that have not ended yet (a request
    // that waits its turn in the queue counts); fails with the count seen when they are not there within the limit.
    public async Task WaitTakenAsync(int count, TimeSpan limit)
    {
        Stopwatch watch = Stopwatch.StartNew();
        int taken = _server.RequestsTaken;
        while (taken < count)
        {
            if (watch.Elapsed >= limit)
            {
                Assert.Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"the host took {taken} of {count} requests within {limit}"));
            }

            await Task.Delay(_takenPoll, TimeProvider.System, TestContext.Current.CancellationToken);
            taken = _server.RequestsTaken;
        }
    }

    // Stops the host and waits for it; false when it did not leave in time.
    public async Task<bool> StopAsync()
    {
        await _cancel.CancelAsync();
        try
        {
            _ = await Outcome.WaitAsync(TimeSpan.FromSeconds(15), TimeProvider.System, TestContext.Current.CancellationToken);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _ = await StopAsync();
        _server.Dispose();
        _cancel.Dispose();
    }
}
