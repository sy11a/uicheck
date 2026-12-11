namespace Uicheck.Fixture;

// The menus lab: pages whose menus are made of buttons and links, nested in the page itself (a submenu is a block under
// its parent, never over a sibling). #hit shows "none" until a leaf is clicked, then the path of the leaf as the page
// keys it. Its pages are served by MenusLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// A menu whose submenus open on a click (a click only opens, it never closes): buttons File (Open, Recent (Report,
    /// Budget)), Edit (Undo) and Void (a submenu without an item), a hidden button Secret and the link Help.
    /// </summary>
    public const string MenuClickPath = "/__menu/click";

    /// <summary>
    /// The menu of MenuClickPath whose submenus open while the pointer is over their parent, and on nothing else.
    /// </summary>
    public const string MenuHoverPath = "/__menu/hover";

    /// <summary>
    /// A click menu with a name at two levels: Reports (Reports, Export, Export) and the link Help. The leaf Reports is
    /// keyed "Inner", the leaves Export "Export1" and "Export2" in the order of the page.
    /// </summary>
    public const string MenuDupClickPath = "/__menu/dup-click";

    /// <summary>
    /// The menu of MenuDupClickPath whose submenus open while the pointer is over their parent.
    /// </summary>
    public const string MenuDupHoverPath = "/__menu/dup-hover";

    /// <summary>
    /// A page with a menu of its own, Site (Home), and iframe#main of MenuInnerPath, whose menu is Screen (Save).
    /// </summary>
    public const string MenuFramedPath = "/__menu/framed";

    /// <summary>
    /// The document of iframe#main of MenuFramedPath: a click menu Screen (Save).
    /// </summary>
    public const string MenuInnerPath = "/__menu/inner";
}
