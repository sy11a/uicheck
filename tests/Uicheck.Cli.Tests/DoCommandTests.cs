using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck do`: the split of a step, and the checks of every step before the first one runs. A refused do starts no
// host: it never reaches the state directory, so the root of the state is not even made.
[Collection("console")]
public sealed class DoCommandTests
{
    private const string NotBrowser =
        "not a browser command (open get set act press hover tab tabs frame frames dialog mark find tree net errors cache shot map)";

    // The rows of the split: the step, the count of its words, and the words joined by "|".
    [Theory]
    [InlineData("get css:#x", 2, "get|css:#x")]
    [InlineData("set 'a b' c", 3, "set|a b|c")]
    [InlineData("set 'a \\\" b'", 2, "set|a \\\" b")]
    [InlineData("set \"a \\\"q\\\" \\\\ z\"", 2, "set|a \"q\" \\ z")]
    [InlineData("set \"a\\nb\"", 2, "set|a\\nb")]
    [InlineData("set a\\ b \\'c", 3, "set|a b|'c")]
    [InlineData("a'b c'd", 1, "ab cd")]
    [InlineData("x\"y\"'z'", 1, "xyz")]
    [InlineData("get ''", 2, "get|")]
    [InlineData("  get \t  a   b  ", 3, "get|a|b")]
    [InlineData("a\\", 1, "a\\")]
    [InlineData("", 0, "")]
    [InlineData("   ", 0, "")]
    public void Split_Step_GivesItsWords(string step, int count, string joined)
    {
        string[]? words = DoCommand.Split(step);

        Assert.NotNull(words);
        Assert.Equal((count, joined), (words.Length, string.Join('|', words)));
    }

    [Theory]
    [InlineData("get 'a")]
    [InlineData("get \"a")]
    [InlineData("get \"a\\\"")]
    [InlineData("get 'a'b'")]
    [InlineData("'")]
    public void Split_UnbalancedQuote_IsNull(string step) =>
        Assert.Null(DoCommand.Split(step));

    [Fact]
    public void Run_NoStep_ReturnsUsageAndRunsNothing()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("do");

        Assert.Equal((2, "do takes 1 to 20 steps\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    [Fact]
    public void Run_TwentyOneSteps_ReturnsUsageAndRunsNothing()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run(["do", .. Enumerable.Repeat("mark", 21)]);

        Assert.Equal((2, "do takes 1 to 20 steps\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // The bad step is the second one: the line names it by its number, and its text (with the word "secret7") never
    // reaches the console.
    [Theory]
    [InlineData("", NotBrowser)]
    [InlineData("   ", NotBrowser)]
    [InlineData("run --screens secret7", NotBrowser)]
    [InlineData("park secret7 --name A", NotBrowser)]
    [InlineData("stop secret7", NotBrowser)]
    [InlineData("ping secret7", NotBrowser)]
    [InlineData("do 'mark secret7'", NotBrowser)]
    [InlineData("login secret7", NotBrowser)]
    [InlineData("more 1 secret7", NotBrowser)]
    [InlineData("--site secret7 get a", NotBrowser)]
    [InlineData("get 'secret7", "unbalanced quote")]
    [InlineData("get \"secret7", "unbalanced quote")]
    [InlineData("get secret7 --site x", "bad arguments")]
    [InlineData("get secret7 --session x", "bad arguments")]
    [InlineData("get secret7 --help", "bad arguments")]
    [InlineData("mark secret7", "bad arguments")]
    [InlineData("tree secret7 --depth deep", "bad arguments")]
    public void Run_BadSecondStep_ReturnsUsageNamingItsNumberAndRunsNothing(string step, string reason)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run("do", "open /", step, "mark");

        Assert.Equal((2, "bad step 2: " + reason + "\n", string.Empty), (code, output, error));
        Assert.DoesNotContain("secret7", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // Twenty steps pass the count, and every step is checked before any runs: a bad last step stops a do whose
    // nineteen first steps are good, and nothing runs.
    [Fact]
    public void Run_TwentyStepsWithABadLastOne_ReturnsUsageAndRunsNothing()
    {
        using CliSandbox sandbox = new();

        (int code, string output, string _) = sandbox.Run(["do", .. Enumerable.Repeat("mark", 19), "stop"]);

        Assert.Equal((2, "bad step 20: " + NotBrowser + "\n"), (code, output));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }
}
