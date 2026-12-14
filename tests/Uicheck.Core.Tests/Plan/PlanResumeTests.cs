using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The previous run of a plan for --from: the latest result file of the plan id under <state>/plans/results whose run id
// is whole and whose planSha256 is that of the plan now; links, oversize files, bad JSON, another contract or plan, and a
// malformed run id are passed over.
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class PlanResumeTests : IDisposable
{
    private const string Sha = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string Other = "2222222222222222222222222222222222222222222222222222222222222222";

    private readonly TempDirectory _temp = new();

    public PlanResumeTests() => _ = Directory.CreateDirectory(Results);

    private string Results => Path.Combine(_temp.Path, "plans", "results");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void PreviousRun_NoResultsDirectory_IsNone()
    {
        Directory.Delete(Path.Combine(_temp.Path, "plans"), recursive: true);

        Assert.Null(PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Fact]
    public void PreviousRun_TwoRunsOfTheSameBytes_IsTheLatest()
    {
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        Write("p1-b.json", Result("p1", "r-20260101-120000001-bbbbbb", Sha));
        Write("p1-c.json", Result("p1", "r-20251231-235959999-cccccc", Sha));

        Assert.Equal("r-20260101-120000001-bbbbbb", PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    // The latest run ran other bytes: there is no previous run to resume, even though an older one matches.
    [Fact]
    public void PreviousRun_LatestRanOtherBytes_IsNone()
    {
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        Write("p1-b.json", Result("p1", "r-20260101-130000000-bbbbbb", Other));

        Assert.Null(PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Theory]
    [InlineData("{\"contract\":\"uicheck-result/2\",\"plan\":\"p1\",\"run\":\"r-20260101-130000000-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1-x\",\"run\":\"r-20260101-130000000-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-20260101-130000000-zzzzzz\"")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":7,\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-20260101-130000000-zzzzzz\"}")]
    [InlineData("[]")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-20260101-130000000-ZZZZZZ\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-99999999-999999999-zzzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-2026010x-130000000-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-20260101-1300000000-zzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"x-20260101-130000000-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    [InlineData("{\"contract\":\"uicheck-result/1\",\"plan\":\"p1\",\"run\":\"r-2026-01-01-13000000-zzzzzz\",\"planSha256\":\"" + Sha + "\"}")]
    public void PreviousRun_LaterFileThatIsNoResultOfThePlan_IsPassedOver(string json)
    {
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        Write("p1-z.json", json);

        Assert.Equal("r-20260101-120000000-aaaaaa", PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    // A planted file with a malformed run id and nothing else: no resume at all.
    [Fact]
    public void PreviousRun_OnlyAMalformedRunId_IsNone()
    {
        Write("p1-z.json", Result("p1", "r-20260101-130000000-zzzzzz; rm -rf", Sha));

        Assert.Null(PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Fact]
    public void PreviousRun_LinkToALaterResult_IsPassedOver()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        string elsewhere = Path.Combine(_temp.Path, "elsewhere.json");
        File.WriteAllText(elsewhere, Result("p1", "r-20260101-130000000-zzzzzz", Sha));
        _ = File.CreateSymbolicLink(Path.Combine(Results, "p1-z.json"), elsewhere);

        Assert.Equal("r-20260101-120000000-aaaaaa", PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Fact]
    public void PreviousRun_ResultsDirectoryIsALink_IsNone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string elsewhere = Path.Combine(_temp.Path, "elsewhere");
        _ = Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "p1-a.json"), Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        Directory.Delete(Results);
        _ = Directory.CreateSymbolicLink(Results, elsewhere);

        Assert.Null(PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Fact]
    public void PreviousRun_LaterFileOverSixtyFourKilobytes_IsPassedOver()
    {
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        string big = Result("p1", "r-20260101-130000000-zzzzzz", Sha);
        Write("p1-z.json", big[..^1] + ",\"pad\":\"" + new string('x', 64 * 1024) + "\"}");

        Assert.Equal("r-20260101-120000000-aaaaaa", PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    // Only files named <id>-*.json are read: another plan's latest run never counts.
    [Fact]
    public void PreviousRun_OtherPlansFile_IsNotRead()
    {
        Write("p1-a.json", Result("p1", "r-20260101-120000000-aaaaaa", Sha));
        Write("p2-z.json", Result("p1", "r-20260101-130000000-zzzzzz", Other));

        Assert.Equal("r-20260101-120000000-aaaaaa", PlanResume.PreviousRun(_temp.Path, "p1", Sha));
    }

    [Theory]
    [InlineData("r-20260101-120000000-abc123", "abc123")]
    [InlineData("r-20260101-120000000-ABC123", null)]
    [InlineData("r-20260101-120000000-abc12", null)]
    [InlineData("r-20260101-120000000-abc1234", null)]
    [InlineData("abc123", null)]
    public void Nonce_RunId_IsItsLastSixOfAToZAndDigits(string run, string? nonce) =>
        Assert.Equal(nonce, PlanResume.Nonce(run));

    private static string Result(string plan, string run, string sha) =>
        "{\"contract\":\"uicheck-result/1\",\"plan\":\"" + plan + "\",\"planSha256\":\"" + sha + "\",\"run\":\"" + run + "\",\"exit\":0}";

    private void Write(string name, string json) => File.WriteAllText(Path.Combine(Results, name), json);
}
