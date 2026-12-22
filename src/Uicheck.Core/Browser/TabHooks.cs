using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// What a <see cref="TabList"/> calls when its pages do something. Every hook runs outside the
/// gate of the list, on the thread of the event (the thread of the events of the browser for a
/// page the site opened, the thread of the command for a page the core made) and must not throw,
/// except <see cref="Layer"/> for a page the core made, whose exception fails the command.
/// </summary>
[CLSCompliant(false)]
public sealed class TabHooks
{
    /// <summary>
    /// The layer of the site that follows the pages of the session, read when a page comes;
    /// null when there is none.
    /// </summary>
    public Func<IPageListener?>? Layer { get; init; }

    /// <summary>
    /// The number of the mark of the session now: the tables of a new tab start at it.
    /// </summary>
    public Func<int>? Mark { get; init; }

    /// <summary>
    /// The main frame of the page of a tab is at a new URL: the tab, its URL by the rule of the
    /// session, the number of the note (a later note has a greater number), and whether a new
    /// document was loaded for the URL (a navigation the page made itself, a reload) rather than
    /// a change within the old one (a fragment, a state the page pushed).
    /// </summary>
    public Action<Tab, Uri, long, bool>? Navigated { get; init; }

    /// <summary>
    /// The last open tab is gone.
    /// </summary>
    public Action? Emptied { get; init; }

    /// <summary>
    /// The page of a tab raised a native dialog: the hook answers it at once (accept or
    /// dismiss), never leaves it open. Null leaves the dialogs of the pages to the browser
    /// driver, which dismisses them unseen.
    /// </summary>
    public Action<Tab, IDialog>? Dialog { get; init; }
}
