using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

/// <summary>
/// The raw route of the fixture: a socket of its own on 127.0.0.1 that answers every request with a Content-Length of
/// 30 digits, which Kestrel refuses to send, a small JSON body whose status is "Huge", and the close of the connection
/// as the end of the body. The page /__hugepage of the fixture fetches /__huge/length from it.
/// </summary>
internal sealed class RawLengthRoute : IDisposable
{
    private const string HugeLengthAnswer =
        "HTTP/1.1 200 OK\r\n" +
        "Content-Type: application/json\r\n" +
        "Content-Length: 123456789012345678901234567890\r\n" +
        "Access-Control-Allow-Origin: *\r\n" +
        "Cache-Control: no-store\r\n" +
        "Connection: close\r\n" +
        "\r\n" +
        "{\"status\":\"Huge\"}";

    // The control of /__huge/small: the same answer with a true length, so a body of the raw route can be read.
    private const string SmallLengthAnswer =
        "HTTP/1.1 200 OK\r\n" +
        "Content-Type: application/json\r\n" +
        "Content-Length: 17\r\n" +
        "Access-Control-Allow-Origin: *\r\n" +
        "Cache-Control: no-store\r\n" +
        "Connection: close\r\n" +
        "\r\n" +
        "{\"status\":\"Huge\"}";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();

    public RawLengthRoute()
    {
        _listener.Start();
        _ = Task.Run(async () => await ServeAsync(_stop.Token).ConfigureAwait(false), CancellationToken.None);
    }

    /// <summary>
    /// The address of the raw route.
    /// </summary>
    public Uri Address
    {
        get
        {
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            return new Uri("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
        }
    }

    /// <summary>
    /// Serves /__hugepage: a button that fetches the huge length from the raw route and reads the body.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns>Whether the request was the page.</returns>
    public async Task<bool> TryServePageAsync(HttpContext context)
    {
        if (context.Request.Path.Value is not "/__hugepage")
        {
            return false;
        }

        string page = "<!doctype html><html><head><title>huge lab</title></head><body><h1>huge lab</h1>" +
            "<button id=\"huge-length\" onclick=\"fetch('" + Address + "__huge/length').then(function(r){return r.arrayBuffer();})\">" +
            "Huge length</button>" +
            "<button id=\"small-length\" onclick=\"fetch('" + Address + "__huge/small').then(function(r){return r.arrayBuffer();})\">" +
            "Small length</button></body></html>";
        context.Response.StatusCode = 200;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _listener.Dispose();
        _stop.Dispose();
    }

    // Reads the head of one request and answers it with the huge length, then closes the connection.
    private static async Task AnswerAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                byte[] buffer = new byte[8192];
                StringBuilder head = new();
                while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read is 0)
                    {
                        return;
                    }

                    _ = head.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                bool small = head.ToString().StartsWith("GET /__huge/small ", StringComparison.Ordinal);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(small ? SmallLengthAnswer : HugeLengthAnswer), ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser went away: nothing to answer.
            }
        }
    }

    // Accepts the connections of the raw route until the route stops.
    private async Task ServeAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(async () => await AnswerAsync(client, ct).ConfigureAwait(false), CancellationToken.None);
        }
    }
}
