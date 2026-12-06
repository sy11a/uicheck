using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// Counts the ObjectDisposedExceptions thrown in this process whose nearest frame of the core is in the queue of a host:
// a command that took its turn on a queue the host had already let go of. The dispatcher catches such a failure, so
// only its throw tells it apart. It watches from its start until it is disposed.
internal sealed class QueueDisposedWatch : IDisposable
{
    private readonly EventHandler<FirstChanceExceptionEventArgs> _handler;
    private int _count;

    public QueueDisposedWatch()
    {
        _handler = (_, args) => Seen(args.Exception);
        AppDomain.CurrentDomain.FirstChanceException += _handler;
    }

    // The throws seen so far.
    public int Count => Volatile.Read(ref _count);

    public void Dispose() => AppDomain.CurrentDomain.FirstChanceException -= _handler;

    // The handler runs on the throwing thread at the throw, so the stack of the thread holds the frames that threw.
    private void Seen(Exception exception)
    {
        if (exception is not ObjectDisposedException)
        {
            return;
        }

        foreach (StackFrame frame in new StackTrace(fNeedFileInfo: false).GetFrames())
        {
            Type? type = frame.GetMethod()?.DeclaringType;

            // The body of an async method is a type nested in the type that declares the method.
            Type? owner = type?.DeclaringType ?? type;
            if (owner is null || owner.Assembly != typeof(HostQueue).Assembly)
            {
                continue;
            }

            if (owner == typeof(HostQueue))
            {
                _ = Interlocked.Increment(ref _count);
            }

            return;
        }
    }
}
