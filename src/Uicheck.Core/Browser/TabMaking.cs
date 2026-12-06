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

    /// <summary>
    /// Lets go of a page whose making nobody waits for any more, and owns the window from now on.
    /// The context may have reported the page already, so it is held in the window: the window
    /// stays open until the making ends and the page is let go (claimed and closed), so it never
    /// becomes a tab. The window stays open the close timeout at most; the pages of the site held
    /// in it become tabs when it ends. From then on the making is abandoned: a page that comes
    /// without an opener may be its page and is held, never a tab, until the making ends or the
    /// time of a reopen is up; a page that comes later still is let go when it comes.
    /// </summary>
    /// <param name="made">The making of the page.</param>
    internal void LetGo(Task<IPage> made) => HandOver.Observe(LetGoAsync(made));

    // The let-go of a page whose making nobody waits for any more (see LetGo).
    private async Task LetGoAsync(Task<IPage> made)
    {
        try
        {
            _list.Discard(await made
                .WaitAsync(BrowserCommand.CloseTimeout, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(false));
            return;
        }
        catch (TimeoutException)
        {
            // The making goes on alone: it is abandoned before the window ends.
            _list.Abandon();
        }
        finally
        {
            Dispose();
        }

        IPage? late = null;
        try
        {
            late = await made
                .WaitAsync(BrowserCommand.ReopenTimeout, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The making goes on past the time of a reopen: its page is let go when it comes.
        }
        finally
        {
            _list.Abandoned(late);
        }

        if (late is not null)
        {
            return;
        }

        _list.Discard(await made.WaitAsync(CancellationToken.None).ConfigureAwait(false));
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
