using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Uicheck.Parked.Tests;

// The trace switch of a parked test, the look at the directory: off unless UICHECK_TRACE_DIR is set; the
// directory must be fully qualified, exactly <state>/runs/<run name>/traces of the site, owner-only, with no link on
// the way, else the test fails with exactly "trace dir refused" and no path. The look comes before the context is touched,
// so these tests run without a browser.
[Collection(ParkedSerial.Name)]
public sealed class ParkedTraceRefusalTests
{
    private const string Variable = "UICHECK_TRACE_DIR";

    private const string Refused = "trace dir refused";

    private const string NotStarted = "trace not started";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // A recognisable directory name: no line may hold it.
    private const string Planted = "tracedir-" + ParkedSandbox.DirectorySecret;

    // A run name as uicheck run makes one, and a name that is none: the trace directory must be exactly
    // <state>/runs/<run name>/traces.
    private const string GoodRun = "20261113T120000Z-1";

    private const string BadRun = "r";

    private static string Traces(string state, string run = GoodRun) => Path.Combine(state, "runs", run, "traces");

    // Runs the trace set-up alone in an NUnit test of ParkedTraceLab; the failure line, null when it passes. The
    // tear-down follows, as NUnit runs it after a set-up that failed.
    private static async Task<string?> SetUpLineAsync()
    {
        using NUnitTestScope scope = new(typeof(ParkedTraceLab), nameof(ParkedTraceLab.ParkedTraceLabAsync));
        ParkedTraceLab test = new();
        string? line = null;
        try
        {
            await test.TraceSetUpAsync();
        }
        catch (NUnit.Framework.AssertionException failure)
        {
            line = failure.Message;
            Assert.Equal(1, NUnitTestScope.FailCount);
        }
        finally
        {
            await test.TraceTearDownAsync();
        }

        Assert.Equal(string.Empty, scope.Output);
        return line;
    }

    // The name of the engine the check of a frame asks with.
    private const string FrameEngine = "uicheck-reach";

    // Asks a ParkedTraceLab for the options of the launch of its browser, in an NUnit test of it whose driver is set up
    // as Playwright.NUnit sets it up before it asks: the failure line (null when it passes) and the options (null when
    // it failed, or when Playwright gives none). The driver is torn down after.
    private static async Task<(string? Line, object? Options)> LaunchAsync()
    {
        using NUnitTestScope scope = new(typeof(ParkedTraceLab), nameof(ParkedTraceLab.ParkedTraceLabAsync));
        ParkedTraceLab test = new();
        try
        {
            await NUnitLifecycle.DriverSetUpAsync(test);
            object? options = await test.LaunchOptionsAsync();
            return (null, options);
        }
        catch (NUnit.Framework.AssertionException failure)
        {
            Assert.Equal(1, NUnitTestScope.FailCount);
            Assert.Equal(string.Empty, scope.Output);
            return (failure.Message, null);
        }
        finally
        {
            await NUnitLifecycle.DriverTearDownAsync(test);
        }
    }

    // Registers an engine of the given name, which finds nothing, with the selectors of the driver of the test: the
    // exception of the driver, null when it takes the name. The driver is reached as an object, as the options are.
    private static async Task<Exception?> RegisterEngineAsync(ParkedTraceLab test, string name)
    {
        object selectors = ParkedSandbox.Property(ParkedSandbox.Property(test, "Playwright")!, "Selectors")!;
        MethodInfo register = selectors.GetType().GetMethod("RegisterAsync", BindingFlags.Public | BindingFlags.Instance)!;
        object script = Activator.CreateInstance(register.GetParameters()[1].ParameterType)!;
        script.GetType().GetProperty("Script")!.SetValue(script, "({ query() { return null; }, queryAll() { return []; } })");
        try
        {
            await (Task)register.Invoke(selectors, [name, script])!;
            return null;
        }
        catch (TargetInvocationException thrown) when (thrown.InnerException is not null)
        {
            return thrown.InnerException;
        }
        catch (Exception thrown) when (thrown.GetType().Name is "PlaywrightException")
        {
            return thrown;
        }
    }

