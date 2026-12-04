using Uicheck.Core.Host;

namespace Uicheck.Core.Browser;

/// <summary>
/// The errors of the console and of the page of one page: past its most rows an error's text is
/// lost (the oldest one's in the table of a tab, the newest one's in the table of a page held
/// while the core makes one), and the counts of its kind still count it. Guarded by the gate of
/// the <see cref="TabList"/> it belongs to.
/// </summary>
internal sealed class TabErrors
{
    private readonly List<ErrorEntry> _rows = [];
    private readonly int _max;
    private readonly bool _newest;

    /// <summary>
    /// Starts an empty table.
    /// </summary>
    /// <param name="max">The most errors whose texts it keeps.</param>
    /// <param name="newest">True to keep the newest texts past the most rows; false to keep the
    /// first ones.</param>
    internal TabErrors(int max, bool newest)
    {
        _max = max;
        _newest = newest;
    }

    /// <summary>
    /// The errors of the console since the start or the last clear, the ones let go too.
    /// </summary>
    internal int Console { get; private set; }

    /// <summary>
    /// The errors of the page since the start or the last clear, the ones let go too.
    /// </summary>
    internal int Page { get; private set; }

    /// <summary>
    /// The errors whose texts went since the start or the last clear.
    /// </summary>
    internal int Dropped { get; private set; }

    /// <summary>
    /// The number of the errors whose texts are kept.
    /// </summary>
    internal int Count => _rows.Count;

    /// <summary>
    /// Notes an error: counted by its kind, kept as the newest.
    /// </summary>
    /// <param name="entry">The error.</param>
    internal void Add(ErrorEntry entry)
    {
        Tally(entry.Kind);
        Keep(entry);
    }

    /// <summary>
    /// Takes the errors of another table after its own: its rows, kept as this table keeps them,
    /// and its counts.
    /// </summary>
    /// <param name="other">The other table.</param>
    internal void Take(TabErrors other)
    {
        Console += other.Console;
        Page += other.Page;
        Dropped += other.Dropped;
        foreach (ErrorEntry entry in other._rows)
        {
            Keep(entry);
        }
    }

    /// <summary>
    /// Empties the table and its counts.
    /// </summary>
    internal void Clear()
    {
        _rows.Clear();
        Console = 0;
        Page = 0;
        Dropped = 0;
    }

    /// <summary>
    /// The errors whose texts are kept, oldest first.
    /// </summary>
    /// <returns>A copy of the rows.</returns>
    internal ErrorEntry[] ToArray() => [.. _rows];

    // Keeps the text of an error: past the most rows, the oldest text goes (newest kept) or the
    // new one is not kept (first kept), and it is counted.
    private void Keep(ErrorEntry entry)
    {
        if (!_newest && _rows.Count >= _max)
        {
            Dropped++;
            return;
        }

        _rows.Add(entry);
        if (_rows.Count <= _max)
        {
            return;
        }

        _rows.RemoveAt(0);
        Dropped++;
    }

    // Counts an error of a kind: the console and the page are the kinds a page gives.
    private void Tally(string kind)
    {
        if (kind is "console")
        {
            Console++;
        }
        else if (kind is "page")
        {
            Page++;
        }
    }
}
