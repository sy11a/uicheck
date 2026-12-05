using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The side of the tabs that holds the current frame of each tab. The frame is state of the tab
/// under the gate of the list: it is read and written there, and nothing of the browser is
/// touched under the gate (the caller reads the main frame of the page outside it).
/// </summary>
public sealed partial class TabList
{
    /// <summary>
    /// The frame the commands of the current tab address: its current frame, or the main frame
    /// of its page; null when there is no current tab. The main frame is read outside the gate.
    /// </summary>
    [CLSCompliant(false)]
    public IFrame? CurrentFrame
    {
        get
        {
            Tab? tab;
            IFrame? frame;
            lock (_gate)
            {
                tab = _current;
                frame = tab?.Frame;
            }

            return frame ?? tab?.Page.MainFrame;
        }
    }

    /// <summary>
    /// The current frame of a tab: the frame its commands address; null for the main frame of
    /// its page.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <returns>The frame; null for the main frame.</returns>
    [CLSCompliant(false)]
    public IFrame? FrameOf(Tab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        lock (_gate)
        {
            return tab.Frame;
        }
    }

    /// <summary>
    /// Makes a frame the current frame of an open tab: the frame its commands address from now
    /// on, until a command makes another one current. A new document of the page leaves it: a
    /// frame that went with the old document stays current and answers frame gone.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <param name="frame">The frame; null for the main frame of the page.</param>
    /// <returns>False when the tab is gone.</returns>
    [CLSCompliant(false)]
    public bool SetFrame(Tab tab, IFrame? frame)
    {
        ArgumentNullException.ThrowIfNull(tab);
        lock (_gate)
        {
            if (tab.Gone || Array.IndexOf(_open, tab) < 0)
            {
                return false;
            }

            tab.Frame = frame;
            return true;
        }
    }

    /// <summary>
    /// Sets every open tab at the main frame of its page: no command reads in a frame an earlier
    /// command left current, whatever tab it goes to. A tab that went is left as it is.
    /// </summary>
    /// <returns>True when the current tab had a frame.</returns>
    public bool TopAll()
    {
        lock (_gate)
        {
            bool current = _current is { Frame: not null } && Array.IndexOf(_open, _current) >= 0;
            foreach (Tab tab in _open)
            {
                tab.Frame = null;
            }

            return current;
        }
    }
}
