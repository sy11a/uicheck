using Uicheck.Core.Host;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Tests.Check;

// The host of one session of a check run (CheckHosts): its own replies first, then the shared ones; every request
// recorded; a hook awaited inside a request (to start another run while this one is out).
internal sealed class AttemptHost(AttemptHost? shared) : IPlanHost
{
    private readonly Dictionary<string, Queue<HostReply>> _replies = [with(StringComparer.Ordinal)];
    private readonly Lock _gate = new();

    public List<string> Calls { get; } = [];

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
