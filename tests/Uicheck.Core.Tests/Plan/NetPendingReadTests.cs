using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The value of a JSON path whose body did not come in within the wait of the net: the bare word pending. It was not
// read, so every reader of the answers gives up on it as on a table that let rows go: no expectation of the value, the
// count or the status of such a step passes, whatever it expects, and park refuses the step. A string of the body that
// spells one of the bare words of the answer (missing, not-json, pending) is a quote and stays page text: it meets the
// text it holds, never the bare word. A value the answer cut meets nothing.
public sealed class NetPendingReadTests
{
    private const string Ping = "GET /a 200 pending";

    private const string Save = "POST /api/save 200 15 B";

    // The net answers with a value that was not read, in each shape of the table.
    public static TheoryData<string> PendingNet { get; } = new(
        "1 match: " + Ping + " n=pending",
        "2 matches: " + Ping + " n=pending; " + Ping + " n=pending",
        "2 matches: GET /a 200 15 B n=p\"read\"; " + Ping + " n=pending",
        "2 matches: " + Ping + " n=pending; GET /a 200 15 B n=p\"read\"",
        "3 matches: GET /a 200 15 B n=1; " + Ping + " n=pending; +1 more: /s/spill-1.txt, uicheck more 1 --from 3");

    // ---- the readers ----

    [Theory]
    [MemberData(nameof(PendingNet))]
    public void Net_AValueThatWasNotRead_IsNoReading(string line)
    {
        Assert.Null(NetAnswerReader.Read(line, "n"));
        Assert.Null(AnswerReading.Net(line, "n"));
    }

    [Fact]
    public void Net_TheLineOfTheNetCommand_IsNoReading() =>
        Assert.Null(NetAnswerReader.Read("1 match: GET /a 200 pending n=pending", "n"));

    // A string of the body that says pending is a quote: it reads as a match with that quote.
    [Fact]
    public void Net_AStringThatSaysPending_ReadsAsItsQuote()
    {
        NetReading? reading = NetAnswerReader.Read("1 match: GET /a 200 15 B n=p\"pending\"", "n");

        Assert.NotNull(reading);
        Assert.Equal(1, reading.Count);
        Assert.Equal(new NetReading.Match("GET", 200, "p\"pending\""), Assert.Single(reading.Matches));
    }

    // The words of a body that came in still read: a missing path and a body that is not JSON are answers.
    [Theory]
    [InlineData("missing")]
    [InlineData("not-json")]
    public void Net_TheOtherWords_Read(string word)
    {
        NetReading? reading = NetAnswerReader.Read("1 match: GET /a 200 15 B n=" + word, "n");

        Assert.Equal(word, Assert.Single(reading!.Matches).Value);
    }

    // ---- the judge on a value that was not read ----

    [Theory]
    [InlineData("1 match: " + Ping + " n=pending", "pending")]
    [InlineData("1 match: " + Ping + " n=pending", "not-json")]
    [InlineData("1 match: " + Ping + " n=pending", "Saved")]
    [InlineData("2 matches: GET /a 200 15 B n=p\"read\"; " + Ping + " n=pending", "read")]
    public void Judge_ANetValueOnAValueThatWasNotRead_FailsAsNet(string line, string value) =>
        Assert.Equal(("fail", "net", "n=" + value), Verdict(Net(new PlanExpect { Value = value }, "n"), line));

    [Theory]
    [InlineData("1 match: " + Ping + " n=pending", 1, "1 matches")]
    [InlineData("2 matches: " + Ping + " n=pending; " + Ping + " n=pending", 2, "2 matches")]
    public void Judge_ANetCountOnAValueThatWasNotRead_FailsAsNet(string line, int count, string want) =>
        Assert.Equal(("fail", "net", want), Verdict(Net(new PlanExpect { Count = count }, "n"), line));

