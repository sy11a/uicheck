using System.Text.Json;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// A browser restart in a check whose main steps switch a tab or a frame, through the controller: the attempt that meets
// it ends with the error restart (an env-transient reason): a backoff and the next attempt; when the attempts run out,
// unverified restart next=wait, exit 4. A restart a shot met is the next step's to meet. A check with no tab or frame step
// keeps the warning and its verdict.
public sealed class CheckRestartScopeTests : IDisposable
{
    private const string Restarted = "browser restarted: reopened http://h/SO301000, marks lost; ";

    private readonly TempDirectory _state = new();

    public CheckRestartScopeTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // The step that switches the scope, s2: a switch of tab or a frame (neither writes).
    public static TheoryData<string> Switches { get; } =
    [
        "{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"t1\"}",
        "{\"id\":\"s2\",\"cmd\":\"frame\",\"value\":\"#x\"}",
    ];

    // A restart in every attempt: unverified restart next=wait, exit 4, after two backoffs, naming the read that met it.
    [Theory]
    [MemberData(nameof(Switches))]
    public async Task Scoped_ARestartInEveryAttempt_IsRestartNextWaitExitFourAsync(string scope)
    {
        CheckHosts hosts = Green().On(Status, Restarted + Shown);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteFor("s3")) + "," + Limits(), Scoped(scope)), hosts);

        Assert.Equal(4, ran.Exit);
        Assert.Equal(("unverified", "restart", "wait"), ran.Words);
        LineParts line = ran.Line;
        Assert.Equal(("unverified", "s3", "restart", "3", "wait"), (line.Verdict, line.Step, line.Reason, line.Attempts, line.Next));
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], hosts.Delays.Backoffs);
        Assert.All(AttemptsOf(ran), attempt => Assert.Equal("restart", attempt.GetProperty("reason").GetString()));
    }

    // A restart in attempt 1 only: attempt 2 runs after the backoff, passes and its route agrees: verified-pass, exit 0.
    [Theory]
    [MemberData(nameof(Switches))]
    public async Task Scoped_ARestartInTheFirstAttempt_TheSecondPasses_IsVerifiedPassAsync(string scope)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Restarted + Shown);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteFor("s3")) + "," + Limits(), Scoped(scope)), hosts);

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("2", ran.Line.Attempts);
        Assert.Equal([TimeSpan.FromSeconds(1)], hosts.Delays.Backoffs);
        JsonElement[] attempts = AttemptsOf(ran);
        Assert.Equal("restart", attempts[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
    }

    // A restart a shot after s2 met in attempt 1 is the restart of s3, the next step: attempt 1 ends with it, attempt 2
    // passes: verified-pass.
    [Theory]
    [MemberData(nameof(Switches))]
    public async Task Scoped_ARestartAShotMet_IsTheRestartOfTheNextStepAsync(string scope)
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On("shot Order.Status", Restarted + "x.png 160x22 tokens=6");
        const string evidence = "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\"}]";

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteFor("s3")) + "," + Limits() + "," + evidence, Scoped(scope)), hosts);

        Assert.Contains("shot Order.Status", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("2", ran.Line.Attempts);
        JsonElement[] attempts = AttemptsOf(ran);
        Assert.Equal("restart", attempts[0].GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, attempts[1].GetProperty("reason").ValueKind);
    }

    // A check with no tab or frame step: a restart before any mark is a warning; attempt 1 passes and is verified.
    [Fact]
    public async Task Unscoped_ARestartInTheFirstAttempt_IsAWarning_AndVerifiedAtOnceAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Restarted + Shown);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Verify(RouteOf("field")) + "," + Limits()), hosts);

        Assert.Equal(0, ran.Exit);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal("1", ran.Line.Attempts);
        Assert.Empty(hosts.Delays.Backoffs);
        Assert.Equal(JsonValueKind.Null, Assert.Single(AttemptsOf(ran)).GetProperty("reason").ValueKind);
    }

    // The plan of a scoped check: the open, the step that switches the scope (s2), then the read of Order.Status (s3).
    private static string Scoped(string scope) => PlanOf(Open + "," + scope + "," + Get("s3", "Order.Status", "Open"));

    // A field route for s3 on Order.StatusText that agrees on the green hosts.
    private static string RouteFor(string target) => CheckKit.Route(target, "field", Get("v1", "Order.StatusText", "Open"));

    private static JsonElement[] AttemptsOf(CheckRan ran) => [.. ran.Root.GetProperty("attempts").EnumerateArray()];
}
