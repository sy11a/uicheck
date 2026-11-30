using System.Collections;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The environment Chromium is launched with, the same in the host and in a parked test: the
/// environment of the process without the variables that tell the desktop the process runs
/// in. Chromium on Linux picks its toolkit and the rendering of text from the desktop
/// (<c>XDG_CURRENT_DESKTOP=KDE</c> renders text otherwise than no desktop), and a run starts
/// its tests with a cleaned environment: so a baseline the host took and the check of a run
/// render alike only when neither launch sees the desktop. The core does not ask the process
/// about itself: the layer that owns the process gives its variables.
/// </summary>
public static class BrowserDesktop
{
    // The variables of the desktop, of its toolkits and of their scale and fonts, that
    // Chromium, GTK, Qt or fontconfig read; the cleaned environment of a run has none of them.
    // FONTCONFIG_FILE and FONTCONFIG_PATH stay on purpose: where fontconfig finds its
    // configuration only through them (NixOS, Flatpak, some CI images), a launch without them
    // finds no font and renders every text as boxes, in the host and in the test alike. They
    // name where the fonts are, not how the desktop renders them.
    private static readonly HashSet<string> _desktopNames =
    [
        with(StringComparer.Ordinal),
        "XDG_CURRENT_DESKTOP",
        "XDG_SESSION_DESKTOP",
        "XDG_SESSION_TYPE",
        "DESKTOP_SESSION",
        "KDE_FULL_SESSION",
        "KDE_SESSION_VERSION",
        "GNOME_DESKTOP_SESSION_ID",
        "CHROME_DESKTOP",
        "GTK_THEME",
        "GTK_RC_FILES",
        "GTK2_RC_FILES",
        "GTK_MODULES",
        "GDK_SCALE",
        "GDK_DPI_SCALE",
        "QT_QPA_PLATFORMTHEME",
        "QT_SCALE_FACTOR",
        "QT_SCREEN_SCALE_FACTORS",
        "QT_AUTO_SCREEN_SCALE_FACTOR",
        "QT_FONT_DPI",
        "FONTCONFIG_SYSROOT",
    ];

    /// <summary>
    /// The names of the variables of the desktop that a launch of Chromium never sees.
    /// </summary>
    public static IReadOnlyCollection<string> DesktopNames => _desktopNames;

    /// <summary>
    /// Sets the environment of the launch: the variables of the process without those of the
    /// desktop. Playwright gives the browser exactly this environment.
    /// </summary>
    /// <param name="options">The options of the launch.</param>
    /// <param name="variables">The variables of the process, as the runtime lists them.</param>
    [CLSCompliant(false)]
    public static void Apply(BrowserTypeLaunchOptions options, IDictionary variables)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(variables);
        options.Env = Environment(variables);
    }

    /// <summary>
    /// The variables of the process without those of the desktop, in a fixed order.
    /// </summary>
    /// <param name="variables">The variables of the process, as the runtime lists them.</param>
    /// <returns>The environment of the launch.</returns>
    public static IReadOnlyList<KeyValuePair<string, string>> Environment(IDictionary variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        List<KeyValuePair<string, string>> kept = [];
        foreach (DictionaryEntry entry in variables)
        {
            if (entry.Key is string name && entry.Value is string value && !_desktopNames.Contains(name))
            {
                kept.Add(new KeyValuePair<string, string>(name, value));
            }
        }

        kept.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        return kept;
    }
}
