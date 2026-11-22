using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// A plain plan uicheck-plan/1 is unchanged by the check document (docs/cases/0003-feedback-loop, section 2.2, slice S3):
// "premise" and "effect" are keys of a step of a check's plan alone; in a plan run they stay unknown keys. These rows use
// only the plan compiler as it was before S3 and pass on the base commit too.
public sealed class PlanCheckKeysTests
{
    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expect\":{\"value\":\"x\"},\"premise\":\"p1\"}", "plan refused: step s1: unknown key premise")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"save\",\"effect\":\"read\"}", "plan refused: step s1: unknown key effect")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"act\",\"addr\":\"save\",\"premise\":\"p1\",\"effect\":\"read\"}", "plan refused: step s1: unknown key premise")]
    public void Compile_PlainPlanStepWithPremiseOrEffect_IsRefusedAsAnUnknownKey(string step, string expected) =>
        Assert.Equal(expected, Refusal(Json(step)));

    [Fact]
    public void Compile_PlainPlanCleanupStepWithEffect_IsRefusedAsAnUnknownKey()
    {
        string json = Json(Marks(1), ",\"cleanup\":[{\"id\":\"c1\",\"cmd\":\"act\",\"addr\":\"delete\",\"effect\":\"read\"}]");

        Assert.Equal("plan refused: step c1: unknown key effect", Refusal(json));
    }
}
