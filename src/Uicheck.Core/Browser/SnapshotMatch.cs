namespace Uicheck.Core.Browser;

/// <summary>
/// One element the page shows: its role, its name, the place it has among the elements
/// with the same role and name, and the reference the agent may use (decision 0002 B5).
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
    /// The role of the element.
    /// </summary>
    public string Role { get; }

    /// <summary>
    /// The name of the element.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The place of the element among the ones with the same role and name.
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// The reference of the element: it is empty until the table of the session holds it.
    /// </summary>
    public string Reference { get; internal set; } = string.Empty;
}
