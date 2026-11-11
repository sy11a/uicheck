using System.CommandLine;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The login command: the operator signs in to a site by hand, and the state of the login
// is saved for the commands that come after (decision 0002 B4). The command runs in the
// client itself: it does not use the host.
internal static class LoginCommand
{
    // The time the sign-in may take, when the command line names none.
    private const int DefaultTimeoutMinutes = 10;

    // The shortest sign-in the command line may ask for.
    private const int MinTimeoutMinutes = 1;

    // The longest sign-in the command line may ask for.
    private const int MaxTimeoutMinutes = 120;

    // The environment variable that lets the tests ask for a sign-in without a window.
    internal const string TestHeadlessVariable = "UICHECK_TEST_HEADLESS_LOGIN";

    // Adds the login command to the root command.
    internal static void Add(RootCommand rootCommand)
    {
        Argument<string> site = new("site") { Description = "The name of the site." };
        Option<int> timeout = new("--timeout-minutes")
        {
            Description = "The time the sign-in may take, in minutes.",
            DefaultValueFactory = _ => DefaultTimeoutMinutes,
        };
        Option<bool> check = new("--check")
        {
            Description = "Checks the login of the site instead of signing in to it.",
            DefaultValueFactory = _ => false,
        };
        Option<bool> headless = new("--headless")
        {
            Description = "For the tests only: the sign-in runs without a window.",
            Hidden = true,
            DefaultValueFactory = _ => false,
        };

        Command command = new("login")
        {
            Description = "Signs in to a site by hand and saves the state of the login (decision 0002 B4).",
        };
        command.Add(site);
        command.Add(timeout);
        command.Add(check);
        command.Add(headless);
        command.SetAction(async (result, cancellationToken) =>
            await RunAsync(result, site, timeout, check, headless, cancellationToken).ConfigureAwait(false));
        rootCommand.Add(command);
    }

    // The login command: the last resort catches every failure of the command, so that
    // no word of an exception ever reaches the console.
    private static async Task<int> RunAsync(
        ParseResult result,
        Argument<string> site,
        Option<int> timeout,
        Option<bool> check,
        Option<bool> headless,
        CancellationToken cancellationToken)
    {
        try
        {
            return await RunLoginAsync(result, site, timeout, check, headless, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The operator stopped the sign-in: nothing is saved.
            return await FailAsync("login aborted").ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The last resort: the reason of the failure never reaches the console.
            return await FailAsync("login failed").ConfigureAwait(false);
        }
    }

    // The body of the login command: the file of the sites, the state directory of the
    // site, and then the browser.
    private static async Task<int> RunLoginAsync(
        ParseResult result,
        Argument<string> site,
        Option<int> timeout,
        Option<bool> check,
        Option<bool> headless,
        CancellationToken cancellationToken)
    {
        string siteName = result.GetValue(site) ?? string.Empty;
        if (!SiteName.IsValid(siteName))
        {
            await Console.Error.WriteLineAsync(Program.BadSiteName(siteName)).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        if (result.GetValue(headless) && !HeadlessAllowed())
        {
            // The sign-in without a window belongs to the tests alone.
            await Console.Error.WriteLineAsync("--headless is for tests only").ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        SiteProfile? profile = await FindAsync(siteName).ConfigureAwait(false);
        if (profile is null)
        {
            // The line of the reason was written already.
            return (int)ExitCode.Usage;
        }

        int minutes = result.GetValue(timeout);
        if (minutes is < MinTimeoutMinutes or > MaxTimeoutMinutes)
        {
            await Console.Error.WriteLineAsync("--timeout-minutes must be between 1 and 120").ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        // The state directory of the site: the state of the login lives in it, and it
        // belongs to the user alone.
        string? stateDirectory = Program.StateDirectory(siteName);
        if (stateDirectory is null)
        {
            await Console.Out.WriteLineAsync(Program.NoHomeDirectory).ConfigureAwait(false);
            return (int)ExitCode.Usage;
        }

        HostPaths paths = new(stateDirectory, siteName);
        StateDirectoryCheck prepared = StateDirectoryGuard.Prepare(
            paths.StateDirectory,
            Environment.IsPrivilegedProcess,
            StateDirectoryOwner.Instance);
        if (!prepared.IsReady)
        {
            await Console.Out.WriteLineAsync(prepared.Message).ConfigureAwait(false);
            return (int)prepared.Code;
        }

        Answer answer = result.GetValue(check)
            ? await SiteLogin
                .CheckAsync(profile, paths, SiteLogin.ProbeTimeout, cancellationToken)
                .ConfigureAwait(false)
            : await SiteLogin
                .SignInAsync(profile, paths, TimeSpan.FromMinutes(minutes), result.GetValue(headless), cancellationToken)
                .ConfigureAwait(false);
        await Console.Out.WriteLineAsync(answer.Line).ConfigureAwait(false);
        return (int)answer.Code;
    }

    // Tells whether the sign-in may run without a window: only the tests ask for it,
    // and only with the environment variable they set.
    private static bool HeadlessAllowed()
    {
        return string.Equals(
            Environment.GetEnvironmentVariable(TestHeadlessVariable),
            "1",
            StringComparison.Ordinal);
    }

    // The line of a failure: it never holds the reason of the failure, and it never
    // throws, so that nothing of an exception reaches the console.
    private static async Task<int> FailAsync(string line)
    {
        try
        {
            await Console.Out.WriteLineAsync(line).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The console is gone: the command still leaves with the code of the failure.
        }

        return (int)ExitCode.Unavailable;
    }

    // The profile of the site: null when the file of the sites does not hold it, and the
    // line of the reason is written then.
    private static async Task<SiteProfile?> FindAsync(string siteName)
    {
        string? file = SiteConfig.FilePath();
        if (file is null)
        {
            await Console.Out.WriteLineAsync(Program.NoHomeDirectory).ConfigureAwait(false);
            return null;
        }

        if (!File.Exists(file))
        {
            await Console.Out.WriteLineAsync("no sites.json: " + file).ConfigureAwait(false);
            return null;
        }

        SiteProfilesResult profiles = SiteProfiles.Load(file);
        if (profiles.Error is { } error)
        {
            await Console.Out.WriteLineAsync(error).ConfigureAwait(false);
            return null;
        }

        SiteProfile? profile = profiles.Profiles?.Find(siteName);
        if (profile is null)
        {
            await Console.Out.WriteLineAsync("unknown site: " + siteName).ConfigureAwait(false);
            return null;
        }

        return profile;
    }
}
