namespace Uicheck.Core.Host;

/// <summary>
/// The browser of the host and the commands of it: the layer that owns the process makes
/// them, and the host keeps them here (decision 0002 B4, B6). Nothing registers itself:
/// the host asks for them, and a host without a maker has neither.
/// </summary>
[CLSCompliant(false)]
public sealed record HostBrowserRegistry(IHostBrowser? Browser, IReadOnlyList<IHostCommand> Commands)
{
    /// <summary>
    /// The browser of the host and the commands of it that a host without a maker has:
    /// no browser and no command of the browser.
    /// </summary>
    public static HostBrowserRegistry Empty { get; } = new(Browser: null, Commands: []);
}
