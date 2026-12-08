using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Skill;

namespace Uicheck.Acuui;

/// <summary>
/// The candidates of a layer: the base table that ships with the layer, the overlay of the site
/// (<c>&lt;site&gt;.candidates.json</c> in the config directory of the user, read fresh for every
/// command, never kept across commands), and the rows that cover the build of the page. The state
/// of the table belongs to the layer instance that owns it: its constructor takes the environment
/// of the process, as the constructor of the layer takes its clock, and the profile it starts with
/// names the site. The build of a page is kept for that page and the screen its marker read named,
/// so two layers of one process with different sites never see each other's overlays, a screen
/// read of one page never takes the build of another, and a page whose build is not known reads
/// without the rows pinned to builds.
/// </summary>
internal sealed class Candidates
{
    // The name of the file of the base table, as the refusals of the base name it, and the name
    // of the part of the assembly that carries the table.
    private const string BaseFileName = "AcuuiCandidates.json";
    private const string BaseResourceName = "Uicheck.Acuui.Candidates.json";

    // The suffix of the file of the overlay of a site in the config directory of the user; the
    // facade of the config of the table names the overlay of a site with it too.
    internal const string OverlaySuffix = ".candidates.json";

    // The names of the capabilities of the table, as the files carry them and the notes do.
    public const string ScreenReady = "screen-ready";
    public const string DashboardReady = "dashboard-ready";
    public const string Widgets = "widgets";
    public const string WidgetContent = "widget-content";
    public const string Grids = "grids";
    public const string Loading = "loading";
    public const string Empty = "empty";
    public const string Counter = "counter";
    public const string Tabs = "tabs";

    // The names of the capabilities of the table, as the files carry them and the notes do.
    internal static readonly FrozenSet<string> Names =
        new[] { ScreenReady, DashboardReady, Widgets, WidgetContent, Grids, Loading, Empty, Counter, Tabs }
            .ToFrozenSet(StringComparer.Ordinal);

    // The payload of each row the reads of the layer compose, by the capability and the id of
    // the row: true for a prefix, false for a selector. A row of an id of its own is composed
    // by no read of the layer, and may carry either payload.
    private static bool? PayloadOf(string capability, string id)
    {
        return (capability, id) switch
        {
            (Widgets, WidgetElement) or (WidgetContent, TypeToken) => true,
            (ScreenReady, ScreenContainer) or (DashboardReady, DashboardContainer)
                or (WidgetContent, ContentElement) or (Grids, GridElement) or (Grids, ContentTable)
                or (Grids, HeaderTable) or (Grids, HeaderCell) or (Grids, DataRow)
                or (Loading, GridLoader) or (Empty, GridEmptyMessage) or (Counter, RecordsCounter)
                or (Tabs, TabElement) => false,
            _ => null,
        };
    }

    /// <summary>
    /// The mismatch of a row of a candidates file against the reads of the layer that compose
    /// it by its capability and its id: a row of a known id carries the payload the reads take
    /// from it, and the data row carries the place of a row, which its selector names by an
    /// attribute without a value, so the selector must end in <c>]</c> and its last attribute
    /// must carry none: the read writes the place of the row into it. Null when the row fits,
    /// and for a row of an id of its own; the reader refuses a row with a mismatch at the line
    /// it is on, so a file of another shape is refused at load, uniformly for every command.
    /// </summary>
    /// <param name="capability">The name of the capability the row is in.</param>
    /// <param name="id">The id of the row.</param>
    /// <param name="prefix">True when the payload of the row is a prefix; false when it is a selector.</param>
    /// <param name="value">The selector or the prefix, as the file carries it.</param>
    /// <returns>The reason of the mismatch; null when the row fits.</returns>
    internal static string? RowMismatch(string capability, string id, bool prefix, string value)
    {
        if (PayloadOf(capability, id) is not { } expected)
        {
            return null;
        }

        if (expected != prefix)
        {
            return expected
                ? "the row '" + id + "' takes a prefix, not a selector"
                : "the row '" + id + "' takes a selector, not a prefix";
        }

        if (capability != Grids || id != DataRow)
        {
            return null;
        }

        if (!value.EndsWith(']'))
        {
            return "the row '" + DataRow + "' must end in ]";
        }

        int open = value.LastIndexOf('[');
        return open < 0 || value.IndexOf('=', open) >= 0
            ? "the row '" + DataRow
                + "' must name an attribute without a value: the read writes the place of the row into it"
            : null;
    }

