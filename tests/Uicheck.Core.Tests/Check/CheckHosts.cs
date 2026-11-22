using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Plan;

namespace Uicheck.Core.Tests.Check;

// The hosts of a check run, one per session the controller asks for (check-<id>-<n>), on one clock: replies scripted per
// "<command> <args...>" for every session (Shared) or for one session (this[session]); a queue each, whose last reply
// repeats; a request with no script answers "ok" with exit 0. The sessions asked for, in order, and the waits the run
// asked for (never slept).
internal sealed class CheckHosts
{
    private readonly Dictionary<string, AttemptHost> _hosts = [with(StringComparer.Ordinal)];

    public CheckHosts() => Shared = new AttemptHost(shared: null);

    // The replies of every session.
    public AttemptHost Shared { get; }

    public StepClock Clock { get; } = new();

    public RecordedDelays Delays { get; } = new();

    // The sessions the controller asked for a host, in order: the sweep's first, then once per attempt and reopen.
    public List<string> Asked { get; } = [];

    // The sessions a run ends before attempt 1, in their order (review 2, finding 10): an earlier run's leftovers of
    // attempts 2 and 3 and of every reopen; attempt 1 ends its own session itself.
    internal static string[] Sweep(string id = "c1")
    {
        string head = "check-" + id + "-";
        return [head + "1-v", head + "2", head + "2-v", head + "3", head + "3-v"];
    }

    // The hosts of the sessions the run used, by session.
    public IReadOnlyDictionary<string, AttemptHost> Hosts => _hosts;

    // The host of a session, made on first use.
    public AttemptHost this[string session]
    {
        get
        {
            if (!_hosts.TryGetValue(session, out AttemptHost? host))
            {
                host = new AttemptHost(Shared);
                _hosts[session] = host;
            }

            return host;
        }
    }

    // The host factory the controller takes.
    public IPlanHost For(string session)
    {
        Asked.Add(session);
        return this[session];
    }

    // The reply of every session to a request, in place of any given before.
    public CheckHosts On(string request, string line, int code = 0)
    {
        _ = Shared.Replace(request, line, code);
        return this;
    }
}
