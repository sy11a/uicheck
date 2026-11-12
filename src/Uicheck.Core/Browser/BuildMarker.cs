using System.Globalization;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The build of a site as the page tells it: the marker of the profile says where the
/// page keeps it, a JS expression or a meta tag (decision 0002 B7).
/// </summary>
public static class BuildMarker
{
    /// <summary>
    /// Reads the build of the page. Null when the page does not tell the build.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="marker">The marker of the profile: <c>js:</c> or <c>meta:</c>.</param>
    /// <returns>The build as the page tells it.</returns>
    [CLSCompliant(false)]
    public static async Task<string?> ReadAsync(IPage page, string? marker)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (marker is null)
        {
            return null;
        }

        try
        {
            if (marker.StartsWith("js:", StringComparison.Ordinal))
            {
                string expression = marker[3..];
                if (expression.Length is 0)
                {
                    return null;
                }

                object? value = await page.EvaluateAsync<object?>(expression).ConfigureAwait(false);
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            }

            if (marker.StartsWith("meta:", StringComparison.Ordinal))
            {
                string name = marker[5..];
                if (name.Length is 0)
                {
                    return null;
                }

                return await page.EvaluateAsync<string?>(
                    "name => { for (const m of document.querySelectorAll('meta')) { if (m.getAttribute('name') === name) { return m.getAttribute('content'); } } return null; }",
                    name)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The page does not tell the build: the answer of the command goes without it.
            return null;
        }

        return null;
    }
}
