namespace Uicheck.Core.Run;

/// <summary>
/// A screen the stale check of a run found stale.
/// </summary>
/// <param name="Category">The category of the screen; it passed <c>ParkName.IsCategory</c>.</param>
/// <param name="CacheLine">The answer line of the cache command of the host, as it is: its page text is quoted already.</param>
public sealed record StaleScreen(string Category, string CacheLine);
