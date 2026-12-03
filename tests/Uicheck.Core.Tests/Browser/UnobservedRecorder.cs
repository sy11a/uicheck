namespace Uicheck.Core.Tests.Browser;

// The messages of the failures the collector reports as unobserved while it is subscribed.
internal sealed class UnobservedRecorder : IDisposable
{
    private readonly List<string> _messages = [];
    private readonly EventHandler<UnobservedTaskExceptionEventArgs> _handler;

    public UnobservedRecorder()
    {
        _handler = (_, args) =>
        {
            lock (_messages)
            {
                _messages.AddRange(args.Exception.InnerExceptions.Select(inner => inner.Message));
            }
        };
        TaskScheduler.UnobservedTaskException += _handler;
    }

    public string[] Messages
    {
        get
        {
            lock (_messages)
            {
                return [.. _messages];
            }
        }
    }

    public void Dispose() => TaskScheduler.UnobservedTaskException -= _handler;
}
