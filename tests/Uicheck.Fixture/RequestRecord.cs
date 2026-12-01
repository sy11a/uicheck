using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The requests the fixture was asked for, in the order they came: the paths alone (RequestedPaths) and each with its
// connection, its place on that connection, the time, the click header, the method, the query, whether it was a page
// load and its Accept-Encoding header (RequestLog).
internal sealed class RequestRecord
{
    private readonly Lock _lock = new();
    private readonly List<FixtureRequest> _requests = [];
    private readonly Dictionary<string, int> _onConnection = [with(StringComparer.Ordinal)];

    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests.Select(request => request.Path)];
            }
        }
    }

    public IReadOnlyList<FixtureRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    // Forgets the requests so far; the place of a request on a connection still counts the ones before.
    public void Clear()
    {
        lock (_lock)
        {
            _requests.Clear();
        }
    }

    public void Add(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "/";
        string connection = context.Connection.Id;
        string click = context.Request.Headers["x-click"].ToString();
        DateTimeOffset at = TimeProvider.System.GetUtcNow();
        string method = context.Request.Method;
        string query = context.Request.QueryString.Value ?? string.Empty;
        bool navigation = IsPageLoad(context.Request);
        string? acceptEncoding = context.Request.Headers.AcceptEncoding.Count is 0 ? null : context.Request.Headers.AcceptEncoding.ToString();
        lock (_lock)
        {
            int place = _onConnection.GetValueOrDefault(connection) + 1;
            _onConnection[connection] = place;
            _requests.Add(new FixtureRequest(path, connection, place, at, click.Length is 0 ? null : click, method, query, navigation, acceptEncoding));
        }
    }

    // Tells whether a request is the load of a page by the browser: a document navigation, which a browser marks with
    // Sec-Fetch-Mode navigate and Sec-Fetch-Dest document. A fetch of a script or of the browser context (an API
    // request that reads a page without showing it) carries neither.
    public static bool IsPageLoad(HttpRequest request)
    {
        return string.Equals(request.Headers["Sec-Fetch-Mode"].ToString(), "navigate", StringComparison.OrdinalIgnoreCase)
            && string.Equals(request.Headers["Sec-Fetch-Dest"].ToString(), "document", StringComparison.OrdinalIgnoreCase);
    }
}
