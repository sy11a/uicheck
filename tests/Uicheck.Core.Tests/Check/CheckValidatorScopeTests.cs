using System.Globalization;
using Uicheck.Core.Check;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The before-read rule keyed by where a read runs: a get or a find by its tab, the frame of that tab and its address; a
// net by its tab and its address (it reads the tab whatever its frame). A differing read in another tab or another frame
// is no before-read. A tab, frame or open step whose expectation is not plain exit 0 may pass without acting: unless it
// names what is current already, the tab or the frame it leaves is unknown, and an unknown equals only itself.
public sealed class CheckValidatorScopeTests
{
    // The expectation of a step that passes only when the switch did not act.
    private const string ExitOne = ",\"expect\":{\"exit\":1}";

    // A read in another tab than the differing read before the write is capped.
    [Fact]
    public void Cap_ADifferingReadInT1_ThenTabT2_TheReadInT2_IsNoBefore() =>
        Assert.Equal(("no-before", "s5"), CapOf(Open, Hold("s2"), Tab("s3", "t2"), Act("w"), Shown("s5")));

    // A net read keys by its tab too: the read of t1 is no before-read of the same net read in t2.
    [Fact]
    public void Cap_ADifferingNetReadInT1_ThenTabT2_TheNetReadInT2_IsNoBefore()
    {
        Assert.Equal(
            ("no-before", "s5"),
            CapOf(Open, CheckRunKit.NetRead("s2", value: "On Hold"), Tab("s3", "t2"), Act("w"), CheckRunKit.NetRead("s5")));
    }

    [Fact]
    public void Cap_ADifferingReadInAFrame_ThenFrameTop_TheReadAtTop_IsNoBefore() =>
        Assert.Equal(("no-before", "s6"), CapOf(Open, Frame("s2", "#x"), Hold("s3"), Frame("s4", "top"), Act("w"), Shown("s6")));

    [Fact]
    public void Cap_ADifferingReadAtTop_ThenAFrame_TheReadInTheFrame_IsNoBefore() =>
        Assert.Equal(("no-before", "s5"), CapOf(Open, Hold("s2"), Frame("s3", "#x"), Act("w"), Shown("s5")));

    // An open puts the tab at its top: a read in the frame before it is no before-read of a read after it.
    [Fact]
    public void Cap_ADifferingReadInAFrame_ThenAnOpen_TheReadAtTop_IsNoBefore()
    {
        const string again = "{\"id\":\"s4\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

        Assert.Equal(("no-before", "s6"), CapOf(Open, Frame("s2", "#x"), Hold("s3"), again, Act("w"), Shown("s6")));
    }

    // Two frame steps that pass only when they do not act: the frame of each read is unknown, and two unknowns differ.
    [Fact]
    public void Cap_UnsureFrameSwitches_AroundTheDifferingRead_IsNoBefore()
    {
        Assert.Equal(
            ("no-before", "s6"),
            CapOf(Open, Frame("s2", "#x", ExitOne), Hold("s3"), Frame("s4", "top", ExitOne), Act("w"), Shown("s6")));
    }

    // The close of the current tab leaves no tab the steps know: the read of t2 before it is no before-read.
    [Fact]
    public void Cap_ADifferingReadInT2_ThenTheCloseOfT2_TheReadAfter_IsNoBefore()
    {
        const string close = "{\"id\":\"s5\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t2\"}";

        Assert.Equal(("no-before", "s6"), CapOf(Open, Tab("s2", "t2"), Hold("s3"), Act("w"), close, Shown("s6")));
    }

    // A close that may not have run (its expectation is no plain exit 0) leaves the tab unknown all the same.
    [Fact]
    public void Cap_AnUnsureCloseOfTheCurrentTab_IsNoBefore()
    {
        const string close = "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t1\",\"expect\":{\"exit\":3}}";

        Assert.Equal(("no-before", "s4"), CapOf(Open, Hold("s2"), close, Shown("s4")));
    }

    // A switch that may not have acted leaves a tab that could be t1 or t2: a frame set there may be t1's, so the read
    // back in t1 after the write is not where the read before it ran.
    [Fact]
    public void Cap_AnUnsureSwitch_ThenAFrame_ThenBackToT1_IsNoBefore()
    {
        Assert.Equal(
            ("no-before", "s7"),
            CapOf(Open, Hold("s2"), Tab("s3", "t2", ExitOne), Frame("s4", "#x"), Tab("s5", "t1"), Act("w"), Shown("s7")));
    }

