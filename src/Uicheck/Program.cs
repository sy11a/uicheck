using System.CommandLine;
using System.CommandLine.Help;
using System.Globalization;
using System.Runtime.InteropServices;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

[assembly: CLSCompliant(true)]

namespace Uicheck.Cli;

// The entry point of the console.
internal static partial class Program
{
    // The environment variable that holds the state directory of the tool.
    internal const string StateDirectoryVariable = SitePaths.StateDirectoryVariable;

    // The line that says the user has no home directory: the tool never takes the
    // current directory for a home.
    internal const string NoHomeDirectory = SitePaths.NoHomeDirectory;

    // The session used when the command line names none.
    internal const string DefaultSession = "default";

    // The site used when the command line names none.
    internal const string DefaultSite = "default";

    // The line of a session name that breaks the rule of a session name.
    internal const string BadSessionName = "bad session name";

    // The line the host leaves with when something it did not expect ends it: the text
    // of the failure never reaches the console or the log.
    internal const string HostFailed = "host failed";

    // The layers compiled into the executable; the site profile picks one. The layer takes the
    // environment of the process, as the process owner gives it to the core, so that the layer
    // reads the config directory of the user too.
    internal static readonly ISiteLayer[] Layers = [new AcuuiLayer(UserEnvironment.Instance, TimeProvider.System)];

    private static int Main(string[] args) => Run(args);

    // The body of the entry point; a test calls it without starting the process.
    internal static int Run(string[] args)
    {
        RootCommand rootCommand = BuildRootCommand(
            out HostCommand host,
            out RunCommand run,
            out StepCommands steps,
            out Option<string> site,
            out Option<string> session);
        ParseResult parseResult = StepCommands.Parse(rootCommand, args);
        if (parseResult.Errors.Count > 0)
        {
            // A wrong command line is a usage error, and it says so on one line.
            Console.Error.WriteLine(parseResult.Errors[0].Message);
            return (int)ExitCode.Usage;
        }

        // The help of a command: the pipeline of the command line prints it and leaves.
        if (parseResult.Action is HelpAction)
        {
            return parseResult.Invoke();
        }

        string siteName = parseResult.GetValue(site) ?? DefaultSite;
        if (NameRefusal(siteName, parseResult.GetValue(session)) is { } badName)
        {
            Console.Error.WriteLine(badName);
            return (int)ExitCode.Usage;
        }

        // The file of the sites of the user: the commands that need only the state
        // directory of a site work without it, and a file that is there but does not load
        // answers its line of error.
        SiteProfilesResult profiles = SiteConfig.Load();
        if (profiles.Error is { } error)
        {
            Console.Out.WriteLine(error);
            return (int)ExitCode.Usage;
        }

        // The profile of the site: the host reads the timeout of the site out of it, and
        // the layer of the site must be one of the compiled layers.
        SiteProfile? profile = profiles.Profiles is { } sites ? sites.Find(siteName) : null;
        if (profile is not null && !SiteConfig.LayerIsCompiled(profile.Layer))
        {
            Console.Out.WriteLine("unknown layer: " + profile.Layer);
            return (int)ExitCode.Usage;
        }

        return Dispatch(parseResult, profile, host, run, steps);
    }

    // The command the command line asked for, with the profile of its site.
    private static int Dispatch(
        ParseResult parseResult, SiteProfile? profile, HostCommand host, RunCommand run, StepCommands steps)
    {
        // The host runs outside the pipeline of the command line: the pipeline takes the
        // signals of the terminal itself and ends the process two seconds after them, and
        // a host that a client started must survive the Ctrl+C of the terminal. The host
        // takes the signals on its own.
        if (host.Matches(parseResult))
        {
            return host.Run(parseResult, profile);
        }

        // A run runs outside the pipeline too: a signal waits for its cleanup (RunCommand).
        if (run.Matches(parseResult))
        {
            return run.Run(parseResult, profile);
        }

        // A plan run runs outside the pipeline too: a signal interrupts it, and the process
        // waits for its result file.
        if (steps.MatchesPlanRun(parseResult))
        {
            return steps.RunPlan(parseResult);
        }

        // A check run likewise: a signal interrupts its attempt, and the process waits for its
        // verdict file.
        if (steps.MatchesCheckRun(parseResult))
        {
            return steps.RunCheck(parseResult);
        }

        return parseResult.Invoke();
    }

