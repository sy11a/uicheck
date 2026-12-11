using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The menu command: <c>menu 'a &gt; b &gt; c'</c> walks a menu of the page of the current tab
/// by a path. The path is one argument, and its segments split on the literal <c> &gt; </c>
/// separator. At each level the walk finds the item of the next segment — an element the page
/// shows whose visible name is the segment, trimmed and without regard to the case; of several
/// that match, the first in the order of the page is taken — and acts on it: a click first,
/// then a hover, then the keyboard (the focus and the activation key). A gesture that does not
/// open the next level is followed by the next one, and the items that appeared are the items
/// of that level; one that does open it ends the try of the gestures. The walk answers
/// <c>menu path ok (n)</c> (exit 0) when the item of its last segment was reached, and
/// <c>menu stopped at "&lt;segment&gt;" (k of n), items: "A", "B"</c> (exit 1) when it stopped:
/// the segment quoted is the one that matched no item of its level, k is the number of the
/// levels completed, and the items are every item the level it stopped at shows, in the order
/// of the page, trimmed (<c>items: none</c> when the level shows none). A path that is missing
/// or empty is a usage error (<c>menu needs a path</c>, exit 2).
/// </summary>
public sealed class MenuCommand : BrowserCommand
{
    // The separator of the segments of a path: the literal " > ".
    private const string Separator = " > ";

    // The key the keyboard gesture sends: the activation key of an item of a menu.
    private const string ActivationKey = "Enter";

    // The time one gesture of the walk may take (the time a click of the act command takes).
    private static readonly TimeSpan _gesture = TimeSpan.FromSeconds(10);

    // The pause between two looks for the submenu a gesture opens (the pause of the lookups of
    // the frames), within the time an element of an address may take.
    private static readonly TimeSpan _poll = TimeSpan.FromMilliseconds(100);

    // The roles of the items of a menu: the items of the menus of the page itself, and the
    // buttons, links and tabs the menu bars of the pages are made of.
    private static readonly HashSet<string> _itemRoles =
    [
        with(StringComparer.Ordinal),
        "menuitem",
        "menuitemcheckbox",
        "menuitemradio",
        "option",
        "treeitem",
        "tab",
        "link",
        "button",
    ];

    // The gestures of a level, in the order they are tried: a click, a hover, the keyboard.
    private static readonly Gesture[] _gestures = [Gesture.Click, Gesture.Hover, Gesture.Key];

    /// <summary>
    /// Starts the menu command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public MenuCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "menu";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override bool OpensPages => true;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args)
    {
        return args.Length is 1 && args[0].Trim().Length > 0
            ? null
            : new Answer("menu needs a path", ExitCode.Usage);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length is 0 || args[0].Trim().Length is 0)
        {
            return new Answer("menu needs a path", ExitCode.Usage);
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        string[] segments = args[0].Split(Separator);

        // A page of the layer of the site that is still building itself is waited for, as the
        // find of the page waits for it: a walk before it is built finds nothing yet. The
        // checks of the frame around the wait are sealed, and the not-ready answer is given
        // only from the document they checked.
        FrameSeal seal = new();
        if (await FrameScope
            .RefusalAsync(frame: frame, what: segments[0], seal: seal, cancellationToken: cancellationToken)
            .ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (session.Context.Options.SiteLayer is { } layer
            && await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false) is { } notReady)
        {
            return await FrameScope
                .RefusalAsync(frame: frame, what: segments[0], seal: seal, cancellationToken: cancellationToken)
                .ConfigureAwait(false) is { } gone
                ? gone
                : notReady;
        }

        return await WalkAsync(session, frame, segments, cancellationToken).ConfigureAwait(false);
    }

    // The walk itself. The items of the first level are the ones the page shows at the start;
    // the items of a level after the first are the ones that appeared with the submenu its
    // predecessor opened, so a segment never matches an item of a level before its own (a
    // parent menu stays visible while its submenu is open). The segment of a level that
    // matched no item of it is the one the walk stopped at.
    private async Task<Answer> WalkAsync(
        HostSession session,
        IFrame frame,
        string[] segments,
        CancellationToken cancellationToken)
    {
        Read read = await ReadAsync(frame, segments[0], cancellationToken).ConfigureAwait(false);
        if (read.Refused is { } refused)
        {
            return refused;
        }

        IReadOnlyList<Item> items = read.Items;
        List<Item> allItems = [.. items];
        for (int level = 0; level < segments.Length; level++)
        {
            string segment = segments[level].Trim();
            Item? item = Match(items, segment);
            if (item is null)
            {
                return Stopped(session, segments[level], level, segments.Length, items);
            }

            // The gesture lands on the element of the item's own level: it follows every
            // element of the same role and name the levels before its own showed, so a
            // segment never acts on an item of a level before its own even when the page
            // shows the same item twice.
            int nth = Preceded(allItems, item.Role, segment, allItems.Count - items.Count);
            Walked walked = await TryAsync(
                frame,
                segments,
                level,
                LocatorOf(frame, item.Role, segment, nth),
                allItems,
                cancellationToken).ConfigureAwait(false);
            if (walked.Refused is { } gone)
            {
                return gone;
            }

            if (walked.Answer is { } reached)
            {
                return reached;
            }

            if (level == segments.Length - 1)
            {
                // No gesture of the last level took: the item of the last segment was not
                // reached, and the level the walk stopped at is the one it started from.
                return Stopped(session, segments[level], level, segments.Length, items);
            }

            if (!walked.Open)
            {
                // The level that was to open did not show the segment of the next level: the
                // walk stops at that segment, and a level that shows nothing answers none.
                return Stopped(session, segments[level + 1], level + 1, segments.Length, walked.Items);
            }

            items = walked.Items;
            allItems.AddRange(items);
        }

        return Reached(segments.Length);
    }

