using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The plan a journal span makes: one step per replayable line with its words mapped to the fields of the command, the line it
// came from, the writes counted, and every line left out named by its reason (the environment, the contract of the plan, the
// caps). The bytes are the file of a plan; the unit proves them replayable by compiling them.
public sealed class JournalPlanBuilderTests
{
    private static readonly string[] _none = [];

    private static readonly string[] _status = ["Order.Status"];

    private static IReadOnlyList<ParkStep> Journal(params (string Command, string[] Args, int Code)[] lines)
    {
        return
        [
            .. lines.Select((line, index) => new ParkStep(
                index + 1, line.Command, line.Args, address: null, locator: null, "answer", line.Code, mark: 0)),
        ];
    }

    private static (JournalPlanResult Result, JsonDocument? Plan) Build(string session, params (string Command, string[] Args, int Code)[] lines)
    {
        (JournalPlanResult result, byte[]? bytes) = JournalPlanBuilder.Build("lab", session, Journal(lines));
        return (result, bytes is null ? null : JsonDocument.Parse(bytes));
    }

    private static string? Field(JsonElement step, string name) =>
        step.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // ---- the words of a command become the fields of its step ----

    [Theory]
    [InlineData("open", "SO301000", "SO301000", null, null, null)]
    [InlineData("get", "Order.Status", "Order.Status", null, null, null)]
    [InlineData("act", "css:#btn", "css:#btn", null, null, null)]
    [InlineData("shot", "css:#btn", "css:#btn", null, null, null)]
    [InlineData("set", "Order.Description|hello world", "Order.Description", "hello world", null, null)]
    [InlineData("press", "Enter", null, "Enter", null, null)]
    [InlineData("press", "Enter|css:#f1", "css:#f1", "Enter", null, null)]
    [InlineData("tab", "t1", null, "t1", null, null)]
    [InlineData("frame", "top", null, "top", null, null)]
    [InlineData("find", "Description", null, "Description", null, null)]
    [InlineData("dialog", "accept", null, "accept", null, null)]
    [InlineData("net", "*SO301000/save*", null, null, "*SO301000/save*", null)]
    [InlineData("net", "*SO301000/save*|status", null, null, "*SO301000/save*", "status")]
    [InlineData("mark", "", null, null, null, null)]
    [InlineData("errors", "", null, null, null, null)]
    [InlineData("cache", "", null, null, null, null)]
    public void Build_TheWordsAsTyped_BecomeTheFieldsOfTheStep(string command, string words, string? addr, string? value, string? glob, string? path)
    {
        string[] args = words.Length is 0 ? _none : words.Split('|');

        (JournalPlanResult result, JsonDocument? plan) = Build("s", (command, args, 0));

        using (plan)
        {
            Assert.True(plan is not null, "no plan for " + command + " " + words);
            JsonElement step = Assert.Single(plan.RootElement.GetProperty("steps").EnumerateArray());
            Assert.Equal(command, Field(step, "cmd"));
            Assert.Equal(addr, Field(step, "addr"));
            Assert.Equal(value, Field(step, "value"));
            Assert.Equal(glob, Field(step, "glob"));
            Assert.Equal(path, Field(step, "path"));
            Assert.Equal("journal s:1", Field(step, "src"));
            Assert.Equal("l1", Field(step, "id"));
            Assert.Equal((0, 0, 0), (result.EnvDropped, result.RefusedDropped, result.CapDropped));
        }
    }

    // An optional field a command does not take is absent from the step, never a JSON null; a field it takes is a string.
    [Fact]
    public void Build_AnAbsentOptionalField_IsOmittedNeverNull()
    {
        (_, JsonDocument? plan) = Build("s", ("get", _status, 0), ("set", ["Order.Description", "hello"], 0));

        using (plan)
        {
            Assert.True(plan is not null, "no plan");
            JsonElement[] steps = [.. plan.RootElement.GetProperty("steps").EnumerateArray()];
            JsonElement get = steps[0];
            JsonElement set = steps[1];

            Assert.False(get.TryGetProperty("value", out _));
            Assert.False(get.TryGetProperty("glob", out _));
            Assert.False(get.TryGetProperty("path", out _));
            Assert.False(set.TryGetProperty("glob", out _));
            Assert.False(set.TryGetProperty("path", out _));
            Assert.True(set.TryGetProperty("value", out JsonElement value));
            Assert.Equal(JsonValueKind.String, value.ValueKind);
        }
    }

