using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Plan;
using Xunit;
using static Uicheck.Core.Tests.Plan.PlanKit;

namespace Uicheck.Core.Tests.Plan;

// The validation of a plan uicheck-plan/1: every refusal class answers one "plan refused: " line that names keys and
// step ids, never a value of the plan.
public sealed class PlanCompilerTests
{
    // A value no refusal may ever show.
    private const string Planted = "Zq9planted";

    [Fact]
    public void Compile_OverSixtyFourKilobytes_IsRefused()
    {
        string json = Json(Marks(1));
        string padded = json + new string(' ', (64 * 1024) + 1 - json.Length);

        PlanCompileResult result = PlanCompiler.Compile(
            Encoding.UTF8.GetBytes(padded), new PlanCompileOptions { Now = Now, Nonce = Nonce }, new FakeParser());

        Assert.Equal("plan refused: the plan is over 64 KB", result.Refusal);
    }

    [Fact]
    public void Compile_ExactlySixtyFourKilobytes_Passes()
    {
        string json = Json(Marks(1));
        string padded = json + new string(' ', (64 * 1024) - json.Length);

        PlanCompileResult result = PlanCompiler.Compile(
            Encoding.UTF8.GetBytes(padded), new PlanCompileOptions { Now = Now, Nonce = Nonce }, new FakeParser());

        Assert.NotNull(result.Plan);
    }

