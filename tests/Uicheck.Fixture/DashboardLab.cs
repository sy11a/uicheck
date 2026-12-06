namespace Uicheck.Fixture;

/// <summary>
/// The dashboards of the lab as its site map lists them: the screen ids, the GUIDs (written in upper case in the site
/// map, so a reader shows its own form) and the titles the tests expect.
/// </summary>
public static class DashboardLab
{
    /// <summary>
    /// The dashboard the site map lists with a clean URL.
    /// </summary>
    public const string CustomerViewId = "DB000031";

    /// <summary>
    /// The GUID of <see cref="CustomerViewId"/>, as the site map writes it.
    /// </summary>
    public const string CustomerViewGuid = "6F9619FF-8B86-D011-B42D-00C04FC964FF";

    /// <summary>
    /// The title of <see cref="CustomerViewId"/>.
    /// </summary>
    public const string CustomerViewTitle = "Customer View";

    /// <summary>
    /// A second dashboard with a clean URL.
    /// </summary>
    public const string SecondId = "DB000032";

    /// <summary>
    /// The GUID of <see cref="SecondId"/>.
    /// </summary>
    public const string SecondGuid = "0b5e9a8c-3d2f-4e71-9a60-5c1d2e3f4a5b";

    /// <summary>
    /// The title of <see cref="SecondId"/>.
    /// </summary>
    public const string SecondTitle = "Second Board";

    /// <summary>
    /// A screen node: the site map lists the screen with the URL of the shell.
    /// </summary>
    public const string ScreenId = "SO301000";

    /// <summary>
    /// A dashboard node whose URL is on another origin (the same server under the name localhost).
    /// </summary>
    public const string OffOriginId = "DBBAD001";

    /// <summary>
    /// A dashboard node whose id is not a GUID.
    /// </summary>
    public const string BadGuidId = "DBBAD002";

    /// <summary>
    /// A dashboard id the site map lists twice, with two GUIDs.
    /// </summary>
    public const string DuplicateId = "DBDUP001";

    /// <summary>
    /// The first GUID of <see cref="DuplicateId"/>.
    /// </summary>
    public const string DuplicateGuidOne = "11111111-2222-4333-8444-555555555555";

    /// <summary>
    /// The second GUID of <see cref="DuplicateId"/>.
    /// </summary>
    public const string DuplicateGuidTwo = "66666666-7777-4888-9999-aaaaaaaaaaaa";

    /// <summary>
    /// A dashboard whose title is 300 characters long.
    /// </summary>
    public const string LongTitleId = "DBLONG01";

    /// <summary>
    /// The GUID of <see cref="LongTitleId"/>.
    /// </summary>
    public const string LongTitleGuid = "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d";

    /// <summary>
    /// A dashboard whose title holds the fields of an open answer.
    /// </summary>
    public const string FieldTitleId = "DBFLD001";

    /// <summary>
    /// The GUID of <see cref="FieldTitleId"/>.
    /// </summary>
    public const string FieldTitleGuid = "f0e1d2c3-b4a5-4968-8776-655443322110";

    /// <summary>
    /// The title of <see cref="FieldTitleId"/>: the words of a status and a build in it.
    /// </summary>
    public const string FieldTitle = "x status=500 build=p\"1\"";

    /// <summary>
    /// The dashboard /__sitemap-add makes appear on the next read of the site map.
    /// </summary>
    public const string LateId = "DBLATE01";

    /// <summary>
    /// The GUID of <see cref="LateId"/>.
    /// </summary>
    public const string LateGuid = "9c8b7a65-4321-4fed-bcba-987654321012";

    /// <summary>
    /// The title of <see cref="LateId"/>.
    /// </summary>
    public const string LateTitle = "Late Board";

    /// <summary>
    /// The GUID of the dashboard /__sitemap-shadow lists for <see cref="ScreenId"/>, a screen the site serves.
    /// </summary>
    public const string ShadowGuid = "3d4c5b6a-7980-4a1b-9c2d-3e4f5a6b7c8d";

    /// <summary>
    /// The title of the dashboard of <see cref="ShadowGuid"/>.
    /// </summary>
    public const string ShadowTitle = "Shadow Board";

    /// <summary>
    /// A GUID no site map lists whose page builds the container of the widgets and no widget in it: a dashboard that
    /// shows nothing.
    /// </summary>
    public const string EmptyGuid = "e0e0e0e0-1111-4222-8333-444455556666";

    /// <summary>
    /// A GUID no site map lists whose page shows one tile, #early, filled with no loader by a request that starts while
    /// the document loads and is answered after the data delay.
    /// </summary>
    public const string SlowGuid = "5a5a5a5a-1111-4222-8333-444455556666";

