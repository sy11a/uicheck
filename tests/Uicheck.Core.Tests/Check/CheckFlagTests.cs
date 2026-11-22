using System.Globalization;
using System.Text;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The flags of the fact index (docs/cases/0003-feedback-loop, section 2.6, D3, slice S6): runs of checks one after the
// other on one state directory, each with a nonce of its own. A pass after a mismatch with another expectation, under
// the same id and another; a basis that changed; an earlier verdict that was no pass; an earlier pass with the same
// expectation; an open line no verdict closed; no flag refuses a check or changes its exit; line 1 within 200
// characters with many flags.
public sealed class CheckFlagTests : IDisposable
{
    private readonly TempDirectory _state = new();

    public CheckFlagTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // A mismatch, then a revised check with another expectation that passes: verified-pass (expect-changed after
    // verified-mismatch), exit 0; expect-changed is not in flags=, the verdict file carries it and expectChangedAfter;
    // the earlier verdict was no pass, so follows= names it. Under the same id and under a new one alike.
    [Theory]
    [InlineData("c1")]
    [InlineData("c2")]
    public async Task ExpectChanged_APassAfterAMismatch_CarriesTheChangeAsync(string revisedId)
    {
        using CheckRan mismatch = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code"), Green().On(Status, Other), nonce: "n1");
        Assert.Equal("verified-mismatch", mismatch.Words.Verdict);

        CheckHosts hosts = Green().On(Status, Other).On(StatusText, Other);
        using CheckRan pass = await RunAsync(_state.Path, StatusCheck(revisedId, "On Hold", "code", RouteOf("field", value: "On Hold")), hosts, nonce: "n2");

        Assert.Equal(0, pass.Exit);
        LineParts line = pass.Line;
        Assert.Equal((revisedId, "verified-pass", "expect-changed after verified-mismatch", "1", "done"), (line.Id, line.Verdict, line.After, line.Attempts, line.Next));
        Assert.StartsWith("check " + revisedId + ": verified-pass (expect-changed after verified-mismatch) ", pass.First, StringComparison.Ordinal);
        Assert.DoesNotContain("expect-changed", line.FlagList, StringComparer.Ordinal);
        Assert.Contains("follows=verified-mismatch@" + mismatch.VerdictName, line.FlagList, StringComparer.Ordinal);
        Assert.Equal(("verified-pass", null, "done"), pass.Words);
        Assert.Equal("verified-mismatch", pass.Root.GetProperty("expectChangedAfter").GetString());
        Assert.Contains("expect-changed", pass.Flags, StringComparer.Ordinal);
        Assert.Contains("follows=verified-mismatch@" + mismatch.VerdictName, pass.Flags, StringComparer.Ordinal);
    }