    // The try of the gestures of one level: the walk acts on the item of the segment, and a
    // gesture that opens the level of the next segment ends the try. A walk on the last
    // segment is over when its first gesture took (the answer of the reach); when none took,
    // the caller stops at the segment of that level. The items of the level that opened, or
    // none, come with the result.
    private static async Task<Walked> TryAsync(
        IFrame frame,
        string[] segments,
        int level,
        ILocator locator,
        IReadOnlyList<Item> items,
        CancellationToken cancellationToken)
    {
        bool last = level == segments.Length - 1;
        IReadOnlyList<Item> next = [];
        foreach (Gesture gesture in _gestures)
        {
            if (!await GestureAsync(locator, gesture).ConfigureAwait(false))
            {
                continue;
            }

            if (last)
            {
                return new Walked(Items: [], Answer: Reached(segments.Length), Refused: null, Open: false);
            }

            Read opened = await OpenedAsync(frame, items, segments[level + 1], cancellationToken).ConfigureAwait(false);
            if (opened.Refused is { } refused)
            {
                return new Walked(Items: [], Answer: null, Refused: refused, Open: false);
            }

            next = opened.Items;
            if (opened.Match is not null)
            {
                return new Walked(Items: next, Answer: null, Refused: null, Open: true);
            }
        }

        return new Walked(Items: next, Answer: null, Refused: null, Open: false);
    }

