using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Cli.Tests;

// The client of the host against a host that answers that it leaves ("host leaving: run the command again", exit 3):
// that host took no request, so the client waits for it to be gone (its process number file goes) and sends the same
// command once more. The answer of the second try is the answer: a second "host leaving" is returned as it is, and no
// third try follows. A stop that meets a leaving host finds no host on its second try. The host here is a scripted
// pipe of this process that answers each connection with the next reply of its script; it writes the process number
// of this process, so the client sees a host that runs until the script removes the file.
public sealed class HostLeavingTests
{
    // The longest any of these tests may take.
    private const int Limit = 60_000;

    // The time the scripted host takes, after its answer that it leaves, to be gone.
    private static readonly TimeSpan _goneAfter = TimeSpan.FromMilliseconds(500);

    private static readonly HostReply _leaving = new(HostProtocol.Leaving, (int)ExitCode.Unavailable);

    // A host that leaves once, then a host that answers: exactly one more try, sent once the old host was gone, and its
    // answer is the answer.
    [Fact(Timeout = Limit)]
    [UnsupportedOSPlatform("windows")]
    public async Task Send_TheHostLeavesOnce_TriesOnceMoreAfterItIsGone_AndGivesTheSecondAnswerAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using CliSandbox sandbox = new();
        HostPaths paths = Paths(sandbox);
        await using ScriptedHost host = await ScriptedHost.StartAsync(paths, [_leaving, new HostReply("pong", 0)], leaveAtTheEnd: false);

        HostReply? reply = await new HostClient(paths, "default")
            .SendAsync("open", ["/page"], startIfMissing: false, TestContext.Current.CancellationToken);

