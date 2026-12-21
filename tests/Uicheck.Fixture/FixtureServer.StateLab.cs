namespace Uicheck.Fixture;

// The labs of the state of a control, of the page that holds unsaved changes and of the items of a toolbar. Their
// pages are served by UiStateLabs.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the state lab: a disabled checkbox #cb-off, a checked checkbox #cb-on, a read-only text input #ro, a
    /// text input #rw, a disabled button #btn-off, a button #btn-on, a select #sel with two options and #soon, a disabled
    /// button the page enables StateEnableAfter after it loads. A click on #btn-on or #soon writes its id into #hit.
    /// </summary>
    public const string StatePath = "/__state";

    /// <summary>
    /// The time after the load of the state lab at which #soon is enabled: inside the settle window of a refusal.
    /// </summary>
    public static readonly TimeSpan StateEnableAfter = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// The page of the unload lab: the button #dirty makes the page hold unsaved changes (it asks before it is left).
    /// </summary>
    public const string UnloadPath = "/__unload";

    /// <summary>
    /// The page the unload lab is left for.
    /// </summary>
    public const string UnloadNextPath = "/__unload/next";

    /// <summary>
    /// The page of the toolbar lab: a toolbar of plain list items (Modify, Remove), a menu of plain list items (Export,
    /// Import) and a grid whose data rows hold the word Modify in a list item as well.
    /// </summary>
    public const string ToolbarFindPath = "/__find-toolbar";

    /// <summary>
    /// The page of a lab whose only match of the word Zebra is in the data rows of a grid.
    /// </summary>
    public const string GridFindPath = "/__find-grid";

    /// <summary>
    /// The page of a lab of items whose text is a text line right under them.
    /// </summary>
    public const string ValueFindPath = "/__find-value";

    /// <summary>
    /// The page of the hover lab: buttons with a tooltip in the title (#titled), in aria-describedby (#described), in
    /// both (#both), in neither (#bare, #dangling), one set by the mouse over it (#late), a disabled one (#off) and two
    /// list items .twin. The mouse over a button writes its id into #hit.
    /// </summary>
    public const string HoverPath = "/__hover";
}
