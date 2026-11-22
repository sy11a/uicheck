using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckEvidenceKit;
using static Uicheck.Core.Tests.Check.CheckKit;

namespace Uicheck.Core.Tests.Check;

// The evidence shots of a check (docs/cases/0003-feedback-loop, section 2.9, slice S8): the items of the check document
// and their refusals, and the shots at run time through scripted hosts: taken after their step whatever its status,
// "end" after the last main step that ran and before the routes and the cleanup, one picture per attempt at its own path,
// a failing shot recorded with its word and changing nothing, a shot that is no write, the stdout lines, and a verdict
// that is the same with and without evidence.
public sealed class CheckEvidenceTests : IDisposable
{
    private const string Shot = "shot Order.Status";
    private const string ShotTotal = "shot Order.Total";

    // The requests of the second route and of the cleanup, in either order.
    private static readonly string[] _routeAndCleanup = ["act Cancel", "get Order.Amount"];

    private readonly TempDirectory _state = new();
    private readonly TempDirectory _other = new();
    private readonly TempDirectory _shots = new();

    public CheckEvidenceTests()
    {
        _ = Directory.CreateDirectory(_state.Path);
        _ = Directory.CreateDirectory(_other.Path);
    }

    // The refusals of the evidence items (each exit 2 through the command line: CheckReportCommandTests).
    public static TheoryData<string, string> Refused { get; } = new()
    {
        { "\"evidence\":{}", "check refused: evidence is not an array" },
        { "\"evidence\":\"e1\"", "check refused: evidence is not an array" },
        { "\"evidence\":[1]", "check refused: evidence 1 is not an object" },
        { "\"evidence\":[" + Ev("e1") + ",[]]", "check refused: evidence 2 is not an object" },
        { "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\",\"note\":\"x\"}]", "check refused: evidence 1: unknown key note" },
        { "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\",\"addr\":\"Order.Status\",\"page\":true}]", "check refused: evidence 1: unknown key page" },
        { "\"evidence\":[{\"id\":\"e1\",\"id\":\"e2\",\"after\":\"s2\",\"addr\":\"Order.Status\"}]", "check refused: evidence 1: duplicate key id" },
        { "\"evidence\":[{\"after\":\"s2\",\"addr\":\"Order.Status\"}]", "check refused: evidence 1: id is missing" },
        { "\"evidence\":[{\"id\":\"e1\",\"addr\":\"Order.Status\"}]", "check refused: evidence 1: after is missing" },
        { "\"evidence\":[{\"id\":\"e1\",\"after\":\"s2\"}]", "check refused: evidence 1: addr is missing" },
        { "\"evidence\":[" + Ev("e.1") + "]", "check refused: evidence 1: id takes 1-32 letters, digits, '_' or '-'" },
        { "\"evidence\":[" + Ev("e 1") + "]", "check refused: evidence 1: id takes 1-32 letters, digits, '_' or '-'" },
        { "\"evidence\":[" + Ev("../e1") + "]", "check refused: evidence 1: id takes 1-32 letters, digits, '_' or '-'" },
        { "\"evidence\":[" + Ev("e1") + "," + Ev("e/2") + "]", "check refused: evidence 2: id takes 1-32 letters, digits, '_' or '-'" },
        { "\"evidence\":[" + Ev("e1", after: "s 2") + "]", "check refused: evidence 1: after takes the id of a main step or end" },
        { "\"evidence\":[" + Ev("e1") + "," + Ev("e1", after: "end") + "]", "check refused: evidence e1 is there twice" },
        { "\"evidence\":[" + Ev("e1", after: "s9") + "]", "check refused: evidence e1: after s9 names no main step" },
    };

    public void Dispose()
    {
        _state.Dispose();
        _other.Dispose();
        _shots.Dispose();
    }

    // ---- the check document (2.9) ----

    [Theory]
    [MemberData(nameof(Refused))]
    public void Validate_EvidenceItem_IsRefusedWithItsLine(string evidence, string line) =>
        Assert.Equal(line, Refusal(Doc(evidence)));

    // At most 8: nine are refused, eight are taken in their order.
    [Fact]
    public void Validate_NineItems_AreRefused_EightAreTaken()
    {
        string[] nine = [.. Enumerable.Range(1, 9).Select(n => Ev("e" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)))];

