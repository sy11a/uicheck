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

    // The bytes of the JSON body of /__huge/tiny, under the cap of a body (8 MiB).
    private const int TinyBodyBytes = 3_000_000;

    // /__huge/tiny: a JSON body of 3 000 000 bytes whose status is "Huge", chunked in chunks of one byte, so the
    // framing ("1\r\n" + byte + "\r\n") makes it 18 000 005 bytes on the wire, over twice the cap of a body. Built once.
    private static readonly Lazy<byte[]> _tinyChunkedAnswer = new(() => TinyChunkedAnswer());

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
    /// Serves /__hugepage: buttons that fetch from the raw route and read the body, then ask
    /// FixtureServer.BigBodyCamePath of the fixture.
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
            "<script>function came(){fetch('" + FixtureServer.BigBodyCamePath + "');}</script>" +
            "<button id=\"huge-length\" onclick=\"fetch('" + Address + "__huge/length').then(function(r){return r.arrayBuffer();}).then(came,came)\">" +
            "Huge length</button>" +
            "<button id=\"small-length\" onclick=\"fetch('" + Address + "__huge/small').then(function(r){return r.arrayBuffer();}).then(came,came)\">" +
            "Small length</button>" +
            "<button id=\"tiny-chunked\" onclick=\"fetch('" + Address + "__huge/tiny').then(function(r){return r.arrayBuffer();}).then(came,came)\">" +
            "Tiny chunked</button></body></html>";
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

                string request = head.ToString();
                byte[] answer = request.StartsWith("GET /__huge/tiny ", StringComparison.Ordinal)
                    ? _tinyChunkedAnswer.Value
                    : Encoding.ASCII.GetBytes(request.StartsWith("GET /__huge/small ", StringComparison.Ordinal) ? SmallLengthAnswer : HugeLengthAnswer);
                await stream.WriteAsync(answer, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser went away: nothing to answer.
            }
        }
    }

    // The whole answer of /__huge/tiny: the head, the body in chunks of one byte, the last chunk.
    private static byte[] TinyChunkedAnswer()
    {
        byte[] head = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "Content-Type: application/json\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n" +
            "\r\n");
        byte[] start = Encoding.ASCII.GetBytes("{\"status\":\"Huge\",\"pad\":\"");
        byte[] end = Encoding.ASCII.GetBytes("\"}");
        byte[] last = Encoding.ASCII.GetBytes("0\r\n\r\n");
        byte[] answer = new byte[head.Length + (TinyBodyBytes * 6) + last.Length];
        head.CopyTo(answer, 0);
        byte[] body = new byte[TinyBodyBytes];
        body.AsSpan().Fill((byte)'x');
        start.CopyTo(body, 0);
        end.CopyTo(body, TinyBodyBytes - end.Length);
        int at = head.Length;
        foreach (byte value in body)
        {
            answer[at] = (byte)'1';
            answer[at + 1] = (byte)'\r';
            answer[at + 2] = (byte)'\n';
            answer[at + 3] = value;
            answer[at + 4] = (byte)'\r';
            answer[at + 5] = (byte)'\n';
            at += 6;
        }

        last.CopyTo(answer, at);
        return answer;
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
