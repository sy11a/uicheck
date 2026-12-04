using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The window in which the core makes a page in the context of a <see cref="TabList"/>: the
/// context reports the page before the call that makes it returns, so every page that comes
/// meanwhile is held. The maker claims its own page (a probe page is never a tab; a page of a
/// new tab is adopted by the maker); at the end of the window the pages held and not claimed
/// that are still open become tabs of the site, in the order they came.
/// </summary>
[CLSCompliant(false)]
public sealed class TabMaking : IDisposable
{
    private readonly TabList _list;

    // The pages the claimed pages of the window opened, and the pages those opened, while the
    // window is open: claimed and kept open until it ends. Under the gate.
    private readonly List<IPage> _popups = [];
    private readonly Lock _gate = new();
    private bool _closed;
    private int _ended;

    internal TabMaking(TabList list) => _list = list;

    /// <summary>
    /// Claims the page the core made: it is never a tab of the site.
    /// </summary>
    /// <param name="page">The page the core made.</param>
    public void Claim(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _list.Claim(page);
    }

    /// <summary>
    /// Claims a page the core made and keeps to itself (the page of the probe of the login): it is
    /// never a tab of the site, and neither is any page it opens, nor any page those open, at any
    /// depth. Such a page is claimed as its opener reports it: it records nothing, counts for no
    /// cap, and stays open, so the pages it opens in turn are reported by it too, until the window
    /// ends; then every one of them is closed, without a wait. A page reported after the window
    /// ended is let go (claimed and closed, a tab of it dropped unsaid) as it comes.
    /// </summary>
    /// <param name="page">The page the core made.</param>
    public void ClaimWithPopups(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _list.Claim(page);
        _list.Follow(page);
        Follow(page);
    }

    /// <summary>
    /// Ends the window once: the popups of its claimed pages are closed, and the pages held and
    /// not claimed become tabs of the site.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _ended, 1) is not 0)
        {
            return;
        }

        IPage[] popups;
        lock (_gate)
        {
            _closed = true;
            popups = [.. _popups];
            _popups.Clear();
        }

        foreach (IPage popup in popups)
        {
            _list.Discard(popup);
        }

        _list.EndMaking();
    }

    // Follows the popups of a page of the core's own (see ClaimWithPopups). The handler runs on the
    // thread of the events of the browser and never throws: the claim and the let-go touch the
    // list under its gate, and a close goes on alone.
    private void Follow(IPage page) => page.Popup += (_, popup) => Popped(popup);

    // A page of the core's own opened a popup: claimed and followed while the window is open, let
    // go once it ended.
    private void Popped(IPage popup)
    {
        _list.Follow(popup);
        Follow(popup);
        bool kept;
        lock (_gate)
        {
            kept = !_closed;
            if (kept)
            {
                _popups.Add(popup);
            }
        }

        if (kept)
        {
            _list.Claim(popup);
            return;
        }

        _list.Discard(popup);
    }
}
