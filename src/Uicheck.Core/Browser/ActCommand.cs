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
    protected override bool ReadsTab => false;

    /// <inheritdoc/>
    protected override bool OpensPages => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken) =>
        await ClickAsync(address).ConfigureAwait(false);

    /// <summary>
    /// Clicks the element of a resolved address and names the address that was clicked: the
    /// work of the act command, in a session or on the page of a parked test.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <returns>The answer of the act.</returns>
    public static async Task<Answer> ClickAsync(Address address)
    {
        await address.Locator
            .ClickAsync(new LocatorClickOptions { Timeout = (float)_click.TotalMilliseconds })
            .ConfigureAwait(false);

        // The answer names the address as the agent typed it: the concrete locator
        // holds the name of the element of the page, and it is text of the page.
        return new Answer("clicked " + address.Logical, ExitCode.Ok);
    }
}
