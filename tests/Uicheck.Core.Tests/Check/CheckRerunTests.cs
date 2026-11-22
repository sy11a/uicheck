using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// Triage step 3 read off the rerun as a whole (docs/cases/0003-feedback-loop, section 2.5; review 2, finding 1), on a
// plan with "on_fail": "continue": attempt 1 misses s4 (value); what the rerun meets before s4, or around it, decides.
// A stable miss is the rerun's own first non-pass; flaky needs the whole rerun to pass; the environment of the rerun is
// triaged as attempt 1's was. Anything else answers the rerun's own reason, never verified-mismatch or flaky.
public sealed class CheckRerunTests : IDisposable
{
    private const string Total = "get Order.Total";
    private const string Stalled = "site timeout: http://h/SO301000";
    private const string Rerun = "check-c1-2";

    private readonly TempDirectory _state = new();

    public CheckRerunTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // The review's input: in the rerun s2 answers an env-transient exit 4 and s4 misses again because s2 did not land.
    // Never verified-mismatch: the rerun's own reason (site-timeout, attempts used up: site-down next=wait, exit 4).
    [Fact]
    public async Task Rerun_AnEnvTransientStepBeforeTheSameMiss_IsNeverAMismatchAsync()
    {
        CheckHosts hosts = Hosts();
        _ = hosts[Rerun].On(Total, Stalled, 4);

        using CheckRan ran = await RunAsync(_state.Path, Check(), hosts);

        Assert.Equal(("unverified", "site-down", "wait"), ran.Words);
        Assert.Equal(4, ran.Exit);
        Assert.Equal(("s2", "site-timeout", "2"), (ran.Line.Step, ran.Line.Kind, ran.Line.Attempts));
        Assert.DoesNotContain("verified-mismatch", string.Join('\n', ran.Lines), StringComparison.Ordinal);
        Assert.DoesNotContain("stable", ran.Triage, StringComparer.Ordinal);
    }

    // The same rerun, but s4 now passes while s2 failed: never flaky (the rerun did not pass whole).
    [Fact]
    public async Task Rerun_TheMissedStepPassesWhileAnotherFailed_IsNeverFlakyAsync()
    {
        CheckHosts hosts = Hosts();
        _ = hosts[Rerun].On(Total, Stalled, 4).On(Status, Shown);

        using CheckRan ran = await RunAsync(_state.Path, Check(), hosts);

        Assert.Equal(("unverified", "site-down", "wait"), ran.Words);
        Assert.Equal(4, ran.Exit);
        Assert.DoesNotContain("flaky", ran.First, StringComparison.Ordinal);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, ran.Root.GetProperty("flaky").ValueKind);
    }

    // A rerun that meets a stale build cache, errors no step expects, or another build than the check's: unverified with
    // that reason, next=human, exit 1, whether s4 misses again or passes. Attempt 1 met none of them.
    [Theory]
    [InlineData("stale", false)]
    [InlineData("stale", true)]
    [InlineData("errors", false)]
    [InlineData("errors", true)]
    [InlineData("build", false)]
    [InlineData("build", true)]
    public async Task Rerun_ThatMeetsAnotherEnvironment_IsUnverifiedWithThatReasonAsync(string reason, bool passes)
    {
        CheckHosts hosts = Hosts();
        string middle = string.Empty;
        string more = string.Empty;
        if (reason is "stale")
        {
            middle = ",{\"id\":\"s3\",\"cmd\":\"cache\"}";
            _ = hosts.On("cache", "build=p\"b1\" page=p\"b1\" stale=no");
            _ = hosts[Rerun].On("cache", "build=p\"b2\" page=p\"b1\" stale=yes");
        }
        else if (reason is "errors")
        {
            middle = ",{\"id\":\"s3\",\"cmd\":\"errors\"}";
            _ = hosts.On("errors", "0 console, 0 page errors since mark 1");
            _ = hosts[Rerun].On("errors", "1 console, 0 page errors since mark 1");
        }
        else
        {
            more = "\"build\":\"p\\\"b1\\\"\",";
            _ = hosts[Rerun].On("open SO301000", "opened http://h/SO301000 title=p\"Sales Orders\" build=p\"b9\"");
        }

        if (passes)
        {
            _ = hosts[Rerun].On(Status, Shown);
        }

        using CheckRan ran = await RunAsync(_state.Path, Check(middle, more), hosts);

        Assert.Equal(("unverified", reason, "human"), ran.Words);
        Assert.Equal(1, ran.Exit);
        Assert.Equal("2", ran.Line.Attempts);
        Assert.DoesNotContain("verified-mismatch", ran.First, StringComparison.Ordinal);
        Assert.DoesNotContain("flaky", ran.First, StringComparison.Ordinal);
    }

    // The plain cases with "on_fail": "continue" still read as before: the same miss is the rerun's first non-pass
    // (verified-mismatch, triage stable), and a rerun that passes whole is flaky.
    [Theory]
    [InlineData(false, "verified-mismatch")]
    [InlineData(true, "flaky")]
    public async Task Rerun_ThePlainStableMissAndThePlainAlternation_KeepTheirVerdictsAsync(bool passes, string verdict)
    {
        CheckHosts hosts = Hosts();
        if (passes)
        {
            _ = hosts[Rerun].On(Status, Shown);
        }

        using CheckRan ran = await RunAsync(_state.Path, Check(), hosts);

        Assert.Equal((verdict, null, "human"), ran.Words);
        Assert.Equal(1, ran.Exit);
        Assert.Equal(("s4", "value", "2"), (ran.Line.Step, ran.Line.Kind, ran.Line.Attempts));
        Assert.Equal(passes ? ["environment", "rerun"] : ["environment", "rerun", "stable"], ran.Triage);
    }

    // Every session answers the open and s2 (Order.Total 1); s4 (Order.Status) misses in every session unless a test
    // scripts the rerun otherwise.
    private static CheckHosts Hosts() =>
        new CheckHosts().On("open SO301000", OpenOk).On(Total, "p\"1\"").On(Status, Other);

    // The check: open, s2 reads Order.Total, the middle step (if any), s4 reads Order.Status; the plan goes on after a
    // failed step; three attempts.
    private static string Check(string middle = "", string more = "")
    {
        string steps = "{\"id\":\"s0\",\"cmd\":\"mark\"}," + Open + "," + Get("s2", "Order.Total", "1") + middle + "," + Get("s4", "Order.Status", "Open");
        return Doc(more + Limits(), PlanOf(steps, ",\"limits\":{\"on_fail\":\"continue\"}"));
    }
}