    // The bytes of the plan are a plan file: the compiler of plan run takes them, step for step, with the word of each step as
    // it was typed.
    [Fact]
    public void Build_ThePlanBytes_CompileWithThePlanCompiler()
    {
        (_, JsonDocument? plan) = Build(
            "Compile Me",
            ("open", ["SO301000"], 0),
            ("get", ["Order.Status"], 0),
            ("set", ["Order.Description", "hello"], 0),
            ("act", ["css:#btn-save"], 0),
            ("mark", _none, 0),
            ("net", ["*save*", "status"], 0),
            ("press", ["Enter"], 0),
            ("errors", _none, 0));

        using (plan)
        {
            Assert.NotNull(plan);
            PlanCompileResult compiled = PlanKit.Compile(plan.RootElement.GetRawText(), site: "lab");
            Assert.True(compiled.Plan is not null, compiled.Refusal);
            Assert.Equal(
                ["l1", "l2", "l3", "l4", "l5", "l6", "l7", "l8"],
                compiled.Plan.Steps.Select(step => step.Id),
                StringComparer.Ordinal);
            Assert.Equal("journal-compile-me", plan.RootElement.GetProperty("id").GetString());
            Assert.Equal("lab", plan.RootElement.GetProperty("site").GetString());
            Assert.Equal(8, plan.RootElement.GetProperty("limits").GetProperty("steps").GetInt32());
        }
    }

    // ---- what the plan leaves out ----

    [Fact]
    public void Build_AnEnvLine_IsNotInThePlanAndTheLinesAroundItKeepTheirOwnNumbers()
    {
        (JournalPlanResult result, JsonDocument? plan) = Build(
            "s",
            ("open", ["SO301000"], 0),
            ("get", ["Order.Status"], 4),
            ("get", ["Order.Status"], 3),
            ("get", ["Order.Total"], 1),
            ("get", ["Order.Code"], 2));

        using (plan)
        {
            Assert.NotNull(plan);
            Assert.Equal(
                ["journal s:1", "journal s:4", "journal s:5"],
                plan.RootElement.GetProperty("steps").EnumerateArray().Select(step => Field(step, "src")),
                StringComparer.Ordinal);
            Assert.Equal((2, 0, 0), (result.EnvDropped, result.RefusedDropped, result.CapDropped));
        }
    }

    [Theory]
    [InlineData("tabs", "")]
    [InlineData("frames", "")]
    [InlineData("menu", "File|Open")]
    [InlineData("tree", "css:#hdr")]
    [InlineData("map", "SO301000")]
    [InlineData("top", "")]
    [InlineData("open", "SO301000|--shell")]
    [InlineData("get", "css:#a|--within|2")]
    [InlineData("get", "")]
    [InlineData("set", "Order.Description")]
    [InlineData("cache", "clear")]
    [InlineData("dialog", "accept|text")]
    [InlineData("dialog", "disarm")]
    [InlineData("dialog", "")]
    [InlineData("press", "NoSuchKeyAtAll")]
    [InlineData("press", "Enter|css:#a|extra")]
    [InlineData("net", "*x*|status|--all-tabs")]
    [InlineData("open", "http://elsewhere.example/x")]
    [InlineData("frame", "")]
    [InlineData("mark", "extra")]
    public void Build_ALineTheContractOfThePlanRefuses_IsLeftOutAndCounted(string command, string words)
    {
        string[] args = words.Length is 0 ? _none : words.Split('|');

        (JournalPlanResult result, JsonDocument? plan) = Build("s", (command, args, 0), ("get", ["Order.Status"], 0));

        using (plan)
        {
            Assert.NotNull(plan);
            JsonElement step = Assert.Single(plan.RootElement.GetProperty("steps").EnumerateArray());
            Assert.Equal("journal s:2", Field(step, "src"));
            Assert.Equal((0, 1, 0), (result.EnvDropped, result.RefusedDropped, result.CapDropped));
        }
    }