    // The state directory of a site: the core resolves it, so that the
    // parked tests find the same one. Null when the user has no home directory.
    internal static string? StateDirectory(string site) =>
        SitePaths.StateDirectory(UserEnvironment.Instance, site);

    // The root of the state of the sites. Null when the user has no home directory.
    internal static string? StateRoot() => SitePaths.StateRoot(UserEnvironment.Instance);

    // The root of a directory of the user. Null when the user has no home directory.
    internal static string? UserRoot(string xdgVariable, params string[] homeParts) =>
        SitePaths.UserRoot(UserEnvironment.Instance, xdgVariable, homeParts);

    // The line of a name the command line may not give; null when both names may be given.
    // The name of the site is the name of a directory of the state: a name that is not one
    // is a wrong command line. The session of the stale check of a run is the run's alone:
    // no command drives its page between the open and the cache of the check (RunStaleCheck).
    private static string? NameRefusal(string siteName, string? sessionName)
    {
        if (!SiteName.IsValid(siteName))
        {
            return BadSiteName(siteName);
        }

        return string.Equals(sessionName, RunStaleCheck.Session, StringComparison.OrdinalIgnoreCase)
            ? BadSessionName
            : null;
    }

    // The line of a bad site name: the name only when it is a plain name, so that no
    // control character of the command line reaches the console.
    internal static string BadSiteName(string name) =>
        SiteName.IsPlain(name) ? "bad site name: " + name : "bad site name";

    // The layer of a profile: the compiled layer whose name the profile holds. Null when
    // the profile has no layer, or when it names a layer that is not compiled.
    internal static ISiteLayer? LayerFor(SiteProfile? profile)
    {
        string? name = profile?.Layer;
        if (name is null)
        {
            return null;
        }

        foreach (ISiteLayer layer in Layers)
        {
            if (string.Equals(layer.Name, name, StringComparison.Ordinal))
            {
                return layer;
            }
        }

        return null;
    }

    // The root command with its subcommands and its global options.
    private static RootCommand BuildRootCommand(
        out HostCommand host,
        out RunCommand run,
        out StepCommands steps,
        out Option<string> site,
        out Option<string> sessionOption)
    {
        RootCommand rootCommand = [with("Question-shaped UI checks for an agent")];

        Option<string> session = new("--session")
        {
            Description = "The session: the isolated context of the host.",
            DefaultValueFactory = _ => DefaultSession,
            Recursive = true,
        };
        Option<string> siteOption = new("--site")
        {
            Description = "The site: the profile the host of the commands belongs to.",
            DefaultValueFactory = _ => DefaultSite,
            Recursive = true,
        };
        rootCommand.Add(session);
        rootCommand.Add(siteOption);

        AddMore(rootCommand, siteOption, session);
        ParkCommand.Add(rootCommand, siteOption);
        run = RunCommand.Add(rootCommand, siteOption);
        DiffShotCommand.Add(rootCommand);
        LoginCommand.Add(rootCommand);
        SkillCommand.Add(rootCommand, siteOption);
        InstallBrowsersCommand.Add(rootCommand);
        IReadOnlyDictionary<string, Func<ParseResult, string[]>> browser =
            AddHostCommands(rootCommand, siteOption, session);
        steps = StepCommands.Add(rootCommand, siteOption, session, browser);
        host = AddHost(rootCommand, siteOption);

        site = siteOption;
        sessionOption = session;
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

        Command more = new("more") { Description = "Reads back a spilled answer." };
        more.Add(sequence);
        more.Add(from);
        more.SetAction(result => RunMore(result, site, session, sequence, from));
        rootCommand.Add(more);
    }

