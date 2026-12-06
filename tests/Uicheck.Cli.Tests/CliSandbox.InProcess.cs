using Xunit;

namespace Uicheck.Cli.Tests;

// The runs of the entry point in this process: the console and both environment variables redirected, and restored
// afterwards. The console and the environment are process-wide: the tests that use it are in the "console"
// collection and run one at a time.
internal sealed partial class CliSandbox
{
    // The test whose run of the entry point did not return (see Abandon); null while every run returned.
    private static string? _abandonedBy;

    // A run of the entry point that did not return still holds the console and the environment redirected, and puts
    // them back whenever it ends, in the middle of whatever runs then: from now on every run of the entry point in this
    // process fails at once and names the test whose run did not return.
    public static void Abandon(string test) => _ = Interlocked.CompareExchange(ref _abandonedBy, test, comparand: null);

    // Runs the entry point; the result is the exit code and what went to stdout and stderr.
    public (int ExitCode, string Out, string Error) Run(params string[] arguments)
    {
        FailIfAbandoned();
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

    // Several runs of the entry point at once, each on its own thread, with the console and the environment redirected
    // once around them all: their exit codes in the order given, and the lines they wrote, whole but interleaved.
    public async Task<(int[] ExitCodes, string[] Lines, string Error)> RunAllAsync(IReadOnlyList<string[]> runs)
    {
        FailIfAbandoned();
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        string? originalState = Environment.GetEnvironmentVariable(StateVariable);
        string? originalConfig = Environment.GetEnvironmentVariable(ConfigVariable);
        await using StringWriter capturedOut = new() { NewLine = "\n" };
        await using StringWriter capturedError = new() { NewLine = "\n" };
        await using TextWriter sharedOut = TextWriter.Synchronized(capturedOut);
        await using TextWriter sharedError = TextWriter.Synchronized(capturedError);
        try
        {
            Console.SetOut(sharedOut);
            Console.SetError(sharedError);
            Environment.SetEnvironmentVariable(StateVariable, StateRoot);
            Environment.SetEnvironmentVariable(ConfigVariable, ConfigPath);
            List<Task<int>> started = [];
            foreach (string[] arguments in runs)
            {
                started.Add(Task.Factory.StartNew(() => Program.Run(arguments), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            }

            int[] codes = await Task.WhenAll(started);
            return (codes, capturedOut.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), capturedError.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(StateVariable, originalState);
            Environment.SetEnvironmentVariable(ConfigVariable, originalConfig);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    // Fails the test when a run of the entry point did not return: the console and the environment are not this
    // run's to redirect.
    private static void FailIfAbandoned()
    {
        if (Volatile.Read(ref _abandonedBy) is not { } test)
        {
            return;
        }

        Assert.Fail("a run of uicheck in " + test + " did not return and still holds the console: no run of uicheck in this process can be trusted");
    }
}
