using System.Globalization;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The comparison of an answer with its expectation, on the documented answer lines: every expectation kind on its
// answer shape, the miss and hidden answers, and the exits 2, 3 and 4 the step did not expect.
public sealed class StepJudgeTests
{
    [Theory]
    [InlineData(0, "p\"Open\"", "pass", null, null)]
    [InlineData(1, "unknown field: Order.Nope", "fail", "miss", "exit 0")]
    [InlineData(1, "not found: css:#x", "fail", "miss", "exit 0")]
    [InlineData(1, "0 matches: \"Save\"", "fail", "miss", "exit 0")]
    [InlineData(1, "unknown ref: e9", "fail", "miss", "exit 0")]
    [InlineData(1, "not shown: Order.ShipVia on tab b\"Shipping\"; act Shipping", "fail", "hidden", "exit 0")]
    [InlineData(1, "0 visible; 2 hidden: e1 e2", "fail", "hidden", "exit 0")]
    [InlineData(1, "something else", "fail", "exit", "exit 0")]
    [InlineData(2, "bad selector", "fail", "usage", null)]
    [InlineData(3, "site unavailable", "error", "site", null)]
    [InlineData(4, "timeout after 5s", "error", "timeout", null)]
    public void Judge_NoExpectation_WantsExitZero(int code, string line, string status, string? why, string? want) =>
        Assert.Equal((status, why, want), Verdict(Step("act"), code, line));

    [Theory]
    [InlineData(1, 1, "refused", "pass", null, null)]
    [InlineData(1, 0, "done", "fail", "exit", "exit 1")]
    [InlineData(0, 1, "unknown field: X", "fail", "miss", "exit 0")]
    [InlineData(3, 3, "login expired", "pass", null, null)]
    [InlineData(4, 4, "timeout", "pass", null, null)]
    [InlineData(1, 4, "timeout", "error", "timeout", null)]
    [InlineData(1, 3, "login expired: run uicheck login lab", "error", "site", null)]
    [InlineData(0, 2, "bad arguments", "fail", "usage", null)]
    public void Judge_ExitExpected_ComparesTheCode(int exit, int code, string line, string status, string? why, string? want) =>
        Assert.Equal((status, why, want), Verdict(Step("act", new PlanExpect { Exit = exit }), code, line));

    [Theory]
    [InlineData("p\"Open\"", "pass", null)]
    [InlineData("p\"On Hold\"", "fail", "value")]
    [InlineData("p\"open\"", "fail", "value")]
    [InlineData("p\"Open \"", "fail", "value")]
    [InlineData("p\"Ope…(+3)\"", "fail", "cut")]
    [InlineData("p\"Open\" more", "fail", "value")]
    [InlineData("25 rows", "fail", "value")]
    [InlineData("Open", "fail", "value")]
    public void Judge_GetValue_ComparesTheUnquotedTextExactly(string line, string status, string? why) =>
        Assert.Equal((status, why, status is "pass" ? null : "Open"), Verdict(Get(new PlanExpect { Value = "Open" }), 0, line));

    [Fact]
    public void Judge_GetValueWithEscapes_ComparesTheUnescapedText() =>
        Assert.Equal(("pass", null, null), Verdict(Get(new PlanExpect { Value = "a \"b\" \\ c" }), 0, "p\"a \\\"b\\\" \\\\ c\""));

    // A press whose element does not hold the focus fails as one whose element is not shown: hidden. A press without an
    // address whose key would not reach the frame stays a miss.
    [Theory]
    [InlineData("no focus: css:#x", "hidden")]
    [InlineData("not shown: css:#x", "hidden")]
    [InlineData("no focus in frame: the focus is outside it, press with an address or focus an element of the frame first", "miss")]
    public void Judge_PressThatTakesNoFocus_IsHiddenAsNotShown(string line, string why) =>
        Assert.Equal(("fail", why, "exit 0"), Verdict(Step("press", value: "Enter"), 1, line));