        Assert.Equal(new HostReply("pong", 0), reply);
        Assert.Equal(["default open /page", "default open /page"], host.Requests);
        Assert.Equal(2, host.ConnectedAt.Count);
        Assert.True(
            host.ConnectedAt[1] >= host.GoneAt,
            "the second try came before the host that left was gone");
    }

    // A host that leaves, then another one that leaves as well: the second "host leaving" is the answer, and no third
    // try follows.
    [Fact(Timeout = Limit)]
    [UnsupportedOSPlatform("windows")]
    public async Task Send_TheHostLeavesTwice_GivesTheSecondLeavingAsItIs_AndTriesNoMoreAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using CliSandbox sandbox = new();
        HostPaths paths = Paths(sandbox);
        await using ScriptedHost host = await ScriptedHost.StartAsync(paths, [_leaving, _leaving], leaveAtTheEnd: false);

        HostReply? reply = await new HostClient(paths, "default")
            .SendAsync("open", ["/page"], startIfMissing: false, TestContext.Current.CancellationToken);

        // A third try would come at once: the host answers every connection past its script with "extra".
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        Assert.Equal(_leaving, reply);
        Assert.Equal(["default open /page", "default open /page"], host.Requests);
    }

    // A stop that meets a host that leaves: once that host is gone the second try finds no host (null, which the
    // command line answers "no host"), and nothing is started.
    [Fact(Timeout = Limit)]
    [UnsupportedOSPlatform("windows")]
    public async Task Stop_AHostThatLeaves_FindsNoHostOnceItIsGoneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix socket file");
        using CliSandbox sandbox = new();
        HostPaths paths = Paths(sandbox);
        await using ScriptedHost host = await ScriptedHost.StartAsync(paths, [_leaving], leaveAtTheEnd: true);

        HostReply? reply = await new HostClient(paths, "default")
            .SendAsync("stop", [], startIfMissing: false, TestContext.Current.CancellationToken);

        Assert.Null(reply);
        Assert.Equal(["default stop"], host.Requests);
        Assert.False(File.Exists(paths.PidPath));
    }

    // The paths of the site "lab" in the sandbox, its state directory made.
    private static HostPaths Paths(CliSandbox sandbox)
    {
        sandbox.MakeStateDirectory("lab");
        HostPaths paths = new(sandbox.StateOf("lab"), "lab");
        Assert.SkipWhen(paths.SocketPathTooLongMessage is not null, "the socket path of the sandbox is too long here");
        return paths;
    }

    // A host of the site on the wire alone: it answers each connection with the next reply of its script, and every
    // connection past the script with "extra". After each answer that it leaves, the process number file goes a moment
    // later (the host is gone); with leaveAtTheEnd the pipe and its socket file go before it after the last reply of
    // the script, and no connection is taken any more.
    private sealed class ScriptedHost : IAsyncDisposable
    {
        private readonly HostPaths _paths;
        private readonly IReadOnlyList<HostReply> _script;
        private readonly bool _leaveAtTheEnd;
        private readonly CancellationTokenSource _cancel = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Lock _gate = new();
        private readonly List<string> _requests = [];
        private readonly List<TimeSpan> _connectedAt = [];
        private readonly List<Task> _going = [];
        private Task _loop = Task.CompletedTask;
        private NamedPipeServerStream? _listener;

        private ScriptedHost(HostPaths paths, IReadOnlyList<HostReply> script, bool leaveAtTheEnd)
        {
            _paths = paths;
            _script = script;
            _leaveAtTheEnd = leaveAtTheEnd;
        }

        // The requests, as "<session> <args...>", in order.
        public IReadOnlyList<string> Requests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _requests];
                }
            }
        }

        // When each connection was taken, on the clock of the host.
        public IReadOnlyList<TimeSpan> ConnectedAt
        {
            get
            {
                lock (_gate)
                {
                    return [.. _connectedAt];
                }
            }
        }

        // When the process number file went the last time, on the clock of the host.
        public TimeSpan GoneAt
        {
            get
            {
                lock (_gate)
                {
                    return field;
                }
            }

            private set
            {
                lock (_gate)
                {
                    field = value;
                }
            }
        }

        // Starts the host; it returns once the pipe takes connections.
        public static async Task<ScriptedHost> StartAsync(HostPaths paths, IReadOnlyList<HostReply> script, bool leaveAtTheEnd)
        {
            ScriptedHost host = new(paths, script, leaveAtTheEnd);
            await File.WriteAllTextAsync(
                paths.PidPath,
                Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                TestContext.Current.CancellationToken);
            TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            host._loop = Task.Run(async () => await host.ServeAsync(ready, host._cancel.Token), CancellationToken.None);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, TestContext.Current.CancellationToken);
            return host;
        }

        public async ValueTask DisposeAsync()
        {
            await _cancel.CancelAsync();
            Task[] going;
            lock (_gate)
            {
                going = [.. _going];
            }

            try
            {
                await Task.WhenAll([_loop, .. going]).WaitAsync(TimeSpan.FromSeconds(10), TimeProvider.System, CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                // The host stopped while it waited for a client, or before it was gone.
            }

            // The loop let its listening instance go; one it left behind goes here.
            if (_listener is not null)
            {
                await _listener.DisposeAsync();
            }

            File.Delete(_paths.PidPath);
            _cancel.Dispose();
        }

        private NamedPipeServerStream Listener()
        {
            return new NamedPipeServerStream(
                _paths.PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }

        // Serves the connections one after the other. The listening instance is a field: the next one is open before
        // the answer of a connection goes, so the socket file stays while the host serves; a host that leaves at the
        // end opens none after its last reply.
        private async Task ServeAsync(TaskCompletionSource ready, CancellationToken cancellationToken)
        {
            try
            {
                _listener = Listener();
                _ = ready.TrySetResult();
                for (int index = 0; _listener is not null; index++)
                {
                    await _listener.WaitForConnectionAsync(cancellationToken);
                    NamedPipeServerStream accepted = _listener;
                    _listener = null;
                    await using (accepted)
                    {
                        if (index != _script.Count - 1 || !_leaveAtTheEnd)
                        {
                            _listener = Listener();
                        }

                        HostReply reply = index < _script.Count ? _script[index] : new HostReply("extra", 0);
                        await AnswerAsync(accepted, reply, cancellationToken);
                        if (index < _script.Count && reply == _leaving)
                        {
                            // The host goes a moment later, while the pipe takes the next connection: a try that does
                            // not wait for the host to be gone comes before it.
                            lock (_gate)
                            {
                                _going.Add(GoLaterAsync(cancellationToken));
                            }
                        }
                    }

                    if (_listener is null)
                    {
                        // The pipe went with its last instance: its socket file goes too.
                        File.Delete(_paths.SocketPath);
                    }
                }
            }
            finally
            {
                if (_listener is not null)
                {
                    await _listener.DisposeAsync();
                    _listener = null;
                }
            }
        }

        // The process number file goes after a moment: the host that said it leaves is gone.
        private async Task GoLaterAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(_goneAfter, TimeProvider.System, cancellationToken);
            GoneAt = _clock.Elapsed;
            File.Delete(_paths.PidPath);
        }

        // Reads the request of the connection, notes it, and answers it.
        private async Task AnswerAsync(NamedPipeServerStream pipe, HostReply reply, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _connectedAt.Add(_clock.Elapsed);
            }

            byte[] header = new byte[4];
            await pipe.ReadExactlyAsync(header, cancellationToken);
            byte[] payload = new byte[BinaryPrimitives.ReadInt32LittleEndian(header)];
            await pipe.ReadExactlyAsync(payload, cancellationToken);
            using (JsonDocument request = JsonDocument.Parse(payload))
            {
                string session = request.RootElement.GetProperty("session").GetString() ?? string.Empty;
                IEnumerable<string> args = request.RootElement.GetProperty("args").EnumerateArray()
                    .Select(arg => arg.GetString() ?? string.Empty);
                lock (_gate)
                {
                    _requests.Add(string.Join(' ', [session, .. args]));
                }
            }

            byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply);
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
            await pipe.WriteAsync(length, cancellationToken);
            await pipe.WriteAsync(body, cancellationToken);
            await pipe.FlushAsync(cancellationToken);
        }
    }
}
