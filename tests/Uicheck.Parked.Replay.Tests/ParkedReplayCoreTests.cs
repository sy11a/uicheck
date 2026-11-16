using System.Text.Json;
using System.Text.RegularExpressions;
using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// The helpers of a parked test on the lab page: the same answers as the commands of the host, on the same
// fixture (decision 0002 B11). The helpers run in the NUnit lifecycle of a real page test.
[Collection(ParkedSerial.Name)]
public sealed partial class ParkedReplayCoreTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string NoPage = "no page: OpenAsync comes first";

    private readonly ParkedWorld _world = fixture.World;
    private readonly LabHost _lab = fixture.World.Lab;

    // The login of a lab of its own ends (the lab of the class stays logged in for the other tests): the
    // first open fails with the line of the probe, and the page of the test never went to the target.
    [Fact]
    public async Task Open_AnExpiredLogin_FailsWithTheLineOfTheProbeBeforeTheGotoAsync()
    {
        await using ParkedWorld world = await ParkedWorld.StartAsync(acuui: false);
        await using ParkedRun run = await ParkedRun.StartAsync(world);
        world.Lab.Fixture.InvalidateLoginSessions();

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.OpenStepAsync("/"));
        string next = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync("p\"x\"", "css:#desc"));
        IReadOnlyList<string> requested = world.Lab.Fixture.RequestedPaths;
        HostReply host = await world.Lab.AskAsync("expired", "open", "/");

        Assert.NotEqual(0, host.Code);
        Assert.Contains("login expired", host.Line, StringComparison.Ordinal);
        Assert.Equal(host.Line, message);
        Assert.Contains("/__login/home", requested, StringComparer.Ordinal);
        Assert.DoesNotContain("/", requested, StringComparer.Ordinal);
        Assert.DoesNotContain("/static/app", string.Join(' ', requested), StringComparison.Ordinal);
        Assert.Equal(NoPage, next);
    }

    [GeneratedRegex(@"^p""12,480\.00"" \(1 of (?<n>\d+)\)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FirstOfMany { get; }

    [GeneratedRegex(@"^\d+ matches: ""ITM-"" \(ambiguous\)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BareAmbiguous { get; }

    [Fact]
    public async Task Lifecycle_GivesTheTestAContextWithTheLoginAndAPageAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        // The login state reached the context: the page of the test is signed in without a login step.
        await run.Test.OpenStepAsync("/__login/home");
        await run.Test.ExpectGetStepAsync("p\"signed in\"", "css:#signed-in");
    }

    [Fact]
    public async Task Open_ByPath_PassesAndTheNextHelperSeesThePageAsync()
    {
        HostReply host = await _lab.AskAsync("core-open", "open", "/");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        await run.Test.OpenStepAsync("/");

        Assert.Equal(0, host.Code);
        await run.Test.ExpectGetStepAsync("p\"Open\"", "css:#status");
    }

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("ftp://lab.example/x")]
    [InlineData("javascript:alert(1)")]
    public async Task Open_ARefusedTarget_FailsWithTheLineOfTheHostAndTheTestStaysWithoutAPageAsync(string target)
    {
        HostReply host = await _lab.AskAsync("core-refused", "open", target);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.OpenStepAsync(target));

        Assert.NotEqual(0, host.Code);
        Assert.Equal(host.Line, message);
        Assert.Equal(NoPage, await ParkedAssert.FailureAsync(async () => await run.Test.SetStepAsync("css:#desc", "x")));
    }

    [Fact]
    public async Task Open_WithoutATarget_FailsWithTheLineOfTheHostAsync()
    {
        HostReply host = await _lab.AskAsync("core-notarget", "open");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.OpenStepAsync());

        Assert.Equal("open needs a URL", host.Line);
        Assert.Equal(host.Line, message);
    }

    [Fact]
    public async Task EveryHelperBeforeOpen_FailsWithNoPageAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        LabParked test = run.Test;
        string source = Path.Combine(Path.GetTempPath(), "Whatever.cs");

        Func<Task>[] steps =
        [
            async () => await test.SetStepAsync("css:#desc", "x"),
            async () => await test.ActStepAsync("css:#btn-save"),
            async () => await test.ExpectGetStepAsync("p\"x\"", "css:#desc"),
            async () => await test.ExpectNetStepAsync("*save*", "status", 1),
            async () => await test.ExpectFreshStepAsync(),
            async () => await test.ExpectTreeStepAsync("css:#hdr", "step1", source),
            async () => await test.ExpectShotStepAsync("css:#hdr", "step1", source),
        ];

        foreach (Func<Task> step in steps)
        {
            Assert.Equal(NoPage, await ParkedAssert.FailureAsync(step));
        }
    }

    [Fact]
    public async Task SetThenGet_ALabField_EqualsTheHostLineAsync()
    {
        const string session = "core-set";
        Assert.Equal(0, (await _lab.AskAsync(session, "open", "/")).Code);
        HostReply set = await _lab.AskAsync(session, "set", "css:#desc", "parity text");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        await run.Test.OpenStepAsync("/");
        await run.Test.SetStepAsync("css:#desc", "parity text");

        HostReply host = await _lab.AskAsync(session, "get", "css:#desc");
        Assert.Equal(0, set.Code);
        Assert.Equal("p\"parity text\"", host.Line);
        await run.Test.ExpectGetStepAsync(host.Line, "css:#desc");
    }

    [Fact]
    public async Task Get_AnAddressThatNamesManyElements_GivesTheOneOfNSuffixOfTheHostAsync()
    {
        const string session = "core-many";
        _ = await _lab.AskAsync(session, "open", "/");
        HostReply host = await _lab.AskAsync(session, "get", "css:#hdr input");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await run.Test.ExpectGetStepAsync(host.Line, "css:#hdr input");

        Assert.Matches(FirstOfMany, host.Line);
        string wrong = host.Line.Replace("(1 of ", "(1 of 9", StringComparison.Ordinal);
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync(wrong, "css:#hdr input"));
    }

    [Theory]
    [InlineData("css:#status")]
    [InlineData("css:#f1")]
    [InlineData("testid:save-btn")]
    [InlineData("role:button[name=\"Save\"]")]
    [InlineData("Description")]
    public async Task Get_TheAddressForms_EqualTheHostLineAsync(string address)
    {
        string session = "core-form-" + Guid.NewGuid().ToString("N");
        _ = await _lab.AskAsync(session, "open", "/");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await ParkedAssert.ParityOfGetAsync(_lab, session, run.Test, address);
    }

    [Fact]
    public async Task Get_ABareWordWithManyMatches_FailsAmbiguousWithoutARefAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync("p\"x\"", "ITM-"));

        Assert.Matches(BareAmbiguous, message);
    }

    [Fact]
    public async Task Get_ABareWordWithNoMatch_FailsWithTheLineOfTheHostAsync()
    {
        const string session = "core-none";
        _ = await _lab.AskAsync(session, "open", "/");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await ParkedAssert.ParityOfGetAsync(_lab, session, run.Test, "Nothingness");
        HostReply host = await _lab.AskAsync(session, "get", "Nothingness");
        Assert.Equal(1, host.Code);
        Assert.Equal("0 matches: \"Nothingness\"", host.Line);
    }

    [Fact]
    public async Task AnElementThatIsNotThere_FailsWithTheLineOfTheHostAsync()
    {
        const string session = "core-missing";
        _ = await _lab.AskAsync(session, "open", "/");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await ParkedAssert.ParityOfGetAsync(_lab, session, run.Test, "css:#nope");
        HostReply set = await _lab.AskAsync(session, "set", "css:#nope", "x");
        HostReply act = await _lab.AskAsync(session, "act", "css:#nope");

        Assert.Equal(1, set.Code);
        Assert.Equal(set.Line, await ParkedAssert.FailureAsync(async () => await run.Test.SetStepAsync("css:#nope", "x")));
        Assert.Equal(1, act.Code);
        Assert.Equal(act.Line, await ParkedAssert.FailureAsync(async () => await run.Test.ActStepAsync("css:#nope")));
    }

    [Fact]
    public async Task ARefAddress_FailsWithRefNeedsASessionInEveryElementHelperAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        Assert.Equal("ref needs a session: e12", await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync("p\"x\"", "ref:e12")));
        Assert.Equal("ref needs a session: e12", await ParkedAssert.FailureAsync(async () => await run.Test.SetStepAsync("ref:e12", "x")));
        Assert.Equal("ref needs a session: e12", await ParkedAssert.FailureAsync(async () => await run.Test.ActStepAsync("ref:e12")));
    }

    // #105: park replays a ref step with the css address of the locator the journal recorded for it. That address,
    // in a parked run without a session, reads the same element as the ref did in the host; the ref itself fails.
    [Fact]
    public async Task ARefStep_ReplayedByTheCssOfItsJournalLocator_GivesTheAnswerOfTheHostAsync()
    {
        string session = "core-ref-" + Guid.NewGuid().ToString("N");
        Assert.Equal(0, (await _lab.AskAsync(session, "open", "/")).Code);
        Assert.Equal(0, (await _lab.AskAsync(session, "set", "css:#desc", "via ref")).Code);
        HostReply find = await _lab.AskAsync(session, "find", "Description");
        HostReply get = await _lab.AskAsync(session, "get", "ref:e1");

        string journal = Path.Combine(_lab.StatePath, "journal", session + ".jsonl");
        string[] lines = await File.ReadAllLinesAsync(journal, TestContext.Current.CancellationToken);
        using JsonDocument step = JsonDocument.Parse(lines[^1]);
        string? locator = step.RootElement.GetProperty("locator").GetString();

        Assert.Equal("1 match: textbox p\"Description\" e1", find.Line);
        Assert.Equal(0, get.Code);
        Assert.Equal("p\"via ref\"", get.Line);
        Assert.Equal("get", step.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("ref:e1", step.RootElement.GetProperty("args")[0].GetString());
        Assert.False(string.IsNullOrWhiteSpace(locator), "the journal holds the locator of the ref");

        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.SetStepAsync("css:#desc", "via ref");

        await run.Test.ExpectGetStepAsync(get.Line, "css:" + locator);
        Assert.Equal("ref needs a session: e1", await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync(get.Line, "ref:e1")));
    }

    [Fact]
    public async Task ExpectGet_AWrongExpectation_FailsAndNamesBothValuesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetStepAsync("p\"Closed\"", "css:#status"));

        Assert.Contains("Closed", message, StringComparison.Ordinal);
        Assert.Contains("Open", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Act_AClickOfTheLab_EqualsTheHostLineAndTheStatusFollowsAsync()
    {
        const string session = "core-act";
        _ = await _lab.AskAsync(session, "open", "/");
        HostReply host = await _lab.AskAsync(session, "act", "role:button[name=\"Save\"]");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await run.Test.ActStepAsync("role:button[name=\"Save\"]");

        Assert.Equal(0, host.Code);
        Assert.StartsWith("clicked ", host.Line, StringComparison.Ordinal);
        await run.Test.ExpectNetStepAsync("*save*", "status", 1, new Uicheck.Testing.NetExpect("POST", 200, "p\"Saved\""));
        await run.Test.ExpectGetStepAsync("p\"Saved\"", "css:#status");
    }
}
