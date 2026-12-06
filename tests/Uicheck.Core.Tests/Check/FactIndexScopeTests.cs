using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The scope of a fact in the fact index: the tab and the frame its step reads in. A verdict line holds it as "scope",
// after "addr", only when it is not t1 at top: "t2 top" and "t1 #x" for a get or a find, the tab alone for net, errors
// and cache; an unknown tab or frame is prefixed with the id of the check. A line with no scope is a fact of t1 at top;
// a line whose scope is not a string does not read: it is skipped and counted. One address in two scopes is two facts.
public sealed class FactIndexScopeTests : IDisposable
{
    // The keys of a verdict line with its fact, in their order, with no scope.
    private static readonly string[] _keys =
        ["t", "time", "check", "checkSha256", "run", "step", "screen", "cmd", "addr", "expect", "basis", "status", "verdict", "file"];

    private readonly TempDirectory _state = new();

    public FactIndexScopeTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    private string IndexPath => Path.Combine(_state.Path, "checks", IndexName);

    // Each judged step with the scope it reads in; the same scopes for a run with another nonce.
    [Fact]
    public void FactsOf_TheScopeOfEachRead()
    {
        string plan = PlanOf(string.Join(
            ',',
            Open,
            Read("s2"),
            Tab("s3", "t2"),
            Read("s4"),
            NetRead("s5"),
            "{\"id\":\"s6\",\"cmd\":\"errors\",\"expect\":{\"console\":0}}",
            Tab("s7", "t1"),
            Frame("s8", "#x"),
            Read("s9"),
            NetRead("s10"),
            "{\"id\":\"s11\",\"cmd\":\"find\",\"value\":\"Open\",\"expect\":{\"count\":1}}",
            "{\"id\":\"s12\",\"cmd\":\"cache\",\"expect\":{\"stale\":\"no\"}}",
            Tab("s13", "t5", ",\"expect\":{\"exit\":1}"),
            Read("s14")));

        IReadOnlyList<FactIndex.Fact> facts = FactIndex.FactsOf(Compiled(Doc(plan: plan), "n1"));
        IReadOnlyList<FactIndex.Fact> again = FactIndex.FactsOf(Compiled(Doc(plan: plan), "n2"));

        Assert.Equal(["s2", "s4", "s5", "s6", "s9", "s10", "s11", "s12", "s14"], facts.Select(fact => fact.Step), StringComparer.Ordinal);
        Assert.Equal([null, "t2 top", "t2", "t2", "t1 #x", null, "t1 #x", null], facts.Take(8).Select(fact => fact.Scope), StringComparer.Ordinal);
        Assert.StartsWith("c1 ?", facts[8].Scope, StringComparison.Ordinal);
        Assert.Equal(facts.Select(fact => fact.Scope), again.Select(fact => fact.Scope), StringComparer.Ordinal);
        Assert.Equal(("SO301000", "get", "Order.Status", "t1 #x"), facts[4].Key);
    }

    // A read in t1 at top has no scope key; a read in a frame has it right after addr.
    [Fact]
    public async Task Lines_TheScopeIsWrittenOnlyOffT1AtTop_AfterAddrAsync()
    {
        string json = Doc(Limits(), PlanOf(Open + "," + Read("s2") + "," + Frame("s3", "#x") + "," + Read("s4")));

        using CheckRan ran = await RunAsync(_state.Path, json, Green());

        List<JsonDocument> lines = IndexLines(_state.Path);
        JsonElement[] verdicts = [.. lines.Skip(1).Select(line => line.RootElement)];
        Assert.Equal(["s2", "s4"], verdicts.Select(line => line.GetProperty("step").GetString()), StringComparer.Ordinal);
        Assert.Equal(_keys, Keys(verdicts[0]), StringComparer.Ordinal);
        Assert.Equal([.. _keys[..9], "scope", .. _keys[9..]], Keys(verdicts[1]), StringComparer.Ordinal);
        Assert.Equal("t1 #x", verdicts[1].GetProperty("scope").GetString());
        lines.ForEach(line => line.Dispose());
    }