    [Fact]
    public void Judge_ANetStatusOnAValueThatWasNotRead_FailsAsNet() =>
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Status = 200 }, "n"), "1 match: " + Ping + " n=pending"));

    // Every key at once fails on the first it reads, the count.
    [Fact]
    public void Judge_EveryKeyOnAValueThatWasNotRead_FailsAsNet()
    {
        PlanExpect expect = new() { Count = 1, Status = 200, Value = "pending" };

        Assert.Equal(("fail", "net", "1 matches"), Verdict(Net(expect, "n"), "1 match: " + Ping + " n=pending"));
    }

    // The same net without a path lists no value: its count and its status are read as before.
    [Fact]
    public void Judge_TheSameNetWithoutAPath_ReadsTheCountAndTheStatus()
    {
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Count = 1 }), "1 match: " + Ping));
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Count = 1, Status = 200 }), "1 match: " + Ping));
    }

    // ---- the judge on the words and the strings that spell them ----

    // A quote of page text never meets the bare word it spells; a value the answer cut meets nothing.
    [Theory]
    [InlineData("p\"not-json\"", "not-json")]
    [InlineData("p\"missing\"", "missing")]
    [InlineData("p\"pending\"", "pending")]
    [InlineData("1234…", "1234…")]
    [InlineData("1234…", "1234")]
    [InlineData("p\"Sav…(+2)\"", "Sav…(+2)")]
    [InlineData("missing", "p\"missing\"")]
    [InlineData("missing", "Missing")]
    [InlineData("not-json", " not-json")]
    [InlineData("p\"Saved\"", "p\"Saved\"")]
    [InlineData("p\"Saved\"", "saved")]
    [InlineData("3", "p\"3\"")]
    [InlineData("3", "3.0")]
    [InlineData("true", "True")]
    [InlineData("null", "")]
    public void Judge_ATokenThatIsNotTheExpectedValue_FailsAsNet(string token, string value) =>
        Assert.Equal(("fail", "net", "status=" + value), Verdict(Net(new PlanExpect { Value = value }, "status"), Line(token)));

    // A bare word meets the same word, a bare number, boolean or null the same text, a quote the text it holds.
    [Theory]
    [InlineData("not-json", "not-json")]
    [InlineData("missing", "missing")]
    [InlineData("3", "3")]
    [InlineData("-1.5e3", "-1.5e3")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    [InlineData("null", "null")]
    [InlineData("p\"Saved\"", "Saved")]
    [InlineData("p\"3\"", "3")]
    [InlineData("p\"true\"", "true")]
    [InlineData("p\"PENDING\"", "PENDING")]
    [InlineData("p\"Not-Json\"", "Not-Json")]
    [InlineData("p\" missing\"", " missing")]
    [InlineData("p\"\"", "")]
    public void Judge_ATokenThatIsTheExpectedValue_Passes(string token, string value) =>
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Value = value }, "status"), Line(token)));

    // Every listed match must meet it: a quote that spells the word beside the word itself fails.
    [Fact]
    public void Judge_AQuoteThatSpellsTheWordBesideTheWord_FailsAsNet()
    {
        const string Both = "2 matches: " + Save + " status=missing; " + Save + " status=p\"missing\"";

        Assert.Equal(("fail", "net", "status=missing"), Verdict(Net(new PlanExpect { Value = "missing" }, "status"), Both));
    }

    // ---- park ----

    // Park refuses a net step whose value was not read: the parked test could never assert it.
    [Theory]
    [MemberData(nameof(PendingNet))]
    public void Park_ANetStepWhoseValueWasNotRead_IsRefused(string line)
    {
        StepCall call = NetCall.Of(new ParkStep(1, "net", ["*a*", "n"], address: null, locator: null, line + "; opened tab t2 http://h.example/b", code: 0, mark: 0));

        Assert.Equal("step 1 has an answer park cannot read", call.Error);
    }

    // The same step whose body said pending as a string is parked with its quote.
    [Fact]
    public void Park_ANetStepWhoseStringSaysPending_IsParkedWithItsQuote()
    {
        StepCall call = NetCall.Of(new ParkStep(1, "net", ["*a*", "n"], address: null, locator: null, "1 match: GET /a 200 15 B n=p\"pending\"", code: 0, mark: 0));

        Assert.Null(call.Error);
        Assert.Contains("new NetExpect(\"GET\", 200, \"p\\u0022pending\\u0022\")", call.Call, StringComparison.Ordinal);
    }

    private static string Line(string token) => "1 match: " + Save + " status=" + token;

    private static PlanStep Net(PlanExpect expect, string? path = null)
    {
        return new PlanStep
        {
            Id = "s1",
            Phase = PlanPhase.Steps,
            Command = "net",
            Glob = "*a*",
            Path = path,
            Expect = expect,
        };
    }

    private static (string Status, string? Why, string? Want) Verdict(PlanStep step, string line)
    {
        StepVerdict verdict = StepJudge.Judge(step, 0, line);
        return (PlanRunner.Status(verdict.Status), verdict.Why, verdict.Want);
    }
}
