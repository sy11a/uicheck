using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// A net answer lists its first matches and spills the rest to a file. A status or a value expects every match, and a
// match that spilled was not seen: on a spilled answer they fail as net, even when every listed match meets them. The
// count is the head of the answer and is judged with a spill as without one.
public sealed class NetSpillReadTests
{
    private const string Spill = "; +1 more: /s/spill-1.txt, uicheck more 1 --from 1";

    // Two matches, one listed, the other spilled.
    private const string Spilled = "2 matches: GET /a 200 15 B n=1" + Spill;

    // The same match listed whole.
    private const string Whole = "1 match: GET /a 200 15 B n=1";

    // ---- the reading ----

    // The head counts every match, the reading lists only those the answer shows.
    [Fact]
    public void Read_ASpilledAnswer_CountsEveryMatchAndListsTheShownOnes()
    {
        NetReading? reading = NetAnswerReader.Read(Spilled, "n");

        Assert.NotNull(reading);
        Assert.Equal(2, reading.Count);
        Assert.Equal(new NetReading.Match("GET", 200, "1"), Assert.Single(reading.Matches));
    }

    // ---- the judge on a spilled answer ----

    [Fact]
    public void Judge_AValueOnASpilledAnswer_FailsAsNet() =>
        Assert.Equal(("fail", "net", "n=1"), Verdict(Net(new PlanExpect { Value = "1" }, "n"), Spilled));

    [Fact]
    public void Judge_AStatusOnASpilledAnswer_FailsAsNet() =>
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Status = 200 }, "n"), Spilled));

    // Every listed match meets the status and the value, many of them listed, the rest spilled: still no pass.
    [Theory]
    [InlineData("3 matches: GET /a 200 15 B n=1; GET /a 200 16 B n=1; +1 more: /s/spill-1.txt, uicheck more 1 --from 2")]
    [InlineData("12 matches: GET /a 200 15 B n=1; GET /a 200 15 B n=1; +10 more: /s/spill-1.txt, uicheck more 1 --from 2")]
    public void Judge_ASpilledAnswerWhoseListedMatchesAllMeetIt_FailsAsNet(string line)
    {
        Assert.Equal(("fail", "net", "n=1"), Verdict(Net(new PlanExpect { Value = "1" }, "n"), line));
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Status = 200 }, "n"), line));
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Status = 200, Value = "1" }, "n"), line));
    }

    // A spilled answer without a path: its status is not seen for the spilled match either.
    [Fact]
    public void Judge_AStatusOnASpilledAnswerWithoutAPath_FailsAsNet() =>
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Status = 200 }), "2 matches: GET /a 200 15 B" + Spill));

    // The count is the head: it holds with a spill, and a count the head does not give fails on its count.
    [Fact]
    public void Judge_TheCountOfASpilledAnswer_IsTheHead()
    {
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Count = 2 }, "n"), Spilled));
        Assert.Equal(("fail", "count", "3 matches"), Verdict(Net(new PlanExpect { Count = 3 }, "n"), Spilled));
    }

    // A count with a status on a spilled answer: the count holds, the status does not.
    [Fact]
    public void Judge_ACountAndAStatusOnASpilledAnswer_FailsOnTheStatus() =>
        Assert.Equal(("fail", "net", "status 200"), Verdict(Net(new PlanExpect { Count = 2, Status = 200 }, "n"), Spilled));

    // ---- the same match listed whole ----

    [Fact]
    public void Judge_TheSameMatchListedWhole_PassesTheValueAndTheStatus()
    {
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Value = "1" }, "n"), Whole));
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Status = 200 }, "n"), Whole));
        Assert.Equal(("pass", null, null), Verdict(Net(new PlanExpect { Count = 1, Status = 200, Value = "1" }, "n"), Whole));
    }

    // A rest that is not the count less the listed matches is no reading at all: it fails as net, the count too.
    [Fact]
    public void Judge_ARestThatDoesNotAddUp_IsNoReading()
    {
        const string Wrong = "3 matches: GET /a 200 15 B n=1" + Spill;

        Assert.Null(NetAnswerReader.Read(Wrong, "n"));
        Assert.Equal(("fail", "net", "3 matches"), Verdict(Net(new PlanExpect { Count = 3 }, "n"), Wrong));
    }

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
