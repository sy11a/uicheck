using System.Text;
using System.Text.Json;
using Uicheck.Core.Check;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;
using static Uicheck.Core.Tests.Check.CheckKit;
using static Uicheck.Core.Tests.Check.CheckRunKit;

namespace Uicheck.Core.Tests.Check;

// The fact index after review 2 (docs/cases/0003-feedback-loop, section 2.6): a roll cut short leaves facts.1.jsonl
// alone and the next run still finds the latest verdicts and the unclosed open lines (finding 3); stale temp files of a
// roll go; a verdict word or a file name that is not the contract's is skipped and counted, never shown (finding 6); a
// close that could not be written says so on stdout, and a close that waited for the lock is no crash (finding 7); an
// index over twice its cap is moved aside unread (finding 8).
public sealed class CheckIndexTests : IDisposable
{
    private readonly TempDirectory _state = new();

    public CheckIndexTests() => _ = Directory.CreateDirectory(_state.Path);

    public void Dispose() => _state.Dispose();

    private string Checks => Path.Combine(_state.Path, "checks");

    // ---- finding 3: the roll cut short ----

    // facts.jsonl missing, facts.1.jsonl there (a crash between the two renames of an earlier binary): the run still
    // carries follows= of the latest verdict and crashed of the open line no verdict closed; after it both files are
    // there, facts.1.jsonl as it was, and facts.jsonl holds the kept lines and the run's own.
    [Fact]
    public async Task Restore_TheIndexMissingWithItsRolledFileThere_StillFindsTheVerdictsAndTheCrashAsync()
    {
        _ = MakeChecks(_state.Path);
        string verdict = FactLine("verified-mismatch", "old-1.json");
        string crashed = OpenLine("c1", "r-killed");
        string rolled = OpenLine("old", "r-old") + "\n" + verdict + "\n" + crashed + "\n";
        await File.WriteAllTextAsync(Path.Combine(Checks, RolledName), rolled, TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal(["crashed", "follows=verified-mismatch@old-1.json"], ran.Flags);
        Assert.Equal(["crashed", "follows=verified-mismatch@old-1.json"], ran.Line.FlagList);
        Assert.Equal(JsonValueKind.Null, ran.Root.GetProperty("indexError").ValueKind);
        Assert.Equal(rolled, await File.ReadAllTextAsync(Path.Combine(Checks, RolledName), TestContext.Current.CancellationToken));
        string[] index = await File.ReadAllLinesAsync(Path.Combine(Checks, IndexName), TestContext.Current.CancellationToken);
        Assert.Equal([verdict, crashed], index[..2]);
        Assert.Equal(["open", "verdict"], index[2..].Select(line => Kind(line)), StringComparer.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Checks, ".*.tmp"));
    }

    // The next run after the restore reads facts.jsonl again: the crash it reported is closed now, follows= stays.
    [Fact]
    public async Task Restore_TheRunAfterTheRestore_ReadsTheIndexAgainAsync()
    {
        _ = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(
            Path.Combine(Checks, RolledName), FactLine("verified-mismatch", "old-1.json") + "\n" + OpenLine("c1", "r-killed") + "\n", TestContext.Current.CancellationToken);
        using CheckRan first = await RunAsync(_state.Path, StatusCheck(), Green(), nonce: "n1");

        using CheckRan next = await RunAsync(_state.Path, StatusCheck(), Green(), nonce: "n2");

        Assert.Contains("crashed", first.Flags, StringComparer.Ordinal);
        Assert.Equal(["follows=unverified@" + first.VerdictName], next.Flags);
    }

    // Temp files a crashed roll left (of the index and of its rolled copy) are removed under the lock by the next run.
    [Fact]
    public async Task Sweep_StaleTempFilesOfARoll_AreRemovedAsync()
    {
        _ = MakeChecks(_state.Path);
        string[] stale = [Path.Combine(Checks, ".facts.jsonl.0123456789ab.tmp"), Path.Combine(Checks, ".facts.1.jsonl.ba9876543210.tmp")];
        foreach (string path in stale)
        {
            await File.WriteAllTextAsync(path, OpenLine("c1", "r-temp") + "\n", TestContext.Current.CancellationToken);
        }

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.All(stale, path => Assert.False(File.Exists(path), path));
        Assert.Empty(ran.Flags);
    }

