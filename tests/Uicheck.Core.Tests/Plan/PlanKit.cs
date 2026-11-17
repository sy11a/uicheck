using System.Globalization;
using System.Text;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The helpers of the plan tests: a plan of a few steps, its compile with a fixed time and nonce, and its run through a
// scripted host on a clock that moves only when a test or a wait moves it.
internal static class PlanKit
{
    // The time of every compile: the run id is r-20260101-120000000-abc123.
    internal static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    internal const string Nonce = "abc123";

    internal const string RunId = "r-20260101-120000000-abc123";

    // A plan with the given steps (the JSON items of "steps") and more keys of the plan.
    internal static string Json(string steps, string more = "")
    {
        return "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"]" + more
            + ",\"steps\":[" + steps + "]}";
    }

    // A step of a command with its fields as JSON keys.
    internal static string Step(string id, string cmd, string fields = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"" + cmd + "\"" + fields + "}";

    // N mark steps s1..sN, joined.
    internal static string Marks(int count, string prefix = "s") =>
        string.Join(',', Enumerable.Range(1, count).Select(index => Step(prefix + index.ToString(CultureInfo.InvariantCulture), "mark")));

    internal static PlanCompileResult Compile(
        string json, string? from = null, string? site = null, string? nonce = Nonce, string? resumedFrom = null, FakeParser? parser = null)
    {
        return PlanCompiler.Compile(
            Encoding.UTF8.GetBytes(json),
            new PlanCompileOptions { Now = Now, From = from, Site = site, Nonce = nonce, ResumedFrom = resumedFrom },
            parser ?? new FakeParser());
    }

    // The refusal line of a plan; the test fails when the plan passes.
    internal static string Refusal(string json, string? from = null)
    {
        PlanCompileResult result = Compile(json, from);
        Assert.Null(result.Plan);
        return result.Refusal!;
    }

    // The compiled plan; the test fails with the refusal when the plan is refused.
    internal static CompiledPlan Compiled(string json, string? from = null, string? resumedFrom = null)
    {
        PlanCompileResult result = Compile(json, from, resumedFrom: resumedFrom);
        Assert.True(result.Plan is not null, result.Refusal);
        return result.Plan!;
    }

    internal static async Task<PlanRunResult> RunAsync(CompiledPlan plan, ScriptHost host, AutoClock? clock = null, CancellationToken? token = null) =>
        await PlanRunner.RunAsync(plan, host, clock ?? host.Clock, token ?? TestContext.Current.CancellationToken);

    // The records of a run as "id status why", in order.
    internal static string[] Records(PlanRunResult result) =>
        [.. result.Records.Select(record => record.Step.Id + " " + PlanRunner.Status(record.Status) + (record.Why is null ? string.Empty : " " + record.Why))];
}
