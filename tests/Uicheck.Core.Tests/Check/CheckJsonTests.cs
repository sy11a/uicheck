using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Check;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The strict reading of a check document uicheck-check/1 (docs/cases/0003-feedback-loop, section 2.2, slice S3): one
// "check refused: " line per refusal (the command line answers it with exit 2), and a full document read back field by
// field.
public sealed class CheckJsonTests
{
    [Fact]
    public void Read_OverSixtyFourKilobytes_IsRefused()
    {
        string json = Doc();
        string padded = json + new string(' ', (64 * 1024) + 1 - json.Length);

        Assert.Equal("check refused: the check is over 64 KB", Refusal(padded));
    }

    [Fact]
    public void Read_ExactlySixtyFourKilobytes_Passes()
    {
        string json = Doc();
        string padded = json + new string(' ', (64 * 1024) - json.Length);

        _ = Compiled(padded);
    }

    [Theory]
    [InlineData("{\"contract\":\"uicheck-check/1\",\"id\":\"c1\",}")]
    [InlineData("{\"contract\":\"uicheck-check/1\" /* c */,\"id\":\"c1\"}")]
    [InlineData("{\"contract\":\"uicheck-check/1\",\"id\":\"c1")]
    [InlineData("{'contract':'uicheck-check/1'}")]
    public void Read_InvalidJson_IsRefusedNamingThePlace(string json) =>
        Assert.Matches(@"^check refused: not valid JSON \(line \d+, byte \d+\)$", Refusal(json));

