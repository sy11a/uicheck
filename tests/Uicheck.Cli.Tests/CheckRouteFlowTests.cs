using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Uicheck.Cli.Tests;

// `uicheck check run` end to end with second routes and the fact index, against a real host of the site lab with the
// acuui layer, signed in, as CheckRunFlowTests: an agreeing net, field and reopen route; the selector switch (shown
// text against the code in the load answer) and a net route that finds nothing to read; the index file, its lines and
// its keys, plan text only; a crash shown to the next run of its id; a pass after a mismatch with another expectation;
// eight runs at once.
[Collection("console")]
public sealed partial class CheckRouteFlowTests : IAsyncLifetime
{
    private const string Claim = "Zq9claim the routes agree";
    private const string Mark = "{\"id\":\"s0\",\"cmd\":\"mark\"}";
    private const string OpenSo = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"SO301000\"}";
    private const string OpenFv = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"FV301000\"}";
    private const string ReadOpen = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}";
    private const string ReadTotal = "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Order.OrderTotal\",\"expect\":{\"num\":12480,\"tol\":0}}";

    // The field route of Order.Status: the same field by its element id.
    private const string FieldRoute = "{\"for\":\"s2\",\"kind\":\"field\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"css:#edOrder-Status\",\"expect\":{\"value\":\"Open\"}}]}";

    // The net route of Ship Via on FV301000: the code in the load answer the page fetches under the selector switch.
    private const string LoadRoute = "{\"for\":\"s2\",\"kind\":\"net\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"net\",\"glob\":\"*FV301000/load*\",\"path\":\"fields.ShipVia\",\"expect\":{\"value\":\"UPSGROUND\"}}]}";

    private readonly CliSandbox _sandbox = new();
    private SignedInLab? _lab;

    private SignedInLab Lab => _lab ?? throw new InvalidOperationException("the lab did not start");

    private string Checks => Path.Combine(_sandbox.StateOf("lab"), "checks");

    private string IndexPath => Path.Combine(Checks, "facts.jsonl");

    public async ValueTask InitializeAsync() => _lab = await SignedInLab.StartAsync(_sandbox);

    public async ValueTask DisposeAsync()
    {
        if (_lab is not null)
        {
            await _lab.DisposeAsync();
        }

        _sandbox.Dispose();
    }

    // ---- agreeing routes (2.3) ----

    // A green check with an agreeing net route: the page shows the description of Ship Via, its load answer carries the
    // code; the main read wants the shown text, the route the code: verified-pass next=done, exit 0.
    [Fact]
    public async Task NetRoute_Agreeing_IsVerifiedPassExitZeroAsync()
    {
        await Lab.Fixture.ShowSelectorDescriptionAsync();
        const string shown = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.ShipVia\",\"expect\":{\"value\":\"UPS Ground\"}}";

        (int code, string[] lines) = Run(Check("so-net", Plan("net-plan", "\"FV301000\"", Mark + "," + OpenFv + "," + shown), Verify(LoadRoute)));

        Assert.Equal(0, code);
        Assert.Matches(@"^check so-net: verified-pass attempts=1 next=done verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement route = Assert.Single(verdict.RootElement.GetProperty("routes").EnumerateArray());
        Assert.Equal(("agree", true), (route.GetProperty("note").GetString(), route.GetProperty("sameResponse").GetBoolean()));
    }

    // A green check with an agreeing field route (the same field by its element id): verified-pass, exit 0.
    [Fact]
    public void FieldRoute_Agreeing_IsVerifiedPassExitZero()
    {
        (int code, string[] lines) = Run(Check("so-field", Plan("field-plan", "\"SO301000\"", OpenSo + "," + ReadOpen), Verify(FieldRoute)));

        Assert.Equal(0, code);
        Assert.Matches(@"^check so-field: verified-pass attempts=1 next=done verdict \S+$", lines[0]);
    }

    // A reopen on the fixed record: the first open again in its own session check-<id>-1-v, then the read; verified-pass,
    // and that session is ended: the host's session count is back to its start.
    [Fact]
    public async Task ReopenRoute_OnAFixedRecord_IsVerifiedPassAndItsSessionIsEndedAsync()
    {
        int before = await Lab.SessionsAsync();
        const string reopen = "{\"for\":\"s2\",\"kind\":\"reopen\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"}}]}";

        (int code, string[] lines) = Run(Check("so-reopen", Plan("reopen-plan", "\"SO301000\"", OpenSo + "," + ReadOpen), Verify(reopen)));

        Assert.Equal(0, code);
        Assert.Matches(@"^check so-reopen: verified-pass attempts=1 next=done verdict \S+$", lines[0]);
        Assert.Equal(before, await Lab.SessionsAsync());
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement route = Assert.Single(verdict.RootElement.GetProperty("routes").EnumerateArray());
        Assert.Equal("check-so-reopen-1-v", route.GetProperty("session").GetString());
        Assert.True(route.GetProperty("ended").GetBoolean());
        Assert.False(route.GetProperty("sameResponse").GetBoolean());
    }

    // ---- routes that differ or cannot be read ----

    // The selector switch with the main read wanting the code where the page shows the description: the main read
    // misses, the net route on the load answer agrees with the expectation: unverified routes-differ next=human on the
    // main step (triage step 2), one attempt, exit 1; the triage lists route.
    [Fact]
    public async Task SelectorSwitch_TheMainReadWantsTheCode_IsRoutesDifferAsync()
    {
        await Lab.Fixture.ShowSelectorDescriptionAsync();
        const string code = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.ShipVia\",\"expect\":{\"value\":\"UPSGROUND\"}}";

        (int exit, string[] lines) = Run(Check("so-sel", Plan("sel-plan", "\"FV301000\"", Mark + "," + OpenFv + "," + code), Verify(LoadRoute)));

        Assert.Equal(1, exit);
        Assert.Matches(@"^check so-sel: unverified s2 value reason=routes-differ attempts=1 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        Assert.Contains("route", verdict.RootElement.GetProperty("triage").EnumerateArray().Select(step => step.GetString()), StringComparer.Ordinal);
        Assert.DoesNotContain("verified-mismatch", string.Join('\n', lines), StringComparison.Ordinal);
    }

    // A net route with no matching request, and one whose JSON path is missing: unverified route-miss next=revise, exit 1,
    // never a mismatch.
    [Theory]
    [InlineData("nomatch")]
    [InlineData("missing")]
    public async Task NetRoute_NothingToRead_IsRouteMissAsync(string kind)
    {
        await Lab.Fixture.ShowSelectorDescriptionAsync();
        const string shown = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.ShipVia\",\"expect\":{\"value\":\"UPS Ground\"}}";
        string route = kind is "nomatch"
            ? LoadRoute.Replace("*FV301000/load*", "*no-such-request*", StringComparison.Ordinal)
            : LoadRoute.Replace("fields.ShipVia", "fields.NoSuchField", StringComparison.Ordinal);

        (int exit, string[] lines) = Run(Check("so-miss-" + kind, Plan("miss-plan", "\"FV301000\"", Mark + "," + OpenFv + "," + shown), Verify(route)));

        Assert.Equal(1, exit);
        Assert.Matches("^check so-miss-" + kind + @": unverified (\S+ \S+ )?reason=route-miss attempts=1 next=revise verdict \S+$", lines[0]);
        Assert.DoesNotContain("verified-mismatch", string.Join('\n', lines), StringComparison.Ordinal);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        Assert.Equal("miss", Assert.Single(verdict.RootElement.GetProperty("routes").EnumerateArray()).GetProperty("note").GetString());
    }

    // The field moved to another tab with a stale first-route read: Ship Via moved to Totals with a new value, a stale
    // copy stays on Shipping; the main read of Shipping.ShipVia passes on the stale copy, the field route on the moved
    // field reads the new value: unverified routes-differ next=human, exit 1, never a pass. (The plain /__move-field
    // switch moves the field without changing a value: every read agrees on it, so it cannot give routes-differ.)
    [Fact]
    public async Task MovedField_AStaleFirstRouteRead_IsRoutesDifferAsync()
    {
        await Lab.Fixture.MoveFieldStaleAsync();
        const string steps = "{\"id\":\"s1\",\"cmd\":\"open\",\"addr\":\"TS301000\"},"
            + "{\"id\":\"s2\",\"cmd\":\"act\",\"addr\":\"Shipping\",\"effect\":\"read\"},"
            + "{\"id\":\"s3\",\"cmd\":\"get\",\"addr\":\"Shipping.ShipVia\",\"expect\":{\"value\":\"FEDEX-GROUND\"}}";
        const string route = "{\"for\":\"s3\",\"kind\":\"field\",\"steps\":[{\"id\":\"v1\",\"cmd\":\"get\",\"addr\":\"css:#edTotals-ShipVia\",\"expect\":{\"value\":\"FEDEX-GROUND\"}}]}";

        (int exit, string[] lines) = Run(Check("so-moved", Plan("moved-plan", "\"TS301000\"", steps), Verify(route)));

        Assert.Equal(1, exit);
        Assert.Matches(@"^check so-moved: unverified (\S+ \S+ )?reason=routes-differ attempts=1 next=human verdict \S+$", lines[0]);
        using JsonDocument verdict = await VerdictAsync(lines[0]);
        JsonElement only = Assert.Single(verdict.RootElement.GetProperty("routes").EnumerateArray());
        Assert.Equal("differ", only.GetProperty("note").GetString());
        Assert.Contains("UPS-2DAY", only.GetProperty("line").GetString(), StringComparison.Ordinal);
    }

    // ---- the fact index (2.6) ----

    // <state>/lab/checks/facts.jsonl, 0600: one open line and one verdict line per judged step with an expectation, with
    // their keys; a run whose page shows text the plan never names leaves that text out of the index; the verdict file of
    // the second run names the index's first time and its lines.
    [Fact]
    public async Task Index_HoldsPlanTextOnly_AndItsAgeIsInTheVerdictFileAsync()
    {
        (_, string[] green) = Run(Check("so-idx", Plan("idx-plan", "\"SO301000\"", OpenSo + "," + ReadOpen + "," + ReadTotal), Verify(FieldRoute)));
        Assert.StartsWith("check so-idx: verified-pass ", green[0], StringComparison.Ordinal);

        Assert.True(File.Exists(IndexPath), IndexPath);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(IndexPath));
        }

        string[] first = await File.ReadAllLinesAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.Equal(3, first.Length);
        using (JsonDocument open = JsonDocument.Parse(first[0]))
        {
            Assert.Equal(["t", "time", "check", "checkSha256", "run"], open.RootElement.EnumerateObject().Select(property => property.Name), StringComparer.Ordinal);
        }

        string[] keys = ["t", "time", "check", "checkSha256", "run", "step", "screen", "cmd", "addr", "expect", "basis", "status", "verdict", "file"];
        foreach (string text in first[1..])
        {
            using JsonDocument line = JsonDocument.Parse(text);
            Assert.Equal(keys.Order(StringComparer.Ordinal), line.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
            Assert.Equal(("SO301000", "verified-pass"), (line.RootElement.GetProperty("screen").GetString(), line.RootElement.GetProperty("verdict").GetString()));
        }

        // FV301000 shows Ship Via as UPSGROUND - UPS Ground; the plan names neither.
        const string read = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"CurrentDocument.ShipVia\",\"expect\":{\"value\":\"x\"}}";
        (_, string[] miss) = Run(Check("so-text", Plan("text-plan", "\"FV301000\"", OpenFv + "," + read), "\"limits\":{\"attempts\":1,\"backoff_s\":1}"));

        string index = await File.ReadAllTextAsync(IndexPath, TestContext.Current.CancellationToken);
        Assert.Contains("\"so-text\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain("UPSGROUND", index, StringComparison.Ordinal);
        Assert.DoesNotContain("UPS Ground", index, StringComparison.Ordinal);
        using JsonDocument verdict = await VerdictAsync(miss[0]);
        Assert.Contains("UPSGROUND", verdict.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(3, verdict.RootElement.GetProperty("indexLines").GetInt32());
        using JsonDocument firstOpen = JsonDocument.Parse(first[0]);
        Assert.Equal(firstOpen.RootElement.GetProperty("time").GetString(), verdict.RootElement.GetProperty("indexFirst").GetString());
    }

    // An open line no verdict closed (a killed run): the next run of that id carries crashed on line 1 and in the verdict
    // file; a run of another id does not.
    [Fact]
    public async Task Index_AnUnclosedOpenLine_IsCrashedForTheNextRunOfItsIdAsync()
    {
        _ = OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(Checks)
            : Directory.CreateDirectory(Checks, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await File.WriteAllTextAsync(
            IndexPath,
            "{\"t\":\"open\",\"time\":\"2026-01-01T11:00:00Z\",\"check\":\"so-crash\",\"checkSha256\":\"00\",\"run\":\"r-killed\"}\n",
            TestContext.Current.CancellationToken);
        string plan = Plan("crash-plan", "\"SO301000\"", OpenSo + "," + ReadOpen);

        (_, string[] other) = Run(Check("so-other", plan, Verify(FieldRoute)));
        (int code, string[] next) = Run(Check("so-crash", plan, Verify(FieldRoute)));

        Assert.DoesNotContain("crashed", other[0], StringComparison.Ordinal);
        Assert.Equal(0, code);
        Assert.Matches(@"^check so-crash: verified-pass attempts=1 next=done flags=crashed verdict \S+$", next[0]);
        using JsonDocument verdict = await VerdictAsync(next[0]);
        Assert.Contains("crashed", verdict.RootElement.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()), StringComparer.Ordinal);
    }

    // A mismatch, then the check revised with another expectation that passes: verified-pass (expect-changed after
    // verified-mismatch), exit 0; expect-changed not in flags=.
    [Fact]
    public async Task Index_APassAfterAMismatchWithAnotherExpectation_CarriesExpectChangedAsync()
    {
        const string hold = "{\"id\":\"s2\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"On Hold\"}}";
        (_, string[] mismatch) = Run(Check("so-rev", Plan("rev-plan", "\"SO301000\"", OpenSo + "," + hold), "\"limits\":{\"attempts\":2,\"backoff_s\":1}"));
        Assert.StartsWith("check so-rev: verified-mismatch ", mismatch[0], StringComparison.Ordinal);

        (int code, string[] pass) = Run(Check("so-rev", Plan("rev-plan", "\"SO301000\"", OpenSo + "," + ReadOpen), Verify(FieldRoute)));

        Assert.Equal(0, code);
        Assert.StartsWith("check so-rev: verified-pass (expect-changed after verified-mismatch) attempts=1 next=done ", pass[0], StringComparison.Ordinal);
        Assert.DoesNotMatch(@" flags=\S*expect-changed", pass[0]);
        using JsonDocument verdict = await VerdictAsync(pass[0]);
        Assert.Equal("verified-mismatch", verdict.RootElement.GetProperty("expectChangedAfter").GetString());
    }

    // ---- concurrency ----

    // Eight check runs at once on one site with different ids: eight open lines, and for each id its closing verdict
    // lines; every line valid JSON, none lost or torn. Each run writes its whole line 1 and a verdict file that reads,
    // with the exit of the run. The eight share one host, whose queue runs one command at a time and answers busy to
    // a command that waited 5 s: on a loaded machine a run may honestly end with its attempts used up on a busy or
    // slow site (unverified next=wait, exit 4). Every other end is verified-pass, exit 0.
    [Fact]
    public async Task Index_EightRunsAtOnce_LoseNoLineAsync()
    {
        const int N = 8;
        string plan = Plan("many-plan", "\"SO301000\"", OpenSo + "," + ReadOpen);
        string[] ids = [.. Enumerable.Range(0, N).Select(i => "so-many-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        List<string[]> runs = [];
        foreach (string id in ids)
        {
            string file = Path.Combine(_sandbox.Root, "check-" + id + ".json");
            await File.WriteAllTextAsync(file, Check(id, plan, Verify(FieldRoute)), TestContext.Current.CancellationToken);
            runs.Add(["check", "run", file]);
        }

        (int[] codes, string[] lines, string error) = await _sandbox.RunAllAsync(runs);
        string shown = await RunsAsync(ids, codes, lines, error);

        Assert.True(error.Length is 0, shown);
        Assert.Equal(N, lines.Count(line => line.StartsWith("check so-many-", StringComparison.Ordinal)));
        string[] index = await File.ReadAllLinesAsync(IndexPath, TestContext.Current.CancellationToken);
        List<(string Kind, string Check)> parsed = [];
        foreach (string text in index)
        {
            using JsonDocument line = JsonDocument.Parse(text);
            parsed.Add((line.RootElement.GetProperty("t").GetString()!, line.RootElement.GetProperty("check").GetString()!));
        }

        Assert.Equal(ids, parsed.Where(line => line.Kind is "open").Select(line => line.Check).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(ids, parsed.Where(line => line.Kind is "verdict").Select(line => line.Check).Order(StringComparer.Ordinal), StringComparer.Ordinal);

        for (int i = 0; i < N; i++)
        {
            string first = Assert.Single(lines, line => line.StartsWith("check " + ids[i] + ": ", StringComparison.Ordinal));
            using JsonDocument verdict = await VerdictAsync(first);
            Assert.Equal(codes[i], verdict.RootElement.GetProperty("exit").GetInt32());
            bool honest = codes[i] switch
            {
                0 => Regex.IsMatch(first, "^check " + ids[i] + @": verified-pass attempts=[1-3] next=done verdict \S+$", RegexOptions.None, TimeSpan.FromSeconds(10)),
                4 => Regex.IsMatch(first, "^check " + ids[i] + @": unverified (\S+ \S+ )?reason=\S+ attempts=[1-3] next=wait verdict \S+$", RegexOptions.None, TimeSpan.FromSeconds(10)),
                _ => false,
            };
            Assert.True(honest, shown);
        }
    }

    [GeneratedRegex(@" verdict (?<path>\S+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex VerdictTail { get; }

    private static string Verify(string routes) => "\"verify\":[" + routes + "]";

    // A plan of the site lab.
    private static string Plan(string id, string targets, string steps) =>
        "{\"contract\":\"uicheck-plan/1\",\"site\":\"lab\",\"id\":\"" + id + "\",\"targets\":[" + targets + "],\"steps\":[" + steps + "]}";

    // A check of the site lab around a plan, with more keys (JSON members, no leading comma).
    private static string Check(string id, string plan, string more) =>
        "{\"contract\":\"uicheck-check/1\",\"id\":\"" + id + "\",\"claim\":\"" + Claim + "\"," + more + ",\"plan\":" + plan + "}";

    // The verdict file line 1 names, read (owner-only).
    private async Task<JsonDocument> VerdictAsync(string line)
    {
        Match match = VerdictTail.Match(line);
        Assert.True(match.Success, line);
        string shown = match.Groups["path"].Value;
        string path = Path.IsPathRooted(shown) ? shown : Path.Combine(Checks, "results", shown);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        return JsonDocument.Parse(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    // The runs at once as a failure shows them: the exit code of each, every line they wrote, their stderr, and for
    // each run that did not end exit 0 its verdict, its reason, its next word, its second routes (whether they ran,
    // their note and the status of each read) and its whole verdict file.
    private async Task<string> RunsAsync(string[] ids, int[] codes, string[] lines, string error)
    {
        System.Text.StringBuilder text = new();
        text.Append("exit codes: ").AppendJoin(' ', codes).Append('\n');
        text.Append("lines:\n").AppendJoin('\n', lines).Append('\n');
        text.Append("stderr:\n").Append(error).Append('\n');
        for (int i = 0; i < codes.Length; i++)
        {
            string? first = lines.FirstOrDefault(line => line.StartsWith("check " + ids[i] + ": ", StringComparison.Ordinal));
            if (codes[i] is 0 || first is null || !VerdictTail.IsMatch(first))
            {
                continue;
            }

            using JsonDocument verdict = await VerdictAsync(first);
            JsonElement root = verdict.RootElement;
            text.Append(ids[i]).Append(": ").Append(root.GetProperty("verdict").GetString())
                .Append(" reason=").Append(root.GetProperty("reason").GetString())
                .Append(" next=").Append(root.GetProperty("next").GetString());
            foreach (JsonElement route in root.GetProperty("routes").EnumerateArray())
            {
                text.Append("; route ").Append(route.GetProperty("kind").GetString())
                    .Append(" ran=").Append(route.GetProperty("ran").GetBoolean() ? "true" : "false")
                    .Append(" note=").Append(route.GetProperty("note").GetString());
                foreach (JsonElement read in route.GetProperty("reads").EnumerateArray())
                {
                    text.Append(' ').Append(read.GetProperty("id").GetString()).Append('=')
                        .Append(read.GetProperty("status").GetString()).Append('/').Append(read.GetProperty("why").GetString());
                }
            }

            text.Append("\nverdict file of ").Append(ids[i]).Append(":\n").Append(root.GetRawText()).Append('\n');
        }

        return text.ToString();
    }

    // One check run of the site lab; nothing goes to stderr.
    private (int Code, string[] Lines) Run(string check)
    {
        string file = Path.Combine(_sandbox.Root, "check-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, check);
        (int code, string output, string error) = _sandbox.Run(["check", "run", file]);
        Assert.Equal(string.Empty, error);
        return (code, output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
