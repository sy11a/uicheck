namespace Uicheck.Core.Browser;

/// <summary>
/// One line of an aria snapshot of the page: the role of the element, the name it shows
/// and the place it has in the tree (decision 0002 B5).
/// </summary>
public sealed class SnapshotLine
{
    /// <summary>
    /// Starts a line of a snapshot.
    /// </summary>
    /// <param name="level">The depth of the line: the top of the tree is zero.</param>
    /// <param name="role">The role of the element.</param>
    /// <param name="name">The name of the element; null when it has none.</param>
    /// <param name="text">The line as the snapshot shows it.</param>
    /// <param name="value">The value the line shows after the role and the name; null when it has none.</param>
    /// <param name="attributes">The attributes of the line that may reach an answer; null when it has none.</param>
    public SnapshotLine(
        int level,
        string role,
        string? name,
        string text,
        string? value = null,
        string? attributes = null)
    {
        Level = level;
        Role = role;
        Name = name;
        Text = text;
        Value = value;
        Attributes = attributes;
    }

    /// <summary>
    /// The depth of the line: the top of the tree is zero, and every step of the
    /// indentation is one level.
    /// </summary>
    public int Level { get; }

    /// <summary>
    /// The role of the element.
    /// </summary>
    public string Role { get; }

    /// <summary>
    /// The name of the element; null when it has none.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// The line as the snapshot shows it.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// The value the line shows after the role and the name; null when it has none.
    /// </summary>
    public string? Value { get; }

    /// <summary>
    /// The attributes of the line that may reach an answer, with the brackets and the
    /// spaces of them; null when it has none.
    /// </summary>
    public string? Attributes { get; }
}
