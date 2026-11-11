using System.CommandLine;
using System.CommandLine.Help;
using System.Globalization;
using System.Runtime.InteropServices;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

[assembly: CLSCompliant(true)]

namespace Uicheck.Cli;

// The entry point of the console.
internal static partial class Program
{
    // The environment variable that holds the state directory of the tool.
    internal const string StateDirectoryVariable = "UICHECK_STATE_DIR";

    // The session used when the command line names none.
    internal const string DefaultSession = "default";

    // The site used when the command line names none.
    internal const string DefaultSite = "default";

    // The layers compiled into the executable; the site profile picks one (decision 0002 B3).
    internal static readonly ISiteLayer[] Layers = [new AcuuiLayer()];

    private static int Main(string[] args) => Run(args);

    // The body of the entry point; a test calls it without starting the process.
    internal static int Run(string[] args)
    {
        RootCommand rootCommand = BuildRootCommand(out HostCommand host);
        ParseResult parseResult = rootCommand.Parse(args);
        if (parseResult.Errors.Count > 0)
        {
            // A wrong command line is a usage error, and it says so on one line (decision 0002 B2).
            Console.Error.WriteLine(parseResult.Errors[0].Message);
            return (int)ExitCode.Usage;
        }

        // The help of a command: the pipeline of the command line prints it and leaves.
        if (parseResult.Action is HelpAction)
        {
            return parseResult.Invoke();
        }

        // The host runs outside the pipeline of the command line: the pipeline takes the
        // signals of the terminal itself and ends the process two seconds after them, and
        // a host that a client started must survive the Ctrl+C of the terminal. The host
        // takes the signals on its own.
        if (host.Matches(parseResult))
        {
            return host.Run(parseResult);
        }

        return parseResult.Invoke();
    }

