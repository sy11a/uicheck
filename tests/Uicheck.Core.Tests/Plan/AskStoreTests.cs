using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Plan;

// The ask queue of a site (execution contract, section 5.1): <state>/asks/q-<n>.json, 0600 under a 0700 directory,
// contract uicheck-ask/1; the key (briefKey or "", screen, cmd, addr); lookups before filing; answers, declines and
// cancels of open asks only; the caps; bad files ignored and listed as bad; the lock and its 5 s wait; numbers never reused (max(mark + 1, max(n) + 1), the mark in asks/next).
// The modes are Unix permissions: on Windows they are neither set up nor checked, the rest of each test runs.
public sealed class AskStoreTests : IDisposable
{
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerOnlyDirectory = OwnerOnlyFile | UnixFileMode.UserExecute;
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    // The whole wait of the queue for a filing.
    private static readonly TimeSpan _queueWait = TimeSpan.FromSeconds(5);

    private readonly TempDirectory _temp = new();
    private readonly AutoClock _clock = new();

    public AskStoreTests() => _ = Directory.CreateDirectory(_temp.Path);

    public void Dispose() => _temp.Dispose();

    private string Asks => Path.Combine(_temp.Path, "asks");

    private string MarkPath => Path.Combine(Asks, "next");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task File_FirstAsk_IsQ1InAsksQ1JsonAsync()
    {
        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 1, "q1"), (outcome.Kind, outcome.Number, outcome.Id));
        Assert.True(File.Exists(Path.Combine(Asks, "q-1.json")));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task File_FirstAsk_IsForTheUserAloneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");

        _ = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(Path.Combine(Asks, "q-1.json")));
        Assert.Equal(OwnerOnlyDirectory, File.GetUnixFileMode(Asks));
    }

    [Fact]
    public async Task File_FirstAsk_HoldsTheFieldsOfTheContractAndNothingElseAsync()
    {
        _ = await Store().FileAsync(Request(briefKey: "bk-1"), _queueWait, Token);

        using JsonDocument document = JsonDocument.Parse(AskBytes(1));
        JsonElement root = document.RootElement;
        Assert.Equal(
            ["contract", "id", "state", "plan", "planSha256", "run", "step", "cmd", "addr", "screen", "briefKey", "why", "created"],
            root.EnumerateObject().Select(property => property.Name),
            StringComparer.Ordinal);
        Assert.Equal(
            ["uicheck-ask/1", "q1", "open", "so-x", Sha, "r-1", "s4", "get", "CurrentDocument.ShipVia", "SO301000", "bk-1", "miss", "2026-01-01T12:00:00Z"],
            root.EnumerateObject().Select(property => property.Value.GetString()),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task File_SameKeyAgain_IsTheSameAskAndNoNewFileAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.AlreadyAsked, 1), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-1.json"], AskFiles());
    }

    // The key is (briefKey or "", screen, cmd, addr): the plan, the run, the step and the why are not part of it.
    [Fact]
    public async Task File_SameKeyFromAnotherRunStepAndWhy_IsTheSameAskAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);

        AskOutcome outcome = await Store().FileAsync(Request() with { Plan = "so-y", Run = "r-2", Step = "s9", Why = "hidden", PlanSha256 = Sha.Replace('0', 'f') }, _queueWait, Token);

        Assert.Equal((AskOutcomeKind.AlreadyAsked, 1), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-1.json"], AskFiles());
    }

    [Fact]
    public async Task File_NoBriefKeyAndAnEmptyOne_AreTheSameKeyAsync()
    {
        _ = await Store().FileAsync(Request(briefKey: null), _queueWait, Token);

        AskOutcome outcome = await Store().FileAsync(Request(briefKey: string.Empty), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.AlreadyAsked, 1), (outcome.Kind, outcome.Number));
    }

    [Theory]
    [InlineData("briefKey")]
    [InlineData("screen")]
    [InlineData("cmd")]
    [InlineData("addr")]
    public async Task File_KeyThatDiffersInOnePart_IsANewAskAsync(string part)
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        AskRequest other = part switch
        {
            "briefKey" => Request(briefKey: "bk-2"),
            "screen" => Request() with { Screen = "SO302000" },
            "cmd" => Request() with { Command = "find" },
            _ => Request() with { Addr = "CurrentDocument.ShipTerms" },
        };

        AskOutcome outcome = await Store().FileAsync(other, _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 2), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-1.json", "q-2.json"], AskFiles());
    }

    [Fact]
    public async Task File_AfterAnAccept_IsAnsweredWithTheAddrAndNoNewFileAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        Answer answer = await Store().DecideAsync(1, "Document.ShipVia", cancel: false, Token);

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(("q1 accepted", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((AskOutcomeKind.Answered, 1, "Document.ShipVia"), (outcome.Kind, outcome.Number, outcome.Addr));
        Assert.Equal(["q-1.json"], AskFiles());
        using JsonDocument document = JsonDocument.Parse(AskBytes(1));
        Assert.Equal("accepted", document.RootElement.GetProperty("state").GetString());
        Assert.Equal("{\"addr\":\"Document.ShipVia\"}", document.RootElement.GetProperty("answer").GetRawText());
        Assert.Equal("2026-01-01T12:00:00Z", document.RootElement.GetProperty("answered").GetString());
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(Path.Combine(Asks, "q-1.json")));
    }

    [Fact]
    public async Task File_AfterADecline_IsDeclinedAndNoNewFileAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        Answer answer = await Store().DecideAsync(1, addr: null, cancel: false, Token);

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(("q1 declined", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((AskOutcomeKind.Declined, 1), (outcome.Kind, outcome.Number));
        Assert.Null(outcome.Addr);
        Assert.Equal(["q-1.json"], AskFiles());
        using JsonDocument document = JsonDocument.Parse(AskBytes(1));
        Assert.Equal("declined", document.RootElement.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("answer").ValueKind);
    }

    [Fact]
    public async Task Cancel_OpenAsk_DeletesItsFileAndTheNextMissFilesANewAskAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        _ = await Store().FileAsync(Request() with { Addr = "Other.Field" }, _queueWait, Token);

        Answer answer = await Store().DecideAsync(1, addr: null, cancel: true, Token);
        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(("q1 cancelled", ExitCode.Ok), (answer.Line, answer.Code));
        Assert.Equal((AskOutcomeKind.Asked, 3), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-2.json", "q-3.json"], AskFiles());
    }

    [Theory]
    [InlineData("accepted", "accept")]
    [InlineData("accepted", "decline")]
    [InlineData("accepted", "cancel")]
    [InlineData("declined", "accept")]
    [InlineData("declined", "cancel")]
    public async Task Decide_AskThatIsNotOpen_IsRefusedWithExitOneAndLeftAsItIsAsync(string state, string decision)
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        _ = await Store().DecideAsync(1, state is "accepted" ? "Document.ShipVia" : null, cancel: false, Token);
        byte[] before = AskBytes(1);

        Answer answer = await DecideAsync(1, decision);

        Assert.Equal(("q1 is " + state, ExitCode.CheckFalse), (answer.Line, answer.Code));
        Assert.Equal(before, AskBytes(1));
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("decline")]
    [InlineData("cancel")]
    public async Task Decide_MissingAsk_IsNoAskWithExitOneAsync(string decision)
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);

        Answer answer = await DecideAsync(9, decision);

        Assert.Equal(("no ask q9", ExitCode.CheckFalse), (answer.Line, answer.Code));
        Assert.Equal(["q-1.json"], AskFiles());
    }

    [Fact]
    public async Task File_HundredOpenAsks_IsFullAndFilesNothingAsync()
    {
        MakeAsks();
        for (int number = 1; number <= 100; number++)
        {
            WriteAsk(number, AskJson(number, addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(AskOutcomeKind.Full, outcome.Kind);
        Assert.Null(outcome.Id);
        Assert.Equal(100, AskFiles().Count);
    }

    [Fact]
    public async Task File_NinetyNineOpenAsks_StillFilesAsync()
    {
        MakeAsks();
        for (int number = 1; number <= 99; number++)
        {
            WriteAsk(number, AskJson(number, addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 100), (outcome.Kind, outcome.Number));
    }

    [Fact]
    public async Task File_FiveHundredAskFiles_IsFullAndFilesNothingAsync()
    {
        MakeAsks();
        for (int number = 1; number <= 500; number++)
        {
            WriteAsk(number, AskJson(number, state: "declined", addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(AskOutcomeKind.Full, outcome.Kind);
        Assert.Equal(500, AskFiles().Count);
    }

    [Fact]
    public async Task File_FourHundredNinetyNineAskFiles_StillFilesAsync()
    {
        MakeAsks();
        for (int number = 1; number <= 499; number++)
        {
            WriteAsk(number, AskJson(number, state: "declined", addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 500), (outcome.Kind, outcome.Number));
    }

    // The control of the bad files below: the same file written well is found by the lookup and listed.
    [Fact]
    public async Task File_WellFormedAskOfTheSameKey_IsFoundAndListedAsync()
    {
        MakeAsks();
        WriteAsk(1, AskJson(1));

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.AlreadyAsked, 1), (outcome.Kind, outcome.Number));
        Assert.Equal(["q1 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss"], Store().ListLines());
    }

    [Theory]
    [InlineData("over4kb")]
    [InlineData("unknownKey")]
    [InlineData("duplicateKey")]
    [InlineData("otherContract")]
    public async Task File_BadAskOfTheSameKey_IsIgnoredByTheLookupAndListedAsBadAsync(string bad)
    {
        MakeAsks();
        string good = AskJson(1);
        string json = bad switch
        {
            "over4kb" => good[..^1] + new string(' ', 4200) + "}",
            "unknownKey" => good[..^1] + ",\"extra\":\"x\"}",
            "duplicateKey" => good[..^1] + ",\"why\":\"miss\"}",
            _ => good.Replace("uicheck-ask/1", "uicheck-ask/2", StringComparison.Ordinal),
        };
        WriteAsk(1, json);

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 2), (outcome.Kind, outcome.Number));
        Assert.Equal(["q1 bad", "q2 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss"], Store().ListLines());
    }

    [Fact]
    public async Task File_NumbersWithGaps_TakeTheHighestPlusOneAsync()
    {
        MakeAsks();
        WriteAsk(3, AskJson(3, state: "declined", addr: "A3"));
        WriteAsk(7, AskJson(7, state: "declined", addr: "A7"));

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 8), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-3.json", "q-7.json", "q-8.json"], AskFiles());
    }

    // Section 5.1: "Numbers are never reused ... (a cancel deletes the file but never frees its number)" - the
    // high-water mark in asks/next keeps the number of a cancelled highest ask taken.
    [Fact]
    public async Task File_AfterTheHighestAskWasCancelled_NeverReusesItsNumberAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        _ = await Store().FileAsync(Request() with { Addr = "Other.Field" }, _queueWait, Token);
        _ = await Store().DecideAsync(2, addr: null, cancel: true, Token);

        AskOutcome outcome = await Store().FileAsync(Request() with { Addr = "Third.Field" }, _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 3), (outcome.Kind, outcome.Number));
        Assert.Equal(["q-1.json", "q-3.json"], AskFiles());
        Assert.Equal("3", MarkText());
    }

    // A missing mark falls back to the files: a fresh queue starts at q1.
    [Fact]
    public async Task File_FreshQueueWithNoMark_IsQ1AndTheMarkIsOneAsync()
    {
        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 1), (outcome.Kind, outcome.Number));
        Assert.Equal("1", MarkText());
    }

    [Fact]
    public async Task File_FilesQ1ToQ4AndNoMark_IsQ5Async()
    {
        MakeAsks();
        for (int number = 1; number <= 4; number++)
        {
            WriteAsk(number, AskJson(number, state: "declined", addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 5), (outcome.Kind, outcome.Number));
        Assert.Equal("5", MarkText());
    }

    // A mark above the files wins: max(mark + 1, max(n) + 1).
    [Fact]
    public async Task File_MarkAboveTheFiles_TakesTheMarkPlusOneAsync()
    {
        MakeAsks();
        WriteAsk(2, AskJson(2, state: "declined", addr: "A2"));
        WriteMark("9");

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal((AskOutcomeKind.Asked, 10), (outcome.Kind, outcome.Number));
        Assert.Equal("10", MarkText());
    }

    [Fact]
    public async Task File_EachFiling_LeavesTheMarkAtTheLastNumberIssuedAsync()
    {
        for (int index = 1; index <= 3; index++)
        {
            AskOutcome outcome = await Store().FileAsync(Request() with { Addr = "F" + index.ToString(CultureInfo.InvariantCulture) }, _queueWait, Token);

            Assert.Equal((AskOutcomeKind.Asked, index), (outcome.Kind, outcome.Number));
            Assert.Equal(index.ToString(CultureInfo.InvariantCulture), MarkText());
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task File_FirstAsk_WritesTheMarkForTheUserAloneAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");

        _ = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(MarkPath));
    }

    // A mark that is there but cannot be trusted files no ask and is left as it is.
    [Theory]
    [InlineData("symlink")]
    [InlineData("directory")]
    [InlineData("empty")]
    [InlineData("nonDigits")]
    public async Task File_MarkThatIsNotARegularFileOfDigits_FailsAndLeavesTheMarkUnchangedAsync(string bad)
    {
        MakeAsks();
        WriteAsk(1, AskJson(1, state: "declined", addr: "A1"));
        PlaceBadMark(bad);
        string before = MarkState();

        AskOutcome outcome = await Store().FileAsync(Request(), _queueWait, Token);

        Assert.Equal(AskOutcomeKind.Failed, outcome.Kind);
        Assert.Null(outcome.Id);
        Assert.Equal(before, MarkState());
        Assert.Equal(["q-1.json"], AskFiles());
    }

    [Fact]
    public async Task File_LockHeldByAnotherHandle_IsBusyAfterFiveSecondsAndFilesNothingAsync()
    {
        MakeAsks();
        await using FileStream held = new(Path.Combine(Asks, "asks.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        DateTimeOffset start = _clock.GetUtcNow();

        // A longer wait offered by the run is still capped at 5 s.
        AskOutcome outcome = await Store().FileAsync(Request(), TimeSpan.FromSeconds(30), Token);

        Assert.Equal(AskOutcomeKind.Busy, outcome.Kind);
        Assert.Null(outcome.Id);
        Assert.InRange(_clock.GetUtcNow() - start, TimeSpan.FromSeconds(4.9), TimeSpan.FromSeconds(5.1));
        Assert.Empty(AskFiles());
    }

    [Fact]
    public async Task Answer_LockHeldByAnotherHandle_IsBusyAndLeavesTheAskOpenAsync()
    {
        _ = await Store().FileAsync(Request(), _queueWait, Token);
        await using FileStream held = new(Path.Combine(Asks, "asks.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        Answer answer = await Store().DecideAsync(1, "Document.ShipVia", cancel: false, Token);

        Assert.Equal(("ask queue busy", ExitCode.Timeout), (answer.Line, answer.Code));
        Assert.Equal(["q1 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss"], Store().ListLines());
    }

    [Fact]
    public async Task File_LockReleasedDuringTheWait_FilesTheAskAsync()
    {
        MakeAsks();
        TaskCompletionSource polled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FrozenClock clock = new(polled);
        await using FileStream held = new(Path.Combine(Asks, "asks.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Task<AskOutcome> filing = StoreOn(clock).FileAsync(Request(), _queueWait, Token);
        await polled.Task.WaitAsync(Token);
        await held.DisposeAsync();

        AskOutcome outcome = await filing;

        Assert.Equal((AskOutcomeKind.Asked, 1), (outcome.Kind, outcome.Number));
    }

    // Each filing has its own handle of the lock and a clock that never runs out: none is busy, so a lost update shows.
    [Fact]
    public async Task File_ParallelAsksWithDistinctKeys_GetDistinctNumbersAndLoseNoFileAsync()
    {
        const int Count = 16;
        Task<AskOutcome>[] filings =
        [
            .. Enumerable.Range(1, Count).Select(async index => await Task.Run(
                async () => await StoreOn(new FrozenClock()).FileAsync(Request() with { Addr = "F" + index.ToString(CultureInfo.InvariantCulture) }, _queueWait, Token),
                Token)),
        ];

        AskOutcome[] outcomes = await Task.WhenAll(filings);

        Assert.All(outcomes, outcome => Assert.Equal(AskOutcomeKind.Asked, outcome.Kind));
        Assert.Equal(Enumerable.Range(1, Count), outcomes.Select(outcome => outcome.Number).Order());
        Assert.Equal(Count, AskFiles().Count);
        Assert.Equal(
            Enumerable.Range(1, Count).Select(index => "F" + index.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.Ordinal),
            AskFiles().Select(name => AddrOf(name)).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task File_ParallelAsksWithTheSameKey_FileOneAskAsync()
    {
        const int Count = 16;
        Task<AskOutcome>[] filings =
        [
            .. Enumerable.Range(1, Count).Select(async _ => await Task.Run(async () => await StoreOn(new FrozenClock()).FileAsync(Request(), _queueWait, Token), Token)),
        ];

        AskOutcome[] outcomes = await Task.WhenAll(filings);

        Assert.Equal(["q-1.json"], AskFiles());
        Assert.All(outcomes, outcome => Assert.Equal(1, outcome.Number));
        _ = Assert.Single(outcomes, outcome => outcome.Kind is AskOutcomeKind.Asked);
        Assert.Equal(Count - 1, outcomes.Count(outcome => outcome.Kind is AskOutcomeKind.AlreadyAsked));
    }

    [Fact]
    public void List_NoAsks_IsNoOpenAsks() => Assert.Equal(["no open asks"], Store().ListLines());

    // Only open asks are listed; answered ones are not.
    [Fact]
    public async Task List_OpenAndAnsweredAsks_ListsTheOpenOnesOldestFirstAsync()
    {
        _ = await Store().FileAsync(Request() with { Addr = "A1" }, _queueWait, Token);
        _ = await Store().FileAsync(Request() with { Addr = "A2", Step = "s5" }, _queueWait, Token);
        _ = await Store().FileAsync(Request() with { Addr = "A3", Step = "s6", Screen = string.Empty, Why = "hidden" }, _queueWait, Token);
        _ = await Store().DecideAsync(1, addr: null, cancel: false, Token);

        Assert.Equal(["q2 plan so-x s5 get A2 screen SO301000 miss", "q3 plan so-x s6 get A3 screen \"\" hidden"], Store().ListLines());
    }

    [Fact]
    public void List_MoreThanTwentyOpenAsks_ShowsTwentyThenMore()
    {
        MakeAsks();
        for (int number = 1; number <= 23; number++)
        {
            WriteAsk(number, AskJson(number, addr: "F" + number.ToString(CultureInfo.InvariantCulture)));
        }

        IReadOnlyList<string> lines = Store().ListLines();

        Assert.Equal(21, lines.Count);
        Assert.StartsWith("q1 ", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("q20 ", lines[19], StringComparison.Ordinal);
        Assert.Equal("+3 more", lines[20]);
    }

    // The accepted entries of an answer: a flat object with the one key addr, a string the plan schema takes.
    [Theory]
    [InlineData("{\"addr\":\"Document.ShipVia\"}", "Document.ShipVia")]
    [InlineData(" { \"addr\" : \"Transactions[2].InventoryID\" }\n", "Transactions[2].InventoryID")]
    public void EntryAddr_FlatObjectWithTheOneKeyAddr_IsTaken(string entry, string addr)
    {
        Assert.Equal(addr, AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes(entry), out string? refusal));
        Assert.Null(refusal);
    }

    [Fact]
    public void EntryAddr_EntryWithAByteOrderMark_IsTaken()
    {
        byte[] entry = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("{\"addr\":\"Save\"}")];

        Assert.Equal("Save", AskStore.EntryAddr(entry, out string? refusal));
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData("{\"addr\":\"A\",\"extra\":\"x\"}")]
    [InlineData("{\"addr\":\"A\",\"addr\":\"B\"}")]
    [InlineData("{\"Addr\":\"A\"}")]
    [InlineData("{}")]
    [InlineData("{\"addr\":1}")]
    [InlineData("{\"addr\":null}")]
    [InlineData("{\"addr\":true}")]
    [InlineData("{\"addr\":[\"A\"]}")]
    [InlineData("{\"addr\":{\"addr\":\"A\"}}")]
    [InlineData("[\"A\"]")]
    [InlineData("\"A\"")]
    [InlineData("A")]
    [InlineData("")]
    [InlineData("{\"addr\":\"\"}")]
    [InlineData("{\"addr\":\"@/etc/passwd\"}")]
    [InlineData("{\"addr\":\"A\\u0001B\"}")]
    [InlineData("{\"addr\":\"A\\nB\"}")]
    public void EntryAddr_AnythingElse_IsRefused(string entry)
    {
        Assert.Null(AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes(entry), out string? refusal));
        Assert.False(string.IsNullOrEmpty(refusal));
    }

    [Fact]
    public void EntryAddr_AddressOver256Characters_IsRefused()
    {
        string entry = "{\"addr\":\"" + new string('a', 257) + "\"}";

        Assert.Null(AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes(entry), out string? refusal));
        Assert.NotNull(refusal);
        Assert.Equal("a", AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes("{\"addr\":\"a\"}"), out _));
    }

    // Over 1 KB is refused even when the JSON inside is a good entry; at 1 KB it is taken.
    [Fact]
    public void EntryAddr_OverOneKilobyte_IsRefused()
    {
        const string Entry = "{\"addr\":\"A\"}";
        string atCap = Entry + new string(' ', 1024 - Entry.Length);
        string overCap = atCap + " ";

        Assert.Equal("A", AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes(atCap), out _));
        Assert.Null(AskStore.EntryAddr(System.Text.Encoding.UTF8.GetBytes(overCap), out string? refusal));
        Assert.Equal("the entry is over 1 KB", refusal);
    }

    [Theory]
    [InlineData("q1", 1)]
    [InlineData("q7", 7)]
    [InlineData("q999999", 999_999)]
    [InlineData("q007", 7)]
    public void NumberOf_IdOfOneToSixDigits_IsItsNumber(string id, int number) => Assert.Equal(number, AskStore.NumberOf(id));

    [Theory]
    [InlineData("q")]
    [InlineData("7")]
    [InlineData("Q7")]
    [InlineData("q-7")]
    [InlineData("q7a")]
    [InlineData("q1234567")]
    [InlineData("q١")]
    [InlineData("")]
    public void NumberOf_AnyOtherText_IsNull(string id) => Assert.Null(AskStore.NumberOf(id));

    private static AskRequest Request(string? briefKey = null)
    {
        return new AskRequest
        {
            Plan = "so-x",
            PlanSha256 = Sha,
            Run = "r-1",
            Step = "s4",
            Command = "get",
            Addr = "CurrentDocument.ShipVia",
            Screen = "SO301000",
            BriefKey = briefKey,
            Why = "miss",
        };
    }

    // A well-formed ask file of the key of Request() unless the addr says otherwise.
    private static string AskJson(int number, string state = "open", string addr = "CurrentDocument.ShipVia")
    {
        string n = number.ToString(CultureInfo.InvariantCulture);
        string answer = state switch
        {
            "accepted" => ",\"answer\":{\"addr\":\"Document.ShipVia\"},\"answered\":\"2026-01-01T12:00:00Z\"",
            "declined" => ",\"answer\":null,\"answered\":\"2026-01-01T12:00:00Z\"",
            _ => string.Empty,
        };
        return "{\"contract\":\"uicheck-ask/1\",\"id\":\"q" + n + "\",\"state\":\"" + state + "\",\"plan\":\"so-x\",\"planSha256\":\"" + Sha
            + "\",\"run\":\"r-1\",\"step\":\"s4\",\"cmd\":\"get\",\"addr\":\"" + addr + "\",\"screen\":\"SO301000\",\"briefKey\":null,"
            + "\"why\":\"miss\",\"created\":\"2026-01-01T12:00:00Z\"" + answer + "}";
    }

    private AskStore Store() => StoreOn(_clock);

    private AskStore StoreOn(TimeProvider clock) => new(_temp.Path, clock);

    // The bytes of an ask file.
    private byte[] AskBytes(int number) =>
        File.ReadAllBytes(Path.Combine(Asks, "q-" + number.ToString(CultureInfo.InvariantCulture) + ".json"));

    // The addr of an ask file.
    private string AddrOf(string name)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Asks, name)));
        return document.RootElement.GetProperty("addr").GetString()!;
    }

    private async Task<Answer> DecideAsync(int number, string decision)
    {
        return decision switch
        {
            "accept" => await Store().DecideAsync(number, "Document.ShipVia", cancel: false, Token),
            "decline" => await Store().DecideAsync(number, addr: null, cancel: false, Token),
            _ => await Store().DecideAsync(number, addr: null, cancel: true, Token),
        };
    }

    private void MakeAsks()
    {
        _ = Directory.CreateDirectory(Asks);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(Asks, OwnerOnlyDirectory);
    }

    // The text of the mark of the highest number given.
    private string MarkText() => File.ReadAllText(MarkPath);

    private void WriteMark(string text) => File.WriteAllText(MarkPath, text);

    // A mark that is there but is not a regular file of 1 to 6 digits; a link points at a file of good digits.
    private void PlaceBadMark(string bad)
    {
        if (bad is "symlink")
        {
            string target = Path.Combine(_temp.Path, "elsewhere");
            File.WriteAllText(target, "7");
            _ = File.CreateSymbolicLink(MarkPath, target);
            return;
        }

        if (bad is "directory")
        {
            _ = Directory.CreateDirectory(MarkPath);
            return;
        }

        WriteMark(bad is "empty" ? string.Empty : "1a");
    }

    // What stands at the mark: a link with its target and the target's text, a directory, or a file and its text.
    private string MarkState()
    {
        FileInfo info = new(MarkPath);
        if (info.LinkTarget is { } target)
        {
            return "link " + target + " " + File.ReadAllText(target);
        }

        return Directory.Exists(MarkPath) ? "directory" : "file " + MarkText();
    }

    private void WriteAsk(int number, string json) =>
        File.WriteAllText(Path.Combine(Asks, "q-" + number.ToString(CultureInfo.InvariantCulture) + ".json"), json);

    // The names of the ask files, in the order of their numbers.
    private List<string> AskFiles()
    {
        if (!Directory.Exists(Asks))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFiles(Asks, "q-*.json").Select(path => Path.GetFileName(path))
                .OrderBy(name => int.Parse(name["q-".Length..^".json".Length], CultureInfo.InvariantCulture)),
        ];
    }

    // A clock that never moves: a wait for the lock never runs out, and each poll only yields to the pool. The test's
    // polled completes at the first poll, when the queue found its lock taken.
    private sealed class FrozenClock(TaskCompletionSource? polled = null) : TimeProvider
    {
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override long GetTimestamp() => 0;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                _ = polled?.TrySetResult();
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