    /// <summary>
    /// A GUID no site map lists whose page shows one tile, #forget, and makes a request under the request prefixes whose
    /// answer it never reads.
    /// </summary>
    public const string ForgetGuid = "f0f0f0f0-1111-4222-8333-444455556666";

    /// <summary>
    /// A GUID no site map lists whose page shows one tile, #poll, and holds a request outside the request prefixes open
    /// for as long as the page lives.
    /// </summary>
    public const string PollGuid = "babababa-1111-4222-8333-444455556666";

    /// <summary>
    /// The GUID of the stock grid widget Open Orders of <see cref="CustomerViewId"/>, as its page writes it.
    /// </summary>
    public const string OrdersGridWidgetGuid = "00000000-0000-4000-8000-000000000001";

    /// <summary>
    /// The GUID of the second widget Open Orders of <see cref="CustomerViewId"/>, a plain table, as its page writes it
    /// (upper case).
    /// </summary>
    public const string OrdersTableWidgetGuid = "C0FFEE00-AAAA-4BBB-8CCC-0000000000A2";

    /// <summary>
    /// The GUID of the tile Margin of <see cref="CustomerViewId"/>, as its page writes it (upper case). The widget is
    /// <see cref="MarginWidth"/> x <see cref="MarginHeight"/> px.
    /// </summary>
    public const string MarginWidgetGuid = "AB12CD34-0000-4000-8000-00000000C0DE";

    /// <summary>
    /// The width of the tile Margin, in CSS pixels.
    /// </summary>
    public const int MarginWidth = 240;

    /// <summary>
    /// The height of the tile Margin, in CSS pixels.
    /// </summary>
    public const int MarginHeight = 96;

    /// <summary>
    /// The GUID of the shown tile Twin KPI of <see cref="CustomerViewId"/>.
    /// </summary>
    public const string TwinShownWidgetGuid = "7a1a0000-0000-4000-8000-000000000001";

    /// <summary>
    /// The GUID of the tile Twin KPI of <see cref="CustomerViewId"/> that is not shown.
    /// </summary>
    public const string TwinHiddenWidgetGuid = "7a1a0000-0000-4000-8000-000000000002";

    /// <summary>
    /// The GUID of the empty slot of <see cref="CustomerViewId"/>: no caption, no content.
    /// </summary>
    public const string EmptySlotWidgetGuid = "e3e3e3e3-0000-4000-8000-000000000001";

    /// <summary>
    /// The GUID of the header-like widget of <see cref="CustomerViewId"/>: text and no caption.
    /// </summary>
    public const string HeaderWidgetGuid = "4ead0000-0000-4000-8000-000000000001";

    /// <summary>
    /// The time the data answers of the dashboards take unless /__dashboard-delay sets another, in milliseconds.
    /// </summary>
    public const int DataDelayMs = 1500;

    /// <summary>
    /// The time GET &lt;root&gt;__late-total takes unless /__late-total-ms sets another, in milliseconds.
    /// </summary>
    public const int LateTotalMs = 800;

    /// <summary>
    /// The requests the button #burst of <see cref="CustomerViewId"/> sends at once, 1 s after the click.
    /// </summary>
    public const int Burst = 200;

    /// <summary>
    /// The requests the button #burst-edge of <see cref="CustomerViewId"/> sends at once, 1 s after the click, and aborts
    /// together 1 s later: the 4096 the acuui layer counts at a time.
    /// </summary>
    public const int EdgeBurst = 4096;

    /// <summary>
    /// The requests the button #burst-max of <see cref="CustomerViewId"/> sends at once, 1 s after the click, and aborts
    /// together 1 s later: one more than the 4096 the acuui layer counts at a time.
    /// </summary>
    public const int OverflowBurst = 4097;

    /// <summary>
    /// The path of the site map under the root of a site.
    /// </summary>
    public const string SiteMapPath = "frameset/sitemap";

    /// <summary>
    /// The path of the page of the dashboards under the root of a site.
    /// </summary>
    public const string PagePath = "Scripts/Screens/Dashboard.html";

    /// <summary>
    /// The size /__sitemap-big pads the site map to: one byte over 8 MiB.
    /// </summary>
    public const int BigSiteMapBytes = (8 * 1024 * 1024) + 1;

    /// <summary>
    /// Gets the 300-character title of <see cref="LongTitleId"/>: "Long " and then letters.
    /// </summary>
    public static string LongTitle { get; } = "Long " + new string('L', 295);
}
