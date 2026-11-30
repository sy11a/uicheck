namespace Uicheck.Cli.Tests;

// The runs of the entry point in this process: the console and both environment variables redirected, and restored
// afterwards. The console and the environment are process-wide: the tests that use it are in the "console"
// collection and run one at a time.
internal sealed partial class CliSandbox
{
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

    // Several runs of the entry point at once, each on its own thread, with the console and the environment redirected
    // once around them all: their exit codes in the order given, and the lines they wrote, whole but interleaved.
    public async Task<(int[] ExitCodes, string[] Lines, string Error)> RunAllAsync(IReadOnlyList<string[]> runs)
    {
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
}
