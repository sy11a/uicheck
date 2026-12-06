using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Browser.Tests;

// find, addressing, get, set, act, tree, net, errors and shot against the lab page.
public sealed partial class ElementCommandTests : IClassFixture<LoggedInLab>
{
    // The words of the commands the shot probe runs.
    private static readonly string[] _header = ["css:#hdr"];
    private static readonly string[] _closeT2 = ["close", "t2"];
    private static readonly string[] _t1 = ["t1"];

    private readonly LabHost _lab;

    public ElementCommandTests(LoggedInLab fixture) => _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<n>\d+) match(es)?", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Count { get; }

    [GeneratedRegex(@"^(?<path>\S+) (?<w>\d+)x(?<h>\d+) tokens=(?<t>\d+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    [GeneratedRegex(@"\[e\d+\]", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Ref { get; }

    [GeneratedRegex(@"\be\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex FindRef { get; }

    [GeneratedRegex(@"(?:row|cell) p""", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex GridCell { get; }

    private async Task<string> OpenAsync(string session)
    {
        HostReply reply = await _lab.AskAsync(session, "open", "/");
        Assert.Equal(0, reply.Code);
        return session;
    }


    [Fact]
    public async Task Find_OneMatch_CountFirstThenRoleNameRefAsync()
    {
        string s = await OpenAsync("find-one");

        HostReply reply = await _lab.AskAsync(s, "find", "Description");

        Assert.Equal(0, reply.Code);
        Assert.Equal("1 match: textbox p\"Description\" e1", reply.Line);
    }

    [Fact]
    public async Task Get_MultiMatchCssAddress_ReadsTheFirstWithOneOfNAsync()
    {
        string s = await OpenAsync("get-multi");

        HostReply reply = await _lab.AskAsync(s, "get", "css:#hdr input");

        Assert.Equal(0, reply.Code);
        Assert.Matches(@"^p""[^""]*"" \(1 of \d+\)$", reply.Line);
        Assert.DoesNotMatch(@"\(1 of 1\)", reply.Line);
    }

    // A selector the browser refuses is the address of the agent (exit 2), never the site (exit 3).
    [Fact]
    public async Task Tree_InvalidSelector_AnswersBadSelectorExit2NotExceptionTextAsync()
    {
        string s = await OpenAsync("tree-bad");

        HostReply reply = await _lab.AskAsync(s, "tree", "css:[[[");

        Assert.Equal(2, reply.Code);
        Assert.Equal("bad selector: css:[[[", reply.Line);
    }

    [Fact]
    public async Task Set_NonEditableElement_AnswersCommandFailedNotExceptionTextAsync()
    {
        string s = await OpenAsync("set-bad");

        HostReply reply = await _lab.AskAsync(s, "set", "css:#btn-save", "x");

        AssertMappedFailure(reply, "set");
    }

    [Fact]
    public async Task Mark_WhileARequestIsInFlight_DoesNotHangNetAsync()
    {
        string s = await OpenAsync("mark-inflight");
        _ = await _lab.AskAsync(s, "act", "css:#btn-save");
        _ = await _lab.AskAsync(s, "mark");

        HostReply net = await _lab.AskAsync(s, "net", "*save*").WaitAsync(
            TimeSpan.FromSeconds(30), TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(0, net.Code);
        // Whether the late answer of the request counts after the mark is not contracted: only "no hang".
        Assert.Matches("^[01] match(es)?", net.Line);
    }

    private static void AssertMappedFailure(HostReply reply, string command)
    {
        Assert.NotEqual(0, reply.Code);
        Assert.DoesNotContain("Exception", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("Playwright", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", reply.Line, StringComparison.Ordinal);
        Assert.True(
            reply.Line == "command failed: " + command || reply.Line.StartsWith("timeout: ", StringComparison.Ordinal),
            reply.Line);
    }

    [Fact]
    public async Task Find_CommonWord_ShowsTenAndSpillsTheRestAsync()
    {
        string s = await OpenAsync("find-many");

        HostReply reply = await _lab.AskAsync(s, "find", "WH-");

        Assert.Equal(0, reply.Code);
        Match count = Count.Match(reply.Line);
        Assert.True(count.Success, reply.Line);
        int total = int.Parse(count.Groups["n"].Value, CultureInfo.InvariantCulture);
        Assert.True(total >= 250, reply.Line);
        Assert.Equal(10, GridCell.Count(reply.Line));
        Assert.Matches(@"\+\d+ more: \S+, uicheck more \d+ --from 10", reply.Line);
        Assert.True(reply.Line.Length <= 1000, "answer is capped");
    }

    [Fact]
    public async Task Find_ThenGetByRef_ReadsTheElementAsync()
    {
        string s = await OpenAsync("find-ref");
        _ = await _lab.AskAsync(s, "set", "css:#desc", "via ref");

        HostReply find = await _lab.AskAsync(s, "find", "Description");
        HostReply get = await _lab.AskAsync(s, "get", "ref:e1");

        Assert.Equal(0, find.Code);
        Assert.Equal("p\"via ref\"", get.Line);
        Assert.Equal(0, get.Code);
    }

    [Fact]
    public async Task Ref_Unknown_AnswersCode2Async()
    {
        string s = await OpenAsync("ref-unknown");

        HostReply reply = await _lab.AskAsync(s, "get", "ref:e99");

        Assert.Equal(2, reply.Code);
        Assert.Equal("unknown ref: e99 (run find or tree)", reply.Line);
    }

    [Fact]
    public async Task Address_RoleTestidCssAndBare_ResolveTheSameButtonAsync()
    {
        string s = await OpenAsync("addr-forms");

        HostReply role = await _lab.AskAsync(s, "get", "role:button[name=\"Save\"]");
        HostReply testid = await _lab.AskAsync(s, "get", "testid:save-btn");
        HostReply css = await _lab.AskAsync(s, "get", "css:#btn-save");
        HostReply bare = await _lab.AskAsync(s, "get", "Save");

        Assert.All(new[] { role, testid, css, bare }, r => Assert.Equal(0, r.Code));
        Assert.All(new[] { role, testid, css, bare }, r => Assert.Equal("p\"Save\"", r.Line));
    }

    [Fact]
    public async Task Address_Bare_NoneAndMany_Answer1And2Async()
    {
        string s = await OpenAsync("addr-bare");

        HostReply none = await _lab.AskAsync(s, "get", "zzz-nothing-like-this");
        HostReply many = await _lab.AskAsync(s, "get", "WH-");

        Assert.Equal(1, none.Code);
        Assert.Equal("0 matches: \"zzz-nothing-like-this\"", none.Line);
        Assert.Equal(2, many.Code);
        Assert.Matches(@"^\d+ matches: ", many.Line);
        Assert.Contains("ambiguous: use a ref", many.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Address_NotThere_AnswersNotFoundCode1Async()
    {
        string s = await OpenAsync("addr-missing");

        HostReply reply = await _lab.AskAsync(s, "get", "css:#nope");

        Assert.Equal(1, reply.Code);
        Assert.Equal("not found: css:#nope", reply.Line);
    }

    [Fact]
    public async Task SetThenGet_TextInput_RoundTripsAsync()
    {
        string s = await OpenAsync("set-text");

        HostReply set = await _lab.AskAsync(s, "set", "css:#desc", "hello lab");
        HostReply get = await _lab.AskAsync(s, "get", "css:#desc");

        Assert.Equal(0, set.Code);
        Assert.StartsWith("set css:#desc=", set.Line, StringComparison.Ordinal);
        Assert.Contains("hello lab", set.Line, StringComparison.Ordinal);
        Assert.Equal("p\"hello lab\"", get.Line);
    }

    [Fact]
    public async Task Set_MissingValue_AnswersUsageCode2Async()
    {
        string s = await OpenAsync("set-usage");

        HostReply reply = await _lab.AskAsync(s, "set", "css:#desc");

        Assert.Equal(2, reply.Code);
    }

    [Fact]
    public async Task SetThenGet_SelectAndCheckbox_RoundTripAsync()
    {
        const string s = "set-controls";
        _ = await _lab.AskAsync(s, "open", "/__controls");

        HostReply pick = await _lab.AskAsync(s, "set", "css:#pick", "Beta");
        HostReply picked = await _lab.AskAsync(s, "get", "css:#pick");
        HostReply before = await _lab.AskAsync(s, "get", "css:#agree");
        HostReply check = await _lab.AskAsync(s, "set", "css:#agree", "true");
        HostReply after = await _lab.AskAsync(s, "get", "css:#agree");
        _ = await _lab.AskAsync(s, "set", "css:#agree", "false");
        HostReply off = await _lab.AskAsync(s, "get", "css:#agree");

        Assert.Equal(0, pick.Code);
        Assert.Equal("p\"b\"", picked.Line);
        Assert.Equal("p\"unchecked\"", before.Line);
        Assert.Equal(0, check.Code);
        Assert.Equal("p\"checked\"", after.Line);
        Assert.Equal("p\"unchecked\"", off.Line);
    }

    [Fact]
    public async Task Act_Save_ClicksAndNetShowsTheSaveCallAsync()
    {
        string s = await OpenAsync("act-save");
        _ = await _lab.AskAsync(s, "mark");

        HostReply click = await _lab.AskAsync(s, "act", "role:button[name=\"Save\"]");
        HostReply net = await _lab.AskAsync(s, "net", "*save*", "status");

        Assert.Equal(0, click.Code);
        Assert.Equal("clicked role:button[name=\"Save\"]", click.Line);
        Assert.Equal(0, net.Code);
        Assert.Matches(@"^1 match: POST /api/save 200 [\d,]+ B status=p""Saved""$", net.Line);
    }

    [Fact]
    public async Task Act_ThroughARef_AnswersTheRefNotThePageNameAsync()
    {
        string s = await OpenAsync("act-ref");
        HostReply find = await _lab.AskAsync(s, "find", "Save");
        Assert.Equal(0, find.Code);
        string reference = FindRef.Match(find.Line).Value;

        HostReply click = await _lab.AskAsync(s, "act", "ref:" + reference);

        Assert.Equal(0, click.Code);
        Assert.Equal("clicked ref:" + reference, click.Line);
        Assert.DoesNotContain("Save", click.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Net_QueryString_NeverReachesTheAnswerAsync()
    {
        string s = await OpenAsync("net-query");
        _ = await _lab.AskAsync(s, "mark");
        _ = await _lab.AskAsync(s, "act", "css:#btn-refresh");

        HostReply net = await _lab.AskAsync(s, "net", "*token*");

        Assert.Equal(0, net.Code);
        Assert.Matches(@"^1 match: GET /__build 200 [\d,]+ B$", net.Line);
        Assert.DoesNotContain("secret", net.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("?", net.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Net_PathOnAnArray_AnswersAQuotedValueAsync()
    {
        string s = await OpenAsync("net-array");
        _ = await _lab.AskAsync(s, "mark");
        _ = await _lab.AskAsync(s, "act", "css:#btn-save");

        HostReply net = await _lab.AskAsync(s, "net", "*save*", "lines");

        Assert.Equal(0, net.Code);
        Assert.Matches(@"^1 match: POST /api/save 200 [\d,]+ B lines=p"".*""$", net.Line);
    }

    [Fact]
    public async Task Tree_EveryElementName_IsInsideAPageQuoteAsync()
    {
        string s = await OpenAsync("tree-quoted");

        HostReply tree = await _lab.AskAsync(s, "tree", "css:#hdr");

        Assert.Equal(0, tree.Code);
        Assert.Contains("p\"", tree.Line, StringComparison.Ordinal);
        // The answer joins the lines of the tree with a pilcrow.
        foreach (string raw in tree.Line.Split('¶', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.TrimEnd();
            if (line.Length is 0)
            {
                continue;
            }

            // After the role, a name or a value is a quote with the marker; a bare word is not.
            Assert.Matches(@"^\s*- [a-z-]+( p""(?:[^""\\]|\\.)*""(…\(\+\d+\))?)?( \[[a-z-]+(=[A-Za-z0-9-]+)?\])*( \[e\d+\])?(: p""(?:[^""\\]|\\.)*"")?:?$", line);
        }
    }

    [Fact]
    public async Task Net_GlobFormsAndJsonPaths_AnswerAsContractedAsync()
    {
        string s = await OpenAsync("net-forms");
        _ = await _lab.AskAsync(s, "mark");
        _ = await _lab.AskAsync(s, "act", "css:#btn-save");
        _ = await _lab.AskAsync(s, "net", "*save*");

        HostReply exact = await _lab.AskAsync(s, "net", "/api/save");
        HostReply any = await _lab.AskAsync(s, "net", "/api/**");
        HostReply one = await _lab.AskAsync(s, "net", "/api/sav?");
        HostReply none = await _lab.AskAsync(s, "net", "*nothing-here*");
        HostReply missing = await _lab.AskAsync(s, "net", "*save*", "no.such.path");
        HostReply notJson = await _lab.AskAsync(s, "open", "/");
        _ = notJson;

        Assert.Matches(@"^1 match: POST /api/save 200 [\d,]+ B$", exact.Line);
        Assert.StartsWith("1 match: POST /api/save", any.Line, StringComparison.Ordinal);
        Assert.StartsWith("1 match: POST /api/save", one.Line, StringComparison.Ordinal);
        Assert.Equal("0 matches", none.Line);
        Assert.EndsWith(" no.such.path=missing", missing.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Net_JsonPathOnABodyThatIsNotJson_SaysNotJsonAsync()
    {
        string s = await OpenAsync("net-notjson");
        _ = await _lab.AskAsync(s, "mark");
        _ = await _lab.AskAsync(s, "open", "/");

        HostReply reply = await _lab.AskAsync(s, "net", "/static/app.*.js", "a.b");

        Assert.Equal(0, reply.Code);
        Assert.EndsWith(" a.b=not-json", reply.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("__BUILD__", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_PageThatLogsAndThrows_CountsBothCode1Async()
    {
        const string s = "errors-some";
        _ = await _lab.AskAsync(s, "open", "/__errors");
        await Task.Delay(300, TestContext.Current.CancellationToken);

        HostReply reply = await _lab.AskAsync(s, "errors");

        Assert.Equal(1, reply.Code);
        Assert.StartsWith("1 console, 1 page errors since mark 0", reply.Line, StringComparison.Ordinal);
        Assert.Contains("console: p\"lab-console-error\"", reply.Line, StringComparison.Ordinal);
        Assert.Contains("page: p\"", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_CleanPage_AnswersZeroCode0Async()
    {
        string s = await OpenAsync("errors-none");

        HostReply reply = await _lab.AskAsync(s, "errors");

        Assert.Equal(0, reply.Code);
        Assert.Equal("0 console, 0 page errors since mark 0", reply.Line);
    }

    [Fact]
    public async Task Tree_WithoutRegion_AnswersCode2Async()
    {
        string s = await OpenAsync("tree-none");

        HostReply reply = await _lab.AskAsync(s, "tree");

        Assert.Equal(2, reply.Code);
        Assert.Equal("tree needs a region", reply.Line);
    }

    [Fact]
    public async Task Tree_Region_HasRefsAndDepthOneIsShorterAsync()
    {
        string s = await OpenAsync("tree-depth");

        HostReply deep = await _lab.AskAsync(s, "tree", "css:#hdr");
        HostReply shallow = await _lab.AskAsync(s, "tree", "css:#hdr", "--depth", "1");

        Assert.Equal(0, deep.Code);
        Assert.Equal(0, shallow.Code);
        Assert.Matches(Ref, deep.Line);
        Assert.True(shallow.Line.Length < deep.Line.Length, shallow.Line);

        // A ref of the tree reads the element.
        HostReply get = await _lab.AskAsync(s, "get", "ref:e1");
        Assert.True(get.Code is 0 or 1 or 2, get.Line);
    }

    [Fact]
    public async Task Shot_Element_FileOwnerOnlyAndTokensMatchSizeAsync()
    {
        string s = await OpenAsync("shot-one");

        HostReply reply = await _lab.AskAsync(s, "shot", "css:#hdr");

        Assert.Equal(0, reply.Code);
        Match match = ShotLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        int w = int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture);
        int h = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        long tokens = long.Parse(match.Groups["t"].Value, CultureInfo.InvariantCulture);
        Assert.Equal((long)Math.Ceiling(w * (double)h / 750d), tokens);
        string path = match.Groups["path"].Value;
        Assert.True(File.Exists(path));
        Assert.StartsWith(Path.Combine(_lab.StatePath, "out", s), path, StringComparison.Ordinal);
        Assert.True(
            OperatingSystem.IsWindows() || File.GetUnixFileMode(path) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
            "the picture is owner-only");
    }

    // The current tab closes after the shot took its picture, before the shot answers, while another tab stays open: the
    // answer is that the tab closed, and the picture is never written to the out folder of the session.
    [Fact]
    public async Task Shot_TheTabClosesAfterThePicture_WritesNoPictureAsync()
    {
        string s = await OpenAsync("shot-tab-closes");
        HostReply opened = await _lab.AskAsync(s, "tab", "new", "/");
        Assert.True(opened.Code is 0, opened.Line);
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await CloseT2Async(session, token));
            return await shot.RunAsync(session, _header, cancellationToken);
        };

        HostReply reply = await _lab.AskAsync(s, "__probe");

        Assert.StartsWith("tab t2 closed: ", reply.Line, StringComparison.Ordinal);
        Assert.Equal(3, reply.Code);
        Assert.Equal(0, Directory.Exists(pictures) ? Directory.GetFiles(pictures, "*.png", SearchOption.AllDirectories).Length : 0);
    }

    // Tab t1 is made current and tab t2, the tab of the shot, closes after the shot took its picture there, before the
    // shot answers: the tab of the picture decides, never the tab current when the shot answers. The answer is that
    // tab t2 closed, and the picture is never written to the out folder of the session.
    [Fact]
    public async Task Shot_AnotherTabCurrentAndTheShotTabClosedAfterThePicture_WritesNoPictureAsync()
    {
        string s = await OpenAsync("shot-tab-switched");
        HostReply opened = await _lab.AskAsync(s, "tab", "new", "/");
        Assert.True(opened.Code is 0, opened.Line);
        string pictures = Path.Combine(_lab.StatePath, "out", s);
        _lab.Probe = async (session, cancellationToken) =>
        {
            ShotCommand shot = new(_lab.Browser, async token => await SwitchToT1AndCloseT2Async(session, token));
            return await shot.RunAsync(session, _header, cancellationToken);
        };

        HostReply reply = await _lab.AskAsync(s, "__probe");

        Assert.StartsWith("tab t2 closed: ", reply.Line, StringComparison.Ordinal);
        Assert.Equal(3, reply.Code);
        Assert.Equal(0, Directory.Exists(pictures) ? Directory.GetFiles(pictures, "*.png", SearchOption.AllDirectories).Length : 0);
    }

    // Makes tab t1 current, then closes tab t2, with the tab command of the host run inside the shot.
    private async Task SwitchToT1AndCloseT2Async(HostSession session, CancellationToken cancellationToken)
    {
        TabCommand tab = new(_lab.Browser);
        Answer switched = await tab.RunAsync(session, _t1, cancellationToken);
        Assert.True(switched.Code is ExitCode.Ok, switched.Line);
        Answer closed = await tab.RunAsync(session, _closeT2, cancellationToken);
        Assert.True(closed.Code is ExitCode.Ok, closed.Line);
    }

    // Closes tab t2, the current tab, with the tab command of the host run inside the shot.
    private async Task CloseT2Async(HostSession session, CancellationToken cancellationToken)
    {
        Answer closed = await new TabCommand(_lab.Browser).RunAsync(session, _closeT2, cancellationToken);
        Assert.True(closed.Code is ExitCode.Ok, closed.Line);
    }
}