    [Fact]
    public void Build_FieldsOverTheirCapsOrNotPlainText_AreLeftOut()
    {
        (JournalPlanResult result, JsonDocument? plan) = Build(
            "s",
            ("get", [new string('a', 300)], 0),
            ("set", ["Order.Description", "line one\nline two"], 0),
            ("set", ["Order.Description", new string('v', 400)], 0),
            ("get", ["Order.Status"], 0));

        using (plan)
        {
            Assert.NotNull(plan);
            _ = Assert.Single(plan.RootElement.GetProperty("steps").EnumerateArray());
            Assert.Equal((0, 3, 0), (result.EnvDropped, result.RefusedDropped, result.CapDropped));
        }
    }

    [Fact]
    public void Build_NothingLeft_IsAResultWithNoStepsAndNoFile()
    {
        (JournalPlanResult result, byte[]? bytes) = JournalPlanBuilder.Build(
            "lab", "s", Journal(("tabs", _none, 0), ("get", ["Order.Status"], 4), ("map", ["SO301000"], 0)));

        Assert.Null(bytes);
        Assert.Empty(result.Steps);
        Assert.Equal((0, 1, 2), (result.Writes, result.EnvDropped, result.RefusedDropped));
    }

    // ---- the writes, the caps, the targets, the id ----

    [Fact]
    public void Build_SetActAndPress_AreTheWritesOfThePlanAndReadsAreNot()
    {
        (JournalPlanResult result, JsonDocument? plan) = Build(
            "s",
            ("open", ["SO301000"], 0),
            ("get", ["Order.Status"], 0),
            ("set", ["Order.Description", "x"], 0),
            ("act", ["css:#btn"], 0),
            ("press", ["Enter"], 0),
            ("find", ["Name"], 0),
            ("shot", ["css:#btn"], 0));

        using (plan)
        {
            Assert.Equal(3, result.Writes);
            Assert.Equal(7, result.Steps.Count);
        }
    }

    [Fact]
    public void Build_MoreLinesThanAPlanTakes_KeepsTheFirstOnesAndCountsTheRest()
    {
        (JournalPlanResult result, JsonDocument? plan) = Build(
            "s",
            [.. Enumerable.Range(0, PlanContract.MaxSteps + 3).Select(_ => ("get", _status, 0))]);

        using (plan)
        {
            Assert.NotNull(plan);
            Assert.Equal(PlanContract.MaxSteps, plan.RootElement.GetProperty("steps").GetArrayLength());
            Assert.Equal(PlanContract.MaxSteps, plan.RootElement.GetProperty("limits").GetProperty("steps").GetInt32());
            Assert.Equal(3, result.CapDropped);
            Assert.Equal(PlanContract.MaxSteps, result.Steps.Count);
        }
    }

    [Fact]
    public void Build_TheTargetsAreTheBareHeadsOfTheOpensAndEachIsNamedOnce()
    {
        (_, JsonDocument? plan) = Build(
            "s",
            ("open", ["SO301000"], 0),
            ("open", ["SO301000"], 0),
            ("open", ["AR301000"], 0),
            ("open", ["/relative/path"], 0));

        using (plan)
        {
            Assert.NotNull(plan);
            Assert.Equal(
                ["SO301000", "AR301000"],
                plan.RootElement.GetProperty("targets").EnumerateArray().Select(target => target.GetString()),
                StringComparer.Ordinal);
        }
    }

    [Theory]
    [InlineData("fixture", "journal-fixture")]
    [InlineData("My Session_1", "journal-my-session-1")]
    [InlineData("UPPER.case", "journal-upper-case")]
    public void Build_TheIdOfThePlan_IsMadeFromTheSessionNameInLowerCaseWithDashes(string session, string id)
    {
        (_, JsonDocument? plan) = Build(session, ("get", ["Order.Status"], 0));

        using (plan)
        {
            Assert.Equal(id, plan!.RootElement.GetProperty("id").GetString());
        }
    }

    [Fact]
    public void Build_ALongSessionName_GivesAnIdWithinTheCap()
    {
        (_, JsonDocument? plan) = Build(new string('x', 200), ("get", ["Order.Status"], 0));

        using (plan)
        {
            string id = plan!.RootElement.GetProperty("id").GetString()!;
            Assert.Equal(PlanContract.MaxIdChars.ToString(CultureInfo.InvariantCulture), id.Length.ToString(CultureInfo.InvariantCulture));
            Assert.StartsWith("journal-xxx", id, StringComparison.Ordinal);
        }
    }
}
