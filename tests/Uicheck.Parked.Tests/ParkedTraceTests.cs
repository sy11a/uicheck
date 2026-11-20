using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Uicheck.Parked.Tests;

// The trace switch of a parked test (M3) with a real browser on the lab fixture, through the NUnit lifecycle of the
// bases: a failed test keeps <Class>.<Class>Async.zip (0600) in the trace directory, any other outcome keeps nothing,
// and no line holds the directory or the zip. A failed test is the get helper with a wrong expectation; its result is
// the one the tear-down reads (TestContext.CurrentContext.Result of the NUnit test scope).
[Collection(ParkedSerial.Name)]
public sealed class ParkedTraceTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Variable = "UICHECK_TRACE_DIR";

    private const string ZipName = "ParkedTraceLab.ParkedTraceLabAsync.zip";

    private const string Wrong = "p\"not the text\"";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // The run of the trace directory, a run name as uicheck run makes one (the only trace directory that passes is
    // <state>/runs/<run>/traces); a recognisable name: no line and no entry of a zip may hold it.
    private const string RunName = "20261113T120000Z-7351";

    private readonly ParkedWorld _world = fixture.World;

    private string State => _world.Lab.StatePath;

    private string Run => Path.Combine(State, "runs", RunName);

    // The live directory of the trace directory of TraceDirectory: beside it, in the run directory.
    private string Live => Path.Combine(Run, "live");

    // One run of a test method of a parked test; the look runs after the method, before the tear-downs.
    private async Task<(string? Line, int FailCount, string Output)> RunAsync(
        Uicheck.Testing.ParkedTest test,
        string method,
        Func<Task> body,
        string? traceDirectory,
        Action? beforeTearDown = null)
    {
        using ParkedEnv env = _world.Use();
        _ = env.Set(Variable, traceDirectory);
        using NUnitTestScope scope = new(test.GetType(), method);
        string? line = null;
        int failCount;
        try
        {
            await NUnitLifecycle.SetUpAsync(test);
            await body();
        }
        catch (NUnit.Framework.AssertionException failure)
        {
            line = failure.Message;
        }
        finally
        {
            failCount = NUnitTestScope.FailCount;
            beforeTearDown?.Invoke();
            await NUnitLifecycle.TearDownAsync(test);
        }

        // The tear-down never changes the result of the test, nor its message.
        Assert.Equal(failCount, NUnitTestScope.FailCount);
        if (line is not null)
        {
            Assert.Equal(line, scope.Message);
        }

        return (line, failCount, scope.Output);
    }

    // An empty traces/ of the run, owner-only, as uicheck run makes it (runs/ and the run directory owner-only too);
    // the live directory beside it stays from one test to the next, as the browser of the process keeps it.
    [UnsupportedOSPlatform("windows")]
    private string TraceDirectory()
    {
        string directory = Uicheck.Core.Run.RunDirectory.TracesDirectory(Run);
        Assert.True(Uicheck.Core.Run.RunDirectory.IsRunName(RunName));
        _ = Directory.CreateDirectory(Uicheck.Core.Run.RunDirectory.RunsDirectory(State), OwnerOnly);
        _ = Directory.CreateDirectory(Run, OwnerOnly);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        return Directory.CreateDirectory(directory, OwnerOnly).FullName;
    }

    private string[] Zips() =>
        [.. Directory.EnumerateFiles(State, "*.zip", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

    // What lies in the state directory under a live directory or a runs directory.
    private string[] LiveAndRuns()
    {
        return
        [
            .. ParkedSandbox.Listing(State)
                .Where(entry => entry.StartsWith("live", StringComparison.Ordinal) || entry.StartsWith("runs", StringComparison.Ordinal)),
        ];
    }

    // The files of a live trace (<name>.trace, <name>.network, resources/...) in the folders Playwright makes in the
    // temp directory of the process for the artifacts of a browser, its default tracesDir. Folders that go away
    // while they are listed, or that are not the user's, are passed over.
    private static string[] ArtifactTraceFiles()
    {
        return
        [
            .. Directory.EnumerateDirectories(Path.GetTempPath(), "playwright-artifacts-*")
                .SelectMany(folder => TraceFilesIn(folder))
                .Order(StringComparer.Ordinal),
        ];
    }

    // The files of a live trace in one artifact folder; none when the browser of the folder closed while it was listed.
    private static string[] TraceFilesIn(string folder)
    {
        EnumerationOptions options = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };
        try
        {
            return [.. Directory.EnumerateFiles(folder, "*", options).Where(file => IsTraceFile(file))];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsTraceFile(string path)
    {
        return path.EndsWith(".trace", StringComparison.Ordinal) || path.EndsWith(".network", StringComparison.Ordinal)
            || path.Contains(Path.DirectorySeparatorChar + "resources" + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    // The files of the live directory, relative to it; none when it is missing.
    private string[] LiveFiles()
    {
        if (!Directory.Exists(Live))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFiles(Live, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Live, path))
                .Order(StringComparer.Ordinal),
        ];
    }

    private static void AssertNoPath(string? text)
    {
        Assert.NotNull(text);
        Assert.DoesNotContain(RunName, text, StringComparison.Ordinal);
        Assert.DoesNotContain("runs", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".zip", text, StringComparison.Ordinal);
        Assert.DoesNotContain("uct-", text, StringComparison.Ordinal);
        Assert.DoesNotContain("trace", text, StringComparison.Ordinal);
    }

    // The names of the entries of a zip; it throws when the file is no zip. Nothing of the content is read.
    private static string[] Entries(string zip)
    {
        using ZipArchive archive = ZipFile.OpenRead(zip);
        return [.. archive.Entries.Select(entry => entry.FullName)];
    }

    // Whether any entry of the zip holds the bytes of the value. Nothing of the content leaves this method.
    private static bool AnyEntryHolds(string zip, string value)
    {
        byte[] needle = Encoding.UTF8.GetBytes(value);
        using ZipArchive archive = ZipFile.OpenRead(zip);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            using Stream stream = entry.Open();
            using MemoryStream bytes = new();
            stream.CopyTo(bytes);
            ReadOnlySpan<byte> content = bytes.GetBuffer().AsSpan(0, (int)bytes.Length);
            if (content.IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    // The values of the cookies of the login state of the lab.
    private string[] CookieValues()
    {
        using JsonDocument state = JsonDocument.Parse(File.ReadAllText(Path.Combine(State, "storage-state.json")));
        return
        [
            .. state.RootElement.GetProperty("cookies").EnumerateArray()
                .Select(cookie => cookie.GetProperty("value").GetString() ?? string.Empty)
                .Where(value => value.Length >= 8),
        ];
    }

    // Without the variable a failed test leaves no trace: no zip anywhere under the state directory, nothing said.
    [Fact]
    public async Task Unset_AFailedTest_LeavesNoZipAnywhereUnderTheStateDirectoryAsync()
    {
        string[] before = Zips();
        string[] liveAndRuns = LiveAndRuns();

        ParkedTraceLab test = new();
        (string? line, int failCount, string output) = await RunAsync(test, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await test.ParkedTraceLabAsync(Wrong), traceDirectory: null);

        AssertNoPath(line);
        Assert.Equal(1, failCount);
        Assert.Empty(before);
        Assert.Empty(Zips());
        Assert.Equal(string.Empty, output);

        // Nothing of a live trace either: no live directory or runs directory is made or written to.
        Assert.Equal(liveAndRuns, LiveAndRuns());
    }

    // The live trace of a failed test (its .trace, its .network with the cookies, its resources/) is written under
    // <run>/live, the directory beside the trace directory, made for the user alone, and stays there after the
    // tear-down; while the trace runs, no file of a live trace comes in the artifact folders of Playwright in the temp
    // directory of the process (they go with the browser, so they are looked at before the tear-down).
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_AFailedTest_WritesTheLiveTraceUnderTheRunAndNoneInTheTempDirectoryAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string directory = TraceDirectory();
        string[] liveBefore = LiveFiles();
        string[] tempBefore = ArtifactTraceFiles();
        string[] tempDuring = [];
        string[] liveDuring = [];
        ParkedTraceLab test = new();
        try
        {
            (string? line, int failCount, string output) = await RunAsync(
                test,
                nameof(ParkedTraceLab.ParkedTraceLabAsync),
                async () => await test.ParkedTraceLabAsync(Wrong),
                directory,
                () =>
                {
                    tempDuring = ArtifactTraceFiles();
                    liveDuring = LiveFiles();
                });

            Assert.Equal(1, failCount);
            AssertNoPath(line);
            Assert.Equal(string.Empty, output);
            Assert.Empty(tempDuring.Except(tempBefore, StringComparer.Ordinal));
            Assert.Empty(ArtifactTraceFiles().Except(tempBefore, StringComparer.Ordinal));

            // The trace of the test, not the one that proved the browser: a .trace and a .network of one name.
            string[] fresh = [.. LiveFiles().Except(liveBefore, StringComparer.Ordinal)];
            string[] traces =
            [
                .. fresh.Where(file => file.EndsWith(".trace", StringComparison.Ordinal) && !file.StartsWith("probe-", StringComparison.Ordinal)),
            ];
            string trace = Assert.Single(traces);
            Assert.Contains(Path.ChangeExtension(trace, ".network"), fresh, StringComparer.Ordinal);
            Assert.Contains(trace, liveDuring, StringComparer.Ordinal);
            // The resources are named by their content: those of an earlier trace of the same page are there already.
            Assert.Contains(LiveFiles(), file => file.StartsWith("resources" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Assert.Equal(OwnerOnly, File.GetUnixFileMode(Live));
            Assert.Null(new DirectoryInfo(Live).LinkTarget);

            // What the live trace holds of the login: a cookie value of the login state is in its .network.
            byte[] network = await File.ReadAllBytesAsync(Path.Combine(Live, Path.ChangeExtension(trace, ".network")), TestContext.Current.CancellationToken);
            Assert.Contains(CookieValues(), cookie => network.AsSpan().IndexOf(Encoding.UTF8.GetBytes(cookie)) >= 0);

            // The zip of the failed test is written all the same.
            Assert.Equal([Path.Combine(directory, ZipName)], Directory.GetFileSystemEntries(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // A failed test whose zip would have no name of the rule: a method that is not <Class>Async, or a class that is a
    // device name of Windows (Con, Lpt9: of the name rule otherwise). The test keeps its own result and line, its
    // output gains only the words "trace not written", and no zip is written.
    [Theory]
    [InlineData("off-the-rule")]
    [InlineData(nameof(ParkedTraceLab.Con))]
    [InlineData(nameof(ParkedTraceLab.Lpt9))]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_AFailedTestOffTheNameOrADeviceName_SaysTraceNotWrittenAndKeepsItsLineAsync(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        (Uicheck.Testing.ParkedTest test, string method, Func<Task> body) = kind switch
        {
            nameof(ParkedTraceLab.Con) =>
                Case(new ParkedTraceLab.Con(), nameof(ParkedTraceLab.Con.ConAsync), async t => await t.ConAsync()),
            nameof(ParkedTraceLab.Lpt9) =>
                Case(new ParkedTraceLab.Lpt9(), nameof(ParkedTraceLab.Lpt9.Lpt9Async), async t => await t.Lpt9Async()),
            _ => Case(new ParkedTraceLab(), nameof(ParkedTraceLab.OffTheRuleAsync), async t => await t.OffTheRuleAsync()),
        };
        string directory = TraceDirectory();
        try
        {
            (string? line, int failCount, string output) = await RunAsync(test, method, body, directory);

            Assert.Equal(1, failCount);
            Assert.Equal(ParkedTraceLab.Own, line);
            Assert.Equal("trace not written", output.TrimEnd());
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
            Assert.Empty(Zips());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        static (Uicheck.Testing.ParkedTest, string, Func<Task>) Case<T>(T test, string method, Func<T, Task> run)
            where T : Uicheck.Testing.ParkedTest => (test, method, async () => await run(test));
    }

    // The control of the device names: the name rule alone gives Con and Lpt9 a zip name, so the device check is what
    // keeps their zip from being written.
    [Theory]
    [InlineData(nameof(ParkedTraceLab.Con))]
    [InlineData(nameof(ParkedTraceLab.Lpt9))]
    public void TheDeviceClasses_FitTheNameRule(string className) =>
        Assert.Equal(className + "." + className + "Async.zip", Uicheck.Core.Run.RunDirectory.TraceFileName(className, className + "Async"));

    // A test that passed keeps nothing: the directory stays empty, and nothing is said.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_APassedTest_LeavesNoZipAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string directory = TraceDirectory();
        try
        {
            ParkedTraceLab test = new();
            (string? line, int failCount, string output) = await RunAsync(test, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await test.ParkedTraceLabAsync(ParkedTraceLab.Line), directory);

            Assert.Null(line);
            Assert.Equal(0, failCount);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
            Assert.Empty(Zips());
            Assert.Equal(string.Empty, output);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // A failed test keeps exactly <Class>.<Class>Async.zip, the user's alone and a valid zip; its own failure line is
    // the line of the same failure without a trace, and no line names the directory or the zip. What the trace holds
    // of the login: a cookie value of the login state is in an entry of the zip.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_AFailedTest_KeepsExactlyItsZipOwnerOnly_AndTheSameLineAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        ParkedTraceLab untraced = new();
        (string? withoutTrace, _, _) = await RunAsync(untraced, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await untraced.ParkedTraceLabAsync(Wrong), traceDirectory: null);
        string directory = TraceDirectory();
        try
        {
            ParkedTraceLab test = new();
            (string? line, int failCount, string output) = await RunAsync(test, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await test.ParkedTraceLabAsync(Wrong), directory);

            Assert.Equal(1, failCount);
            Assert.Equal(withoutTrace, line);
            AssertNoPath(line);
            Assert.Equal(string.Empty, output);
            string zip = Path.Combine(directory, ZipName);
            Assert.Equal([zip], Directory.GetFileSystemEntries(directory));
            Assert.Equal([zip], Zips());
            Assert.Null(new FileInfo(zip).LinkTarget);
            Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(zip));
            string[] entries = Entries(zip);
            Assert.Contains(entries, entry => entry.EndsWith(".trace", StringComparison.Ordinal));
            Assert.DoesNotContain(entries, entry => entry.Contains(RunName, StringComparison.Ordinal));

            // Sources are off: no source file of the test is in the zip (Playwright names them resources/src@<hash>).
            Assert.DoesNotContain(entries, entry => entry.Contains("src@", StringComparison.Ordinal));

            string[] cookies = CookieValues();
            Assert.NotEmpty(cookies);
            Assert.Contains(cookies, cookie => AnyEntryHolds(zip, cookie));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // What sits at the path of the zip before a failed test: a stale zip is replaced, a link is removed and its
    // target left as it was. Either way the path ends as the new zip, a plain file of the user alone.
    [Theory]
    [InlineData("stale")]
    [InlineData("link")]
    [InlineData("dangling-link")]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_AFailedTest_ReplacesWhatSitsAtTheZipPathAsync(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links and permissions");
        const UnixFileMode targetMode = OwnerOnlyFile | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        string directory = TraceDirectory();
        string zip = Path.Combine(directory, ZipName);
        string target = Path.Combine(State, "target-" + ParkedSandbox.DirectorySecret);
        try
        {
            if (kind is "stale")
            {
                await File.WriteAllTextAsync(zip, "stale", TestContext.Current.CancellationToken);
            }
            else if (kind is "link")
            {
                await File.WriteAllTextAsync(target, "target", TestContext.Current.CancellationToken);
                File.SetUnixFileMode(target, targetMode);
                _ = File.CreateSymbolicLink(zip, target);
            }
            else
            {
                _ = File.CreateSymbolicLink(zip, target);
            }

            ParkedTraceLab test = new();
            (string? line, int failCount, string output) = await RunAsync(test, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await test.ParkedTraceLabAsync(Wrong), directory);

            Assert.Equal(1, failCount);
            AssertNoPath(line);
            Assert.Equal(string.Empty, output);
            Assert.Null(new FileInfo(zip).LinkTarget);
            Assert.Equal(OwnerOnlyFile, File.GetUnixFileMode(zip));
            Assert.Contains(Entries(zip), entry => entry.EndsWith(".trace", StringComparison.Ordinal));
            if (kind is "link")
            {
                Assert.Equal("target", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
                Assert.Equal(targetMode, File.GetUnixFileMode(target));
            }
            else
            {
                Assert.False(File.Exists(target));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
            File.Delete(target);
        }
    }

    // A zip that cannot be written (a directory holds its name): the test keeps its own result and line, its output
    // gains only the words "trace not written", and the directory at the name is left as it was.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Set_AZipThatCannotBeWritten_SaysSoOnTheOutputOnlyAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string directory = TraceDirectory();
        string zip = Path.Combine(directory, ZipName);
        _ = Directory.CreateDirectory(Path.Combine(zip, "inner"));
        try
        {
            ParkedTraceLab test = new();
            (string? line, int failCount, string output) = await RunAsync(test, nameof(ParkedTraceLab.ParkedTraceLabAsync), async () => await test.ParkedTraceLabAsync(Wrong), directory);

            Assert.Equal(1, failCount);
            AssertNoPath(line);
            Assert.Equal("trace not written", output.TrimEnd());
            Assert.True(Directory.Exists(Path.Combine(zip, "inner")));
            Assert.Empty(Zips());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
