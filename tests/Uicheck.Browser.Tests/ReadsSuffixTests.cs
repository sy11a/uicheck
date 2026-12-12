using System.Diagnostics;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The suffixes of an address of the core (@count, @box, @style:p1,p2) against the reads lab of the fixture: where the @
// splits and where it is part of the address, the answers of the three reads, and the refusals (a suffix on a command
// that is not a read, a suffix the grammar does not know). Each test opens the lab afresh in its own session.
public sealed class ReadsSuffixTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab = fixture.Lab;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(string Line, int Code)> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command).WaitAsync(TimeSpan.FromSeconds(40), TimeProvider.System, Ct);
        return (reply.Line, reply.Code);
    }

    private async Task<string> OpenAsync(string session)
    {
        (string line, int code) = await AskAsync(session, "open", FixtureServer.ReadsPath);
        Assert.True(code is 0, line);
        return session;
    }

    [Theory]
    [InlineData("css:#cell-inherit@style:font-size", "font-size: 16px")]
    [InlineData("css:#cell-styled@style:font-size", "font-size: 14px")]
    [InlineData("css:#cell-styled@style:font-size,display", "font-size: 14px; display: table-cell")]
    [InlineData("css:#cell-inherit@style:no-such-prop", "no-such-prop: ")]
    public async Task Get_AStyleSuffix_AnswersTheComputedValuesAsIsAsync(string address, string line)
    {
        string s = await OpenAsync("style");

        Assert.Equal((line, 0), await AskAsync(s, "get", address));
    }

    [Fact]
    public async Task Get_AStyleSuffixOfEightProperties_AnswersEightAsync()
    {
        string s = await OpenAsync("style8");

        (string line, int code) = await AskAsync(
            s, "get", "css:#cell-inherit@style:color,display,font-size,font-weight,height,margin-top,width,visibility");

        Assert.Equal(0, code);
        Assert.Equal(8, line.Split("; ").Length);
        Assert.StartsWith("color: ", line, StringComparison.Ordinal);
        Assert.EndsWith("; visibility: visible", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_ABoxSuffix_AnswersWholePixelsAsync()
    {
        string s = await OpenAsync("box");

        (string line, int code) = await AskAsync(s, "get", "css:#row@box");

        Assert.Equal(0, code);
        Assert.Matches(@"^box x=\d+ y=\d+ w=\d+ h=30$", line);
    }

    [Fact]
    public async Task Get_ABoxSuffixOfAHiddenElement_IsBoxHidden_Exit1Async()
    {
        string s = await OpenAsync("box-hidden");

        Assert.Equal(("box hidden", 1), await AskAsync(s, "get", "css:#hidden-el@box"));
    }

    // An absent element is not found after the usual wait, which is not the hidden box.
    [Fact]
    public async Task Get_ABoxSuffixOfAnAbsentElement_IsNotFound_Exit1Async()
    {
        string s = await OpenAsync("box-absent");

        Assert.Equal(("not found: css:#nope@box", 1), await AskAsync(s, "get", "css:#nope@box"));
    }

    [Fact]
    public async Task Get_ACountSuffix_AnswersTheMatchesAndTheVisibleOnesWithNoNoteAsync()
    {
        string s = await OpenAsync("count");

        Assert.Equal(("3 (visible 2)", 0), await AskAsync(s, "get", "css:.m@count"));
        Assert.Equal(("1 (visible 1)", 0), await AskAsync(s, "get", "css:#row@count"));
        Assert.Equal(("1 (visible 0)", 0), await AskAsync(s, "get", "css:#hidden-el@count"));
    }

    // A zero count is data: it answers at once, with no wait for an element (the wait of an element is 5 s).
    [Fact]
    public async Task Get_ACountSuffixOfNothing_IsZeroAtOnce_Exit0Async()
    {
        string s = await OpenAsync("count-zero");
        long began = Stopwatch.GetTimestamp();

        (string line, int code) = await AskAsync(s, "get", "css:.nothing@count");

        Assert.Equal(("0 (visible 0)", 0), (line, code));
        Assert.True(Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(4), "the count of nothing waited for an element");
    }

    [Fact]
    public async Task Get_ABoxOrStyleSuffixOfSeveralElements_NamesTheFirstOneAsync()
    {
        string s = await OpenAsync("several");

        Assert.Equal(("display: list-item (1 of 3)", 0), await AskAsync(s, "get", "css:.m@style:display"));
        (string box, int code) = await AskAsync(s, "get", "css:.m@box");
        Assert.Equal(0, code);
        Assert.Matches(@"^box x=\d+ y=\d+ w=\d+ h=\d+ \(1 of 3\)$", box);
    }

    // The @ inside quotes, inside brackets, or in an id is part of the address; the last @ that starts a suffix in full
    // splits.
    [Theory]
    [InlineData("css:.k[data-k='a@b']@count", "1 (visible 1)")]
    [InlineData("css:.k[data-k=\"a@b\"]@count", "1 (visible 1)")]
    [InlineData("css:button:has-text('a@b')@count", "1 (visible 1)")]
    [InlineData("css:button:has-text(\"a@b\")@count", "1 (visible 1)")]
    [InlineData("role:button[name=\"a@b\"]@count", "1 (visible 1)")]
    [InlineData("testid:a@b@count", "1 (visible 1)")]
    [InlineData("testid:a@count", "0 (visible 0)")]
    public async Task Get_AnAtInsideTheAddress_IsPartOfItAndTheLastCleanOneSplitsAsync(string address, string line)
    {
        string s = await OpenAsync("quoting");

        Assert.Equal((line, 0), await AskAsync(s, "get", address));
    }

    // Inside a quote a backslash escapes the next symbol: the escaped quote does not close the string, so the @count in
    // it is no split; the string closes at the real quote and the @count after it splits.
    [Fact]
    public async Task Get_AnEscapedQuoteInAString_KeepsTheAtInsideAndSplitsTheOneAfterItAsync()
    {
        string s = await OpenAsync("escaped");

        Assert.Equal(("p\"Titled\"", 0), await AskAsync(s, "get", "css:[title=\"a\\\"@count\"]"));
        Assert.Equal(("1 (visible 1)", 0), await AskAsync(s, "get", "css:[title=\"a\\\"b\"]@count"));
    }

    // Outside a quote a backslash is an ordinary symbol: the escaped @ is an outside @ whose word is no suffix.
    [Fact]
    public async Task Get_AnEscapedAtOutsideAQuote_IsABadSuffix_Exit2Async()
    {
        string s = await OpenAsync("escaped-at");

        Assert.Equal(("bad suffix: css:#a\\@b", 2), await AskAsync(s, "get", "css:#a\\@b"));
    }

    // A lone backslash at the end: outside a quote it turns nothing, so the word after the @ is `count\`, no suffix.
    [Fact]
    public async Task Get_ALoneBackslashAtTheEndOutsideAQuote_TurnsNothing_IsABadSuffixAsync()
    {
        string s = await OpenAsync("lone-outside");

        Assert.Equal(("bad suffix: css:.m@count\\", 2), await AskAsync(s, "get", "css:.m@count\\"));
    }

    // A lone backslash at the end inside a quote leaves the quote open: the @count in it is no split.
    [Fact]
    public async Task Get_ALoneBackslashAtTheEndInsideAQuote_LeavesTheQuoteOpenAsync()
    {
        string s = await OpenAsync("lone-inside");

        Assert.Equal(("bad selector: css:[title=\"a@count\\", 2), await AskAsync(s, "get", "css:[title=\"a@count\\"));
    }

    [Theory]
    [InlineData("css:.k[data-k='a@b']", "p\"Keyed\"")]
    [InlineData("role:button[name=\"a@b\"]", "p\"a@b\"")]
    [InlineData("testid:a@b", "p\"AtB\"")]
    [InlineData("testid:a@count@b", "p\"AtCountB\"")]
    public async Task Get_AnAtWithNoSuffixInFull_KeepsTheWholeAddressAsync(string address, string line)
    {
        string s = await OpenAsync("keeps");

        Assert.Equal((line, 0), await AskAsync(s, "get", address));
    }

    // The ref and the bare text are never split: the @ is part of the reference, or of the text of the find.
    [Fact]
    public async Task Get_ARefOrABareTextWithAnAt_IsNeverSplitAsync()
    {
        string s = await OpenAsync("never");

        Assert.Equal(("unknown ref: e12@count (run find or tree)", 2), await AskAsync(s, "get", "ref:e12@count"));
        Assert.Equal(("0 matches: \"a@count\"", 1), await AskAsync(s, "get", "a@count"));
        Assert.Equal(("0 matches: \"Ship@box\"", 1), await AskAsync(s, "get", "Ship@box"));
    }

    [Theory]
    [InlineData("css:.m@x")]
    [InlineData("css:.m@x@count")]
    [InlineData("css:.m@count@b")]
    [InlineData("css:.m@COUNT")]
    [InlineData("css:.m@countdown")]
    [InlineData("css:.m@count ")]
    [InlineData("css:.m@style:")]
    [InlineData("css:.m@style:a,")]
    [InlineData("css:.m@style:,a")]
    [InlineData("css:.m@style:a,,b")]
    [InlineData("css:.m@style:Font-Size")]
    [InlineData("css:.m@style:font_size")]
    [InlineData("css:.m@style:font-size,")]
    [InlineData("css:.m@style:a,b,c,d,e,f,g,h,i")]
    [InlineData("role:button@x")]
    [InlineData("role:button[name=\"Appear\"]@Box")]
    public async Task Get_AnUnknownSuffix_IsABadSuffix_Exit2Async(string address)
    {
        string s = await OpenAsync("bad");

        Assert.Equal(("bad suffix: " + address, 2), await AskAsync(s, "get", address));
    }

    [Theory]
    [InlineData("act", "css:#appear@count")]
    [InlineData("act", "css:#appear@box")]
    [InlineData("shot", "css:#row@count")]
    [InlineData("tree", "css:#row@box")]
    [InlineData("set", "css:#row@style:color", "x")]
    [InlineData("press", "Enter", "css:#row@box")]
    public async Task ACommandThatIsNotARead_RefusesASuffixAsync(string command, params string[] args)
    {
        string s = await OpenAsync("refuse");

        Assert.Equal(("suffixes are for reads", 2), await AskAsync(s, [command, .. args]));
    }
}