    [Theory]
    [InlineData("unknown field: Order.Nope", "miss")]
    [InlineData("not shown: Order.ShipVia on tab b\"Shipping\"; act Shipping", "hidden")]
    public void Judge_GetValueOnAMiss_NamesTheMiss(string line, string why) =>
        Assert.Equal(("fail", why, "Open"), Verdict(Get(new PlanExpect { Value = "Open" }), 1, line));

    [Theory]
    [InlineData("p\"C-1\"", "fail", "value")]
    [InlineData("p\"C-2\"", "pass", null)]
    [InlineData("p\"C-…(+1)\"", "pass", null)]
    [InlineData("3 rows", "fail", "value")]
    public void Judge_GetNot_FailsOnlyOnTheExactText(string line, string status, string? why) =>
        Assert.Equal((status, why, status is "pass" ? null : "not C-1"), Verdict(Get(new PlanExpect { Not = "C-1" }), 0, line));

    [Fact]
    public void Judge_GetNotAndValue_ChecksBoth()
    {
        PlanStep step = Get(new PlanExpect { Value = "Open", Not = "Closed" });

        Assert.Equal(("pass", null, null), Verdict(step, 0, "p\"Open\""));
        Assert.Equal(("fail", "value", "not Closed"), Verdict(step, 0, "p\"Closed\""));
        Assert.Equal(("fail", "value", "Open"), Verdict(step, 0, "p\"Hold\""));
    }

    [Theory]
    [InlineData("p\"12480\"", 12480, 0, "pass", null)]
    [InlineData("p\"12,480.00\"", 12480, 0, "pass", null)]
    [InlineData("p\" 12,480.00 \"", 12480, 0, "pass", null)]
    [InlineData("p\"-3.5\"", -3.5, 0, "pass", null)]
    [InlineData("p\"12,481\"", 12480, 0, "fail", "num")]
    [InlineData("p\"12,481\"", 12480, 1, "pass", null)]
    [InlineData("p\"12,482\"", 12480, 1, "fail", "num")]
    [InlineData("p\"1.5e3\"", 1500, 0, "fail", "num")]
    [InlineData("p\"$12\"", 12, 0, "fail", "num")]
    [InlineData("p\"abc\"", 1, 0, "fail", "num")]
    [InlineData("p\"12…(+3)\"", 12, 0, "fail", "cut")]
    [InlineData("4 rows", 4, 0, "fail", "num")]
    public void Judge_GetNum_ParsesInvariantWithGroupCommasDropped(string line, double num, double tol, string status, string? why)
    {
        PlanExpect expect = new() { Num = (decimal)num, Tol = (decimal)tol };

        (string got, string? gotWhy, _) = Verdict(Get(expect), 0, line);

        Assert.Equal((status, why), (got, gotWhy));
    }

    [Fact]
    public void Judge_GetNum_WantsTheNumberAndItsTolerance()
    {
        Assert.Equal(("fail", "num", "12480"), Verdict(Get(new PlanExpect { Num = 12480 }), 0, "p\"1\""));
        Assert.Equal(("fail", "num", "12480 ±0.5"), Verdict(Get(new PlanExpect { Num = 12480, Tol = 0.5m }), 0, "p\"1\""));
    }

    // A compact number (K, M, B) is a range of half a unit of its last digit on either side; it passes only when the
    // whole range lies within the tolerance, so never at a tolerance of 0. 24.99K is 24985 to 24995.
    [Theory]
    [InlineData("p\"24.99K\"", "24990", "5", "pass")]
    [InlineData("p\"24.99K\"", "24990", "4.99", "fail")]
    [InlineData("p\"24.99K\"", "24990", "0", "fail")]
    [InlineData("p\"24.99K\"", "24991", "5", "fail")]
    [InlineData("p\"24.99K\"", "24989", "5", "fail")]
    [InlineData("p\"24.99K\"", "24991", "6", "pass")]
    [InlineData("p\"1.2M\"", "1200000", "50000", "pass")]
    [InlineData("p\"1.2M\"", "1200000", "49999", "fail")]
    [InlineData("p\"3B\"", "3000000000", "500000000", "pass")]
    [InlineData("p\"3B\"", "3000000000", "499999999", "fail")]
    [InlineData("p\"-1.5K\"", "-1500", "50", "pass")]
    [InlineData("p\"-1.5K\"", "-1500", "49", "fail")]
    public void Judge_GetNumOnACompactNumber_PassesOnlyWhenTheWholeRangeIsWithinTheTolerance(
        string line, string num, string tol, string status)
    {
        PlanExpect expect = new()
        {
            Num = decimal.Parse(num, CultureInfo.InvariantCulture),
            Tol = decimal.Parse(tol, CultureInfo.InvariantCulture),
        };

        (string got, string? why, _) = Verdict(Get(expect), 0, line);

        Assert.Equal((status, status is "pass" ? null : "num"), (got, why));
    }