    // The commands of the host: they talk to the pipe of the site. Returns the commands of
    // the browser, each with the words it forwards to the host.
    private static IReadOnlyDictionary<string, Func<ParseResult, string[]>> AddHostCommands(
        RootCommand rootCommand, Option<string> site, Option<string> session)
    {
        _ = AddHostCommand(
            rootCommand,
            site,
            session,
            "ping",
            "Asks the host of the site whether it runs.",
            startIfMissing: true);
        _ = AddHostCommand(
            rootCommand,
            site,
            session,
            "stop",
            "Stops the host of the site.",
            startIfMissing: false);
        return AddBrowserCommands(rootCommand, site, session);
    }

    // The commands of the browser: they start the host when there is none, and they
    // forward their arguments to it. Returns them by name, each with the words it forwards.
    private static Dictionary<string, Func<ParseResult, string[]>> AddBrowserCommands(
        RootCommand rootCommand, Option<string> site, Option<string> session)
    {
        (string Name, string Description, bool WithArgs, bool WithDepth)[] commands =
        [
            ("open", "Opens a page of the site.", true, false),
            ("get", "Reads the value of an element of the page.", true, false),
            ("set", "Writes the value of an element of the page.", true, false),
            ("act", "Acts on an element of the page.", true, false),
            ("press", "Presses a key or a chord on an element of the page, or on the focused one.", true, false),
            ("tab", "Switches to a tab, opens a target in a new tab, or closes a tab.", true, false),
            ("tabs", "Lists the tabs of the session and names the current one.", false, false),
            ("frame", "Makes a frame of the page the current one: top, #<id> or a frame name.", true, false),
            ("frames", "Lists the frames of the page of the current tab.", false, false),
            (
                "dialog",
                """
                Arms the answer of the next native dialog: `dialog accept [<text>]` or `dialog dismiss`; `dialog` alone tells the arm; `dialog disarm` takes it away (answers `dialog not armed`).
                dialog answer: `dialog armed accept[ "<text>"]`, `dialog armed dismiss`, `dialog not armed`; re-arming adds ` (replaced <old>)`.
                dialog unarmed: dismissed at once and the next answer ends `; dialog <type> t<n> p"<message>" dismissed`; every dialog ends `; dialog <type> t<n> p"<message>" accepted|dismissed[ armed]` (3 shown, then `; dialogs +<n> more`).
                plan steps that meet an unarmed dialog fail (`dialog`, check unverified); a restart disarms.
                """,
                true,
                false),
            ("mark", "Marks the session and takes its tables away.", false, false),
            ("find", "Finds the elements of the page.", true, false),
            ("tree", "Shows the tree of a region of the page.", true, true),
            ("net", "Shows the requests of the page since the mark.", true, false),
            ("errors", "Shows the errors of the page since the mark.", false, false),
            ("cache", "Tells whether the build of the page is stale; clear clears the cache of the browser.", true, false),
            ("shot", "Takes the picture of an element of the page.", true, false),
            ("map", "Maps the views and fields of a screen of the site.", true, false),
        ];

        Dictionary<string, Func<ParseResult, string[]>> forwards = [with(StringComparer.Ordinal)];
        foreach ((string name, string description, bool withArgs, bool withDepth) in commands)
        {
            forwards[name] = AddHostCommand(
                rootCommand,
                site,
                session,
                name,
                description,
                startIfMissing: true,
                withArgs,
                withDepth,
                allTabs: name is "net");
        }

        return forwards;
    }

