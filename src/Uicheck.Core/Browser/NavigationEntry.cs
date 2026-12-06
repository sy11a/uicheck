using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The URL the document of the main frame of a page was loaded with, from its navigation entry: a
/// change of the history in place does not change it. It is read in a world of its own, an
/// isolated world of the main frame made over the protocol of the browser for the read, where no
/// script of the page runs: no script of the page redefines what the read calls there. The
/// browser of the host is Chromium, which speaks that protocol.
/// </summary>
public static class NavigationEntry
{
    // The name of the world of the read. Playwright takes up only worlds of its own names, so
    // this world is never one of its worlds.
    private const string World = "uicheck-entry";

    // The read in the world: the name of the first navigation entry, cut to the bound given, or
    // null when the document has none.
    private const string Script = """
        (() => {
          const entry = performance.getEntriesByType('navigation')[0];
          return entry && typeof entry.name === 'string' ? entry.name.slice(0, MAX_URL) : null;
        })()
        """;

    /// <summary>
    /// Reads the URL the document of the main frame of the page was loaded with, within the
    /// bound. The session of the protocol is attached for the read and detached after it in every
    /// case; a detach goes on without a waiter.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="max">The most characters of the URL the read gives back: a longer URL is cut
    /// to that many.</param>
    /// <param name="wait">The time the read may take.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The URL, cut to <paramref name="max"/> characters; null when the document has no
    /// navigation entry.</returns>
    /// <exception cref="PlaywrightException">The entry was not read: the page closed, the
    /// document went in the read, or the browser answered otherwise than the read asks.</exception>
    /// <exception cref="TimeoutException">The read did not end within the bound.</exception>
    /// <exception cref="OperationCanceledException">The command was stopped.</exception>
    [CLSCompliant(false)]
    public static async Task<string?> ReadAsync(IPage page, int max, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        long start = TimeProvider.System.GetTimestamp();

        // Either the read takes the session of the protocol, or the attach sees that nobody waits
        // any more and detaches it itself.
        HandOver handOver = new();
        Task<ICDPSession> made = AttachAsync();
        ICDPSession? cdp = null;
        try
        {
            cdp = await PageCall.BoundAsync(made, Left(start, wait), cancellationToken).ConfigureAwait(false);
            return await ReadInWorldAsync(cdp, max, start, wait, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (cdp is null && handOver.Abandon())
            {
                // The session of the protocol came as the wait stopped.
                cdp = await made.ConfigureAwait(false);
            }

            if (cdp is not null)
            {
                HandOver.Observe(cdp.DetachAsync());
            }
        }

        // Attaches the session of the protocol: a session that comes after nobody waits any more
        // detaches itself.
        async Task<ICDPSession> AttachAsync()
        {
            ICDPSession attached = await page.Context.NewCDPSessionAsync(page).ConfigureAwait(false);
            if (!handOver.Claim())
            {
                HandOver.Observe(attached.DetachAsync());
                throw new OperationCanceledException(cancellationToken);
            }

            return attached;
        }
    }

    // The read itself on an attached session: the main frame, a world of the read in it, and the
    // script in that world, each within the time left of the bound.
    private static async Task<string?> ReadInWorldAsync(
        ICDPSession cdp,
        int max,
        long start,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        string frame = FrameOf(await SendAsync(cdp, "Page.getFrameTree", args: null, start, wait, cancellationToken)
            .ConfigureAwait(false));
        int context = ContextOf(await SendAsync(
                cdp,
                "Page.createIsolatedWorld",
                new Dictionary<string, object>(StringComparer.Ordinal) { ["frameId"] = frame, ["worldName"] = World },
                start,
                wait,
                cancellationToken)
            .ConfigureAwait(false));
        string expression = Script.Replace("MAX_URL", max.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return ValueOf(await SendAsync(
                cdp,
                "Runtime.evaluate",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["expression"] = expression,
                    ["contextId"] = context,
                    ["returnByValue"] = true,
                    ["awaitPromise"] = false,
                },
                start,
                wait,
                cancellationToken)
            .ConfigureAwait(false));
    }

    // One call of the protocol within the time left of the bound.
    private static async Task<JsonElement?> SendAsync(
        ICDPSession cdp,
        string method,
        Dictionary<string, object>? args,
        long start,
        TimeSpan wait,
        CancellationToken cancellationToken)
    {
        JsonElement? answer = await PageCall.BoundAsync(cdp.SendAsync(method, args), Left(start, wait), cancellationToken)
            .ConfigureAwait(false);
        return answer;
    }

    // The time left of the bound from the start.
    private static TimeSpan Left(long start, TimeSpan wait) => wait - TimeProvider.System.GetElapsedTime(start);

    // The id of the main frame in the answer of Page.getFrameTree.
    private static string FrameOf(JsonElement? answer)
    {
        if (answer is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("frameTree", out JsonElement tree)
            && tree.ValueKind is JsonValueKind.Object
            && tree.TryGetProperty("frame", out JsonElement frame)
            && frame.ValueKind is JsonValueKind.Object
            && frame.TryGetProperty("id", out JsonElement id)
            && id.ValueKind is JsonValueKind.String
            && id.GetString() is { Length: > 0 } text)
        {
            return text;
        }

        throw new PlaywrightException("the browser named no main frame");
    }

    // The id of the world in the answer of Page.createIsolatedWorld.
    private static int ContextOf(JsonElement? answer)
    {
        if (answer is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("executionContextId", out JsonElement id)
            && id.ValueKind is JsonValueKind.Number
            && id.TryGetInt32(out int context))
        {
            return context;
        }

        throw new PlaywrightException("the browser made no world for the read");
    }

    // The value of the read in the answer of Runtime.evaluate: a string, or null for a document
    // with no entry. A read that threw, or any other answer, was not read.
    private static string? ValueOf(JsonElement? answer)
    {
        if (answer is not { ValueKind: JsonValueKind.Object } root
            || root.TryGetProperty("exceptionDetails", out _)
            || !root.TryGetProperty("result", out JsonElement result)
            || result.ValueKind is not JsonValueKind.Object
            || !result.TryGetProperty("type", out JsonElement type)
            || type.ValueKind is not JsonValueKind.String)
        {
            throw new PlaywrightException("the entry was not read");
        }

        string? kind = type.GetString();
        if (string.Equals(kind, "string", StringComparison.Ordinal)
            && result.TryGetProperty("value", out JsonElement value)
            && value.ValueKind is JsonValueKind.String)
        {
            return value.GetString();
        }

        if (string.Equals(kind, "object", StringComparison.Ordinal)
            && result.TryGetProperty("subtype", out JsonElement subtype)
            && subtype.ValueKind is JsonValueKind.String
            && string.Equals(subtype.GetString(), "null", StringComparison.Ordinal))
        {
            return null;
        }

        throw new PlaywrightException("the entry was not read");
    }
}
