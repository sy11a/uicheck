using System.Globalization;
using System.IO.Pipes;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Output;

namespace Uicheck.Core.Host;

// The dispatcher of the host: it reads a request, runs the command in the queue of the
// host and writes the answer back.
internal sealed class HostDispatcher
{
    // The number of characters of the name of a command the host does not know that go
    // into the log.
    private const int MaxLoggedName = 32;

    // The line of a request whose session name breaks the rule of a session name.
    private const string BadSessionName = "bad session name";

    // The time a client has to send its whole request once it connected: a client that
    // sends nothing, or half a frame, is dropped and holds no connection of the host.
    private static readonly TimeSpan _requestReadTimeout = TimeSpan.FromSeconds(5);

    // The time a client of a host that leaves has to send its request, and the host to tell it
    // that it leaves: short, as the host waits for it on its way out.
    private static readonly TimeSpan _leavingTimeout = TimeSpan.FromSeconds(1);

    // The line of a request for one more session than the host holds.
    private static readonly string _tooManySessions =
        "too many sessions (max " + HostContext.MaxSessions.ToString(CultureInfo.InvariantCulture) + ")";

    private readonly HostContext _context;
    private readonly HostQueue _queue;
    private readonly IReadOnlyDictionary<string, IHostCommand> _commands;
    private readonly HostLog _log;
    private readonly HostJournal _journal;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _shutdown;

    // Starts the dispatcher of a host.
    public HostDispatcher(
        HostContext context,
        HostQueue queue,
        IReadOnlyDictionary<string, IHostCommand> commands,
        HostLog log,
        HostJournal journal,
        TimeProvider time,
        CancellationTokenSource shutdown)
    {
        _context = context;
        _queue = queue;
        _commands = commands;
        _log = log;
        _journal = journal;
        _time = time;
        _shutdown = shutdown;
    }

    // Answers one request of a client.
    public async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        // The request is in flight from the connection on: the host does not leave on its
        // idle timer while it reads, queues or runs it. A host that already decided to
        // leave, or that stops, takes no request: the client is told so, and its command,
        // which did not run, runs again with the next host.
        if (cancellationToken.IsCancellationRequested || !_context.BeginRequest())
        {
            await LeavingAsync(pipe, readRequest: true).ConfigureAwait(false);
            return;
        }

        try
        {
            await ServeRequestAsync(pipe, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _context.EndRequest();
        }
    }

    // Reads the request of a client in a bounded time: null when the client sent no
    // whole request in time, or went away.
    private async Task<byte[]?> ReadRequestAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        using CancellationTokenSource read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        read.CancelAfter(_requestReadTimeout);
        try
        {
            return await HostProtocol.ReadFrameAsync(pipe, read.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The client sent no whole request in time: the connection is dropped.
            _log.WriteNote("the request was not read in time");
            return null;
        }
    }