    // Basis code, then guess, on the same fact and expectation: basis-changed, and nothing else (the earlier verdict was
    // a pass with the same expectation).
    [Fact]
    public async Task BasisChanged_CodeThenGuess_IsFlaggedAsync()
    {
        using CheckRan first = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code", RouteOf("field")), Green(), nonce: "n1");
        Assert.Equal("verified-pass", first.Words.Verdict);

        using CheckRan second = await RunAsync(_state.Path, StatusCheck("c1", "Open", "guess", RouteOf("field")), Green(), nonce: "n2");

        Assert.Equal(0, second.Exit);
        Assert.Equal(["basis-changed"], second.Flags);
        Assert.Equal(["basis-changed"], second.Line.FlagList);
        Assert.Null(second.Line.After);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, second.Root.GetProperty("expectChangedAfter").ValueKind);
    }

    // An earlier verdict that was not verified-pass: follows=<verdict>@<file name>; the run and its exit are those of a
    // first run (D3: a flag never refuses and never changes the exit).
    [Fact]
    public async Task Follows_AnEarlierVerdictThatWasNoPass_IsNamedWithItsFileAsync()
    {
        using CheckRan first = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code"), Green(), nonce: "n1");
        Assert.Equal(("unverified", "single-route"), (first.Words.Verdict, first.Words.Reason));
        Assert.Empty(first.Flags);

        CheckHosts hosts = Green();
        using CheckRan second = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code"), hosts, nonce: "n2");

        Assert.Equal(["follows=unverified@" + first.VerdictName], second.Flags);
        Assert.Equal(["follows=unverified@" + first.VerdictName], second.Line.FlagList);
        Assert.Equal((first.Exit, first.Words), (second.Exit, second.Words));
        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
    }

    // An earlier verified-pass with the same expectation: no flag at all.
    [Fact]
    public async Task NoFlag_AfterAPassWithTheSameExpectationAsync()
    {
        using CheckRan first = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code", RouteOf("field")), Green(), nonce: "n1");
        Assert.Equal("verified-pass", first.Words.Verdict);

        using CheckRan second = await RunAsync(_state.Path, StatusCheck("c9", "Open", "code", RouteOf("net")), Green(), nonce: "n2");

        Assert.Empty(second.Flags);
        Assert.DoesNotContain(" flags=", second.First, StringComparison.Ordinal);
        Assert.Equal(0, second.Exit);
    }

    // D3 over every verdict kind a flagged run can reach: the exit of a run with flags is that of the same run without.
    [Theory]
    [InlineData("pass", 0)]
    [InlineData("mismatch", 1)]
    [InlineData("differ", 1)]
    [InlineData("miss", 1)]
    public async Task NoRefusal_AFlagNeverChangesTheExitAsync(string scenario, int exit)
    {
        // An earlier run of another expectation that was no pass: follows= and expect-changed on the run below.
        using CheckRan earlier = await RunAsync(_state.Path, StatusCheck("c0", "Shipped", "code"), Green(), nonce: "n1");
        CheckHosts hosts = Green();
        _ = scenario switch
        {
            "mismatch" => hosts.On(Status, Other).On(StatusText, Other),
            "differ" => hosts.On(StatusText, Other),
            "miss" => hosts.On(StatusText, "not found: Order.StatusText", 1),
            _ => hosts,
        };

        using CheckRan flagged = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code", RouteOf("field")), hosts, nonce: "n2");

        Assert.Contains("expect-changed", flagged.Flags, StringComparer.Ordinal);
        Assert.Equal(exit, flagged.Exit);
        Assert.Equal(exit, flagged.Root.GetProperty("exit").GetInt32());
        Assert.Contains("check-c1-1", hosts.Asked, StringComparer.Ordinal);
    }

    // An open line no verdict closed (a run that was killed): the next run of that id carries crashed on stdout and in
    // the verdict file; a run of another id does not; the run after that no longer does.
    [Fact]
    public async Task Crashed_AnOpenLineWithoutItsVerdict_IsShownToTheNextRunOfThatIdAsync()
    {
        string checks = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(
            Path.Combine(checks, IndexName),
            "{\"t\":\"open\",\"time\":\"2026-01-01T11:00:00Z\",\"check\":\"c1\",\"checkSha256\":\"00\",\"run\":\"r-killed\"}\n",
            TestContext.Current.CancellationToken);

        using CheckRan other = await RunAsync(_state.Path, StatusCheck("c2", "Open", "code", RouteOf("field")), Green(), nonce: "n1");
        using CheckRan next = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code", RouteOf("field")), Green(), nonce: "n2");
        using CheckRan later = await RunAsync(_state.Path, StatusCheck("c1", "Open", "code", RouteOf("field")), Green(), nonce: "n3");

        Assert.DoesNotContain("crashed", other.Flags, StringComparer.Ordinal);
        Assert.DoesNotContain("crashed", other.Line.FlagList, StringComparer.Ordinal);
        Assert.Contains("crashed", next.Flags, StringComparer.Ordinal);
        Assert.Contains("crashed", next.Line.FlagList, StringComparer.Ordinal);
        Assert.Equal(0, next.Exit);
        Assert.DoesNotContain("crashed", later.Flags, StringComparer.Ordinal);
    }

    // Line 1 never over 200 characters with many flags: the path becomes the file name first, then the flags are cut
    // last-first behind a +n marker; the verdict word is never cut; the verdict file keeps every flag.
    [Fact]
    public async Task LineOne_ManyFlags_ThePathShortensFirstThenTheFlagsAreCutLastFirstAsync()
    {
        const string Id = "c-many-flags-check";
        const int Facts = 8;
        StringBuilder index = new();
        _ = index.Append("{\"t\":\"open\",\"time\":\"2026-01-01T11:00:00Z\",\"check\":\"" + Id + "\",\"checkSha256\":\"00\",\"run\":\"r-killed\"}\n");
        List<string> steps = [Open];
        CheckHosts hosts = Green();
        for (int i = 1; i <= Facts; i++)
        {
            string n = i.ToString(CultureInfo.InvariantCulture);
            steps.Add(Get("s" + (i + 1).ToString(CultureInfo.InvariantCulture), "Order.F" + n, "1"));
            _ = hosts.On("get Order.F" + n, "p\"1\"");
            _ = index.Append("{\"t\":\"verdict\",\"time\":\"2026-01-01T11:00:01Z\",\"check\":\"old\",\"checkSha256\":\"00\",\"run\":\"r-old\",")
                .Append("\"step\":\"s2\",\"screen\":\"SO301000\",\"cmd\":\"get\",\"addr\":\"Order.F" + n + "\",\"expect\":{\"value\":\"1\"},")
                .Append("\"basis\":null,\"status\":\"fail\",\"verdict\":\"unverified\",\"file\":\"old-" + n + ".json\"}\n");
        }

        string checks = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(Path.Combine(checks, IndexName), index.ToString(), TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits(), PlanOf(string.Join(',', steps)), id: "\"" + Id + "\""), hosts);

        string[] all = ran.Flags;
        Assert.Equal(1 + Facts, all.Length);
        Assert.Equal("crashed", all[0]);
        Assert.InRange(ran.First.Length, 1, 200);
        Assert.StartsWith("check " + Id + ": unverified ", ran.First, StringComparison.Ordinal);
        LineParts line = ran.Line;
        Assert.Equal(("unverified", "single-route", "human"), (line.Verdict, line.Reason, line.Next));

        // The path is the file name alone: shortened before any flag would have had to go.
        Assert.Equal(ran.VerdictName, line.Path);
        Assert.True(("check " + Id + ": unverified reason=single-route attempts=1 next=human verdict " + ran.VerdictPath).Length + " flags=crashed".Length > 200, ran.VerdictPath);

        // The flags shown are the first of the verdict file's, then +n for the ones cut.
        string[] shown = line.FlagList;
        Assert.True(shown.Length >= 2, ran.First);
        int kept = shown.Length - 1;
        Assert.Equal(all.Take(kept), shown.Take(kept), StringComparer.Ordinal);
        Assert.Equal("+" + (all.Length - kept).ToString(CultureInfo.InvariantCulture), shown[^1]);
        Assert.True(kept >= 1, ran.First);
    }

    // A check of the status: s2 reads Order.Status wanting the value, resting on p1 of the basis; routes optional.
    private static string StatusCheck(string id, string value, string basis, string? route = null)
    {
        string premises = "\"premises\":[" + Premise("p1", basis: basis, src: basis is "guess" ? string.Empty : "SOOrderEntry.cs:412") + "],";
        string verify = route is null ? string.Empty : Verify(route) + ",";
        string plan = PlanOf(Open + "," + Get("s2", "Order.Status", value, ",\"premise\":\"p1\""));
        return Doc(premises + verify + Limits(), plan, id: "\"" + id + "\"");
    }
}
