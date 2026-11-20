using System.Text.RegularExpressions;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Cli.Tests;

// One test's world: a temp root (owner-only, outside any git work tree) with a state directory and a
// config directory under it. Run() starts the entry point with the console and both environment
// variables redirected, and restores them afterwards. The console and the environment are
// process-wide: the tests that use it are in the "console" collection and run one at a time.
internal sealed class CliSandbox : IDisposable
{
    private const string StateVariable = "UICHECK_STATE_DIR";
    private const string ConfigVariable = "UICHECK_CONFIG_DIR";
    private const string HeadlessVariable = "UICHECK_TEST_HEADLESS_LOGIN";

    public CliSandbox()
    {
        Root = Path.Combine(Path.GetTempPath(), "uicheck-cli-tests-" + Guid.NewGuid().ToString("N"));
        StateRoot = Path.Combine(Root, "state");
        StatePath = StateOf("default");
        ConfigPath = Path.Combine(Root, "config");
        MakeOwnerOnly(Root);
    }

    // The root of the sandbox: it belongs to the user alone.
    public string Root { get; }

    // The root of the state of the sites (UICHECK_STATE_DIR): not created until a test asks for it.
    public string StateRoot { get; }

    // The state directory of the site "default" (a command without --site): not created until a test asks for it.
    public string StatePath { get; }

    // The config directory (UICHECK_CONFIG_DIR): not created until a test writes a sites.json.
    public string ConfigPath { get; }

    // True for the tests that log in with --headless: the variable that opens the option is set
    // for the run only.
    public bool AllowHeadless { get; set; }

    // More variables of the environment, set (or removed, for null) for each run only.
    public Dictionary<string, string?> Variables { get; } = [with(StringComparer.Ordinal)];

    public string SitesFile => Path.Combine(ConfigPath, "sites.json");

    // Writes the sites.json of the sandbox.
    public void WriteSites(string json)
    {
        _ = Directory.CreateDirectory(ConfigPath);
        File.WriteAllText(SitesFile, json);
    }

    // The state directory of a site: the directory of its name below the root.
    public string StateOf(string site) => Path.Combine(StateRoot, SitePaths.SafeName(site));

    // Makes the root of the state (owner-only).
    public void MakeStateRoot() => MakeOwnerOnly(StateRoot);

    // Makes the state directory of the site "default" (owner-only), and the root above it.
    public void MakeStateDirectory() => MakeStateDirectory("default");

    // Makes the state directory of a site (owner-only), and the root above it.
    public void MakeStateDirectory(string site)
    {
        MakeStateRoot();
        MakeOwnerOnly(StateOf(site));
    }

    // The end of the summary line of a plan run, as a pattern: " result " and the result file of the plan, either its full
    // path under <state>/<site>/plans/results ('/' or '\') or its file name alone when the path does not fit the line.
    public static string ResultTailPattern(string site, string id)
    {
        return @" result (?:\S+[/\\]" + Regex.Escape(SitePaths.SafeName(site)) + @"[/\\]plans[/\\]results[/\\])?" + Regex.Escape(id)
            + @"-\d{8}-\d{9}-[a-z0-9]{6}\.json$";
    }

    // The result file a summary line names: its full path, or its file name alone under <state>/<site>/plans/results.
    public string ResultPathOf(string site, string summary)
    {
        string shown = summary[(summary.LastIndexOf(" result ", StringComparison.Ordinal) + " result ".Length)..];
        return Path.IsPathRooted(shown) ? shown : Path.Combine(StateOf(site), "plans", "results", shown);
    }

    // Prepares spill 1 of a session through the writer, in an owner-only state directory.
    public void Spill(string session, IReadOnlyList<string> items) => SpillFor("default", session, items);

    // Prepares spill 1 of a session of a site through the writer, in the owner-only state directory of the site.
    public void SpillFor(string site, string session, IReadOnlyList<string> items)
    {
        MakeStateDirectory(site);
        _ = new AnswerWriter(Path.Combine(StateOf(site), "out", session)).List("tree", "nodes", items);
    }

    // Runs the entry point; the result is the exit code and what went to stdout and stderr.
    public (int ExitCode, string Out, string Error) Run(params string[] arguments)
    {
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        string? originalState = Environment.GetEnvironmentVariable(StateVariable);
        string? originalConfig = Environment.GetEnvironmentVariable(ConfigVariable);
        string? originalHeadless = Environment.GetEnvironmentVariable(HeadlessVariable);
        Dictionary<string, string?> originalMore = Variables.Keys.ToDictionary(
            name => name, name => Environment.GetEnvironmentVariable(name), StringComparer.Ordinal);
        // The product ends its lines with WriteLine: the captured lines end with "\n" on every OS (Windows writes
        // "\r\n" otherwise), which is what the tests compare.
        using StringWriter capturedOut = new() { NewLine = "\n" };
        using StringWriter capturedError = new() { NewLine = "\n" };
        try
        {
            Console.SetOut(capturedOut);
            Console.SetError(capturedError);
            Environment.SetEnvironmentVariable(StateVariable, StateRoot);
            Environment.SetEnvironmentVariable(ConfigVariable, ConfigPath);
            Environment.SetEnvironmentVariable(HeadlessVariable, AllowHeadless ? "1" : null);
            foreach ((string name, string? value) in Variables)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            int exitCode = Program.Run(arguments);
            return (exitCode, capturedOut.ToString(), capturedError.ToString());
        }
        finally
        {
            foreach ((string name, string? value) in originalMore)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            Environment.SetEnvironmentVariable(StateVariable, originalState);
            Environment.SetEnvironmentVariable(ConfigVariable, originalConfig);
            Environment.SetEnvironmentVariable(HeadlessVariable, originalHeadless);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A test directory that stays is not a failure of the test.
        }
    }

    private static void MakeOwnerOnly(string path)
    {
        _ = Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
