using Uicheck.Core.Check;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// Where each main step of a check runs, as the steps before it set it: a run starts in t1 at top; open puts the current
// tab at top; frame sets the current tab's frame; tab n makes n current with the frame it kept (top when not seen yet);
// a new tab is unknown, at top, of no number a passed switch showed; a close of the tab the current one could be leaves
// it unknown; a switch whose expectation is not plain exit 0 may pass without acting. What the steps cannot tell starts
// with "?" and equals only itself.
public sealed class CheckScopeTests
{
    private const string ExitOne = ",\"expect\":{\"exit\":1}";

    // s1 open, s2 frame #x, s3 read, s4 tab t2, s5 read, s6 frame #y, s7 tab 1, s8 read, s9 tab 2, s10 read: each tab
    // keeps its own frame, and t2 and 2 name one tab.
    [Fact]
    public void Of_EachTabKeepsItsFrame_AndTabNumbersNameOneTab()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(
            Open, Frame("s2", "#x"), Read("s3"), Tab("s4", "t2"), Read("s5"), Frame("s6", "#y"), Tab("s7", "1"), Read("s8"),
            Tab("s9", "2"), Read("s10"));

        Assert.Equal(
            [("t1", "top"), ("t1", "top"), ("t1", "#x"), ("t1", "#x"), ("t2", "top"), ("t2", "top"), ("t2", "#y"), ("t1", "#x"), ("t1", "#x"), ("t2", "#y")],
            scopes.Select(scope => (scope.Tab, scope.Frame)));
    }

    // An open puts the current tab at its top, and leaves the frame another tab keeps.
    [Fact]
    public void Of_AnOpen_PutsTheCurrentTabAtTop()
    {
        const string again = "{\"id\":\"s5\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(
            Open, Frame("s2", "#x"), Tab("s3", "t2"), Frame("s4", "#y"), again, Read("s6"), Tab("s7", "t1"), Read("s8"));

        Assert.Equal(new CheckScope.Where("t2", "top"), scopes[5]);
        Assert.Equal(new CheckScope.Where("t1", "#x"), scopes[7]);
    }

    // A switch that may not have acted: an unknown tab whose frame is unknown, each its own.
    [Fact]
    public void Of_AnUnsureSwitch_GivesAnUnknownTabAndFrame()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(Open, Tab("s2", "t2", ExitOne), Read("s3"));

        CheckScope.Where where = scopes[2];
        Assert.StartsWith("?", where.Tab, StringComparison.Ordinal);
        Assert.StartsWith("?", where.Frame, StringComparison.Ordinal);
        Assert.NotEqual(where.Tab, where.Frame, StringComparer.Ordinal);
    }

    // A switch that may not have acted, to the tab that is current: nothing changes.
    [Fact]
    public void Of_AnUnsureSwitchToTheCurrentTab_ChangesNothing()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(Open, Frame("s2", "#x"), Tab("s3", "t1", ExitOne), Read("s4"));

        Assert.Equal(new CheckScope.Where("t1", "#x"), scopes[3]);
    }

    // A frame set in a tab that could be t1 or t2 may be the frame of either: both are unknown after it. With no frame
    // step there, t1 keeps its frame.
    [Fact]
    public void Of_AFrameInAnUnknownTab_MakesTheFramesOfTheTabsItCouldBeUnknown()
    {
        IReadOnlyList<CheckScope.Where> tainted = ScopesOf(
            Open, Tab("s2", "t2", ExitOne), Frame("s3", "#x"), Tab("s4", "t1"), Read("s5"), Tab("s6", "t2"), Read("s7"));
        IReadOnlyList<CheckScope.Where> kept = ScopesOf(Open, Frame("s2", "#x"), Tab("s3", "t2", ExitOne), Tab("s4", "t1"), Read("s5"));

        Assert.Equal("t1", tainted[4].Tab);
        Assert.StartsWith("?", tainted[4].Frame, StringComparison.Ordinal);
        Assert.Equal("t2", tainted[6].Tab);
        Assert.StartsWith("?", tainted[6].Frame, StringComparison.Ordinal);
        Assert.Equal(new CheckScope.Where("t1", "#x"), kept[4]);
    }

    // A new tab is unknown and at top. A frame set there may be the frame of any tab not seen yet, never of a tab a
    // passed switch showed: t2 stays at top, t3 (not seen) is unknown, t1 keeps its own.
    [Fact]
    public void Of_AFrameInANewTab_LeavesTheTabsShownBefore_AndMakesAnUnseenTabUnknown()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(
            Open, Tab("s2", "t2"), Tab("s3", "t1"), New("s4"), Read("s5"), Frame("s6", "#x"), Tab("s7", "t2"), Read("s8"),
            Tab("s9", "t3"), Read("s10"), Tab("s11", "t1"), Read("s12"));

        Assert.StartsWith("?", scopes[4].Tab, StringComparison.Ordinal);
        Assert.Equal("top", scopes[4].Frame);
        Assert.Equal(new CheckScope.Where("t2", "top"), scopes[7]);
        Assert.Equal("t3", scopes[9].Tab);
        Assert.StartsWith("?", scopes[9].Frame, StringComparison.Ordinal);
        Assert.Equal(new CheckScope.Where("t1", "top"), scopes[11]);
    }

    // With no frame set in the new tab, a tab not seen yet is at top.
    [Fact]
    public void Of_ANewTabWithNoFrame_LeavesAnUnseenTabAtTop()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(Open, New("s2"), Tab("s3", "t3"), Read("s4"));

        Assert.Equal(new CheckScope.Where("t3", "top"), scopes[3]);
    }

    // A new tab that may not have opened: from the top, the tab is unknown and at top; from a frame, the frame is unknown.
    [Fact]
    public void Of_AnUnsureNewTab_IsAtTopOnlyFromTheTop()
    {
        IReadOnlyList<CheckScope.Where> fromTop = ScopesOf(Open, New("s2", ExitOne), Read("s3"));
        IReadOnlyList<CheckScope.Where> fromFrame = ScopesOf(Open, Frame("s2", "#x"), New("s3", ExitOne), Read("s4"));

        Assert.StartsWith("?", fromTop[2].Tab, StringComparison.Ordinal);
        Assert.Equal("top", fromTop[2].Frame);
        Assert.StartsWith("?", fromFrame[3].Tab, StringComparison.Ordinal);
        Assert.StartsWith("?", fromFrame[3].Frame, StringComparison.Ordinal);
    }

    // The close of the current tab leaves an unknown tab and frame; the close of another tab changes nothing.
    [Fact]
    public void Of_ACloseOfTheCurrentTabIsUnknown_ACloseOfAnotherIsNothing()
    {
        IReadOnlyList<CheckScope.Where> current = ScopesOf(Open, Close("s2", "t1"), Read("s3"));
        IReadOnlyList<CheckScope.Where> other = ScopesOf(Open, Tab("s2", "t2"), Frame("s3", "#x"), Close("s4", "t1"), Read("s5"));

        Assert.StartsWith("?", current[2].Tab, StringComparison.Ordinal);
        Assert.StartsWith("?", current[2].Frame, StringComparison.Ordinal);
        Assert.Equal(new CheckScope.Where("t2", "#x"), other[4]);
    }

    // A close of a tab an unknown tab could be leaves it unknown again; a close of one it cannot be changes nothing.
    [Fact]
    public void Of_ACloseOfATabTheUnknownTabCouldBe_IsANewUnknown()
    {
        IReadOnlyList<CheckScope.Where> could = ScopesOf(Open, Tab("s2", "t2", ExitOne), Read("s3"), Close("s4", "t2"), Read("s5"));
        IReadOnlyList<CheckScope.Where> cannot = ScopesOf(Open, Tab("s2", "t2", ExitOne), Read("s3"), Close("s4", "t3"), Read("s5"));

        Assert.NotEqual(could[2], could[4]);
        Assert.StartsWith("?", could[4].Tab, StringComparison.Ordinal);
        Assert.Equal(cannot[2], cannot[4]);
    }

    // Every unknown is its own: two unsure frame steps give two frames that differ.
    [Fact]
    public void Of_TwoUnsureFrameSteps_GiveTwoUnknownsThatDiffer()
    {
        IReadOnlyList<CheckScope.Where> scopes = ScopesOf(Open, Frame("s2", "#x", ExitOne), Read("s3"), Frame("s4", "top", ExitOne), Read("s5"));

        Assert.StartsWith("?", scopes[2].Frame, StringComparison.Ordinal);
        Assert.StartsWith("?", scopes[4].Frame, StringComparison.Ordinal);
        Assert.NotEqual(scopes[2].Frame, scopes[4].Frame, StringComparer.Ordinal);
    }

    // The part of the scope a read depends on: the tab and the frame for get and find, the tab for net, errors and cache,
    // nothing for any other step.
    [Theory]
    [InlineData("get", "t2 #x")]
    [InlineData("find", "t2 #x")]
    [InlineData("net", "t2")]
    [InlineData("errors", "t2")]
    [InlineData("cache", "t2")]
    [InlineData("act", null)]
    [InlineData("open", null)]
    [InlineData("tab", null)]
    [InlineData("frame", null)]
    public void Where_Of_IsTheTabAndTheFrameOfAnAddressRead(string command, string? part) =>
        Assert.Equal(part, new CheckScope.Where("t2", "#x").Of(new PlanStep { Command = command }));

    // Where a run starts: t1, at top for an address; t1 in any frame for net, errors and cache.
    [Theory]
    [InlineData("t1", "top", "get", true)]
    [InlineData("t1", "#x", "get", false)]
    [InlineData("t1", "#x", "find", false)]
    [InlineData("t1", "#x", "net", true)]
    [InlineData("t1", "#x", "errors", true)]
    [InlineData("t2", "top", "get", false)]
    [InlineData("t2", "top", "net", false)]
    public void Where_IsFirst_IsT1AndTopForAnAddress(string tab, string frame, string command, bool first) =>
        Assert.Equal(first, new CheckScope.Where(tab, frame).IsFirst(new PlanStep { Command = command }));

    // The scopes of the fact index: one per main step, pre first; null for t1 at top or a step that reads nothing; an
    // unknown prefixed with the id of the check.
    [Fact]
    public void OfFacts_IsNullForT1AtTop_AndPrefixesAnUnknownWithTheCheckId()
    {
        string plan = PlanOf(Tab("s3", "t2") + "," + Read("s4") + "," + Tab("s5", "t3", ExitOne) + "," + Read("s6"), ",\"pre\":[" + Open + "," + Read("s2") + "]");

        IReadOnlyList<string?> scopes = CheckScope.OfFacts(Compiled(Doc(plan: plan)));

        Assert.Equal(6, scopes.Count);
        Assert.Equal([null, null, null, "t2 top", null], scopes.Take(5), StringComparer.Ordinal);
        Assert.StartsWith("c1 ?", scopes[5], StringComparison.Ordinal);
    }

    // The unfill function given turns the text of a scope back to its placeholders; the id of the check before an
    // unknown is kept as the file wrote it, though it holds the same text. With none, the scope is the filled text.
    [Fact]
    public void OfFacts_UnfillsTheScope_ButNeverTheCheckId()
    {
        string plan = PlanOf(Open + "," + Frame("s2", "#f{nonce}") + "," + Read("s3") + "," + New("s4") + "," + Read("s5"));
        CompiledCheck check = CheckRunKit.Compiled(Doc(plan: plan, id: "\"c-n1\""), "n1");

        IReadOnlyList<string?> unfilled = CheckScope.OfFacts(check, text => text.Replace("n1", "{nonce}", StringComparison.Ordinal));
        IReadOnlyList<string?> filled = CheckScope.OfFacts(check);

        Assert.Equal("t1 #f{nonce}", unfilled[2]);
        Assert.StartsWith("c-n1 ?", unfilled[4], StringComparison.Ordinal);
        Assert.EndsWith(" top", unfilled[4], StringComparison.Ordinal);
        Assert.Equal("t1 #fn1", filled[2]);
        Assert.Equal(filled[4], unfilled[4]);
    }

    // The scope of every main step of a check of the steps given, pre then steps.
    private static IReadOnlyList<CheckScope.Where> ScopesOf(params string[] steps)
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(string.Join(',', steps))));
        return CheckScope.Of([.. check.Plan.Pre, .. check.Plan.Steps]);
    }

    private static string Read(string id) => Get(id, "Order.Status", "Open");

    private static string Tab(string id, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"" + value + "\"" + more + "}";

    private static string New(string id, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"" + more + "}";

    private static string Close(string id, string tab) =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"" + tab + "\"}";

    private static string Frame(string id, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"frame\",\"value\":\"" + value + "\"" + more + "}";
}
