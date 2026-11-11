using System.Globalization;
using Uicheck.Core;
using Uicheck.Core.Output;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Cli.Tests;

// The console and the environment are process-wide, so these tests run one at a time.
[Collection("console")]
public sealed class ProgramTests
{
    private const string StateVariable = "UICHECK_STATE_DIR";

    [Fact]
    public void Run_Version_ReturnsZero()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string _) = RunCaptured(state, "--version");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_Help_ReturnsZero()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string _) = RunCaptured(state, "--help");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_UnknownOption_ReturnsUsage()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string error) = RunCaptured(state, "--no-such-option");

        Assert.Equal(2, exitCode);
        _ = Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Run_UnknownCommand_ReturnsUsage()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string error) = RunCaptured(state, "frobnicate");

        Assert.Equal(2, exitCode);
        _ = Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Run_MoreWithBadOption_ReturnsUsage()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string _) = RunCaptured(state, "more", "1", "--bogus");

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void Run_MoreWithNonNumericSequence_ReturnsUsage()
    {
        using StateDirectory state = new();

        (int exitCode, string _, string _) = RunCaptured(state, "more", "abc");

        Assert.Equal(2, exitCode);
    }

    [Fact]
    public void Run_MoreOnPreparedSpill_ReturnsZeroAndOneLine()
    {
        using StateDirectory state = new();
        state.Spill("default", Items(12));

        (int exitCode, string output, string _) = RunCaptured(state, "more", "1");

        Assert.Equal(0, exitCode);
        Assert.Equal("1 lines 0-11 of 12: " + string.Join("; ", Items(12)) + "\n", output.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Run_MoreWithFrom_ReadsFromThatLine()
    {
        using StateDirectory state = new();
        state.Spill("default", Items(12));

        (int exitCode, string output, string _) = RunCaptured(state, "more", "1", "--from", "10");

        Assert.Equal(0, exitCode);
        Assert.Equal("1 lines 10-11 of 12: item11; item12", output.TrimEnd());
    }

    [Fact]
    public void Run_MoreWithMissingSequence_ReturnsUnavailable()
    {
        using StateDirectory state = new();
        state.Spill("default", Items(12));

        (int exitCode, string output, string _) = RunCaptured(state, "more", "9");

        Assert.Equal(3, exitCode);
        Assert.Equal("no output 9", output.TrimEnd());
    }

    [Fact]
    public void Run_Session_ReadsThatSessionsOutDirectory()
    {
        using StateDirectory state = new();
        state.Spill("x", Items(12));

        (int exitCode, string output, string _) = RunCaptured(state, "--session", "x", "more", "1");
        (int otherCode, string _, string _) = RunCaptured(state, "more", "1");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("1 lines 0-11 of 12: item1;", output, StringComparison.Ordinal);
        Assert.Equal(3, otherCode);
    }

    [Fact]
    public void Layers_HoldExactlyOneSiteLayer_NamedAcuui()
    {
        ISiteLayer layer = Assert.Single(Program.Layers);

        Assert.Equal("acuui", layer.Name);
    }

    private static List<string> Items(int count) =>
        [.. Enumerable.Range(1, count).Select(i => "item" + i.ToString(CultureInfo.InvariantCulture))];

    // Runs the entry point with the console and the state variable redirected, and restores both afterwards.
    private static (int ExitCode, string Out, string Error) RunCaptured(StateDirectory state, params string[] arguments)
    {
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        string? originalState = Environment.GetEnvironmentVariable(StateVariable);
        using StringWriter capturedOut = new();
        using StringWriter capturedError = new();
        try
        {
            Console.SetOut(capturedOut);
            Console.SetError(capturedError);
            Environment.SetEnvironmentVariable(StateVariable, state.Path);
            int exitCode = Program.Run(arguments);
            return (exitCode, capturedOut.ToString(), capturedError.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(StateVariable, originalState);
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    // A temp state directory, deleted on dispose.
    private sealed class StateDirectory : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "uicheck-cli-tests-" + Guid.NewGuid().ToString("N"));

        // Prepares spill 1 of a session through the writer.
        public void Spill(string session, IReadOnlyList<string> items) =>
            new AnswerWriter(System.IO.Path.Combine(Path, "out", session)).List("tree", "nodes", items);

        public void Dispose()
        {
            if (!Directory.Exists(Path))
            {
                return;
            }

            Directory.Delete(Path, recursive: true);
        }
    }
}