    // The tracesDir of the options of a launch; null for no options.
    private static object? TracesDir(object? options) =>
        options is null ? null : ParkedSandbox.Property(options, "TracesDir");

    // The site of the sandbox, its login state and a run directory <state>/runs/<run> with its owner-only traces/ (as
    // uicheck run makes them); the variable names the traces directory. The run directory.
    [UnsupportedOSPlatform("windows")]
    private static async Task<string> RunAsync(ParkedSandbox box, ParkedEnv env)
    {
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        string traces = OwnerOnlyDirectory(Traces(box.State));
        _ = env.Set(Variable, traces);
        return Path.GetDirectoryName(traces)!;
    }

    private static void AssertNoPath(string? line, ParkedSandbox box)
    {
        Assert.NotNull(line);
        Assert.DoesNotContain(ParkedSandbox.DirectorySecret, line, StringComparison.Ordinal);
        Assert.DoesNotContain(box.Root, line, StringComparison.Ordinal);
        Assert.DoesNotContain("/", line, StringComparison.Ordinal);
        Assert.DoesNotContain("uct-", line, StringComparison.Ordinal);
    }

    [UnsupportedOSPlatform("windows")]
    private static string OwnerOnlyDirectory(string path) =>
        Directory.CreateDirectory(path, OwnerOnly).FullName;

    // The traces/ of a good run, owner-only, with one more mode bit for the group or for others.
    [UnsupportedOSPlatform("windows")]
    private static string WithBit(ParkedSandbox box, UnixFileMode bit)
    {
        string directory = OwnerOnlyDirectory(Traces(box.State));
        File.SetUnixFileMode(directory, OwnerOnly | bit);
        return directory;
    }

    // The value of the variable for each kind of directory that does not pass; what it needs is made first.
    [UnsupportedOSPlatform("windows")]
    private static string Configured(string kind, ParkedSandbox box)
    {
        if (AtTheTraces(kind, box) is { } atTheTraces)
        {
            return atTheTraces;
        }

        string state = box.State;
        string traces = Traces(state);
        string run = Path.GetDirectoryName(traces)!;
        Dictionary<string, Func<string>> kinds = new(StringComparer.Ordinal)
        {
            ["relative"] = () =>
            {
                _ = OwnerOnlyDirectory(traces);
                return Path.GetRelativePath(Directory.GetCurrentDirectory(), traces);
            },
            ["dot-relative"] = () => "./" + Planted,
            ["home-relative"] = () => "~/" + Planted,
            // Owner-only directories that pass the look, at a place that is not the traces/ of a run of the site.
            ["state-traces"] = () => OwnerOnlyDirectory(Path.Combine(state, "traces")),
            ["bad-run-name"] = () => OwnerOnlyDirectory(Traces(state, BadRun)),
            ["run-other"] = () => OwnerOnlyDirectory(Path.Combine(run, "other")),
            ["not-runs"] = () => OwnerOnlyDirectory(Path.Combine(state, "x", GoodRun, "traces")),
            ["below-traces"] = () => OwnerOnlyDirectory(Path.Combine(traces, Planted)),
            ["planted"] = () => OwnerOnlyDirectory(Path.Combine(state, Planted)),
            ["outside"] = () => OwnerOnlyDirectory(Path.Combine(box.Root, Planted)),
            ["climbs-out"] = () =>
            {
                _ = OwnerOnlyDirectory(Path.Combine(box.Root, Planted));
                _ = OwnerOnlyDirectory(Path.Combine(state, "t"));
                return Path.Combine(state, "t", "..", "..", Planted);
            },
            ["prefix-sibling"] = () => OwnerOnlyDirectory(state + Planted),
            ["parent"] = () => box.Root,
            ["state"] = () => state,
            ["state-slash"] = () => state + "/",
            ["state-dot"] = () =>
            {
                _ = OwnerOnlyDirectory(Path.Combine(state, "t"));
                return Path.Combine(state, "t", "..");
            },
        };
        return kinds[kind]();
    }

