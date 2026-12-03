using Uicheck.Core.Host;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Tests.Check;

// The host of one session of a check run (CheckHosts): its own replies first, then the shared ones; every request
// recorded; a hook awaited inside a request (to start another run while this one is out). A request to set the session
// at the top of its tab is no request: it is recorded apart, by the number of requests before it.
internal sealed class AttemptHost(AttemptHost? shared) : IPlanHost
{
    private readonly Dictionary<string, Queue<HostReply>> _replies = [with(StringComparer.Ordinal)];
    private readonly Lock _gate = new();

    public List<string> Calls { get; } = [];

    // The number of requests before each request to set the session at the top of its tab, in order.
    public List<int> Tops { get; } = [];

    public Func<string, Task>? During { get; set; }

    public AttemptHost On(string request, string line, int code = 0)
    {
        lock (_gate)
        {
            if (!_replies.TryGetValue(request, out Queue<HostReply>? queue))
            {
                queue = new Queue<HostReply>();
                _replies[request] = queue;
            }

            queue.Enqueue(new HostReply(line, code));
        }

        return this;
    }

    // The one reply of a request, in place of the ones given before.
    public AttemptHost Replace(string request, string line, int code = 0)
    {
        lock (_gate)
        {
            _ = _replies.Remove(request);
        }

        return On(request, line, code);
    }

    public async Task<HostReply> SendAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        string request = string.Join(' ', [command, .. args]);
        lock (_gate)
        {
            Calls.Add(request);
        }

        if (During is { } during)
        {
            await during(request);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ReplyOf(request) ?? shared?.ReplyOf(request) ?? new HostReply("ok", 0);
    }

    // The reply of a request to set the session at the top of its tab: "top", exit 0, unless a test says otherwise.
    public HostReply TopReply { get; set; } = new("top", 0);

    // The replies of the first requests to set the session at the top, in order; TopReply once they are used.
    public Queue<HostReply> TopReplies { get; } = [];

    public Task<HostReply> TopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Tops.Add(Calls.Count);
            return Task.FromResult(TopReplies.Count > 0 ? TopReplies.Dequeue() : TopReply);
        }
    }

    // The scripted reply of a request; null when this host has none.
    private HostReply? ReplyOf(string request)
    {
        lock (_gate)
        {
            if (!_replies.TryGetValue(request, out Queue<HostReply>? queue))
            {
                return null;
            }

            return queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        }
    }
}
