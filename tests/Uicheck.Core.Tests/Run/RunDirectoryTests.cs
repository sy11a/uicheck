using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Park;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The run directories of a site: the name, the mode, and the sweep that deletes only what it made.
public sealed class RunDirectoryTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const long MB = 1024 * 1024;

    private static string State(TempDirectory temp)
    {
        string state = Path.Combine(temp.Path, "state");
        _ = Directory.CreateDirectory(state);
        return state;
    }

    // Makes a run directory of the name, with a sparse file of the size given.
    private static string Run(string state, string name, long bytes = 10)
    {
        string run = Path.Combine(RunDirectory.RunsDirectory(state), name);
        _ = Directory.CreateDirectory(RunDirectory.TracesDirectory(run));
        using FileStream file = new(Path.Combine(run, "dotnet.log"), FileMode.CreateNew);
        file.SetLength(bytes);
        return run;
    }

    private static string Name(int day, int number = 1) =>
        string.Create(CultureInfo.InvariantCulture, $"202601{day:D2}T000000Z-{number}");

    private static string Left(string state)
    {
        return string.Join(',', Directory.EnumerateFileSystemEntries(RunDirectory.RunsDirectory(state))
            .Select(entry => Path.GetFileName(entry))
            .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Paths_AreRunsInTheStateAndTracesInTheRun()
    {
        Assert.Equal(Path.Combine("s", "runs"), RunDirectory.RunsDirectory("s"));
        Assert.Equal(Path.Combine("r", "traces"), RunDirectory.TracesDirectory("r"));
    }

    [Fact]
    public void Create_NamesTheRunAfterTheUtcTimeAndOne()
    {
        using TempDirectory temp = new();
        string state = State(temp);

        string? run = RunDirectory.Create(state, new FixedTimeProvider());

        Assert.Equal(Path.Combine(state, "runs", "20260101T000000Z-1"), run);
        Assert.True(Directory.Exists(run));
        Assert.True(Directory.Exists(Path.Combine(run, "traces")));
        Assert.True(RunDirectory.IsRunName(Path.GetFileName(run)));
    }

    [Fact]
    public void Create_ALocalTime_IsNamedInUtc()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        AtTime clock = new(new DateTimeOffset(2026, 11, 13, 0, 30, 23, 789, TimeSpan.FromHours(1)));

        string? run = RunDirectory.Create(state, clock);

        Assert.Equal("20261112T233023Z-1", Path.GetFileName(run));
    }

    [Fact]
    public void Create_TwiceInOneSecond_TakesTheNextNumber()
    {
        using TempDirectory temp = new();
        string state = State(temp);

        string? first = RunDirectory.Create(state, new FixedTimeProvider());
        string? second = RunDirectory.Create(state, new FixedTimeProvider());

        Assert.Equal("20260101T000000Z-1", Path.GetFileName(first));
        Assert.Equal("20260101T000000Z-2", Path.GetFileName(second));
    }

    [Fact]
    public void Create_AFileOrALinkOfTheName_IsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string state = State(temp);
        string runs = Path.Combine(state, "runs");
        _ = Directory.CreateDirectory(runs);
        File.WriteAllText(Path.Combine(runs, "20260101T000000Z-1"), "x");
        _ = Directory.CreateSymbolicLink(Path.Combine(runs, "20260101T000000Z-2"), Path.Combine(temp.Path, "missing"));

        string? run = RunDirectory.Create(state, new FixedTimeProvider());

        Assert.Equal("20260101T000000Z-3", Path.GetFileName(run));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "missing")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Create_OnUnix_MakesEveryDirectoryForTheUserAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using TempDirectory temp = new();
        string state = State(temp);
        string runs = Path.Combine(state, "runs");
        _ = Directory.CreateDirectory(runs);
        File.SetUnixFileMode(runs, OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        string run = RunDirectory.Create(state, new FixedTimeProvider())!;

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(runs));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(run));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(RunDirectory.TracesDirectory(run)));
    }

    [Fact]
    public void Create_RunsAsALink_IsNullAndMakesNothingThere()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string state = State(temp);
        string elsewhere = Path.Combine(temp.Path, "elsewhere");
        _ = Directory.CreateDirectory(elsewhere);
        _ = Directory.CreateSymbolicLink(Path.Combine(state, "runs"), elsewhere);

        Assert.Null(RunDirectory.Create(state, new FixedTimeProvider()));
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    [Fact]
    public void Create_RunsAsAFile_IsNull()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        File.WriteAllText(Path.Combine(state, "runs"), "x");

        Assert.Null(RunDirectory.Create(state, new FixedTimeProvider()));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Create_AStateWhereNothingCanBeMade_IsNull()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        Assert.SkipWhen(Environment.UserName is "root", "root writes anywhere");
        using TempDirectory temp = new();
        string state = State(temp);
        File.SetUnixFileMode(state, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.Null(RunDirectory.Create(state, new FixedTimeProvider()));
        }
        finally
        {
            File.SetUnixFileMode(state, OwnerOnly);
        }
    }

    [Theory]
    [InlineData("20260101T000000Z-1")]
    [InlineData("20260101T235959Z-9999")]
    [InlineData("20240229T120000Z-10")]
    public void IsRunName_TheNamesOfCreate_AreRunNames(string name) => Assert.True(RunDirectory.IsRunName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("runs")]
    [InlineData("20260101T000000Z-0")]
    [InlineData("20260101T000000Z-01")]
    [InlineData("20260101T000000Z-10000")]
    [InlineData("20260101T000000Z-")]
    [InlineData("20260101T000000Z1")]
    [InlineData("20260101T000000-1")]
    [InlineData("20260101t000000Z-1")]
    [InlineData("20261301T000000Z-1")]
    [InlineData("20250229T000000Z-1")]
    [InlineData("20260101T240000Z-1")]
    [InlineData("20260101T000000Z-1a")]
    [InlineData("20260101T000000Z-+1")]
    [InlineData("20260101T000000Z--1")]
    [InlineData("20260101T000000Z-1 ")]
    [InlineData(" 20260101T000000Z-1")]
    [InlineData("20260101T000000Z-١")]
    [InlineData("2026010１T000000Z-1")]
    [InlineData("../20260101T000000Z-1")]
    public void IsRunName_AnyOtherName_IsNoRunName(string? name) => Assert.False(RunDirectory.IsRunName(name));

    [Fact]
    public void Sweep_KeepsTheNewestFive()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        for (int day = 1; day <= 8; day++)
        {
            _ = Run(state, Name(day));
        }

        RunDirectory.Sweep(state);

        Assert.Equal(string.Join(',', Enumerable.Range(4, 5).Select(day => Name(day))), Left(state));
    }

    [Fact]
    public void Sweep_OrdersTheNumbersOfOneSecondAsNumbers()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        for (int number = 1; number <= 11; number++)
        {
            _ = Run(state, Name(1, number));
        }

        RunDirectory.Sweep(state);

        Assert.Equal("20260101T000000Z-10,20260101T000000Z-11,20260101T000000Z-7,20260101T000000Z-8,20260101T000000Z-9", Left(state));
    }

    [Fact]
    public void Sweep_FiveOrFewer_DeletesNothing()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        for (int day = 1; day <= 5; day++)
        {
            _ = Run(state, Name(day));
        }

        RunDirectory.Sweep(state);

        Assert.Equal(5, Left(state).Split(',').Length);
    }

    [Fact]
    public void Sweep_KeepsAtMost500MBCountedFromTheNewest()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        _ = Run(state, Name(5), 300 * MB);
        _ = Run(state, Name(4), 150 * MB);
        _ = Run(state, Name(3), 100 * MB);
        _ = Run(state, Name(2), 1);
        _ = Run(state, Name(1), 1);

        RunDirectory.Sweep(state);

        Assert.Equal(Name(4) + "," + Name(5), Left(state));
    }

    [Fact]
    public void Sweep_ExactlyTheBytesOfTheCap_AreKept()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        _ = Run(state, Name(2), 250 * MB);
        _ = Run(state, Name(1), 250 * MB);

        RunDirectory.Sweep(state);

        Assert.Equal(Name(1) + "," + Name(2), Left(state));
    }

    [Fact]
    public void Sweep_TheNewest_IsAlwaysKeptEvenOverTheCap()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        _ = Run(state, Name(3), 600 * MB);
        _ = Run(state, Name(2), 1);
        _ = Run(state, Name(1), 1);

        RunDirectory.Sweep(state);

        Assert.Equal(Name(3), Left(state));
    }

    [Fact]
    public void Sweep_ALinkInARun_CountsNoBytesAndItsTargetSurvives()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string state = State(temp);
        string big = Path.Combine(temp.Path, "big.bin");
        using (FileStream file = new(big, FileMode.CreateNew))
        {
            file.SetLength(600 * MB);
        }

        for (int day = 1; day <= 6; day++)
        {
            _ = Run(state, Name(day));
        }

        string runs = RunDirectory.RunsDirectory(state);
        _ = File.CreateSymbolicLink(Path.Combine(runs, Name(6), "traces", "big.zip"), big);
        _ = File.CreateSymbolicLink(Path.Combine(runs, Name(1), "traces", "big.zip"), big);

        RunDirectory.Sweep(state);

        Assert.Equal(string.Join(',', Enumerable.Range(2, 5).Select(day => Name(day))), Left(state));
        Assert.Equal(600 * MB, new FileInfo(big).Length);
    }

    [Fact]
    public void Sweep_NeverDeletesAForeignNameAFileOrALink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string state = State(temp);
        for (int day = 10; day <= 16; day++)
        {
            _ = Run(state, Name(day));
        }

        string runs = RunDirectory.RunsDirectory(state);
        _ = Directory.CreateDirectory(Path.Combine(runs, "notes"));
        _ = Directory.CreateDirectory(Path.Combine(runs, "20250101T000000Z-01"));
        _ = Directory.CreateDirectory(Path.Combine(runs, "20250101T000000Z-1.bak"));
        File.WriteAllText(Path.Combine(runs, "20250101T000000Z-2"), "a file of a run name");
        string outside = Path.Combine(temp.Path, "outside");
        _ = Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        _ = Directory.CreateSymbolicLink(Path.Combine(runs, "20250101T000000Z-3"), outside);

        RunDirectory.Sweep(state);

        string expected = "20250101T000000Z-01,20250101T000000Z-1.bak,20250101T000000Z-2,20250101T000000Z-3,"
            + string.Join(',', Enumerable.Range(12, 5).Select(day => Name(day))) + ",notes";
        Assert.Equal(expected, Left(state));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(outside, "keep.txt")));
        Assert.NotNull(new DirectoryInfo(Path.Combine(runs, "20250101T000000Z-3")).LinkTarget);
    }

    [Fact]
    public void Sweep_RunsAsALink_DeletesNothingThroughIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        using TempDirectory temp = new();
        string state = State(temp);
        string elsewhere = Path.Combine(temp.Path, "elsewhere");
        for (int day = 1; day <= 7; day++)
        {
            _ = Directory.CreateDirectory(Path.Combine(elsewhere, Name(day)));
        }

        _ = Directory.CreateSymbolicLink(Path.Combine(state, "runs"), elsewhere);

        RunDirectory.Sweep(state);

        Assert.Equal(7, Directory.GetDirectories(elsewhere).Length);
    }

    [Fact]
    public void Sweep_NoRunsDirectory_DoesNothing()
    {
        using TempDirectory temp = new();
        string state = State(temp);

        RunDirectory.Sweep(state);

        Assert.False(Directory.Exists(RunDirectory.RunsDirectory(state)));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Sweep_AnUndeletableRun_IsLeftAndTheSweepGoesOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using TempDirectory temp = new();
        string state = State(temp);
        for (int day = 1; day <= 8; day++)
        {
            _ = Run(state, Name(day));
        }

        string locked = Path.Combine(RunDirectory.RunsDirectory(state), Name(2), "traces");
        File.WriteAllText(Path.Combine(locked, "t.zip"), "x");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            RunDirectory.Sweep(state);

            string left = Left(state);
            Assert.DoesNotContain(Name(1), left, StringComparison.Ordinal);
            Assert.DoesNotContain(Name(3), left, StringComparison.Ordinal);
            Assert.Contains(Name(8), left, StringComparison.Ordinal);
            if (Environment.UserName is not "root")
            {
                Assert.Contains(Name(2), left, StringComparison.Ordinal);
            }
        }
        finally
        {
            if (Directory.Exists(locked))
            {
                File.SetUnixFileMode(locked, OwnerOnly);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sweep_TheCurrentRun_IsNeverDeletedEvenWhenOlderRunsCarryLaterTimesAndItIsOverTheCap(bool trailingSeparator)
    {
        using TempDirectory temp = new();
        string state = State(temp);
        string current = Run(state, Name(1), 600 * MB);
        for (int day = 2; day <= 8; day++)
        {
            _ = Run(state, Name(day));
        }

        RunDirectory.Sweep(state, trailingSeparator ? current + Path.DirectorySeparatorChar : current);

        Assert.Equal(Name(1) + "," + string.Join(',', Enumerable.Range(4, 5).Select(day => Name(day))), Left(state));
    }

    [Fact]
    public void Sweep_WithACurrentRun_DeletesBuildTmpLiveAndHomeOfTheKeptRunsButNothingOfTheCurrent()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        string[] runs = [Run(state, Name(1)), Run(state, Name(2)), Run(state, Name(3))];
        foreach (string run in runs)
        {
            foreach (string transient in new[] { "build", "tmp", "live", "home" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(run, transient, "deep")).FullName;
                File.WriteAllText(Path.Combine(folder, "f"), transient);
            }

            File.WriteAllText(Path.Combine(run, "SO301000.trx"), "trx");
            File.WriteAllText(Path.Combine(RunDirectory.TracesDirectory(run), "t.zip"), "zip");
        }

        RunDirectory.Sweep(state, runs[2]);

        Assert.Equal(Name(1) + "," + Name(2) + "," + Name(3), Left(state));
        foreach (string run in runs[..2])
        {
            Assert.Equal(["SO301000.trx", "dotnet.log", "traces"], Entries(run));
            Assert.Equal(["t.zip"], Entries(RunDirectory.TracesDirectory(run)));
        }

        Assert.Equal(["SO301000.trx", "build", "dotnet.log", "home", "live", "tmp", "traces"], Entries(runs[2]));
        Assert.True(File.Exists(Path.Combine(runs[2], "build", "deep", "f")));
    }

    [Fact]
    public void Sweep_WithoutACurrentRun_LeavesTheFoldersOfTheKeptRuns()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        string run = Run(state, Name(1));
        _ = Directory.CreateDirectory(Path.Combine(run, "build"));

        RunDirectory.Sweep(state);

        Assert.True(Directory.Exists(Path.Combine(run, "build")));
    }

    [Fact]
    public void Sweep_ATransientFolderOfAKeptRunThatIsALink_IsNeverFollowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link of Unix");
        using TempDirectory temp = new();
        string state = State(temp);
        string outside = Directory.CreateDirectory(Path.Combine(temp.Path, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep"), "keep");
        string old = Run(state, Name(1));
        string current = Run(state, Name(2));
        foreach (string transient in new[] { "build", "tmp", "live", "home" })
        {
            _ = Directory.CreateSymbolicLink(Path.Combine(old, transient), outside);
        }

        RunDirectory.Sweep(state, current);

        Assert.True(File.Exists(Path.Combine(outside, "keep")));
        Assert.Equal(Name(1) + "," + Name(2), Left(state));
    }

    // ---- the attachment folders of the test platform (named by a GUID) ----

    private const string GuidOne = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
    private const string GuidTwo = "7C9E6679-7425-40DE-944B-E07FC1F90AE7";
    private const string GuidDeep = "16fd2706-8baf-433b-82eb-8c7fada847da";

    // A run with a GUID folder (with content) right in it, in either case of hex, and what is not one: a folder of
    // another name, a GUID of another form, a GUID file, a GUID folder deeper down.
    private static string RunWithCollectorFolders(string state, string name)
    {
        string run = Run(state, name);
        foreach (string guid in new[] { GuidOne, GuidTwo })
        {
            string folder = Directory.CreateDirectory(Path.Combine(run, guid, "In")).FullName;
            File.WriteAllText(Path.Combine(folder, "Sequence_1.xml"), "<sequence/>");
        }

        _ = Directory.CreateDirectory(Path.Combine(run, "other"));
        _ = Directory.CreateDirectory(Path.Combine(run, "{" + GuidDeep + "}"));
        _ = Directory.CreateDirectory(Path.Combine(run, GuidDeep.Replace("-", string.Empty, StringComparison.Ordinal)));
        File.WriteAllText(Path.Combine(run, "0e984725-c51c-4bf4-9960-e1c80e27aba0"), "file");
        _ = Directory.CreateDirectory(Path.Combine(RunDirectory.TracesDirectory(run), GuidDeep));
        _ = Directory.CreateDirectory(Path.Combine(run, "other", GuidDeep));
        return run;
    }

    [Fact]
    public void CollectorDirectories_AGuidFolderRightInTheRun_IsListedAndNothingElse()
    {
        using TempDirectory temp = new();
        string run = RunWithCollectorFolders(State(temp), Name(1));

        IReadOnlyList<string> found = RunDirectory.CollectorDirectories(run);

        Assert.Equal(
            [Path.Combine(run, GuidOne), Path.Combine(run, GuidTwo)],
            found.Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
    }

    [Fact]
    public void CollectorDirectories_NoRunDirectory_IsEmpty()
    {
        using TempDirectory temp = new();

        Assert.Empty(RunDirectory.CollectorDirectories(Path.Combine(temp.Path, "missing")));
    }

    [Fact]
    public void CollectorDirectories_AGuidLinkOrARunThatIsALink_IsNotListed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link of Unix");
        using TempDirectory temp = new();
        string state = State(temp);
        string outside = Directory.CreateDirectory(Path.Combine(temp.Path, "outside", GuidDeep)).FullName;
        string run = Run(state, Name(1));
        _ = Directory.CreateSymbolicLink(Path.Combine(run, GuidOne), outside);
        string linkedRun = Path.Combine(temp.Path, "linked-run");
        _ = Directory.CreateSymbolicLink(linkedRun, Path.GetDirectoryName(outside)!);

        Assert.Empty(RunDirectory.CollectorDirectories(run));
        Assert.Empty(RunDirectory.CollectorDirectories(linkedRun));
    }

    [Fact]
    public void Sweep_WithACurrentRun_DeletesTheGuidFoldersOfTheKeptRunsButNothingElseAndNothingOfTheCurrent()
    {
        using TempDirectory temp = new();
        string state = State(temp);
        string old = RunWithCollectorFolders(state, Name(1));
        string current = RunWithCollectorFolders(state, Name(2));
        string[] before = Entries(current);

        RunDirectory.Sweep(state, current);

        Assert.Equal(Name(1) + "," + Name(2), Left(state));
        Assert.Equal(
            ["0e984725-c51c-4bf4-9960-e1c80e27aba0", "16fd27068baf433b82eb8c7fada847da", "dotnet.log", "other", "traces", "{" + GuidDeep + "}"],
            Entries(old));
        Assert.Equal([GuidDeep], Entries(RunDirectory.TracesDirectory(old)));
        Assert.Equal([GuidDeep], Entries(Path.Combine(old, "other")));
        Assert.Equal(before, Entries(current));
        Assert.True(File.Exists(Path.Combine(current, GuidOne, "In", "Sequence_1.xml")));
    }

    [Fact]
    public void Sweep_AGuidLinkInAKeptRun_IsNeverFollowedNorDeleted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link of Unix");
        using TempDirectory temp = new();
        string state = State(temp);
        string outside = Directory.CreateDirectory(Path.Combine(temp.Path, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep"), "keep");
        string old = Run(state, Name(1));
        string current = Run(state, Name(2));
        _ = Directory.CreateSymbolicLink(Path.Combine(old, GuidOne), outside);

        RunDirectory.Sweep(state, current);

        Assert.True(File.Exists(Path.Combine(outside, "keep")));
        Assert.NotNull(new DirectoryInfo(Path.Combine(old, GuidOne)).LinkTarget);
        Assert.Equal(Name(1) + "," + Name(2), Left(state));
    }

    private static string[] Entries(string directory) =>
        [.. Directory.EnumerateFileSystemEntries(directory).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];

    // A clock that always says the instant given.
    private sealed class AtTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    // ---- the name of a trace and the place of the trace directory (the trace switch) ----

    [Theory]
    [InlineData("A", "AAsync", "A.AAsync.zip")]
    [InlineData("SO301000", "SO301000Async", "SO301000.SO301000Async.zip")]
    [InlineData("Order_1", "Order_1Async", "Order_1.Order_1Async.zip")]
    [InlineData("z9", "z9Async", "z9.z9Async.zip")]
    public void TraceFileName_AClassOfTheRuleAndItsMethod_IsClassDotMethodZip(string className, string method, string expected) =>
        Assert.Equal(expected, RunDirectory.TraceFileName(className, method));

    [Fact]
    public void TraceFileName_TheLongestClassName_IsTaken()
    {
        // The longest class name the rule takes: a letter and 63 more.
        string longest = "A" + new string('b', 63);

        Assert.Equal(longest + "." + longest + "Async.zip", RunDirectory.TraceFileName(longest, longest + "Async"));
        Assert.Null(RunDirectory.TraceFileName(longest + "c", longest + "cAsync"));
    }

    // A class outside the rule has no trace, whatever the method: no path piece, no dot, no leading digit or
    // underscore, no letter outside ASCII, nothing empty.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1A")]
    [InlineData("_A")]
    [InlineData("A-B")]
    [InlineData("A.B")]
    [InlineData("A B")]
    [InlineData("../A")]
    [InlineData("a/b")]
    [InlineData("A\\B")]
    [InlineData("..")]
    [InlineData("Ärger")]
    public void TraceFileName_AClassOutsideTheRule_IsNull(string? className) =>
        Assert.Null(RunDirectory.TraceFileName(className, className + "Async"));

    // The method must be exactly <Class>Async: any other method of the class has no trace.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("Async")]
    [InlineData("aAsync")]
    [InlineData("AASYNC")]
    [InlineData("Aasync")]
    [InlineData("AAsync ")]
    [InlineData(" AAsync")]
    [InlineData("AAsync2")]
    [InlineData("BAsync")]
    [InlineData("AAsync.zip")]
    [InlineData("A.AAsync")]
    [InlineData("AAsync/../x")]
    public void TraceFileName_AMethodThatIsNotClassAsync_IsNull(string? method) =>
        Assert.Null(RunDirectory.TraceFileName("A", method));

    // The trace directory lies strictly below the state directory: a parent, the state directory itself, a sibling
    // whose name starts with the name of the state directory and a path that climbs out with .. are not below.
    [Theory]
    [InlineData("/s/a/t", "/s/a", true)]
    [InlineData("/s/a/runs/r/traces", "/s/a", true)]
    [InlineData("/s/a/t/", "/s/a", true)]
    [InlineData("/s/a/t", "/s/a/", true)]
    [InlineData("/s/a/t/../u", "/s/a", true)]
    [InlineData("/s/a/./t", "/s/a", true)]
    [InlineData("/s/a", "/s/a", false)]
    [InlineData("/s/a/", "/s/a", false)]
    [InlineData("/s/a", "/s/a/", false)]
    [InlineData("/s/a/.", "/s/a", false)]
    [InlineData("/s/a/t/..", "/s/a", false)]
    [InlineData("/s", "/s/a", false)]
    [InlineData("/", "/s/a", false)]
    [InlineData("/x/y", "/s/a", false)]
    [InlineData("/s/b/t", "/s/a", false)]
    [InlineData("/s/a/../b", "/s/a", false)]
    [InlineData("/s/a/../a2/t", "/s/a", false)]
    [InlineData("/s/a/t/../../b", "/s/a", false)]
    [InlineData("/s/ab", "/s/a", false)]
    [InlineData("/s/ab/t", "/s/a", false)]
    [InlineData("/s/a.t", "/s/a", false)]
    [InlineData("/s/a-t/x", "/s/a", false)]
    public void IsBelowState_TellsAWholePathBelowTheStateDirectory(string directory, string state, bool below) =>
        Assert.Equal(below, RunDirectory.IsBelowState(directory, state));

    // Linux compares the names with their case: a directory in another case is another directory, not below. Where
    // the names compare without case (Windows) it is below.
    [Theory]
    [InlineData("/s/A/t", "/s/a")]
    [InlineData("/S/a/t", "/s/a")]
    [InlineData("/s/a/t", "/s/A")]
    public void IsBelowState_AnotherCase_IsBelowOnlyWhereNamesIgnoreCase(string directory, string state) =>
        Assert.Equal(OperatingSystem.IsWindows(), RunDirectory.IsBelowState(directory, state));

    // A directory below the state directory of the disk, as a real path (the look is textual: nothing need exist).
    [Fact]
    public void IsBelowState_RealTempPaths_AreComparedWhole()
    {
        using TempDirectory temp = new();
        string state = State(temp);

        Assert.True(RunDirectory.IsBelowState(RunDirectory.TracesDirectory(Path.Combine(RunDirectory.RunsDirectory(state), "r")), state));
        Assert.False(RunDirectory.IsBelowState(state, state));
        Assert.False(RunDirectory.IsBelowState(temp.Path, state));
        Assert.False(RunDirectory.IsBelowState(state + "x", state));
        Assert.False(RunDirectory.IsBelowState(Path.Combine(state, "..", "other"), state));
    }

    [Fact]
    public void IsBelowState_ANullPath_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(() => RunDirectory.IsBelowState(null!, "/s"));
        _ = Assert.Throws<ArgumentNullException>(() => RunDirectory.IsBelowState("/s/a", null!));
    }
}