    // One read of the items the page shows: the snapshot of the frame, sealed by the checks of
    // the frame around it like every read of the page is — what was read is given only from
    // the document both checks saw.
    private static async Task<Read> ReadAsync(IFrame frame, string what, CancellationToken cancellationToken)
    {
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame: frame, what: what, seal: seal, cancellationToken: cancellationToken)
            .ConfigureAwait(false) is { } refused)
        {
            return new Read(Items: [], Match: null, Refused: refused);
        }

        string snapshot = await frame.Locator("body").AriaSnapshotAsync().ConfigureAwait(false);
        if (await FrameScope.RefusalAsync(frame: frame, what: what, seal: seal, cancellationToken: cancellationToken)
            .ConfigureAwait(false) is { } moved)
        {
            return new Read(Items: [], Match: null, Refused: moved);
        }

        return new Read(Items: ItemsOf(snapshot), Match: null, Refused: null);
    }

    // The submenu a gesture may have opened, and whether the segment matched one of the items
    // that appeared: the snapshot is read again and again, the time an element of an address
    // may take, pausing between the looks like the lookups of the frames do. The items that
    // appeared are the items of the level that opened.
    private static async Task<Read> OpenedAsync(
        IFrame frame,
        IReadOnlyList<Item> before,
        string segment,
        CancellationToken cancellationToken)
    {
        long start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            Read read = await ReadAsync(frame, segment, cancellationToken).ConfigureAwait(false);
            if (read.Refused is not null)
            {
                return read;
            }

            IReadOnlyList<Item> items = Added(before, read.Items);
            Item? match = Match(items, segment.Trim());
            if (match is not null || TimeProvider.System.GetElapsedTime(start) >= AddressResolver.ElementWait)
            {
                return new Read(Items: items, Match: match, Refused: null);
            }

            await Task.Delay(_poll, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
    }

    // The items of a snapshot: every element it names whose role is one of the roles of the
    // items of a menu, in the order of the page, their names trimmed.
    private static List<Item> ItemsOf(string snapshot)
    {
        List<Item> items = [];
        foreach (SnapshotLine line in Snapshot.Parse(snapshot))
        {
            if (line.Name is not { } name || !_itemRoles.Contains(line.Role))
            {
                continue;
            }

            string trimmed = name.Trim();
            if (trimmed.Length > 0)
            {
                items.Add(new Item(line.Role, trimmed));
            }
        }

        return items;
    }

    // The items of a snapshot that nothing the walk saw before it showed: the items the level
    // that appeared adds to the page, taken against every item the levels up to this one
    // showed, and an item the levels before showed is taken out once per time they showed it.
    // The place of an item decides nothing: two items are the same when their role and their
    // name are, the name without regard to the case, so the level keeps every item of its own
    // even when its name repeats one the levels before showed.
    private static List<Item> Added(IReadOnlyList<Item> before, IReadOnlyList<Item> after)
    {
        Dictionary<(string Role, string Name), int> counts = [];
        foreach (Item item in before)
        {
            (string Role, string Name) key = (item.Role, item.Name.ToUpperInvariant());
            _ = counts.TryGetValue(key, out int count);
            counts[key] = count + 1;
        }

        List<Item> added = [];
        foreach (Item item in after)
        {
            (string Role, string Name) key = (item.Role, item.Name.ToUpperInvariant());
            if (counts.TryGetValue(key, out int count) && count > 0)
            {
                counts[key] = count - 1;
            }
            else
            {
                added.Add(item);
            }
        }

        return added;
    }

    // The first item of a level whose name is the segment: trimmed, without regard to the
    // case; the first in the order of the page when several match.
    private static Item? Match(IReadOnlyList<Item> items, string segment)
    {
        foreach (Item item in items)
        {
            if (string.Equals(item.Name, segment, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    // The locator of an item of a level: the element of the role of the item whose accessible
    // name is the segment, without regard to the case, the nth of the elements of the page of
    // that identity — nth counts the ones the levels before the item's own showed, so the
    // element the gesture lands on is one of the level itself. The role engine shows what the
    // page shows, as the snapshot does: an element the page hides is never taken.
    private static ILocator LocatorOf(IFrame frame, string role, string segment, int nth) =>
        frame.Locator("role=" + role + "[name=\"" + Escape(segment) + "\" i]").Nth(nth);

    // How many items the levels before a level showed of the role and the name of the item
    // the level matched, the name without regard to the case: the place of the level's own
    // element among the elements of that identity the page shows. The items of the level the
    // walk acts on are the tail of what the walk holds, so the levels before it are the head.
    private static int Preceded(IReadOnlyList<Item> held, string role, string name, int head)
    {
        int count = 0;
        for (int index = 0; index < head; index++)
        {
            Item item = held[index];
            if (string.Equals(item.Role, role, StringComparison.Ordinal)
                && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }

        return count;
    }

    // One gesture on the item of a level, in the time of one gesture: false when it did not
    // take (the element went, or the page did not take the gesture in that time), and the
    // next gesture is tried. The keyboard gesture focuses the item and sends the activation
    // key.
    private static async Task<bool> GestureAsync(ILocator locator, Gesture gesture)
    {
        try
        {
            switch (gesture)
            {
                case Gesture.Click:
                    {
                        await locator
                            .ClickAsync(new LocatorClickOptions { Timeout = (float)_gesture.TotalMilliseconds })
                            .ConfigureAwait(false);
                        return true;
                    }

                case Gesture.Hover:
                    {
                        await locator
                            .HoverAsync(new LocatorHoverOptions { Timeout = (float)_gesture.TotalMilliseconds })
                            .ConfigureAwait(false);
                        return true;
                    }

                default:
                    {
                        await locator
                            .PressAsync(ActivationKey, new LocatorPressOptions { Timeout = (float)_gesture.TotalMilliseconds })
                            .ConfigureAwait(false);
                        return true;
                    }
            }
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The gesture did not take: the next one is tried, and a page or a frame that went
            // under it is told by the reads of the walk that follow.
            return false;
        }
    }

    // The answer of a walk that reached the item of its last segment.
    private static Answer Reached(int count) =>
        new("menu path ok (" + count.ToString(CultureInfo.InvariantCulture) + ")", ExitCode.Ok);

    // The answer of a walk that stopped: the segment that matched no item of its level, the
    // levels completed, and every item the level shows, each as the page text it is. The line
    // is written by the writer of the session, so a long list of items spills.
    private Answer Stopped(
        HostSession session,
        string segment,
        int level,
        int count,
        IReadOnlyList<Item> items)
    {
        StringBuilder line = new("menu stopped at ");
        _ = line.Append(PageText.QuoteOwn(segment));
        _ = line.Append(CultureInfo.InvariantCulture, $" ({level} of {count}), items: ");
        if (items.Count is 0)
        {
            _ = line.Append("none");
        }
        else
        {
            for (int index = 0; index < items.Count; index++)
            {
                if (index > 0)
                {
                    _ = line.Append(", ");
                }

                _ = line.Append(PageText.Quote(items[index].Name));
            }
        }

        return session.Writer.Line(line.ToString(), ExitCode.CheckFalse, Name);
    }

    // The segment of a path in a selector: the quote and the backslash are escaped.
    private static string Escape(string segment)
    {
        return segment.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    // The gestures of a level.
    private enum Gesture
    {
        Click,
        Hover,
        Key,
    }

    // One item of a level: the role of the element and its visible name, trimmed.
    private sealed record Item(string Role, string Name);

    // What one read of the page gave: the items of the level, the item of the segment among
    // them, or the answer of a frame the checks refused.
    private readonly record struct Read(IReadOnlyList<Item> Items, Item? Match, Answer? Refused);

    // What the try of the gestures of one level gave: the items of the level it opened (none
    // when it opened nothing), the answer of the reach of a walk on its last segment, the
    // answer of a read that was refused, and whether a gesture opened the level.
    private readonly record struct Walked(IReadOnlyList<Item> Items, Answer? Answer, Answer? Refused, bool Open);
}
