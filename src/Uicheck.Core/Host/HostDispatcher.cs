using System.IO.Pipes;
using System.Text;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The dispatcher of the host: it reads a request, runs the command in the queue of the
// host and writes the answer back (decision 0002 B1, B2, B14).
internal sealed class HostDispatcher
{
    // The number of characters of the name of a command the host does not know that go
    // into the log.
    private const int MaxLoggedName = 32;

    private readonly HostContext _context;
    private readonly HostQueue _queue;
    private readonly IReadOnlyDictionary<string, IHostCommand> _commands;
    private readonly HostLog _log;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown;

    // Starts the dispatcher of a host.
    public HostDispatcher(
        HostContext context,
        HostQueue queue,
        IReadOnlyDictionary<string, IHostCommand> commands,
        HostLog log,
        TimeProvider time,
        CancellationTokenSource shutdown)
    {
        _context = context;
        _queue = queue;
        _commands = commands;
        _log = log;
        _time = time;
        _shutdown = shutdown;
    }

    // Answers one request of a client.
    public async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            byte[]? payload = await HostProtocol.ReadFrameAsync(pipe, cancellationToken).ConfigureAwait(false);
            if (payload is null)
            {
                return;
            }

            HostRequest? request = HostProtocol.DecodeRequest(payload);
            if (request is null)
            {
                // The request is not one the host understands: the host says so in one
                // line in the log and closes the connection without an answer.
                _log.WriteNote("invalid request");
                return;
            }

            Answer answer = await DispatchAsync(request, cancellationToken).ConfigureAwait(false);
            await WriteAsync(pipe, answer).ConfigureAwait(false);

            if (_context.StopRequested)
            {
                await _shutdown.CancelAsync().ConfigureAwait(false);
            }
        }
        catch (IOException)
        {
            // The client went away.
        }
        catch (OperationCanceledException)
        {
            // The host stops.
        }
        catch (ObjectDisposedException)
        {
            // The host stops and closed the pipe.
        }
        catch (Exception exception) when (
            exception is not IOException and not ObjectDisposedException and not OperationCanceledException)
        {
            // Something else went wrong: the host says so in one line and keeps serving.
            _log.WriteNote("the request failed: " + exception.Message);
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Runs the command of the request and writes it in the log.
    private async Task<Answer> DispatchAsync(HostRequest request, CancellationToken cancellationToken)
    {
        string command = request.Args.Length > 0 ? request.Args[0] : string.Empty;
        string[] args = request.Args.Length > 1 ? request.Args[1..] : [];
        HostSession session = _context.SessionFor(request.Session);
        _context.Touch();

        long start = _time.GetTimestamp();
        Answer answer;
        if (!_commands.TryGetValue(command, out IHostCommand? implementation))
        {
            // A command the host does not know: the answer goes out at once.
            answer = Write(session, new Answer($"unknown command: {command}", ExitCode.Usage), command);
        }
        else
        {
            bool written = false;
            answer = await _queue
                .RunAsync(
                    command,
                    async () =>
                    {
                        Answer result = await RunAsync(implementation, session, args, cancellationToken).ConfigureAwait(false);
                        Answer line = Write(session, result, command);
                        written = true;
                        return line;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (!written)
            {
                // The host was busy: the answer of the queue goes out now.
                answer = Write(session, answer, command);
            }
        }

        // The host is not idle while it works.
        _context.Touch();
        long milliseconds = (long)_time.GetElapsedTime(start).TotalMilliseconds;
        bool known = _commands.ContainsKey(command);
        _log.Write(
            session.Name,
            known ? command : "?",
            (int)answer.Code,
            milliseconds,
            known ? null : LogName(command));
        return answer;
    }

    // The answer of the host goes through the writer of its session: the writer belongs
    // to that session alone, and it numbers the spills of that session.
    private static Answer Write(HostSession session, Answer answer, string command) =>
        session.Writer.Line(answer.Line, answer.Code, command);

    // The name of a command the host does not know, as it goes into the log: only the
    // letters, the digits, the dot, the dash and the underscore, and only the first
    // ones. A client cannot put a line of its own into the log that way.
    private static string LogName(string command)
    {
        StringBuilder builder = new(Math.Min(command.Length, MaxLoggedName));
        foreach (char character in command)
        {
            if (builder.Length >= MaxLoggedName)
            {
                break;
            }

            builder.Append(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '-');
        }

        return builder.Length is 0 ? "-" : builder.ToString();
    }

    // Writes the answer of the host back to the client.
    private static async Task WriteAsync(NamedPipeServerStream pipe, Answer answer)
    {
        await HostProtocol
            .WriteFrameAsync(
                pipe,
                HostProtocol.EncodeReply(new HostReply(answer.Line, (int)answer.Code)),
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    // Runs the command of the host: a command that fails does not take the host with it.
    private static async Task<Answer> RunAsync(
        IHostCommand command,
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        try
        {
            return await command.RunAsync(session, args, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsFailure(exception))
        {
            return new Answer("command failed: " + exception.Message, ExitCode.Unavailable);
        }
    }

    // The failures a command may have: the disk, the time, the browser in the wrong state.
    private static bool IsFailure(Exception exception)
    {
        return exception is IOException
            or TimeoutException
            or InvalidOperationException
            or UnauthorizedAccessException;
    }
}
