namespace Uicheck.Fixture;

/// <summary>
/// A request the fixture was asked for: its path, the id of its connection, its place on that connection (1: the first
/// request the connection carried), when it came, and the click header a toolbar post of a cut save carries
/// ("&lt;page&gt;.&lt;click&gt;": the page load and the number of the click on it), null when it has none.
/// </summary>
public sealed record FixtureRequest(string Path, string Connection, int OnConnection, DateTimeOffset At, string? Click)
{
    /// <summary>
    /// The query of the request as it came, with its leading question mark ("?id=42"); empty when it has none.
    /// </summary>
    public string Query { get; init; } = string.Empty;
}
