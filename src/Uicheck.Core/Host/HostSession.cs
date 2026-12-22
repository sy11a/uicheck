using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Host;

/// <summary>
/// One session of the host: its own answer writer, its own page and its marks.
/// </summary>
public sealed class HostSession
{
    // The gate of the lists of the session: the events of the browser come on another
    // thread.
    private readonly Lock _gate = new();

    private int _mark;

    private int _ref;

    // The tab whose URL the session follows, and the number of the note of the URL it holds;
    // under the gate.
    private object? _owner;
    private long _sequence = long.MinValue;

    internal HostSession(string name, AnswerWriter writer, HostContext context)
    {
        Name = name;
        Writer = writer;
        Context = context;
    }

    /// <summary>
    /// The name of the session, as a directory name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Tells whether the text is the name of a session: the rule of the name of a site,
    /// a letter or a digit first, then letters, digits, dots, underscores and dashes, 64
    /// characters at most. The name of a session is the name of a directory too.
    /// </summary>
    /// <param name="name">The name to check.</param>
    /// <returns>True when the text is the name of a session.</returns>
    public static bool IsValidName(string? name) => SiteName.IsValid(name);

    /// <summary>
    /// The writer of the answers of this session: it holds the cap of the answer.
    /// </summary>
    public AnswerWriter Writer { get; }

    /// <summary>
    /// The state of the host this session belongs to.
    /// </summary>
    public HostContext Context { get; }

    /// <summary>
    /// The browser of this session: its own context and its own page. Null until a
    /// command of the browser asks for it.
    /// </summary>
    [CLSCompliant(false)]
    public ISessionBrowser? Browser { get; set; }

    /// <summary>
    /// The page of this session; null while it has no browser or its browser has no page.
    /// </summary>
    [CLSCompliant(false)]
    public IPage? Page => Browser?.Page;

    /// <summary>
    /// The frame the commands of this session address: the current frame of its page, or the
    /// main frame; null while it has no page.
    /// </summary>
    [CLSCompliant(false)]
    public IFrame? Frame => Browser?.Frame;

    /// <summary>
    /// The generation of the context of the session before a restart whose answer did not
    /// say yet what came back: null when no such restart is pending. The commands of a
    /// session come one at a time through the queue of the host.
    /// </summary>
    internal int? RestartedFrom { get; set; }

    /// <summary>
    /// The shown URL a reopen did not bring the page back to (the session kept its fresh
    /// context on a blank, half-loaded or error page): the next answer of a command that
    /// reads the page says so once, and a successful open or reopen clears it. Null when
    /// the page is where the session left it. The commands of a session come one at a time
    /// through the queue of the host.
    /// </summary>
    internal string? NotReopened { get; set; }

    /// <summary>
    /// The text of the file of the state of the login as the last open from the file read it;
    /// null until such an open. A carried open (the swap of a cache clear) keeps the record, and
    /// the record survives the swaps of the browser of the session with the session.
    /// </summary>
    internal string? StateText { get; set; }

    /// <summary>
    /// Tells whether the end command took the session out of its host: a request that got it
    /// before and waited for the queue takes the session of its name anew. It is set under the
    /// gate of the sessions inside the queue of the host and read inside the queue: the queue
    /// orders both.
    /// </summary>
    internal bool Ended { get; set; }

    /// <summary>
    /// The native dialogs of the pages of this session: the arm of the next one, and the ones
    /// the next answer says.
    /// </summary>
    internal SessionDialogs Dialogs { get; } = new();

    /// <summary>
    /// The number of the mark of this session: it counts from one, and the mark command
    /// gives the next one.
    /// </summary>
    public int Mark => Volatile.Read(ref _mark);

    /// <summary>
    /// The address the command resolved: the logical one. Null when the command did not
    /// resolve one.
    /// </summary>
    public string? Address { get; set; }

    /// <summary>
    /// The locator the command resolved: the concrete one. Null when the command did not
    /// resolve one.
    /// </summary>
    public string? Locator { get; set; }

    /// <summary>
    /// The last URL of the main frame of the page of this session.
    /// </summary>
    public Uri? LastUrl
    {
        get
        {
            lock (_gate)
            {
                return Url;
            }
        }

        set
        {
            lock (_gate)
            {
                Url = value;
            }
        }
    }

    /// <summary>
    /// Notes the URL of the main frame after a navigation of the page. A new document always
    /// replaces the last URL. A change within the document that only drops the query of the
    /// last URL, whatever it does with the fragment, keeps the query of the last URL with the
    /// fragment of the page (<see cref="SiteAddress.QueryKept"/>): the page removed its own
    /// query in place, and a reopen of the page needs the query the document was loaded with.
    /// The last URL is
    /// read and written under the gate in one step, so a write of another thread never comes
    /// between the read and the write.
    /// </summary>
    /// <param name="url">The URL of the main frame.</param>
    /// <param name="newDocument">True when a new document was loaded for the URL.</param>
    internal void NoteUrl(Uri url, bool newDocument)
    {
        ArgumentNullException.ThrowIfNull(url);

        lock (_gate)
        {
            Url = !newDocument && Url is { } last ? SiteAddress.QueryKept(last, url) : url;
        }
    }

