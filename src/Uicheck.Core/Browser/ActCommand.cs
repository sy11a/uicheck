using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The act command: it acts on an element of the page (decision 0002 B6).
/// </summary>
public sealed class ActCommand : ElementCommand
{
    // The time a click may take.
    private static readonly TimeSpan _click = TimeSpan.FromSeconds(10);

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

    /// <summary>
    /// Runs the act command on a page without a session (decision 0002 B11). The caller owes
    /// the probe of the login and the map of the exceptions that <see cref="BrowserCommand"/>
    /// gives the host.
    /// </summary>
    /// <param name="page">The page the step runs in.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="args">The arguments of the command: the address first.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IPage page,
        ISiteLayer? layer,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        return await RunOnPageAsync(
            page,
            layer,
            "act",
            args,
            async address => await ClickAsync(address).ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await ClickAsync(address).ConfigureAwait(false);

    // Clicks the element and names the address that was clicked.
    private static async Task<Answer> ClickAsync(Address address)
    {
        await address.Locator
            .ClickAsync(new LocatorClickOptions { Timeout = (float)_click.TotalMilliseconds })
            .ConfigureAwait(false);

        // The answer names the address as the agent typed it: the concrete locator
        // holds the name of the element of the page, and it is text of the page.
        return new Answer("clicked " + address.Logical, ExitCode.Ok);
    }
}
