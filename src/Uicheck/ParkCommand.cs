using System.CommandLine;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The park command: the steps of a journal become a parked test. The
// command runs in the client itself: no host, no browser.
internal static class ParkCommand
{
    // The extension that makes the journal argument a path instead of a session name.
    private const string JournalExtension = ".jsonl";

    // The line of a failure the command did not foresee: it never holds the reason.
    internal const string Failed = "park failed";

    // Adds the park command to the root command.
    internal static void Add(RootCommand rootCommand, Option<string> site)
    {
        Argument<string> journal = new("journal")
        {
            Description = "The journal: a session name, or a path that ends in .jsonl in the journal directory of the site.",
        };
        Option<string> steps = new("--steps") { Description = "The range of the steps, a-b (1-based lines)." };
        Program.NeedsItsValue(steps, "--steps needs a range");
        Option<string> name = new("--name") { Description = "The name of the test, in PascalCase." };
        Program.NeedsItsValue(name, "--name needs a test name");
        Option<int[]> trees = new("--assert-tree")
        {
            Description = "A tree step whose tree the test asserts.",
            Arity = ArgumentArity.ZeroOrMore,
        };
        Option<int[]> shots = new("--assert-shot")
        {
            Description = "A shot step whose picture the test asserts.",
            Arity = ArgumentArity.ZeroOrMore,
        };

        Command command = new("park") { Description = "Parks the steps of a journal as a test." };
        command.Add(journal);
        command.Add(steps);
        command.Add(name);
        command.Add(trees);
        command.Add(shots);
        command.SetAction(result => Run(result, site, new(journal, steps, name, trees, shots)));
        rootCommand.Add(command);
    }

    // The park command: the last resort catches every failure, so that no word of an
    // exception ever reaches the console.
    private static int Run(ParseResult result, Option<string> site, Inputs inputs)
    {
        Answer answer;
        try
        {
            answer = Park(result, site, inputs);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The last resort: the reason of the failure never reaches the console.
            answer = new Answer(Failed, ExitCode.Unavailable);
        }

        Console.Out.WriteLine(answer.Line);
        return (int)answer.Code;
    }

    // The body of the park command: the profile, the state directory, then the core.
    private static Answer Park(ParseResult result, Option<string> site, Inputs inputs)
    {
        string siteName = result.GetValue(site) ?? Program.DefaultSite;
        string? stateDirectory = Program.StateDirectory(siteName);
        if (stateDirectory is null)
        {
            return new Answer(Program.NoHomeDirectory, ExitCode.Usage);
        }

        // The journal and the pictures live in the state directory of the site, and that
        // directory belongs to the user alone.
        HostPaths paths = new(stateDirectory, siteName);
        StateDirectoryCheck check = StateDirectoryGuard.Prepare(
            paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!check.IsReady)
        {
            return new Answer(check.Message, check.Code);
        }

        SiteProfilesResult profiles = SiteConfig.Load();
        SiteProfile? profile = profiles.Profiles?.Find(siteName);
        string journal = result.GetValue(inputs.Journal) ?? string.Empty;
        ParkArguments arguments = new()
        {
            Site = siteName,
            ParkDir = profile?.ParkDir,
            StateDirectory = paths.StateDirectory,
            Owner = StateDirectoryOwner.Instance,
            JournalPath = JournalPath(paths.StateDirectory, journal),
            Journal = journal,
            Steps = result.GetValue(inputs.Steps),
            Name = result.GetValue(inputs.Name) ?? string.Empty,
            TreeAsserts = result.GetValue(inputs.Trees) ?? [],
            ShotAsserts = result.GetValue(inputs.Shots) ?? [],
            Layer = Program.LayerFor(profile) as IParkLayer,
            Version = SkillCommand.Version(),
        };

        return Uicheck.Core.Park.ParkCommand.Run(arguments);
    }

    // The path of the journal: the journal of the session of that name in the state
    // directory, or a path that ends in .jsonl and lies right in that journal directory, on
    // a way without links. Anything else, or a path that is no regular file, gives the empty
    // path: the core answers that there is no journal.
    private static string JournalPath(string stateDirectory, string journal)
    {
        string directory = Path.Combine(stateDirectory, "journal");
        string path;
        // A name on Windows ignores case (JOURNAL\SEVEN.JSONL is that journal), as the
        // comparison of the journal directory does.
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!journal.EndsWith(JournalExtension, comparison))
        {
            path = Path.Combine(directory, HostPaths.SafeName(journal) + JournalExtension);
        }
        else if (!IsInJournalDirectory(journal, directory, out path))
        {
            return string.Empty;
        }

        return IsRegularFile(path) ? path : string.Empty;
    }

    // Tells whether the path lies right in the journal directory of the site: its whole
    // parent directory is that directory and holds no link on the way from the root.
    private static bool IsInJournalDirectory(string journal, string directory, out string path)
    {
        path = string.Empty;
        try
        {
            path = Path.GetFullPath(journal);
            string? parent = Path.GetDirectoryName(path);
            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return parent is not null
                && string.Equals(parent, Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)), comparison)
                && !ParkDirGuard.HasLinkOnTheWay(parent);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The path cannot be looked at: it is no journal of the site.
            return false;
        }
    }

    // Tells whether the path is a regular file, without following a link: a pipe or a
    // device would block or never end the read. Only Linux has the call; elsewhere the core
    // looks at what it can.
    private static bool IsRegularFile(string path)
    {
        const int AtFdcwd = -100;
        const int AtSymlinkNoFollow = 0x100;
        const uint StatxType = 0x00000001;
        const int TypeMask = 0xF000;
        const int Regular = 0x8000;

        if (!OperatingSystem.IsLinux())
        {
            return true;
        }

        try
        {
            StatxBuffer buffer = new();
            int result = Program.NativeMethods.Statx(AtFdcwd, path, AtSymlinkNoFollow, StatxType, ref buffer);
            return result is not 0 || (buffer.Mask & StatxType) is 0 || (buffer.Mode & TypeMask) == Regular;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // The C library has no statx: the core looks at what it can.
            return true;
        }
    }

    // The arguments and options of the command line the park command reads.
    private sealed record Inputs(
        Argument<string> Journal,
        Option<string> Steps,
        Option<string> Name,
        Option<int[]> Trees,
        Option<int[]> Shots);
}