    // The kinds of the look itself (missing, file, link, mode) sit at the one place that passes otherwise,
    // <state>/runs/<run>/traces, so the look is what refuses them; null for any other kind.
    [UnsupportedOSPlatform("windows")]
    private static string? AtTheTraces(string kind, ParkedSandbox box)
    {
        string state = box.State;
        string traces = Traces(state);
        string run = Path.GetDirectoryName(traces)!;
        Dictionary<string, Func<string>> kinds = new(StringComparer.Ordinal)
        {
            ["missing"] = () =>
            {
                _ = OwnerOnlyDirectory(run);
                return traces;
            },
            ["file"] = () =>
            {
                _ = OwnerOnlyDirectory(run);
                File.WriteAllText(traces, "x");
                return traces;
            },
            ["link"] = () =>
            {
                _ = OwnerOnlyDirectory(run);
                _ = OwnerOnlyDirectory(Path.Combine(state, "real-" + Planted));
                _ = Directory.CreateSymbolicLink(traces, Path.Combine(state, "real-" + Planted));
                return traces;
            },
            ["link-on-the-way"] = () =>
            {
                // runs/ is a link to a directory of the state that holds the run and its traces/.
                _ = OwnerOnlyDirectory(Path.Combine(state, "real-" + Planted, GoodRun, "traces"));
                _ = Directory.CreateSymbolicLink(Path.Combine(state, "runs"), Path.Combine(state, "real-" + Planted));
                return traces;
            },
            ["link-to-outside"] = () =>
            {
                _ = OwnerOnlyDirectory(run);
                _ = OwnerOnlyDirectory(Path.Combine(box.Root, Planted));
                _ = Directory.CreateSymbolicLink(traces, Path.Combine(box.Root, Planted));
                return traces;
            },
            [nameof(UnixFileMode.GroupRead)] = () => WithBit(box, UnixFileMode.GroupRead),
            [nameof(UnixFileMode.GroupWrite)] = () => WithBit(box, UnixFileMode.GroupWrite),
            [nameof(UnixFileMode.GroupExecute)] = () => WithBit(box, UnixFileMode.GroupExecute),
            [nameof(UnixFileMode.OtherRead)] = () => WithBit(box, UnixFileMode.OtherRead),
            [nameof(UnixFileMode.OtherWrite)] = () => WithBit(box, UnixFileMode.OtherWrite),
            [nameof(UnixFileMode.OtherExecute)] = () => WithBit(box, UnixFileMode.OtherExecute),
        };
        return kinds.TryGetValue(kind, out Func<string>? make) ? make() : null;
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("dot-relative")]
    [InlineData("home-relative")]
    [InlineData("missing")]
    [InlineData("file")]
    [InlineData("link")]
    [InlineData("link-on-the-way")]
    [InlineData("link-to-outside")]
    [InlineData("state-traces")]
    [InlineData("bad-run-name")]
    [InlineData("run-other")]
    [InlineData("not-runs")]
    [InlineData("below-traces")]
    [InlineData("planted")]
    [InlineData("outside")]
    [InlineData("climbs-out")]
    [InlineData("prefix-sibling")]
    [InlineData("parent")]
    [InlineData("state")]
    [InlineData("state-slash")]
    [InlineData("state-dot")]
    [InlineData(nameof(UnixFileMode.GroupRead))]
    [InlineData(nameof(UnixFileMode.GroupWrite))]
    [InlineData(nameof(UnixFileMode.GroupExecute))]
    [InlineData(nameof(UnixFileMode.OtherRead))]
    [InlineData(nameof(UnixFileMode.OtherWrite))]
    [InlineData(nameof(UnixFileMode.OtherExecute))]
    [UnsupportedOSPlatform("windows")]
    public async Task SetUp_ADirectoryThatDoesNotPass_FailsWithExactlyTheLineAndNoPathAsync(string kind)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links and permissions");
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        _ = env.Set(Variable, Configured(kind, box));
        string[] before = ParkedSandbox.Listing(box.Root);

        string? line = await SetUpLineAsync();

