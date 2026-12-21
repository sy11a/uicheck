using System.Text.Json;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The hover command: it moves the mouse over the first element of the address and reads
/// the tooltip the page shows for it, without a wait for one: the <c>title</c> attribute of
/// the element, else the text of the element the <c>aria-describedby</c> of it names. A page
/// that carries neither answers that there is no tooltip. The command never guesses a shape
/// of the page: what it reads are the two places the page itself names a tooltip in.
/// </summary>
public sealed class HoverCommand : ElementCommand
{
    // The most arguments of the hover: the address alone. The maximum of the command and the
    // lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 1;

    // The most characters of the text of a tooltip: the rest is cut, as the text of the page is.
    private const int MaxTooltipChars = 512;

    // The largest body of a script answer the command reads.
    private const int MaxJson = 64 * 1024;

    // The read of the tooltip of an element: its title, else the text of the first element
    // its aria-describedby names that has any, in one call of the page.
    private const string TooltipScript = """
        (element) => {
          const clean = t => (t || '').replace(/\s+/g, ' ').trim().slice(0, 512);
          const title = clean(element.getAttribute('title'));
          if (title) {
            return JSON.stringify({ t: title });
          }
          const ids = (element.getAttribute('aria-describedby') || '').split(/\s+/).filter(Boolean);
          for (const id of ids) {
            const d = document.getElementById(id);
            if (d) {
              const text = clean(d.textContent);
              if (text) {
                return JSON.stringify({ t: text });
              }
            }
          }
          return JSON.stringify({ t: null });
        }
        """;

    /// <summary>
    /// Starts the hover command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public HoverCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "hover";

    /// <inheritdoc/>
    protected override int MaxArguments => MaxArgumentCount;

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        // The mouse moves over the first element of the address: the address is waited for
        // and the frame checked before, as the work of every element command is.
        await PageCall
            .BoundAsync(address.Locator.HoverAsync(), PageCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        string? tooltip = await TooltipAsync(address.Locator, cancellationToken).ConfigureAwait(false);
        return new Answer(
            "hovered " + address.Logical + "; " + (tooltip is null ? "no tooltip" : "tooltip " + PageText.Quote(tooltip, MaxTooltipChars)),
            ExitCode.Ok);
    }

    // The tooltip of the first element of the locator: null when the page names none. A page
    // that does not answer in time is the timeout of the command; a page whose script failed
    // has no tooltip to name.
    private static async Task<string?> TooltipAsync(ILocator locator, CancellationToken cancellationToken)
    {
        string? json;
        try
        {
            json = await PageCall
                .BoundAsync(
                    locator.EvaluateAsync<string?>(TooltipScript),
                    PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            return null;
        }

        return Text(json);
    }

    // The text of an answer of the script: the t of its JSON object; null when the answer is
    // not one, or when it names no text.
    private static string? Text(string? json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxJson)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind is JsonValueKind.Object
                && document.RootElement.TryGetProperty("t", out JsonElement text)
                && text.ValueKind is JsonValueKind.String
                && text.GetString() is { Length: > 0 } value
                ? value
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