    // The state directory of a site: the environment variable when it is set, the local
    // application data of the user otherwise (decision 0002 B4).
    internal static string StateDirectory(string site)
    {
        string? configured = Environment.GetEnvironmentVariable(StateDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
        {
            local = Environment.CurrentDirectory;
        }

        return Path.Combine(local, "uicheck", HostPaths.SafeName(site));
    }

    // The out directory of a session: the spills of that session.
    internal static string OutputDirectory(string site, string session) =>
        Path.Combine(StateDirectory(site), "out", HostPaths.SafeName(session));

    // The root command with its subcommands and its global options.
    private static RootCommand BuildRootCommand(out HostCommand host)
    {
        RootCommand rootCommand = new("Question-shaped UI checks for an agent");

        Option<string> session = new("--session")
        {
            Description = "The session: the isolated context of the host (decision 0002 B14).",
            DefaultValueFactory = _ => DefaultSession,
            Recursive = true,
        };
        Option<string> site = new("--site")
        {
            Description = "The site: the profile the host of the commands belongs to (decision 0002 B4).",
            DefaultValueFactory = _ => DefaultSite,
            Recursive = true,
        };
        rootCommand.Add(session);
        rootCommand.Add(site);

        AddMore(rootCommand, site, session);
        AddHostCommands(rootCommand, site, session);
        host = AddHost(rootCommand, site);

        return rootCommand;
    }

    // The more command: the lines of a spilled answer.
    private static void AddMore(RootCommand rootCommand, Option<string> site, Option<string> session)
    {
        Argument<int> sequence = new("seq") { Description = "The number of the spilled answer." };
        Option<int> from = new("--from")
        {
            Description = "The first line of the spilled answer to read.",
            DefaultValueFactory = _ => 0,
            Recursive = true,
        };

        Command more = new("more") { Description = "Reads back a spilled answer (decision 0002 B2)." };
        more.Add(sequence);
        more.Add(from);
        more.SetAction(result => RunMore(result, site, session, sequence, from));
        rootCommand.Add(more);
    }

    // The commands of the host: they talk to the pipe of the site.
    private static void AddHostCommands(RootCommand rootCommand, Option<string> site, Option<string> session)
    {
        AddHostCommand(
            rootCommand,
            site,
            session,
            "ping",
            "Asks the host of the site whether it runs.",
            startIfMissing: true);
        AddHostCommand(
            rootCommand,
            site,
            session,
            "stop",
            "Stops the host of the site.",
            startIfMissing: false);
    }

    // One command of the host: it starts the host when there is none, or it leaves it be.
    private static void AddHostCommand(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        string name,
        string description,
        bool startIfMissing)
    {
        Command command = new(name) { Description = description };
        command.SetAction(async (result, cancellationToken) =>
            await RunHostCommandAsync(result, site, session, name, startIfMissing, cancellationToken)
                .ConfigureAwait(false));
        rootCommand.Add(command);
    }

    // The host command: the host runs in the foreground of this process. The command has
    // no action of its own: the host runs outside the pipeline of the command line, and
    // the host command keeps the options it takes.
    private static HostCommand AddHost(RootCommand rootCommand, Option<string> site)
    {
        Command host = new("host")
        {
            Description = "Runs the host of the site in the foreground.",
            Hidden = true,
        };
        Option<int> busyMilliseconds = new("--busy-ms")
        {
            Description = "The time a command may wait for the queue of the host.",
            DefaultValueFactory = _ => 5000,
        };
        Option<int> idleSeconds = new("--idle-seconds")
        {
            Description = "The time the host stays up without a request.",
            DefaultValueFactory = _ => 1800,
        };
        Option<bool> detached = new("--detached")
        {
            Description = "A client started the host: it outlives the client and ignores Ctrl+C.",
            DefaultValueFactory = _ => false,
        };
        host.Add(busyMilliseconds);
        host.Add(idleSeconds);
        host.Add(detached);
        rootCommand.Add(host);

        return new HostCommand(host, site, busyMilliseconds, idleSeconds, detached);
    }

    // The more command: the lines of a spilled answer, one line of output.
    private static int RunMore(
        ParseResult result,
        Option<string> site,
        Option<string> session,
        Argument<int> sequence,
        Option<int> from)
    {
        string siteName = result.GetValue(site) ?? DefaultSite;
        string sessionName = result.GetValue(session) ?? DefaultSession;
        Answer answer = More.Read(OutputDirectory(siteName, sessionName), result.GetValue(sequence), result.GetValue(from));
        Console.Out.WriteLine(answer.Line);
        return (int)answer.Code;
    }

    // A command of the host: it talks to the pipe of the site.
    private static async Task<int> RunHostCommandAsync(
        ParseResult result,
        Option<string> site,
        Option<string> session,
        string command,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        string siteName = result.GetValue(site) ?? DefaultSite;
        string sessionName = result.GetValue(session) ?? DefaultSession;
        HostClient client = new(new HostPaths(StateDirectory(siteName), siteName), sessionName);
        HostReply? reply = await client
            .SendAsync(command, [], startIfMissing, cancellationToken)
            .ConfigureAwait(false);
        if (reply is null)
        {
            await Console.Out.WriteLineAsync("no host").ConfigureAwait(false);
            return (int)ExitCode.Ok;
        }

        await Console.Out.WriteLineAsync(reply.Line).ConfigureAwait(false);
        return reply.Code;
    }

    // The host command: the host runs in the foreground of this process.
    private static async Task<int> RunHostAsync(HostPaths paths, HostOptions options, bool detached)
    {
        using CancellationTokenSource shutdown = new();

        // A host that a client started has a session of its own: the signals of the
        // terminal belong to the client, and the host outlives it (decision 0002 B1).
        bool ownSession = detached && TryOwnSession();

        // Ctrl+C stops the host the same way the stop command does. A host that a client
        // started is warm: the Ctrl+C of the terminal belongs to the client, so the host
        // swallows it and waits for the stop command.
        Console.CancelKeyPress += (_, eventArgs) => OnCancelKey(eventArgs, shutdown, detached);

        return await ServeWithSignalsAsync(paths, options, detached, ownSession, shutdown).ConfigureAwait(false);
    }

    // The host serves with the signals of the terminal taken: the registration keeps the
    // default action of the signal away and lets the host decide.
    private static async Task<int> ServeWithSignalsAsync(
        HostPaths paths,
        HostOptions options,
        bool detached,
        bool ownSession,
        CancellationTokenSource shutdown)
    {
        PosixSignalRegistration? interrupt = null;
        PosixSignalRegistration? termination = null;
        PosixSignalRegistration? hangup = null;
        PosixSignalRegistration? quit = null;
        PosixSignalRegistration? stop = null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                // The signals of the terminal reach the host even when a client started
                // it: the host shares the group of the client. The registration keeps the
                // default action of the signal away and lets the host decide.
                interrupt = PosixSignalRegistration.Create(
                    PosixSignal.SIGINT, context => OnSignal(context, shutdown, detached));
                termination = PosixSignalRegistration.Create(
                    PosixSignal.SIGTERM, context => OnSignal(context, shutdown, detached: false));
                hangup = PosixSignalRegistration.Create(
                    PosixSignal.SIGHUP, context => OnSignal(context, shutdown, detached));

                if (detached)
                {
                    // Ctrl+\ (SIGQUIT) would kill the host with a core dump: the host that
                    // a client started swallows it.
                    quit = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, context => context.Cancel = true);

                    // Ctrl+Z (SIGTSTP) would freeze the host while it holds the lock: the
                    // host that a client started swallows it too.
                    stop = PosixSignalRegistration.Create(PosixSignal.SIGTSTP, context => context.Cancel = true);
                }
            }

