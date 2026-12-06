using System.Collections.Concurrent;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The state of a running host: its process number, its sessions and the request to stop.
/// </summary>
public sealed class HostContext
{
    /// <summary>
    /// The most sessions one host holds; a request for one more is refused.
    /// </summary>
    public const int MaxSessions = 32;

    // The names of the sessions do not tell the case apart: on a disk that does not either,
    // two such names would share one out folder and one journal.
    private readonly ConcurrentDictionary<string, HostSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _stateDirectory;
    private readonly long _startedAt;

    // The gate of the requests in flight and of the idle leave: a request that begins and
    // the idle watch that decides to leave never cross.
    private readonly Lock _requestGate = new();

    // The gate of the making of a session: the cap of the sessions is counted under it.
    private readonly Lock _sessionGate = new();
    private long _lastRequest;
    private int _stopRequested;
    private int _inFlight;
    private int _taken;
    private bool _leaving;

    /// <summary>
    /// Starts the state of a host.
    /// </summary>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="options">The options of the host.</param>
    /// <param name="processId">The process number of the host.</param>
    /// <param name="time">The clock of the host.</param>
    public HostContext(HostPaths paths, HostOptions options, int processId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        _stateDirectory = paths.StateDirectory;
        Paths = paths;
        Options = options;
        Time = time;
        ProcessId = processId;
        _startedAt = time.GetTimestamp();
        _lastRequest = _startedAt;
    }

    /// <summary>
    /// The process number of the host.
    /// </summary>
    public int ProcessId { get; }

    /// <summary>
    /// The name of the site the host belongs to.
    /// </summary>
    public string Site => Paths.Site;

    /// <summary>
    /// The options of the host: the profile of the site lives in them.
    /// </summary>
    public HostOptions Options { get; }

    /// <summary>
    /// The paths of the state of the site: the state of the login lives in them.
    /// </summary>
    public HostPaths Paths { get; }

    /// <summary>
    /// The clock of the host.
    /// </summary>
    public TimeProvider Time { get; }

    // The log of the running host, for the lines that belong to no request (a close of a
    // browser that outlived its wait); null before the host runs and in a context without one.
    internal HostLog? Log { get; set; }

    /// <summary>
    /// The time the host has been up.
    /// </summary>
    public TimeSpan Uptime => Time.GetElapsedTime(_startedAt);

    /// <summary>
    /// The number of sessions the host knows.
    /// </summary>
    public int SessionCount => _sessions.Count;

    /// <summary>
    /// Tells whether a command asked the host to stop.
    /// </summary>
    public bool StopRequested => Volatile.Read(ref _stopRequested) is not 0;

    /// <summary>
    /// The time since the last request arrived.
    /// </summary>
    public TimeSpan SinceLastRequest => Time.GetElapsedTime(Volatile.Read(ref _lastRequest));

    /// <summary>
    /// Notes that a request arrived.
    /// </summary>
    public void Touch() => Interlocked.Exchange(ref _lastRequest, Time.GetTimestamp());

    /// <summary>
    /// The session of that name; it is made when it is used the first time. Null when the
    /// name is not the name of a session, or when the host holds the most sessions it may.
    /// </summary>
    /// <param name="name">The name of the session.</param>
    /// <returns>The session, or null when it is refused.</returns>
    public HostSession? SessionFor(string name)
    {
        if (!HostSession.IsValidName(name))
        {
            return null;
        }

        string safe = HostPaths.SafeName(name);
        if (_sessions.TryGetValue(safe, out HostSession? known))
        {
            return known;
        }

        // A new session is counted under the gate: two requests for two new sessions
        // never pass the cap together. A session leaves only by the end command.
        lock (_sessionGate)
        {
            if (_sessions.TryGetValue(safe, out known))
            {
                return known;
            }

            if (_sessions.Count >= MaxSessions)
            {
                return null;
            }

            HostSession made = Make(safe, this);
            _sessions[safe] = made;
            return made;
        }
    }

    // The session of that name when the host knows it; never made (the end command: a session
    // the host does not know has nothing to end). Null for an unknown or a bad name.
    internal HostSession? Known(string name)
    {
        return HostSession.IsValidName(name) && _sessions.TryGetValue(HostPaths.SafeName(name), out HostSession? known)
            ? known
            : null;
    }

    // Takes the session out of the table of the host (the end command, in the queue of the
    // host): it is marked ended, and the next request of its name gets a new session. A newer
    // session of the same name is never taken out.
    internal void End(HostSession session)
    {
        lock (_sessionGate)
        {
            session.Ended = true;
            _ = _sessions.TryRemove(new KeyValuePair<string, HostSession>(session.Name, session));
        }
    }

    // Notes that a connection began to be served: the host does not leave on its idle
    // timer while a request is read, queued or run. False when the host already decided
    // to leave, on its idle timer or on a stop: the client is told that the host leaves.
    internal bool BeginRequest()
    {
        lock (_requestGate)
        {
            if (_leaving)
            {
                return false;
            }

            _inFlight++;
            return true;
        }
    }

    // Notes that a connection was served: the idle clock starts again from here.
    internal void EndRequest()
    {
        lock (_requestGate)
        {
            _inFlight--;
            Touch();
        }
    }

    // The number of requests the host has read and decoded and that have not ended yet.
    internal int RequestsTaken => Volatile.Read(ref _taken);

    // Notes that a request was read and decoded.
    internal void TakeRequest() => Interlocked.Increment(ref _taken);

    // Notes that a request that was taken has ended: answered, failed or dropped.
    internal void ReleaseRequest() => Interlocked.Decrement(ref _taken);

    // Tells whether the host leaves on its idle timer: no request in flight, and none
    // answered for the idle timeout. Once true, no request begins any more. A known limit:
    // a command that never returns keeps the host up; the time limits of the commands
    // themselves (the limit of a run, the timeouts of the browser) bound that.
    internal bool LeaveIfIdle(TimeSpan idleTimeout)
    {
        lock (_requestGate)
        {
            if (_inFlight > 0 || SinceLastRequest <= idleTimeout)
            {
                return false;
            }

            _leaving = true;
            return true;
        }
    }

    /// <summary>
    /// Asks the host to stop after the answer of the running command is written. From here on no
    /// request begins: a connection that comes is told that the host leaves, as after an idle
    /// leave, and a command that waits for its turn does not run.
    /// </summary>
    public void RequestStop()
    {
        // Under the gate of the requests: a request that begins and the stop never cross.
        lock (_requestGate)
        {
            _leaving = true;
            _ = Interlocked.Exchange(ref _stopRequested, 1);
        }
    }

    // The session of that name, with the writer of its answers.
    private static HostSession Make(string name, HostContext context) =>
        new(name, new AnswerWriter(context.OutDirectory(name)), context);

    // The out directory of a session: the spills of that session.
    private string OutDirectory(string session) => Path.Combine(_stateDirectory, "out", session);
}
