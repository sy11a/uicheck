using System.CommandLine;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Output;

[assembly: CLSCompliant(true)]

namespace Uicheck.Cli;

// The entry point of the console.
internal static class Program
{
    // The environment variable that holds the state directory of the tool.
    internal const string StateDirectoryVariable = "UICHECK_STATE_DIR";

    // The session used when the command line names none.
    internal const string DefaultSession = "default";

    // The layers compiled into the executable; the site profile picks one (decision 0002 B3).
    internal static readonly ISiteLayer[] Layers = [new AcuuiLayer()];

    private static int Main(string[] args) => Run(args);

    // The body of the entry point; a test calls it without starting the process.
    internal static int Run(string[] args)
    {
        RootCommand rootCommand = BuildRootCommand();
        ParseResult parseResult = rootCommand.Parse(args);
        if (parseResult.Errors.Count > 0)
        {
            // A wrong command line is a usage error, and it says so on one line (decision 0002 B2).
            Console.Error.WriteLine(parseResult.Errors[0].Message);
            return (int)ExitCode.Usage;
        }

        return parseResult.Invoke();
    }

    // The state directory of the tool: the environment variable when it is set, the local
    // application data of the user otherwise. The site comes later (decision 0002 B4).
    internal static string StateDirectory()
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

        return Path.Combine(local, "uicheck", "default");
    }

    // The out directory of a session: the spills of that session.
    internal static string OutputDirectory(string session)
    {
        string name = string.IsNullOrWhiteSpace(session) ? DefaultSession : session;
        return Path.Combine(StateDirectory(), "out", SafeName(name));
    }

    // The name of a session is a directory name: it stays in the out directory.
    private static string SafeName(string session)
    {
        if (session is "." or "..")
        {
            return DefaultSession;
        }

        return session.Replace('/', '-').Replace('\\', '-');
    }

    // The root command with its subcommands and its global options.
    private static RootCommand BuildRootCommand()
    {
        RootCommand rootCommand = new("Question-shaped UI checks for an agent");

        Option<string> session = new("--session")
        {
            Description = "The session: the isolated context of the host (decision 0002 B14).",
            DefaultValueFactory = _ => DefaultSession,
            Recursive = true,
        };
        rootCommand.Add(session);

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
        more.SetAction(result => RunMore(result, session, sequence, from));
        rootCommand.Add(more);

        return rootCommand;
    }

    // The more command: the lines of a spilled answer, one line of output.
    private static int RunMore(ParseResult result, Option<string> session, Argument<int> sequence, Option<int> from)
    {
        string name = result.GetValue(session) ?? DefaultSession;
        Answer answer = More.Read(OutputDirectory(name), result.GetValue(sequence), result.GetValue(from));
        Console.Out.WriteLine(answer.Line);
        return (int)answer.Code;
    }
}
