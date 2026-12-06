using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The queue of the host: one command at a time. A command that waits
// too long answers that the host is busy.
internal sealed class HostQueue : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TimeSpan _wait;
    private readonly TimeProvider _time;
    private RunningCommand? _running;

    // Starts the queue of a host.
    public HostQueue(TimeSpan wait, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);

        _wait = wait;
        _time = time;
    }

    // Runs a command in the queue. A command whose turn comes once its token is cancelled does not
    // run: its answer is the line of a host that leaves. A stop the token does not tell yet is for
    // the action to look at.
    public async Task<Answer> RunAsync(string command, Func<Task<Answer>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);

        // The name of the command goes into the queue when it takes its turn: a command
        // that finds the queue taken names the one that holds it, and the name is the
        // name of the command that runs, not the name of the one that waited.
        if (!await _gate.WaitAsync(_wait, cancellationToken).ConfigureAwait(false))
        {
            return new Answer(Busy(), ExitCode.Timeout);
        }

        // The wait may end with the turn although the token was cancelled meanwhile: the holder
        // gave the turn before the cancel reached the wait. The turn goes back, and nothing runs.
        if (cancellationToken.IsCancellationRequested)
        {
            _ = _gate.Release();
            return new Answer(HostProtocol.Leaving, ExitCode.Unavailable);
        }

        RunningCommand mine = new(command, _time.GetLocalNow());
        Volatile.Write(ref _running, mine);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            // The running command goes before the gate opens: the next one must find
            // its own name in the queue, not the name of the one that just left.
            _ = Interlocked.CompareExchange(ref _running, value: null, comparand: mine);
            _ = _gate.Release();
        }
    }

    // The queue ends with the host.
    public void Dispose() => _gate.Dispose();

    // The answer of a command that waited too long.
    private string Busy()
    {
        RunningCommand? running = Volatile.Read(ref _running);
        if (running is null)
        {
            return "busy: another command";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"busy: {running.Name} since {running.Since:HH:mm:ss}");
    }

    // The command that holds the queue.
    private sealed record RunningCommand(string Name, DateTimeOffset Since);
}