    /// <summary>
    /// Follows the URL of a tab of the session from now on: the tab the commands work on. The
    /// last URL stays until the tab notes one; a URL of another tab is never kept.
    /// </summary>
    /// <param name="owner">The tab the session follows.</param>
    internal void Follow(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        lock (_gate)
        {
            _owner = owner;
            _sequence = long.MinValue;
        }
    }

    /// <summary>
    /// Notes the URL of the main frame of a tab, by the rule of <see cref="NoteUrl"/> as the tab
    /// applied it: the session keeps it only for the tab it follows, and only when the number of
    /// the note is greater than the one of the URL it holds. The events of the page and the switch
    /// of the tab may note in any order: the latest note wins.
    /// </summary>
    /// <param name="owner">The tab of the URL.</param>
    /// <param name="url">The URL of the main frame of the tab; null for a tab with none, which
    /// clears the last URL.</param>
    /// <param name="sequence">The number of the note.</param>
    internal void NoteTabUrl(object owner, Uri? url, long sequence)
    {
        ArgumentNullException.ThrowIfNull(owner);

        lock (_gate)
        {
            if (!ReferenceEquals(owner, _owner) || sequence <= _sequence)
            {
                return;
            }

            _sequence = sequence;
            Url = url;
        }
    }

    /// <summary>
    /// The references of the finds and trees of the session, oldest first, as the
    /// answer of a ref read takes them: one <c>eN=selector</c> entry per element, and
    /// an element listed again never adds a second one. Under the gate.
    /// </summary>
    private List<string> References { get; } = [];

    // The selectors the table holds, by the reference they answer: the check that keeps
    // the first reference of an element. Under the gate.
    private Dictionary<string, string> BySelector { get; } = [with(StringComparer.Ordinal)];

    // The selector of each reference of the table: the way a ref address finds its
    // element. Under the gate.
    private Dictionary<string, string> ByReference { get; } = [with(StringComparer.Ordinal)];

    /// <summary>
    /// The selector of a reference of this session: the one that finds the element again.
    /// Null when the reference is not in the table — the page it came from navigated, or
    /// the reference never existed.
    /// </summary>
    /// <param name="reference">The reference, as <c>e12</c>.</param>
    /// <returns>The selector of the element, or null.</returns>
    public string? RefSelector(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        lock (_gate)
        {
            return ByReference.GetValueOrDefault(reference);
        }
    }

    /// <summary>
    /// Gives the next number of the mark of this session.
    /// </summary>
    /// <returns>The number of the mark.</returns>
    public int NextMark() => Interlocked.Increment(ref _mark);

    /// <summary>
    /// Takes the marks of this session away: they are lost with the page that held them.
    /// </summary>
    public void ClearMarks() => Volatile.Write(ref _mark, 0);

    /// <summary>
    /// Gives the reference of an element of this session, by the selector that finds it:
    /// an element the page lists again keeps the reference of its first listing, and a new
    /// one takes the next number. The references of a session count from one and never come
    /// back. A find or a tree does not empty the table; it goes with the page that held the
    /// elements (see <see cref="ResetRefs"/>).
    /// </summary>
    /// <param name="selector">The selector that finds the element again.</param>
    /// <returns>The reference of the element.</returns>
    public string InternRef(string selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        lock (_gate)
        {
            if (BySelector.TryGetValue(selector, out string? known))
            {
                return known;
            }

            string reference = "e" + (++_ref).ToString(CultureInfo.InvariantCulture);
            BySelector.Add(selector, reference);
            ByReference.Add(reference, selector);
            References.Add(reference + "=" + selector);
            return reference;
        }
    }

    /// <summary>
    /// Empties the references of this session: the page that held the elements is gone —
    /// a navigation of the page, a switch of the tab or of the frame, the restart of the
    /// browser. A find or a tree never does it: a listing adds to the table, and an
    /// element listed again keeps its first reference.
    /// </summary>
    public void ResetRefs()
    {
        lock (_gate)
        {
            References.Clear();
            BySelector.Clear();
            ByReference.Clear();
        }
    }

    /// <summary>
    /// Tells whether the login of the site was probed for this session, and when it was
    /// probed the last time.
    /// </summary>
    /// <param name="now">The time of the host now.</param>
    /// <param name="maxAge">The time after which the probe runs again.</param>
    /// <returns>True when the probe has to run before the next command.</returns>
    public bool NeedsProbe(DateTimeOffset now, TimeSpan maxAge)
    {
        lock (_gate)
        {
            return LastProbe is not { } last || now - last >= maxAge;
        }
    }

    /// <summary>
    /// Notes that the login of the site was probed.
    /// </summary>
    /// <param name="now">The time of the host now.</param>
    public void NoteProbe(DateTimeOffset now)
    {
        lock (_gate)
        {
            LastProbe = now;
        }
    }

    // The time of the last probe of the login of the site.
    private DateTimeOffset? LastProbe { get; set; }

    // The last URL of the main frame of the page of the session.
    private Uri? Url { get; set; }
}
