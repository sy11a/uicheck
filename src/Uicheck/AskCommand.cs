using System.CommandLine;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The commands of the ask queue (docs/cases/0002-execution-contract, section 5.1): asks lists the
// open asks of a site, answer answers one with an entry file, declines it (--none) or cancels it
// (--cancel). One line each; the text of a file or a page never comes back on the console.
internal static class AskCommand
{
    // The line of an answer that does not give exactly one of its three forms.
    internal const string AnswerUsage = "answer takes <q> and exactly one of <entry.json>, --none, --cancel";

    // The line of an ask id that is not q followed by 1 to 6 digits.
    internal const string BadAskId = "bad ask id: answer takes q<n> with 1 to 6 digits";

    // The reason of an entry refused because the site's profile or its layer could not be had:
    // the line is "entry refused: " and this, exit 2.
    internal const string NoSiteLayer = "the profile of the site or its layer could not be read";

    // Adds the asks and answer commands to the root command.
    internal static void Add(RootCommand rootCommand, Option<string> site)
    {
        // Hidden like plan, until the skill names them.
        Command asks = new("asks")
        {
            Description = "Lists the open asks of the plan runs of the site.",
            Hidden = true,
        };
        asks.SetAction(result => RunAsks(result.GetValue(site) ?? Program.DefaultSite));
        rootCommand.Add(asks);

        Argument<string> id = new("q") { Description = "The ask to answer: q<n>." };
        Argument<string> entry = new("entry")
        {
            Description = "The answer: a JSON file with the one key addr (at most 1 KB).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        Option<bool> none = new("--none") { Description = "Declines the ask: no such member." };
        Option<bool> cancel = new("--cancel") { Description = "Cancels the ask: nothing is kept." };
        Command answer = new("answer")
        {
            Description = "Answers an open ask of the site.",
            Hidden = true,
        };
        answer.Add(id);
        answer.Add(entry);
        answer.Add(none);
        answer.Add(cancel);
        answer.SetAction(async (result, cancellationToken) =>
            await RunAnswerAsync(
                result.GetValue(site) ?? Program.DefaultSite,
                result.GetValue(id),
                result.GetValue(entry),
                result.GetValue(none),
                result.GetValue(cancel),
                cancellationToken)
                .ConfigureAwait(false));
        rootCommand.Add(answer);
    }

    // The open asks of the site, one line each; exit 0, also when there is none.
    private static int RunAsks(string site)
    {
        if (Guarded(site, out int code) is not { } stateDirectory)
        {
            return code;
        }

        IReadOnlyList<string> lines;
        try
        {
            lines = new AskStore(stateDirectory, TimeProvider.System).ListLines();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Out.WriteLine("ask queue not read: " + exception.GetType().Name);
            return (int)ExitCode.Unavailable;
        }

        foreach (string line in lines)
        {
            Console.Out.WriteLine(line);
        }

        return (int)ExitCode.Ok;
    }

    // The answer of an ask: the form and the id first (exit 2), then the guard of the state
    // directory, then the entry (exit 2), then the queue.
    private static async Task<int> RunAnswerAsync(
        string site, string? id, string? entry, bool none, bool cancel, CancellationToken cancellationToken)
    {
        int forms = (entry is null ? 0 : 1) + (none ? 1 : 0) + (cancel ? 1 : 0);
        if (forms is not 1)
        {
            await Console.Out.WriteLineAsync(AnswerUsage).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        if (AskStore.NumberOf(id) is not { } number)
        {
            await Console.Out.WriteLineAsync(BadAskId).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        if (Guarded(site, out int code) is not { } stateDirectory)
        {
            return code;
        }

        string? addr = null;
        if (entry is not null)
        {
            addr = EntryAddr(entry, site, out string? refusal);
            if (addr is null)
            {
                await Console.Out.WriteLineAsync("entry refused: " + refusal).ConfigureAwait(false);
                return (int)ExitCode.Usage;
            }
        }

        AskStore queue = new(stateDirectory, TimeProvider.System);
        Answer answer = cancel
            ? await queue.CancelAsync(number, cancellationToken).ConfigureAwait(false)
            : await queue.AnswerAsync(number, addr, cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync(answer.Line).ConfigureAwait(false);
        return (int)answer.Code;
    }

    // The address of an entry file, read once and at most 1 KB: the plan schema's rule for an
    // address, then the layer of the site's. Null with the reason when it is refused; the reason
    // never holds the text of the file.
    private static string? EntryAddr(string entry, string site, out string? refusal)
    {
        byte[]? bytes;
        try
        {
            using FileStream stream = new(entry, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = EntryBytes(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            refusal = "entry file not read: " + exception.GetType().Name;
            return null;
        }

        if (bytes is null)
        {
            refusal = "the entry is over 1 KB";
            return null;
        }

        string? addr = AskStore.EntryAddr(bytes, out refusal);
        if (addr is null)
        {
            return null;
        }

        if (!SiteLayer(site, out ISiteLayer? layer))
        {
            refusal = NoSiteLayer;
            return null;
        }

        refusal = layer?.AnswerRefusal(addr);
        return refusal is null ? addr : null;
    }

    // The layer that checks an answer of the site: null with true when the site has no profile or
    // its profile names no layer; false when the sites file or the profile cannot be read, or the
    // layer the profile names is not compiled (the check is never skipped then).
    private static bool SiteLayer(string site, out ISiteLayer? layer)
    {
        layer = null;
        SiteProfilesResult profiles;
        try
        {
            profiles = SiteConfig.Load();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (profiles.Profiles is not { } sites)
        {
            return false;
        }

        if (sites.Find(site) is not { Layer: { } name } profile)
        {
            return true;
        }

        layer = Program.LayerFor(profile);
        return layer is not null && string.Equals(layer.Name, name, StringComparison.Ordinal);
    }

    // The bytes of an entry file when they are at most the cap; null when there are more.
    private static byte[]? EntryBytes(FileStream stream)
    {
        byte[] buffer = new byte[AskStore.MaxEntryBytes + 1];
        int length = 0;
        int read;
        while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
        {
            length += read;
        }

        return length > AskStore.MaxEntryBytes ? null : buffer[..length];
    }

    // The state directory of the site after its guard; null with the exit code when the user has
    // no home or the guard refused it (its line is on the console then).
    private static string? Guarded(string site, out int code)
    {
        code = (int)ExitCode.Ok;
        string? stateDirectory = Program.StateDirectory(site);
        if (stateDirectory is null)
        {
            Console.Out.WriteLine(Program.NoHomeDirectory);
            code = (int)ExitCode.Usage;
            return null;
        }

        // The guard runs first: the asks live in the state directory of the site, and that
        // directory belongs to the user alone.
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            stateDirectory, Environment.IsPrivilegedProcess, StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            Console.Out.WriteLine(check.Message);
            code = (int)check.Code;
            return null;
        }

        return stateDirectory;
    }
}
