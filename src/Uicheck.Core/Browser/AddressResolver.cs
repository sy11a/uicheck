using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The resolver of the addresses of the page: the roles, the test ids, the selectors and
/// the references of the last find or tree, and the bare text, which means find.
/// </summary>
public static class AddressResolver
{
    // The prefixes of the addresses.
    private const string RolePrefix = "role:";
    private const string TestIdPrefix = "testid:";
    private const string CssPrefix = "css:";
    private const string RefPrefix = "ref:";

    /// <summary>
    /// The head of the answer of an address that names no element: a read that may wait
    /// tells its miss by it.
    /// </summary>
    internal const string NotFoundHead = "not found: ";

    // The words of the suffixes of a read: the count of the matches of the address, the
    // box of its first one, its state, and its style, with its properties after it.
    private const string CountSuffix = "count";
    private const string BoxSuffix = "box";
    private const string StateSuffix = "state";
    private const string StyleSuffix = "style:";

    // The most properties of a style read.
    private const int MaxStyleProperties = 8;

    /// <summary>
    /// The time an element of an address may take to come; a parked test waits on the
    /// region of a tree no longer than that.
    /// </summary>
    public static TimeSpan ElementWait { get; } = TimeSpan.FromSeconds(5);

    // The time the page may take to count the elements of an address whose wait ran out.
    private static readonly TimeSpan _missLook = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Resolves the address of an element of the frame the command addresses. A session holds
    /// the references of its last find or tree; without one (a parked test) a reference is a
    /// usage failure, and the bare text publishes no references. The layer of the site reads
    /// the frame the command addresses (see <see cref="FrameScope"/>); an address in a frame
    /// that went, or whose document is on another origin than the page, names nothing.
    /// After the layer declined the text as typed, a suffix of a read (<c>css:</c>,
    /// <c>role:</c> or <c>testid:</c> with <c>@count</c>, <c>@box</c>, <c>@state</c> or
    /// <c>@style:p1,p2</c>) is split off it: the address of the resolution carries it
    /// beside the element, and the text of the address stays the one the agent typed.
    /// An address of the layer itself, declined in a frame below the main frame of the page
    /// (a frame the layer does not serve), is refused: the bare text would degrade to a find
    /// that lies about what the text was. The main frame of the page is always served.
    /// </summary>
    /// <param name="frame">The frame of the session or of the test: the main frame of its page, or its current frame.</param>
    /// <param name="text">The address as the agent typed it, or as the journal held it.</param>
    /// <param name="session">The session the command runs in; null on the page of a parked test.</param>
    /// <param name="siteLayer">The layer of the site; null when the site has none.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address of the element, or the answer of the caller.</returns>
    [CLSCompliant(false)]
    public static async Task<AddressResolution> ResolveAsync(
        IFrame frame,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        // The checks of the frame around the read of the address are sealed: what was read is
        // given only from the document they checked.
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return Failure(refused.Line, refused.Code);
        }

        // The layer of the site is asked first: it owns the addresses of its own site, and a
        // null answer means that the text is not one of them, or is refused by the frame it
        // was typed in.
        if (siteLayer is { } layer
            && await LayerAsync(frame, text, layer, command, seal, cancellationToken).ConfigureAwait(false) is { } answered)
        {
            return answered;
        }

        // The suffix of a read is split off the text here, after the layer declined the
        // address as typed: the layer owns the addresses that carry an @ of their own
        // (a cell of a dashboard, the parameters of a widget), and the suffix parser
        // never sees one. The core address is resolved without the suffix, and the
        // resolution keeps the address as the agent typed it, with the suffix beside it.
        AddressResolution? bad = SplitSuffix(text, out string core, out ElementSuffix? suffix);
        if (bad is not null)
        {
            return bad;
        }