    // A % is the number shown, not divided by 100, and exact.
    [Theory]
    [InlineData("p\"-45%\"", -45, 0, "pass")]
    [InlineData("p\"0%\"", 0, 0, "pass")]
    [InlineData("p\"+20%\"", 20, 0, "pass")]
    [InlineData("p\"-45%\"", -0.45, 0, "fail")]
    [InlineData("p\"-45%\"", -44, 0, "fail")]
    [InlineData("p\"-45%\"", -44, 1, "pass")]
    public void Judge_GetNumOnAPercent_ComparesTheNumberShown(string line, double num, double tol, string status)
    {
        PlanExpect expect = new() { Num = (decimal)num, Tol = (decimal)tol };

        (string got, string? why, _) = Verdict(Get(expect), 0, line);

        Assert.Equal((status, status is "pass" ? null : "num"), (got, why));
    }

    // A form that is no shown number fails as any other non-number does, with the same wanted text.
    [Theory]
    [InlineData("p\"24.99 K\"")]
    [InlineData("p\"24.99k\"")]
    [InlineData("p\"K\"")]
    [InlineData("p\"%\"")]
    [InlineData("p\"20%%\"")]
    [InlineData("p\"1e3\"")]
    [InlineData("p\"\u221245%\"")]
    [InlineData("p\"249\u00A0900\"")]
    [InlineData("p\"9999999999999999999999999999B\"")]
    public void Judge_GetNumOnAnotherForm_IsTheNumFail(string line) =>
        Assert.Equal(("fail", "num", "24990 ±5"), Verdict(Get(new PlanExpect { Num = 24990, Tol = 5 }), 0, line));

    [Fact]
    public void Judge_GetNumOnACompactNumber_WantsTheNumberAndItsTolerance() =>
        Assert.Equal(("fail", "num", "24990 ±4.99"), Verdict(Get(new PlanExpect { Num = 24990, Tol = 4.99m }), 0, "p\"24.99K\""));

    // A page value outside decimal's range, or whose difference with the expectation overflows decimal, is a non-pass
    // of the step, never an exception out of the judge.
    [Theory]
    [InlineData("p\"-79,228,162,514,264,337,593,543,950,335\"", "79228162514264337593543950335", "1")]
    [InlineData("p\"79228162514264337593543950335\"", "-79228162514264337593543950335", "1")]
    [InlineData("p\"79228162514264337593543950335\"", "-1", "0")]
    [InlineData("p\"99999999999999999999999999999999\"", "0", "0")]
    public void Judge_GetNumThatOverflows_IsANonPassNotAnException(string line, string num, string tol)
    {
        PlanExpect expect = new()
        {
            Num = decimal.Parse(num, CultureInfo.InvariantCulture),
            Tol = decimal.Parse(tol, CultureInfo.InvariantCulture),
        };

        (string status, _, _) = Verdict(Get(expect), 0, line);

        Assert.NotEqual("pass", status, StringComparer.Ordinal);
    }