    // The ids of the rows the reads of the layer take, one per concern, as the files carry them.
    public const string ScreenContainer = "screen-container";
    public const string DashboardContainer = "dashboard-container";
    public const string WidgetElement = "widget-element";
    public const string ContentElement = "content-element";
    public const string TypeToken = "type-token";
    public const string GridElement = "grid-element";
    public const string ContentTable = "content-table";
    public const string HeaderTable = "header-table";
    public const string HeaderCell = "header-cell";
    public const string DataRow = "data-row";
    public const string GridLoader = "grid-loader";
    public const string GridEmptyMessage = "grid-empty-message";
    public const string RecordsCounter = "records-counter";
    public const string TabElement = "tab-element";

    // The base table, read once: it ships with the layer and does not change while the process runs.
    private static readonly Lazy<CandidatesTable> _baseTable =
        new(() => ReadBase(), LazyThreadSafetyMode.ExecutionAndPublication);

    // The environment of the process of the layer, and the name of its site: the file of the
    // overlay of the site is read out of them.
    private readonly IUserEnvironment? _environment;
    private volatile string? _site;

    // The build every page of the layer told, for the screen it told it on: the rows of a read
    // of a page are picked against it. The table holds its pages weakly and is safe for
    // concurrent use.
    private readonly ConditionalWeakTable<IPage, PageBuild> _builds = [];

    /// <summary>
    /// The base table of the layer: the rows of the file that ships with it.
    /// </summary>
    internal static CandidatesTable Base => _baseTable.Value;

    /// <summary>
    /// Initializes the candidates of a layer.
    /// </summary>
    /// <param name="environment">The environment of the process that hosts the layer; null when
    /// the owner gives none: the layer then reads the base table alone.</param>
    public Candidates(IUserEnvironment? environment) => _environment = environment;