        Assert.Equal("check refused: evidence takes at most 8 items", Refusal(Doc(Evidence(nine))));
        CompiledCheck eight = Compiled(Doc(Evidence(nine[..8])));
        Assert.Equal(["e1", "e2", "e3", "e4", "e5", "e6", "e7", "e8"], eight.Evidence.Select(shot => shot.Id), StringComparer.Ordinal);
        Assert.All(eight.Evidence, shot => Assert.Equal(("s2", "Order.Status"), (shot.After, shot.Addr)));
    }

    // An id of more than 32 characters is refused (by its length or by its form).
    [Fact]
    public void Validate_IdOver32_IsRefused() =>
        Assert.StartsWith("check refused: evidence 1: id takes 1", Refusal(Doc(Evidence(Ev(new string('e', 33))))), StringComparison.Ordinal);

    // after names a main step: a step of pre, of a verify route or of cleanup is none.
    [Theory]
    [InlineData("p0")]
    [InlineData("v1")]
    [InlineData("c1")]
    public void Validate_AfterNamingAPreVerifyOrCleanupStep_IsRefused(string after)
    {
        string plan = PlanOf(GreenSteps, ",\"pre\":[" + Get("p0", "Order.Status", "Open") + "],\"cleanup\":[" + Act("c1", "Cancel") + "]");
        string json = Doc("\"verify\":[" + Route("s2", "field", RouteRead()) + "]," + Evidence(Ev("e1", after: after)), plan);

        Assert.Equal("check refused: evidence e1: after " + after + " names no main step", Refusal(json));
    }

    // after takes a main step or end; the absent key is no evidence.
    [Theory]
    [InlineData("s1")]
    [InlineData("s2")]
    [InlineData("end")]
    public void Validate_AfterAMainStepOrEnd_IsTaken(string after)
    {
        CheckEvidence shot = Assert.Single(Compiled(Doc(Evidence(Ev("e1", after: after, addr: "Document.Status")))).Evidence);

        Assert.Equal(("e1", after, "Document.Status"), (shot.Id, shot.After, shot.Addr));
        Assert.Empty(Compiled(Doc()).Evidence);
    }

    // ---- at run time (2.9) ----

    // A shot is taken after its step whatever the step's status: after a pass and after a value miss alike, in the
    // session of the attempt, right after the step's own request.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shot_AfterAStepThatPassedOrMissed_IsTakenRightAfterItAsync(bool miss)
    {
        CheckHosts hosts = Green();
        string picture = Picture(OutOf(_state.Path), "a.png", 7);
        _ = hosts.On(Shot, ShotLine(picture));
        if (miss)
        {
            _ = hosts.On(Status, Other);
        }

        using Ran ran = await RunAsync(Doc(Evidence(Ev("e1")) + "," + Limits(1, 1)), _state.Path, hosts);

        Assert.Equal(miss ? "no-rerun" : "single-route", ran.Words.Reason);
        JsonElement shot = Assert.Single(EvidenceOf(ran));
        Assert.Equal(("e1", "s2", "Order.Status", 1), (TextOf(shot, "id"), TextOf(shot, "step"), TextOf(shot, "addr"), shot.GetProperty("attempt").GetInt32()));
        Assert.Equal(JsonValueKind.Null, shot.GetProperty("failed").ValueKind);
        Assert.True(File.Exists(TextOf(shot, "path")), shot.GetRawText());
        Assert.Equal(("160x22", 6), (TextOf(shot, "size"), shot.GetProperty("tokens").GetInt64()));
        List<string> calls = hosts["check-c1-1"].Calls;
        Assert.Equal(calls.IndexOf(Status) + 1, calls.IndexOf(Shot));
    }

    // The order from the host's requests: a shot right after its step; "end" after the last main step, before the
    // second routes and the cleanup.
    [Fact]
    public async Task Shot_AfterItsStep_AndEndAfterTheLastMainStepBeforeRoutesAndCleanupAsync()
    {
        CheckHosts hosts = Green().On(Total, "p\"1\"").On("get Order.Amount", "p\"1\"");
        _ = hosts.On(Shot, ShotLine(Picture(OutOf(_state.Path), "a.png", 1))).On(ShotTotal, ShotLine(Picture(OutOf(_state.Path), "b.png", 2)));
        string plan = PlanOf(GreenSteps + "," + Get("s3", "Order.Total", "1"), ",\"cleanup\":[" + Act("c1", "Cancel") + "]");
        string route = "\"verify\":[" + Route("s3", "field", Get("v1", "Order.Amount", "1")) + "]";
        string evidence = Evidence(Ev("e2", after: "end", addr: "Order.Total"), Ev("e1"));

        using Ran ran = await RunAsync(Doc(route + "," + evidence + "," + Limits(1, 1), plan), _state.Path, hosts);

        List<string> calls = hosts["check-c1-1"].Calls;
        Assert.Equal(["end", "open SO301000", Status, Shot, Total, ShotTotal], calls.Take(6), StringComparer.Ordinal);
        Assert.Equal(_routeAndCleanup, calls.Skip(6).Take(2).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["end"], calls.Skip(8), StringComparer.Ordinal);
        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.All(EvidenceOf(ran), shot => Assert.Equal(JsonValueKind.Null, shot.GetProperty("failed").ValueKind));
        Assert.Equal(["end", "s2"], EvidenceOf(ran).Select(shot => TextOf(shot, "step")), StringComparer.Ordinal);
    }

    // A grounding miss at s2 stops the plan: a shot after s2 is still taken, "end" follows s2 (the last main step that
    // ran), and a shot after s3 (skipped) is not-run with no request sent for it.
    [Fact]
    public async Task Shot_AfterASkippedStep_IsNotRun_EndFollowsTheLastStepThatRanAsync()
    {
        CheckHosts hosts = Green().On(Status, "not found: Order.Status", 1).On(Total, "p\"1\"");
        _ = hosts.On(ShotTotal, ShotLine(Picture(OutOf(_state.Path), "b.png", 2))).On("shot Order.Amount", ShotLine(Picture(OutOf(_state.Path), "c.png", 3)));
        string plan = PlanOf(GreenSteps + "," + Get("s3", "Order.Total", "1"));
        string evidence = Evidence(Ev("e1", after: "s3", addr: "Order.Amount"), Ev("e2", after: "end", addr: "Order.Total"), Ev("e3", addr: "Order.Total"));

        using Ran ran = await RunAsync(Doc(evidence + "," + Limits(1, 1), plan), _state.Path, hosts);

        Assert.Equal(("blocked", "miss"), (ran.Words.Verdict, ran.Words.Reason));
        Dictionary<string, JsonElement> shots = EvidenceOf(ran).ToDictionary(shot => TextOf(shot, "id")!, StringComparer.Ordinal);
        Assert.Equal("not-run", TextOf(shots["e1"], "failed"));
        Assert.Null(TextOf(shots["e1"], "path"));
        Assert.Null(TextOf(shots["e2"], "failed"));
        Assert.Null(TextOf(shots["e3"], "failed"));
        List<string> calls = hosts["check-c1-1"].Calls;
        Assert.DoesNotContain("shot Order.Amount", calls, StringComparer.Ordinal);
        Assert.DoesNotContain(Total, calls, StringComparer.Ordinal);
        Assert.Equal([Status, ShotTotal, ShotTotal, "end"], calls[calls.IndexOf(Status)..], StringComparer.Ordinal);
    }

    // One picture per attempt at checks/results/<verdict name>/<id>-<n>.png, 0600 in a 0700 directory, its bytes those
    // the shot wrote, its sha256 and bytes in the verdict file those of the file.
    [Fact]
    public async Task Pictures_OnePerAttempt_AtTheirOwnPathWithModeAndHashAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-1"].On(Status, Other);
        string first = Picture(OutOf(_state.Path, 1), "a1.png", 1);
        string second = Picture(OutOf(_state.Path, 2), "a2.png", 2, length: 80);
        _ = hosts["check-c1-1"].On(Shot, ShotLine(first));
        _ = hosts["check-c1-2"].On(Shot, ShotLine(second));

        using Ran ran = await RunAsync(Doc(Evidence(Ev("e1")) + "," + Limits(3, 1)), _state.Path, hosts);

        Assert.Equal("flaky", ran.Words.Verdict);
        string folder = Path.Combine(_state.Path, "checks", "results", Path.GetFileNameWithoutExtension(ran.VerdictPath));
        JsonElement[] shots = EvidenceOf(ran);
        Assert.Equal([1, 2], shots.Select(shot => shot.GetProperty("attempt").GetInt32()));
        foreach ((JsonElement shot, string source, int n) in shots.Zip([first, second], [1, 2]))
        {
            string path = TextOf(shot, "path")!;
            Assert.Equal(Path.Combine(folder, "e1-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png"), path);
            Assert.Equal(await BytesAsync(source), await BytesAsync(path));
            Assert.Equal(Sha256Of(path), TextOf(shot, "sha256"));
            Assert.Equal(new FileInfo(path).Length, shot.GetProperty("bytes").GetInt64());
            Assert.True(OperatingSystem.IsWindows() || File.GetUnixFileMode(path) is (UnixFileMode.UserRead | UnixFileMode.UserWrite), path);
        }

        Assert.True(
            OperatingSystem.IsWindows() || File.GetUnixFileMode(folder) is (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute),
            folder);
    }

    // A shot that fails changes nothing: the verdict, the exit and line 1 are those of the same check without evidence;
    // the shot is recorded failed with its word, and a stall seen by a shot runs no attempt again.
    [Theory]
    [InlineData("not found: Order.Status", 1, "miss")]
    [InlineData("not shown: Order.Status", 1, "hidden")]
    [InlineData(Stalled, 4, "site-timeout")]
    [InlineData(LoginLost, 3, "login")]
    public async Task Shot_ThatFails_ChangesNothingAndIsRecordedWithItsWordAsync(string answer, int code, string word)
    {
        CheckHosts with = Green().On(Shot, answer, code);
        CheckHosts without = Green();

        using Ran shot = await RunAsync(Doc(Evidence(Ev("e1")) + "," + Limits(3, 1)), _state.Path, with);
        using Ran plain = await RunAsync(Doc(Limits(3, 1)), _other.Path, without);

        Assert.Equal((plain.Exit, Unpathed(plain.First)), (shot.Exit, Unpathed(shot.First)));
        Assert.Equal(plain.Words, shot.Words);
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], with.Asked);
        JsonElement entry = Assert.Single(EvidenceOf(shot));
        Assert.Equal(word, TextOf(entry, "failed"));
        Assert.Null(TextOf(entry, "path"));
        Assert.Equal("evidence e1 failed " + word, shot.Lines[^1]);
    }

    // A shot whose answer names no picture it could keep: not-saved (the writer's word).
    [Theory]
    [InlineData("ok")]
    [InlineData("missing")]
    public async Task Shot_WithNoPictureToKeep_IsNotSavedAsync(string kind)
    {
        string answer = kind is "ok" ? "ok" : ShotLine(Path.Combine(OutOf(_state.Path), "nope.png"));
        CheckHosts hosts = Green().On(Shot, answer);

        using Ran ran = await RunAsync(Doc(Evidence(Ev("e1")) + "," + Limits(3, 1)), _state.Path, hosts);

        Assert.Equal("single-route", ran.Words.Reason);
        Assert.Equal("not-saved", TextOf(Assert.Single(EvidenceOf(ran)), "failed"));
    }

    // Review 2, finding 11: a shot whose send throws (a broken pipe) changes nothing (2.9): after its step or at the
    // end, with an agreeing route the check is still verified-pass exit 0; the shot is failed not-saved.
    [Theory]
    [InlineData("s2")]
    [InlineData("end")]
    public async Task Shot_ThatThrows_LeavesTheVerdictAsync(string after)
    {
        CheckHosts hosts = Green().On("get Order.Code", Shown);
        hosts["check-c1-1"].During = request =>
        {
            if (request is Shot)
            {
                throw new IOException("broken pipe");
            }

            return Task.CompletedTask;
        };
        string route = "\"verify\":[" + Route("s2", "field", Get("v1", "Order.Code", "Open")) + "],";

        using Ran ran = await RunAsync(Doc(route + Evidence(Ev("e1", after: after)) + "," + Limits(3, 1)), _state.Path, hosts);

        Assert.Equal(("verified-pass", null, "done"), ran.Words);
        Assert.Equal(0, ran.Exit);
        Assert.Contains(Shot, hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.Equal("not-saved", TextOf(Assert.Single(EvidenceOf(ran)), "failed"));
        Assert.Equal("evidence e1 failed not-saved", ran.Lines[^1]);
    }

    // Review 2, finding 13: the picture is taken only from under <state>/out/<the attempt's session>, with no link on the
    // way: a picture elsewhere, in another session's folder, a link to one elsewhere, or a session folder that is a link
    // is not-saved, nothing is copied, and the verdict is that of the same check with a picture it could keep.
    [Theory]
    [InlineData("outside")]
    [InlineData("other-session")]
    [InlineData("link")]
    [InlineData("folder-link")]
    public async Task Shot_APictureOutsideItsOutFolderOrBehindALink_IsNotSavedAsync(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && kind.EndsWith("link", StringComparison.Ordinal), "a link needs a privilege on Windows");
        string outside = Picture(_shots.Path, "a.png", 7);
        string own = Path.Combine(OutOf(_state.Path), "a.png");
        string named = kind switch
        {
            "outside" => outside,
            "other-session" => Picture(OutOf(_state.Path, 2), "a.png", 7),
            _ => own,
        };
        if (kind is "link")
        {
            _ = Directory.CreateDirectory(OutOf(_state.Path));
            _ = File.CreateSymbolicLink(own, outside);
        }
        else if (kind is "folder-link")
        {
            _ = Directory.CreateDirectory(Path.Combine(_state.Path, "out"));
            _ = Directory.CreateSymbolicLink(OutOf(_state.Path), _shots.Path);
        }

        CheckHosts hosts = Green().On(Shot, ShotLine(named));

        using Ran ran = await RunAsync(Doc(Evidence(Ev("e1")) + "," + Limits(1, 1)), _state.Path, hosts);

        Assert.Equal(("unverified", "single-route", "human"), ran.Words);
        JsonElement entry = Assert.Single(EvidenceOf(ran));
        Assert.Equal("not-saved", TextOf(entry, "failed"));
        Assert.Null(TextOf(entry, "path"));
        string pictures = Path.Combine(_state.Path, "checks", "results", Path.GetFileNameWithoutExtension(ran.VerdictPath));
        Assert.False(Directory.Exists(pictures) && Directory.EnumerateFileSystemEntries(pictures).Any(), pictures);
    }

    // A second run of the same check keeps the first run's pictures byte for byte; its own go to its own folder.
    [Fact]
    public async Task SecondRun_KeepsTheFirstRunsPicturesByteForByteAsync()
    {
        string json = Doc(Evidence(Ev("e1")) + "," + Limits(1, 1));
        string source = Picture(OutOf(_state.Path), "a.png", 1);
        CheckHosts first = Green().On(Shot, ShotLine(source));
        using Ran one = await RunAsync(CompiledAt(json, PlanKit.Now, "aaa111"), _state.Path, first);
        string kept = TextOf(Assert.Single(EvidenceOf(one)), "path")!;
        byte[] before = await BytesAsync(kept);

        _ = Picture(OutOf(_state.Path), "a.png", 9, length: 99);
        CheckHosts second = Green().On(Shot, ShotLine(source));
        using Ran two = await RunAsync(CompiledAt(json, PlanKit.Now.AddMinutes(1), "bbb222"), _state.Path, second);

        string again = TextOf(Assert.Single(EvidenceOf(two)), "path")!;
        Assert.NotEqual(one.VerdictPath, two.VerdictPath, StringComparer.Ordinal);
        Assert.NotEqual(Path.GetDirectoryName(kept), Path.GetDirectoryName(again), StringComparer.Ordinal);
        Assert.Equal(before, await BytesAsync(kept));
        Assert.Equal(Sha256Of(kept), TextOf(EvidenceOf(one)[0], "sha256"));
        Assert.Equal(await BytesAsync(source), await BytesAsync(again));
    }

    // A shot is no write for the write guard: a stall after a shot alone runs the check again.
    [Fact]
    public async Task Guard_AStallAfterAShotOnly_RunsTheCheckAgainAsync()
    {
        CheckHosts hosts = Green().On(Total, "p\"1\"");
        _ = hosts["check-c1-1"].On(Total, Stalled, 4).On(Shot, ShotLine(Picture(OutOf(_state.Path, 1), "a.png", 1)));
        _ = hosts["check-c1-2"].On(Shot, ShotLine(Picture(OutOf(_state.Path, 2), "a.png", 1)));
        string plan = PlanOf(GreenSteps + "," + Get("s3", "Order.Total", "1"));

        using Ran ran = await RunAsync(Doc(Evidence(Ev("e1"), Ev("e0", after: "s1")) + "," + Limits(3, 1), plan), _state.Path, hosts);

        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1", "check-c1-2"], hosts.Asked);
        Assert.Equal(("unverified", "single-route", "human"), ran.Words);
        Assert.Contains(Shot, hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.Equal(2, AttemptsOf(ran).Length);
    }

    // stdout: line 1, the plan's lines of the last attempt as without evidence, then one evidence line per evidence of the
    // last attempt in the order of the check: evidence <id> <path> tokens=<n>, or evidence <id> failed <word>.
    [Fact]
    public async Task Stdout_OneEvidenceLinePerEvidenceOfTheLastAttempt_AfterThePlansLinesAsync()
    {
        CheckHosts with = Green().On(Status, Other).On(ShotTotal, "not found: Order.Total", 1);
        _ = with["check-c1-1"].On(Shot, ShotLine(Picture(OutOf(_state.Path, 1), "a1.png", 1)));
        _ = with["check-c1-2"].On(Shot, ShotLine(Picture(OutOf(_state.Path, 2), "a2.png", 2)));
        CheckHosts without = Green().On(Status, Other);

        using Ran shot = await RunAsync(Doc(Evidence(Ev("e1"), Ev("e2", after: "end", addr: "Order.Total")) + "," + Limits(3, 1)), _state.Path, with);
        using Ran plain = await RunAsync(Doc(Limits(3, 1)), _other.Path, without);

        Assert.Equal("verified-mismatch", shot.Words.Verdict);
        Assert.Equal(plain.Lines.Count + 2, shot.Lines.Count);
        Assert.Equal(Unpathed(plain.First), Unpathed(shot.First));
        Assert.Equal(
            plain.Lines.Skip(1).Select(Unrooted(_other.Path)),
            shot.Lines.Skip(1).Take(plain.Lines.Count - 1).Select(Unrooted(_state.Path)),
            StringComparer.Ordinal);
        string kept = TextOf(Assert.Single(EvidenceOf(shot), entry => entry.GetProperty("attempt").GetInt32() is 2 && TextOf(entry, "id") is "e1"), "path")!;
        Assert.Equal(["evidence e1 " + kept + " tokens=6", "evidence e2 failed miss"], shot.Lines.Skip(plain.Lines.Count), StringComparer.Ordinal);
    }

    // The verdict is the same with and without evidence (every shot kept): pass, mismatch, flaky and blocked; the judged
    // steps of the verdict file are the same.
    [Theory]
    [InlineData("pass")]
    [InlineData("mismatch")]
    [InlineData("flaky")]
    [InlineData("blocked")]
    public async Task Verdict_IsTheSameWithAndWithoutEvidenceAsync(string scenario)
    {
        CheckHosts with = Scenario(scenario);
        for (int n = 1; n <= 3; n++)
        {
            // Each attempt's shot answers with a picture in the out folder of its own session.
            _ = with["check-c1-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)].On(Shot, ShotLine(Picture(OutOf(_state.Path, n), "a.png", 1)));
        }

        CheckHosts without = Scenario(scenario);
        string route = scenario is "pass" ? "\"verify\":[" + Route("s2", "field", Get("v1", "Order.Code", "Open")) + "]," : string.Empty;

        using Ran shot = await RunAsync(Doc(route + Evidence(Ev("e1"), Ev("e2", after: "end")) + "," + Limits(3, 1)), _state.Path, with);
        using Ran plain = await RunAsync(Doc(route + Limits(3, 1)), _other.Path, without);

        Assert.Equal(
            scenario switch { "pass" => "verified-pass", "mismatch" => "verified-mismatch", "flaky" => "flaky", _ => "blocked" },
            plain.Words.Verdict);
        Assert.Equal(plain.Words, shot.Words);
        Assert.Equal((plain.Exit, Unpathed(plain.First)), (shot.Exit, Unpathed(shot.First)));
        Assert.Equal(StepsOf(plain), StepsOf(shot));
        Assert.Equal(without.Asked, with.Asked);
        Assert.Equal(2 * plain.Verdict.RootElement.GetProperty("attempts").GetArrayLength(), EvidenceOf(shot).Length);
    }

    // The hosts of a scenario of the theory above.
    private static CheckHosts Scenario(string scenario)
    {
        CheckHosts hosts = Green().On("get Order.Code", Shown);
        if (scenario is "mismatch")
        {
            _ = hosts.On(Status, Other);
        }
        else if (scenario is "flaky")
        {
            _ = hosts["check-c1-1"].On(Status, Other);
        }
        else if (scenario is "blocked")
        {
            _ = hosts.On("open SO301000", LoginLost, 3);
        }

        return hosts;
    }

    // The judged steps of the verdict file: id, attempt, status and why.
    private static string[] StepsOf(Ran ran)
    {
        return
        [
            .. ran.Verdict.RootElement.GetProperty("steps").EnumerateArray()
                .Select(step => TextOf(step, "id") + " a" + step.GetProperty("attempt").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " " + TextOf(step, "status") + " " + TextOf(step, "why")),
        ];
    }

    private static async Task<byte[]> BytesAsync(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        return bytes;
    }

    // A line with a state directory in it made the same for two state directories.
    private static Func<string, string> Unrooted(string state) => line => line.Replace(state, "<state>", StringComparison.Ordinal);
}