    // A check with no tab or frame step writes its lines as before: the keys of every verdict line in their order, and no
    // scope anywhere in the index.
    [Fact]
    public async Task Lines_NoTabOrFrameStep_AreWrittenAsBeforeAsync()
    {
        string steps = GreenSteps + "," + NetRead("s3") + "," + Get("s4", "Order.Total", "12");
        CheckHosts hosts = Green().On("get Order.Total", "p\"12\"");

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits(), PlanOf(steps)), hosts);

        Assert.All(FactIndex.FactsOf(ran.Check), fact => Assert.Null(fact.Scope));
        List<JsonDocument> lines = IndexLines(_state.Path);
        Assert.Equal(["open", "verdict", "verdict", "verdict"], lines.Select(line => line.RootElement.GetProperty("t").GetString()), StringComparer.Ordinal);
        Assert.All(lines.Skip(1), line => Assert.Equal(_keys, Keys(line.RootElement), StringComparer.Ordinal));
        Assert.DoesNotContain("scope", await File.ReadAllTextAsync(IndexPath, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        lines.ForEach(line => line.Dispose());
    }

    // A frame named with the nonce is kept as the plan wrote it: the line says t1 #f{nonce}, so a later run with another
    // nonce and another expectation lands on the same fact and is flagged.
    [Fact]
    public async Task Lines_AFrameNamedWithTheNonce_KeepsItsFactFromRunToRunAsync()
    {
        static string PlanWanting(string value) =>
            PlanOf(Open + "," + Frame("s2", "#f{nonce}") + "," + Get("s3", "Order.Status", value));

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits(), PlanWanting("Open")), Green(), nonce: "n1");

        List<JsonDocument> lines = IndexLines(_state.Path);
        JsonElement verdict = Assert.Single(lines, line => line.RootElement.GetProperty("t").GetString() is "verdict").RootElement;
        Assert.Equal(("s3", "t1 #f{nonce}"), (verdict.GetProperty("step").GetString(), verdict.GetProperty("scope").GetString()));
        lines.ForEach(line => line.Dispose());
        Assert.NotEqual("verified-pass", ran.Words.Verdict, StringComparer.Ordinal);

        FactIndex.Lookup next = await Index.OpenAsync(Compiled(Doc(Limits(), PlanWanting("Closed")), "n2"), TestContext.Current.CancellationToken);

        Assert.Equal(
            [CheckContract.FlagFollows + ran.Words.Verdict + "@" + ran.VerdictName, CheckContract.FlagExpectChanged],
            next.Flags,
            StringComparer.Ordinal);
    }

    // An unknown scope is prefixed with the id of the check as the file wrote it, though the id holds the nonce text.
    [Fact]
    public void FactsOf_AnUnknownScope_KeepsACheckIdThatHoldsTheNonceText()
    {
        string plan = PlanOf(Open + ",{\"id\":\"s2\",\"cmd\":\"tab\",\"value\":\"new\",\"addr\":\"SO301000\"}," + Read("s3"));

        FactIndex.Fact fact = Assert.Single(FactIndex.FactsOf(Compiled(Doc(Limits(), plan, "\"c-n1\""), "n1")));

        Assert.Matches(@"^c-n1 \?\d+ top$", fact.Scope);
    }

    // One address in t1 and in t2 is two facts: the earlier verdict of one flags a run of it alone.
    [Fact]
    public async Task Flags_OneAddressInT1AndInT2_AreTwoFactsAsync()
    {
        _ = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(IndexPath, FactLine(",\"scope\":\"t2 top\"", "On Hold") + "\n", TestContext.Current.CancellationToken);

        FactIndex.Lookup inT1 = await Index.OpenAsync(CheckOf(PlanOf(Open + "," + Read("s2"))), TestContext.Current.CancellationToken);
        FactIndex.Lookup inT2 = await Index.OpenAsync(CheckOf(InT2, "c2"), TestContext.Current.CancellationToken);

        Assert.Empty(inT1.Flags);
        Assert.Equal([CheckContract.FlagFollows + "unverified@old-1.json", CheckContract.FlagExpectChanged], inT2.Flags, StringComparer.Ordinal);
    }

    // A line written before the scope was kept is a fact of t1 at top: it flags a read in t1 at top, not one in t2.
    [Fact]
    public async Task Flags_ALineWithNoScope_IsAFactOfT1AtTopAsync()
    {
        _ = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(IndexPath, FactLine(string.Empty, "Open") + "\n", TestContext.Current.CancellationToken);

        FactIndex.Lookup inT1 = await Index.OpenAsync(CheckOf(PlanOf(Open + "," + Read("s2"))), TestContext.Current.CancellationToken);
        FactIndex.Lookup inT2 = await Index.OpenAsync(CheckOf(InT2, "c2"), TestContext.Current.CancellationToken);

        Assert.Equal([CheckContract.FlagFollows + "unverified@old-1.json"], inT1.Flags, StringComparer.Ordinal);
        Assert.Empty(inT2.Flags);
    }

    // A scope that is not a string does not read: the line is skipped and counted, and flags nothing.
    [Theory]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"t2 top\"]")]
    public async Task Corrupt_AScopeThatIsNoString_IsSkippedAndCountedAsync(string scope)
    {
        _ = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(IndexPath, FactLine(",\"scope\":" + scope, "Open") + "\n", TestContext.Current.CancellationToken);

        FactIndex.Lookup lookup = await Index.OpenAsync(CheckOf(PlanOf(Open + "," + Read("s2"))), TestContext.Current.CancellationToken);

        Assert.Null(lookup.Error);
        Assert.Equal((1, 1), (lookup.Lines, lookup.Skipped));
        Assert.Empty(lookup.Flags);
    }

    // A plan that reads Order.Status of SO301000 in t2 at top: t2 opens the screen itself, so the read's screen is the one
    // a read in t1 has and only the scope tells the two apart.
    private static string InT2 => PlanOf(Open + "," + Tab("s2", "t2") + ",{\"id\":\"s3\",\"cmd\":\"open\",\"addr\":\"SO301000\"}," + Read("s4"));

    // The index of the state directory.
    private FactIndex Index => new(_state.Path, new StepClock());

    // A check of the plan given; a second check of one test has an id of its own, so the open line of the first is no
    // crash of it.
    private static CompiledCheck CheckOf(string plan, string id = "c1") => Compiled(Doc(Limits(), plan, "\"" + id + "\""), "n1");

    // A verdict line of the check old on Order.Status of SO301000, with the scope member given (or none) and the value it
    // wanted, written by hand.
    private static string FactLine(string scope, string value)
    {
        return "{\"t\":\"verdict\",\"time\":\"2025-12-01T00:00:00Z\",\"check\":\"old\",\"checkSha256\":\"00\",\"run\":\"r-old\","
            + "\"step\":\"s2\",\"screen\":\"SO301000\",\"cmd\":\"get\",\"addr\":\"Order.Status\"" + scope + ",\"expect\":{\"value\":\""
            + value + "\"},\"basis\":null,\"status\":\"pass\",\"verdict\":\"unverified\",\"file\":\"old-1.json\"}";
    }

    private static string Read(string id) => Get(id, "Order.Status", "Open");

    private static string Tab(string id, string value, string more = "") =>
        "{\"id\":\"" + id + "\",\"cmd\":\"tab\",\"value\":\"" + value + "\"" + more + "}";

    private static string Frame(string id, string value) =>
        "{\"id\":\"" + id + "\",\"cmd\":\"frame\",\"value\":\"" + value + "\"}";
}