    // A lone surrogate escaped in a quote (p"\ud800") reads as no text: a plain fail of the check, never an exception.
    [Fact]
    public void Judge_LoneSurrogateInAQuote_IsAPlainFail()
    {
        const string Line = "p\"\\ud800\"";

        Assert.Equal(("fail", "value", "x"), Verdict(Get(new PlanExpect { Value = "x" }), 0, Line));
        Assert.Equal(("fail", "num", "1"), Verdict(Get(new PlanExpect { Num = 1 }), 0, Line));
        Assert.Equal(("fail", "value", "not x"), Verdict(Get(new PlanExpect { Not = "x" }), 0, Line));
        Assert.Equal(
            ("fail", "net", "status=x"),
            Verdict(Step("net", new PlanExpect { Value = "x" }, path: "status"), 0, "1 match: POST /api/save 200 15 B status=" + Line));
    }

    [Theory]
    [InlineData("25 rows", 25, null, "pass", null, null)]
    [InlineData("25 rows (p\"1 - 25 of 25\")", 25, null, "pass", null, null)]
    [InlineData("24 rows", 25, null, "fail", "rows", "25 rows")]
    [InlineData("25 rows (p\"x\") more", 25, null, "fail", "rows", "25 rows")]
    [InlineData("25 rows", null, 20, "pass", null, null)]
    [InlineData("25 rows", null, 25, "pass", null, null)]
    [InlineData("25 rows", null, 26, "fail", "rows", "at least 26 rows")]
    [InlineData("p\"25\"", 25, null, "fail", "rows", "25 rows")]
    public void Judge_GetRows_ReadsTheRowsOfTheGrid(string line, int? rows, int? min, string status, string? why, string? want) =>
        Assert.Equal((status, why, want), Verdict(Get(new PlanExpect { Rows = rows, MinRows = min }), 0, line));

    [Fact]
    public void Judge_GetRowsOnAMiss_NamesTheMiss() =>
        Assert.Equal(("fail", "miss", "25 rows"), Verdict(Get(new PlanExpect { Rows = 25 }), 1, "unknown field: Lines"));

    [Theory]
    [InlineData("1 match: POST /api/save 200 15 B", 1, "pass", null, null)]
    [InlineData("2 matches: POST /api/save 200 15 B; POST /api/save 200 16 B", 1, "fail", "count", "1 matches")]
    [InlineData("0 matches", 1, "fail", "count", "1 matches")]
    [InlineData("0 matches", 0, "pass", null, null)]
    [InlineData("1 match: POST /api/save pending", 1, "fail", "net", "1 matches")]
    [InlineData("no such answer", 1, "fail", "net", "1 matches")]
    public void Judge_NetCount_ComparesTheMatches(string line, int count, string status, string? why, string? want) =>
        Assert.Equal((status, why, want), Verdict(Net(new PlanExpect { Count = count }), 0, line));

    [Theory]
    [InlineData("1 match: POST /api/save 200 15 B", "pass")]
    [InlineData("2 matches: POST /api/save 200 15 B; POST /api/save 200 1,024 B", "pass")]
    [InlineData("2 matches: POST /api/save 200 15 B; POST /api/save 500 15 B", "fail")]
    [InlineData("1 match: POST /api/save 302 15 B", "fail")]
    [InlineData("0 matches", "fail")]
    [InlineData("garbage", "fail")]
    public void Judge_NetStatus_EveryListedMatchHasIt(string line, string status)
    {
        (string got, string? why, string? want) = Verdict(Net(new PlanExpect { Status = 200 }), 0, line);

        Assert.Equal(status is "pass" ? ("pass", null, null) : ("fail", "net", "status 200"), (got, why, want));
    }

    [Theory]
    [InlineData("1 match: POST /api/save 200 15 B status=p\"Saved\"", "Saved", "pass")]
    [InlineData("1 match: POST /api/save 200 15 B status=p\"Failed\"", "Saved", "fail")]
    [InlineData("1 match: POST /api/save 200 15 B status=3", "3", "pass")]
    [InlineData("1 match: POST /api/save 200 15 B status=true", "true", "pass")]
    [InlineData("1 match: POST /api/save 200 15 B status=missing", "Saved", "fail")]
    [InlineData("1 match: POST /api/save 200 15 B status=p\"Sav…(+2)\"", "Sav", "fail")]
    [InlineData("1 match: POST /api/save 200 15 B", "Saved", "fail")]
    [InlineData("2 matches: POST /a 200 1 B status=p\"Saved\"; POST /a 200 1 B status=p\"No\"", "Saved", "fail")]
    public void Judge_NetValue_ComparesThePathOfEveryMatch(string line, string value, string status)
    {
        PlanStep step = Step("net", new PlanExpect { Value = value }, path: "status");

        (string got, string? why, string? want) = Verdict(step, 0, line);

        Assert.Equal(status is "pass" ? ("pass", null, null) : ("fail", "net", "status=" + value), (got, why, want));
    }