    // One command of the host: it starts the host when there is none, or it leaves it be.
    // Returns the words the command forwards to the host out of its parse.
    private static Func<ParseResult, string[]> AddHostCommand(
        RootCommand rootCommand,
        Option<string> site,
        Option<string> session,
        string name,
        string description,
        bool startIfMissing,
        bool withArgs = false,
        bool withDepth = false,
        bool allTabs = false)
    {
        Command command = new(name) { Description = description };
        Argument<string[]>? args = null;
        Option<int>? depth = null;
        Option<bool>? across = null;
        if (withArgs)
        {
            args = new Argument<string[]>("args")
            {
                Description = "The arguments of the command.",
                Arity = ArgumentArity.ZeroOrMore,
            };
            command.Add(args);
        }

        if (withDepth)
        {
            depth = new Option<int>("--depth") { Description = "The depth of the tree." };
            command.Add(depth);
        }

        if (allTabs)
        {
            across = new Option<bool>(Uicheck.Core.Browser.NetCommand.AllTabs) { Description = "Reads the requests of every open tab." };
            command.Add(across);
        }

        command.SetAction(async (result, cancellationToken) =>
            await RunHostCommandAsync(
                result, site, session, name, startIfMissing, Forwarded(result, args, depth, across), cancellationToken)
                .ConfigureAwait(false));
        rootCommand.Add(command);
        return result => Forwarded(result, args, depth, across);
    }

    // The words a command of the host forwards to the host: its arguments, the depth of the
    // tree when the command line gave one, and the option of the net that reads every tab.
    private static string[] Forwarded(
        ParseResult result, Argument<string[]>? args, Option<int>? depth, Option<bool>? across)
    {
        string[] forwarded = args is null ? [] : result.GetValue(args) ?? [];
        if (depth is not null && result.GetResult(depth) is { Implicit: false })
        {
            forwarded = [.. forwarded, "--depth", result.GetValue(depth).ToString(CultureInfo.InvariantCulture)];
        }

        if (across is not null && result.GetValue(across))
        {
            // The option goes first: the host reads it there only.
            forwarded = [Uicheck.Core.Browser.NetCommand.AllTabs, .. forwarded];
        }

        return forwarded;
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
        if (!HostSession.IsValidName(sessionName))
        {
            Console.Out.WriteLine(BadSessionName);
            return (int)ExitCode.Usage;
        }

        string? stateDirectory = StateDirectory(siteName);
        if (stateDirectory is null)
        {
            Console.Out.WriteLine(NoHomeDirectory);
            return (int)ExitCode.Usage;
        }

        HostPaths paths = new(stateDirectory, siteName);

        // The guard runs first: the spills of a session live in the state directory of the
        // site, and that directory belongs to the user alone.
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            Console.Out.WriteLine(check.Message);
            return (int)check.Code;
        }