    // Answers one request of a client once it is in flight.
    private async Task ServeRequestAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        HostRequest? request = null;
        bool answered = false;
        try
        {
            byte[]? payload = await ReadRequestAsync(pipe, cancellationToken).ConfigureAwait(false);
            if (payload is null)
            {
                return;
            }

            request = HostProtocol.DecodeRequest(payload);
            if (request is null)
            {
                // The request is not one the host understands: the host says so in one
                // line in the log and closes the connection without an answer.
                _log.WriteNote("invalid request");
                return;
            }

            await AnswerAsync(pipe, request, cancellationToken).ConfigureAwait(false);
            answered = true;
        }
        catch (IOException)
        {
            // The client went away.
        }
        catch (OperationCanceledException) when (request is null)
        {
            // The host stops before it had the request: nothing of it ran, and the client is
            // told that the host leaves.
            await LeavingAsync(pipe, readRequest: false).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // The host stops, and may have closed the pipe.
        }
        catch (Exception exception) when (
            exception is not IOException and not ObjectDisposedException and not OperationCanceledException)
        {
            // Something else went wrong: the host says so in one line and keeps serving.
            _log.WriteNote("the request failed: " + Kind(exception));
            if (!answered)
            {
                // The client gets an answer: it never waits for a reply that does not
                // come.
                await FailAsync(pipe, request).ConfigureAwait(false);
            }
        }
        finally
        {
            await EndServedAsync(pipe).ConfigureAwait(false);
        }
    }

    // Closes the connection of a request that was served, and stops the host when a stop was
    // asked for: a stop leaves the host whether or not its answer reached its client, as the
    // host takes no request after a stop and no later request would end it. The token of the
    // stop lives as long as any connection is served.
    private async Task EndServedAsync(NamedPipeServerStream pipe)
    {
        await pipe.DisposeAsync().ConfigureAwait(false);
        if (!_context.StopRequested)
        {
            return;
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
    }

    // Runs a decoded request and writes its answer back to the client. The request counts as
    // taken from here until it was answered, failed or dropped.
    private async Task AnswerAsync(NamedPipeServerStream pipe, HostRequest request, CancellationToken cancellationToken)
    {
        _context.TakeRequest();
        try
        {
            Answer answer = await DispatchAsync(request, cancellationToken).ConfigureAwait(false);
            // The answer of the host goes back to the client.
            await HostProtocol.WriteFrameAsync(pipe, Reply(answer), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _context.ReleaseRequest();
        }
    }

    // Runs the command of the request and writes it in the log.
    private async Task<Answer> DispatchAsync(HostRequest request, CancellationToken cancellationToken)
    {
        string command = request.Args.Length > 0 ? request.Args[0] : string.Empty;
        string[] args = request.Args.Length > 1 ? request.Args[1..] : [];
        _context.Touch();

        long start = _time.GetTimestamp();
        bool end = string.Equals(command, EndCommand.CommandName, StringComparison.Ordinal) && _commands.ContainsKey(command);
        HostSession? session = end ? _context.Known(request.Session) : _context.SessionFor(request.Session);
        if (session is null && end && HostSession.IsValidName(request.Session))
        {
            // The end of a session the host does not know: nothing to end, and none is made.
            string name = HostPaths.SafeName(request.Session);
            _log.Write(name, command, (int)ExitCode.Ok, (long)_time.GetElapsedTime(start).TotalMilliseconds);
            return EndCommand.Ended(name);
        }

        if (session is null)
        {
            return RefuseSession(request.Session, command, start);
        }

        Answer answer;
        if (!_commands.TryGetValue(command, out IHostCommand? implementation))
        {
            // A command the host does not know: the answer goes out at once.
            answer = Write(session, new Answer($"unknown command: {command}", ExitCode.Usage), command);
        }
        else
        {
            (answer, session) = await QueueAsync(request, session, implementation, command, args, cancellationToken)
                .ConfigureAwait(false);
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

    // Runs a known command in the queue of the host; the answer, and the session it ran in.
    private async Task<(Answer Answer, HostSession Session)> QueueAsync(
        HostRequest request,
        HostSession session,
        IHostCommand implementation,
        string command,
        string[] args,
        CancellationToken cancellationToken)
    {
        bool written = false;
        Answer answer = await _queue
            .RunAsync(
                command,
                async () =>
                {
                    // Nothing runs once the host stops: the client is told that it leaves.
                    if (Stopping())
                    {
                        return new Answer(HostProtocol.Leaving, ExitCode.Unavailable);
                    }

                    // A session the end command took out while this request waited for the
                    // queue is never used again: the request takes the session of its name
                    // anew, or is refused as one session too many.
                    if (session.Ended && implementation is EndCommand)
                    {
                        // A stale end: the session it held is gone, and a newer one of the same
                        // name is never taken by it.
                        written = true;
                        return Write(session, EndCommand.Ended(session.Name), command);
                    }

                    if (session.Ended)
                    {
                        HostSession? fresh = _context.SessionFor(request.Session);
                        if (fresh is null)
                        {
                            written = true;
                            return new Answer(_tooManySessions, ExitCode.Usage);
                        }

                        session = fresh;
                    }

                    // The address of the command is the one of this request: it is
                    // taken away before the command runs.
                    session.Address = null;
                    session.Locator = null;

                    Answer result = await RunAsync(implementation, session, args, cancellationToken).ConfigureAwait(false);
                    Answer line = Write(session, result, command);
                    Journal(implementation, session, command, args, line);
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

        return (answer, session);
    }

    // Whether the host stops, for a command that took its turn: a stop command that ran before it,
    // or a cancel of the stop of the host (a dispose) that has not reached the token of the queue
    // yet. The stop command gives the turn back before the host cancels the waits, and the token
    // of the queue follows the stop of the host only through its link.
    private bool Stopping() => _context.StopRequested || _shutdown.IsCancellationRequested;

    // The answer of a request whose session is refused: a session name that breaks the
    // rule, or one session more than the host holds. A fixed line, and no session is made.
    private Answer RefuseSession(string session, string command, long start)
    {
        Answer refused = HostSession.IsValidName(session)
            ? new Answer(_tooManySessions, ExitCode.Usage)
            : new Answer(BadSessionName, ExitCode.Usage);
        _log.Write(
            "-",
            _commands.ContainsKey(command) ? command : "?",
            (int)refused.Code,
            (long)_time.GetElapsedTime(start).TotalMilliseconds);
        return refused;
    }

    // The answer of the host goes through the writer of its session: the writer belongs
    // to that session alone, and it numbers the spills of that session.
    private static Answer Write(HostSession session, Answer answer, string command) =>
        session.Writer.Line(answer.Line, answer.Code, command);

    // The line of the command goes into the journal of the session: a command that does
    // not go into the journal is left alone, and a journal that cannot be written never
    // fails the command.
    private void Journal(
        IHostCommand command,
        HostSession session,
        string name,
        string[] args,
        Answer answer)
    {
        if (command is not IJournaledCommand)
        {
            return;
        }

        Write(session, name, args, answer);
    }

    // The line of the command in the journal of its session.
    private void Write(HostSession session, string name, string[] args, Answer answer)
    {
        bool written = _journal.Write(
            session.Name,
            name,
            args,
            session.Address,
            session.Locator,
            answer.Line,
            (int)answer.Code,
            session.Mark);
        if (written)
        {
            return;
        }

        _log.WriteNote("the journal could not be written");
    }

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

    // The bytes of the reply of the host to an answer: the line and the exit code.
    private static byte[] Reply(Answer answer) =>
        HostProtocol.EncodeReply(new HostReply(answer.Line, (int)answer.Code));

    // Tells a client that the host leaves, within a short time, and closes the connection.
    // The request, when it was not read yet, is read first and dropped: the client then reads
    // the answer instead of a connection broken under its request. A client that sends
    // nothing in time, or goes away, gets nothing. The way out of the channel tells the clients
    // that connect while the host leaves the same, on the pool, and runs nothing of theirs.
    public static async Task LeavingAsync(NamedPipeServerStream pipe, bool readRequest)
    {
        using CancellationTokenSource bound = new(_leavingTimeout);
        try
        {
            if (readRequest)
            {
                _ = await HostProtocol.ReadFrameAsync(pipe, bound.Token).ConfigureAwait(false);
            }

            Answer leaving = new(HostProtocol.Leaving, ExitCode.Unavailable);
            await HostProtocol.WriteFrameAsync(pipe, Reply(leaving), bound.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The client went away or sent nothing in time, or the way out of the host closed
            // the connection.
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The answer of a request that failed in the last resort: the client gets a line and
    // never waits for a reply that does not come.
    private async Task FailAsync(NamedPipeServerStream pipe, HostRequest? request)
    {
        Answer answer = new("command failed: " + NameOf(request), ExitCode.Unavailable);
        try
        {
            // The answer of the host goes back to the client.
            await HostProtocol.WriteFrameAsync(pipe, Reply(answer), CancellationToken.None).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The client went away.
        }
        catch (ObjectDisposedException)
        {
            // The pipe is closed.
        }
    }

    // The name of the command of a request: the name of the command the host knows, or
    // a cut-down word when the host does not know it. A client cannot put a line of its
    // own into an answer that way.
    private string NameOf(HostRequest? request)
    {
        string[]? args = request?.Args;
        string name = args is { Length: > 0 } ? args[0] : string.Empty;
        if (_commands.TryGetValue(name, out IHostCommand? implementation))
        {
            return implementation.Name;
        }

        return name.Length is 0 ? "?" : LogName(name);
    }

    // Runs the command of the host: a command that fails does not take the host with it.
    private async Task<Answer> RunAsync(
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
            // The text of the failure never reaches an answer: the client gets the name
            // of the command, and the log of the host gets the kind of the failure.
            _log.WriteNote("the command " + command.Name + " failed: " + Kind(exception));
            return new Answer("command failed: " + command.Name, ExitCode.Unavailable);
        }
    }

    // The kind of a failure: the name of its type and never its text. The text of a
    // failure may hold a path of the disk or a text of a page.
    private static string Kind(Exception exception) => exception.GetType().ToString();

    // The failures a command may have: the disk, the time, the browser in the wrong state.
    private static bool IsFailure(Exception exception)
    {
        return exception is IOException
            or TimeoutException
            or InvalidOperationException
            or UnauthorizedAccessException
            or PlaywrightException;
    }
}
