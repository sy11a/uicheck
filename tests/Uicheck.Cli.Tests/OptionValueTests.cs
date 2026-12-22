using Xunit;

namespace Uicheck.Cli.Tests;

// A value-taking option whose value starts with the dashes of an option is refused with what the option takes, exit 2:
// the word is never read as the value, so the option it names is not lost.
[Collection("console")]
public sealed class OptionValueTests
{
    [Theory]
    [InlineData("--site needs a site name", "--site", "--session", "x")]
    [InlineData("--session needs a session name", "--session", "--site", "s")]
    [InlineData("--context needs an address", "shot", "a", "--context=--site")]
    [InlineData("--context needs an address", "shot", "a", "--context", "--bogus")]
    [InlineData("--tolerance needs a tolerance of 0-255", "diff-shot", "a", "b", "--tolerance", "--site", "s")]
    [InlineData("--dir needs a directory", "skill", "install", "--claude", "--dir", "--force")]
    [InlineData("--block needs a path", "skill", "install", "--block", "--force")]
    [InlineData("--steps needs a range", "park", "j", "--steps", "--name", "X")]
    [InlineData("--name needs a test name", "park", "j", "--name", "--steps", "1-2")]
    [InlineData("--screens needs a comma list of screens", "run", "--screens", "--all")]
    [InlineData("--download-host needs a host", "install-browsers", "--download-host", "--site", "s")]
    [InlineData("--from needs a step", "plan", "run", "f", "--from", "--ctrf", "x")]
    [InlineData("--ctrf needs a path", "plan", "run", "f", "--ctrf", "--from", "s1")]
    [InlineData("--md needs a path", "journal", "export", "--md", "--plan", "p")]
    [InlineData("--md needs a path", "check", "report", "x", "--md", "--lint")]
    [InlineData("--plan needs a path", "journal", "export", "--md", "x", "--plan", "--from-mark", "1")]
    public void Run_AnOptionWordForAValue_IsRefusedNamingWhatTheOptionTakes(string line, params string[] args)
    {
        using CliSandbox sandbox = new();

        (int code, string output, string error) = sandbox.Run(args);

        Assert.Equal((2, string.Empty, line + "\n"), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // The site after the option of the ancestor is the site the command goes to: its host refuses the option that names
    // no address, before the padding is judged.
    [Theory]
    [InlineData("shot a --context --site lab")]
    [InlineData("shot a --site lab --context")]
    [InlineData("shot a --context --pad 20 --site lab")]
    public async Task Run_AShotWithAContextThatNamesNoAddress_IsRefusedByTheHostOfTheSiteAsync(string command)
    {
        using CliSandbox sandbox = new();
        await using FakeHost host = await StartLabAsync(sandbox);

        (int code, string output, _) = sandbox.Run(command.Split(' '));

        Assert.Equal((2, "--context needs an address\n"), (code, output));
        Assert.StartsWith("default shot a --context ", Assert.Single(host.Requests), StringComparison.Ordinal);
    }

    // A real address passes the refusal: the command goes on to the browser, which this host does not have.
    [Fact]
    public async Task Run_AShotWithAnAddressForItsContext_IsNotRefusedAsAUsageErrorAsync()
    {
        using CliSandbox sandbox = new();
        await using FakeHost host = await StartLabAsync(sandbox);

        (int code, string output, _) = sandbox.Run("shot", "a", "--context", "css:.box", "--site", "lab");

        Assert.NotEqual(2, code);
        Assert.DoesNotContain("--context", output, StringComparison.Ordinal);
        Assert.Equal("default shot a --context css:.box", Assert.Single(host.Requests));
    }

    private static async Task<FakeHost> StartLabAsync(CliSandbox sandbox)
    {
        sandbox.WriteSites(
            """{ "sites": { "lab": { "baseUrl": "http://127.0.0.1:5000/", "loginProbe": { "url": "http://127.0.0.1:5000/p", "selector": "#x" } } } }""");
        sandbox.MakeStateDirectory("lab");
        FakeHost host = await FakeHost.StartAsync(sandbox.StateOf("lab"), "lab");
        return host;
    }
}
