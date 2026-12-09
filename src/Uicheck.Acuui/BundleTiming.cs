using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Uicheck.Core.Browser;

namespace Uicheck.Acuui;

/// <summary>
/// The timing of the bundle of a screen: the first resource-timing entry of the page whose path
/// matches the glob of the bundle, with the bytes it took over the wire and the way it came. The
/// page is untrusted: an answer that is not the shape of the read gives no timing.
/// </summary>
internal static class BundleTiming
{
    /// <summary>
    /// The timing of the bundle of the screen as the document shows it now; null when it does
    /// not tell it, or tells it beyond the bounds.
    /// </summary>
    /// <param name="frame">The frame of the screen: the document that fetched the bundle.</param>
    /// <param name="screen">The screen id, as the glob of the bundle carries it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The bytes over the wire and the way the bundle came; null without a timing.</returns>
    public static async Task<(long TransferSize, string DeliveryType)?> ReadAsync(
        IFrame frame,
        string screen,
        CancellationToken cancellationToken)
    {
        string glob = "/Scripts/Screens/" + screen + ".*.bundle.js";
        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(
                    frame.EvaluateAsync<string>(
                        "JSON.stringify(performance.getEntriesByType('resource').map(e => ({"
                        + " name: e.name,"
                        + " transferSize: typeof e.transferSize === 'number' ? e.transferSize : -1,"
                        + " deliveryType: e.deliveryType || '' })))"),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            // The page does not tell it; a page that does not answer in time is the timeout of
            // the command.
            return null;
        }

        return string.IsNullOrEmpty(json) ? null : First(json, glob);
    }

    // The first entry of the resource timing whose path matches the glob of the bundle.
    private static (long TransferSize, string DeliveryType)? First(string json, string glob)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind is not JsonValueKind.Array)
            {
                return null;
            }

            foreach (JsonElement entry in document.RootElement.EnumerateArray())
            {
                if (EntryOf(entry, glob) is { } timing)
                {
                    return timing;
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or RegexMatchTimeoutException)
        {
            return null;
        }

        return null;
    }

    // One entry of the resource timing, when its path matches the glob of the bundle.
    private static (long TransferSize, string DeliveryType)? EntryOf(JsonElement entry, string glob)
    {
        if (entry.ValueKind is not JsonValueKind.Object
            || !entry.TryGetProperty("name", out JsonElement name)
            || name.ValueKind is not JsonValueKind.String
            || !Uri.TryCreate(name.GetString(), UriKind.Absolute, out Uri? uri)
            || !UrlGlob.IsMatch(glob, uri.AbsolutePath))
        {
            return null;
        }

        long size = entry.TryGetProperty("transferSize", out JsonElement transfer)
            && transfer.ValueKind is JsonValueKind.Number
            && transfer.TryGetInt64(out long value)
                ? value
                : -1;
        string delivery = entry.TryGetProperty("deliveryType", out JsonElement kind)
            && kind.ValueKind is JsonValueKind.String
                ? kind.GetString() ?? string.Empty
                : string.Empty;
        return (size, delivery);
    }
}
