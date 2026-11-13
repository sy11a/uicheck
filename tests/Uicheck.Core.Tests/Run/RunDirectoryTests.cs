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
            .Select(entry => Path.GetFileName(entry)!)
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

    // A clock that always says the instant given.
    private sealed class AtTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