    /// <summary>
    /// Names the site of the layer: the overlay of the site is read under this name. The layer
    /// calls it when it takes a profile; the name is pinned on the first call, as the origin the
    /// layer serves is, and a second call under another name refuses, so one layer never reads
    /// the overlay of another site.
    /// </summary>
    /// <param name="site">The name of the site, as the profile of the site carries it.</param>
    /// <returns>True when the layer reads under this name; false when it is pinned to another one.</returns>
    public bool ForSite(string site)
    {
        ArgumentNullException.ThrowIfNull(site);
        string? kept = Interlocked.CompareExchange(ref _site, site, comparand: null);
        return kept is null || string.Equals(kept, site, StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps the build the marker read of a page saw: the reads of that page pick the rows whose
    /// builds carry it, and the reads of the page for another screen than the one named here
    /// start over at an unknown build, until a marker read names the screen it shows then.
    /// </summary>
    /// <param name="page">The page the marker read asked.</param>
    /// <param name="screen">The screen the page showed at the read.</param>
    /// <param name="build">The build string the page told; null when it told none.</param>
    public void Seen(IPage page, string screen, string? build)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(screen);
        _builds.GetValue(page, static _ => new PageBuild()).Value = new ToldBuild(screen, build);
    }

    /// <summary>
    /// The table of a read: the base, the overlay of the site read fresh, and the rows that cover
    /// the build of the page for the screen it shows now. The page of the dashboards, a page
    /// whose build was never read, and one that moved to another screen since, read at an unknown
    /// build: no row pinned to builds holds for them. A file of the overlay that does not load
    /// refuses the read with the line of the refusal, as a file of the sites that does not load
    /// refuses every command.
    /// </summary>
    /// <param name="page">The page of the command.</param>
    /// <returns>The table.</returns>
    /// <exception cref="CandidatesException">The overlay of the site does not load.</exception>
    public CandidatesTable Load(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        CandidatesTable table = Base;
        string? path = OverlayPath();
        if (path is not null && File.Exists(path))
        {
            table = Merge(table, ReadOverlay(path));
        }

        return Filter(table, BuildOf(page));
    }

    // Tells whether a failure of a read is the refusal of a candidates file, so that the layer
    // answers it as its own refusal.
    public static bool IsRefusal(Exception exception) => exception is CandidatesException;

    /// <summary>
    /// The script of the readiness of a screen, out of the table of the read of the page: the
    /// container of a Modern UI screen is a row of the table.
    /// </summary>
    /// <param name="table">The table of the command: the one snapshot the wait reads.</param>
    /// <returns>The script.</returns>
    public static string ScreenReadyScript(CandidatesTable table)
    {
        return ReadyScriptTemplate.Replace(
            "CONTAINER",
            CandidatesTable.Literal(table.Selector(ScreenReady, ScreenContainer)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The answer of a screen that did not build itself within the bound, with the note of the
    /// row the read of the readiness needed and the table had not for the build: the readiness
    /// of a Modern UI screen is a row of the table, and a read without it waits for a container
    /// no rule names.
    /// </summary>
    /// <param name="table">The table of the command: the one snapshot the answer reads.</param>
    /// <param name="screen">The screen the page shows.</param>
    /// <returns>The answer.</returns>
    public static Answer ScreenNotReady(CandidatesTable table, string screen)
    {
        return new Answer(
            AcuuiLayer.NotReady(screen).Line + table.Notes((ScreenReady, ScreenContainer)),
            ExitCode.Timeout);
    }

    // The build of the page for the screen it shows now: the one the marker read saw on that
    // screen. Unknown (null) when the page shows no screen now, shows another one than the read
    // named, or the read saw no marker.
    private string? BuildOf(IPage page)
    {
        string? screen = Uri.TryCreate(page.Url, UriKind.Absolute, out Uri? url)
            ? ScreenAddress.ScreenFromUrl(url)
            : null;
        return screen is not null
            && _builds.TryGetValue(page, out PageBuild? seen)
            && seen.Value is { } told
            && string.Equals(told.Screen, screen, StringComparison.Ordinal)
                ? told.Build
                : null;
    }

    // The build a page told: the screen it told it on, and the string it told there. One
    // immutable pair, swapped whole: a read that runs while the page tells another screen sees
    // the pair of the screen before, never the screen of one read and the build of another.
    private sealed record ToldBuild(string Screen, string? Build);

    // The build a page told, for the screen it told it on. The holder is safe for concurrent
    // use: the pair is swapped as one reference.
    private sealed class PageBuild
    {
        public volatile ToldBuild? Value;
    }

    // The script of the readiness of a screen. A Modern UI screen is a script application on the
    // body (aurelia-app): at its load the body is empty, then a splash ("Screen is loading...")
    // covers the containers of the screen while they fill, and the splash goes when the screen is
    // built. The container the wait looks for is a row of the candidates table; a table that
    // carries no row for the build of the page waits for a container no rule names, and the
    // answer says so. A page that is not such an application is ready as it is. The page may
    // change what the script sees: that moves the end of the wait only, within its bound.
    private const string ReadyScriptTemplate = """
        () => {
          const body = document.body;
          if (!body || !body.hasAttribute('aurelia-app')) {
            return true;
          }
          const container = CONTAINER;
          if (container ? !document.querySelector(container) : true) {
            return false;
          }
          for (const splash of document.querySelectorAll('.splash')) {
            const shown = typeof splash.checkVisibility === 'function'
              ? splash.checkVisibility()
              : splash.getClientRects().length > 0;
            if (shown) {
              return false;
            }
          }
          return true;
        }
        """;

    // The file of the overlay of the site, read fresh, and its capabilities; the refusal of a
    // file that cannot be read or does not load carries the file, the reason and the line.
    internal static IReadOnlyDictionary<string, CandidateCapability> ReadOverlay(string path)
    {
        string fileName = Path.GetFileName(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            throw new CandidatesException(fileName + ": the file could not be read");
        }

        return CandidatesReader.Read(fileName, WithoutMark(bytes));
    }

    // The file of the overlay of the site; null when the layer has no site, no environment of its
    // process, or the user has no config directory.
    private string? OverlayPath()
    {
        string? site = _site;
        IUserEnvironment? environment = _environment;
        if (site is null || environment is null)
        {
            return null;
        }

        string? directory = SitePaths.ConfigDirectory(environment);
        return directory is null ? null : Path.Combine(directory, site + OverlaySuffix);
    }

    // The table of the site over the base: a row of the overlay whose id names a row of the base
    // takes its place, a row of an id of its own is added, and no row of the base is removed.
    private static CandidatesTable Merge(CandidatesTable baseTable, IReadOnlyDictionary<string, CandidateCapability> overlay)
    {
        Dictionary<string, CandidateCapability> merged = [with(StringComparer.Ordinal)];
        foreach (KeyValuePair<string, CandidateCapability> capability in baseTable.Capabilities)
        {
            merged[capability.Key] = overlay.TryGetValue(capability.Key, out CandidateCapability? over)
                ? capability.Value with { Rows = OverRows(capability.Value.Rows, over.Rows) }
                : capability.Value;
        }

        foreach (KeyValuePair<string, CandidateCapability> capability in overlay)
        {
            if (!merged.ContainsKey(capability.Key))
            {
                merged[capability.Key] = capability.Value;
            }
        }

        return new CandidatesTable(merged);
    }

    // The rows of a capability of the site: the rows of the base, each replaced by the row of its
    // id when the overlay carries one, and the rows of new ids of the overlay added at the end.
    // The facade of the config of the table reads the rows of the merge out of it too.
    internal static IReadOnlyList<CandidateRow> OverRows(IReadOnlyList<CandidateRow> baseRows, IReadOnlyList<CandidateRow> overRows)
    {
        List<CandidateRow> rows = [];
        foreach (CandidateRow row in baseRows)
        {
            rows.Add(overRows.FirstOrDefault(over => string.Equals(over.Id, row.Id, StringComparison.Ordinal)) ?? row);
        }

        foreach (CandidateRow over in overRows)
        {
            if (baseRows.All(row => !string.Equals(row.Id, over.Id, StringComparison.Ordinal)))
            {
                rows.Add(over);
            }
        }

        return rows;
    }

    // The rows that cover the build of the page, per capability. A capability whose rows all
    // wait out stays with none: the reads that compose one of its rows answer as they answer a
    // page that shows none of its markers, and say so in a note. An unknown build covers no row
    // pinned to builds: a page whose build the layer does not know reads without them, and the
    // answers say so.
    private static CandidatesTable Filter(CandidatesTable table, string? build)
    {
        Dictionary<string, CandidateCapability> covered = [with(StringComparer.Ordinal)];
        foreach (KeyValuePair<string, CandidateCapability> capability in table.Capabilities)
        {
            covered[capability.Key] = capability.Value with
            {
                Rows = [.. capability.Value.Rows.Where(row => row.Covers(build))],
            };
        }

        return new CandidatesTable(covered);
    }

    // The base table out of the part of the assembly that carries it: the table travels with the
    // layer, so a host that takes the assembly out of a package or a single bundle has it too.
    private static CandidatesTable ReadBase()
    {
        string text;
        try
        {
            text = SkillFile.Resource(typeof(Candidates), BaseResourceName);
        }
        catch (InvalidOperationException)
        {
            throw new CandidatesException(BaseFileName + ": the table of the layer could not be read");
        }

        return new CandidatesTable(CandidatesReader.Read(BaseFileName, Encoding.UTF8.GetBytes(text)));
    }

    // The bytes of a file without the mark of the byte order: that mark is not JSON.
    private static byte[] WithoutMark(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] is 0xEF && bytes[1] is 0xBB && bytes[2] is 0xBF)
        {
            return bytes[3..];
        }

        return bytes;
    }
}
