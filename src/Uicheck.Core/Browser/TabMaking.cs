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
    /// Ends the window once: the pages held and not claimed become tabs of the site.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _ended, 1) is not 0)
        {
            return;
        }

        _list.EndMaking();
    }
}
