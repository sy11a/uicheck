using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The recorder of the requests of a page: the table the net command reads (decision 0002
/// B7). A request that is still on its way is in the table as well, and it waits there for
/// its answer; a request that failed stays in the table as failed. A reset is a cut: a
/// request that started before it never comes back to the table, even when its answer
/// comes after it. The session of the host and a parked test record the same way.
/// </summary>
public sealed class NetRecorder
{
    // The note of a request of an earlier table: the request alone is the key.
    private static readonly object _earlier = new();

    private readonly Lock _gate = new();
    private readonly List<NetEntry> _net = [];

    // The requests of the table that are on their way, by the request itself.
    private readonly Dictionary<IRequest, Flight> _flights = [with(ReferenceEqualityComparer.Instance)];

    // The requests of the table that have their end already, by the request itself: a
    // failure that comes after the answer leaves the line of the answer alone.
    private readonly Dictionary<IRequest, NetEntry> _settled = [with(ReferenceEqualityComparer.Instance)];

    // The requests of the tables before the last reset: their answers and their failures
    // stay out. The table holds them weakly, so a request that is gone takes its note with
    // it.
    private readonly ConditionalWeakTable<IRequest, object> _before = [];

    /// <summary>
    /// The requests and the responses the page saw since the start or the last reset.
    /// </summary>
    [CLSCompliant(false)]
    public IReadOnlyList<NetEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return _net.ToArray();
            }
        }
    }

    /// <summary>
    /// Records the requests of the page from now on.
    /// </summary>
    /// <param name="page">The page whose requests are recorded.</param>
    [CLSCompliant(false)]
    public void Listen(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        page.Request += (_, request) => AddRequest(request);
        page.RequestFailed += (_, request) => FailRequest(request);
        page.Response += (_, answer) => AddResponse(answer);
    }

    /// <summary>
    /// Empties the table: the requests that were on their way are gone, and their waiters
    /// wake up. Their answers and their failures, when they come, stay out of the table.
    /// </summary>
    public void Reset()
    {
        List<Flight> flights;
        lock (_gate)
        {
            _net.Clear();
            flights = [.. _flights.Values];
            foreach (IRequest request in _flights.Keys)
            {
                _before.AddOrUpdate(request, _earlier);
            }

            foreach (IRequest request in _settled.Keys)
            {
                _before.AddOrUpdate(request, _earlier);
            }

            // The new table keeps nothing of the old one: only its own requests are on
            // their way.
            _flights.Clear();
            _settled.Clear();
        }

        foreach (Flight flight in flights)
        {
            _ = flight.Done.TrySetResult();
        }
    }

    // Notes a request that starts: it is in the table until it gets its answer or fails.
    private void AddRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NetEntry entry = new(request.Method, url, 0, request.ResourceType, Response: null, done.Task);
        lock (_gate)
        {
            _net.Add(entry);
            _flights[request] = new Flight(entry, done);
        }
    }

    // Notes a request and its response in the table: the request that is on its way gets
    // its answer.
    private void AddResponse(IResponse answer)
    {
        if (!Uri.TryCreate(answer.Request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        NetEntry entry = new(
            answer.Request.Method,
            url,
            answer.Status,
            answer.Request.ResourceType,
            answer,
            Task.CompletedTask);
        Settle(answer.Request, entry);
    }

    // Notes a request that failed: it has no answer and it is over, and it stays in the
    // table as failed.
    private void FailRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        NetEntry entry = new(request.Method, url, 0, request.ResourceType, Response: null, Task.CompletedTask)
        {
            Failed = true,
        };
        Settle(request, entry);
    }

    // Puts the end of a request in the table, by the request itself only: the request that
    // is on its way keeps its place with its end; a request that has its end already keeps
    // it (a failure after the answer, when the body was cut off, leaves the answer alone); a
    // request of a table before the last reset stays out; a request the recorder never saw
    // is added to the table as it is, and never takes the place of another request.
    private void Settle(IRequest request, NetEntry entry)
    {
        Flight? flight;
        lock (_gate)
        {
            if (_settled.ContainsKey(request) || _before.TryGetValue(request, out _))
            {
                return;
            }

            if (_flights.Remove(request, out flight))
            {
                // The request keeps its place in the table: it has its end now.
                NetEntry settled = entry with { Done = flight.Entry.Done };
                Replace(flight.Entry, settled);
                _settled[request] = settled;
            }
            else
            {
                _net.Add(entry);
                _settled[request] = entry;
            }
        }

        _ = flight?.Done.TrySetResult();
    }

    // Puts another entry in the place of an entry of the table.
    private void Replace(NetEntry entry, NetEntry other)
    {
        for (int index = 0; index < _net.Count; index++)
        {
            if (ReferenceEquals(_net[index], entry))
            {
                _net[index] = other;
                return;
            }
        }

        _net.Add(other);
    }

    // A request that is on its way: it waits in the table for its answer.
    private sealed record Flight(NetEntry Entry, TaskCompletionSource Done);
}
