using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// A host run in this process on a task, stopped and cleaned up on dispose.
internal sealed class RunningHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly HostServer _server;

    private RunningHost(HostPaths paths, HostOptions options)
    {
        Paths = paths;
        _server = new HostServer(paths, options, Environment.ProcessId);
        Outcome = Task.Run(async () => await _server.RunAsync(_cancel.Token));
    }

    public HostPaths Paths { get; }

    public Task<HostOutcome> Outcome { get; }

    // Starts a host and waits until it answers (or until it has already left).
    public static async Task<RunningHost> StartAsync(TempState state, HostOptions? options = null)
    {
        RunningHost host = new(state.Paths, options ?? new HostOptions());

        // The pipe client keeps trying to connect until its timeout, so one ping waits for
        // the host to come up; a host that left at once ends the wait early.
        Task<HostReply> ping = Wire.AskAsync(state.Paths, "default", 15_000, "ping");
        _ = await Task.WhenAny(ping, host.Outcome);
        return host;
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
