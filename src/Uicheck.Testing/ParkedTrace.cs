using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using NUnit.Framework;
using Uicheck.Core.Park;
using Uicheck.Core.Run;

namespace Uicheck.Testing;

// The Playwright trace of a parked test, for uicheck run alone: off unless the run names its
// trace directory in UICHECK_TRACE_DIR. A trace holds what the login state holds, the
// cookies of the session among it (decision 0002 B4): it lives in the state directory of the
// site, belongs to the user alone and is kept only for a test that failed. No line of it holds
// the directory, the path of the zip or anything of the trace; the zip is never attached to
// the result of the test. The live trace Playwright writes while it records goes to the
// tracesDir of the browser, never taken away by a stop: the browser is launched with
// <run>/live as its tracesDir, and no trace starts in a browser not proved to write there.
// Windows has no check of the owner or of the ACL here: any directory below the state
// directory passes there.
internal sealed class ParkedTrace
{
    // The environment variable the run names its trace directory in.
    internal const string Variable = "UICHECK_TRACE_DIR";

    // The directory of the live trace in the run directory, beside the trace directory.
    private const string LiveName = "live";

    // The prefix of the name of the trace that proves where a browser writes its live trace.
    private const string ProbePrefix = "probe-";

    // The extension of the network file of a live trace, the first file its start writes.
    private const string NetworkExtension = ".network";

    // The line of a trace directory that does not pass: no path, no reason.
    private const string Refused = "trace dir refused";

    // The line of a trace that could not be started.
    private const string NotStarted = "trace not started";

    // The words of a zip that could not be written: they go to the output of the test, and
    // the result of the test stays its own.
    private const string NotWritten = "trace not written";

    // The bits that let another user into the directory.
    private const UnixFileMode ForeignBits =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    // The mode of a zip: the user alone.
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    // The mode of the live directory: the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    // The device names of Windows a class name may not be: a file of such a name is a device
    // on older Windows.
    private static readonly string[] _deviceNames = ["CON", "PRN", "AUX", "NUL"];
    private static readonly string[] _numberedDevices = ["COM", "LPT"];

    // The longest the proof of a browser waits for the network file of its trace, and the
    // time between two looks.
    private static readonly TimeSpan _probeWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _probePoll = TimeSpan.FromMilliseconds(20);

    // The live directory each browser was proved to write its live trace into; empty when
    // it was proved not to. A browser that is gone takes its entry with it.
    private static readonly ConditionalWeakTable<IBrowser, string> _proved = [];

    // The directory of the traces, a whole path that passed the look.
    private readonly string _directory;

    // The state directory of the site, for the look again at the tear-down.
    private readonly string _stateDirectory;

    private ParkedTrace(string directory, string stateDirectory)
    {
        _directory = directory;
        _stateDirectory = stateDirectory;
    }

    // The live directory of the run, made for the user alone when it is missing, when the
    // variable is set; null when it is not. A directory that does not pass fails the test.
    internal static string? LiveDirectory(Func<string> stateDirectory) =>
        Directories(stateDirectory)?.Live;

