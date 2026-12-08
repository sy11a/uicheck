using System.CommandLine;
using System.Globalization;
using System.Runtime.InteropServices;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using static Uicheck.Cli.Program;

namespace Uicheck.Cli;

/// <summary>
/// The host of a site in the foreground of the console process: it takes the signals
/// of the terminal on its own, and it says how it stands on the console, or in the
/// log of the host that a client started.
/// </summary>
internal static class ConsoleHost
{
    // The host command: the host runs in the foreground of this process.
    private static async Task<int> RunAsync(HostPaths paths, HostOptions options, bool detached)
    {
        using CancellationTokenSource shutdown = new();

        // A host that a client started has a session of its own: the signals of the
        // terminal belong to the client, and the host outlives it.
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
    internal sealed class HostCommand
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
        internal int Run(ParseResult parseResult, SiteProfile? profile)
        {
            string siteName = parseResult.GetValue(_site) ?? DefaultSite;
            string? stateDirectory = StateDirectory(siteName);
            if (stateDirectory is null)
            {
                Console.Out.WriteLine(NoHomeDirectory);
                return (int)ExitCode.Usage;
            }

            HostPaths paths = new(stateDirectory, siteName);
            HostOptions options = new()
            {
                BusyWait = TimeSpan.FromMilliseconds(parseResult.GetValue(_busyMilliseconds)),
                IdleTimeout = IdleTimeout(parseResult, profile),
                // The core does not ask the process about itself: the layer that owns the
                // process tells the host whether it runs as root.
                IsPrivileged = Environment.IsPrivilegedProcess,
                // The core does not ask the process about itself: the layer that owns the
                // process proves that the state directory belongs to the user.
                StateDirectoryOwner = StateDirectoryOwner.Instance,
                // The commands of the browser need the profile of the site: the host
                // does not read the file of the sites itself.
                Profile = profile,
                // The browser of the host and the commands of it come from the core:
                // the host does not look for them.
                BrowserFactory = profile => Uicheck.Core.Browser.BrowserFactory.Create(
                    profile, Environment.GetEnvironmentVariables()),
                // The layer of the site: the compiled layer whose name the profile holds.
                // A site without a layer gets the core alone.
                SiteLayer = LayerFor(profile),
            };

            return RunHost(paths, options, parseResult.GetValue(_detached));
        }

        // The idle timeout of the host: the profile of the site holds it, and the command
        // line holds it too. The command line wins when it was given.
        private TimeSpan IdleTimeout(ParseResult parseResult, SiteProfile? profile)
        {
            if (profile?.IdleMinutes is { } minutes && !IdleSecondsGiven(parseResult))
            {
                return TimeSpan.FromMinutes(minutes);
            }

            return TimeSpan.FromSeconds(parseResult.GetValue(_idleSeconds));
        }

        // Tells whether the command line gave the idle timeout itself.
        private bool IdleSecondsGiven(ParseResult parseResult) =>
            parseResult.GetResult(_idleSeconds) is { Implicit: false };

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
                        code = await RunAsync(paths, options, detached).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        // The host fails, whatever the failure: the host already freed
                        // its socket, its process number and its lock on the way out,
                        // and it says one fixed line and leaves with one fixed code.
                        Say(paths, HostFailed, detached);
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
}
