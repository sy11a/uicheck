using Xunit;

namespace Uicheck.Cli.Tests;

// --within of find and get on the command line: a value that is no seconds of a read (0, above 30, junk) is a usage error
// of the command line, exit 2, before any host is looked for; and a do refuses up front a step with more words than its
// command takes, before the first step runs.
[Collection("console")]
public sealed class WithinOptionTests
{
    [Theory]
    [InlineData("find", "0")]
    [InlineData("find", "31")]
    [InlineData("find", "junk")]
    [InlineData("find", "-1")]
    [InlineData("get", "0")]
    [InlineData("get", "31")]
    [InlineData("get", "junk")]
    [InlineData("get", "30.5")]
    public void Run_AWithinThatIsNoSecondsOfARead_IsAUsageErrorAndStartsNoHost(string command, string seconds)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run(command, "css:#x", "--within", seconds);

        Assert.Equal(2, code);
        Assert.Contains("--within takes seconds above 0 and at most 30", output + error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_ADoStepWithMoreWordsThanTheCommandTakes_IsRefusedBeforeTheFirstStepRuns()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("do", "act css:.a .b", "mark");

        Assert.Equal((2, "bad step 1: act takes one argument\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Theory]
    [InlineData("get css:.a .b", "get takes one argument")]
    [InlineData("shot css:.a .b", "shot takes one argument")]
    [InlineData("set css:.a b c", "set takes two arguments")]
    [InlineData("press Enter css:.a .b", "press takes a key and maybe an address")]
    public void Run_ADoStepOfAnElementCommandWithOneWordTooMany_IsRefusedNamingTheCommand(string step, string line)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("do", "mark", step);

        Assert.Equal((2, "bad step 2: " + line + "\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // The option pair a step forwards is read out before the count: a well-formed pair is no argument.
    [Fact]
    public void Run_ADoStepWithAWellFormedWithinPair_IsNotRefusedByTheCountOfItsWords()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string _) = sandbox.Run("do", "get css:.a --within 2", "get css:.a b");

        Assert.Equal((2, "bad step 2: get takes one argument\n"), (code, output));
    }

    // A pair with a value the command line refuses is no pair: the step is refused as a bad one by the parser.
    [Theory]
    [InlineData("0")]
    [InlineData("31")]
    [InlineData("junk")]
    public void Run_ADoStepWithAMalformedWithinPair_IsRefusedAsBadArguments(string seconds)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string _) = sandbox.Run("do", "get css:.a --within " + seconds);

        Assert.Equal((2, "bad step 1: bad arguments\n"), (code, output));
    }
}
