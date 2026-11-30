using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Uicheck.Fixture.Host;

// FixtureServer on the site port, and a second Kestrel listener on 127.0.0.1 (the control port) with the switches,
// /state, /truth, /requests and /stop. The site port never answers a control route: the agent under test cannot reach them.
internal static class FixtureHost
{
    private const string Usage = "usage: Uicheck.Fixture.Host [--port <n>] [--control-port <n>]   (0 or absent: a free port)";

    /// <summary>
    /// Starts both listeners, writes the start line to <paramref name="output"/> and serves until
    /// <paramref name="stop"/> fires or the control port gets POST /stop.
    /// </summary>
    /// <returns>0 after a clean stop, 1 when a port could not be bound, 2 on bad arguments.</returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (!TryParse(args, out int port, out int controlPort, out string? problem))
        {
            await error.WriteLineAsync(problem + "\n" + Usage).ConfigureAwait(false);
            return 2;
        }

        FixtureServer server;
        try
        {
            server = await FixtureServer.StartAsync(port, [], stop).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            await error.WriteLineAsync("fixture: the site port " + port.ToString(CultureInfo.InvariantCulture) + " could not be bound: " + ex.Message).ConfigureAwait(false);
            return 1;
        }

        await using (server.ConfigureAwait(false))
        {
            TaskCompletionSource stopRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
            WebApplication control = BuildControl(controlPort, server, stopRequested);
            await using (control.ConfigureAwait(false))
            {
                try
                {
                    await control.StartAsync(stop).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    await error.WriteLineAsync("fixture: the control port " + controlPort.ToString(CultureInfo.InvariantCulture) + " could not be bound: " + ex.Message).ConfigureAwait(false);
                    return 1;
                }

                string controlAddress = new Uri(control.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).AbsoluteUri;
                await output.WriteLineAsync("fixture site=" + server.BaseAddress.AbsoluteUri + " control=" + controlAddress).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);

                CancellationTokenRegistration onStop = stop.Register(() => stopRequested.TrySetResult());
                await using (onStop.ConfigureAwait(false))
                {
                    await stopRequested.Task.ConfigureAwait(false);
                }

                await control.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        return 0;
    }

    /// <summary>
    /// Reads --port and --control-port; each is optional, 0 means a free port.
    /// </summary>
    public static bool TryParse(IReadOnlyList<string> args, out int port, out int controlPort, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(args);
        port = 0;
        controlPort = 0;
        problem = null;
        for (int i = 0; i < args.Count; i += 2)
        {
            string name = args[i];
            if (name is not ("--port" or "--control-port"))
            {
                problem = "fixture: unknown argument " + name;
                return false;
            }

            if (i + 1 >= args.Count || !int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value > 65535)
            {
                problem = "fixture: " + name + " needs a port number from 0 to 65535";
                return false;
            }

            if (name is "--port")
            {
                port = value;
            }
            else
            {
                controlPort = value;
            }
        }

        return true;
    }

    private static WebApplication BuildControl(int controlPort, FixtureServer server, TaskCompletionSource stopRequested)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:" + controlPort.ToString(CultureInfo.InvariantCulture));
        _ = builder.Logging.ClearProviders();
        WebApplication control = builder.Build();
        control.Run(async context => await HandleControlAsync(context, server, stopRequested).ConfigureAwait(false));
        return control;
    }

    private static async Task HandleControlAsync(HttpContext context, FixtureServer server, TaskCompletionSource stopRequested)
    {
        string path = context.Request.Path.Value ?? "/";
        object? answer = await AnswerAsync(context.Request, path, server).ConfigureAwait(false);
        if (answer is null)
        {
            bool known = path is "/state" or "/truth" or "/requests" or "/deploy" or "/pin-shell" or "/break-save" or "/reset" or "/invalidate-logins" or "/stop";
            await JsonHead(context, known ? 405 : 404)
                .WriteAsync(JsonSerializer.Serialize(new { error = known ? "method not allowed" : "not found" }) + "\n", context.RequestAborted)
                .ConfigureAwait(false);
            return;
        }

        if (answer is BadRequest bad)
        {
            await JsonHead(context, 400).WriteAsync(JsonSerializer.Serialize(new { error = bad.Error }) + "\n", context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await JsonHead(context, 200).WriteAsync(JsonSerializer.Serialize(answer) + "\n", context.RequestAborted).ConfigureAwait(false);
        if (path is not "/stop")
        {
            return;
        }

        await context.Response.CompleteAsync().ConfigureAwait(false);
        _ = stopRequested.TrySetResult();
    }

    // The answer of a control route, a BadRequest (400) for a route with a bad query, or null when no route has that
    // method and path.
    private static async Task<object?> AnswerAsync(HttpRequest request, string path, FixtureServer server)
    {
        switch ((request.Method.ToUpperInvariant(), path))
        {
            case ("GET", "/state"):
                return new { build = server.Build, requests = server.RequestedPaths.Count };
            case ("GET", "/truth"):
                return Truth.Facts;
            case ("GET", "/requests"):
                return Requests(QueryValue(request.QueryString.Value, "path"), server);
            case ("POST", "/deploy"):
                {
                    await server.DeployAsync().ConfigureAwait(false);
                    return new { build = server.Build };
                }

            case ("POST", "/pin-shell"):
                {
                    (string build, string pinned) = await server.PinShellAsync().ConfigureAwait(false);
                    return new { build, pinned };
                }

            case ("POST", "/break-save"):
                {
                    await server.BreakSaveAsync().ConfigureAwait(false);
                    return new { saveBroken = true };
                }

            case ("POST", "/reset"):
                {
                    await server.ResetSwitchesAsync().ConfigureAwait(false);
                    server.ClearRequestLog();
                    return new { build = server.Build, pinned = (string?)null, saveBroken = false };
                }

            case ("POST", "/invalidate-logins"):
                {
                    server.InvalidateLoginSessions();
                    return new { loginsInvalidated = true };
                }

            case ("POST", "/stop"):
                return new { stopping = true };
            default:
                return null;
        }
    }

    // GET /requests?path=<exact request path>: the site requests of that path in the log, in the order they came, with
    // the x-click header of each (null when it had none). A missing or empty path is a bad request.
    private static object Requests(string path, FixtureServer server)
    {
        if (path.Length is 0)
        {
            return new BadRequest("requests needs ?path=<exact request path>");
        }

        string?[] clicks = [.. server.RequestLog.Where(request => string.Equals(request.Path, path, StringComparison.Ordinal)).Select(request => request.Click)];
        return new { path, count = clicks.Length, clicks };
    }

    // The first value of the name in a query string ("?a=1&b=2"), unescaped; empty when it is not there.
    private static string QueryValue(string? query, string name)
    {
        foreach (string pair in (query ?? string.Empty).TrimStart('?').Split('&'))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            string key = equals < 0 ? pair : pair[..equals];
            if (string.Equals(Unescape(key), name, StringComparison.Ordinal))
            {
                return equals < 0 ? string.Empty : Unescape(pair[(equals + 1)..]);
            }
        }

        return string.Empty;
    }

    private static string Unescape(string part) => Uri.UnescapeDataString(part.Replace('+', ' '));

    // A control route refused for its query: 400 with {"error":...}.
    private sealed record BadRequest(string Error);

    // The head of a JSON answer: the status, the type and no caching.
    private static HttpResponse JsonHead(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        context.Response.Headers.CacheControl = "no-store";
        return context.Response;
    }
}
