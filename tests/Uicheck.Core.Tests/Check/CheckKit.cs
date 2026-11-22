using System.Text;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Check;

// The helpers of the check tests (docs/cases/0003-feedback-loop, section 2.2): a check document uicheck-check/1 built
// from its parts around a plan uicheck-plan/1, its reading with the fixed time and nonce of the plan tests, its refusal
// line and its compiled form.
internal static class CheckKit
{
    // The open step of every plan of these tests.
    internal const string Open = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";

    // A plan of an open and one read with an expectation (s2): no write, nothing capped.
    internal const string GreenSteps = Open + ",{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";

    // The plan argument of Doc that leaves the key plan out.
    internal static readonly string NoPlan = new('-', 1);

    // A plan uicheck-plan/1 with the given steps.
    internal static string PlanOf(string steps, string more = "") =>
        "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"targets\":[\"SO301000\"]" + more + ",\"steps\":[" + steps + "]}";

    // A check document: the contract, then the id and the claim (as JSON, null leaves the key out), then the more keys
    // (JSON members joined by commas, without a leading comma), then the plan (null for the green plan; NoPlan leaves the
    // key out).
    internal static string Doc(string more = "", string? plan = null, string? id = "\"c1\"", string? claim = "\"a claim\"")
    {
        List<string> parts = ["\"contract\":\"uicheck-check/1\""];
        if (id is not null)
        {
            parts.Add("\"id\":" + id);
        }

        if (claim is not null)
        {
            parts.Add("\"claim\":" + claim);
        }

        if (more.Length > 0)
        {
            parts.Add(more);
        }

        if (!ReferenceEquals(plan, NoPlan))
        {
            parts.Add("\"plan\":" + (plan ?? PlanOf(GreenSteps)));
        }

        return "{" + string.Join(',', parts) + "}";
    }

    // A premise as JSON.
    internal static string Premise(string id, string text = "a premise", string basis = "code", string src = "File.cs:1") =>
        "{\"id\":\"" + id + "\",\"text\":\"" + text + "\",\"basis\":\"" + basis + "\",\"src\":\"" + src + "\"}";

    // A verify route as JSON.
    internal static string Route(string target, string kind, string steps) =>
        "{\"for\":\"" + target + "\",\"kind\":\"" + kind + "\",\"steps\":[" + steps + "]}";

    // A read step of a verify route.
    internal static string RouteRead(string id = "v1") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";

    // A get step with an expectation of value, and more fields.
    internal static string Get(string id, string addr, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"get\",\"addr\":\"" + addr + "\",\"expect\":{\"value\":\"" + value + "\"}" + more + "}";

    // An act step, and more fields.
    internal static string Act(string id, string addr = "save", string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"act\",\"addr\":\"" + addr + "\"" + more + "}";

    internal static CheckReadResult Read(string json) => Read(Encoding.UTF8.GetBytes(json));

    internal static CheckReadResult Read(byte[] bytes) =>
        CheckJson.Read(bytes, site: null, PlanKit.Now, new FakeParser(), PlanKit.Nonce);

    // The refusal line of a check; the test fails when the check passes.
    internal static string Refusal(string json)
    {
        CheckReadResult result = Read(json);
        Assert.True(result.Check is null, "the check passed: " + json);
        Assert.NotNull(result.Refusal);
        return result.Refusal;
    }

    // The compiled check; the test fails with the refusal when the check is refused.
    internal static CompiledCheck Compiled(string json)
    {
        CheckReadResult result = Read(json);
        Assert.True(result.Check is not null, result.Refusal);
        return result.Check;
    }
}
