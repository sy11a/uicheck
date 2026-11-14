using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The park command (decision 0002 B8): the selected steps of a journal become a parked test in parked/pending/ of the
// directory of the park. Everything is checked before anything is written, and the only new files are the test and
// the baselines, under parked/pending/.
public sealed partial class ParkCommandTests : IDisposable
{
    private static readonly UTF8Encoding _strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ParkWorld _world = new();

    public void Dispose() => _world.Dispose();

    [GeneratedRegex(
        "^parked \\S+ steps=[0-9]+ asserts=[0-9]+ skipped=[0-9]+ baselines=[0-9]+ category=[A-Za-z0-9_.-]{1,64} repo=(?:none|local)\\z",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 10000)]
    private static partial Regex OkLine { get; }

    private Answer Run(ParkArguments arguments)
    {
        _world.SkipInsideRepository();
        return ParkCommand.Run(arguments);
    }

    private static string Text(string path) => File.ReadAllText(path, _strict);

    // --- the Ok line and the file ---

    [Fact]
    public void Run_TheSevenStepJournal_WritesTheExampleFileByteForByteAndTheOkLine()
    {
        _world.SevenSteps();
        _world.MakePicture([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(layer: new FixedLayer("SO301000"), shots: [7]));

        string file = Path.Combine(_world.Pending, "SalesOrderSave.cs");
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal($"parked {file} steps=7 asserts=4 skipped=0 baselines=1 category=SO301000 repo=none", answer.Line);
        byte[] bytes = File.ReadAllBytes(file);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        Assert.DoesNotContain((byte)'\r', bytes);
        string expected = ParkedTestWriterTests.Expected(
            "SalesOrderSave",
            "\"SO301000\"",
            "\"lab\"",
            "1.2.3",
            "await OpenAsync(\"SO301000\"); // step 1 open",
            "await SetAsync(\"Order.Description\", \"lab check\"); // step 2 set",
            "await ActAsync(\"save\"); // step 3 act",
            "await ExpectNetAsync(\"*save*\", \"status\", 1, new NetExpect(\"POST\", 200, \"p\\u0022Saved\\u0022\")); // step 4 net",
            "await ExpectGetAsync(\"p\\u00223 rows\\u0022\", \"Details\"); // step 5 get",
            "await ExpectFreshAsync(); // step 6 cache",
            "await ExpectShotAsync(\"Order.OrderNbr\", \"step7\"); // step 7 shot");
        Assert.Equal(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(expected), bytes);
        Assert.Equal(
            [0x89, 0x50, 0x4E, 0x47, 1, 2, 3],
            File.ReadAllBytes(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
        AssertOnlyNewFilesUnderPending(before);
    }

    [Fact]
    public void Run_WithoutALayerTheCategoryIsTheSiteName_AndTheOkLineHasThePlainShape()
    {
        _world.SevenSteps();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Matches(OkLine, answer.Line);
        Assert.Contains(" steps=6 asserts=3 skipped=1 baselines=0 category=lab repo=none", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("ExpectShotAsync", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Run_AParkDirThatIsALocalRepository_SaysLocal()
    {
        _world.SevenSteps();
        _world.MakeRepository("[core]\n\tbare = false\n");

        Answer answer = ParkCommand.Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.EndsWith(" repo=local", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_TheFileIsOwnerOnlyOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SevenSteps();
        _world.MakePicture([1, 2, 3]);

        _ = Run(_world.Arguments(shots: [7]));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_world.Pending, "SalesOrderSave.cs")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
    }

    // A range with no net step after an open before it is allowed (2-5 of the seven steps is not: see below).
    [Fact]
    public void Run_ARangeOfSteps_ParksOnlyThoseAndKeepsTheJournalNumbers()
    {
        _world.SevenSteps();

        Answer answer = Run(_world.Arguments(steps: "2-3"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=2 asserts=0 skipped=0 ", answer.Line, StringComparison.Ordinal);
        string[] body = ParkedTestWriterTests.BodyOf(Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), "SalesOrderSave");
        Assert.Equal(2, body.Length);
        Assert.EndsWith("// step 2 set", body[0], StringComparison.Ordinal);
        Assert.EndsWith("// step 3 act", body[1], StringComparison.Ordinal);
    }

    // --- a net step and the open before the range (fix #45 item 2) ---

    // The net of the host held the requests since the open of step 1; the test would count those since its own first
    // open. Fails on 848a290 (Ok).
    [Theory]
    [InlineData("2-5")]
    [InlineData("3-4")]
    [InlineData("4-4")]
    [InlineData("2-7")]
    public void Run_ARangeWhoseFirstNetHasAnOpenBeforeTheRangeAndNoMark_IsRefusedAndNothingIsMade(string range)
    {
        _world.SevenSteps();
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(steps: range));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("step 4 net needs the steps since the last mark", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_TheWholeJournalWithANet_IsNotRefused()
    {
        _world.SevenSteps();

        Assert.Equal(ExitCode.Ok, Run(_world.Arguments(steps: "1-7")).Code);
    }

    // open, act, mark, act, net: the whole journal, every step written, the mark as the reset of the net of the test.
    [Fact]
    public void Run_OpenActMarkActNet_WritesTheMarkAsMarkAsyncBeforeTheNet()
    {
        OpenActMarkActNet();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=5 asserts=1 skipped=0 ", answer.Line, StringComparison.Ordinal);
        Assert.Equal(
            ParkedTestWriterTests.Expected(
                "SalesOrderSave",
                "\"lab\"",
                "\"lab\"",
                "1.2.3",
                "await OpenAsync(\"/\"); // step 1 open",
                "await ActAsync(\"first\"); // step 2 act",
                "await MarkAsync(); // step 3 mark",
                "await ActAsync(\"save\"); // step 4 act",
                "await ExpectNetAsync(\"*save*\", null, 1, new NetExpect(\"POST\", 200)); // step 5 net"),
            Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")));
    }

    // A mark inside the range before the first net lifts the refusal: the replayed reset empties both nets.
    [Fact]
    public void Run_AMarkInsideTheRangeBeforeTheNet_LiftsTheRefusal()
    {
        OpenActMarkActNet();

        Answer answer = Run(_world.Arguments(steps: "2-5"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=4 asserts=1 skipped=0 ", answer.Line, StringComparison.Ordinal);
        string[] body = ParkedTestWriterTests.BodyOf(Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), "SalesOrderSave");
        Assert.Equal("        await MarkAsync(); // step 3 mark", body[1]);
    }

    // A mark between the open and the range start: the net of the host held the steps since that mark only.
    [Fact]
    public void Run_AMarkBeforeTheRangeAfterTheOpen_IsNotRefusedAndIsNotWritten()
    {
        OpenActMarkActNet();

        Answer answer = Run(_world.Arguments(steps: "4-5"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.DoesNotContain("MarkAsync", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    // A mark after the first net does not lift it; a mark before the open does not either.
    [Fact]
    public void Run_AMarkAfterTheFirstNetOrBeforeTheOpen_DoesNotLiftTheRefusal()
    {
        _world.Step("mark", [], "marked");
        _world.Step("open", ["/"], "/", "ok");
        _world.Step("act", ["save"], "save", "ok");
        _world.Step("net", ["*save*"], address: null, "1 match: POST /api/save 200 10 B");
        _world.Step("mark", [], "marked");
        _world.Step("net", ["*save*"], address: null, "0 matches");

        Assert.Equal("step 4 net needs the steps since the last mark", Run(_world.Arguments(steps: "3-6")).Line);
        Assert.Equal("step 4 net needs the steps since the last mark", Run(_world.Arguments(steps: "4-6")).Line);
    }

    // --- a cache clear in the range (fix #45 round 2, item 1): the reset of the net, as a mark ---

    // open, act, cache clear, act, net: the cache clear is replayed as the reset of the net; its comment names cache
    // and no argument of the step reaches the source. Fails on 7165f5c (skipped, no MarkAsync).
    [Fact]
    public void Run_OpenActCacheClearActNet_WritesTheCacheClearAsMarkAsyncBeforeTheNet()
    {
        OpenActCacheClearActNet(["clear"]);

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=5 asserts=1 skipped=0 ", answer.Line, StringComparison.Ordinal);
        Assert.Equal(
            ParkedTestWriterTests.Expected(
                "SalesOrderSave",
                "\"lab\"",
                "\"lab\"",
                "1.2.3",
                "await OpenAsync(\"/\"); // step 1 open",
                "await ActAsync(\"first\"); // step 2 act",
                "await MarkAsync(); // step 3 cache",
                "await ActAsync(\"save\"); // step 4 act",
                "await ExpectNetAsync(\"*save*\", null, 1, new NetExpect(\"POST\", 200)); // step 5 net"),
            Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")));
    }

    // A cache clear inside the range before the first net lifts the refusal, as a mark does. Fails on 7165f5c
    // (refused).
    [Fact]
    public void Run_ACacheClearInsideTheRangeBeforeTheNet_LiftsTheRefusal()
    {
        OpenActCacheClearActNet(["clear"]);

        Answer answer = Run(_world.Arguments(steps: "2-5"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=4 asserts=1 skipped=0 ", answer.Line, StringComparison.Ordinal);
        string[] body = ParkedTestWriterTests.BodyOf(Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), "SalesOrderSave");
        Assert.Equal("        await MarkAsync(); // step 3 cache", body[1]);
    }

    // A cache clear between the open and the range stops the look back for the open, as a mark does; it is not
    // written. Fails on 7165f5c (refused).
    [Fact]
    public void Run_ACacheClearBeforeTheRangeAfterTheOpen_IsNotRefusedAndIsNotWritten()
    {
        OpenActCacheClearActNet(["clear"]);

        Answer answer = Run(_world.Arguments(steps: "4-5"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.DoesNotContain("MarkAsync", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    // A cache step with other or more arguments is no reset: skipped as before, and the range stays refused; no
    // argument of it reaches the source or the line.
    [Theory]
    [InlineData("clear", "\"); System.IO.File.Delete(\"x")]
    [InlineData("clear", "clear")]
    [InlineData("Clear", null)]
    [InlineData("CLEAR", null)]
    [InlineData("clear ", null)]
    [InlineData("wipe", null)]
    [InlineData(null, null)]
    public void Run_ACacheStepThatIsNotExactlyClear_IsNoResetAndIsSkipped(string? first, string? second)
    {
        string[] args = (first, second) switch
        {
            (null, _) => [],
            (_, null) => [first],
            _ => [first, second],
        };
        OpenActCacheClearActNet(args, answer: "cleared");

        Answer whole = Run(_world.Arguments());
        Answer range = Run(_world.Arguments(name: "Ranged", steps: "2-5"));
        Answer after = Run(_world.Arguments(name: "After", steps: "4-5"));

        Assert.Equal(ExitCode.Ok, whole.Code);
        Assert.Contains(" steps=4 asserts=1 skipped=1 ", whole.Line, StringComparison.Ordinal);
        string source = Text(Path.Combine(_world.Pending, "SalesOrderSave.cs"));
        Assert.DoesNotContain("MarkAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("// step 3", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Delete", source, StringComparison.Ordinal);
        Assert.Equal("step 5 net needs the steps since the last mark", range.Line);
        Assert.Equal("step 5 net needs the steps since the last mark", after.Line);
    }

    // A cache clear that no net step of the range follows is skipped, even when a net of the journal follows it
    // after the range.
    [Fact]
    public void Run_ACacheClearWithNoNetAfterItInTheRange_IsSkipped()
    {
        OpenActCacheClearActNet(["clear"]);

        Answer answer = Run(_world.Arguments(steps: "1-4"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=3 asserts=0 skipped=1 ", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkAsync", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    // A cache clear after the first net does not lift the refusal; one before the open does not either.
    [Fact]
    public void Run_ACacheClearAfterTheFirstNetOrBeforeTheOpen_DoesNotLiftTheRefusal()
    {
        _world.Step("cache", ["clear"], "cleared");
        _world.Step("open", ["/"], "/", "ok");
        _world.Step("act", ["save"], "save", "ok");
        _world.Step("net", ["*save*"], address: null, "1 match: POST /api/save 200 10 B");
        _world.Step("cache", ["clear"], "cleared");
        _world.Step("net", ["*save*"], address: null, "0 matches");

        Assert.Equal("step 4 net needs the steps since the last mark", Run(_world.Arguments(steps: "3-6")).Line);
        Assert.Equal("step 4 net needs the steps since the last mark", Run(_world.Arguments(steps: "4-6")).Line);
    }

    private void OpenActCacheClearActNet(string[] cacheArgs, string answer = "cleared")
    {
        _world.Step("open", ["/"], "/", "ok");
        _world.Step("act", ["first"], "first", "ok");
        _world.Step("cache", cacheArgs, answer);
        _world.Step("act", ["save"], "save", "ok");
        _world.Step("net", ["*save*"], address: null, "1 match: POST /api/save 200 10 B");
    }

    // No open before the range: nothing to refuse.
    [Fact]
    public void Run_ANetWithNoOpenBeforeTheRange_IsNotRefused()
    {
        _world.Step("find", ["x"], "1 hit");
        _world.Step("open", ["/"], "/", "ok");
        _world.Step("net", ["*save*"], address: null, "0 matches");

        Assert.Equal(ExitCode.Ok, Run(_world.Arguments(steps: "2-3")).Code);
    }

    // A mark that no net step of the range follows is skipped, even when a net of the journal follows it after the
    // range.
    [Fact]
    public void Run_AMarkWhoseNetIsOutsideTheRange_IsSkipped()
    {
        OpenActMarkActNet();

        Answer answer = Run(_world.Arguments(steps: "1-4"));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=3 asserts=0 skipped=1 ", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkAsync", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    private void OpenActMarkActNet()
    {
        _world.Step("open", ["/"], "/", "ok");
        _world.Step("act", ["first"], "first", "ok");
        _world.Step("mark", [], "marked");
        _world.Step("act", ["save"], "save", "ok");
        _world.Step("net", ["*save*"], address: null, "1 match: POST /api/save 200 10 B");
    }

    [Fact]
    public void Run_ASkippedCommand_IsCountedInTheLine()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("find", ["x"], "1 hit");
        _world.Step("mark", ["m"], "marked");

        Answer answer = Run(_world.Arguments());

        Assert.Contains(" steps=1 asserts=0 skipped=2 ", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_AFailedStepOutsideTheRange_DoesNotMatter()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("act", ["x"], "failed", code: 3);

        Assert.Equal(ExitCode.Ok, Run(_world.Arguments(steps: "1-1")).Code);
    }

    [Fact]
    public void Run_SecondTimeWithTheSameName_IsExistsAndTheFirstFileIsUntouched()
    {
        _world.SevenSteps();
        Assert.Equal(ExitCode.Ok, Run(_world.Arguments()).Code);
        string file = Path.Combine(_world.Pending, "SalesOrderSave.cs");
        byte[] first = File.ReadAllBytes(file);
        string[] before = _world.Snapshot();

        Answer second = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, second.Code);
        Assert.Equal("exists: parked/pending/SalesOrderSave.cs", second.Line);
        Assert.Equal(first, File.ReadAllBytes(file));
        Assert.Equal(before, _world.Snapshot());
    }

    // --- an existing file ---

    [Theory]
    [InlineData("SalesOrderSave.cs")]
    [InlineData("salesordersave.cs")]
    [InlineData("SALESORDERSAVE.CS")]
    public void Run_AnExistingFileInParked_IsExistsAndNothingIsWritten(string existing)
    {
        _world.SevenSteps();
        _ = Directory.CreateDirectory(_world.Parked);
        string old = Path.Combine(_world.Parked, existing);
        File.WriteAllText(old, "accepted test");

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("exists: parked/" + existing, answer.Line);
        Assert.Equal("accepted test", File.ReadAllText(old));
        Assert.Empty(Directory.GetFileSystemEntries(_world.Pending));
    }

    [Theory]
    [InlineData("SalesOrderSave.cs")]
    [InlineData("salesordersave.cs")]
    [InlineData("SALESORDERSAVE.CS")]
    public void Run_AnExistingFileInPending_IsExistsAndTheOldFileIsUntouched(string existing)
    {
        _world.SevenSteps();
        _ = Directory.CreateDirectory(_world.Pending);
        string old = Path.Combine(_world.Pending, existing);
        File.WriteAllText(old, "pending test");

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("exists: parked/pending/" + existing, answer.Line);
        Assert.Equal("pending test", File.ReadAllText(old));
        Assert.Equal([old], Directory.GetFileSystemEntries(_world.Pending));
    }

    // Old code (571393e) kept a leftover baseline silently (baselines=0, Ok) and only looked for "<Name>.cs"; each of
    // these is Ok there. Fails there.
    [Theory]
    [InlineData(false, "SalesOrderSave.step7.verified.png")]
    [InlineData(true, "SalesOrderSave.step7.verified.png")]
    [InlineData(true, "salesordersave.STEP2.verified.PNG")]
    [InlineData(false, "SALESORDERSAVE.bak")]
    [InlineData(true, "SalesOrderSave.d")]
    public void Run_ALeftoverOfTheTestInParkedOrPending_IsExistsWithItsOwnNameAndNothingIsWritten(bool inPending, string entry)
    {
        _world.SevenSteps();
        _world.MakePicture([1, 2, 3]);
        string directory = inPending ? _world.Pending : _world.Parked;
        _ = Directory.CreateDirectory(directory);
        string old = Path.Combine(directory, entry);
        File.WriteAllText(old, "old");
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("exists: parked/" + (inPending ? "pending/" : string.Empty) + entry, answer.Line);
        Assert.Equal("old", File.ReadAllText(old));
        Assert.False(File.Exists(Path.Combine(_world.Pending, "SalesOrderSave.cs")));
        Assert.Equal(before.Length + (inPending ? 0 : 1), _world.Snapshot().Length);
    }

    // Entries of other names do not block a test (pinned).
    [Theory]
    [InlineData("SalesOrderSaveX.cs")]
    [InlineData("OtherSalesOrderSave.cs")]
    [InlineData("SalesOrderSav.cs")]
    public void Run_AnEntryOfAnotherName_DoesNotBlock(string entry)
    {
        _world.SevenSteps();
        _ = Directory.CreateDirectory(_world.Pending);
        File.WriteAllText(Path.Combine(_world.Pending, entry), "other");

        Assert.Equal(ExitCode.Ok, Run(_world.Arguments()).Code);
    }

    // Old code had no such reason. Fails on 571393e (Ok).
    [Theory]
    [InlineData(false, UnixFileMode.GroupWrite)]
    [InlineData(false, UnixFileMode.OtherWrite)]
    [InlineData(true, UnixFileMode.GroupWrite)]
    [InlineData(true, UnixFileMode.OtherWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Run_ParkedOrPendingThatOthersCanWriteTo_IsParkDirRefusedAndNothingIsWritten(bool pending, UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SevenSteps();
        _ = Directory.CreateDirectory(pending ? _world.Pending : _world.Parked);
        File.SetUnixFileMode(_world.Parked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | (pending ? UnixFileMode.None : extra));
        if (pending)
        {
            File.SetUnixFileMode(_world.Pending, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | extra);
        }

        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("parkDir refused: parked is writable by others: " + _world.ParkDir, answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_ADanglingSymbolicLinkOfThatNameInPending_IsExistsAndItsTargetIsNotCreated()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _world.SevenSteps();
        _ = Directory.CreateDirectory(_world.Pending);
        string target = Path.Combine(_world.Root, "elsewhere.cs");
        _ = File.CreateSymbolicLink(Path.Combine(_world.Pending, "SalesOrderSave.cs"), target);

        Answer answer = Run(_world.Arguments());

        Assert.Equal("exists: parked/pending/SalesOrderSave.cs", answer.Line);
        Assert.False(File.Exists(target));
    }

    // --- the Usage lines, one each ---

    [Fact]
    public void Run_NoParkDir_IsUsageAndNothingIsMade()
    {
        _world.SevenSteps();
        ParkArguments arguments = NoParkDir(_world.Arguments());
        string[] before = _world.Snapshot();

        Answer answer = ParkCommand.Run(arguments);

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("no parkDir for site lab", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_NoParkDirForASiteThatIsNoSiteName_NeverShowsTheName()
    {
        ParkArguments arguments = new()
        {
            Site = "a/b\"); X(\"\n",
            ParkDir = string.Empty,
            StateDirectory = _world.State,
            JournalPath = _world.JournalPath,
            Journal = "s",
            Name = "A",
            Version = "1",
        };

        Answer answer = ParkCommand.Run(arguments);

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("no parkDir for site ", answer.Line);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("salesOrder")]
    [InlineData("Con")]
    [InlineData("LPT1")]
    [InlineData("lpt1")]
    [InlineData("1Abc")]
    [InlineData("A.B")]
    [InlineData("A/B")]
    [InlineData("A\\B")]
    [InlineData("../A")]
    [InlineData("A B")]
    [InlineData("A_B")]
    [InlineData("")]
    [InlineData("Site")]
    [InlineData("Task")]
    [InlineData("ParkedTest")]
    [InlineData("Parked")]
    [InlineData("NetExpect")]
    [InlineData("Open")]
    [InlineData("SaveAndOpen")]
    [InlineData("ExpectGet")]
    public void Run_ABadName_IsUsageAndNothingIsMade(string name)
    {
        _world.SevenSteps();
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(name: name));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("bad name: use PascalCase letters and digits", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_ANameOf65Characters_IsBadAnd64IsFine()
    {
        _world.SevenSteps();

        Assert.Equal("bad name: use PascalCase letters and digits", Run(_world.Arguments(name: "A" + new string('b', 64))).Line);
        Assert.Equal(ExitCode.Ok, Run(_world.Arguments(name: "A" + new string('b', 63))).Code);
    }

    [Fact]
    public void Run_AMissingJournal_IsNoJournalWithTheArgumentAsAPath()
    {
        string[] before = _world.Snapshot();

        Answer named = Run(_world.Arguments(journal: "nosuch"));
        Answer odd = Run(_world.Arguments(journal: "a b\"c"));

        Assert.Equal(ExitCode.Usage, named.Code);
        Assert.Equal("no journal: nosuch", named.Line);
        Assert.Equal("no journal: \"a b\\\"c\"", odd.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Theory]
    [InlineData("not json at all", "bad journal: line 2")]
    [InlineData("", "bad journal: line 2")]
    public void Run_ABadJournal_IsBadJournalWithTheLineNumberAndNothingIsMade(string line, string expected)
    {
        _world.Step("open", ["A"], "ok");
        File.AppendAllText(_world.JournalPath, line + "\n");
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(expected, answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_ATooLargeJournal_IsBadJournalTooLarge()
    {
        _world.Step("open", ["A"], "ok");
        string line = File.ReadAllText(_world.JournalPath);
        File.WriteAllText(_world.JournalPath, string.Concat(Enumerable.Repeat(line, JournalReader.MaxLines + 1)));
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal("bad journal: too large", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Theory]
    [InlineData("0-3")]
    [InlineData("3-2")]
    [InlineData("1-99")]
    [InlineData("a-b")]
    [InlineData("1")]
    [InlineData("1-2-3")]
    [InlineData("-1-3")]
    [InlineData("+1-2")]
    [InlineData("1-")]
    [InlineData("-")]
    [InlineData("")]
    [InlineData(" 1-2")]
    [InlineData("99999999999-100000000000")]
    public void Run_ABadRange_IsBadStepsAndNothingIsMade(string range)
    {
        _world.SevenSteps();
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(steps: range));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("bad steps: " + PageText.Path(range), answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_ABadRangeThatIsHostile_IsShownOnlyThroughPageText()
    {
        _world.SevenSteps();

        Answer answer = Run(_world.Arguments(steps: "\"); System.IO.File.Delete(\"x\n"));

        Assert.StartsWith("bad steps: p\"", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', answer.Line);
        Assert.Equal("bad steps: x", Run(_world.Arguments(steps: "x;y")).Line);
    }

    [Theory]
    [InlineData("tree", 3, "step 3 is not a tree")]
    [InlineData("tree", 9, "step 9 is not a tree")]
    [InlineData("shot", 3, "step 3 is not a shot")]
    [InlineData("shot", 9, "step 9 is not a shot")]
    public void Run_AMarkOnAStepThatIsNotOfThatCommandOrIsOutsideTheRange_IsUsageAndNothingIsMade(string kind, int number, string expected)
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("find", ["x"], "ok");
        _world.Step("act", ["go"], "ok");
        string[] before = _world.Snapshot();

        Answer answer = Run(kind is "tree" ? _world.Arguments(trees: [number]) : _world.Arguments(shots: [number]));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(expected, answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_AMarkOutsideTheRangeOfSteps_IsRefused()
    {
        _world.SevenSteps();

        Answer answer = Run(_world.Arguments(steps: "1-6", shots: [7]));

        Assert.Equal("step 7 is not a shot", answer.Line);
    }

    [Fact]
    public void Run_AStepThatFailedInTheJournal_IsRefusedAndNothingIsMade()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("act", ["x"], "SECRET-answer-text", code: 3);
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("step 2 failed in the journal: exit 3", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_ATextOverTheLimitOfALiteral_IsStepTooLong()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("act", [new string('a', CSharpLiteral.MaxUnits + 1)], "ok");
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal("step 2 too long", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_AnAnswerThatCannotBeRead_IsRefusedAndNothingIsMade()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("net", ["*"], "gibberish SECRET-net-text");
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal("step 2 has an answer park cannot read", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_NothingToReplay_IsNothingToPark()
    {
        _world.Step("find", ["x"], "ok");
        _world.Step("mark", [], "ok");
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("nothing to park", answer.Line);
        Assert.Equal(before, _world.Snapshot());
    }

    [Fact]
    public void Run_AnEmptyJournal_IsNothingToPark()
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_world.JournalPath)!);
        File.WriteAllText(_world.JournalPath, string.Empty);

        Assert.Equal("nothing to park", Run(_world.Arguments()).Line);
    }

    [Fact]
    public void Run_TheWriterRefusesBeforeTheGuardLooks_SoABadParkDirDoesNotHideTheStep()
    {
        _world.Step("act", ["x"], "ok", code: 2);

        Answer answer = Run(_world.Arguments(parkDir: Path.Combine(_world.Root, "nope")));

        Assert.Equal("step 1 failed in the journal: exit 2", answer.Line);
    }

    // --- the guard through the command ---

    [Fact]
    public void Run_ParkDirRefusals_AreParkDirRefusedWithTheReasonAndThePath()
    {
        _world.SevenSteps();
        string missing = Path.Combine(_world.Root, "nope");

        Assert.Equal("parkDir refused: does not exist: " + missing, Run(_world.Arguments(parkDir: missing)).Line);
        Assert.Equal("parkDir refused: not a rooted path: rel", Run(_world.Arguments(parkDir: "rel")).Line);
        Assert.Equal("parkDir refused: not a rooted path: \"a b/c\"", Run(_world.Arguments(parkDir: "a b/c")).Line);
        Assert.Equal("parkDir refused: not a rooted path: \"a;b\"", Run(_world.Arguments(parkDir: "a;b")).Line);
        Assert.Equal("parkDir refused: not a rooted path: a\\b", Run(_world.Arguments(parkDir: "a\\b")).Line);
        Assert.Equal("parkDir refused: overlaps the state directory: " + _world.State, Run(_world.Arguments(parkDir: _world.State)).Line);
        _world.MakeRepository("[remote \"o\"]\n\turl = x\n");
        Answer remote = Run(_world.Arguments());
        Assert.Equal(ExitCode.Usage, remote.Code);
        Assert.Equal("parkDir refused: repository has a remote: " + _world.ParkDir, remote.Line);
    }

    // The refusal for an ancestor names the ancestor, not the directory of the park: the user cannot tell which one
    // it is otherwise.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_AnAncestorOthersCanChange_IsParkDirRefusedWithThePathOfTheAncestor()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        _world.SevenSteps();
        string top = Path.Combine(_world.Root, "top");
        string park = Path.Combine(top, "park");
        _ = Directory.CreateDirectory(park);
        UnixFileMode mode = File.GetUnixFileMode(top);
        File.SetUnixFileMode(top, mode | UnixFileMode.OtherWrite);
        try
        {
            Answer answer = Run(_world.Arguments(parkDir: park));

            Assert.Equal(ExitCode.Usage, answer.Code);
            Assert.Equal("parkDir refused: has an ancestor others can change: " + top, answer.Line);
        }
        finally
        {
            File.SetUnixFileMode(top, mode);
        }
    }

    [Theory]
    [MemberData(nameof(ParkDirGuardTests.OrdinaryRefusals), MemberType = typeof(ParkDirGuardTests))]
    [UnsupportedOSPlatform("windows")]
    public void Run_AnOrdinaryRefusalOfTheParkDir_LeavesTheWholeTreeByteIdentical(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _world.SevenSteps();
        string state = _world.Refuse(kind);
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(state: state));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.StartsWith("parkDir refused: ", answer.Line, StringComparison.Ordinal);
        Assert.EndsWith(": " + _world.ParkDir, answer.Line, StringComparison.Ordinal);
        Assert.Equal(before, _world.Snapshot());
    }

    // --- the baselines ---

    [Fact]
    public void Run_APictureOutsideTheOutDirectory_IsNotCopiedAndTheLineCountsNone()
    {
        _world.SevenSteps();
        string outside = Path.Combine(_world.Root, "outside");
        _ = Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "shot-7.png"), [1, 2, 3]);
        ReplaceShotPath(Path.Combine(outside, "shot-7.png"));

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" baselines=0 ", answer.Line, StringComparison.Ordinal);
        Assert.Equal(["SalesOrderSave.cs"], Names(_world.Pending));
    }

    [Fact]
    public void Run_APictureInTheStateDirectoryButNotInOut_IsNotCopied()
    {
        _world.SevenSteps();
        string picture = Path.Combine(_world.State, "storage-state.png");
        File.WriteAllBytes(picture, [1, 2, 3]);
        ReplaceShotPath(picture);

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Contains(" baselines=0 ", answer.Line, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
    }

    [Fact]
    public void Run_APathThatClimbsOutOfOutWithDotDot_IsNotCopied()
    {
        _world.SevenSteps();
        string secret = Path.Combine(_world.State, "secret.png");
        File.WriteAllBytes(secret, [9, 9, 9]);
        ReplaceShotPath(Path.Combine(_world.OutDirectory, "s", "..", "..", "secret.png"));

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Contains(" baselines=0 ", answer.Line, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_ASymbolicLinkInOutThatPointsOutside_IsNotCopied()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _world.SevenSteps();
        string secret = Path.Combine(_world.Root, "secret.png");
        File.WriteAllBytes(secret, [9, 9, 9]);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_world.PicturePath)!);
        _ = File.CreateSymbolicLink(_world.PicturePath, secret);

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" baselines=0 ", answer.Line, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Run_ADirectoryLinkInsideOutOrOutItselfALink_IsNotCopiedFrom()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _world.SevenSteps();
        string elsewhere = Path.Combine(_world.Root, "elsewhere");
        _ = Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, "shot-7.png"), [9, 9, 9]);
        _ = Directory.CreateDirectory(_world.OutDirectory);
        _ = Directory.CreateSymbolicLink(Path.Combine(_world.OutDirectory, "s"), elsewhere);

        Answer viaDirectory = Run(_world.Arguments(shots: [7]));
        Assert.Contains(" baselines=0 ", viaDirectory.Line, StringComparison.Ordinal);

        Directory.Delete(_world.OutDirectory, recursive: true);
        _ = Directory.CreateSymbolicLink(_world.OutDirectory, elsewhere);
        File.Delete(Path.Combine(_world.Pending, "SalesOrderSave.cs"));
        string linked = Path.Combine(elsewhere, "s", "shot-7.png");
        _ = Directory.CreateDirectory(Path.Combine(elsewhere, "s"));
        File.WriteAllBytes(linked, [9, 9, 9]);

        Answer viaOut = Run(_world.Arguments(shots: [7]));

        Assert.Contains(" baselines=0 ", viaOut.Line, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png")));
    }

    [Fact]
    public void Run_APictureThatIsEmptyTooLargeNotAPngMissingOrRelative_IsNotCopied()
    {
        _world.SevenSteps();
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_world.PicturePath)!);

        File.WriteAllBytes(_world.PicturePath, []);
        Assert.Contains(" baselines=0 ", Run(Again("a")).Line, StringComparison.Ordinal);

        using (FileStream big = new(_world.PicturePath, FileMode.Create))
        {
            big.SetLength((32L * 1024 * 1024) + 1);
        }

        Assert.Contains(" baselines=0 ", Run(Again("b")).Line, StringComparison.Ordinal);

        File.Delete(_world.PicturePath);
        Assert.Contains(" baselines=0 ", Run(Again("c")).Line, StringComparison.Ordinal);

        ReplaceShotPath("relative/shot-7.png");
        Assert.Contains(" baselines=0 ", Run(Again("d")).Line, StringComparison.Ordinal);

        string text = Path.Combine(_world.OutDirectory, "s", "shot.txt");
        File.WriteAllBytes(text, [1, 2, 3]);
        ReplaceShotPath(text);
        Assert.Contains(" baselines=0 ", Run(Again("e")).Line, StringComparison.Ordinal);

        Assert.All(Directory.GetFileSystemEntries(_world.Pending), entry => Assert.EndsWith(".cs", entry, StringComparison.Ordinal));
    }

    [Fact]
    public void Run_APictureThatIsNotMarked_IsNeverCopied()
    {
        _world.SevenSteps();
        _world.MakePicture([1, 2, 3]);

        Answer answer = Run(_world.Arguments());

        Assert.Contains(" baselines=0 ", answer.Line, StringComparison.Ordinal);
        Assert.Equal(["SalesOrderSave.cs"], Names(_world.Pending));
    }

    [Fact]
    public void Run_ABaselineThatIsAlreadyThere_IsRefusedAndNothingIsWritten()
    {
        _world.SevenSteps();
        _world.MakePicture([1, 2, 3]);
        _ = Directory.CreateDirectory(_world.Pending);
        string old = Path.Combine(_world.Pending, "SalesOrderSave.step7.verified.png");
        File.WriteAllBytes(old, [7, 7, 7]);

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal("exists: parked/pending/SalesOrderSave.step7.verified.png", answer.Line);
        Assert.Equal([7, 7, 7], File.ReadAllBytes(old));
        Assert.Equal([old], Directory.GetFileSystemEntries(_world.Pending));
    }

    [Fact]
    public void Run_TwoMarkedShots_GiveTwoBaselinesNamedByTheirSteps()
    {
        string first = Path.Combine(_world.OutDirectory, "s", "a.png");
        string second = Path.Combine(_world.OutDirectory, "s", "b.png");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        File.WriteAllBytes(first, [1]);
        File.WriteAllBytes(second, [2]);
        _world.Step("open", ["A"], "ok");
        _world.Step("shot", ["X"], "X", first + " 10x10 tokens=1");
        _world.Step("shot", ["Y"], "Y", second + " 10x10 tokens=1");

        Answer answer = Run(_world.Arguments(shots: [3, 2]));

        Assert.Contains(" steps=3 asserts=2 skipped=0 baselines=2 ", answer.Line, StringComparison.Ordinal);
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(_world.Pending, "SalesOrderSave.step2.verified.png")));
        Assert.Equal([2], File.ReadAllBytes(Path.Combine(_world.Pending, "SalesOrderSave.step3.verified.png")));
    }

    // --- nothing leaks, nothing else is written ---

    [Fact]
    public void Run_AfterAnyRun_TheOnlyNewFilesAreUnderPending_AndTheStateDirectoryIsUntouched()
    {
        _world.SevenSteps();
        _world.MakePicture([1, 2, 3]);
        File.WriteAllText(Path.Combine(_world.State, "storage-state.json"), "{\"cookies\":[\"SECRET-cookie\"]}");
        File.WriteAllText(Path.Combine(_world.State, "host.log"), "log SECRET-log");
        string[] stateBefore = TreeSnapshot.Take(_world.State);
        string[] before = _world.Snapshot();

        Answer answer = Run(_world.Arguments(shots: [7]));

        Assert.Equal(ExitCode.Ok, answer.Code);
        AssertOnlyNewFilesUnderPending(before);
        Assert.Equal(stateBefore, TreeSnapshot.Take(_world.State));
        Assert.DoesNotContain("storage-state", answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(_world.State, answer.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", Text(Path.Combine(_world.Pending, "SalesOrderSave.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Run_NoAnswerLineHoldsTheStorageStatePathOrJournalText()
    {
        const string Secret = "SECRET-journal-text";
        File.WriteAllText(Path.Combine(_world.State, "storage-state.json"), "{\"cookies\":[\"" + Secret + "\"]}");
        _world.Step("open", [Secret], Secret, Secret);
        _world.Step("act", [Secret], Secret, Secret, code: 5);
        List<Answer> answers =
        [
            Run(_world.Arguments(steps: "1-2")),
            Run(_world.Arguments(steps: "x;y")),
            Run(_world.Arguments(name: "bad name", steps: "1-1")),
            Run(_world.Arguments(trees: [1])),
            Run(_world.Arguments(shots: [1])),
            Run(_world.Arguments(journal: "x", journalPath: Path.Combine(_world.State, "journal", "missing.jsonl"))),
            Run(_world.Arguments(parkDir: _world.State)),
        ];

        foreach (Answer answer in answers)
        {
            Assert.Equal(ExitCode.Usage, answer.Code);
            Assert.DoesNotContain(Secret, answer.Line, StringComparison.Ordinal);
            Assert.DoesNotContain("storage-state", answer.Line, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', answer.Line);
        }
    }

    // --- the hostile journal, through the real writer of the host ---

    [Fact]
    public void Run_AHostileJournal_WritesOnlyAllowedLinesWithThePageOnlyInsideLiterals()
    {
        string[] hostile = [.. CSharpLiteralTests.Hostile.Where(text => IsWellFormed(text))];
        int count = 0;
        foreach (string text in hostile)
        {
            _world.Step("open", [text], text, text);
            _world.Step("set", [text, text], text, text);
            _world.Step("act", [text], text, text);
            _world.Step("get", [text], text, text);
            _world.Step("get", [text], text, PageText.Quote(text));
            _world.Step("net", [text, text], text, "1 match: POST " + PageText.Quote(text) + " 200 1 B " + text + "=" + PageText.Quote(text));
            _world.Step(text, [text], text, text);
            count += 7;
        }

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Matches(OkLine, answer.Line);
        string source = Text(Path.Combine(_world.Pending, "SalesOrderSave.cs"));
        string[] body = ParkedTestWriterTests.BodyOf(source, "SalesOrderSave");
        Assert.Equal(count - hostile.Length, body.Length);
        Assert.All(body, line => Assert.Matches(ParkedTestWriterTests.AllowedLine, line));
        Assert.Equal(
            ParkedTestWriterTests.Expected("SalesOrderSave", "\"lab\"", "\"lab\"", "1.2.3", [.. body.Select(line => line.TrimStart())]),
            source);
        Assert.All(source, unit => Assert.True(unit is '\n' or (>= ' ' and <= '~'), "a unit outside plain ASCII"));
        Assert.Contains($" skipped={hostile.Length} ", answer.Line, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_AHostileJournalWithAHostileOutOfListCommand_NeverEchoesIt()
    {
        _world.Step("open", ["A"], "ok");
        _world.Step("\"); System.IO.File.Delete(\"x", ["a"], "b", "c");
        _world.Step("open\n// x", ["a"], "b", "c");

        Answer answer = Run(_world.Arguments());

        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Contains(" steps=1 asserts=0 skipped=2 ", answer.Line, StringComparison.Ordinal);
        string source = Text(Path.Combine(_world.Pending, "SalesOrderSave.cs"));
        Assert.DoesNotContain("Delete", source, StringComparison.Ordinal);
        Assert.Equal(
            ParkedTestWriterTests.Expected("SalesOrderSave", "\"lab\"", "\"lab\"", "1.2.3", "await OpenAsync(\"A\"); // step 1 open"),
            source);
    }

    // --- helpers ---

    private static string[] Names(string directory) =>
        [.. Directory.GetFileSystemEntries(directory).Select(entry => Path.GetFileName(entry))];

    private static bool IsWellFormed(string text)
    {
        try
        {
            _ = _strict.GetBytes(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static ParkArguments NoParkDir(ParkArguments with)
    {
        return new()
        {
            Site = with.Site,
            ParkDir = null,
            StateDirectory = with.StateDirectory,
            JournalPath = with.JournalPath,
            Journal = with.Journal,
            Name = with.Name,
            Version = with.Version,
        };
    }

    // The same command line with another name, so that a file of a former run is never in the way.
    private ParkArguments Again(string suffix) => _world.Arguments(name: "Again" + suffix, shots: [7]);

    // Rewrites the journal so that the last step, the shot, answers with another picture path.
    private void ReplaceShotPath(string picturePath)
    {
        const string Start = "\"answer\":\"";
        const string End = " 100x50 tokens=12\"";
        string[] lines = File.ReadAllLines(_world.JournalPath);
        string shot = lines[^1];
        int from = shot.IndexOf(Start, StringComparison.Ordinal) + Start.Length;
        int to = shot.IndexOf(End, StringComparison.Ordinal);
        Assert.True(from > Start.Length && to > from, "the last line of the journal is not the shot of the seven steps");
        string escaped = System.Text.Json.JsonSerializer.Serialize(picturePath)[1..^1];
        lines[^1] = shot[..from] + escaped + shot[to..];
        // The journal ends its lines with "\n" alone on every OS (WriteAllLines writes "\r\n" on Windows).
        File.WriteAllText(_world.JournalPath, string.Join('\n', lines) + "\n");
    }

    // After a run the new entries are parked/, parked/pending/ and the files in it, and nothing else.
    private void AssertOnlyNewFilesUnderPending(string[] before)
    {
        string[] added = TreeSnapshot.NewPaths(before, _world.Snapshot());
        string parked = Path.Combine("park", "parked");
        Assert.All(added, path => Assert.StartsWith(parked, path, StringComparison.Ordinal));
        string[] files = [.. added.Where(path => File.Exists(Path.Combine(_world.Root, path)))];
        Assert.NotEmpty(files);
        Assert.All(files, path => Assert.Equal(Path.Combine(parked, "pending"), Path.GetDirectoryName(path)));
    }

    private sealed class FixedLayer(string category) : IParkLayer
    {
        public string? Category(string openTarget) => category;
    }
}
