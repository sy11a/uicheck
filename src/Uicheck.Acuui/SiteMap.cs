using System.Text.Json;

namespace Uicheck.Acuui;

/// <summary>
/// The site map of the site, as far as the layer keeps it: the dashboards by screen id with
/// their GUID and title, the GUIDs back to their screen id, and the other screen ids. The site
/// map is data of the site and untrusted: it is read within bounds, a node is a dashboard
/// only when its URL passes the trust rules, and nothing of it but a parsed GUID ever reaches a
/// URL the layer opens. Pure: no input or output.
/// </summary>
internal sealed class SiteMap
{
    /// <summary>
    /// The largest body of a site map the layer reads.
    /// </summary>
    public const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// The deepest nesting of a site map the layer reads.
    /// </summary>
    public const int MaxDepth = 64;

    /// <summary>
    /// The most objects of a site map the layer reads.
    /// </summary>
    public const int MaxNodes = 100_000;

    /// <summary>
    /// The longest title of a node the layer keeps: a longer one is cut.
    /// </summary>
    public const int MaxTitle = 256;

    // The longest URL of a node the trust rules look at: a longer one is refused.
    private const int MaxUrl = 2048;

    // The mark of a node that names the page of the dashboards: such a node is a dashboard
    // when its URL holds the mark as it is and passes the trust rules, and refused when it does
    // not. A URL that holds the mark only once its percent escapes are decoded is refused.
    private const string DashboardMark = "Dashboard.html";

    private readonly Dictionary<string, Entry> _entries;
    private readonly Dictionary<Guid, string?> _screens;

    private SiteMap(Dictionary<string, Entry> entries, Dictionary<Guid, string?> screens)
    {
        _entries = entries;
        _screens = screens;
    }

    /// <summary>
    /// Gets the number of the screen ids the map holds.
    /// </summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Reads a site map: any JSON object, at any depth, with the string properties
    /// <c>screenID</c> and <c>url</c> is a node, and <c>title</c> is optional; every other
    /// property is ignored. A <c>screenID</c> that is not a screen id is skipped.
    /// </summary>
    /// <param name="body">The body of the site map, as the site answered it.</param>
    /// <param name="site">The base URL of the site: the trust rules hold the URLs of the nodes to it.</param>
    /// <returns>The map, or null when the body is not readable: above <see cref="MaxBytes"/>,
    /// deeper than <see cref="MaxDepth"/>, more than <see cref="MaxNodes"/> objects, not JSON, a
    /// node property given twice in one object, or no node at all.</returns>
    public static SiteMap? Parse(ReadOnlySpan<byte> body, Uri site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (body.Length > MaxBytes)
        {
            return null;
        }

        // A byte order mark is no part of the JSON.
        if (body.StartsWith("\uFEFF"u8))
        {
            body = body[3..];
        }

        Dictionary<string, Entry> entries = [with(StringComparer.Ordinal)];
        Dictionary<Guid, string?> screens = [];
        try
        {
            return Read(body, site, entries, screens) ? new SiteMap(entries, screens) : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Looks a screen id up.
    /// </summary>
    /// <param name="screen">The screen id.</param>
    /// <returns>What the map holds for it.</returns>
    public SiteMapLookup Find(string screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!_entries.TryGetValue(screen, out Entry? entry))
        {
            return new(SiteMapKind.Absent, Guid.Empty, Title: null, Count: 0);
        }

        // A node of the id that failed the trust rules refuses the id, whatever the others say.
        if (entry.Refused)
        {
            return new(SiteMapKind.Refused, Guid.Empty, Title: null, Count: 0);
        }

        return entry.Dashboards.Count switch
        {
            0 => new(SiteMapKind.Screen, Guid.Empty, Title: null, Count: 0),
            1 => new(SiteMapKind.Dashboard, entry.Dashboards[0].Guid, entry.Dashboards[0].Title, Count: 1),
            int count => new(SiteMapKind.Duplicate, Guid.Empty, Title: null, count),
        };
    }

    /// <summary>
    /// The screen id and the title of a dashboard by its GUID.
    /// </summary>
    /// <param name="dashboard">The GUID of the dashboard.</param>
    /// <returns>The screen id and the title (null when the node has none), or null when the map
    /// lists the GUID under no screen id, or under more than one.</returns>
    public (string Screen, string? Title)? Dashboard(Guid dashboard)
    {
        if (!_screens.TryGetValue(dashboard, out string? screen) || screen is null)
        {
            return null;
        }

        SiteMapLookup lookup = Find(screen);
        return lookup.Kind is SiteMapKind.Dashboard && lookup.Guid == dashboard ? (screen, lookup.Title) : null;
    }

    /// <summary>
    /// The GUID of a node URL that passes the trust rules: a path-absolute URL (<c>/...</c>) or
    /// an absolute <c>http</c>/<c>https</c> URL without userinfo, on the origin of the site, whose
    /// path is the page of the dashboards under the root of the site (ignoring case) and whose
    /// query holds exactly one <c>id</c> with a GUID. <c>//host</c>, <c>\</c>, <c>~</c>, other
    /// schemes, white space and control characters are refused.
    /// </summary>
    /// <param name="url">The URL of the node.</param>
    /// <param name="site">The base URL of the site.</param>
    /// <returns>The GUID, or null when the URL is refused.</returns>
    public static Guid? TrustedDashboard(string url, Uri site)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(site);

        if (url.Length is 0 or > MaxUrl
            || url.StartsWith("//", StringComparison.Ordinal)
            || url.Contains('\\', StringComparison.Ordinal)
            || url.Contains('~', StringComparison.Ordinal)
            || url.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return null;
        }

        Uri? resolved;
        if (url.StartsWith('/'))
        {
            _ = Uri.TryCreate(site, url, out resolved);
        }
        else if (!Uri.TryCreate(url, UriKind.Absolute, out resolved)
            || !(resolved.Scheme == Uri.UriSchemeHttp || resolved.Scheme == Uri.UriSchemeHttps))
        {
            return null;
        }

        return resolved is null ? null : ScreenAddress.DashboardFromUrl(resolved, site);
    }

