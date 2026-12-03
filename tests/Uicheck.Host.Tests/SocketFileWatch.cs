using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Host.Tests;

// Watches the socket file of a running host while work runs: a probe looks for the file over and over, and the events
// of the state directory see the file deleted or made again, however short the gap. The end of the watch is a file of
// the watch made after the work: its event comes after every earlier one of the directory.
internal static class SocketFileWatch
{
    private const string EndName = "socket-watch-end";

    // The time the event of the end file has to come.
    private static readonly TimeSpan _endWait = TimeSpan.FromSeconds(20);

    // Runs the work under the watch and returns what the watch saw.
    public static async Task<SocketWatchResult> WhileAsync(HostPaths paths, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(work);

        Seen seen = new(Path.GetFileName(paths.SocketPath));
        using FileSystemWatcher watcher = new(paths.StateDirectory)
        {
            NotifyFilter = NotifyFilters.FileName,
            IncludeSubdirectories = false,
        };
        watcher.Created += (_, change) => seen.Add("created", change.Name);
        watcher.Deleted += (_, change) => seen.Add("deleted", change.Name);
        watcher.Renamed += (_, change) =>
        {
            seen.Add("renamed from", change.OldName);
            seen.Add("renamed to", change.Name);
        };
        watcher.Error += (_, _) => seen.AddError();
        watcher.EnableRaisingEvents = true;

        (int probes, int missing) = await ProbeWhileAsync(paths.SocketPath, work);

        await File.WriteAllTextAsync(Path.Combine(paths.StateDirectory, EndName), "end", TestContext.Current.CancellationToken);
        string[] events = await seen.EventsAtTheEndAsync(_endWait);
        watcher.EnableRaisingEvents = false;
        return new SocketWatchResult(probes, missing, events, seen.Errors);
    }

    // Looks for the socket file over and over until the work ends: the number of looks and of looks that missed it.
    private static async Task<(int Probes, int Missing)> ProbeWhileAsync(string socketPath, Func<Task> work)
    {
        int done = 0;
        Task<(int, int)> probing = Task.Run(
            () =>
            {
                int probes = 0;
                int missing = 0;
                while (Volatile.Read(ref done) is 0)
                {
                    probes++;
                    missing += File.Exists(socketPath) ? 0 : 1;
                }

                return (probes, missing);
            },
            TestContext.Current.CancellationToken);
        try
        {
            await work();
        }
        finally
        {
            Volatile.Write(ref done, 1);
        }

        return await probing;
    }

    // The events the watch saw for the socket file, and the end of the watch.
    private sealed class Seen(string socketName)
    {
        private readonly List<string> _events = [];
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _errors;

        public int Errors => Volatile.Read(ref _errors);

        public void Add(string kind, string? name)
        {
            if (string.Equals(name, EndName, StringComparison.Ordinal))
            {
                _ = _end.TrySetResult();
                return;
            }

            if (!string.Equals(name, socketName, StringComparison.Ordinal))
            {
                return;
            }

            lock (_events)
            {
                _events.Add(kind);
            }
        }

        public void AddError() => Interlocked.Increment(ref _errors);

        // The events of the socket file once the end of the watch was seen.
        public async Task<string[]> EventsAtTheEndAsync(TimeSpan limit)
        {
            await _end.Task.WaitAsync(limit, TimeProvider.System, TestContext.Current.CancellationToken);
            lock (_events)
            {
                return [.. _events];
            }
        }
    }
}
