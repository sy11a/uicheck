using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The recorder of the requests of a page: the table the net command reads. A
/// request that is still on its way is in the table as well, and it waits there for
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

    // The generation of the table: an event stamped with an older generation arrived before the
    // reset that started this table, and its request is a request of an earlier table. Under the
    // gate.
    private long _generation;

    // The rows the table let go past its most rows since it started or since the last reset.
    // Under the gate.
    private int _dropped;

    /// <summary>
    /// Starts an empty table.
    /// </summary>
    public NetRecorder()
    {
    }

    // Starts an empty table of a generation: the events stamped older belong to earlier tables.
    internal NetRecorder(long generation) => _generation = generation;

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
    /// The rows the table let go since the start or the last reset: past the most rows it keeps
    /// (<see cref="TabTables.MaxNetRows"/>) the oldest row goes, and a request of that row, on its
    /// way or done, stays out of the table from then on. A count of the matches of a table that
    /// let rows go is not the count of every request.
    /// </summary>
    public int Dropped
    {
        get
        {
            lock (_gate)
            {
                return _dropped;
            }
        }
    }

    // The rows of the table and the rows it let go, read in one hold of the gate: a reset between
    // two reads can never give the rows of one table with the count of another.
    internal (IReadOnlyList<NetEntry> Entries, int Dropped) Read()
    {
        lock (_gate)
        {
            return (_net.ToArray(), _dropped);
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

        page.Request += (_, request) => AddRequest(request, long.MaxValue);
        page.RequestFailed += (_, request) => FailRequest(request, long.MaxValue);
        page.Response += (_, answer) => AddResponse(answer, long.MaxValue);
    }

    /// <summary>
    /// Empties the table: the requests that were on their way are gone, and their waiters
    /// wake up. Their answers and their failures, when they come, stay out of the table.
    /// </summary>
    public void Reset() => Reset(generation: null);

    // Empties the table as Reset does and, with a generation, starts the table of that generation:
    // an event stamped older that comes later is an event of an earlier table.
    internal void Reset(long? generation)
    {
        List<Flight> flights;
        lock (_gate)
        {
            if (generation is { } next)
            {
                _generation = Math.Max(_generation, next);
            }

            _net.Clear();
            _dropped = 0;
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

    // Notes a request that starts: it is in the table until it gets its answer or fails. An event
    // stamped with a generation older than the table's arrived before the reset that started the
    // table: its request is one of an earlier table, and its answer and failure stay out too. The
    // stamp is compared under the gate, in the same step as the add, so a reset can never fall
    // between them.
    internal void AddRequest(IRequest request, long generation)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NetEntry entry = new(request.Method, url, 0, request.ResourceType, Response: null, done.Task);
        Flight? dropped;
        lock (_gate)
        {
            if (generation < _generation)
            {
                _before.AddOrUpdate(request, _earlier);
                return;
            }

            _net.Add(entry);
            _flights[request] = new Flight(entry, done);
            dropped = Trim();
        }

        _ = dropped?.Done.TrySetResult();
    }

    // Notes a request and its response in the table: the request that is on its way gets
    // its answer.
    internal void AddResponse(IResponse answer, long generation)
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
        Settle(answer.Request, entry, generation);
    }

    // Notes a request that failed: it has no answer and it is over, and it stays in the
    // table as failed.
    internal void FailRequest(IRequest request, long generation)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        NetEntry entry = new(request.Method, url, 0, request.ResourceType, Response: null, Task.CompletedTask)
        {
            Failed = true,
        };
        Settle(request, entry, generation);
    }

    // Puts the end of a request in the table, by the request itself only: the request that
    // is on its way keeps its place with its end; a request that has its end already keeps
    // it (a failure after the answer, when the body was cut off, leaves the answer alone); a
    // request of a table before the last reset stays out; a request the recorder never saw
    // is added to the table as it is, and never takes the place of another request.
    private void Settle(IRequest request, NetEntry entry, long generation)
    {
        Flight? flight;
        Flight? dropped = null;
        lock (_gate)
        {
            if (generation < _generation)
            {
                // The end arrived before the reset that started the table: it belongs to an
                // earlier table, and so does its request.
                _before.AddOrUpdate(request, _earlier);
                return;
            }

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
                dropped = Trim();
            }
        }

        _ = flight?.Done.TrySetResult();
        _ = dropped?.Done.TrySetResult();
    }

    // Lets the oldest row go when the table holds more than its most rows, and counts it: its
    // request is one of an earlier table from now on, so its end stays out. Gives the flight of a
    // row that was on its way, for the caller to wake its waiters outside the gate; null for none.
    // Under the gate.
    private Flight? Trim()
    {
        if (_net.Count <= TabTables.MaxNetRows)
        {
            return null;
        }

        NetEntry oldest = _net[0];
        _net.RemoveAt(0);
        _dropped++;
        foreach ((IRequest request, Flight flight) in _flights)
        {
            if (ReferenceEquals(flight.Entry, oldest))
            {
                _ = _flights.Remove(request);
                _before.AddOrUpdate(request, _earlier);
                return flight;
            }
        }

        foreach ((IRequest request, NetEntry settled) in _settled)
        {
            if (ReferenceEquals(settled, oldest))
            {
                _ = _settled.Remove(request);
                _before.AddOrUpdate(request, _earlier);
                return null;
            }
        }

        return null;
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