    [Theory]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("7")]
    public void Read_NotAnObject_IsRefused(string json) =>
        Assert.Equal("check refused: the check is not an object", Refusal(json));

    [Theory]
    [InlineData("uicheck-check/2", "check refused: unsupported contract uicheck-check/2; this uicheck takes uicheck-check/1")]
    [InlineData("uicheck-plan/1", "check refused: unsupported contract uicheck-plan/1; this uicheck takes uicheck-check/1")]
    public void Read_WrongContract_IsRefused(string contract, string expected) =>
        Assert.Equal(expected, Refusal(Doc().Replace("uicheck-check/1", contract, StringComparison.Ordinal)));

    [Fact]
    public void Read_NoContract_IsRefused()
    {
        string json = Doc().Replace("\"contract\":\"uicheck-check/1\",", string.Empty, StringComparison.Ordinal);

        Assert.Equal("check refused: unsupported contract (none); this uicheck takes uicheck-check/1", Refusal(json));
    }

    // Unknown and duplicate keys at the top, in a premise, in limits and in a verify route.
    [Theory]
    [InlineData("\"foo\":1", "check refused: unknown key foo")]
    [InlineData("\"claim\":\"again\"", "check refused: duplicate key claim")]
    [InlineData("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"basis\":\"code\",\"src\":\"\",\"note\":\"x\"}]", "check refused: premise p1: unknown key note")]
    [InlineData("\"premises\":[{\"id\":\"p1\",\"text\":\"t\",\"text\":\"u\",\"basis\":\"code\",\"src\":\"\"}]", "check refused: premise p1: duplicate key text")]
    [InlineData("\"limits\":{\"retries\":1}", "check refused: limits: unknown key retries")]
    [InlineData("\"limits\":{\"attempts\":1,\"attempts\":2}", "check refused: limits: duplicate key attempts")]
    [InlineData("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"note\":\"x\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}]}]", "check refused: verify 1: unknown key note")]
    [InlineData("\"verify\":[{\"for\":\"s2\",\"kind\":\"field\",\"kind\":\"net\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}]}]", "check refused: verify 1: duplicate key kind")]
    public void Read_UnknownOrDuplicateKey_IsRefused(string more, string expected) =>
        Assert.Equal(expected, Refusal(Doc(more)));

    [Theory]
    [InlineData("\"Bad_Id\"", "check refused: id takes 1-48 of [a-z0-9-]")]
    [InlineData("\"a b\"", "check refused: id takes 1-48 of [a-z0-9-]")]
    [InlineData("\"../x\"", "check refused: id takes 1-48 of [a-z0-9-]")]
    [InlineData("7", "check refused: id is not a string")]
    [InlineData(null, "check refused: id is missing")]
    public void Read_IdBreakingTheRule_IsRefused(string? id, string expected) =>
        Assert.Equal(expected, Refusal(Doc(id: id)));

    [Fact]
    public void Read_IdOfFortyNine_IsRefusedAndFortyEightPasses()
    {
        Assert.StartsWith("check refused: id ", Refusal(Doc(id: "\"" + new string('a', 49) + "\"")), StringComparison.Ordinal);
        Assert.Equal(new string('a', 48), Compiled(Doc(id: "\"" + new string('a', 48) + "\"")).Id);
    }

    [Fact]
    public void Read_ClaimMissing_IsRefused() =>
        Assert.Equal("check refused: claim is missing", Refusal(Doc(claim: null)));

    [Fact]
    public void Read_ClaimOfTwoHundredOne_IsRefused()
    {
        string json = Doc(claim: "\"" + new string('c', 201) + "\"");

        Assert.Equal("check refused: claim takes 1 to 200 characters", Refusal(json));
    }

    [Fact]
    public void Read_ClaimAtTheCapOfTwoHundred_Passes() =>
        Assert.Equal(new string('c', 200), Compiled(Doc(claim: "\"" + new string('c', 200) + "\"")).Claim);

    [Fact]
    public void Read_PremiseTextOverTwoHundred_IsRefusedAndTwoHundredPasses()
    {
        string over = Doc("\"premises\":[" + Premise("p1", text: new string('t', 201)) + "]");
        string cap = Doc("\"premises\":[" + Premise("p1", text: new string('t', 200)) + "]");

        Assert.Equal("check refused: premise p1: text takes 1 to 200 characters", Refusal(over));
        Assert.Equal(new string('t', 200), Assert.Single(Compiled(cap).Premises).Text);
    }

    [Fact]
    public void Read_SrcOverOneHundredSixty_IsRefusedAndOneHundredSixtyPasses()
    {
        string over = Doc("\"premises\":[" + Premise("p1", src: new string('s', 161)) + "]");
        string cap = Doc("\"premises\":[" + Premise("p1", src: new string('s', 160)) + "]");

        Assert.Equal("check refused: premise p1: src takes at most 160 characters", Refusal(over));
        Assert.Equal(new string('s', 160), Assert.Single(Compiled(cap).Premises).Src);
    }

    [Theory]
    [InlineData("hunch")]
    [InlineData("Code")]
    [InlineData("observed ")]
    public void Read_BadBasis_IsRefused(string basis)
    {
        string json = Doc("\"premises\":[" + Premise("p1", basis: basis) + "]");

        Assert.Equal("check refused: premise p1: basis takes code, data, observed or guess", Refusal(json));
    }

    [Theory]
    [InlineData("code")]
    [InlineData("data")]
    [InlineData("observed")]
    [InlineData("guess")]
    public void Read_EachBasis_Passes(string basis)
    {
        string json = Doc("\"premises\":[" + Premise("p1", basis: basis) + "]");

        Assert.Equal(basis, Assert.Single(Compiled(json).Premises).Basis);
    }

    [Theory]
    [InlineData("\"limits\":{\"attempts\":0}", "check refused: limits: attempts takes a whole number 1-3")]
    [InlineData("\"limits\":{\"attempts\":4}", "check refused: limits: attempts takes a whole number 1-3")]
    [InlineData("\"limits\":{\"backoff_s\":0}", "check refused: limits: backoff_s takes a whole number 1-60")]
    [InlineData("\"limits\":{\"backoff_s\":61}", "check refused: limits: backoff_s takes a whole number 1-60")]
    public void Read_LimitsOutOfRange_AreRefused(string more, string expected) =>
        Assert.Equal(expected, Refusal(Doc(more)));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 60)]
    public void Read_LimitsAtTheirBounds_Pass(int attempts, int backoff)
    {
        CompiledCheck check = Compiled(Doc(string.Create(
            CultureInfo.InvariantCulture, $"\"limits\":{{\"attempts\":{attempts},\"backoff_s\":{backoff}}}")));

        Assert.Equal((attempts, backoff), (check.Attempts, check.BackoffSeconds));
    }

    // D6: attempts 3, backoff 5 s when the check names no limits.
    [Fact]
    public void Read_NoLimits_DefaultsToThreeAttemptsAndFiveSeconds()
    {
        CompiledCheck check = Compiled(Doc());

        Assert.Equal((3, 5), (check.Attempts, check.BackoffSeconds));
    }

    [Theory]
    [InlineData("\"before\":\"all\"", "check refused: before takes none")]
    [InlineData("\"before\":\"None\"", "check refused: before takes none")]
    [InlineData("\"rerun\":\"always\"", "check refused: rerun takes safe")]
    [InlineData("\"rerun\":\"unsafe\"", "check refused: rerun takes safe")]
    public void Read_BeforeOrRerunOfAnotherWord_IsRefused(string more, string expected) =>
        Assert.Equal(expected, Refusal(Doc(more)));

    [Fact]
    public void Read_BeforeNoneAndRerunSafe_AreRead()
    {
        CompiledCheck plain = Compiled(Doc());
        CompiledCheck marked = Compiled(Doc("\"before\":\"none\",\"rerun\":\"safe\""));

        Assert.Equal((false, false), (plain.BeforeNone, plain.RerunSafe));
        Assert.Equal((true, true), (marked.BeforeNone, marked.RerunSafe));
    }

    [Fact]
    public void Read_PlanMissing_IsRefused() =>
        Assert.Equal("check refused: plan is missing", Refusal(Doc(plan: NoPlan)));

    // A plan the plan compiler refuses refuses the check with the compiler's own reason.
    [Theory]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"tree\",\"addr\":\"css:body\"}")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"http://evil.example/x\"}")]
    [InlineData("{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":\"A\",\"expct\":{}}")]
    public void Read_PlanTheCompilerRefuses_IsRefusedWithTheCompilersReason(string step)
    {
        string plan = PlanOf(step);
        string compiler = PlanKit.Refusal(plan);
        Assert.StartsWith("plan refused: ", compiler, StringComparison.Ordinal);

        Assert.Equal("check refused: plan: " + compiler["plan refused: ".Length..], Refusal(Doc(plan: plan)));
    }

    [Fact]
    public void Read_PlanOfAnotherContract_IsRefusedWithTheCompilersReason()
    {
        string plan = PlanOf(Open).Replace("uicheck-plan/1", "uicheck-plan/2", StringComparison.Ordinal);

        Assert.Equal(
            "check refused: plan: unsupported contract uicheck-plan/2; this uicheck takes uicheck-plan/1",
            Refusal(Doc(plan: plan)));
    }

    [Theory]
    [InlineData("dom")]
    [InlineData("NET")]
    [InlineData("route")]
    public void Read_VerifyKindOutsideNetFieldReopen_IsRefused(string kind)
    {
        string json = Doc("\"verify\":[" + Route("s2", kind, RouteRead()) + "]");

        Assert.Equal("check refused: verify 1: kind takes net, field or reopen", Refusal(json));
    }

    [Theory]
    [InlineData("net")]
    [InlineData("field")]
    [InlineData("reopen")]
    public void Read_EachVerifyKind_Passes(string kind)
    {
        string json = Doc("\"verify\":[" + Route("s2", kind, RouteRead()) + "]");

        Assert.Equal(kind, Assert.Single(Compiled(json).Routes).Kind);
    }

    [Fact]
    public void Read_VerifyWithEmptySteps_IsRefused()
    {
        string json = Doc("\"verify\":[" + Route("s2", "net", string.Empty) + "]");

        Assert.Equal("check refused: verify 1: steps is empty", Refusal(json));
    }

    // The refusal of the second route names the second route.
    [Fact]
    public void Read_SecondRouteWithEmptySteps_IsRefusedNamingIt()
    {
        string json = Doc("\"verify\":[" + Route("s2", "net", RouteRead()) + "," + Route("s2", "field", string.Empty) + "]");

        Assert.Equal("check refused: verify 2: steps is empty", Refusal(json));
    }

    // The shape of the example of section 2.2, read back field by field.
    [Fact]
    public void Read_FullDocument_ReadsBackEveryField()
    {
        string plan = PlanOf(
            Open
            + "," + Get("s2", "Order.Status", "On Hold")
            + "," + Act("s3", "tab:Details", ",\"effect\":\"read\"")
            + "," + Act("s4", "releaseFromHold")
            + "," + Get("s5", "Order.Status", "Open", ",\"premise\":\"p1\",\"src\":\"fixture truth\"")
            + "," + Act("s6", "notes", ",\"premise\":\"p2\""));
        string json = "{ \"contract\": \"uicheck-check/1\", \"id\": \"so-release-opens\",\n"
            + "  \"claim\": \"Remove Hold moves an SO from On Hold to Open\",\n"
            + "  \"build\": \"p\\\"3f9a\\\"\",\n"
            + "  \"premises\": [\n"
            + "    { \"id\": \"p1\", \"text\": \"ReleaseFromHold sets Status Open\", \"basis\": \"code\", \"src\": \"SOOrderEntry.cs:412\" },\n"
            + "    { \"id\": \"p2\", \"text\": \"the second toolbar icon opens the notes panel\", \"basis\": \"guess\", \"src\": \"\" } ],\n"
            + "  \"plan\": " + plan + ",\n"
            + "  \"verify\": [ { \"for\": \"s5\", \"kind\": \"net\",\n"
            + "      \"steps\": [ { \"id\": \"v1\", \"cmd\": \"net\", \"glob\": \"*SO301000*\", \"path\": \"Document.Status.value\",\n"
            + "                   \"expect\": { \"value\": \"N\" } } ] },\n"
            + "    { \"for\": \"s2\", \"kind\": \"field\", \"steps\": [ " + RouteRead("v2") + " ] } ],\n"
            + "  \"limits\": { \"attempts\": 2, \"backoff_s\": 7 } }";
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        CheckReadResult result = Read(bytes);

        Assert.Null(result.Refusal);
        CompiledCheck check = Assert.IsType<CompiledCheck>(result.Check);
        Assert.Equal("so-release-opens", check.Id);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), check.Sha256);
        Assert.Equal("lab", check.Site);
        Assert.Equal("Remove Hold moves an SO from On Hold to Open", check.Claim);
        Assert.Equal("p\"3f9a\"", check.Build);
        Assert.Equal(
            [
                new CheckPremise("p1", "ReleaseFromHold sets Status Open", "code", "SOOrderEntry.cs:412"),
                new CheckPremise("p2", "the second toolbar icon opens the notes panel", "guess", string.Empty),
            ],
            check.Premises);
        Assert.Equal("p1", check.Plan.Id);
        Assert.Equal(
            ["s1 open - -", "s2 get - -", "s3 act - read", "s4 act - -", "s5 get p1 -", "s6 act p2 -"],
            check.Plan.Steps.Select(step => step.Id + " " + step.Command + " " + (step.Premise ?? "-") + " " + (step.Effect ?? "-")),
            StringComparer.Ordinal);
        Assert.Equal(2, check.Routes.Count);
        Assert.Equal(("s5", "net"), (check.Routes[0].For, check.Routes[0].Kind));
        PlanStep v1 = Assert.Single(check.Routes[0].Steps);
        Assert.Equal(("v1", "net", "*SO301000*", "Document.Status.value", "N"), (v1.Id, v1.Command, v1.Glob, v1.Path, v1.Expect.Value));
        Assert.Equal(("s2", "field", "v2"), (check.Routes[1].For, check.Routes[1].Kind, Assert.Single(check.Routes[1].Steps).Id));
        Assert.Equal((2, 7), (check.Attempts, check.BackoffSeconds));
        Assert.Equal((false, false), (check.BeforeNone, check.RerunSafe));

        // s5 follows the write s4, and s2 read the same address with another expectation before it: no cap.
        Assert.Null(check.Cap);
        Assert.Null(check.CapStep);
    }

    // build is optional; a check without premises, verify, limits, before and rerun reads.
    [Fact]
    public void Read_MinimalDocument_Passes()
    {
        CompiledCheck check = Compiled(Doc());

        Assert.Null(check.Build);
        Assert.Empty(check.Premises);
        Assert.Empty(check.Routes);
        Assert.Null(check.Cap);
    }
}
