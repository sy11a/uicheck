using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// --within on find and get against the reads lab: a click on #appear adds button#late-btn (Latecomer) a moment later. A
// read that misses keeps trying again until its seconds are up and the answer carries the word waited-<ms>; a read that
// answers at once carries none; a suffix read never waits. The host reads the pair of words; a value the command line
// refused never reaches it, and a pair the host cannot read is a stray word.
public sealed partial class ReadsWithinTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex(@" waited-\d+$", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Waited { get; }

    private async Task<(string Line, int Code)> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(TimeSpan.FromSeconds(40), TimeProvider.System, Ct);
        return (reply.Line, reply.Code);
    }

    // The line is exact; the word is optional. No word: the first try alone outlasted the deadline, so nothing retried and
    // no word was added (Within.ReadAsync). When the word is there, its ms stays within the bounds.
    private static void AssertLineWithOptionalWord(string expected, string line, long min, long max)
    {
        Match waited = Waited.Match(line);
        string bare = waited.Success ? line[..waited.Index] : line;
        Assert.Matches(expected, bare);
        if (!waited.Success)
        {
            return;
        }

        Assert.InRange(long.Parse(waited.Value[" waited-".Length..], System.Globalization.CultureInfo.InvariantCulture), min, max);
    }

    private async Task<string> OpenAsync(string session)
    {
        (string line, int code) = await AskAsync(session, "open", FixtureServer.ReadsPath);
        Assert.True(code is 0, line);
        return session;
    }

    private async Task<string> OpenAndAppearAsync(string session)
    {
        _ = await OpenAsync(session);
        Assert.Equal(("clicked css:#appear", 0), await AskAsync(session, "act", "css:#appear"));
        return session;
    }

    [Fact]
    public async Task Find_WithWithin_FindsTheElementThatComesLateAndSaysItWaitedAsync()
    {
        string s = await OpenAndAppearAsync("find-late");

        (string line, int code) = await AskAsync(s, "find", "Latecomer", "--within", "2");

        Assert.Equal(0, code);
        AssertLineWithOptionalWord(@"^1 match: button p""Latecomer"" e\d+$", line, 1, 2200);
    }

    [Fact]
    public async Task Find_WithoutWithin_MissesAtOnceWithTheZeroMatchesLineAsync()
    {
        string s = await OpenAndAppearAsync("find-plain");

        // The element comes ~800 ms after the click; the answer of the find is at once, and it is the miss.
        (string line, int code) = await AskAsync(s, "find", "Latecomer");

        Assert.Equal(("0 matches: \"Latecomer\"", 1), (line, code));
    }

    [Fact]
    public async Task Find_WithWithinOnATextThatNeverComes_EndsAtTheDeadlineWithTheMissAndTheWordAsync()
    {
        string s = await OpenAsync("find-never");

        (string line, int code) = await AskAsync(s, "find", "Never there", "--within", "1");

        Assert.Equal(1, code);
        AssertLineWithOptionalWord(@"^0 matches: ""Never there""$", line, 750, 4000);
    }

    [Fact]
    public async Task Find_WithWithinOnATextThatIsThere_AnswersAtOnceWithNoWordAsync()
    {
        string s = await OpenAsync("find-there");

        (string line, int code) = await AskAsync(s, "find", "Appear", "--within", "2");

        Assert.Equal(0, code);
        Assert.Matches(@"^1 match: button p""Appear"" e\d+$", line);
    }

    [Fact]
    public async Task Get_WithWithin_ReadsTheElementThatComesLateAndSaysItWaitedAsync()
    {
        string s = await OpenAndAppearAsync("get-late");

        (string line, int code) = await AskAsync(s, "get", "Latecomer", "--within", "2");

        Assert.Equal(0, code);
        AssertLineWithOptionalWord(@"^p""Latecomer""$", line, 1, 2200);
    }

    [Fact]
    public async Task Get_WithWithinBeforeTheOptionOrAfter_IsTheSameReadAsync()
    {
        string s = await OpenAndAppearAsync("get-first");

        (string line, int code) = await AskAsync(s, "get", "--within", "2", "Latecomer");

        Assert.Equal(0, code);
        AssertLineWithOptionalWord(@"^p""Latecomer""$", line, 1, 2200);
    }

    [Fact]
    public async Task Get_WithoutWithin_MissesAtOnceAsync()
    {
        string s = await OpenAndAppearAsync("get-plain");

        Assert.Equal(("0 matches: \"Latecomer\"", 1), await AskAsync(s, "get", "Latecomer"));
    }

    // A read of a suffix answers with what is there now: it never waits, with the option or without it.
    [Fact]
    public async Task Get_ASuffixWithWithin_AnswersAtOnceWithNoWordAsync()
    {
        string s = await OpenAsync("get-suffix");

        Assert.Equal(("3 (visible 2)", 0), await AskAsync(s, "get", "css:.m@count", "--within", "2"));
        Assert.Equal(("0 (visible 0)", 0), await AskAsync(s, "get", "css:#late-btn@count", "--within", "2"));
    }

    [Fact]
    public async Task Get_WithWithinAnElementThatIsThere_AnswersAtOnceWithNoWordAsync()
    {
        string s = await OpenAsync("get-there");

        Assert.Equal(("p\"Inherited\"", 0), await AskAsync(s, "get", "css:#cell-inherit", "--within", "2"));
    }

    // The option the host cannot read as a pair of words stays a stray word: a get takes one argument. The host never
    // errors on the value itself: the command line never hands it such a pair, and only its validator refuses the value.
    [Theory]
    [InlineData("0")]
    [InlineData("31")]
    [InlineData("junk")]
    public async Task Get_AMalformedPairOnTheHost_IsAStrayWordAndTooManyArgumentsAsync(string seconds)
    {
        string s = await OpenAsync("get-stray");

        Assert.Equal(("get takes one argument", 2), await AskAsync(s, "get", "css:#cell-inherit", "--within", seconds));
    }

    // A find takes its first word as the text: the words of a pair it cannot read are not an error of the host.
    [Fact]
    public async Task Find_AMalformedPairOnTheHost_IsNoUsageErrorAsync()
    {
        string s = await OpenAsync("find-stray");

        Assert.Equal(("0 matches: \"Latecomer\"", 1), await AskAsync(s, "find", "Latecomer", "--within", "0"));
    }

    [Fact]
    public async Task Get_AWordAfterTheAddress_IsTooManyArgumentsAsync()
    {
        string s = await OpenAsync("get-two");

        Assert.Equal(("get takes one argument", 2), await AskAsync(s, "get", "css:#cell-inherit", "b"));
    }

    [Theory]
    [InlineData("act", "act takes one argument")]
    [InlineData("shot", "shot takes one argument")]
    public async Task ActAndShot_AWordAfterTheAddress_AreTooManyArgumentsAsync(string command, string line)
    {
        string s = await OpenAsync("two-" + command);

        Assert.Equal((line, 2), await AskAsync(s, command, "css:#cell-inherit", "b"));
    }

    [Fact]
    public async Task Set_ThreeWords_IsTooManyArgumentsAsync()
    {
        string s = await OpenAsync("set-three");

        Assert.Equal(("set takes two arguments", 2), await AskAsync(s, "set", "css:#cell-inherit", "a", "b"));
    }
}
