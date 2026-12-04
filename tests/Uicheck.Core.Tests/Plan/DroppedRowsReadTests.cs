using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The answers of a table that let rows or texts go, read by every reader of the answers. A net answer that says
// ", <k> older rows dropped" after its count counts the rows kept only: no reader takes it for a clean count, so an
// expectation of the count, the status or a value of a net never passes on it, a find reader never reads it as a count,
// and park refuses it. An errors answer counts every error, the ones whose texts went too: its counts are read whole
// with the note after them.
public sealed class DroppedRowsReadTests
{
    private const string Save = "POST /api/save 200 15 B";

    // The net answers that would pass on their visible rows, each with the words of a table that let rows go.
    public static TheoryData<string> DroppedNet { get; } = new(
        "0 matches, 120 older rows dropped",
        "0 matches, 1 older row dropped",
        "1 match, 1 older row dropped: " + Save,
        "2 matches, 4 older rows dropped: " + Save + "; " + Save);

    // ---- the readers ----

    [Theory]
    [MemberData(nameof(DroppedNet))]
    public void Net_AnAnswerWithDroppedRows_IsNoReading(string line)
    {
        Assert.Null(AnswerReading.Net(line, path: null));
        Assert.Null(AnswerReading.Net(line + " status=p\"Saved\"", "status"));
        Assert.Null(NetAnswerReader.Read(line, path: null));
    }

    // The control: the same answers without the words read as their count.
    [Theory]
    [InlineData("0 matches", 0)]
    [InlineData("1 match: " + Save, 1)]
    public void Net_TheSameAnswerWithoutTheWords_Reads(string line, int count) =>
        Assert.Equal(count, AnswerReading.Net(line, path: null)!.Count);

    // A find reader never reads a net answer that let rows go as a count of 0.
    [Theory]
    [MemberData(nameof(DroppedNet))]
    public void Find_AnAnswerWithDroppedRows_IsNoCount(string line) => Assert.Null(AnswerReading.Find(line));

    // The notes of the tabs never take the words of the dropped rows or texts off an answer.
    [Theory]
    [InlineData("0 matches, 120 older rows dropped")]
    [InlineData("1003 console, 2 page errors since mark 1; 5 error texts not kept; console: p\"x\"")]
    [InlineData("1 console, 0 page errors since mark 0; 1 error text not kept")]
    public void Notes_TheWordsOfATableThatLetRowsGo_AreNoNoteOfTheTabs(string line)
    {
        Assert.Equal(line, TabNoteReader.Without(line));
        Assert.Equal(line, TabNoteReader.Without(line + "; opened tab t2 http://h.example/b"));
    }

    // Park refuses a net step whose answer let rows go: the parked test could never assert its count.
    [Theory]
    [MemberData(nameof(DroppedNet))]
    public void Park_ANetStepWithDroppedRows_IsRefused(string line)
    {
        StepCall call = NetCall.Of(new ParkStep(1, "net", ["*save*"], address: null, locator: null, line + "; opened tab t2 http://h.example/b", code: 0, mark: 0));

        Assert.Equal("step 1 has an answer park cannot read", call.Error);
    }

    // The counts of an errors answer are read whole with the note of the texts that went after them.
    [Theory]
    [InlineData("1003 console, 2 page errors since mark 1; 5 error texts not kept; console: p\"flood error 5\"", 1003, 2)]
    [InlineData("0 console, 1001 page errors since mark 0; 1 error text not kept; page: p\"x\"", 0, 1001)]
    public void Errors_TheCountsBeforeTheNote_AreRead(string line, int console, int page) =>
        Assert.Equal<(int, int)?>((console, page), AnswerReading.Errors(line));

    // ---- the judge ----

    // A count that the visible rows would meet does not pass: the step fails as an answer of the net it cannot read.
    [Theory]
    [InlineData("0 matches, 120 older rows dropped", 0)]
    [InlineData("0 matches, 1 older row dropped", 0)]
    [InlineData("1 match, 1 older row dropped: " + Save, 1)]
    [InlineData("2 matches, 4 older rows dropped: " + Save + "; " + Save, 2)]
    public void Judge_ANetCountOnDroppedRows_Fails(string line, int count) =>
        Assert.Equal(("fail", "net"), Verdict(Net(new PlanExpect { Count = count }), line));

    [Theory]
    [MemberData(nameof(DroppedNet))]
    public void Judge_ANetStatusOnDroppedRows_Fails(string line) =>
        Assert.Equal(("fail", "net"), Verdict(Net(new PlanExpect { Status = 200 }), line));

    [Fact]
    public void Judge_ANetValueOnDroppedRows_Fails()
    {
        (string, string?) verdict = Verdict(Net(new PlanExpect { Value = "Saved" }, path: "status"), "1 match, 1 older row dropped: " + Save + " status=p\"Saved\"");

        Assert.Equal(("fail", "net"), verdict);
    }

    // A find whose count would be 0 on such an answer does not pass either.
    [Fact]
    public void Judge_AFindCountOnTheWordsOfDroppedRows_Fails() =>
        Assert.Equal("fail", Verdict(Judged("find", new PlanExpect { Count = 0 }), "0 matches, 120 older rows dropped").Status);

    // An errors expectation reads the true counts: more errors than the texts kept fail it, the true count meets it.
    [Theory]
    [InlineData(1000, 2, "fail")]
    [InlineData(1003, 1, "fail")]
    [InlineData(1003, 2, "pass")]
    public void Judge_ErrorsOnTheTrueCounts(int console, int page, string status)
    {
        const string Line = "1003 console, 2 page errors since mark 1; 5 error texts not kept; console: p\"flood error 5\"";

        Assert.Equal(status, Verdict(Judged("errors", new PlanExpect { Console = console, Page = page }), Line).Status);
    }

    // ---- a plan run ----

    // The plan step reads the answer as the host gave it, notes of the tabs and all: a count of 0 on a table that let
    // rows go fails, and the same answer without the words passes.
    [Theory]
    [InlineData("0 matches, 120 older rows dropped; opened tab t2 http://h.example/b", "s1 fail net")]
    [InlineData("0 matches; opened tab t2 http://h.example/b", "s1 pass")]
    public async Task Plan_ANetCountOfZeroOnDroppedRows_FailsAsync(string answer, string record)
    {
        ScriptHost host = new ScriptHost().On("net *save*", answer);

        PlanRunResult result = await PlanRunner.RunAsync(
            Compiled(Json(Step("s1", "net", ",\"glob\":\"*save*\",\"expect\":{\"count\":0}"))),
            host,
            host.Clock,
            asks: null,
            TestContext.Current.CancellationToken);

        Assert.Equal([record], Records(result));
    }

    private static PlanStep Net(PlanExpect expect, string? path = null) => Judged("net", expect, path);

    private static PlanStep Judged(string command, PlanExpect expect, string? path = null)
    {
        return new PlanStep
        {
            Id = "s1",
            Phase = PlanPhase.Steps,
            Command = command,
            Glob = command is "net" ? "*save*" : null,
            Path = path,
            Value = command is "find" ? "Save" : null,
            Expect = expect,
        };
    }

    private static (string Status, string? Why) Verdict(PlanStep step, string line)
    {
        StepVerdict verdict = StepJudge.Judge(step, 0, line);
        return (PlanRunner.Status(verdict.Status), verdict.Why);
    }
}