    // The scope of pre goes on into steps: the read at top in pre is no before-read of the read in the frame pre set.
    [Fact]
    public void Cap_AFrameSetInPre_GoesOnIntoSteps_IsNoBefore()
    {
        string plan = PlanOf(Act("w") + "," + Shown("s5"), ",\"pre\":[" + Open + "," + Hold("s2") + "," + Frame("s3", "#x") + "]");

        CompiledCheck check = Compiled(Doc(plan: plan));

        Assert.Equal(("no-before", "s5"), (check.Cap, check.CapStep));
    }

    // A frame is named as the plan names it: #x and x, or #x and #X, are not taken for one frame.
    [Theory]
    [InlineData("x")]
    [InlineData("#X")]
    public void Cap_AFrameNamedAnotherWay_IsNoBefore(string other) =>
        Assert.Equal(("no-before", "s6"), CapOf(Open, Frame("s2", "#x"), Hold("s3"), Frame("s4", other), Act("w"), Shown("s6")));

    // A find keys by its frame as a get does.
    [Fact]
    public void Cap_ADifferingFindInAFrame_ThenFrameTop_TheFindAtTop_IsNoBefore()
    {
        Assert.Equal(
            ("no-before", "s6"),
            CapOf(Open, Frame("s2", "#x"), Find("s3", 0), Frame("s4", "top"), Act("w"), Find("s6", 1)));
    }

    // An open that may not have run, from a frame, leaves the frame unknown.
    [Fact]
    public void Cap_AnUnsureOpenFromAFrame_IsNoBefore()
    {
        const string again = "{\"id\":\"s4\",\"cmd\":\"open\",\"addr\":\"SO301000\",\"expect\":{\"exit\":1}}";

        Assert.Equal(("no-before", "s6"), CapOf(Open, Frame("s2", "#x"), Hold("s3"), again, Act("w"), Shown("s6")));
    }

    // A new tab that may not have opened: the current tab is t1 or the new one, and t1 was in a frame: unknown.
    [Fact]
    public void Cap_AnUnsureNewTabFromAFrame_IsNoBefore()
    {
        const string tab = "{\"id\":\"s4\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\",\"expect\":{\"exit\":1}}";

        Assert.Equal(("no-before", "s5"), CapOf(Open, Frame("s2", "#x"), Hold("s3"), tab, Shown("s5")));
    }

    [Fact]
    public void Cap_ReadWriteRead_InOneTabAtTop_IsNone() =>
        Assert.Null(CapOf(Open, Hold("s2"), Act("w"), Shown("s4")).Cap);

    [Fact]
    public void Cap_ReadWriteRead_InOneFrame_IsNone() =>
        Assert.Null(CapOf(Open, Frame("s2", "#x"), Hold("s3"), Act("w"), Shown("s5")).Cap);

    // Away to t2 and back: t1 is where it was.
    [Fact]
    public void Cap_AwayToT2AndBack_IsNone() =>
        Assert.Null(CapOf(Open, Hold("s2"), Tab("s3", "t2"), Tab("s4", "t1"), Act("w"), Shown("s6")).Cap);

    // t1 keeps its frame while another tab is current.
    [Fact]
    public void Cap_AwayToT2AndBack_T1KeepsItsFrame_IsNone() =>
        Assert.Null(CapOf(Open, Frame("s2", "#x"), Hold("s3"), Tab("s4", "t2"), Tab("s5", "t1"), Act("w"), Shown("s7")).Cap);

    // A new tab is never t1: back in t1 the read is where the read before it ran.
    [Fact]
    public void Cap_ANewTabThenBackToT1_IsNone()
    {
        const string tab = "{\"id\":\"s3\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}";

        Assert.Null(CapOf(Open, Hold("s2"), tab, Tab("s4", "t1"), Act("w"), Shown("s6")).Cap);
    }

    [Fact]
    public void Cap_AFrameAndBackToTopAroundTheWrite_IsNone() =>
        Assert.Null(CapOf(Open, Hold("s2"), Frame("s3", "#x"), Act("w"), Frame("s5", "top"), Shown("s6")).Cap);

