using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Host.Tests;

// A command named "hold" that waits until the test frees one turn, then answers "held"; the test's started completes
// when the first one runs, and StopSeen when the host stops a run. The runs are counted. With heedStop false the wait
// does not heed the stop of the host: the command holds its connection until the test frees it.
internal sealed class HoldCommand(TaskCompletionSource started, bool heedStop = true) : IHostCommand, IDisposable
{
    private readonly SemaphoreSlim _turns = new(0);
    private int _runs;

    public string Name => "hold";

    // The runs of the command so far.
    public int Runs => Volatile.Read(ref _runs);

    // The context of the host, as the first run of the command saw it.
    public HostContext? Context { get; private set; }

    // Done when the host stops a run of the command (whether it heeds the stop or not).
    public TaskCompletionSource StopSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseOne() => _ = _turns.Release();

    public async Task<Answer> RunAsync(HostSession session, string[] args, CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _runs);
        Context ??= session.Context;
        await using CancellationTokenRegistration seen = cancellationToken.Register(() => StopSeen.TrySetResult());
        _ = started.TrySetResult();
        await _turns.WaitAsync(heedStop ? cancellationToken : CancellationToken.None);

        return new Answer("held", ExitCode.Ok);
    }

    public void Dispose() => _turns.Dispose();
}