    // JSON strictness: no comments, no trailing commas, no deep nesting, no other root than an object.
    [Theory]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",}")]
    [InlineData("{\"contract\":\"uicheck-plan/1\" /* c */,\"id\":\"p1\"}")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"Zq9planted")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"data\":{\"a\":[[[[[[[[\"Zq9planted\"]]]]]]]]}}")]
    [InlineData("{'contract':'uicheck-plan/1'}")]
    public void Compile_NotStrictJson_IsRefusedNamingOnlyThePlace(string json)
    {
        string refusal = Refusal(json);

        Assert.Matches(@"^plan refused: not valid JSON \(line \d+, byte \d+\)$", refusal);
        Assert.DoesNotContain(Planted, refusal, StringComparison.Ordinal);
    }

    // The depth cap is 8: a nesting of 8 reads as JSON (and is then refused by the schema), one of 9 does not read.
    [Fact]
    public void Compile_NestingOfEight_ReadsAndNineDoesNot()
    {
        string eight = Json(Marks(1), ",\"data\":{\"a\":[[[[[[\"x\"]]]]]]}");
        string nine = Json(Marks(1), ",\"data\":{\"a\":[[[[[[[\"x\"]]]]]]]}");

        Assert.Equal("plan refused: data: a is not a string", Refusal(eight));
        Assert.StartsWith("plan refused: not valid JSON (line 1, byte ", Refusal(nine), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[]", "plan refused: the plan is not an object")]
    [InlineData("\"x\"", "plan refused: the plan is not an object")]
    [InlineData("{\"id\":\"p1\"}", "plan refused: unsupported contract (none); this uicheck takes uicheck-plan/1")]
    [InlineData("{\"contract\":\"uicheck-plan/2\"}", "plan refused: unsupported contract uicheck-plan/2; this uicheck takes uicheck-plan/1")]
    [InlineData("{\"contract\":\"uicheck-plan/1.1\"}", "plan refused: unsupported contract uicheck-plan/1.1; this uicheck takes uicheck-plan/1")]
    [InlineData("{\"contract\":1}", "plan refused: unsupported contract (none); this uicheck takes uicheck-plan/1")]
    [InlineData("{\"contract\":\"Zq9planted plan/2\"}", "plan refused: unsupported contract (none); this uicheck takes uicheck-plan/1")]
    [InlineData("{\"contract\":\"Zq9plantedZq9plantedZq9plantedZq9planted\"}", "plan refused: unsupported contract (none); this uicheck takes uicheck-plan/1")]
    public void Compile_RootOrContract_IsRefused(string json, string expected) =>
        Assert.Equal(expected, Refusal(json));

    [Theory]
    [InlineData(",\"foo\":1", "plan refused: unknown key foo")]
    [InlineData(",\"Zq9planted secret\":1", "plan refused: unknown key (not shown)")]
    [InlineData(",\"id\":\"p2\"", "plan refused: duplicate key id")]
    [InlineData(",\"limits\":{\"retries\":1}", "plan refused: limits: unknown key retries")]
    [InlineData(",\"limits\":{\"steps\":5,\"steps\":6}", "plan refused: limits: duplicate key steps")]
    [InlineData(",\"limits\":[]", "plan refused: limits is not an object")]
    public void Compile_UnknownOrDuplicateKey_IsRefused(string more, string expected) =>
        Assert.Equal(expected, Refusal(Json(Marks(1), more)));

    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expct\":{}}", "plan refused: step s1: unknown key expct")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"cmd\":\"get\",\"addr\":\"A\"}", "plan refused: step s1: duplicate key cmd")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expect\":{\"status\":200}}", "plan refused: step s1 expect: unknown key status")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"set\",\"addr\":\"A\",\"value\":\"v\",\"expect\":{\"value\":\"v\"}}", "plan refused: step s1 expect: unknown key value")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"errors\",\"expect\":{\"stale\":\"no\"}}", "plan refused: step s1 expect: unknown key stale")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expect\":{\"value\":\"a\",\"value\":\"b\"}}", "plan refused: step s1 expect: duplicate key value")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expect\":[]}", "plan refused: step s1 expect is not an object")]
    public void Compile_StepOrExpectKey_IsRefused(string step, string expected) =>
        Assert.Equal(expected, Refusal(Json(step)));

    [Theory]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"steps\":[]}", "plan refused: id is missing")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":7,\"site\":\"lab\",\"steps\":[]}", "plan refused: id is not a string")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"Bad_Id\",\"site\":\"lab\",\"steps\":[]}", "plan refused: id takes 1-48 of [a-z0-9-]")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"site\":\"lab\",\"steps\":[]}", "plan refused: id takes 1 to 48 characters")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"steps\":[]}", "plan refused: site is missing")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"../x\",\"steps\":[]}", "plan refused: site is not a site name")]
    [InlineData("{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"briefKey\":\"a b\",\"steps\":[]}", "plan refused: briefKey takes printable ASCII without spaces")]
    public void Compile_Head_IsRefused(string json, string expected) =>
        Assert.Equal(expected, Refusal(json));

    [Fact]
    public void Compile_IdOfFortyEight_Passes() =>
        Assert.NotNull(Compile(Json(Marks(1)).Replace("\"p1\"", "\"" + new string('a', 48) + "\"", StringComparison.Ordinal)).Plan);

    [Theory]
    [InlineData("[\"http://Zq9planted/x\"]")]
    [InlineData("[\"//Zq9planted/x\"]")]
    [InlineData("[\"SO301000?Zq9planted=1\"]")]
    [InlineData("[\"a\\\\Zq9planted\"]")]
    [InlineData("[\"a Zq9planted\"]")]
    [InlineData("[\"\"]")]
    [InlineData("[7]")]
    public void Compile_TargetWithAHost_IsRefused(string targets)
    {
        string json = Json(Marks(1)).Replace("[\"SO301000\"]", targets, StringComparison.Ordinal);

        Assert.Equal("plan refused: targets takes names or site-relative paths, never a URL host", Refusal(json));
    }

    [Fact]
    public void Compile_ThirtyThreeTargets_IsRefused()
    {
        string targets = "[" + string.Join(',', Enumerable.Range(1, 33).Select(index => "\"T" + index.ToString(CultureInfo.InvariantCulture) + "\"")) + "]";

        Assert.Equal(
            "plan refused: targets takes at most 32 items",
            Refusal(Json(Marks(1)).Replace("[\"SO301000\"]", targets, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("{\"steps\":101}", "plan refused: limits: steps takes a whole number 1-100")]
    [InlineData("{\"steps\":0}", "plan refused: limits: steps takes a whole number 1-100")]
    [InlineData("{\"run_s\":901}", "plan refused: limits: run_s takes a whole number 1-900")]
    [InlineData("{\"run_s\":1.5}", "plan refused: limits: run_s takes a whole number 1-900")]
    [InlineData("{\"out_chars\":8001}", "plan refused: limits: out_chars takes a whole number 200-8000")]
    [InlineData("{\"out_chars\":199}", "plan refused: limits: out_chars takes a whole number 200-8000")]
    [InlineData("{\"on_fail\":\"maybe\"}", "plan refused: limits: on_fail takes stop or continue")]
    public void Compile_LimitOutOfRange_IsRefused(string limits, string expected) =>
        Assert.Equal(expected, Refusal(Json(Marks(1), ",\"limits\":" + limits)));

    [Fact]
    public void Compile_LimitsAtTheirMaximum_Pass()
    {
        CompiledPlan plan = Compiled(Json(Marks(1), ",\"limits\":{\"steps\":100,\"run_s\":900,\"out_chars\":8000,\"on_fail\":\"continue\"}"));

        Assert.Equal((TimeSpan.FromSeconds(900), 8000, true), (plan.RunTime, plan.OutChars, plan.Continue));
    }

    [Fact]
    public void Compile_NoLimits_TakesTheDefaults()
    {
        CompiledPlan plan = Compiled(Json(Marks(1)));

        Assert.Equal((TimeSpan.FromSeconds(300), 2000, false), (plan.RunTime, plan.OutChars, plan.Continue));
    }

    [Fact]
    public void Compile_FortyOneStepsUnderTheDefaultCap_IsRefused() =>
        Assert.Equal("plan refused: pre and steps hold 41 steps; the cap is 40", Refusal(Json(Marks(41))));

    [Fact]
    public void Compile_FortySteps_Passes() => Assert.Equal(40, Compiled(Json(Marks(40))).Steps.Count);

    [Fact]
    public void Compile_PreAndStepsOverTheCapOfTheLimits_IsRefused()
    {
        string json = Json(Marks(3), ",\"limits\":{\"steps\":5},\"pre\":[" + Marks(3, "p") + "]");

        Assert.Equal("plan refused: pre and steps hold 6 steps; the cap is 5", Refusal(json));
    }

    [Fact]
    public void Compile_HundredAndOneStepsWithTheMostCap_IsRefused()
    {
        string json = Json(Marks(51), ",\"limits\":{\"steps\":100},\"pre\":[" + Marks(50, "p") + "]");

        Assert.Equal("plan refused: pre and steps hold 101 steps; the cap is 100", Refusal(json));
    }

    [Fact]
    public void Compile_HundredOneItemsOfSteps_IsRefused() =>
        Assert.Equal("plan refused: steps takes at most 100 items", Refusal(Json(Marks(101), ",\"limits\":{\"steps\":100}")));

    [Theory]
    [InlineData("cleanup")]
    [InlineData("evidence")]
    public void Compile_ElevenSideSteps_IsRefused(string phase)
    {
        Assert.Equal(
            "plan refused: " + phase + " takes at most 10 items",
            Refusal(Json(Marks(1), ",\"" + phase + "\":[" + Marks(11, "x") + "]")));
    }

    [Theory]
    [InlineData("cleanup")]
    [InlineData("evidence")]
    public void Compile_TenSideSteps_Pass(string phase) =>
        Assert.NotNull(Compile(Json(Marks(1), ",\"" + phase + "\":[" + Marks(10, "x") + "]")).Plan);

    [Fact]
    public void Compile_NoSteps_IsRefused() =>
        Assert.Equal("plan refused: steps is empty", Refusal(Json(string.Empty)));

    [Theory]
    [InlineData("31")]
    [InlineData("30.001")]
    [InlineData("0")]
    [InlineData("-1")]
    public void Compile_WithinOutOfRange_IsRefused(string within)
    {
        Assert.Equal(
            "plan refused: step s1: within_s takes more than 0 and at most 30",
            Refusal(Json(Step("s1", "get", ",\"addr\":\"A\",\"expect\":{\"within_s\":" + within + "}"))));
    }

    [Fact]
    public void Compile_WithinThirty_Passes()
    {
        CompiledPlan plan = Compiled(Json(Step("s1", "get", ",\"addr\":\"A\",\"expect\":{\"within_s\":30}")));

        Assert.Equal(30, plan.Steps[0].Expect.WithinSeconds);
    }

    [Theory]
    [InlineData("set", ",\"addr\":\"A\",\"value\":\"v\"")]
    [InlineData("act", ",\"addr\":\"A\"")]
    [InlineData("open", ",\"addr\":\"SO301000\"")]
    [InlineData("mark", "")]
    [InlineData("shot", ",\"addr\":\"A\"")]
    [InlineData("tab", ",\"value\":\"new\",\"addr\":\"SO301000\"")]
    [InlineData("tab", ",\"value\":\"close\",\"addr\":\"t2\"")]
    public void Compile_WithinOnAWrite_IsRefused(string cmd, string fields)
    {
        Assert.Equal(
            "plan refused: step s1: within_s is for reads only (get hover net errors find cache tab frame)",
            Refusal(Json(Step("s1", cmd, fields + ",\"expect\":{\"within_s\":1}"))));
    }

    [Theory]
    [InlineData("get", ",\"addr\":\"A\"")]
    [InlineData("net", ",\"glob\":\"*\"")]
    [InlineData("errors", "")]
    [InlineData("find", ",\"value\":\"A\"")]
    [InlineData("cache", "")]
    [InlineData("tab", ",\"value\":\"t2\"")]
    [InlineData("frame", ",\"value\":\"#x\"")]
    public void Compile_WithinOnARead_Passes(string cmd, string fields) =>
        Assert.NotNull(Compile(Json(Step("s1", cmd, fields + ",\"expect\":{\"within_s\":1}"))).Plan);

    // The allow-list of v1: everything else is refused, and the line lists the allowed commands.
    [Theory]
    [InlineData("tree")]
    [InlineData("map")]
    [InlineData("more")]
    [InlineData("diff-shot")]
    [InlineData("park")]
    [InlineData("run")]
    [InlineData("do")]
    [InlineData("plan")]
    [InlineData("login")]
    [InlineData("stop")]
    [InlineData("install-browsers")]
    [InlineData("skill")]
    [InlineData("ask")]
    [InlineData("answer")]
    [InlineData("host")]
    [InlineData("GET")]
    [InlineData("frames")]
    [InlineData("FRAME")]
    public void Compile_CommandOffTheAllowList_IsRefused(string cmd)
    {
        Assert.Equal(
            "plan refused: step s1: cmd " + cmd + " is not allowed (open get set act press hover tab frame dialog mark net errors find cache shot)",
            Refusal(Json(Step("s1", cmd, ",\"addr\":\"A\""))));
    }

    [Fact]
    public void Compile_CommandThatIsNoWord_IsNotShown()
    {
        Assert.Equal(
            "plan refused: step s1: cmd (not shown) is not allowed (open get set act press hover tab frame dialog mark net errors find cache shot)",
            Refusal(Json(Step("s1", "Zq9 planted"))));
    }

    [Fact]
    public void Compile_NoCommand_IsRefused() =>
        Assert.Equal("plan refused: step s1: cmd is missing", Refusal(Json("{\"id\":\"s1\",\"addr\":\"A\"}")));

    // Each command takes exactly its fields.
    [Theory]
    [InlineData("get", "", "get takes addr")]
    [InlineData("get", ",\"addr\":\"A\",\"value\":\"v\"", "get takes addr")]
    [InlineData("open", ",\"glob\":\"*\"", "open takes addr")]
    [InlineData("act", ",\"addr\":\"A\",\"path\":\"p\"", "act takes addr")]
    [InlineData("shot", "", "shot takes addr")]
    [InlineData("set", ",\"addr\":\"A\"", "set takes addr and value")]
    [InlineData("set", ",\"value\":\"v\"", "set takes addr and value")]
    [InlineData("net", ",\"addr\":\"A\"", "net takes glob and maybe path")]
    [InlineData("net", ",\"path\":\"status\"", "net takes glob and maybe path")]
    [InlineData("net", ",\"glob\":\"*\",\"value\":\"v\"", "net takes glob and maybe path")]
    [InlineData("find", ",\"addr\":\"A\"", "find takes value (the text)")]
    [InlineData("find", "", "find takes value (the text)")]
    [InlineData("mark", ",\"addr\":\"A\"", "mark takes no fields")]
    [InlineData("errors", ",\"glob\":\"*\"", "errors takes no fields")]
    [InlineData("cache", ",\"addr\":\"A\"", "cache takes no fields")]
    public void Compile_FieldsTheCommandDoesNotTake_IsRefused(string cmd, string fields, string expected) =>
        Assert.Equal("plan refused: step s1: " + expected, Refusal(Json(Step("s1", cmd, fields))));

    // A dialog step takes accept or dismiss as its one field (a plan gives a prompt no text).
    [Theory]
    [InlineData("accept")]
    [InlineData("dismiss")]
    public void Compile_ADialogStep_TakesAcceptOrDismiss(string value)
    {
        CompiledPlan plan = Compiled(Json(Step("s1", "dialog", ",\"value\":\"" + value + "\"")));

        Assert.Equal(("dialog", value), (plan.Steps[0].Command, plan.Steps[0].Value));
    }

    // No value, or any other text than accept or dismiss: the plan is refused.
    [Theory]
    [InlineData(null)]
    [InlineData("prompt")]
    [InlineData("Accept")]
    [InlineData("accept p\\\"x\\\"")]
    [InlineData("dismiss now")]
    public void Compile_ADialogStepWithAnotherValue_IsRefused(string? value)
    {
        string fields = value is null ? string.Empty : ",\"value\":\"" + value + "\"";

        Assert.Equal(
            "plan refused: step s1: dialog takes accept or dismiss",
            Refusal(Json(Step("s1", "dialog", fields))));
    }

    // A dialog step arms once, and takes no expectation of a value (its value is its field) and no within_s (it is no
    // read).
    [Fact]
    public void Compile_ADialogStepWithAnExpectation_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s1: within_s is for reads only (get hover net errors find cache tab frame)",
            Refusal(Json(Step("s1", "dialog", ",\"value\":\"accept\",\"expect\":{\"within_s\":1}"))));
        Assert.StartsWith(
            "plan refused: step s1 expect",
            Refusal(Json(Step("s1", "dialog", ",\"value\":\"accept\",\"expect\":{\"value\":\"accept\"}"))),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(",\"addr\":\"\\u0007Zq9planted\"", "step s1: addr holds a control character")]
    [InlineData(",\"addr\":\"Zq9planted\\u2028\"", "step s1: addr holds a control character")]
    [InlineData(",\"addr\":\"\"", "step s1: addr takes 1 to 256 characters")]
    [InlineData(",\"addr\":7", "step s1: addr is not a string")]
    [InlineData(",\"addr\":\"A\",\"keep\":\"yes\"", "step s1: keep is not true or false")]
    public void Compile_BadField_IsRefusedWithoutItsValue(string fields, string expected)
    {
        string refusal = Refusal(Json(Step("s1", "get", fields)));

        Assert.Equal("plan refused: " + expected, refusal);
    }

    [Fact]
    public void Compile_FieldOverItsCap_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s1: addr takes 1 to 256 characters",
            Refusal(Json(Step("s1", "get", ",\"addr\":\"" + new string('a', 257) + "\""))));
        Assert.Equal(
            "plan refused: step s1: src takes 1 to 160 characters",
            Refusal(Json(Step("s1", "get", ",\"addr\":\"A\",\"src\":\"" + new string('a', 161) + "\""))));
        Assert.Equal(
            "plan refused: step s1: path takes 1 to 128 characters",
            Refusal(Json(Step("s1", "net", ",\"glob\":\"*\",\"path\":\"" + new string('a', 129) + "\""))));
    }

    [Theory]
    [InlineData("{\"exit\":2}", "step s1: exit 2 is never a step's exit (a usage error refuses the plan)")]
    [InlineData("{\"exit\":5}", "step s1: exit takes a whole number 0-4")]
    [InlineData("{\"exit\":\"0\"}", "step s1: exit takes a whole number 0-4")]
    [InlineData("{\"tol\":1}", "step s1: tol takes num and a number of 0 or more")]
    [InlineData("{\"num\":1,\"tol\":-1}", "step s1: tol takes num and a number of 0 or more")]
    [InlineData("{\"num\":\"1\"}", "step s1: num is not a number")]
    [InlineData("{\"value\":\"a\",\"num\":1}", "step s1: a get compares one of value, num, rows or min_rows")]
    [InlineData("{\"rows\":1,\"min_rows\":1}", "step s1: a get compares one of value, num, rows or min_rows")]
    [InlineData("{\"value\":\"a\",\"rows\":1}", "step s1: a get compares one of value, num, rows or min_rows")]
    [InlineData("{\"rows\":-1}", "step s1: rows takes a whole number 0-2147483647")]
    public void Compile_BadGetExpectation_IsRefused(string expect, string expected) =>
        Assert.Equal("plan refused: " + expected, Refusal(Json(Step("s1", "get", ",\"addr\":\"A\",\"expect\":" + expect))));

    [Fact]
    public void Compile_GetValueAndNot_Passes() =>
        Assert.NotNull(Compile(Json(Step("s1", "get", ",\"addr\":\"A\",\"expect\":{\"value\":\"a\",\"not\":\"b\"}"))).Plan);

    // An open may name the status of its page, 400-599 only.
    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(599)]
    public void Compile_OpenWithAStatusFrom400To599_Passes(int status)
    {
        string fields = ",\"addr\":\"SO301000\",\"expect\":{\"status\":" + status.ToString(CultureInfo.InvariantCulture) + "}";
        Assert.Equal(status, Compile(Json(Step("s1", "open", fields))).Plan!.Steps[0].Expect.Status);
    }

    [Theory]
    [InlineData(100, "step s1: an open's status takes 400-599")]
    [InlineData(200, "step s1: an open's status takes 400-599")]
    [InlineData(399, "step s1: an open's status takes 400-599")]
    [InlineData(600, "step s1: status takes a whole number 100-599")]
    [InlineData(99, "step s1: status takes a whole number 100-599")]
    public void Compile_OpenWithAStatusOutside400To599_IsRefused(int status, string expected)
    {
        string fields = ",\"addr\":\"SO301000\",\"expect\":{\"status\":" + status.ToString(CultureInfo.InvariantCulture) + "}";
        Assert.Equal("plan refused: " + expected, Refusal(Json(Step("s1", "open", fields))));
    }

    [Theory]
    [InlineData(",\"glob\":\"*\",\"expect\":{\"value\":\"Saved\"}", "step s1: a net value needs the step's path")]
    [InlineData(",\"glob\":\"*\",\"expect\":{\"status\":99}", "step s1: status takes a whole number 100-599")]
    [InlineData(",\"glob\":\"*\",\"expect\":{\"status\":600}", "step s1: status takes a whole number 100-599")]
    public void Compile_BadNetExpectation_IsRefused(string fields, string expected) =>
        Assert.Equal("plan refused: " + expected, Refusal(Json(Step("s1", "net", fields))));

    // A net path that looks like a secret is refused: its value would reach the stdout and the result file.
    [Theory]
    [InlineData("access_token")]
    [InlineData("data.Password")]
    [InlineData("session.cookie")]
    [InlineData("client_secret")]
    [InlineData("apiKey")]
    public void Compile_SecretLikeNetPath_IsRefused(string path)
    {
        Assert.Equal(
            "plan refused: step s1: a secret-like net path is refused",
            Refusal(Json(Step("s1", "net", ",\"glob\":\"*\",\"path\":\"" + path + "\""))));
    }

    [Fact]
    public void Compile_SecretLikePathFilledFromData_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s1: a secret-like net path is refused",
            Refusal(Json(Step("s1", "net", ",\"glob\":\"*\",\"path\":\"{p}\""), ",\"data\":{\"p\":\"auth.token\"}")));
    }

    [Fact]
    public void Compile_NetValueWithThePath_Passes()
    {
        CompiledPlan plan = Compiled(Json(Step("s1", "net", ",\"glob\":\"*save*\",\"path\":\"status\",\"expect\":{\"status\":200,\"count\":1,\"value\":\"Saved\"}")));

        Assert.Equal(("Saved", 200, 1), (plan.Steps[0].Expect.Value, plan.Steps[0].Expect.Status, plan.Steps[0].Expect.Count));
    }

    [Fact]
    public void Compile_StaleNeitherYesNorNo_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s1: stale takes yes or no",
            Refusal(Json(Step("s1", "cache", ",\"expect\":{\"stale\":\"may\"}"))));
    }

    [Fact]
    public void Compile_EvidenceWithExpect_IsRefused()
    {
        Assert.Equal(
            "plan refused: step e1: evidence takes no expect",
            Refusal(Json(Marks(1), ",\"evidence\":[" + Step("e1", "shot", ",\"addr\":\"A\",\"expect\":{\"exit\":0}") + "]")));
    }

    // An errors expectation of {} is 0 console and 0 page; one with an exit code alone compares no counts.
    [Fact]
    public void Compile_ErrorsExpectations_TakeTheirDefaults()
    {
        CompiledPlan plan = Compiled(Json(
            Step("s1", "errors", ",\"expect\":{}") + ","
            + Step("s2", "errors", ",\"expect\":{\"console\":2}") + ","
            + Step("s3", "errors", ",\"expect\":{\"exit\":1}") + ","
            + Step("s4", "errors")));

        Assert.Equal((0, 0), (plan.Steps[0].Expect.Console, plan.Steps[0].Expect.Page));
        Assert.Equal((2, 0), (plan.Steps[1].Expect.Console, plan.Steps[1].Expect.Page));
        Assert.Equal((null, null, 1), (plan.Steps[2].Expect.Console, plan.Steps[2].Expect.Page, plan.Steps[2].Expect.Exit));
        Assert.False(plan.Steps[3].Expect.ComparesAnswer);
    }

    [Theory]
    [InlineData("{\"cmd\":\"mark\"}")]
    [InlineData("{\"id\":\"s 1\",\"cmd\":\"mark\"}")]
    [InlineData("{\"id\":\"\",\"cmd\":\"mark\"}")]
    [InlineData("{\"id\":\"s123456789012345678901234567890xx\",\"cmd\":\"mark\"}")]
    [InlineData("{\"id\":1,\"cmd\":\"mark\"}")]
    public void Compile_BadStepId_IsRefused(string step) =>
        Assert.Equal("plan refused: a step needs an id of 1-32 letters, digits, '_', '-' or '.'", Refusal(Json(step)));

    [Fact]
    public void Compile_StepNotAnObject_IsRefused() =>
        Assert.Equal("plan refused: a step is not an object", Refusal(Json("\"mark\"")));

    [Theory]
    [InlineData(",\"pre\":[{\"id\":\"s1\",\"cmd\":\"mark\"}]")]
    [InlineData(",\"cleanup\":[{\"id\":\"s1\",\"cmd\":\"mark\"}]")]
    [InlineData(",\"evidence\":[{\"id\":\"s1\",\"cmd\":\"mark\"}]")]
    public void Compile_StepIdUsedTwiceInThePlan_IsRefused(string more) =>
        Assert.Equal("plan refused: step s1 is there twice", Refusal(Json(Marks(1), more)));

    [Fact]
    public void Compile_StepIdTwiceInSteps_IsRefused() =>
        Assert.Equal("plan refused: step s1 is there twice", Refusal(Json(Marks(1) + "," + Marks(1))));

    [Theory]
    [InlineData("s9")]
    [InlineData("p1")]
    [InlineData("c1")]
    public void Compile_FromNamingNoStepOfSteps_IsRefused(string from)
    {
        string json = Json(Marks(2), ",\"pre\":[" + Step("p1", "mark") + "],\"cleanup\":[" + Step("c1", "mark") + "]");

        Assert.Equal("plan refused: --from names no step of steps", Refusal(json, from));
    }

    [Fact]
    public void Compile_FromNamingAStep_Passes() => Assert.Equal("s2", Compiled(Json(Marks(2)), from: "s2").From);

    [Fact]
    public void Compile_IntentStep_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s7 is intent-only",
            Refusal(Json("{\"id\":\"s7\",\"intent\":\"pick the first warehouse Zq9planted\",\"expect\":{\"exit\":0}}")));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("userPassword")]
    [InlineData("PASSWD")]
    [InlineData("secret")]
    [InlineData("client_secret")]
    [InlineData("Token")]
    [InlineData("csrftoken")]
    [InlineData("cookie")]
    [InlineData("AuthCookie")]
    [InlineData("apikey")]
    [InlineData("myApiKey")]
    public void Compile_SecretLikeDataKey_IsRefusedWithoutItsValue(string key)
    {
        string refusal = Refusal(Json(Marks(1), ",\"data\":{\"" + key + "\":\"Zq9planted\"}"));

        Assert.Equal("plan refused: data " + key + ": a secret-like key is refused (login is uicheck login)", refusal);
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("run")]
    [InlineData("1a")]
    [InlineData("a-b")]
    [InlineData("a b")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Compile_BuiltInOrBadDataKey_IsRefused(string key)
    {
        Assert.Equal(
            "plan refused: data: a key takes [A-Za-z_][A-Za-z0-9_]{0,31} and is not nonce or run",
            Refusal(Json(Marks(1), ",\"data\":{\"" + key + "\":\"x\"}")));
    }

    [Theory]
    [InlineData(",\"data\":[]", "plan refused: data is not an object")]
    [InlineData(",\"data\":{\"a\":1}", "plan refused: data: a is not a string")]
    [InlineData(",\"data\":{\"a\":\"x\",\"a\":\"y\"}", "plan refused: data: duplicate key a")]
    public void Compile_BadData_IsRefused(string more, string expected) =>
        Assert.Equal(expected, Refusal(Json(Marks(1), more)));

    [Fact]
    public void Compile_ThirtyThreeDataKeys_IsRefused()
    {
        string data = string.Join(',', Enumerable.Range(1, 33).Select(index => "\"k" + index.ToString(CultureInfo.InvariantCulture) + "\":\"v\""));

        Assert.Equal("plan refused: data takes at most 32 keys", Refusal(Json(Marks(1), ",\"data\":{" + data + "}")));
    }

    // A data value matches [A-Za-z0-9 _.,:/-]{1,64} after its built-ins are filled in; the refusal names the key alone.
    [Theory]
    [InlineData("x;Zq9planted")]
    [InlineData("Zq9planted\\\"")]
    [InlineData("Zq9planted$HOME")]
    [InlineData("Zq9planted@x")]
    [InlineData("Zq9planted+1")]
    [InlineData("Zq9plantedZq9plantedZq9plantedZq9plantedZq9plantedZq9plantedZq9pl")]
    [InlineData("Zq9plantedZq9plantedZq9plantedZq9plantedZq9plantedZq9plantedZ {nonce}")]
    public void Compile_DataValueOffThePattern_IsRefusedWithoutIt(string value)
    {
        string refusal = Refusal(Json(Marks(1), ",\"data\":{\"a\":\"" + value + "\"}"));

        Assert.Equal("plan refused: data a: a value takes 1-64 of [A-Za-z0-9 _.,:/-]", refusal);
    }

    [Fact]
    public void Compile_DataValueOfSixtyFourOfThePattern_Passes()
    {
        string value = "Aa0 _.,:/-" + new string('z', 54);

        CompiledPlan plan = Compiled(Json(Step("s1", "set", ",\"addr\":\"A\",\"value\":\"{a}\""), ",\"data\":{\"a\":\"" + value + "\"}"));

        Assert.Equal(value, plan.Steps[0].Value);
    }

    [Theory]
    [InlineData("{nope}", "step s1: unknown placeholder {nope}")]
    [InlineData("{a", "step s1: a bad placeholder")]
    [InlineData("{}", "step s1: a bad placeholder")]
    [InlineData("{a b}", "step s1: a bad placeholder")]
    [InlineData("{1a}", "step s1: a bad placeholder")]
    [InlineData("a}", "step s1: a '}' without its '{'")]
    public void Compile_BadPlaceholder_IsRefused(string addr, string expected) =>
        Assert.Equal("plan refused: " + expected, Refusal(Json(Step("s1", "get", ",\"addr\":\"" + addr + "\""), ",\"data\":{\"a\":\"x\"}")));

    [Fact]
    public void Compile_UnknownPlaceholderInAnExpectation_IsRefused()
    {
        Assert.Equal(
            "plan refused: step s1: unknown placeholder {nope}",
            Refusal(Json(Step("s1", "get", ",\"addr\":\"A\",\"expect\":{\"not\":\"{nope}\"}"))));
    }

    [Fact]
    public void Compile_DataNamingOtherData_IsRefused()
    {
        Assert.Equal(
            "plan refused: data b: unknown placeholder {a}",
            Refusal(Json(Marks(1), ",\"data\":{\"a\":\"x\",\"b\":\"{a}\"}")));
    }

    // {nonce} and {run} fill data, fields and the texts an expectation compares; a data value fills a field.
    [Fact]
    public void Compile_Placeholders_AreFilledInEveryField()
    {
        string steps = string.Join(
            ',',
            Step("s1", "open", ",\"addr\":\"SO301000?OrderNbr={nbr}\""),
            Step("s2", "set", ",\"addr\":\"Doc.{field}\",\"value\":\"{desc}\""),
            Step("s3", "get", ",\"addr\":\"Doc.Description\",\"expect\":{\"value\":\"{desc}\",\"not\":\"{run}\"}"),
            Step("s4", "net", ",\"glob\":\"*{nbr}*\",\"path\":\"{field}\",\"expect\":{\"value\":\"{nonce}\"}"),
            Step("s5", "find", ",\"value\":\"{nonce}\""));

        CompiledPlan plan = Compiled(Json(steps, ",\"data\":{\"nbr\":\"SO003414\",\"field\":\"Description\",\"desc\":\"lab {nonce} of {run}\"}"));

        Assert.Equal("SO301000?OrderNbr=SO003414", plan.Steps[0].Addr);
        Assert.Equal(("Doc.Description", "lab abc123 of " + RunId), (plan.Steps[1].Addr, plan.Steps[1].Value));
        Assert.Equal(("lab abc123 of " + RunId, RunId), (plan.Steps[2].Expect.Value, plan.Steps[2].Expect.Not));
        Assert.Equal(("*SO003414*", "Description", "abc123"), (plan.Steps[3].Glob, plan.Steps[3].Path, plan.Steps[3].Expect.Value));
        Assert.Equal("abc123", plan.Steps[4].Value);
    }

    [Fact]
    public void Compile_NoNonceGiven_MakesSixOfAToZAndDigitsPerRun()
    {
        CompiledPlan first = Compile(Json(Marks(1)), nonce: null).Plan!;
        CompiledPlan second = Compile(Json(Marks(1)), nonce: null).Plan!;

        string one = PlanResume.Nonce(first.RunId)!;
        Assert.Matches("^[a-z0-9]{6}$", one);
        Assert.Matches("^r-20260101-120000000-[a-z0-9]{6}$", first.RunId);
        Assert.NotEqual(first.RunId, second.RunId, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("SO301000")]
    [InlineData("SO301000?OrderType=SO&OrderNbr=SO003414")]
    [InlineData("SO301000#tab")]
    [InlineData("/")]
    [InlineData("/Main?ScreenId=SO301000")]
    public void Compile_OpenOfATargetOrASiteRelativePath_Passes(string addr) =>
        Assert.NotNull(Compile(Json(Step("s1", "open", ",\"addr\":\"" + addr + "\""))).Plan);

    [Theory]
    [InlineData("http://Zq9planted.example/x")]
    [InlineData("https://Zq9planted/x")]
    [InlineData("//Zq9planted/x")]
    [InlineData("javascript:Zq9planted")]
    [InlineData("SO999999")]
    [InlineData("so301000")]
    [InlineData("/a\\\\Zq9planted")]
    [InlineData("SO301000?u=http://Zq9planted")]
    [InlineData("Zq9planted")]
    public void Compile_OpenOfAnythingElse_IsRefusedWithoutIt(string addr)
    {
        string refusal = Refusal(Json(Step("s1", "open", ",\"addr\":\"" + addr + "\"")));

        Assert.Equal("plan refused: step s1: open takes a target of the plan or a site-relative path, never an absolute URL", refusal);
    }

    // The parser of the command line reads a word that starts with '@' as a response file.
    [Theory]
    [InlineData("get", ",\"addr\":\"@/etc/Zq9planted\"")]
    [InlineData("set", ",\"addr\":\"A\",\"value\":\"@x\"")]
    [InlineData("net", ",\"glob\":\"@x\"")]
    [InlineData("net", ",\"glob\":\"*\",\"path\":\"@x\"")]
    [InlineData("find", ",\"value\":\"@x\"")]
    [InlineData("act", ",\"addr\":\"@x\"")]
    public void Compile_FieldStartingWithAnAt_IsRefused(string cmd, string fields) =>
        Assert.Equal("plan refused: step s1: a field may not start with '@'", Refusal(Json(Step("s1", cmd, fields))));

    [Fact]
    public void Compile_WordsTheParserRefuses_AreRefusedNamingTheStep()
    {
        FakeParser parser = new() { Refuse = words => words.StartsWith("get", StringComparison.Ordinal) };

        PlanCompileResult result = Compile(Json(Step("s1", "mark") + "," + Step("s2", "get", ",\"addr\":\"A\"")), parser: parser);

        Assert.Equal("plan refused: step s2: bad arguments", result.Refusal);
    }

    // Every step of every phase passes the parser as its command, "--" and its fields; the host gets what it forwards.
    [Fact]
    public void Compile_EveryStep_PassesTheParserAsCommandThenDashDashThenItsFields()
    {
        FakeParser parser = new();
        string steps = string.Join(
            ',',
            Step("s1", "get", ",\"addr\":\"--help\""),
            Step("s2", "set", ",\"addr\":\"Doc.Description\",\"value\":\"-x y\""),
            Step("s3", "net", ",\"glob\":\"*save*\",\"path\":\"status\""),
            Step("s4", "net", ",\"glob\":\"*save*\""),
            Step("s5", "find", ",\"value\":\"Description\""),
            Step("s6", "mark"),
            Step("s7", "errors"),
            Step("s8", "cache"));
        string json = Json(steps, ",\"pre\":[" + Step("p1", "open", ",\"addr\":\"SO301000\"") + "],\"evidence\":["
            + Step("e1", "shot", ",\"addr\":\"Doc.Description\"") + "],\"cleanup\":[" + Step("c1", "act", ",\"addr\":\"Cancel\"") + "]");

        CompiledPlan plan = Compile(json, parser: parser).Plan!;

        Assert.Equal(
            [
                "open|--|SO301000", "get|--|--help", "set|--|Doc.Description|-x y", "net|--|*save*|status", "net|--|*save*",
                "find|--|Description", "mark", "errors", "cache", "shot|--|Doc.Description", "act|--|Cancel",
            ],
            parser.Checked);
        Assert.Equal(["Doc.Description", "-x y"], plan.Steps[1].Args);
        Assert.Empty(plan.Steps[5].Args);
    }

    [Fact]
    public void Compile_Plan_NamesItsSessionHashAndRun()
    {
        string json = Json(Marks(1), ",\"briefKey\":\"26.200/3f9a\"");
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        CompiledPlan plan = Compiled(json, resumedFrom: "r-20250101-000000000-zzzzzz");

        Assert.Equal("p1", plan.Id);
        Assert.Equal("lab", plan.Site);
        Assert.Equal("plan-p1", plan.Session);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), plan.Sha256);
        Assert.Equal(RunId, plan.RunId);
        Assert.Equal("r-20250101-000000000-zzzzzz", plan.ResumedFrom);
        Assert.Equal("26.200/3f9a", plan.BriefKey);
    }

    [Fact]
    public void Compile_SiteOfTheCommandLine_WinsOverThePlans() =>
        Assert.Equal("other", Compile(Json(Marks(1)), site: "other").Plan!.Site);

    [Fact]
    public void Compile_ByteOrderMark_IsAccepted()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Json(Marks(1)))];

        PlanCompileResult result = PlanCompiler.Compile(bytes, new PlanCompileOptions { Now = Now, Nonce = Nonce }, new FakeParser());

        Assert.NotNull(result.Plan);
    }
}
