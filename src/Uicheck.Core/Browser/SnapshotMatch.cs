namespace Uicheck.Core.Browser;

/// <summary>
/// One element the page shows: its role, its name, the place it has among the elements
/// with the same role and name, and the reference the agent may use.
/// </summary>
public sealed class SnapshotMatch
{
    /// <summary>
    /// Starts a match of the page.
    /// </summary>
    /// <param name="role">The role of the element.</param>
    /// <param name="name">The name of the element.</param>
    /// <param name="index">The place of the element among the ones with the same role and name.</param>
    public SnapshotMatch(string role, string name, int index)
    {
        Role = role;
        Name = name;
        Index = index;
    }

    /// <summary>
    /// Starts a match of the page found by the text it shows rather than by its name: an
    /// item of a list, a menu or a toolbar whose text is no name of it. Its selector finds
    /// the element of the role by that text.
    /// </summary>
    /// <param name="role">The role of the element.</param>
    /// <param name="text">The text the element shows.</param>
    /// <param name="index">The place of the element among the ones of the role that hold the text.</param>
    /// <param name="byText">True: the element is found by its text, not by its name.</param>
    public SnapshotMatch(string role, string text, int index, bool byText)
        : this(role, text, index) => ByText = byText;

    /// <summary>
    /// The role of the element.
    /// </summary>
    public string Role { get; }

    /// <summary>
    /// The name of the element; the text it shows when it is found by its text.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// True when the element is found by the text it shows, not by its name: the place is
    /// among the elements of the role that hold the text.
    /// </summary>
    public bool ByText { get; }

    /// <summary>
    /// The place of the element among the ones with the same role and name.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// The reference of the element: it is empty until the table of the session holds it.
    /// </summary>
    public string Reference { get; internal set; } = string.Empty;
}