    // Reads the tokens of the body into the entries; false when the body holds no node, or
    // more objects than the bound.
    private static bool Read(
        ReadOnlySpan<byte> body,
        Uri site,
        Dictionary<string, Entry> entries,
        Dictionary<Guid, string?> screens)
    {
        Utf8JsonReader reader = new(
            body,
            new JsonReaderOptions
            {
                MaxDepth = MaxDepth,
                CommentHandling = JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            });

        Walk walk = new(site, entries, screens);
        while (reader.Read())
        {
            if (!walk.Token(ref reader))
            {
                return false;
            }
        }

        // A body that ends inside a value is no JSON: the reader of the whole body says so.
        return reader.BytesConsumed == body.Length && walk.Nodes > 0;
    }

    // The title cut to its bound, never between the halves of a pair of surrogates.
    private static string Cut(string title)
    {
        int end = MaxTitle;
        if (char.IsHighSurrogate(title[end - 1]))
        {
            end--;
        }

        return title[..end];
    }

    // Keeps a node: a dashboard when its URL names the page of the dashboards and passes the
    // trust rules, refused when it names that page and fails them or names it only in percent
    // escapes, else a screen.
    private static void Keep(
        Dictionary<string, Entry> entries,
        Dictionary<Guid, string?> screens,
        string screen,
        string url,
        string? title,
        Uri site)
    {
        if (!ScreenAddress.IsScreenId(screen))
        {
            return;
        }

        if (!entries.TryGetValue(screen, out Entry? entry))
        {
            entry = new Entry();
            entries[screen] = entry;
        }

        bool marked = url.Contains(DashboardMark, StringComparison.OrdinalIgnoreCase);
        if (!marked
            && !(url.Contains('%', StringComparison.Ordinal)
                && Uri.UnescapeDataString(url).Contains(DashboardMark, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        if (!marked || TrustedDashboard(url, site) is not { } dashboard)
        {
            entry.Refused = true;
            return;
        }

        if (!entry.Dashboards.Exists(kept => kept.Guid == dashboard))
        {
            entry.Dashboards.Add((dashboard, title));
        }

        // A GUID listed under two screen ids names neither of them.
        screens[dashboard] = !screens.TryGetValue(dashboard, out string? other)
            || string.Equals(other, screen, StringComparison.Ordinal)
                ? screen
                : null;
    }

    // The walk of the tokens of a site map: the fields of the open objects, innermost last,
    // and the count of the objects and of the nodes.
    private sealed class Walk(Uri site, Dictionary<string, Entry> entries, Dictionary<Guid, string?> screens)
    {
        private readonly Stack<Node> _open = new();
        private int _objects;

        public int Nodes { get; private set; }

        // Takes one token; false when the map is not readable: more objects than the bound,
        // or a field given twice in one object.
        public bool Token(ref Utf8JsonReader reader)
        {
            JsonTokenType type = reader.TokenType;
            if (type is JsonTokenType.StartObject)
            {
                Skip();
                _open.Push(new Node());
                return ++_objects <= MaxNodes;
            }

            if (type is JsonTokenType.EndObject)
            {
                End();
                return true;
            }

            if (!_open.TryPeek(out Node? node))
            {
                return true;
            }

            if (type is JsonTokenType.PropertyName)
            {
                return node.Expect(ref reader);
            }

            if (type is JsonTokenType.String)
            {
                node.Take(ref reader);
                return true;
            }

            // An array or a scalar is no value of a node field.
            node.Pending = Field.None;
            return true;
        }

        // A value that is not a string ends the field the innermost object expects.
        private void Skip()
        {
            if (!_open.TryPeek(out Node? node))
            {
                return;
            }

            node.Pending = Field.None;
        }

        // Closes the innermost object: a node when it held a screenID and a url.
        private void End()
        {
            if (_open.Pop() is not { ScreenId: { } screen, Url: { } url } node)
            {
                return;
            }

            Nodes++;
            Keep(entries, screens, screen, url, node.Title, site);
        }
    }

    // The fields of a node an object may hold.
    [Flags]
    private enum Field
    {
        None = 0,
        ScreenId = 1 << 0,
        Url = 1 << 1,
        Title = 1 << 2,
    }

    // The fields of one open object.
    private sealed class Node
    {
        public Field Seen { get; private set; }

        public Field Pending { get; set; }

        public string? ScreenId { get; private set; }

        public string? Url { get; private set; }

        public string? Title { get; private set; }

        // Notes the field of a node a property name names, for the value that follows it: a
        // screenID, url or title. A field given twice in one object makes the map unreadable:
        // the reader cannot tell which of the two the site meant.
        public bool Expect(ref Utf8JsonReader reader)
        {
            Pending = Field.None;
            if (reader.ValueTextEquals("screenID"u8))
            {
                Pending = Field.ScreenId;
            }
            else if (reader.ValueTextEquals("url"u8))
            {
                Pending = Field.Url;
            }
            else if (reader.ValueTextEquals("title"u8))
            {
                Pending = Field.Title;
            }

            if (Pending is Field.None)
            {
                return true;
            }

            if ((Seen & Pending) is not Field.None)
            {
                return false;
            }

            Seen |= Pending;
            return true;
        }

        // Takes a string value for the field the object expects, if any.
        public void Take(ref Utf8JsonReader reader)
        {
            Field field = Pending;
            Pending = Field.None;
            if (field is Field.ScreenId)
            {
                ScreenId = reader.GetString();
            }
            else if (field is Field.Url)
            {
                Url = reader.GetString();
            }
            else if (field is Field.Title)
            {
                string value = reader.GetString() ?? string.Empty;
                Title = value.Length > MaxTitle ? Cut(value) : value;
            }
        }
    }

    // What the map holds for one screen id.
    private sealed class Entry
    {
        public List<(Guid Guid, string? Title)> Dashboards { get; } = [];

        public bool Refused { get; set; }
    }
}