        Answer answer = More.Read(
            paths.OutputDirectory(sessionName),
            result.GetValue(sequence),
            result.GetValue(from));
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
        string[] args,
        CancellationToken cancellationToken)
    {
        HostClient? client = await ClientAsync(result, site, session).ConfigureAwait(false);
        return client is null
            ? (int)ExitCode.Usage
            : await SendAsync(client, command, args, startIfMissing, cancellationToken).ConfigureAwait(false);
    }

    // The client of the host of the site and the session of the command line. Null when
    // the command line names a session that may not be, or the user has no home
    // directory: the line of it is on the console then.
    internal static async Task<HostClient?> ClientAsync(
        ParseResult result, Option<string> site, Option<string> session)
    {
        string siteName = result.GetValue(site) ?? DefaultSite;
        string sessionName = result.GetValue(session) ?? DefaultSession;
        if (!HostSession.IsValidName(sessionName))
        {
            // The name of a session is the name of a directory of the state: a fixed
            // line, and the name itself never reaches the console.
            await Console.Out.WriteLineAsync(BadSessionName).ConfigureAwait(false);
            return null;
        }

        string? stateDirectory = StateDirectory(siteName);
        if (stateDirectory is null)
        {
            await Console.Out.WriteLineAsync(NoHomeDirectory).ConfigureAwait(false);
            return null;
        }

        return new HostClient(new HostPaths(stateDirectory, siteName), sessionName);
    }

    // One command to the host, and its answer line on the console.
    internal static async Task<int> SendAsync(
        HostClient client,
        string command,
        string[] args,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        HostReply reply = await SendOrNoHostAsync(client, command, args, startIfMissing, cancellationToken)
            .ConfigureAwait(false);
        await Console.Out.WriteLineAsync(reply.Line).ConfigureAwait(false);
        return reply.Code;
    }

    // One command to the host, with its answer captured instead of printed (the plan run).
    // No host, when none was asked for, answers "no host" with exit 0. The drop of a plan's
    // arm (dialog disarm) never starts a host: a host that is not there holds no arm.
    internal static async Task<HostReply> SendCapturedAsync(
        HostClient client,
        string command,
        IReadOnlyList<string> args,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        bool drop = string.Equals(command, "dialog", StringComparison.Ordinal)
            && args is [string only] && string.Equals(only, "disarm", StringComparison.Ordinal);
        HostReply reply = await SendOrNoHostAsync(client, command, args, startIfMissing && !drop, cancellationToken)
            .ConfigureAwait(false);
        return reply;
    }

    // One command to the host; no host, when none was asked for, answers "no host" with exit 0.
    private static async Task<HostReply> SendOrNoHostAsync(
        HostClient client,
        string command,
        IReadOnlyList<string> args,
        bool startIfMissing,
        CancellationToken cancellationToken)
    {
        HostReply? reply = await client
            .SendAsync(command, [.. args], startIfMissing, cancellationToken)
            .ConfigureAwait(false);
        return reply ?? new HostReply("no host", (int)ExitCode.Ok);
    }

    // The host command: the host runs in the foreground of this process.
    private static async Task<int> RunHostAsync(HostPaths paths, HostOptions options, bool detached)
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
                        code = await RunHostAsync(paths, options, detached).ConfigureAwait(false);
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

    // The call that gives a host a session of its own: the host that a
    // client started then has no terminal, and no signal of the terminal reaches it.
    // The calls of the proof of the owner of the state directory live here too.
    internal static partial class NativeMethods
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "setsid")]
        internal static partial int Setsid();

        // The user that runs now: the effective user of the process.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = true)]
        internal static partial uint Geteuid();

        // The owner of a path, without following a link: the call of Linux that fills the
        // owner of the path into a buffer.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int Statx(int dirfd, string path, int flags, uint mask, ref StatxBuffer buffer);

        // The owner of an open file: the same call on the descriptor of the file, with an
        // empty path. The C type of dirfd is int, and this declaration does not match it on
        // purpose: the SafeHandle keeps the descriptor alive (and unclosed) for the call, and
        // goes as a native integer whose low 32 bits are the descriptor. The call reads only
        // those bits in its 32-bit register on the 64-bit ABIs of Linux (x64, arm64), the
        // only ones this proof runs on; a 32-bit ABI would pass the same 32 bits anyway.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int Statx(
            SafeHandle dirfd, string path, int flags, uint mask, ref StatxBuffer buffer);

        // The open of the target of skill install: one descriptor, and the kind, the mode and
        // the text of the target come from it (no mode argument: the flags never create).
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        internal static partial int Open(string path, int flags);

        // The descriptor calls of install-browsers on Linux: the copy of stdout that closes on
        // exec (F_DUPFD_CLOEXEC), the swap of stdout to stderr and back, and the close of the
        // copy.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        internal static partial int Fcntl(int descriptor, int command, int argument);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "dup2", SetLastError = true)]
        internal static partial int Dup2(int descriptor, int target);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
        internal static partial int Close(int descriptor);

        // The standard handles of install-browsers on Windows: a child that does not redirect
        // its streams inherits them.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "GetStdHandle", SetLastError = true)]
        internal static partial nint GetStdHandle(int handle);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "SetStdHandle", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetStdHandle(int handle, nint value);

        // The start of the host a client starts on Windows: a process that inherits no handle
        // of the client (WindowsHostStart.Start). The command line is a buffer the call may
        // write into.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CreateProcess(
            string applicationName,
            [In, Out] char[] commandLine,
            nint processAttributes,
            nint threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags,
            nint environment,
            string? currentDirectory,
            ref WindowsHostStart.StartupInfo startupInfo,
            out WindowsHostStart.ProcessInformation processInformation);

        // The close of the handle of the first thread of the host, which the start returns
        // and nothing uses.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport("kernel32", EntryPoint = "CloseHandle", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(nint handle);
    }
}
