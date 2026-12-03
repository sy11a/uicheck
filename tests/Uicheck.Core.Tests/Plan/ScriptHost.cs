using Uicheck.Core.Host;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Tests.Plan;

// A host whose replies a test scripts per "<command> <args...>": a queue each, whose last reply repeats. A request
// with no script answers "ok" with exit 0. Every request is recorded, and may move the clock on. A request to set the
// session at the top of its tab is no request: it is recorded apart, by the number of requests before it, and answers
// or fails as a test says.
internal sealed class ScriptHost(AutoClock clock) : IPlanHost
{
    private readonly Dictionary<string, Queue<HostReply>> _replies = [with(StringComparer.Ordinal)];

    public ScriptHost()
        : this(new AutoClock())
    {
    }

    public AutoClock Clock { get; } = clock;

    public List<string> Calls { get; } = [];

    // The number of requests before each request to set the session at the top of its tab, in order.
    public List<int> Tops { get; } = [];

    // The failure of a request to set the session at the top of its tab; null when it does it.
    public Exception? TopFailure { get; set; }

    // The reply of a request to set the session at the top of its tab: "top", exit 0, unless a test says otherwise.
    public HostReply TopReply { get; set; } = new("top", 0);

    // The replies of the first requests to set the session at the top, in order; TopReply once they are used.
    public Queue<HostReply> TopReplies { get; } = [];

    // Runs inside a request to set the session at the top of its tab, before its failure (e.g. to cancel the run).
    public Action? DuringTop { get; set; }

    // The time each request takes on the clock, per "<command> <args...>".
    public Dictionary<string, TimeSpan> Cost { get; } = [with(StringComparer.Ordinal)];

    // Runs inside a request (e.g. to cancel the run).
    public Action<string>? During { get; set; }

    public ScriptHost On(string request, string line, int code = 0)
    {
        if (!_replies.TryGetValue(request, out Queue<HostReply>? queue))
        {
            queue = new Queue<HostReply>();
            _replies[request] = queue;
        }

        queue.Enqueue(new HostReply(line, code));
        return this;
    }

    public Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        string request = string.Join(' ', [command, .. args]);
        Calls.Add(request);
        During?.Invoke(request);
        if (Cost.TryGetValue(request, out TimeSpan cost))
        {
            Clock.Advance(cost);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!_replies.TryGetValue(request, out Queue<HostReply>? queue))
        {
            return Task.FromResult(new HostReply("ok", 0));
        }

        return Task.FromResult(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
    }

    public async Task<HostReply> TopAsync(CancellationToken cancellationToken)
    {
        Tops.Add(Calls.Count);
        DuringTop?.Invoke();
        if (TopFailure is { } failure)
        {
            await Task.FromException(failure);
        }

        return TopReplies.Count > 0 ? TopReplies.Dequeue() : TopReply;
    }
}