        AddressResolution resolution = await CoreAsync(frame, core, session, siteLayer, command, seal, cancellationToken)
            .ConfigureAwait(false);
        return suffix is { } read && resolution.Address is { } address
            ? resolution with { Address = address with { Logical = text, Suffix = read } }
            : resolution;
    }

    // The answer of the layer of the site for the text, in the frame the command addresses:
    // its resolution or refusal, or the refusal of an address of the layer in a frame the
    // layer does not serve. Null when the layer declined the text and nothing of it answers:
    // the core address takes the text then.
    private static async Task<AddressResolution?> LayerAsync(
        IFrame frame,
        string text,
        ISiteLayer layer,
        string command,
        FrameSeal seal,
        CancellationToken cancellationToken)
    {
        // A page of the layer that is still building itself is waited for: an address read
        // before it is built names nothing yet. A frame that went, or moved to another
        // origin, while the layer waited, gives no not-ready answer of its own.
        if (await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false) is { } notReady)
        {
            Answer? gone = await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false);
            return gone is null ? Failure(notReady.Line, notReady.Code) : Failure(gone.Line, gone.Code);
        }

        AddressResolution? resolved = await layer
            .ResolveAsync(frame, command, text, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is not null)
        {
            // The frame may have gone, or moved to another origin, while the layer read
            // the address: what the layer read there is not given.
            return await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } moved
                ? Failure(moved.Line, moved.Code)
                : resolved;
        }

        // The layer declined the text as typed in a frame below the main frame of the page:
        // the layer does not serve that frame, and when the text names an address of the
        // layer it is refused instead of the find the bare text would degrade to, which
        // would lie about what the text was. The line names the frame the command
        // addresses, by the name the frame machinery keeps with it, and tells the way to
        // the frame the addresses of the layer work in: the main frame first. The main
        // frame of the page is always served, and today's path there is unchanged.
        return !FrameScope.IsTop(frame) && layer.NamesAddress(text)
            ? Failure(FrameRefusal(frame), ExitCode.Usage)
            : null;
    }

    // The refusal of an address of the layer in a frame the layer does not serve: the frame
    // the command addresses is named by the name the frame machinery keeps with it (the name
    // of its frame element, as the driver holds it), and the way told is the one to the frame
    // the addresses of the layer work in, the main frame first.
    private static string FrameRefusal(IFrame frame)
    {
        string name = frame.Name;
        return "layer address in a frame: frame top first"
            + (name.Length is 0 ? string.Empty : " (in frame " + name + ")");
    }

    // The core address by its prefix, else the bare text, once the layer declined the text
    // as typed: what was read is given only from a frame that may still be read, and a
    // selector the browser refuses is a wrong address of the agent.
    private static async Task<AddressResolution> CoreAsync(
        IFrame frame,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        FrameSeal seal,
        CancellationToken cancellationToken)
    {
        try
        {
            AddressResolution resolution = await SelectorAsync(frame, text, session, siteLayer, command, seal, cancellationToken)
                .ConfigureAwait(false);

            // The frame may have gone, or moved to another origin, while the address was read:
            // what was read there is not given.
            return await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } moved
                ? Failure(moved.Line, moved.Code)
                : resolution;
        }
        catch (PlaywrightException exception) when (SelectorError.IsInvalidSelector(exception) && !frame.Page.IsClosed)
        {
            // The browser refused to parse the selector of the address: the address of the
            // agent is wrong, the site is fine.
            return Failure(BadSelector(text), ExitCode.Usage);
        }
    }

    // The address by its prefix, else the bare text. The seal is the one of the checks of the
    // frame around the read.
    private static async Task<AddressResolution> SelectorAsync(
        IFrame frame,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        FrameSeal seal,
        CancellationToken cancellationToken)
    {
        if (text.StartsWith(RolePrefix, StringComparison.Ordinal))
        {
            return await RoleAsync(frame, text, cancellationToken).ConfigureAwait(false);
        }

        if (text.StartsWith(TestIdPrefix, StringComparison.Ordinal))
        {
            return await TestIdAsync(frame, text, cancellationToken).ConfigureAwait(false);
        }

        if (text.StartsWith(CssPrefix, StringComparison.Ordinal))
        {
            return await CssAsync(frame, text, cancellationToken).ConfigureAwait(false);
        }

        if (text.StartsWith(RefPrefix, StringComparison.Ordinal))
        {
            return await RefAsync(frame, text, session, cancellationToken).ConfigureAwait(false);
        }

        // The bare text means find: one match is the element, and more than one is a
        // question the agent has to narrow down.
        return await BareAsync(frame, text, session, siteLayer, command, seal, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Tells whether the text of an address carries a suffix of a read (the count, the box
    /// or the style of the element): such a read answers with what is there now, and it
    /// never waits.
    /// </summary>
    /// <param name="text">The address as the agent typed it.</param>
    /// <returns>True when the address carries a suffix of a read.</returns>
    internal static bool CarriesSuffix(string text) =>
        SplitSuffix(text, out _, out ElementSuffix? suffix) is null && suffix is not null;

    /// <summary>
    /// Waits for the element of an address: an element that does not come in time is not
    /// there, and the text of the browser never reaches the agent. A wait that ran out is
    /// checked by a short count of the elements: a page that does not answer it is the
    /// timeout of the command (<see cref="TimeoutException"/>), never a miss, and an element
    /// that is there after all is taken.
    /// </summary>
    /// <param name="locator">The locator of the element.</param>
    /// <param name="logical">The address as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the caller; null when the element is there.</returns>
    /// <exception cref="TimeoutException">The page did not answer the count.</exception>
    [CLSCompliant(false)]
    public static async Task<Answer?> WaitAsync(ILocator locator, string logical, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(logical);

        try
        {
            // The wait of the driver ends at the element wait; a renderer that hangs keeps the
            // driver from saying so, and the bound ends the wait a moment later.
            await PageCall
                .BoundAsync(
                    locator.WaitForAsync(new LocatorWaitForOptions
                    {
                        State = WaitForSelectorState.Attached,
                        Timeout = (float)ElementWait.TotalMilliseconds,
                    }),
                    ElementWait + _missLook,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The driver runs out on a page whose main thread is busy as well as on a page
            // without the element: only a page that answers the count says that it is not there.
            int count = await PageCall.BoundAsync(locator.CountAsync(), _missLook, cancellationToken).ConfigureAwait(false);
            return count > 0 ? null : new Answer(NotFoundHead + logical, ExitCode.CheckFalse);
        }

        return null;
    }

    // The address of a role: role:button[name="Save"].
    private static async Task<AddressResolution> RoleAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        string body = text[RolePrefix.Length..];
        string role = body;
        string? name = null;
        int bracket = body.IndexOf('[', StringComparison.Ordinal);
        if (bracket >= 0)
        {
            role = body[..bracket];
            name = Name(body[bracket..]);
        }

        role = role.Trim();
        if (role.Length is 0)
        {
            return Failure("bad role address: " + text, ExitCode.Usage);
        }

        ILocator locator = frame.Locator(RoleSelector(role, name));
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        return Ok(locator, text, RoleSelector(role, name), count);
    }

    // The address of a test id: testid:save.
    private static async Task<AddressResolution> TestIdAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        string id = text[TestIdPrefix.Length..].Trim();
        if (id.Length is 0)
        {
            return Failure("bad testid address: " + text, ExitCode.Usage);
        }

        string concrete = "internal:testid=[data-testid=\"" + Escape(id) + "\" s]";
        ILocator locator = frame.Locator(concrete);
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        return Ok(locator, text, concrete, count);
    }

    // The address of a selector: css:#desc.
    private static async Task<AddressResolution> CssAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        string selector = text[CssPrefix.Length..].Trim();
        if (selector.Length is 0)
        {
            return Failure("bad css address: " + text, ExitCode.Usage);
        }

        ILocator locator = frame.Locator(selector);
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        return Ok(locator, text, "css=" + selector, count);
    }

    // The address of a reference of the last find or tree: ref:e12. Without a session
    // there is no table of references.
    private static async Task<AddressResolution> RefAsync(
        IFrame frame,
        string text,
        HostSession? session,
        CancellationToken cancellationToken)
    {
        string reference = text[RefPrefix.Length..].Trim();
        if (session is null)
        {
            return Failure("ref needs a session: " + reference, ExitCode.Usage);
        }

        string? selector = Lookup(session, reference);
        if (selector is null)
        {
            return Failure("unknown ref: " + reference + " (run find or tree)", ExitCode.Usage);
        }

        ILocator locator = frame.Locator(selector);
        int count = await PageCall.BoundAsync(locator.CountAsync(), PageCall.Bound, cancellationToken).ConfigureAwait(false);
        return Ok(locator, text, selector, count);
    }

    // The bare text: it means find. Without a session the matches get no references. The
    // fields the layer knows by a label the page does not tie to them count as matches too:
    // one of them alone is the element of its address in the layer.
    private static async Task<AddressResolution> BareAsync(
        IFrame frame,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        FrameSeal seal,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SnapshotMatch> matches = await SnapshotSearch.FindAsync(frame, text).ConfigureAwait(false);

        // The matches of a frame that went, or moved to another origin, while it was read give
        // no references.
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } moved)
        {
            return Failure(moved.Line, moved.Code);
        }

        if (session is not null)
        {
            SnapshotSearch.Publish(session, matches);
        }

        IReadOnlyList<LabeledMatch> labeled = await SnapshotSearch
            .LabeledAsync(siteLayer, frame, text, cancellationToken)
            .ConfigureAwait(false);
        if (labeled.Count > 0)
        {
            return await LabeledBareAsync(frame, text, session, siteLayer!, command, matches, labeled, cancellationToken)
                .ConfigureAwait(false);
        }

        if (matches.Count is 0 && session is not null)
        {
            // Nothing the page shows: the layer may know where the text is hidden.
            Answer none = await SnapshotSearch
                .NoMatchAnswerAsync(session, frame, text, cancellationToken)
                .ConfigureAwait(false);
            return Failure(none.Line, none.Code);
        }

        if (matches.Count is 0)
        {
            return Failure("0 matches: \"" + text + "\"", ExitCode.CheckFalse);
        }

        if (matches.Count > 1 && session is null)
        {
            return Failure(
                matches.Count.ToString(CultureInfo.InvariantCulture) + " matches: \"" + text + "\" (ambiguous)",
                ExitCode.Usage);
        }

        if (matches.Count > 1 && session is not null)
        {
            // The agent has to say which one it means: the references of the answer do
            // that.
            Answer answer = SnapshotSearch.FindAnswer(session, text, matches, ExitCode.Usage);
            return Failure(answer.Line + " (ambiguous: use a ref)", answer.Code);
        }

        SnapshotMatch match = matches[0];
        ILocator locator = frame.Locator(SnapshotSearch.Selector(match));
        return Ok(locator, text, SnapshotSearch.Selector(match), 1);
    }

    // The bare text when the layer knows labeled fields for it: one match in all is the
    // element of the address of the layer, the answer keeps the text of the agent; more
    // are a question the agent has to narrow down.
    private static async Task<AddressResolution> LabeledBareAsync(
        IFrame frame,
        string text,
        HostSession? session,
        ISiteLayer siteLayer,
        string command,
        IReadOnlyList<SnapshotMatch> matches,
        IReadOnlyList<LabeledMatch> labeled,
        CancellationToken cancellationToken)
    {
        int count = matches.Count + labeled.Count;
        if (count > 1 && session is null)
        {
            return Failure(
                count.ToString(CultureInfo.InvariantCulture) + " matches: \"" + text + "\" (ambiguous)",
                ExitCode.Usage);
        }

        if (count > 1 && session is not null)
        {
            Answer answer = SnapshotSearch.FindAnswer(session, text, matches, labeled, ExitCode.Usage);
            return Failure(answer.Line + " (ambiguous: use a ref or a field address)", answer.Code);
        }

        AddressResolution? resolved = await siteLayer
            .ResolveAsync(frame, command, labeled[0].Address, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return Failure(NotFoundHead + text, ExitCode.CheckFalse);
        }

        return resolved.Address is { } address
            ? resolved with { Address = address with { Logical = text } }
            : resolved;
    }

    // The answer of a selector the browser refuses. A css: address that holds the prefix
    // again is a selector list written with a prefix per item: the whole list takes one.
    private static string BadSelector(string text)
    {
        string line = "bad selector: " + text;
        return text.StartsWith(CssPrefix, StringComparison.Ordinal)
            && text.IndexOf(CssPrefix, CssPrefix.Length, StringComparison.Ordinal) >= 0
            ? line + " (one css: prefix for the whole selector list)"
            : line;
    }

    // The selector of a role: role=button[name="Save" s].
    internal static string RoleSelector(string role, string? name)
    {
        if (name is null)
        {
            return "role=" + role;
        }

        return "role=" + role + "[name=\"" + Escape(name) + "\" s]";
    }

    // The name of an element in an address: name="Save".
    private static string? Name(string brackets)
    {
        int at = brackets.IndexOf("name=\"", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        int start = at + "name=\"".Length;
        int end = brackets.IndexOf('"', start);
        return end < 0 ? null : brackets[start..end];
    }

    // The selector of a reference of the table of the session.
    private static string? Lookup(HostSession session, string reference)
    {
        foreach (string entry in session.Refs)
        {
            int split = entry.IndexOf('=', StringComparison.Ordinal);
            if (split < 0)
            {
                continue;
            }

            if (string.Equals(entry[..split], reference, StringComparison.Ordinal))
            {
                return entry[(split + 1)..];
            }
        }

        return null;
    }

    // The name of an element in a selector: the quote and the backslash are escaped.
    private static string Escape(string name)
    {
        return name.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    // The address of the element: an address that names more than one element takes the
    // first one, and the answer of the command says how many there were. The locator of
    // the whole address goes beside the first one, for the read that counts the matches.
    private static AddressResolution Ok(ILocator locator, string logical, string concrete, int count)
    {
        return new()
        {
            Address = new()
            {
                Locator = count > 1 ? locator.First : locator,
                Logical = logical,
                Concrete = concrete,
                Count = count,
                Matches = locator,
            },
        };
    }

    // The answer of the caller: the address names no element.
    private static AddressResolution Failure(string line, ExitCode code) =>
        new() { Failure = new(line, code) };

    // Splits the suffix of a read off the text of an address of the core: `addr@count`,
    // `addr@box`, `addr@state`, `addr@style:p1,p2`. The split is at the last @ outside quotes and
    // brackets whose word after it is a suffix in full; only such an @ splits. On a css:
    // or role: address every @ outside quotes and brackets must be that one suffix, and
    // any other one is a bad suffix; on a testid: address the others stay part of the id,
    // which may carry an @. A ref: address and the bare text are never split: an @ there
    // is part of the reference or of the find text. Gives the core address and the suffix,
    // and the failure of a suffix the grammar does not know; null for the failure then.
    private static AddressResolution? SplitSuffix(string text, out string core, out ElementSuffix? suffix)
    {
        core = text;
        suffix = null;

        // The suffix is a grammar of the addresses of the core only.
        bool testid = text.StartsWith(TestIdPrefix, StringComparison.Ordinal);
        if (!testid
            && !text.StartsWith(RolePrefix, StringComparison.Ordinal)
            && !text.StartsWith(CssPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        List<int> ats = OutsideAts(text);

        // The split is at the last @ outside quotes and brackets that carries a suffix.
        int split = -1;
        ElementSuffix? read = null;
        for (int index = ats.Count - 1; index >= 0; index--)
        {
            read = SuffixOf(text[(ats[index] + 1)..]);
            if (read is not null)
            {
                split = ats[index];
                break;
            }
        }

        if (split < 0)
        {
            // No suffix: on a testid: address every @ stays part of the id; on a css: or
            // role: address an @ outside quotes and brackets is a suffix the grammar does
            // not know.
            return testid || ats.Count is 0 ? null : BadSuffix(text);
        }

        if (!testid && ats.Count > 1)
        {
            // The suffix is the one @ of a css: or role: address; another one is a bad
            // suffix.
            return BadSuffix(text);
        }

        core = text[..split];
        suffix = read;
        return null;
    }

    // The positions of the @ signs that sit outside quotes and brackets: a simple scan
    // that tracks the state of the quotes and the depth of the brackets. An @ inside
    // either is part of the address.
    private static List<int> OutsideAts(string text)
    {
        List<int> ats = [];
        Scan scan = new();
        for (int index = 0; index < text.Length; index++)
        {
            char symbol = text[index];
            if (symbol is '@' && !scan.Inside)
            {
                ats.Add(index);
            }
            else
            {
                scan.Turn(symbol);
            }
        }

        return ats;
    }

    // The state of the scan of an address: the quotes that are open, the depth of the
    // brackets, and a backslash escape of a quote. A quote pairs with its own kind only,
    // and a bracket opens and closes outside a quote.
    private sealed class Scan
    {
        internal bool SingleQuote;
        internal bool DoubleQuote;
        internal int Depth;

        // A backslash inside a quote escapes the symbol after it, and the escaped symbol
        // does not turn the state; outside a quote a backslash is an ordinary symbol.
        private bool _escaped;

        // Tells whether an @ now would sit inside a quote or a bracket.
        internal bool Inside => SingleQuote || DoubleQuote || Depth > 0;

        // Turns the state by one symbol of the address.
        internal void Turn(char symbol)
        {
            if (SingleQuote || DoubleQuote)
            {
                TurnQuoted(symbol);
            }
            else
            {
                TurnPlain(symbol);
            }
        }

        // Turns the state by one symbol inside a quote: a backslash escapes the symbol
        // after it, and only the quote of its own kind closes.
        private void TurnQuoted(char symbol)
        {
            if (_escaped)
            {
                _escaped = false;
            }
            else if (symbol is '\\')
            {
                _escaped = true;
            }
            else if (symbol is '\'' && !DoubleQuote)
            {
                SingleQuote = false;
            }
            else if (symbol is '"' && !SingleQuote)
            {
                DoubleQuote = false;
            }
        }

        // Turns the state by one symbol outside a quote: a quote opens, and a bracket
        // opens and closes; a backslash is an ordinary symbol.
        private void TurnPlain(char symbol)
        {
            if (symbol is '\'')
            {
                SingleQuote = true;
            }
            else if (symbol is '"')
            {
                DoubleQuote = true;
            }
            else if (symbol is '[')
            {
                Depth++;
            }
            else if (symbol is ']' && Depth > 0)
            {
                Depth--;
            }
        }
    }

    // The suffix of the word after an @, in full: the count, the box, or the style with
    // its properties. Null when the word is no suffix of the grammar.
    private static ElementSuffix? SuffixOf(string word)
    {
        if (word is CountSuffix)
        {
            return new() { Kind = ElementSuffixKind.Count };
        }

        if (word is BoxSuffix)
        {
            return new() { Kind = ElementSuffixKind.Box };
        }

        if (word is StateSuffix)
        {
            return new() { Kind = ElementSuffixKind.State };
        }

        if (!word.StartsWith(StyleSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        string properties = word[StyleSuffix.Length..];
        return IsStyleProperties(properties)
            ? new() { Kind = ElementSuffixKind.Style, Properties = properties.Split(',') }
            : null;
    }

    // The properties of a style read: one to eight words of lower-case letters and dashes,
    // separated by single commas, with no space in them.
    private static bool IsStyleProperties(string properties)
    {
        int words = 1;
        int letters = 0;
        foreach (char symbol in properties)
        {
            if (symbol is ',')
            {
                if (letters is 0 || words is MaxStyleProperties)
                {
                    return false;
                }

                words++;
                letters = 0;
            }
            else if (symbol is (>= 'a' and <= 'z') or '-')
            {
                letters++;
            }
            else
            {
                return false;
            }
        }

        return letters > 0;
    }

    // The failure of a suffix the grammar does not know: it names the address as the
    // agent typed it.
    private static AddressResolution BadSuffix(string text) =>
        Failure("bad suffix: " + text, ExitCode.Usage);
}