    // Starts the trace of the context when the variable is set; null when it is not, and then
    // nothing else happens. A directory that does not pass, or a browser not proved to write
    // its live trace into the live directory, fails the test before the trace starts.
    internal static async Task<ParkedTrace?> StartAsync(IBrowserContext context, Func<string> stateDirectory)
    {
        if (Directories(stateDirectory) is not { } directories)
        {
            return null;
        }

        try
        {
            if (context.Browser is not { } browser ||
                !await WritesInsideAsync(browser, directories.Live).ConfigureAwait(false))
            {
                throw ParkedSite.Failed(Refused);
            }

            // Sources stay off: no source of the test goes into the zip. The disposable the
            // start gives is not kept: the tear-down stops the trace itself.
            _ = await context.Tracing.StartAsync(new TracingStartOptions
            {
                Screenshots = true,
                Snapshots = true,
                Sources = false,
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not ResultStateException)
        {
            // The text of the exception never reaches the line.
            throw ParkedSite.Failed(NotStarted);
        }

        return new ParkedTrace(directories.Trace, directories.State);
    }

    // Stops the trace: a test that failed keeps it as <Class>.<Class>Async.zip in the
    // directory, the name the answer of the run looks for; any other test discards it. A
    // failed test whose name does not fit, or whose directory no longer passes, discards it
    // too and says so. Nothing here changes the result of the test.
    internal async Task StopAsync(IBrowserContext context, string className)
    {
        // The fail count of a test case is 1 when its outcome failed: a failure or an error,
        // not a skip, an inconclusive or a pass.
        if (TestContext.CurrentContext.Result.FailCount is 0)
        {
            await DiscardAsync(context).ConfigureAwait(false);
            return;
        }

        string? fileName = IsDeviceName(className)
            ? null
            : RunDirectory.TraceFileName(className, TestContext.CurrentContext.Test.MethodName);

        // The directory is looked at again right before the zip goes into it: it may have
        // changed since the set-up.
        if (fileName is null || Checked(_directory, _stateDirectory) is null)
        {
            await DiscardAsync(context).ConfigureAwait(false);
            await TestContext.Out.WriteLineAsync(NotWritten).ConfigureAwait(false);
            return;
        }

        string path = Path.Combine(_directory, fileName);
        if (await WriteAsync(context, path).ConfigureAwait(false))
        {
            return;
        }

        Delete(path);
        await TestContext.Out.WriteLineAsync(NotWritten).ConfigureAwait(false);
    }

    // The trace directory and the live directory beside it, both whole paths that passed
    // the look, with the state directory of the site, when the variable is set; null when
    // it is not. A directory that does not pass fails the test.
    private static (string Trace, string Live, string State)? Directories(Func<string> stateDirectory)
    {
        string? configured = TestEnvironment.Instance.Variable(Variable);
        if (string.IsNullOrEmpty(configured))
        {
            return null;
        }

        string state = stateDirectory();
        string trace = Checked(configured, state) ?? throw ParkedSite.Failed(Refused);
        string live = Live(trace, state) ?? throw ParkedSite.Failed(Refused);
        return (trace, live, state);
    }

    // The live directory beside the trace directory, made for the user alone when it is
    // missing; null when the trace directory is not the traces/ of a run directory of the
    // site, or the live directory does not pass the look of the trace directory. So the live
    // directory is always the live/ of one run, never one beside the runs that no run takes
    // away.
    private static string? Live(string traceDirectory, string stateDirectory)
    {
        string live;
        try
        {
            if (RunOf(traceDirectory, stateDirectory) is not { } run)
            {
                return null;
            }

            live = Path.Combine(run, LiveName);

            // A link or a file of the name is left as it is: the look refuses it.
            if (!ParkFile.IsLink(live) && !File.Exists(live))
            {
                if (OperatingSystem.IsWindows())
                {
                    _ = Directory.CreateDirectory(live);
                }
                else
                {
                    // The umask takes bits away, never adds one: the look sees the mode.
                    _ = Directory.CreateDirectory(live, OwnerOnlyDirectory);
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory cannot be made: no trace goes where nothing can be made.
            return null;
        }

        return Checked(live, stateDirectory);
    }

    // The run directory of the trace directory when it is exactly <state>/runs/<run>/traces:
    // its name is traces, the name of its parent is a run name, and the parent of that is
    // the runs/ of the state directory of the site. Null otherwise. Both sides are whole
    // paths; the trace directory passed the look already, so no link is on its way.
    private static string? RunOf(string traceDirectory, string stateDirectory)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string trace = Path.TrimEndingDirectorySeparator(Path.GetFullPath(traceDirectory));
        string state = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stateDirectory));
        string runs = Path.TrimEndingDirectorySeparator(RunDirectory.RunsDirectory(state));
        if (Path.GetDirectoryName(trace) is not { } run ||
            !RunDirectory.IsRunName(Path.GetFileName(run)) ||
            !string.Equals(Path.GetDirectoryName(run), runs, comparison) ||
            !string.Equals(trace, RunDirectory.TracesDirectory(run), comparison))
        {
            return null;
        }

        return run;
    }

    // Tells whether the browser writes its live trace into the live directory: once per
    // browser, a context with no state starts a trace of a fresh name and its network file
    // must come in the live directory. A browser launched elsewhere gets only that trace of
    // a context with no state in its own directory.
    private static async Task<bool> WritesInsideAsync(IBrowser browser, string live)
    {
        if (_proved.TryGetValue(browser, out string? proved))
        {
            return string.Equals(proved, live, StringComparison.Ordinal);
        }

        string name = ProbePrefix + Guid.NewGuid().ToString("N");
        string network = Path.Combine(live, name + NetworkExtension);
        bool inside = false;
        IBrowserContext probe = await browser.NewContextAsync().ConfigureAwait(false);
        try
        {
            _ = await probe.Tracing.StartAsync(new TracingStartOptions { Name = name }).ConfigureAwait(false);

            // Playwright writes the files of a trace after the start answers.
            CancellationToken cancellationToken = TestContext.CurrentContext.CancellationToken;
            long started = TimeProvider.System.GetTimestamp();
            while (!(inside = File.Exists(network) && !ParkFile.IsLink(network)) &&
                TimeProvider.System.GetElapsedTime(started) < _probeWait)
            {
                await Task.Delay(_probePoll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            // The close stops the trace of the probe; its files stay where they are.
            await probe.CloseAsync().ConfigureAwait(false);
        }

        _proved.AddOrUpdate(browser, inside ? live : string.Empty);
        return inside;
    }

    // Tells whether the class name is a device name of Windows, in any case.
    private static bool IsDeviceName(string className)
    {
        if (className.Length is 3)
        {
            return _deviceNames.Contains(className, StringComparer.OrdinalIgnoreCase);
        }

        return className.Length is 4 && className[3] is >= '1' and <= '9' &&
            _numberedDevices.Contains(className[..3], StringComparer.OrdinalIgnoreCase);
    }

    // The trace directory as a whole path when it passes: fully qualified, a directory with
    // no link on the way, below the state directory of the site and, on Unix, the user's
    // alone. Null otherwise; the look fails closed.
    private static string? Checked(string configured, string stateDirectory)
    {
        try
        {
            if (!Path.IsPathFullyQualified(configured))
            {
                return null;
            }

            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configured));
            bool passes = !ParkDirGuard.HasLinkOnTheWay(full)
                && Directory.Exists(full)
                && RunDirectory.IsBelowState(full, stateDirectory)
                && ParkDirGuard.BelongsToUser(full, owner: null)
                && IsOwnerOnly(full);
            return passes ? full : null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The directory could not be looked at: no trace goes where nothing can look.
            return null;
        }
    }

    // Tells whether the directory has no bits for the group or for others, on Unix.
    private static bool IsOwnerOnly(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the mode of the directory to its own security model.
            return true;
        }

        return (File.GetUnixFileMode(directory) & ForeignBits) is UnixFileMode.None;
    }

