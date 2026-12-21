using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The act command: it acts on an element of the page.
/// </summary>
public sealed class ActCommand : ElementCommand
{
    // The time a click may take.
    private static readonly TimeSpan _click = TimeSpan.FromSeconds(10);

    // The most arguments of the act: the address alone. The maximum of the command and the
    // lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 1;

    // The answer when the driver ran out around the click: the click was delivered or may
    // have been. Fixed words, so that no text of the failure or of the page reaches it.
    private const string TimeoutLine = "timeout: act (the click may have been delivered: check before repeating)";

    /// <summary>
    /// Starts the act command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public ActCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "act";

    /// <inheritdoc/>
    protected override int MaxArguments => MaxArgumentCount;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        args.Length > MaxArgumentCount ? TooMany() : null;

    /// <inheritdoc/>
    protected override bool ReadsTab => false;

    /// <inheritdoc/>
    protected override bool OpensPages => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await ClickAsync(address, session.Context.Options.SiteLayer, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Clicks the element of a resolved address and names the address that was clicked: the
    /// work of the act command, in a session or on the page of a parked test. A click whose
    /// driver ran out answers that the click may have been delivered: the page's own work on
    /// it may still be going on, and the click again would be a second one. A target that is
    /// there but disabled answers so at once, never after the wait of the click; so does one
    /// whose control wrapper the layer knows to be disabled.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the act.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> ClickAsync(Address address, ISiteLayer? layer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (await ElementState.RefusalAsync(address, writes: false, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (layer is { } site
            && await site.StateRefusalAsync(address, writes: false, cancellationToken).ConfigureAwait(false) is { } wrapped)
        {
            // The wrapper of a control of the layer may hold the disabled state the element
            // itself does not show: the click would land and do nothing.
            return wrapped;
        }

        try
        {
            await address.Locator
                .ClickAsync(new LocatorClickOptions { Timeout = (float)_click.TotalMilliseconds })
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The driver ran out around the click alone: a failure of the browser keeps its
            // own path, and the line is the fixed words.
            return new Answer(TimeoutLine, ExitCode.Timeout);
        }

        // The answer names the address as the agent typed it: the concrete locator
        // holds the name of the element of the page, and it is text of the page.
        return new Answer("clicked " + address.Logical, ExitCode.Ok);
    }
}
