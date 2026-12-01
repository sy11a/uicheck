using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The widget addresses on the page of a dashboard: the widget an address names, and what each
/// command gets from it. Every widget is read the same way, whatever its type: a widget is
/// matched by its caption or its GUID, never by its type token, and an empty slot is never
/// matched. Page text reaches an answer only quoted.
/// </summary>
internal static class WidgetReads
{
    // The most GUIDs the answer of an ambiguous address names.
    private const int MaxNamed = 8;

    /// <summary>
    /// The refusal of a command that takes no such widget address, before the page is read:
    /// <c>act</c>, <c>set</c> and <c>press</c> take none (a widget is no element that takes the
    /// focus: a key would go elsewhere), <c>shot</c> takes no attribute address.
    /// </summary>
    /// <param name="command">The name of the command.</param>
    /// <param name="address">The widget address.</param>
    /// <returns>The refusal, exit code 2; null when the command takes the address.</returns>
    public static AddressResolution? Refusal(string command, WidgetAddress address)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(address);
        if (command is "act" or "set" or "press")
        {
            return AcuuiLayer.Failure(command + " takes no widget address in v1", ExitCode.Usage);
        }

        return command is "shot" && address.Attribute is not null
            ? AcuuiLayer.Failure("shot takes no attribute address", ExitCode.Usage)
            : null;
    }

    /// <summary>
    /// Resolves a widget address. A text that starts as one but breaks the grammar is refused
    /// (<c>bad widget address: &lt;reason&gt;</c>, exit 2) and never becomes a find of the core; a
    /// command that takes no such address is refused next; then the page must be the page of the
    /// dashboards (<c>not a dashboard page: &lt;addr&gt;</c>, exit 2) and the layer must know
    /// which dashboard it shows (<see cref="DashboardWatches.NotIdentified"/>, exit 3).
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="site">The base URL of the site; null when the layer has none yet.</param>
    /// <param name="dashboards">The watches of the pages of the layer.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the text is not a widget address; otherwise its resolution. A page that
    /// does not answer the read of its widgets within the bound of the ready wait answers as a
    /// dashboard that is not ready (exit 4).</returns>
    public static async Task<AddressResolution?> ResolveAsync(
        IPage page,
        string command,
        string text,
        Uri? site,
        DashboardWatches dashboards,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(dashboards);
        if (DashboardAddress.Parse(text) is not { } parsed)
        {
            return null;
        }

        if (parsed.Address is not { } address)
        {
            return AcuuiLayer.Failure("bad widget address: " + parsed.Refusal, ExitCode.Usage);
        }

        if (Refusal(command, address) is { } refused)
        {
            return refused;
        }

        Uri known = site ?? throw new InvalidOperationException(AcuuiLayer.NoSite);
        if (!Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url) || !ScreenAddress.IsDashboardPage(url, known))
        {
            return AcuuiLayer.Failure("not a dashboard page: " + text, ExitCode.Usage);
        }

        if (await dashboards.FindAsync(page, known, cancellationToken).ConfigureAwait(false) is not { Identity: { } shown })
        {
            return AcuuiLayer.Failure(DashboardWatches.NotIdentified, ExitCode.Unavailable);
        }

        return await WidgetAsync(page, command, text, address, shown, cancellationToken).ConfigureAwait(false);
    }

    // Resolves a widget address on the page of a dashboard the layer identified. get of a widget
    // answers its visible text, quoted; any other command gets the widget element.
    private static async Task<AddressResolution> WidgetAsync(
        IPage page,
        string command,
        string text,
        WidgetAddress address,
        DashboardIdentity shown,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DashboardWidgetList? list = await DashboardPage
            .WidgetsAsync(page, AcuuiLayer.ReadyTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (list is null)
        {
            // The page did not answer within the bound of the ready wait, or answered beyond its
            // bounds: a failure of the page, not a miss of the address. A closed page fails the
            // command as a closed page does.
            if (page.IsClosed)
            {
                await DashboardPage.ClosedAsync(page).ConfigureAwait(false);
            }

            Answer notReady = DashboardPage.NotReady(shown);
            return AcuuiLayer.Failure(notReady.Line, notReady.Code);
        }

        List<DashboardWidget> matches =
            [.. list.Widgets.Where(widget => widget.Content is not WidgetContent.Empty && address.Names(widget.Guid, widget.Caption))];
        if (matches.Count is 0)
        {
            return AcuuiLayer.Failure("not found: " + text + " (no such widget)", ExitCode.CheckFalse);
        }

        // Two widgets of one caption are ambiguous even when one is not shown: the GUID form
        // names one of them.
        if (matches.Count > 1)
        {
            return Ambiguous(text, matches);
        }

        DashboardWidget found = matches[0];
        if (!found.Shown)
        {
            return AcuuiLayer.Failure("not shown: " + text, ExitCode.CheckFalse);
        }

        if (address.HasRow)
        {
            return found.Content is WidgetContent.Rows
                ? AcuuiLayer.Failure("widget rows not read yet: " + text, ExitCode.Usage)
                : AcuuiLayer.Failure("not found: " + text + " (no rows)", ExitCode.CheckFalse);
        }

        if (command is "get")
        {
            return new() { Direct = new(PageText.Quote(found.Text), ExitCode.Ok) };
        }

        string concrete = WidgetSelector(found.Id);
        return AcuuiLayer.Ok(page.Locator(concrete), text, concrete, count: 1);
    }

    /// <summary>
    /// The selector of the element of a widget.
    /// </summary>
    /// <param name="id">The GUID of the widget as the page writes it; it must pass
    /// <see cref="WidgetAddress.IsGuidText"/>.</param>
    /// <returns>The selector, for example <c>#dashboard-container [id="DashboardWidget-&lt;GUID&gt;"]</c>.</returns>
    public static string WidgetSelector(string id)
    {
        if (!WidgetAddress.IsGuidText(id))
        {
            throw new ArgumentException("not a GUID", nameof(id));
        }

        return "#dashboard-container [id=\"DashboardWidget-" + id + "\"]";
    }

    // The answer of an address that names more than one widget: their GUIDs, which passed the
    // rule of the GUIDs, so they may reach the answer as they are.
    private static AddressResolution Ambiguous(string text, List<DashboardWidget> matches)
    {
        string named = string.Join(' ', matches.Take(MaxNamed).Select(widget => "#" + widget.Id));
        if (matches.Count > MaxNamed)
        {
            named += " +" + (matches.Count - MaxNamed).ToString(CultureInfo.InvariantCulture) + " more";
        }

        return AcuuiLayer.Failure(
            matches.Count.ToString(CultureInfo.InvariantCulture) + " widgets match " + text + ": " + named + " (ambiguous)",
            ExitCode.Usage);
    }
}
