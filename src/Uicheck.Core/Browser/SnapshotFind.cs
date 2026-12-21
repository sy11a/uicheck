using System.Text;

namespace Uicheck.Core.Browser;

/// <summary>
/// The matches of a find in the lines of a snapshot. An element matches by its name; an item
/// of a list, a menu or a toolbar, or a control, also matches by the text it shows (the value
/// of its line, as <c>listitem: Modify</c>), and such an element matches as well when a plain
/// text line right under it holds the text: the element is the match, never the text line. A
/// match by text inside a grid or a table (the data rows) counts only when nothing else
/// matches, so a find of a word of a toolbar does not list every row that holds it.
/// </summary>
internal static class SnapshotFind
{
    // The role of a plain text line of the snapshot.
    private const string TextRole = "text";

    // The roles whose shown text names the element for a find: the items of lists, menus,
    // tabs and trees, and the controls that act on a click.
    private static readonly HashSet<string> _items =
    [
        with(StringComparer.Ordinal),
        "listitem", "menuitem", "menuitemcheckbox", "menuitemradio", "option", "tab", "treeitem",
        "button", "link", "checkbox", "radio", "switch",
    ];

    // The roles of the grids and the tables whose data rows a match by text keeps out.
    private static readonly HashSet<string> _grids = [with(StringComparer.Ordinal), "grid", "table", "treegrid"];

    /// <summary>
    /// The matches of the text in the lines of a snapshot, in the order of the page: the
    /// matches by name and by text together; the matches by text in a grid or a table only
    /// when there are no others.
    /// </summary>
    /// <param name="lines">The lines of the snapshot.</param>
    /// <param name="text">The text the agent looks for; its case does not matter.</param>
    /// <returns>The matches.</returns>
    internal static IReadOnlyList<SnapshotMatch> Matches(IReadOnlyList<SnapshotLine> lines, string text)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(text);

        Tree tree = Tree.Of(lines);
        Dictionary<(string Role, string Name), int> seen = [];
        HashSet<int> taken = [];
        List<SnapshotMatch> matches = [];
        List<SnapshotMatch> inGrids = [];
        for (int index = 0; index < lines.Count; index++)
        {
            SnapshotLine line = lines[index];
            if (line.Name is not null)
            {
                (string Role, string Name) key = (line.Role, line.Name);
                int place = seen.GetValueOrDefault(key);
                seen[key] = place + 1;
                if (line.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(new SnapshotMatch(line.Role, line.Name, place));
                    _ = taken.Add(index);
                    continue;
                }
            }

            if (line.Value is not { } shown || !shown.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The text the line shows: of an item itself, or of a plain text line right under one.
            int item = ItemOf(lines, tree, index);
            if (item < 0 || !taken.Add(item))
            {
                continue;
            }

            SnapshotMatch match = new(lines[item].Role, shown, tree.PlaceByText(item, shown), byText: true);
            (tree.InGrid[item] ? inGrids : matches).Add(match);
        }

        return matches.Count > 0 || inGrids.Count is 0 ? matches : inGrids;
    }

    /// <summary>
    /// The text as a find by text compares it: the runs of white space are one space, at
    /// neither end, and the case does not matter (the way the driver matches a text).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The text in that form.</returns>
    internal static string Normal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        StringBuilder normal = new(text.Length);
        bool space = false;
        foreach (char character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                space = normal.Length > 0;
                continue;
            }

            if (space)
            {
                _ = normal.Append(' ');
                space = false;
            }

            _ = normal.Append(char.ToLowerInvariant(character));
        }

        return normal.ToString();
    }

    // The element a line that shows the text stands for: the line itself when it is an item,
    // its parent when it is a plain text line right under an item; -1 for none.
    private static int ItemOf(IReadOnlyList<SnapshotLine> lines, Tree tree, int index)
    {
        if (_items.Contains(lines[index].Role))
        {
            return index;
        }

        if (string.Equals(lines[index].Role, TextRole, StringComparison.Ordinal)
            && tree.Parents[index] is int parent
            && _items.Contains(lines[parent].Role))
        {
            return parent;
        }

        return -1;
    }

    // The shape of the snapshot: the parent of each line, whether a line is inside a grid or
    // a table, and the text each line holds with all its lines below (the text the driver
    // reads when it finds an element by its text).
    private sealed class Tree
    {
        private readonly IReadOnlyList<SnapshotLine> _lines;

        private Tree(IReadOnlyList<SnapshotLine> lines, int?[] parents, bool[] inGrid, string[] texts)
        {
            _lines = lines;
            Parents = parents;
            InGrid = inGrid;
            Texts = texts;
        }

        // The parent of each line; null for a line at the top.
        internal int?[] Parents { get; }

        // True for a line inside a grid or a table.
        internal bool[] InGrid { get; }

        // The text of each line with its lines below, in the form of Normal.
        internal string[] Texts { get; }

        internal static Tree Of(IReadOnlyList<SnapshotLine> lines)
        {
            int?[] parents = new int?[lines.Count];
            bool[] inGrid = new bool[lines.Count];
            StringBuilder[] texts = new StringBuilder[lines.Count];
            List<int> open = [];
            for (int index = 0; index < lines.Count; index++)
            {
                SnapshotLine line = lines[index];
                while (open.Count > 0 && lines[open[^1]].Level >= line.Level)
                {
                    Close(open, lines, texts);
                }

                if (open.Count > 0)
                {
                    int parent = open[^1];
                    parents[index] = parent;
                    inGrid[index] = inGrid[parent] || _grids.Contains(lines[parent].Role);
                }

                texts[index] = new StringBuilder();
                open.Add(index);
            }

            while (open.Count > 0)
            {
                Close(open, lines, texts);
            }

            return new Tree(lines, parents, inGrid, [.. texts.Select(text => Normal(text.ToString()))]);
        }

        // The place of an element found by a text among the elements of its role that hold
        // that text, in the order of the page: an element that holds the text in a line below
        // it (the item of a menu that holds a sub-menu) counts as well, as the driver counts it.
        internal int PlaceByText(int item, string shown)
        {
            string role = _lines[item].Role;
            string needle = Normal(shown);
            int place = 0;
            for (int index = 0; index < item; index++)
            {
                if (string.Equals(_lines[index].Role, role, StringComparison.Ordinal)
                    && Texts[index].Contains(needle, StringComparison.Ordinal))
                {
                    place++;
                }
            }

            return place;
        }

        // Ends the last open line: a line with lines below holds their text, a line without
        // them holds the text it shows (its value, else its name); its parent holds it too.
        private static void Close(List<int> open, IReadOnlyList<SnapshotLine> lines, StringBuilder[] texts)
        {
            int index = open[^1];
            open.RemoveAt(open.Count - 1);
            StringBuilder text = texts[index];
            if (text.Length is 0)
            {
                _ = text.Append(lines[index].Value ?? lines[index].Name);
            }

            if (open.Count is 0)
            {
                return;
            }

            _ = texts[open[^1]].Append(' ').Append(text);
        }
    }
}
