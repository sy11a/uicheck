namespace Uicheck.Fixture;

/// <summary>
/// A request the fixture was asked for: its path, the id of its connection, its place on that connection (1: the first
/// request the connection carried), when it came, and the click header a toolbar post of a cut save carries
/// ("&lt;page&gt;.&lt;click&gt;": the page load and the number of the click on it), null when it has none. Then its
/// method, its query as it came (with its '?', empty for none), and whether it was the load of a page by the browser
/// (a document navigation: Sec-Fetch-Mode navigate and Sec-Fetch-Dest document). A GET the browser context makes
/// itself, outside any page, is no navigation. Last, the Accept-Encoding header it carried, null when it carried none.
/// </summary>
public sealed record FixtureRequest(
    string Path,
    string Connection,
    int OnConnection,
    DateTimeOffset At,
    string? Click,
    string Method = "GET",
    string Query = "",
    bool Navigation = false,
    string? AcceptEncoding = null);
