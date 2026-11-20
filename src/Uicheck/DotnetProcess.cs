using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Uicheck.Core.Run;

namespace Uicheck.Cli;

// The runner of dotnet test: the process the core cannot start. No shell, the arguments one
// by one, the environment exactly the one the core made (the parent's is cleared first),
// standard input closed at once, the output and the errors into the capped log. When the token
// fires, the whole tree of the process is killed from the callback, at once: the test host,
// the driver of Playwright and its browser are its descendants. On Windows the child goes
// into a job object that kills the tree when this process ends however it ends (WindowsJob);
// a child the job does not take is killed at once and the run refused.
internal sealed class DotnetProcess : ITestRunner
{
    // The time the pumps of the output may take after the process ended: a descendant that
    // escaped the kill may still hold the pipe, and the run does not wait for it.
    private static readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(5);

    public async Task<TestRunOutcome> RunAsync(TestRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            // The budget ran out before the start: nothing is started to be killed.
            return Outcome(request, started: true, exitCode: null, killed: true);
        }

        using DotnetLog log = DotnetLog.Open(request.LogPath);
        using Process process = new() { StartInfo = StartInfo(request) };
        TestRunOutcome? notRunning = await StartAsync(request, process).ConfigureAwait(false);
        if (notRunning is not null)
        {
            return notRunning;
        }

        // The kill is registered right after the start: it runs in the callback of the token,
        // synchronously; the end of the registration waits for a callback that runs, so the
        // flag is read after it. Anything that throws before the wait kills the tree.
        bool killed = false;
        Task output = Task.CompletedTask;
        Task errors = Task.CompletedTask;
        CancellationTokenRegistration registration = cancellationToken.Register(() => killed = KillTree(process));
        await using (registration.ConfigureAwait(false))
        {
            bool waiting = false;
            try
            {
                Name(request, process);
                process.StandardInput.Close();

                // A pump that a descendant blocks (it escaped the kill and holds the pipe) is
                // left behind on purpose: no cancel wakes a read of a pipe on Unix, the log
                // drops what it writes once closed, and the handle of the pipe lives as long
                // as the read. The pumps take the log as a write, which drops what comes
                // after its end.
                output = PumpAsync(process.StandardOutput.BaseStream, (buffer, count) => log.Write(buffer.AsSpan(0, count)));
                errors = PumpAsync(process.StandardError.BaseStream, (buffer, count) => log.Write(buffer.AsSpan(0, count)));
                waiting = true;
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                if (!waiting)
                {
                    _ = KillTree(process);
                }
            }
        }