    // A net read ignores the frame: the same net read on both sides of a frame step is one fact.
    [Fact]
    public void Cap_ANetReadAcrossAFrameStep_IsNone() =>
        Assert.Null(CapOf(Open, CheckRunKit.NetRead("s2", value: "On Hold"), Frame("s3", "#x"), Act("w"), CheckRunKit.NetRead("s5")).Cap);

    // An open that may not have run, while the tab is at its top already, leaves it at its top.
    [Fact]
    public void Cap_AnUnsureOpenAtTop_IsNone()
    {
        const string again = "{\"id\":\"s3\",\"cmd\":\"open\",\"addr\":\"SO301000\",\"expect\":{\"exit\":1}}";

        Assert.Null(CapOf(Open, Hold("s2"), again, Act("w"), Shown("s5")).Cap);
    }

    // A tab is named t2 or 2: one tab.
    [Fact]
    public void Cap_TabT2AndTab2_AreOneTab_IsNone() =>
        Assert.Null(CapOf(Open, Tab("s2", "t2"), Hold("s3"), Tab("s4", "2"), Act("w"), Shown("s6")).Cap);

    // A frame step to the frame that is current, and one that wants exit 0 in so many words, are sure.
    [Fact]
    public void Cap_TheSameFrameAgain_AndAFrameThatWantsExitZero_IsNone()
    {
        const string exitZero = ",\"expect\":{\"exit\":0}";

        Assert.Null(CapOf(Open, Frame("s2", "#x", exitZero), Hold("s3"), Frame("s4", "#x"), Act("w"), Shown("s6")).Cap);
    }

    // The close of another tab leaves the current one as it is.
    [Fact]
    public void Cap_TheCloseOfAnotherTab_IsNone()
    {
        const string close = "{\"id\":\"s4\",\"cmd\":\"tab\",\"value\":\"close\",\"addr\":\"t1\"}";

        Assert.Null(CapOf(Open, Tab("s2", "t2"), Hold("s3"), close, Shown("s5")).Cap);
    }

    // A frame named with a placeholder is one frame within the run: the same name on both sides of the write is not
    // capped; another name built from the same placeholder is another frame.
    [Theory]
    [InlineData("#f{nonce}", null)]
    [InlineData("#g{nonce}", "no-before")]
    public void Cap_AFrameNamedWithAPlaceholder_IsOneFrameWithinTheRun(string after, string? cap)
    {
        (string? Cap, string? CapStep) capped = CapOf(
            Open, Frame("s2", "#f{nonce}"), Hold("s3"), Act("w"), Frame("s5", after), Shown("s6"));

        Assert.Equal((cap, cap is null ? null : "s6"), capped);
    }

    // A plan with no tab or frame step is judged as before: a read of another address still caps.
    [Fact]
    public void Cap_NoTabOrFrameStep_IsJudgedAsBefore()
    {
        Assert.Equal(("no-before", "s4"), CapOf(Open, Get("s2", "Order.CurrencyID", "EUR"), Act("w"), Shown("s4")));
        Assert.Null(CapOf(Open, Hold("s2"), Act("w"), Act("w2", "release"), Shown("s5")).Cap);
    }

    // The cap and the step it names of a check of the steps given.
    private static (string? Cap, string? CapStep) CapOf(params string[] steps)
    {
        CompiledCheck check = Compiled(Doc(plan: PlanOf(string.Join(',', steps))));
        return (check.Cap, check.CapStep);
    }

    // A read of Order.Status that wants On Hold (the value before the write).
    private static string Hold(string id) => Get(id, "Order.Status", "On Hold");

    // A read of Order.Status that wants Open (the value after the write).
    private static string Shown(string id) => Get(id, "Order.Status", "Open");

    // A switch of the tab, and more fields.
    private static string Tab(string id, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"" + value + "\"" + more + "}";

    // A switch of the frame, and more fields.
    private static string Frame(string id, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"frame\",\"value\":\"" + value + "\"" + more + "}";

    // A find of the text Open that wants a count of matches.
    private static string Find(string id, int count) =>
        "{\"id\":\"" + id + "\",\"cmd\":\"find\",\"value\":\"Open\",\"expect\":{\"count\":" + count.ToString(CultureInfo.InvariantCulture) + "}}";
}
