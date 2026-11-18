using System.Collections.Concurrent;
using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Browser.Tests;

// The browser of the host with a count of the contexts it made: a clear that refuses opens none, a clear that works
// opens exactly one. (Whether a context is still open cannot be asked here: the members of Playwright that say it
// are banned in this tier.) It counts the restarts that reach it, can say that the browser is gone (not alive) until
// the next restart, which closes the old browser for real and launches a new one, and can make the next restarts
// fail without touching the browser. It counts the contexts asked for (a refused one included) and the checks of the
// driver; a check is the real one of the host unless the test says that the driver is dead, and then the browser is
// gone as the host leaves it when its probe fails. The contexts made while HangCloses is set never finish their close
// (the real context is closed under it), the way a close that hangs holds its caller; CloseHeldAsync tells when such a close
// was asked for, and LastAskedAt when the last context was asked for, so a test can time the close alone. The next contexts asked for can
// time out with a driver that answers: the real probe of the host runs, and the call throws the TimeoutException the
// host rethrows then. (The real browser under the host cannot be made to take longer than the bound of 10 s from this
// tier: this seam sits above the host browser, so its own branch for the timeout is not run.) The contexts made while
// RecordsClears is set write down the origin of every Storage.clearDataForOrigin their protocol sessions send.
internal sealed class CountingBrowser : IHostBrowser
{
    private readonly IHostBrowser _inner;
    private readonly ConcurrentQueue<string> _clearedOrigins = new();
    private int _timeOuts;
    private int _recordsClears;
    private int _opened;
    private int _asked;
    private int _restarts;
    private int _failRestarts;
    private int _gone;
    private int _checks;
    private int _driverDead;
    private int _hangCloses;
    private long _lastAskedAt;
    private Task? _release;
    private readonly TaskCompletionSource<long> _closeHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _contextHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public CountingBrowser(IHostBrowser inner) => _inner = inner;

    // The timestamp (TimeProvider.System) of the last call of NewContextAsync.
    public long LastAskedAt => Volatile.Read(ref _lastAskedAt);

    // The timestamp at which the first close of a context made while HangCloses was set is asked for, once it is.
    public async Task<long> CloseHeldAsync(TimeSpan bound, CancellationToken cancellationToken)
    {
#pragma warning disable VSTHRD003 // the task of this fake, completed when a context it made is asked to close
        return await _closeHeld.Task.WaitAsync(bound, TimeProvider.System, cancellationToken);
#pragma warning restore VSTHRD003
    }

    // The next context asked for waits until release completes before it reaches the browser of the host: the command
    // that asks for it (a clear, after its calls went out) holds the queue of the host meanwhile. ContextHeldAsync
    // completes when that context is asked for and waits.
    public void HoldNextContext(Task release) => Volatile.Write(ref _release, release);

    public async Task ContextHeldAsync(CancellationToken cancellationToken)
    {
#pragma warning disable VSTHRD003 // the task of this fake, completed when the held context is asked for
        await _contextHeld.Task.WaitAsync(cancellationToken);
#pragma warning restore VSTHRD003
    }

    public int OpenedContexts => Volatile.Read(ref _opened);

    // The calls of NewContextAsync that reached the browser of the host, a refused one included.
    public int AskedContexts => Volatile.Read(ref _asked);

    // The calls of RestartAsync that reached the browser of the host, a failed one included.
    public int Restarts => Volatile.Read(ref _restarts);

    // The calls of CheckDriverAsync.
    public int DriverChecks => Volatile.Read(ref _checks);

    public int Generation => _inner.Generation;

    public bool IsAlive => Volatile.Read(ref _gone) is 0 && _inner.IsAlive;

    // The contexts made while this is set never finish their close.
    public bool HangCloses
    {
        get => Volatile.Read(ref _hangCloses) is not 0;
        set => Volatile.Write(ref _hangCloses, value ? 1 : 0);
    }

    // The contexts made while this is set record the origins their clears send to the browser.
    public bool RecordsClears
    {
        get => Volatile.Read(ref _recordsClears) is not 0;
        set => Volatile.Write(ref _recordsClears, value ? 1 : 0);
    }

    // The origins of the calls of Storage.clearDataForOrigin, in their order.
    public IReadOnlyList<string> ClearedOrigins => [.. _clearedOrigins];

    // The next contexts asked for time out after a probe of the driver that answers, the way the host answers a
    // context that does not come within its bound.
    public void TimeOutNextContexts(int count) => Volatile.Write(ref _timeOuts, count);

    // The browser is gone, the way a process that died leaves the host: not alive until the next restart.
    public void Gone() => Volatile.Write(ref _gone, 1);

    // The next restarts answer false without touching the browser, the way a launch that fails leaves the host.
    public void FailNextRestarts(int count) => Volatile.Write(ref _failRestarts, count);

    // The checks of the driver answer that it is dead (true) or ask the host (false).
    public void DriverDead(bool dead) => Volatile.Write(ref _driverDead, dead ? 1 : 0);

    public async Task<bool> EnsureAsync(CancellationToken cancellationToken) =>
        await _inner.EnsureAsync(cancellationToken);

    public async Task<bool> RestartAsync(CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _restarts);
        if (Interlocked.Decrement(ref _failRestarts) >= 0)
        {
            return false;
        }

        Volatile.Write(ref _failRestarts, 0);
        Volatile.Write(ref _gone, 0);
        return await _inner.RestartAsync(cancellationToken);
    }

    public async Task<bool> CheckDriverAsync(CancellationToken cancellationToken)
    {
        _ = Interlocked.Increment(ref _checks);
        if (Volatile.Read(ref _driverDead) is 0)
        {
            return await _inner.CheckDriverAsync(cancellationToken);
        }

        // The host drops a browser whose driver makes no context: the next command launches it again.
        Gone();
        return false;
    }

    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options)
    {
        _ = Interlocked.Increment(ref _asked);
        Volatile.Write(ref _lastAskedAt, TimeProvider.System.GetTimestamp());
        if (Interlocked.Exchange(ref _release, value: null) is { } release)
        {
            _ = _contextHeld.TrySetResult();
#pragma warning disable VSTHRD003 // the gate of the test, completed when the test lets the context come
            await release;
#pragma warning restore VSTHRD003
        }

        if (Interlocked.Decrement(ref _timeOuts) >= 0)
        {
            // The probe of the host on the live driver: it answers, so the host rethrows the timeout.
            if (!await _inner.CheckDriverAsync(CancellationToken.None))
            {
                throw new InvalidOperationException("the driver of the lab did not answer its probe");
            }

            throw new TimeoutException("the context did not come in time");
        }

        Volatile.Write(ref _timeOuts, 0);
        IBrowserContext context = await _inner.NewContextAsync(options);
        _ = Interlocked.Increment(ref _opened);
        if (RecordsClears)
        {
            context = ClearRecorder.Wrap(context, _clearedOrigins);
        }

#pragma warning disable CA2000 // the context goes to the caller, as the real one would
        return HangCloses
            ? HangingClose.Wrap(context, () => _ = _closeHeld.TrySetResult(TimeProvider.System.GetTimestamp()))
            : context;
#pragma warning restore CA2000
    }

    public void Dispose() => _inner.Dispose();
}
