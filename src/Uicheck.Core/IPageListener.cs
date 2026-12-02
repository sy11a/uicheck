using Microsoft.Playwright;

namespace Uicheck.Core;

/// <summary>
/// A site layer that follows the pages of a session from their start: the browser of a session
/// gives it every page of its context once. A page the core makes (the first one, the one made
/// after a restart of the browser or of the page, and the page of a new tab) comes on the thread
/// of the command that makes it, where the core wires its own page events, before the page
/// navigates: the layer sees every navigation and request of it, the first one too. A page the
/// site opens (a popup, a link to a new tab) comes from the page event of the context, on the
/// thread of the events of the browser, as soon as Playwright reports it: after its first
/// document committed, so the layer has missed the request and the response of that document
/// and its first navigation. One that comes while the core makes a page of its own (a probe of
/// the login, a new tab) comes when that making ends, on the thread of the command, and may have
/// missed more. A layer that does not follow pages does not implement it.
/// </summary>
[CLSCompliant(false)]
public interface IPageListener
{
    /// <summary>
    /// Follows a page of the session; called once per page. It subscribes to events of the page
    /// and returns: it awaits nothing and calls no method of the page. An exception out of it
    /// fails the command that made the page, as the exception of any call of the layer does; for
    /// a page the site opened, it closes that page instead (the next answer says
    /// <c>closed tab t&lt;n&gt; (unfollowed)</c>).
    /// </summary>
    /// <param name="page">The new page of the session.</param>
    void Listen(IPage page);
}