        Assert.Equal(Refused, line);
        AssertNoPath(line, box);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    // The control of the run names of the refusals: the good one is a run name, the bad one is none.
    [Fact]
    public void TheRunNames_AreAndAreNotRunNames()
    {
        Assert.True(Uicheck.Core.Run.RunDirectory.IsRunName(GoodRun));
        Assert.False(Uicheck.Core.Run.RunDirectory.IsRunName(BadRun));
    }

    // The control of the refusals: the owner-only traces/ of a run of the site passes the look (written with a
    // trailing slash or not), and the live directory beside it is made for the user alone (the only entry the set-up
    // adds); with no context to trace (no browser here) the start fails with its own line, which names no path either.
    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [UnsupportedOSPlatform("windows")]
    public async Task SetUp_AGoodDirectoryWithoutAContext_PassesTheLookAndFailsOnlyTheStartAsync(string slash)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        string directory = OwnerOnlyDirectory(Traces(box.State));
        _ = env.Set(Variable, directory + slash);
        string[] before = ParkedSandbox.Listing(box.Root);
        string live = Path.Combine(box.State, "runs", GoodRun, "live");

        string? line = await SetUpLineAsync();

        Assert.Equal(NotStarted, line);
        AssertNoPath(line, box);
        string[] expected = [.. before.Append(Path.GetRelativePath(box.Root, live) + "/").Order(StringComparer.Ordinal)];
        Assert.Equal(expected, ParkedSandbox.Listing(box.Root));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(live));
    }

    // Set, the options of the launch carry <run>/live as the tracesDir, a whole path, made for the user alone; a
    // second launch takes the same directory as it is, and nothing else is made.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Launch_TheVariableSet_GivesTheLiveDirectoryBesideTheTracesAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env();
        string run = await RunAsync(box, env);
        string live = Path.Combine(run, "live");
        string[] before = ParkedSandbox.Listing(box.Root);

        (string? line, object? options) = await LaunchAsync();
        (string? again, object? second) = await LaunchAsync();

        Assert.Null(line);
        Assert.Null(again);
        Assert.Equal(live, TracesDir(options));
        Assert.Equal(live, TracesDir(second));
        string[] expected = [.. before.Append(Path.GetRelativePath(box.Root, live) + "/").Order(StringComparer.Ordinal)];
        Assert.Equal(expected, ParkedSandbox.Listing(box.Root));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(live));
    }

    // Unset or empty, the options of the launch carry no tracesDir, and nothing is made under the runs directory (nor
    // anywhere else in the sandbox), though a run directory with its traces/ is there.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Launch_TheVariableUnsetOrEmpty_GivesNoTracesDirAndMakesNothingAsync(string? value)
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        _ = env.Set(Variable, value);
        _ = Directory.CreateDirectory(Traces(box.State));
        string[] before = ParkedSandbox.Listing(box.Root);

        (string? line, object? options) = await LaunchAsync();

        Assert.Null(line);
        Assert.Null(TracesDir(options));
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    // <run>/live is looked at like the trace directory: a link (to a good directory, or to nothing), a file, or a
    // directory with a bit for the group or for others fails the launch and the set-up with exactly "trace dir
    // refused" and no path, and is left as it was.
    [Theory]
    [InlineData("link", "launch")]
    [InlineData("link", "set-up")]
    [InlineData("dangling-link", "launch")]
    [InlineData("dangling-link", "set-up")]
    [InlineData("file", "launch")]
    [InlineData("file", "set-up")]
    [InlineData(nameof(UnixFileMode.GroupRead), "launch")]
    [InlineData(nameof(UnixFileMode.GroupRead), "set-up")]
    [InlineData(nameof(UnixFileMode.OtherExecute), "launch")]
    [InlineData(nameof(UnixFileMode.OtherExecute), "set-up")]
    [UnsupportedOSPlatform("windows")]
    public async Task LaunchAndSetUp_ALiveDirectoryThatDoesNotPass_FailWithExactlyTheLineAndNoPathAsync(string kind, string via)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links and permissions");
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env();
        string run = await RunAsync(box, env);
        string live = Path.Combine(run, "live");
        string real = OwnerOnlyDirectory(Path.Combine(box.State, "real-" + ParkedSandbox.DirectorySecret));
        switch (kind)
        {
            case "link":
                {
                    _ = Directory.CreateSymbolicLink(live, real);
                    break;
                }

            case "dangling-link":
                {
                    _ = Directory.CreateSymbolicLink(live, Path.Combine(box.State, "gone"));
                    break;
                }

            case "file":
                {
                    await File.WriteAllTextAsync(live, "x", TestContext.Current.CancellationToken);
                    break;
                }

            default:
                {
                    File.SetUnixFileMode(OwnerOnlyDirectory(live), OwnerOnly | Enum.Parse<UnixFileMode>(kind));
                    break;
                }
        }

        string[] before = ParkedSandbox.Listing(box.Root);

        string? line = via is "launch" ? (await LaunchAsync()).Line : await SetUpLineAsync();

        Assert.Equal(Refused, line);
        AssertNoPath(line, box);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    // The options of the launch come after the engine of the check of a frame is registered with the driver of the
    // test: the driver then refuses that name to anyone else, while it takes another name. A second ask on the same
    // driver registers nothing again and passes.
    [Fact]
    public async Task Launch_RegistersTheFrameEngineWithTheDriverOnceAsync()
    {
        using ParkedSandbox box = new();
        await File.WriteAllTextAsync(box.SitesFile, ParkedSandbox.SitesJson(), TestContext.Current.CancellationToken);
        await ParkedSandbox.WriteStateAsync(box.State);
        using ParkedEnv env = box.Env();
        _ = env.Set(Variable, value: null);
        using NUnitTestScope scope = new(typeof(ParkedTraceLab), nameof(ParkedTraceLab.ParkedTraceLabAsync));
        ParkedTraceLab test = new();
        try
        {
            await NUnitLifecycle.DriverSetUpAsync(test);

            _ = await test.LaunchOptionsAsync();
            _ = await test.LaunchOptionsAsync();

            Exception? taken = await RegisterEngineAsync(test, FrameEngine);
            Assert.NotNull(taken);
            Assert.Equal("PlaywrightException", taken.GetType().Name);
            Assert.Contains(FrameEngine, taken.Message, StringComparison.Ordinal);
            Assert.Null(await RegisterEngineAsync(test, "control-" + Guid.NewGuid().ToString("N")));
            Assert.Equal(0, NUnitTestScope.FailCount);
            Assert.Equal(string.Empty, scope.Output);
        }
        finally
        {
            await NUnitLifecycle.DriverTearDownAsync(test);
        }
    }

    // Unset or empty, the set-up does nothing at all: it does not even read the site (there is no file of the sites
    // here). Set, it reads the site first and fails with the site's own line.
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("/nowhere", "no site: lab")]
    public async Task SetUp_TheVariableUnsetOrEmpty_DoesNothingAndReadsNoSiteAsync(string? value, string? expected)
    {
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env();
        _ = env.Set(Variable, value);
        string[] before = ParkedSandbox.Listing(box.Root);

        string? line = await SetUpLineAsync();

        Assert.Equal(expected, line);
        Assert.Equal(before, ParkedSandbox.Listing(box.Root));
    }

    // The tear-down without a trace (the set-up never ran, or the variable is unset) does nothing, whatever the
    // result of the test.
    [Fact]
    public async Task TearDown_WithoutATrace_LeavesTheResultAndTheOutputAsTheyWereAsync()
    {
        using ParkedSandbox box = new();
        using ParkedEnv env = box.Env();
        using NUnitTestScope scope = new(typeof(ParkedTraceLab), nameof(ParkedTraceLab.ParkedTraceLabAsync));
        _ = Assert.Throws<NUnit.Framework.AssertionException>(() => NUnit.Framework.Assert.Fail("boom"));

        await new ParkedTraceLab().TraceTearDownAsync();

        Assert.Equal(1, NUnitTestScope.FailCount);
        Assert.Equal("boom", scope.Message);
        Assert.Equal(string.Empty, scope.Output);
    }
}
