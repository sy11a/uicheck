using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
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
            out ConsoleHost.HostCommand host,
            out RunCommand run,
            out StepCommands steps,
            out Option<string> site,
            out Option<string> session);
        ParseResult parseResult = StepCommands.Parse(rootCommand, args);
        if (parseResult.Errors.Count > 0)
        {
            // A wrong command line is a usage error, and it says so on one line. The refusal
            // of an option that was given another option for its value goes first: the parse
            // holds the errors of the words that option swallowed too, and the option is what
            // the user can act on.
            ParseError line = parseResult.Errors.FirstOrDefault(e => e.Message.StartsWith("--", StringComparison.Ordinal))
                ?? parseResult.Errors[0];
            Console.Error.WriteLine(line.Message);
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
        ParseResult parseResult, SiteProfile? profile, ConsoleHost.HostCommand host, RunCommand run, StepCommands steps)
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
        out ConsoleHost.HostCommand host,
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
        NeedsItsValue(session, "--session needs a session name");
        Option<string> siteOption = new("--site")
        {
            Description = "The site: the profile the host of the commands belongs to.",
            DefaultValueFactory = _ => DefaultSite,
            Recursive = true,
        };
        NeedsItsValue(siteOption, "--site needs a site name");
        rootCommand.Add(session);
        rootCommand.Add(siteOption);

        AddMore(rootCommand, siteOption, session);
        ParkCommand.Add(rootCommand, siteOption);
        JournalExportCommand.Add(rootCommand, siteOption, session);
        run = RunCommand.Add(rootCommand, siteOption);
        DiffShotCommand.Add(rootCommand);
        LoginCommand.Add(rootCommand);
        CandidatesCommand.Add(rootCommand, siteOption);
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
            ("hover", "Moves the mouse over an element of the page and reads its tooltip: hovered <addr>; tooltip p\"<text>\"|no tooltip.", true, false),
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
            ("menu", "Walks a menu of the page by a path: 'a > b > c'.", true, false),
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
                allTabs: name is "net",
                withShell: name is "open",
                withWithin: name is "find" or "get",
                withShotOptions: name is "shot");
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
        bool allTabs = false,
        bool withShell = false,
        bool withWithin = false,
        bool withShotOptions = false)
    {
        Command command = new(name) { Description = description };
        Argument<string[]>? args = null;
        Option<int>? depth = null;
        Option<bool>? across = null;
        Option<bool>? shell = null;
        Option<string>? within = null;
        Option<string>? context = null;
        Option<bool>? mark = null;
        Option<string>? pad = null;
        if (withArgs)
        {
            args = new Argument<string[]>("args") { Description = "The arguments of the command.", Arity = ArgumentArity.ZeroOrMore };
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

        if (withShell)
        {
            shell = new Option<bool>(Uicheck.Core.Browser.OpenCommand.ShellOption) { Description = "Opens the page of the site that shows the screen in its shell, and reads the screen in its frame." };
            command.Add(shell);
        }

        if (withWithin)
        {
            within = WithinOption();
            command.Add(within);
        }

        if (withShotOptions)
        {
            (context, mark, pad) = ShotOptions();
            command.Add(context);
            command.Add(mark);
            command.Add(pad);
        }

        command.SetAction(async (result, cancellationToken) =>
            await RunHostCommandAsync(
                result, site, session, name, startIfMissing, Forwarded(result, args, depth, across, shell, within, context, mark, pad), cancellationToken)
                .ConfigureAwait(false));
        rootCommand.Add(command);
        return result => Forwarded(result, args, depth, across, shell, within, context, mark, pad);
    }

    // The options of the picture of the shot: the address of the ancestor the picture covers,
    // the outline of the element in it, and the pixels of the padding around it, whose word is
    // read the way the host reads it. The option of the ancestor takes the word after it: the
    // word may be absent at the end of the command line, or it may be no value at all. The
    // client refuses the `--context=<word>` form and an unknown word that starts with the dashes
    // of an option; a real option is parsed as itself, and the value it leaves (empty, or an
    // option word) is refused by the option's own validator or by the host, as `--context needs
    // an address`.
    private static (Option<string> Context, Option<bool> Mark, Option<string> Pad) ShotOptions()
    {
        Option<string> context = new(Uicheck.Core.Browser.ShotCommand.ContextOption)
        {
            Description = "The address of an ancestor of the element that the picture covers.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        NeedsItsValue(context, Uicheck.Core.Browser.ShotCommand.NeedsContext);
        Option<bool> mark = new(Uicheck.Core.Browser.ShotCommand.MarkOption)
        {
            Description = "Outlines the element in the picture.",
        };
        Option<string> pad = new(Uicheck.Core.Browser.ShotCommand.PadOption)
        {
            Description = "The pixels the picture of the element is grown by on every side (0 to 500).",
        };
        pad.Validators.Add(result =>
        {
            foreach (Token token in result.Tokens)
            {
                if (!Uicheck.Core.Browser.ShotCommand.TryPad(token.Value, out _))
                {
                    result.AddError(Uicheck.Core.Browser.ShotCommand.BadPad);
                }
            }
        });

        return (context, mark, pad);
    }

    // The option of the wait of a read: its word of seconds is read as invariant text, and
    // a word outside the seconds the reads wait is a parse error.
    private static Option<string> WithinOption()
    {
        Option<string> within = new(Uicheck.Core.Browser.Within.Option)
        {
            Description = "The seconds a read that misses keeps trying again (at most 30).",
        };
        within.Validators.Add(result =>
        {
            foreach (Token token in result.Tokens)
            {
                if (!Uicheck.Core.Browser.Within.TrySeconds(token.Value, out _))
                {
                    result.AddError(Uicheck.Core.Browser.Within.BadSeconds);
                }
            }
        });
        return within;
    }

    // The refusal of an option that takes a value when the word after it is no value but
    // another option: a word that starts with the dashes of an option is refused by the
    // parse, on one line, with what the option takes. Without it the word after the option
    // would be taken for its value, and the option the command line meant would go without
    // its own (the site, for one, would be read as the default).
    internal static void NeedsItsValue(Option<string> option, string line)
    {
        option.Validators.Add(result =>
        {
            foreach (Token token in result.Tokens)
            {
                if (token.Value.StartsWith("--", StringComparison.Ordinal))
                {
                    result.AddError(line);
                }
            }
        });
    }

    // The words a command of the host forwards to the host: its arguments, the depth of the
    // tree when the command line gave one, the option of the net that reads every tab, the
    // word of the open that asks for the shell of the site, the seconds of the wait of
    // a read when the command line gave them, and the options of the picture of the shot
    // when the command line gave any of them.
    private static string[] Forwarded(
        ParseResult result,
        Argument<string[]>? args,
        Option<int>? depth,
        Option<bool>? across,
        Option<bool>? shell,
        Option<string>? within,
        Option<string>? context = null,
        Option<bool>? mark = null,
        Option<string>? pad = null)
    {
        string[] forwarded = args is null ? [] : result.GetValue(args) ?? [];
        if (depth is not null && result.GetResult(depth) is { Implicit: false })
        {
            forwarded = [.. forwarded, "--depth", result.GetValue(depth).ToString(CultureInfo.InvariantCulture)];
        }

        forwarded = WithShotOptions(result, forwarded, context, mark, pad);

        if (within is not null && result.GetResult(within) is { Implicit: false })
        {
            // The seconds were checked: they go to the host as invariant text, as words
            // after the arguments of the command, where the reads read them wherever they
            // stand.
            _ = Uicheck.Core.Browser.Within.TrySeconds(result.GetValue(within), out double seconds);
            forwarded = [.. forwarded, Uicheck.Core.Browser.Within.Option, seconds.ToString(CultureInfo.InvariantCulture)];
        }

        if (across is not null && result.GetValue(across))
        {
            // The option goes first: the host reads it there only.
            forwarded = [Uicheck.Core.Browser.NetCommand.AllTabs, .. forwarded];
        }

        if (shell is not null && result.GetValue(shell))
        {
            // The word of the shell goes last: the host reads it wherever it stands.
            forwarded = [.. forwarded, Uicheck.Core.Browser.OpenCommand.ShellOption];
        }

        return forwarded;
    }

    // The words of the shot with the options of its picture read out of the command line:
    // the address of the ancestor, the pixels of the padding (as invariant text, beside the
    // word of the option), and the word of the mark, after the arguments, wherever the host
    // reads them.
    private static string[] WithShotOptions(
        ParseResult result,
        string[] forwarded,
        Option<string>? context,
        Option<bool>? mark,
        Option<string>? pad)
    {
        if (context is not null && result.GetResult(context) is { Implicit: false })
        {
            forwarded = [.. forwarded, Uicheck.Core.Browser.ShotCommand.ContextOption, result.GetValue(context) ?? string.Empty];
        }

        if (pad is not null && result.GetResult(pad) is { Implicit: false })
        {
            // The pixels go to the host as invariant text when the word is a padding of the
            // shot; a word that is no padding goes as it is (a word that starts with the
            // dashes of an option went to no option), and the host refuses it its way.
            string word = result.GetValue(pad) ?? string.Empty;
            word = Uicheck.Core.Browser.ShotCommand.TryPad(word, out int pixels)
                ? pixels.ToString(CultureInfo.InvariantCulture)
                : word;
            forwarded = [.. forwarded, Uicheck.Core.Browser.ShotCommand.PadOption, word];
        }

        if (mark is not null && result.GetValue(mark))
        {
            forwarded = [.. forwarded, Uicheck.Core.Browser.ShotCommand.MarkOption];
        }

        return forwarded;
    }

    // The host command: the host runs in the foreground of this process. The command has
    // no action of its own: the host runs outside the pipeline of the command line, and
    // the host command keeps the options it takes.
    private static ConsoleHost.HostCommand AddHost(RootCommand rootCommand, Option<string> site)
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

        return new ConsoleHost.HostCommand(host, site, busyMilliseconds, idleSeconds, detached);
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
