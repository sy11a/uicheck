using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The maker of the browser of the host: it gives the browser of the host and the
/// commands of it (decision 0002 B4, B6). The layer that owns the process asks for it
/// and the host takes it from its options: nothing registers itself behind the back of
/// the host.
/// </summary>
public static class BrowserFactory
{
    /// <summary>
    /// Makes the browser of the host and the commands of it.
    /// </summary>
    /// <param name="profile">The profile of the site: it holds the channel of the browser.</param>
    /// <returns>The browser of the host and the commands of it.</returns>
    [CLSCompliant(false)]
    public static (IHostBrowser Browser, IReadOnlyList<IHostCommand> Commands)? Create(SiteProfile? profile)
    {
        HostBrowser browser = new(profile);
        return (browser, BrowserRegistration.Commands(browser));
    }
}