    [Theory]
    [InlineData("0 console, 0 page errors since mark 1", null, null, "pass")]
    [InlineData("1 console, 0 page errors since mark 1: console p\"x\"", null, null, "fail")]
    [InlineData("0 console, 1 page errors since mark 1: page p\"x\"", null, null, "fail")]
    [InlineData("2 console, 0 page errors since mark 1", 2, null, "pass")]
    [InlineData("3 console, 0 page errors since mark 1", 2, null, "fail")]
    [InlineData("0 console, 1 page errors since mark 0", null, 1, "pass")]
    [InlineData("errors? none", null, null, "fail")]
    public void Judge_Errors_AtMostTheCountsSinceTheMark(string line, int? console, int? page, string status)
    {
        PlanExpect expect = new() { Console = console ?? 0, Page = page ?? 0 };
        string want = string.Create(CultureInfo.InvariantCulture, $"at most {console ?? 0} console, {page ?? 0} page");

        (string got, string? why, string? wanted) = Verdict(Step("errors", expect), 0, line);

        Assert.Equal(status is "pass" ? ("pass", null, null) : ("fail", "errors", want), (got, why, wanted));
    }

    [Theory]
    [InlineData("build=p\"7\" page=p\"7\" stale=no from_cache=no transfer=10 delivery=network", "no", "pass")]
    [InlineData("build=p\"7\" page=p\"6\" stale=yes from_cache=yes transfer=0 delivery=cache", "yes", "pass")]
    [InlineData("build=p\"7\" page=p\"7\" stale=no from_cache=no transfer=10 delivery=network", "yes", "fail")]
    [InlineData("build=p\"x stale=yes\" page=p\"7\" stale=no from_cache=no", "yes", "fail")]
    [InlineData("build=unknown page=p\"7\" stale=unknown", "no", "fail")]
    [InlineData("build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown", "no", "fail")]
    [InlineData("build=p\"b1\" page=unknown stale=unknown from_cache=unknown transfer=unknown delivery=unknown", "yes", "fail")]
    [InlineData("stale=no", "no", "fail")]
    public void Judge_CacheStale_ReadsTheVerdictOfTheLine(string line, string stale, string status)
    {
        (string got, string? why, string? want) = Verdict(Step("cache", new PlanExpect { Stale = stale }), 0, line);

        Assert.Equal(status is "pass" ? ("pass", null, null) : ("fail", "stale", "stale=" + stale), (got, why, want));
    }

    [Theory]
    [InlineData("1 match: textbox p\"Description\" e1", 1, null, "pass", null, null)]
    [InlineData("2 matches: textbox p\"A\" e1; textbox p\"B\" e2", 1, null, "fail", "count", "1 matches")]
    [InlineData("2 matches: textbox p\"A\" e1; textbox p\"B\" e2", null, 1, "pass", null, null)]
    [InlineData("1 match: textbox p\"A\" e1", null, 2, "fail", "count", "at least 2 matches")]
    [InlineData("0 matches: \"Description\"", 1, null, "fail", "miss", "1 matches")]
    [InlineData("0 visible; 2 hidden: e1 e2", null, 1, "fail", "hidden", "at least 1 matches")]
    [InlineData("0 matches: \"Description\"", 0, null, "pass", null, null)]
    [InlineData("whatever", 1, null, "fail", "count", "1 matches")]
    public void Judge_Find_ComparesTheMatchCount(string line, int? count, int? min, string status, string? why, string? want)
    {
        int code = line.StartsWith('0') ? 1 : 0;

        Assert.Equal((status, why, want), Verdict(Step("find", new PlanExpect { Count = count, Min = min }, value: "Description"), code, line));
    }

