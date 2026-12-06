using System.Globalization;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// One tab of a browser context: a page the context opened, numbered in the order it came
/// (<c>t1</c> is the page of the session), with its own net table and its own errors. The
/// state a tab shares between the events of its page and the commands is guarded by the gate
/// of the <see cref="TabList"/> it belongs to; the net table has its own gate and is never
/// touched under the gate of the list.
/// </summary>
[CLSCompliant(false)]
public sealed class Tab
{
    // The URL, without its fragment, of the last new document the main frame asked for that
    // has not come yet: null when none is on its way. The request and the navigation come on
    // the thread of the events of the browser; the field is read and written with Volatile
    // and Interlocked.
    private string? _pending;

    internal Tab(int number, IPage page, int mark, long generation)
    {
        Number = number;
        Page = page;
        Mark = mark;
        Net = new NetRecorder(generation);
    }

    /// <summary>
    /// The number of the tab: 1 for the page of the session, then in the order the pages came.
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// The name of the tab as the answers show it: <c>t</c> and its number.
    /// </summary>
    public string Id => IdOf(Number);

    /// <summary>
    /// The page of the tab.
    /// </summary>
    public IPage Page { get; }

    /// <summary>
    /// The requests and the responses of the page of the tab since it came or since the last
    /// mark that reset it.
    /// </summary>
    public NetRecorder Net { get; }

    // The errors of the console and of the page since the tab came or since the last mark that
    // reset it, the newest texts kept (TabTables.MaxErrors). Guarded by the gate of the list.
    internal TabErrors Errors { get; } = new(TabTables.MaxErrors, newest: true);

    // The number of the mark of the session when the tables of the tab started. Guarded by the
    // gate of the list.
    internal int Mark { get; set; }

    // The last URL of the main frame of the page, by the rule of the session: a change within
    // the document that only drops the query keeps the query the document was loaded with,
    // with the fragment the page has now.
    // Guarded by the gate of the list.
    internal Uri? Url { get; set; }

    // Tells whether the core closes the page of the tab itself (a close of the agent, the cap):
    // its close is said by the one that closes it. Guarded by the gate of the list.
    internal bool Closing { get; set; }

    // The network events of the page held before it was a tab, while they are handed to its net
    // table; null once they are. Guarded by the gate of the list.
    internal TabList.EarlyNet? Early { get; set; }

    // Tells whether the page of the tab is gone: closed, crashed or dropped. Guarded by the gate
    // of the list.
    internal bool Gone { get; set; }

    // The current frame of the tab: the frame the commands of the tab address; null for the main
    // frame of its page. It changes only by a command: a new document of the page leaves it, and a
    // frame that went with that document answers frame gone. Guarded by the gate of the list.
    internal IFrame? Frame { get; set; }

    /// <summary>
    /// The name of the tab of a number: <c>t</c> and the number.
    /// </summary>
    /// <param name="number">The number of the tab.</param>
    /// <returns>The name, for example <c>t2</c>.</returns>
    public static string IdOf(int number) => "t" + number.ToString(CultureInfo.InvariantCulture);

    // Notes the URL of the new document the main frame asked for.
    internal void Ask(string url) => Volatile.Write(ref _pending, url);

    // Tells whether the navigation of the main frame to the URL is the new document asked for:
    // only then is the request done. A change within the old document while the new one is on
    // its way leaves the request waiting.
    internal bool Arrived(string url)
    {
        string? pending = Volatile.Read(ref _pending);
        return pending is not null
            && string.Equals(pending, url, StringComparison.Ordinal)
            && ReferenceEquals(Interlocked.CompareExchange(ref _pending, value: null, comparand: pending), pending);
    }
}