    // Writes the zip in place of an older one of the name, which is taken away first (a
    // link is taken away itself, never followed), then leaves it to the user alone; false
    // when it could not be written or is no plain file after it. The trace is stopped in
    // any case.
    private static async Task<bool> WriteAsync(IBrowserContext context, string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The name is taken by what cannot be taken away: the trace goes nowhere.
            await DiscardAsync(context).ConfigureAwait(false);
            return false;
        }

        try
        {
            await context.Tracing.StopAsync(new TracingStopOptions { Path = path }).ConfigureAwait(false);
            if (ParkFile.IsLink(path) || !File.Exists(path))
            {
                return false;
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, OwnerOnlyFile);
            }

            return !ParkFile.IsLink(path);
        }
        catch (Exception exception) when (exception is not null)
        {
            // The filter takes every failure of the stop: it never reaches the result of
            // the test, and the trace is stopped all the same.
            await DiscardAsync(context).ConfigureAwait(false);
            return false;
        }
    }

    // Stops the trace without a path: nothing of it is written. A failure of the stop is
    // left: the context closes after it.
    private static async Task DiscardAsync(IBrowserContext context)
    {
        try
        {
            await context.Tracing.StopAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not null)
        {
            // The trace was stopped already, or the context is gone with it.
        }
    }

    // Takes away a zip that was not written whole; a link is taken away itself.
    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            // The file stays as it is: it is still the user's alone, in a directory of the
            // user alone.
        }
    }
}
