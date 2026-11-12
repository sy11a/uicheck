namespace Uicheck.Core.Host;

/// <summary>
/// The layer of a site as the host of the site sees it: it gives the commands of the
/// layer to the host, and a command of the layer replaces a command of the core that has
/// the same name (decision 0002 B3).
/// </summary>
[CLSCompliant(false)]
public interface IHostLayer : ISiteLayer
{
    /// <summary>
    /// The commands of the layer: they join the commands of the browser of the host.
    /// </summary>
    /// <param name="host">The browser of the host: the commands of the layer work in it.</param>
    /// <returns>The commands of the layer.</returns>
    IReadOnlyList<IHostCommand> Commands(IHostBrowser host);
}
