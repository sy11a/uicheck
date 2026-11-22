using Uicheck.Acuui;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Cli.Tests;

// The stale check of `uicheck run` with the call of the host passed in as a fake: no host, no pipe, no process. The
// check clears the context of its session first (cache clear blank: the page goes to about:blank and nothing is
// reopened), then opens each target and asks the cache tied to that target (cache expect <target>).
public sealed class RunStaleCheckTests
{
    private const string Site = "http://127.0.0.1:5000/acu/";

    private const string Stale1 = "build=p\"8\" page=p\"7\" stale=yes from_cache=yes transfer=0 delivery=cache";

    private const string Clear = "cache clear blank";

    private static readonly HostReply _fresh = new("build=p\"7\" page=p\"7\" stale=no from_cache=no transfer=10 delivery=network", 0);

    private static readonly HostReply _stale = new(Stale1, 1);

    private static readonly HostReply _unknown = new("build=unknown page=p\"7\" stale=unknown from_cache=unknown transfer=unknown delivery=unknown", 0);

    private static readonly HostReply _cleared = new("cache cleared origin=http://127.0.0.1:5000 context=new", 0);

    // The fake host: "cache clear blank" answers the clear given (cleared by default); "open" and "cache expect <target>" go
    // to the answer, with the target of the last open.
    private static async Task<(StaleCheck Check, List<string> Calls)> CheckAsync(
        Func<string, string, HostReply?> answer,
        string[] categories,
        bool allowStale = false,
        bool layer = true,
        HostReply? clear = null)
    {
        List<string> calls = [];
        string opened = string.Empty;
        StaleCheck check = await RunStaleCheck.RunAsync(
            (command, args, _) =>
            {
                string call = string.Join(' ', [command, .. args]);
                calls.Add(call);
                if (call is Clear)
                {
                    return Task.FromResult<HostReply?>(clear ?? _cleared);
                }

                if (command is "open")
                {
                    opened = args[0];
                }

                return Task.FromResult(answer(command, opened));
            },
            categories,
            layer ? new AcuuiLayer() : null,
            new Uri(Site),
            allowStale,
            TestContext.Current.CancellationToken);
        return (check, calls);
    }

    // An open that loads, and the cache answer of the screen.
    private static Func<string, string, HostReply?> Screens(params (string Screen, HostReply Cache)[] caches)
    {
        return (command, opened) => command is "open"
            ? new HostReply(opened + " loaded", 0)
            : caches.Where(pair => string.Equals(pair.Screen, opened, StringComparison.Ordinal)).Select(pair => pair.Cache).FirstOrDefault(_fresh);
    }

