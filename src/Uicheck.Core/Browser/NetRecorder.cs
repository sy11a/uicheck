using Microsoft.Playwright;
using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The recorder of the requests of a page: the table the net command reads (decision 0002
/// B7). A request that is still on its way is in the table as well, and it waits there for
/// its answer; a request that failed leaves the table. The session of the host and a
/// parked test record the same way.
/// </summary>
public sealed class NetRecorder
{
    private readonly Lock _gate = new();
    private readonly List<NetEntry> _net = [];
    private readonly List<Flight> _flights = [];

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
        page.RequestFailed += (_, request) => DropRequest(request);
        page.Response += (_, answer) => AddResponse(answer);
    }

    /// <summary>
    /// Empties the table: the requests that were on their way are gone, and their waiters
    /// wake up.
    /// </summary>
    public void Reset()
    {
        List<Flight> flights;
        lock (_gate)
        {
            _net.Clear();
            flights = [.. _flights];
            _flights.Clear();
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
            _flights.Add(new Flight(entry, done));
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

        Flight? flight;
        lock (_gate)
        {
            flight = Take(answer.Request.Method, url);
            if (flight is null)
            {
                _net.Add(entry);
            }
            else
            {
                // The request keeps its place in the table: it has its answer now.
                Replace(flight.Entry, entry with { Done = flight.Entry.Done });
            }
        }

        _ = flight?.Done.TrySetResult();
    }

    // A request that failed leaves the table: it has no answer and it is over.
    private void DropRequest(IRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out Uri? url))
        {
            return;
        }

        Flight? flight;
        lock (_gate)
        {
            flight = Take(request.Method, url);
            if (flight is not null)
            {
                Remove(flight.Entry);
            }
        }

        _ = flight?.Done.TrySetResult();
    }

    // Takes the request that is on its way and that the answer belongs to.
    private Flight? Take(string method, Uri url)
    {
        foreach (Flight flight in _flights)
        {
            if (string.Equals(flight.Entry.Method, method, StringComparison.Ordinal)
                && flight.Entry.Url == url)
            {
                _ = _flights.Remove(flight);
                return flight;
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

    // Takes an entry out of the table.
    private void Remove(NetEntry entry)
    {
        for (int index = 0; index < _net.Count; index++)
        {
            if (ReferenceEquals(_net[index], entry))
            {
                _net.RemoveAt(index);
                return;
            }
        }
    }

    // A request that is on its way: it waits in the table for its answer.
    private sealed record Flight(NetEntry Entry, TaskCompletionSource Done);
}