    // A roll at a small cap: facts.jsonl and facts.1.jsonl are both there after it, and no temp file is left.
    [Fact]
    public async Task Roll_BothFilesAreThereAfterItAndNoTempFileIsLeftAsync()
    {
        _ = MakeChecks(_state.Path);
        string text = FactLine("verified-mismatch", "old-1.json") + "\n" + FactLine("unverified", "old-2.json") + "\n";
        await File.WriteAllTextAsync(Path.Combine(Checks, IndexName), text, TestContext.Current.CancellationToken);
        FactIndex index = new(_state.Path, new StepClock(), text.Length + 50);

        FactIndex.Lookup lookup = await index.OpenAsync(Compiled(StatusCheck(), "n1"), TestContext.Current.CancellationToken);

        Assert.Null(lookup.Error);
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(Checks, RolledName), TestContext.Current.CancellationToken));
        string[] kept = await File.ReadAllLinesAsync(Path.Combine(Checks, IndexName), TestContext.Current.CancellationToken);
        Assert.Equal([FactLine("unverified", "old-2.json"), "open"], [kept[0], Kind(kept[1])]);
        Assert.Empty(Directory.EnumerateFiles(Checks, ".*.tmp"));
    }

    // ---- finding 6: index text that would reach line 1 ----

    // A verdict line whose verdict holds a line feed or is no word of the contract, or whose file is no verdict file name:
    // skipped and counted, no flag, and nothing of it on stdout.
    [Theory]
    [InlineData("unverified\\nzzforged", "old-1.json")]
    [InlineData("zzforged", "old-1.json")]
    [InlineData("unverified", "zz forged.json")]
    [InlineData("unverified", "../zzforged.json")]
    [InlineData("unverified", "zzforged.json\\nnext=done")]
    [InlineData("unverified", "ZZforged.json")]
    public async Task Corrupt_AVerdictOrAFileOutsideTheContract_IsSkippedAndNeverShownAsync(string verdict, string file)
    {
        _ = MakeChecks(_state.Path);
        await File.WriteAllTextAsync(Path.Combine(Checks, IndexName), FactLine(verdict, file) + "\n", TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Empty(ran.Flags);
        Assert.Null(ran.Line.Flags);
        Assert.Equal((1, 1), (ran.Root.GetProperty("indexLines").GetInt32(), ran.Root.GetProperty("indexSkipped").GetInt32()));
        Assert.DoesNotContain(ran.Lines, line => line.Contains("zzforged", StringComparison.OrdinalIgnoreCase) || line.Contains("zz forged", StringComparison.Ordinal));
        Assert.Equal(("unverified", "single-route"), (ran.Words.Verdict, ran.Words.Reason));
    }

    // ---- finding 7: the close ----

    // The lock of the index taken after the open and held through the whole wait of the close: the run keeps its
    // verdict and exit, and its last stdout line says index not closed: busy; the next run then says crashed, as warned.
    [Fact]
    public async Task Close_TheLockHeldThroughTheWholeWait_IsIndexNotClosedBusyAsync()
    {
        CheckHosts hosts = Green();
        FileStream? held = null;
        hosts["check-c1-1"].During = request =>
        {
            held ??= request is "open SO301000" ? Lock() : null;
            return Task.CompletedTask;
        };

        CheckOutcome outcome;
        try
        {
            outcome = await RunOnAsync(hosts, new PollClock(), "n1");
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync();
            }
        }

        Assert.NotNull(held);
        Assert.Equal(1, outcome.Exit);
        Assert.StartsWith("check c1: unverified reason=single-route ", outcome.Lines[0], StringComparison.Ordinal);
        Assert.Equal("index not closed: busy", outcome.Lines[^1]);
        _ = Assert.Single(outcome.Lines, line => line.StartsWith("index not closed", StringComparison.Ordinal));

        using CheckRan next = await RunAsync(_state.Path, StatusCheck(), Green(), nonce: "n2");
        Assert.Contains("crashed", next.Flags, StringComparer.Ordinal);
    }

    // The lock held for 10 s of the clock after the open (N runs at once on one site): the close waits it out, says
    // nothing on stdout, and the next run of the id is no crash.
    [Fact]
    public async Task Close_ALockHeldForTenSeconds_IsWaitedOutAndNoCrashAsync()
    {
        CheckHosts hosts = Green();
        PollClock clock = new();
        FileStream? held = null;
        hosts["check-c1-1"].During = request =>
        {
            if (held is null && request is "open SO301000")
            {
                held = Lock();
                clock.ReleaseAfter(TimeSpan.FromSeconds(10), held);
            }

            return Task.CompletedTask;
        };

        CheckOutcome outcome;
        try
        {
            outcome = await RunOnAsync(hosts, clock, "n1");
        }
        finally
        {
            if (held is not null)
            {
                await held.DisposeAsync();
            }
        }

        Assert.True(clock.Released, "the lock was never let go");
        Assert.DoesNotContain(outcome.Lines, line => line.StartsWith("index not closed", StringComparison.Ordinal));
        using CheckRan next = await RunAsync(_state.Path, StatusCheck(), Green(), nonce: "n2");
        Assert.DoesNotContain("crashed", next.Flags, StringComparer.Ordinal);
    }

    // ---- finding 8: an index far over its cap ----

    // An index over twice its cap is moved aside as facts.1.jsonl unread (its bytes as they were) and the index starts
    // with the run's own open line; the lookup says rolled-unread.
    [Fact]
    public async Task Huge_AnIndexOverTwiceItsCap_IsMovedAsideUnreadAsync()
    {
        _ = MakeChecks(_state.Path);
        const long Cap = 1000;
        string huge = string.Concat(Enumerable.Repeat(FactLine("unverified", "old-1.json") + "\n", (int)(2 * Cap / 200) + 2));
        Assert.True(huge.Length > 2 * Cap);
        await File.WriteAllTextAsync(Path.Combine(Checks, IndexName), huge, TestContext.Current.CancellationToken);
        FactIndex index = new(_state.Path, new StepClock(), Cap);

        FactIndex.Lookup lookup = await index.OpenAsync(Compiled(StatusCheck(), "n1"), TestContext.Current.CancellationToken);

        Assert.Equal("rolled-unread", lookup.Error);
        Assert.Empty(lookup.Flags);
        Assert.Equal(huge, await File.ReadAllTextAsync(Path.Combine(Checks, RolledName), TestContext.Current.CancellationToken));
        Assert.Equal(["open"], (await File.ReadAllLinesAsync(Path.Combine(Checks, IndexName), TestContext.Current.CancellationToken)).Select(line => Kind(line)), StringComparer.Ordinal);
    }

    // Through a run at the product's cap (4 MB): an 8 MB + 1 index is moved aside, the verdict file says indexError
    // rolled-unread, and the run gives its verdict as without an index.
    [Fact]
    public async Task Huge_ThroughARun_IsIndexErrorRolledUnreadAsync()
    {
        string checks = MakeChecks(_state.Path);
        string path = Path.Combine(checks, IndexName);
        await using (FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write))
        {
            byte[] line = Encoding.UTF8.GetBytes(FactLine("unverified", "old-1.json") + "\n");
            while (stream.Length <= 2 * FactIndex.MaxBytes)
            {
                await stream.WriteAsync(line, TestContext.Current.CancellationToken);
            }
        }

        long length = new FileInfo(path).Length;

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal("rolled-unread", ran.Root.GetProperty("indexError").GetString());
        Assert.Empty(ran.Flags);
        Assert.Equal(("unverified", "single-route"), (ran.Words.Verdict, ran.Words.Reason));
        Assert.Equal(length, new FileInfo(Path.Combine(checks, RolledName)).Length);
        Assert.Equal(["open", "verdict"], (await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken)).Select(line => Kind(line)), StringComparer.Ordinal);
    }

    // ---- review 3, index residual: what stands at the index path ----

    // A 0-byte facts.jsonl (a roll that kept no line, then a crash) is removed under the lock and reads as absent: no
    // indexError, the run goes on as without an index, and facts.jsonl then holds the run's own open and verdict lines.
    [Fact]
    public async Task Empty_AZeroByteIndex_IsRemovedAndTheRunGoesOnAsync()
    {
        string checks = MakeChecks(_state.Path);
        await File.WriteAllBytesAsync(Path.Combine(checks, IndexName), [], TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal(JsonValueKind.Null, ran.Root.GetProperty("indexError").ValueKind);
        Assert.Equal((1, "unverified", "single-route"), (ran.Exit, ran.Words.Verdict, ran.Words.Reason));
        Assert.Empty(ran.Flags);
        Assert.Equal(["open", "verdict"], (await File.ReadAllLinesAsync(Path.Combine(checks, IndexName), TestContext.Current.CancellationToken)).Select(line => Kind(line)), StringComparer.Ordinal);
        Assert.False(File.Exists(Path.Combine(checks, RolledName)));
    }

    // A 0-byte facts.jsonl beside a facts.1.jsonl: removed, and the index is read from facts.1.jsonl as when facts.jsonl
    // is missing (follows= of its verdict and crashed of its open line no verdict closed), facts.1.jsonl as it was.
    [Fact]
    public async Task Empty_AZeroByteIndexBesideItsRolledFile_FallsBackToItAsync()
    {
        string checks = MakeChecks(_state.Path);
        string verdict = FactLine("verified-mismatch", "old-1.json");
        string crashed = OpenLine("c1", "r-killed");
        string rolled = verdict + "\n" + crashed + "\n";
        await File.WriteAllBytesAsync(Path.Combine(checks, IndexName), [], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(checks, RolledName), rolled, TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal(JsonValueKind.Null, ran.Root.GetProperty("indexError").ValueKind);
        Assert.Equal(["crashed", "follows=verified-mismatch@old-1.json"], ran.Flags);
        Assert.Equal(rolled, await File.ReadAllTextAsync(Path.Combine(checks, RolledName), TestContext.Current.CancellationToken));
        string[] index = await File.ReadAllLinesAsync(Path.Combine(checks, IndexName), TestContext.Current.CancellationToken);
        Assert.Equal([verdict, crashed], index[..2]);
        Assert.Equal(["open", "verdict"], index[2..].Select(line => Kind(line)), StringComparer.Ordinal);
    }

    // A 0-byte facts.1.jsonl and no facts.jsonl: read as absent (removed), no indexError, no flag.
    [Fact]
    public async Task Empty_AZeroByteRolledFileAndNoIndex_ReadsAsAbsentAsync()
    {
        string checks = MakeChecks(_state.Path);
        await File.WriteAllBytesAsync(Path.Combine(checks, RolledName), [], TestContext.Current.CancellationToken);

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal(JsonValueKind.Null, ran.Root.GetProperty("indexError").ValueKind);
        Assert.Equal((1, "unverified", "single-route"), (ran.Exit, ran.Words.Verdict, ran.Words.Reason));
        Assert.Empty(ran.Flags);
        Assert.False(File.Exists(Path.Combine(checks, RolledName)));
        Assert.Equal(["open", "verdict"], (await File.ReadAllLinesAsync(Path.Combine(checks, IndexName), TestContext.Current.CancellationToken)).Select(line => Kind(line)), StringComparer.Ordinal);
    }

    // A link (to a regular file holding a verdict line of the fact) or a directory at facts.jsonl, or a directory at
    // facts.1.jsonl with no facts.jsonl: indexError failed, the entry untouched (the link's target never read: no
    // follows=), and the verdict and exit as without an index.
    [Theory]
    [InlineData("index-link")]
    [InlineData("index-directory")]
    [InlineData("rolled-directory")]
    public async Task Entry_ALinkOrADirectoryAtTheIndexPath_IsFailedAndUntouchedAsync(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && kind is "index-link", "a link needs a privilege on Windows");
        string checks = MakeChecks(_state.Path);
        string target = Path.Combine(_state.Path, "elsewhere.jsonl");
        string line = FactLine("verified-mismatch", "old-1.json") + "\n";
        await File.WriteAllTextAsync(target, line, TestContext.Current.CancellationToken);
        string entry = Path.Combine(checks, kind is "rolled-directory" ? RolledName : IndexName);
        if (kind is "index-link")
        {
            _ = File.CreateSymbolicLink(entry, target);
        }
        else
        {
            _ = Directory.CreateDirectory(entry);
            await File.WriteAllTextAsync(Path.Combine(entry, "inside"), line, TestContext.Current.CancellationToken);
        }

        using CheckRan ran = await RunAsync(_state.Path, StatusCheck(), Green());

        Assert.Equal("failed", ran.Root.GetProperty("indexError").GetString());
        Assert.Equal((1, "unverified", "single-route"), (ran.Exit, ran.Words.Verdict, ran.Words.Reason));
        Assert.Empty(ran.Flags);
        Assert.Equal(line, await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        if (kind is "index-link")
        {
            Assert.Equal(target, new FileInfo(entry).LinkTarget);
        }
        else
        {
            Assert.Equal(["inside"], Directory.EnumerateFileSystemEntries(entry).Select(name => Path.GetFileName(name)), StringComparer.Ordinal);
        }
    }

    // The status check of these rows: s2 reads Order.Status wanting Open (the fact of FactLine), no route.
    private static string StatusCheck() => Doc(Limits());

    // A verdict line on the fact of s2 (SO301000, get, Order.Status), written by hand; verdict and file go in as JSON
    // string bodies (an escape stays an escape).
    private static string FactLine(string verdict, string file)
    {
        return "{\"t\":\"verdict\",\"time\":\"2025-12-01T00:00:00Z\",\"check\":\"old\",\"checkSha256\":\"00\",\"run\":\"r-old\","
            + "\"step\":\"s2\",\"screen\":\"SO301000\",\"cmd\":\"get\",\"addr\":\"Order.Status\",\"expect\":{\"value\":\"Open\"},\"basis\":null,"
            + "\"status\":\"fail\",\"verdict\":\"" + verdict + "\",\"file\":\"" + file + "\"}";
    }

    private static string OpenLine(string check, string run) =>
        "{\"t\":\"open\",\"time\":\"2025-12-01T00:00:00Z\",\"check\":\"" + check + "\",\"checkSha256\":\"00\",\"run\":\"" + run + "\"}";

    private static string Kind(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        return document.RootElement.GetProperty("t").GetString()!;
    }

    // The lock of the index taken as another run takes it.
    private FileStream Lock() => new(Path.Combine(Checks, FactIndex.LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    // One run of the status check on the hosts, on a clock of the test's own.
    private async Task<CheckOutcome> RunOnAsync(CheckHosts hosts, TimeProvider clock, string nonce)
    {
        CheckOutcome outcome = await CheckController.RunAsync(
            Compiled(StatusCheck(), nonce), _state.Path, session => hosts.For(session), clock, hosts.Delays, () => 0, asks: null, TestContext.Current.CancellationToken);
        Assert.True(outcome.VerdictPath is not null, string.Join('\n', outcome.Lines));
        return outcome;
    }

    // A clock that moves only when a wait moves it, as StepClock: a timer of up to a minute fires at once and moves the
    // clock by its wait; a longer one never fires. Armed, it lets a held lock go once the clock moved a span past the
    // arming: the release comes from the waits of the run itself, never from the time of the machine.
    private sealed class PollClock : TimeProvider
    {
        private readonly Lock _gate = new();
        private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        private DateTimeOffset? _releaseAt;
        private FileStream? _held;

        public bool Released { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        public override long GetTimestamp() => GetUtcNow().UtcTicks;

        public void ReleaseAfter(TimeSpan span, FileStream held)
        {
            lock (_gate)
            {
                _releaseAt = _now + span;
                _held = held;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan && dueTime <= TimeSpan.FromMinutes(1))
            {
                FileStream? release = null;
                lock (_gate)
                {
                    _now += dueTime;
                    if (_releaseAt is { } at && _now >= at && _held is not null)
                    {
                        release = _held;
                        _held = null;
                        Released = true;
                    }
                }

                release?.Dispose();
                _ = ThreadPool.UnsafeQueueUserWorkItem(_ => callback(state), state: null);
            }

            return new NoTimer();
        }

        private sealed class NoTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
