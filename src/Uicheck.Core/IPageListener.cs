using Microsoft.Playwright;

namespace Uicheck.Core;

/// <summary>
/// A site layer that follows the pages of a session from their start: the browser of a session
/// gives it every page it makes (the first one, and the one made after a restart of the browser
/// or of the page) where the core wires its own page events, before the page navigates. A layer
/// sees so every navigation and request of the page, the first one too. A layer that does not
/// follow pages does not implement it.
/// </summary>
[CLSCompliant(false)]
public interface IPageListener
{
    /// <summary>
    /// Follows a page of the session; called once per page, before its first navigation, on the
    /// thread of the command that makes the page. It subscribes to events of the page and
    /// returns: it awaits nothing and calls no method of the page. An exception out of it fails
    /// the command that made the page, as the exception of any call of the layer does.
    /// </summary>
    /// <param name="page">The new page of the session.</param>
    void Listen(IPage page);
}