        await DrainAsync(output, errors).ConfigureAwait(false);
        return killed
            ? Outcome(request, started: true, exitCode: null, killed: true)
            : Outcome(request, started: true, exitCode: process.ExitCode, killed: false);
    }

    public bool IsRunning(TestRunChild child)
    {
        ArgumentNullException.ThrowIfNull(child);

        try
        {
            // A child that ended and was never reaped (a zombie) runs no more.
            using Process process = Process.GetProcessById(child.ProcessId);
            return !IsZombie(process) && string.Equals(StartOf(process), child.Start, StringComparison.Ordinal);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or Win32Exception or
            NotSupportedException)
        {
            // No such process, or it ended before its start was read.
            return false;
        }
    }

    // Starts the process and, on Windows, puts it into the job that kills the tree when this
    // process ends (UNTESTED on Windows, see WindowsJob); null when it runs, else the outcome
    // of a program that is not there or cannot be run, or of a child the job did not take.
    private static async Task<TestRunOutcome?> StartAsync(TestRunRequest request, Process process)
    {
        if (!TryStart(process))
        {
            // The program is not there or cannot be run.
            return Outcome(request, started: false, exitCode: null, killed: false);
        }

        if (!OperatingSystem.IsWindows() || WindowsJob.Assign(process))
        {
            return null;
        }

        // Windows may end this process after a closed console without the cleanup of the run:
        // a child outside the job would outlive it. It is killed before it runs any further,
        // and the run refused.
        _ = KillTree(process);
        await ReapAsync(process).ConfigureAwait(false);
        return Outcome(request, started: true, exitCode: null, killed: false) with { Unbound = true };
    }

    // Starts the process; false when the program is not there or cannot be run.
    private static bool TryStart(Process process)
    {
        try
        {
            _ = process.Start();
        }
        catch (Win32Exception)
        {
            return false;
        }

        return true;
    }

    // Waits for a killed process to end, at most the drain time: one that does not is left.
    private static async Task ReapAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync(CancellationToken.None)
                .WaitAsync(_drainTimeout, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or InvalidOperationException)
        {
            // The kill was asked: the run is refused either way.
        }
    }

    // Tells the run the process that runs now, by its id and its start.
    private static void Name(TestRunRequest request, Process process)
    {
        if (request.Started is null)
        {
            return;
        }

        string? start = StartOf(process);
        if (start is null)
        {
            return;
        }

        request.Started(new TestRunChild(process.Id, start));
    }

    // Waits for the pumps of the output, at most the drain time.
    private static async Task DrainAsync(Task output, Task errors)
    {
        try
        {
            await Task.WhenAll(output, errors)
                .WaitAsync(_drainTimeout, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A descendant holds the pipe: what it still writes is dropped.
        }
    }

    // The start of a process in digits: the start time of /proc/<pid>/stat on Linux (the
    // 22nd field, in clock ticks after the boot), else the ticks of its start time in UTC;
    // null when it cannot be read.
    private static string? StartOf(Process process)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                const int StartTimeAfterName = 22 - 3;
                string[]? fields = StatOf(process.Id);
                return fields?.Length > StartTimeAfterName ? fields[StartTimeAfterName] : null;
            }

            return process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    // Tells whether the process ended and waits to be reaped: its state in /proc/<pid>/stat
    // (the 3rd field) is Z, or X (dead), on Linux; never elsewhere, where the start alone
    // decides. A state that cannot be read is no zombie: the start then decides.
    private static bool IsZombie(Process process)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            string[]? fields = StatOf(process.Id);
            return fields is { Length: > 0 } && fields[0] is "Z" or "X";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // The fields of /proc/<pid>/stat after the name of the command, from the third on (the
    // name, in parentheses, may hold spaces); null when the line has no name.
    private static string[]? StatOf(int processId)
    {
        string stat = File.ReadAllText(string.Create(CultureInfo.InvariantCulture, $"/proc/{processId}/stat"));
        int end = stat.LastIndexOf(')');
        return end > 0 ? stat[(end + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries) : null;
    }

    // The start of the process: no shell, no window, the three streams taken, the arguments
    // one by one, the directory of the copy, and nothing of the environment of the parent.
    private static ProcessStartInfo StartInfo(TestRunRequest request)
    {
        ProcessStartInfo info = new(request.Executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = request.WorkingDirectory,
        };
        foreach (string argument in request.Arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach (KeyValuePair<string, string> variable in request.Environment)
        {
            info.Environment[variable.Key] = variable.Value;
        }

        return info;
    }

    // Kills the process and all its descendants; true when the process was still running.
    private static bool KillTree(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return false;
            }

            process.Kill(entireProcessTree: true);
            return true;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or Win32Exception or
            NotSupportedException or AggregateException)
        {
            // The process ended between the look and the kill, or a descendant could not be
            // killed: the run was stopped either way.
            return true;
        }
    }

    // Copies one stream of the process into the log, byte for byte, to its end: each read
    // goes to the write as the buffer and the count of its bytes.
    private static async Task PumpAsync(Stream stream, Action<byte[], int> write)
    {
        byte[] buffer = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, CancellationToken.None).ConfigureAwait(false)) > 0)
            {
                write(buffer, read);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // The pipe broke or was closed: the rest of the output is dropped.
        }
    }

    // The outcome of the run.
    private static TestRunOutcome Outcome(TestRunRequest request, bool started, int? exitCode, bool killed) =>
        new(started, exitCode, killed, request.TrxPath, request.LogPath);
}
