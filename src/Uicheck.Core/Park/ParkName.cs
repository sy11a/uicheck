namespace Uicheck.Core.Park;

/// <summary>
/// The names a parked test carries: the name of the class, of the method and of the file
/// comes from the command line alone, and the category is a short plain word.
/// </summary>
public static class ParkName
{
    /// <summary>
    /// The line of a name that is refused.
    /// </summary>
    public const string BadName = "bad name: use PascalCase letters and digits";

    // The longest name of a test and the longest category.
    private const int MaxLength = 64;

    // The names Windows keeps for its devices: a file of such a name is no file.
    private static readonly string[] _devices =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    // The names the template of a parked test already uses: a class of such a name does not
    // compile (a member named like its class, a circular base, a hidden type).
    private static readonly string[] _template = ["Site", "Task", "ParkedTest", "Parked", "NetExpect"];

    // The inherited helpers of a parked test without their suffix: the method of the test is
    // <name>Async, so a name ending in one of them may hide or collide with a helper.
    private static readonly string[] _helpers =
        ["Open", "Set", "Act", "ExpectGet", "ExpectNet", "ExpectFresh", "ExpectTree", "ExpectShot"];

    /// <summary>
    /// Tells whether the text is the name of a test: an upper-case ASCII letter, then up to
    /// 63 ASCII letters and digits, not the name of a device of Windows, not a name of the
    /// template and not ending in the name of a helper.
    /// </summary>
    /// <param name="name">The name to check.</param>
    /// <returns>True when the name may name a class, a method and a file.</returns>
    public static bool IsValid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength || !char.IsAsciiLetterUpper(name[0]))
        {
            return false;
        }

        foreach (char character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }

        return !_devices.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !_template.Contains(name, StringComparer.Ordinal)
            && !_helpers.Any(helper => name.EndsWith(helper, StringComparison.Ordinal));
    }

    /// <summary>
    /// Tells whether the text may be a category: 1 to 64 ASCII letters, digits, dots,
    /// underscores and dashes.
    /// </summary>
    /// <param name="category">The category to check.</param>
    /// <returns>True when the text may be a category.</returns>
    public static bool IsCategory(string? category)
    {
        if (string.IsNullOrEmpty(category) || category.Length > MaxLength)
        {
            return false;
        }

        foreach (char character in category)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The category of a parked test: the answer of the layer for the target of the first
    /// open step when it is a plain word, the name of the site otherwise.
    /// </summary>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="steps">The steps of the test.</param>
    /// <param name="site">The name of the site.</param>
    /// <returns>The category.</returns>
    public static string Category(IParkLayer? layer, IEnumerable<ParkStep> steps, string site)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(site);

        ParkStep? open = steps.FirstOrDefault(step =>
            string.Equals(step.Command, "open", StringComparison.Ordinal) && step.Args.Count > 0);
        string? answer = layer is null || open is null ? null : layer.Category(open.Args[0]);
        return IsCategory(answer) ? answer! : site;
    }
}
