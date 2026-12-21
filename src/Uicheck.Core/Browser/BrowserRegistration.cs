using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The registration of the commands of the browser in the host: the commands live in
/// their own namespace, and the host knows them through the maker of the browser.
/// </summary>
public static class BrowserRegistration
{
    /// <summary>
    /// Makes the commands of the browser of the host.
    /// </summary>
    /// <param name="browser">The browser of the host: the commands work in it.</param>
    /// <returns>The commands of the browser.</returns>
    [CLSCompliant(false)]
    public static IHostCommand[] Commands(IHostBrowser browser)
    {
        ArgumentNullException.ThrowIfNull(browser);

        return
        [
            new OpenCommand(browser),
            new FindCommand(browser),
            new MenuCommand(browser),
            new TreeCommand(browser),
            new GetCommand(browser),
            new SetCommand(browser),
            new ActCommand(browser),
            new PressCommand(browser),
            new HoverCommand(browser),
            new TabCommand(browser),
            new TabsCommand(browser),
            new FrameCommand(browser),
            new FramesCommand(browser),
            new DialogCommand(browser),
            new NetCommand(browser),
            new ErrorsCommand(browser),
            new CacheCommand(browser),
            new ShotCommand(browser),
            new TopCommand(),
        ];
    }
}