    // A comparing expectation with no exit key compares the answer whatever the code, but exit 3 and 4 stay errors.
    [Theory]
    [InlineData(3, "error", "site")]
    [InlineData(4, "error", "timeout")]
    [InlineData(2, "fail", "usage")]
    public void Judge_ComparingExpectationOnAnErrorExit_IsTheError(int code, string status, string why) =>
        Assert.Equal((status, why, null), Verdict(Get(new PlanExpect { Value = "Open" }), code, "p\"Open\""));

    // An open that names a status passes on the answer of that status only; another status or none fails as value,
    // want "status N".
    [Theory]
    [InlineData(500, "opened http://h/SO301000 status=500", "pass", null, null)]
    [InlineData(404, "opened http://h/SO301000 status=404", "pass", null, null)]
    [InlineData(500, "opened http://h/SO301000 status=503", "fail", "value", "status 500")]
    [InlineData(500, "opened http://h/SO301000 status=404", "fail", "value", "status 500")]
    [InlineData(500, "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"b1\"", "fail", "value", "status 500")]
    public void Judge_OpenWithAStatus_PassesOnThatStatusOnly(int expected, string line, string status, string? why, string? want) =>
        Assert.Equal((status, why, want), Verdict(Step("open", new PlanExpect { Status = expected }), 0, line));

    // An answer of a frame that went looked at nothing: it fails as frame-gone whatever the step expects, an exit 1 that
    // wants the element absent and a find that wants no match too.
    [Theory]
    [InlineData("act", "frame gone: css:#x")]
    [InlineData("act", "frame gone: act")]
    [InlineData("get", "frame gone: Order.Status")]
    [InlineData("press", "frame gone: press")]
    public void Judge_FrameGoneOnAnExitOneExpectation_FailsAsFrameGone(string command, string line) =>
        Assert.Equal(("fail", "frame-gone", "exit 1"), Verdict(Step(command, new PlanExpect { Exit = 1 }), 1, line));

    [Theory]
    [InlineData("frame gone: Description")]
    [InlineData("frame gone: find")]
    public void Judge_FrameGoneOnAFindThatWantsNoMatch_FailsAsFrameGone(string line)
    {
        PlanStep step = Step("find", new PlanExpect { Count = 0 }, value: "Description");

        Assert.Equal(("fail", "frame-gone", "0 matches"), Verdict(step, 1, line));
    }

    [Fact]
    public void Judge_FrameGoneWithoutAnExpectation_FailsAsFrameGone() =>
        Assert.Equal(("fail", "frame-gone", "exit 0"), Verdict(Step("act"), 1, "frame gone: css:#x"));

    // A switch to a frame that is not there is no frame that went: an exit 1 the step expects passes.
    [Fact]
    public void Judge_NoFrameOnAFrameStepThatExpectsExitOne_Passes() =>
        Assert.Equal(("pass", null, null), Verdict(Step("frame", new PlanExpect { Exit = 1 }, value: "#x"), 1, "no frame #x"));

    private static PlanStep Get(PlanExpect expect) => Step("get", expect);

    private static PlanStep Net(PlanExpect expect) => Step("net", expect);

    private static PlanStep Step(string command, PlanExpect? expect = null, string? path = null, string? value = null)
    {
        return new PlanStep
        {
            Id = "s1",
            Phase = PlanPhase.Steps,
            Command = command,
            Addr = command is "get" or "act" ? "Order.Status" : null,
            Glob = command is "net" ? "*save*" : null,
            Path = path,
            Value = value,
            Expect = expect ?? PlanExpect.None,
        };
    }

    private static (string Status, string? Why, string? Want) Verdict(PlanStep step, int code, string line)
    {
        StepVerdict verdict = StepJudge.Judge(step, code, line);
        return (PlanRunner.Status(verdict.Status), verdict.Why, verdict.Want);
    }
}
