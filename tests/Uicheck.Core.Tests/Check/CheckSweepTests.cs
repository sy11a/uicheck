using System.Collections.Concurrent;
using System.Text.Json;
using Uicheck.Core.Tests.Output;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The sweep before attempt 1 (review 2, finding 10): an earlier run killed in attempt 2, or whose last end failed, left
// check-<id>-2 or check-<id>-1-v with its signed-in context; the next run ends every such session before its first
// attempt, also when it then passes in attempt 1 and never names them again. A session that would not end is named in
// the verdict file's leftovers and changes nothing else.
public sealed class CheckSweepTests : IDisposable
{
    private const string Busy = "busy: the host runs another command";

    private readonly TempDirectory _state = new();

    public CheckSweepTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    // A run that passes in attempt 1 still ends check-c1-2, check-c1-1-v and the rest, each with one end and nothing else,
    // before attempt 1 sends anything; the verdict file's leftovers is empty.
    [Fact]
    public async Task Sweep_ARunThatPassesInAttemptOne_EndsTheLeftoversOfEveryAttemptFirstAsync()
    {
        CheckHosts hosts = Green();
        ConcurrentQueue<string> order = new();
        foreach (string session in (string[])[.. CheckHosts.Sweep(), "check-c1-1"])
        {
            hosts[session].During = request =>
            {
                order.Enqueue(session + " " + request);
                return Task.CompletedTask;
            };
        }

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits()), hosts);

        Assert.Equal(("unverified", "single-route"), (ran.Words.Verdict, ran.Words.Reason));
        Assert.All(CheckHosts.Sweep(), session => Assert.Equal(["end"], hosts[session].Calls));
        Assert.Equal([.. CheckHosts.Sweep().Select(session => session + " end"), "check-c1-1 end"], order.Take(6), StringComparer.Ordinal);
        Assert.Equal(JsonValueKind.Array, ran.Root.GetProperty("leftovers").ValueKind);
        Assert.Empty(ran.Root.GetProperty("leftovers").EnumerateArray());
    }

    // A leftover that stays busy, or whose end fails: it is named in leftovers in the order of the sweep; the verdict,
    // the exit and line 1 are those of a run with none, and attempt 1 runs as before.
    [Fact]
    public async Task Sweep_ASessionThatDoesNotEnd_IsNamedInLeftoversAndChangesNothingElseAsync()
    {
        CheckHosts hosts = Green();
        _ = hosts["check-c1-3-v"].On("end", "failed: the host broke", 1);
        _ = hosts["check-c1-2"].On("end", Busy, 4);
        using TempDirectory other = new();
        _ = Directory.CreateDirectory(other.Path);

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits()), hosts);
        using CheckRan plain = await RunAsync(other.Path, Doc(Limits()), Green());

        Assert.Equal(["check-c1-2", "check-c1-3-v"], ran.Root.GetProperty("leftovers").EnumerateArray().Select(session => session.GetString()), StringComparer.Ordinal);
        Assert.Equal((plain.Exit, plain.Words), (ran.Exit, ran.Words));
        Assert.Equal(plain.First.Replace(other.Path, _state.Path, StringComparison.Ordinal), ran.First);
        Assert.Contains("open SO301000", hosts["check-c1-1"].Calls, StringComparer.Ordinal);
        Assert.True(hosts["check-c1-2"].Calls.Count > 1, string.Join(" | ", hosts["check-c1-2"].Calls));
        Assert.All(hosts["check-c1-2"].Calls, call => Assert.Equal("end", call));
    }

    // A check of one attempt: the sweep still ends the sessions of attempts 2 and 3 an earlier run of three may have left.
    [Fact]
    public async Task Sweep_ACheckOfOneAttempt_StillEndsTheSessionsOfAttemptsTwoAndThreeAsync()
    {
        CheckHosts hosts = Green();

        using CheckRan ran = await RunAsync(_state.Path, Doc(Limits(attempts: 1)), hosts);

        Assert.Equal([.. CheckHosts.Sweep(), "check-c1-1"], hosts.Asked);
        Assert.All(CheckHosts.Sweep(), session => Assert.Equal(["end"], hosts[session].Calls));
    }
}