            if (detached && !ownSession)
            {
                // The host could not get a session of its own: it stays in the session of
                // the terminal, and the registrations of the signals are what keeps the
                // signals away.
                NoteToLog(paths, "the host stays in the session of the terminal");
            }

            return await ServeHostAsync(paths, options, detached, shutdown.Token).ConfigureAwait(false);
        }
        finally
        {
            interrupt?.Dispose();
            termination?.Dispose();
            hangup?.Dispose();
            quit?.Dispose();
            stop?.Dispose();
        }
    }

    // The host takes a signal of the terminal: the default action of the signal goes
    // away, and the host decides what the signal means. A host that a client started
    // swallows the signals of the terminal, except SIGTERM: the stop of the host is a
    // question of the host itself.
    private static void OnSignal(PosixSignalContext context, CancellationTokenSource shutdown, bool detached)
    {
        context.Cancel = true;
        if (detached)
        {
            return;
        }

        _ = shutdown.CancelAsync();
    }

    // Ctrl+C in the console of the host: the host in the foreground leaves with it, and
    // the host that a client started swallows it.
    private static void OnCancelKey(ConsoleCancelEventArgs eventArgs, CancellationTokenSource shutdown, bool detached)
    {
        eventArgs.Cancel = true;
        if (detached)
        {
            return;
        }

        _ = shutdown.CancelAsync();
    }

    // Gives the host a session of its own, so that the signals of the terminal never
    // reach it. False when the call failed: the registrations of the signals take its
    // place then.
    private static bool TryOwnSession()
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            return NativeMethods.Setsid() >= 0;
        }
        catch (DllNotFoundException)
        {
            // The C library is not there: the registrations of the signals take its place.
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            // The C library has no setsid: the registrations of the signals take its place.
            return false;
        }
    }

    // The host serves the clients of the site until it is told to stop or until it stays
    // idle too long.
    private static async Task<int> ServeHostAsync(
        HostPaths paths,
        HostOptions options,
        bool detached,
        CancellationToken cancellationToken)
    {
        using HostServer server = new(paths, options, Environment.ProcessId);
        HostOutcome outcome = await server.RunAsync(cancellationToken).ConfigureAwait(false);
        if (outcome.Message.Length > 0)
        {
            Say(paths, outcome.Message, detached);
        }

        return outcome.Code;
    }

    // The line the host says when it leaves: the console when the host runs in the
    // foreground, the log of the host when a client started it.
    private static void Say(HostPaths paths, string message, bool detached)
    {
        if (!detached)
        {
            SayToConsole(message);
            return;
        }

        SayToLog(paths, message);
    }

    // The line on the console of the foreground host.
    private static void SayToConsole(string message)
    {
        try
        {
            Console.Error.WriteLine(message);
        }
        catch (IOException)
        {
            // The console is gone: the host still leaves.
        }
    }

    // The line in the log of the host that a client started: the console of that host
    // belongs to the client, and the client may be gone.
    private static void SayToLog(HostPaths paths, string message) =>
        WriteToLog(paths, "host left", message);

    // The line in the log of the host that a client started: it says how the host stands
    // in the session of the terminal.
    private static void NoteToLog(HostPaths paths, string message) =>
        WriteToLog(paths, "host note", message);

    // The line in the log of the host that a client started.
    private static void WriteToLog(HostPaths paths, string tag, string message)
    {
        try
        {
            File.AppendAllText(
                paths.LogPath,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {tag}: {message}")
                    + Environment.NewLine);
        }
        catch (IOException)
        {
            // The log is a convenience: the host still leaves.
        }
        catch (UnauthorizedAccessException)
        {
            // The log is a convenience: the host still leaves.
        }
    }

    // The host command of the root command: the command that runs the host of a site. It
    // keeps the options it takes, because the host runs outside the pipeline of the
    // command line and reads them there.
    private sealed class HostCommand
    {
        private readonly Command _command;
        private readonly Option<string> _site;
        private readonly Option<int> _busyMilliseconds;
        private readonly Option<int> _idleSeconds;
        private readonly Option<bool> _detached;

        // Starts the host command with the options it takes.
        internal HostCommand(
            Command command,
            Option<string> site,
            Option<int> busyMilliseconds,
            Option<int> idleSeconds,
            Option<bool> detached)
        {
            _command = command;
            _site = site;
            _busyMilliseconds = busyMilliseconds;
            _idleSeconds = idleSeconds;
            _detached = detached;
        }

        // Tells whether the command line asked for the host.
        internal bool Matches(ParseResult parseResult) =>
            parseResult.CommandResult?.Command == _command;

        // Runs the host of the site in the foreground of this process and waits for it.
        internal int Run(ParseResult parseResult)
        {
            string siteName = parseResult.GetValue(_site) ?? DefaultSite;
            HostPaths paths = new(StateDirectory(siteName), siteName);
            HostOptions options = new()
            {
                BusyWait = TimeSpan.FromMilliseconds(parseResult.GetValue(_busyMilliseconds)),
                IdleTimeout = TimeSpan.FromSeconds(parseResult.GetValue(_idleSeconds)),
                // The core does not ask the process about itself: the layer that owns the
                // process tells the host whether it runs as root (decision 0002 B4).
                IsPrivileged = Environment.IsPrivilegedProcess,
                // The core does not ask the process about itself: the layer that owns the
                // process proves that the state directory belongs to the user.
                StateDirectoryOwner = StateDirectoryOwner.Instance,
            };

            return RunHost(paths, options, parseResult.GetValue(_detached));
        }

        // Runs the host and waits for it: the host owns the process until it leaves, and
        // the process of the host cannot wait inside the pipeline of the command line.
        private static int RunHost(HostPaths paths, HostOptions options, bool detached)
        {
            using ManualResetEventSlim finished = new();
            int code = 0;
            _ = Task.Run(
                async () =>
                {
                    try
                    {
                        code = await RunHostAsync(paths, options, detached).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (
                        exception is IOException or UnauthorizedAccessException)
                    {
                        // The host fails: it says so on one line and leaves.
                        Say(paths, exception.Message, detached);
                        code = (int)ExitCode.Unavailable;
                    }
                    finally
                    {
                        finished.Set();
                    }
                },
                CancellationToken.None);

            finished.Wait(CancellationToken.None);
            return code;
        }
    }

    // The call that gives a host a session of its own (decision 0002 B1): the host that a
    // client started then has no terminal, and no signal of the terminal reaches it.
    // The calls of the proof of the owner of the state directory live here too (B4).
    internal static partial class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "setsid")]
        internal static partial int Setsid();

        // The user that runs now: the effective user of the process.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = true)]
        internal static partial uint Geteuid();

        // The ownership of a path, without following a link: the call succeeds only for the
        // owner of the path, and the group is left as it is.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "lchown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int Lchown(string path, uint uid, uint gid);
    }
}
