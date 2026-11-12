using System.Reflection;
using System.Text;

namespace Uicheck.Core.Skill;

/// <summary>
/// The text of the skill (decision 0002 B9): the part of the core, the sections of the
/// layers after it, and the version of the tool as the last line, so that the skill and
/// the tool match.
/// </summary>
public static class SkillFile
{
    // The name of the embedded part of the core.
    private const string CoreResource = "Uicheck.Core.SKILL.md";

    /// <summary>
    /// Gets the part of the core: the front matter and the rules of every site.
    /// </summary>
    public static string CoreText { get; } = Resource(typeof(SkillFile), CoreResource);

    /// <summary>
    /// Puts the skill together: the part of the core, then each section in the order given,
    /// then the line <c>uicheck &lt;version&gt;</c>. The lines end with a line feed alone.
    /// </summary>
    /// <param name="version">The version of the tool.</param>
    /// <param name="sections">The sections of the layers.</param>
    /// <returns>The text of the skill.</returns>
    public static string Compose(string version, IEnumerable<string> sections)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(sections);

        StringBuilder builder = new();
        builder.Append(Normalise(CoreText).TrimEnd()).Append("\n\n");
        foreach (string section in sections)
        {
            string text = Normalise(section ?? string.Empty).Trim();
            if (text.Length > 0)
            {
                builder.Append(text).Append("\n\n");
            }
        }

        builder.Append("uicheck ").Append(version).Append('\n');
        return builder.ToString();
    }

    /// <summary>
    /// Reads a text embedded in an assembly: the part of the core, or the section of a layer.
    /// </summary>
    /// <param name="anchor">A type of the assembly that embeds the text.</param>
    /// <param name="name">The logical name of the text.</param>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">The assembly does not embed the text.</exception>
    public static string Resource(Type anchor, string name)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(name);

        Assembly assembly = anchor.Assembly;
        using Stream stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("missing resource: " + name);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // The line ends of the skill are the line feed alone.
    private static string Normalise(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
