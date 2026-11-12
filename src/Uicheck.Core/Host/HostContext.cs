using System.Collections.Concurrent;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

/// <summary>
/// The state of a running host: its process number, its sessions and the request to stop
/// (decision 0002 B14).
/// </summary>
public sealed class HostContext
{
    private readonly ConcurrentDictionary<string, HostSession> _sessions = new(StringComparer.Ordinal);
    private readonly string _stateDirectory;
    private readonly long _startedAt;
    private long _lastRequest;
    private int _stopRequested;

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
    /// The session of that name; it is made when it is used the first time.
    /// </summary>
    /// <param name="name">The name of the session.</param>
    /// <returns>The session.</returns>
    public HostSession SessionFor(string name)
    {
        string safe = HostPaths.SafeName(name);
        return _sessions.GetOrAdd(safe, (key, context) => Make(key, context), this);
    }

    /// <summary>
    /// Asks the host to stop after the answer of the running command is written.
    /// </summary>
    public void RequestStop() => Interlocked.Exchange(ref _stopRequested, 1);

    // The session of that name, with the writer of its answers.
    private static HostSession Make(string name, HostContext context) =>
        new(name, new AnswerWriter(context.OutDirectory(name)), context);

    // The out directory of a session: the spills of that session.
    private string OutDirectory(string session) => Path.Combine(_stateDirectory, "out", session);
}
