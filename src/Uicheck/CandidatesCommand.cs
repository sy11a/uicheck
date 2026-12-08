using System.CommandLine;
using Uicheck.Acuui;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The candidates command: an agent session reads the table of the markers of a site and
// promotes a fact row into the overlay of the site with one command, without a host and
// without a browser, and without editing JSON in context. The command runs in the client
// itself: it does not use the host.
internal static class CandidatesCommand
{
    // Adds the candidates command to the root command. The words of the command are read here
    // alone: every wrong shape answers the usage line of the subcommand, so the command takes
    // its words as they come.
    internal static void Add(RootCommand rootCommand, Option<string> site)
    {
        Argument<string[]> args = new("args")
        {
            Description = "The subcommand of the table and its arguments.",
            Arity = ArgumentArity.ZeroOrMore,
        };
        Command command = new("candidates")
        {
            Description = "Lists and edits the candidates table of a site: list, get, add, patch.",
        };
        command.Add(args);
        command.SetAction(result => Run(result, site, args));
        rootCommand.Add(command);
    }

    // The command: the subcommand first, then its arguments.
    private static int Run(ParseResult result, Option<string> site, Argument<string[]> args)
    {
        string[] words = result.GetValue(args) ?? [];
        string siteName = result.GetValue(site) ?? Program.DefaultSite;
        return words switch
        {
            [] => Usage("candidates"),
            ["list"] => WithSite(siteName, candidates => candidates.List()),
            ["list", var capability] => WithCapability(
                siteName, "list", capability, candidates => candidates.List(capability)),
            ["get", var capability, var id] => WithCapability(
                siteName, "get", capability, candidates => candidates.Get(capability, id)),
            [var subcommand, ..] when subcommand is "add" or "patch" => RunWrite(siteName, subcommand, words),
            _ => Usage(words[0]),
        };
    }

    // add and patch: <subcommand> <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]
    private static int RunWrite(string siteName, string subcommand, string[] words)
    {
        if (words.Length is not (4 or 6)
            || (words.Length is 6 && words[4] is not "builds")
            || PayloadOf(words[3]) is not { } payload)
        {
            return Usage(subcommand);
        }

        IReadOnlyList<string>? builds = null;
        if (words.Length is 6)
        {
            if (words[5].Length is 0)
            {
                return Usage(subcommand);
            }

            builds = words[5].Split(',');
        }

        CandidateRow row = new(words[2], builds, payload.Prefix, payload.Value);
        return subcommand is "add"
            ? WithCapability(siteName, subcommand, words[1], candidates => candidates.Add(words[1], row))
            : WithCapability(siteName, subcommand, words[1], candidates => candidates.Patch(words[1], row));
    }

    // The payload of a row: the key of the word tells the kind, the rest of it is the value.
    // Null when the word carries no key of the table, or an empty value.
    private static (bool Prefix, string Value)? PayloadOf(string word)
    {
        string key;
        if (word.StartsWith("selector=", StringComparison.Ordinal))
        {
            key = "selector=";
        }
        else if (word.StartsWith("prefix=", StringComparison.Ordinal))
        {
            key = "prefix=";
        }
        else
        {
            return null;
        }

        string value = word[key.Length..];
        return value.Length is 0 ? null : (Prefix: key is "prefix=", Value: value);
    }

    // One command that names a capability: a name the table does not carry is a usage error
    // that names the capabilities it does carry.
    private static int WithCapability(
        string siteName,
        string subcommand,
        string capability,
        Func<CandidatesConfig, Answer> run)
    {
        return CandidatesConfig.Capabilities.Contains(capability, StringComparer.Ordinal)
            ? WithSite(siteName, run)
            : Usage(subcommand, withCapabilities: true);
    }

    // One command of the table: the words of a missing site first (the site is not available),
    // then the command; the words of a user with no home directory are among them, as the find
    // of the sites answers them when the config directory of the user is not there. A file of
    // the overlay that does not load refuses with its line, as every command that reads it does;
    // the answers of the table carry that refusal already.
    private static int WithSite(string siteName, Func<CandidatesConfig, Answer> run)
    {
        string? refusal = SiteConfig.Find(siteName).Refusal;
        if (refusal is not null)
        {
            Console.Out.WriteLine(refusal);
            return (int)ExitCode.Unavailable;
        }

        Answer answer = run(new CandidatesConfig(UserEnvironment.Instance, siteName));
        Console.Out.WriteLine(answer.Line);
        return (int)answer.Code;
    }

    // The usage line of a subcommand, on the error console; the names of the capabilities go
    // with it when the command line names one the table does not carry.
    private static int Usage(string subcommand, bool withCapabilities = false)
    {
        Console.Error.WriteLine(
            UsageLine(subcommand)
            + (withCapabilities
                ? "; capabilities: " + string.Join(", ", CandidatesConfig.Capabilities)
                : string.Empty));
        return (int)ExitCode.Usage;
    }

    // The usage line of a subcommand; the line of the family when the words name no subcommand.
    private static string UsageLine(string subcommand)
    {
        return subcommand switch
        {
            "list" => "usage: uicheck candidates [--site <site>] list [<capability>]",
            "get" => "usage: uicheck candidates [--site <site>] get <capability> <id>",
            "add" => "usage: uicheck candidates [--site <site>] add <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]",
            "patch" => "usage: uicheck candidates [--site <site>] patch <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]",
            _ => "usage: uicheck candidates [--site <site>] list [<capability>] | get <capability> <id>"
                + " | add|patch <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]",
        };
    }
}