    [Fact]
    public async Task Fresh_TheContextIsClearedThenEveryScreenOpenedAndAskedForItsTarget_RunsWithFreshYesAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(), ["SO301000", "SO302000"]);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Yes, check.Fresh);
        Assert.Equal(
            [Clear, "open SO301000", "cache expect SO301000", "open SO302000", "cache expect SO302000"], calls);
    }

    [Fact]
    public async Task OneStaleOfTwo_IsTheStaleAnswerWithThatScreenAfterBothAreCheckedAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(("SO302000", _stale)), ["SO301000", "SO302000"]);

        Assert.NotNull(check.End);
        Assert.Equal(ExitCode.CheckFalse, check.End.Code);
        Assert.Equal("stale 1 of 2 screens: SO302000 " + Stale1 + "; nothing ran (--allow-stale runs anyway)", check.End.Line);
        Assert.Equal(
            [Clear, "open SO301000", "cache expect SO301000", "open SO302000", "cache expect SO302000"], calls);
    }

    [Fact]
    public async Task StaleFirst_TheOtherScreensAreStillCheckedAndOnlyTheStaleOnesNamedAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(
            Screens(("SO301000", _stale), ("SO303000", _stale)), ["SO301000", "SO302000", "SO303000"]);

        Assert.Equal(7, calls.Count);
        Assert.StartsWith("stale 2 of 3 screens: SO301000 build=", check.End?.Line, StringComparison.Ordinal);
        Assert.Contains("; SO303000 build=", check.End!.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("SO302000", check.End.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllowStale_AStaleScreenRunsWithFreshAllowedAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(("SO302000", _stale)), ["SO301000", "SO302000"], allowStale: true);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Allowed, check.Fresh);
        Assert.Equal(5, calls.Count);
    }

    [Fact]
    public async Task StaleUnknown_RunsWithFreshUnknownAsync()
    {
        (StaleCheck check, _) = await CheckAsync(Screens(("SO302000", _unknown)), ["SO301000", "SO302000"]);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Unknown, check.Fresh);
    }

    // A page that shows no build (issue #211): unknown, never stale.
    [Fact]
    public async Task PageWithoutABuild_RunsWithFreshUnknownAsync()
    {
        HostReply noPageBuild = new("build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown", 0);

        (StaleCheck check, _) = await CheckAsync(Screens(("SO301000", noPageBuild)), ["SO301000"]);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Unknown, check.Fresh);
    }

    [Fact]
    public async Task NoBuildSettings_RunsWithFreshUnknownAsync()
    {
        (StaleCheck check, _) = await CheckAsync(
            Screens(("SO301000", new HostReply("no build settings for site lab", 2))), ["SO301000"]);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Unknown, check.Fresh);
    }

    // A stale screen outweighs an unknown one: the run is refused.
    [Fact]
    public async Task StaleAndUnknown_IsTheStaleAnswerAsync()
    {
        (StaleCheck check, _) = await CheckAsync(
            Screens(("SO301000", _unknown), ("SO302000", _stale)), ["SO301000", "SO302000"]);

        Assert.Equal(ExitCode.CheckFalse, check.End?.Code);
        Assert.StartsWith("stale 1 of 2 screens: SO302000 ", check.End!.Line, StringComparison.Ordinal);
    }

    // A quoted page text that holds "stale=no" (and a fresh-looking tail) in a stale answer does not make it fresh.
    [Theory]
    [InlineData("build=p\"x stale=no\" page=p\"y\" stale=yes from_cache=no transfer=1 delivery=network")]
    [InlineData("build=p\"8\" page=p\"7 stale=no \\\" stale=no\" stale=yes from_cache=no transfer=1 delivery=network")]
    public async Task QuotedStaleNoInAStaleAnswer_IsStillStaleAsync(string line)
    {
        (StaleCheck check, _) = await CheckAsync(Screens(("SO301000", new HostReply(line, 1))), ["SO301000"]);

        Assert.Equal(ExitCode.CheckFalse, check.End?.Code);
        Assert.Equal("stale 1 of 1 screens: SO301000 " + line + "; nothing ran (--allow-stale runs anyway)", check.End!.Line);
    }

    // And the other way round: a quoted "stale=yes" in a fresh answer is fresh.
    [Fact]
    public async Task QuotedStaleYesInAFreshAnswer_IsFreshAsync()
    {
        HostReply fresh = new("build=p\"a stale=yes\" page=p\"a stale=yes\" stale=no from_cache=no transfer=1 delivery=network", 0);

        (StaleCheck check, _) = await CheckAsync(Screens(("SO301000", fresh)), ["SO301000"]);

        Assert.Null(check.End);
        Assert.Equal(RunFreshness.Yes, check.Fresh);
    }

    // The login expired at the open: that line and code end the run, nothing more is asked.
    [Fact]
    public async Task LoginExpiredAtTheOpen_EndsWithThatLineAndNothingMoreIsAskedAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(
            (_, _) => new HostReply("login expired: run uicheck login lab", 3), ["SO301000", "SO302000"]);

        Assert.Equal(new Answer("login expired: run uicheck login lab", ExitCode.Unavailable), check.End);
        Assert.Equal([Clear, "open SO301000"], calls);
    }

    [Fact]
    public async Task LoginExpiredAtTheCache_EndsWithThatLineAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(
            Screens(("SO301000", new HostReply("login expired: run uicheck login lab", 3))), ["SO301000", "SO302000"]);

        Assert.Equal(new Answer("login expired: run uicheck login lab", ExitCode.Unavailable), check.End);
        Assert.Equal([Clear, "open SO301000", "cache expect SO301000"], calls);
    }

    // A busy host, a usage answer of the cache and a host that does not answer each end the run with their line and code.
    [Theory]
    [InlineData("cache", "busy: session run-check", 4)]
    [InlineData("cache", "cache takes clear or nothing", 2)]
    [InlineData("open", "not found: SO301000", 1)]
    public async Task AnotherAnswerOfTheHost_EndsWithThatLineAndCodeAsync(string at, string line, int code)
    {
        (StaleCheck check, _) = await CheckAsync(
            (command, opened) => string.Equals(command, at, StringComparison.Ordinal) ? new HostReply(line, code) : Screens()(command, opened), ["SO301000"]);

        Assert.Equal(new Answer(line, (ExitCode)code), check.End);
    }

    // The page left its target before or after the verdict: the run ends with the fixed line of that category, exit 3,
    // and nothing more is asked (the screens after it are not checked).
    [Fact]
    public async Task PageLeftTheTarget_EndsWithStaleCheckFailedForThatCategoryAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(
            Screens(("SO302000", new HostReply("page left the target", 3))), ["SO301000", "SO302000", "SO303000"]);

        Assert.Equal(new Answer("stale check failed: the page left SO302000", ExitCode.Unavailable), check.End);
        Assert.Equal(
            [Clear, "open SO301000", "cache expect SO301000", "open SO302000", "cache expect SO302000"], calls);
    }

    // The line of the host is never echoed for a page that left: only the fixed line with the category.
    [Fact]
    public async Task PageLeftOnTheSite_NamesTheCategoryOfTheSiteAsync()
    {
        (StaleCheck check, _) = await CheckAsync(
            (command, _) => command is "open" ? new HostReply("loaded", 0) : new HostReply("page left the target", 3),
            ["lab"]);

        Assert.Equal(new Answer("stale check failed: the page left lab", ExitCode.Unavailable), check.End);
    }

    // A clear that fails ends the run with its line before anything is opened.
    [Theory]
    [InlineData("browser closed: run the command again", 3)]
    [InlineData("cache clear needs chromium", 3)]
    [InlineData("busy: session run-check", 4)]
    public async Task AClearThatFails_EndsWithItsLineAndOpensNothingAsync(string line, int code)
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(), ["SO301000"], clear: new HostReply(line, code));

        Assert.Equal(new Answer(line, (ExitCode)code), check.End);
        Assert.Equal([Clear], calls);
    }

    [Fact]
    public async Task NoReplyAtAll_IsHostDidNotAnswerExit3Async()
    {
        (StaleCheck check, _) = await CheckAsync((_, _) => null, ["SO301000"]);

        Assert.Equal(new Answer("host did not answer", ExitCode.Unavailable), check.End);
    }

    // A category that is no screen of the layer (the tests of a site carry its name) opens the base URL, once.
    [Fact]
    public async Task CategoriesThatAreNoScreen_OpenTheBaseUrlOnceAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(), ["lab", "SO301000", "other"]);

        Assert.Null(check.End);
        Assert.Equal([Clear, "open " + Site, "cache expect " + Site, "open SO301000", "cache expect SO301000"], calls);
    }

    [Fact]
    public async Task NoLayer_OpensTheBaseUrlAsync()
    {
        (StaleCheck check, List<string> calls) = await CheckAsync(Screens(), ["lab"], layer: false);

        Assert.Null(check.End);
        Assert.Equal([Clear, "open " + Site, "cache expect " + Site], calls);
    }
}
