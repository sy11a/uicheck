namespace Uicheck.Fixture;

// The reads lab: a small page for the suffixes of an address (count, box, style), the wait of a read (a button that adds
// a button later), and a click whose handler keeps the page busy longer than the click may take. Its page is served by
// ReadsLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the reads lab: a table whose row #row is 30 px high with a cell #cell-inherit that inherits the 16 px of
    /// the page and a cell #cell-styled of 14 px; #hidden-el is not displayed; .m matches three elements, the last of them
    /// not displayed; a few elements carry an @ in a data attribute, a name or a test id (a@b); #appear adds
    /// button#late-btn ("Latecomer") ReadsAppearAfter after the click; #slow keeps the main thread busy for ReadsSlow in
    /// its click handler.
    /// </summary>
    public const string ReadsPath = "/__reads";

    /// <summary>
    /// The time after a click on #appear at which button#late-btn is added.
    /// </summary>
    public static readonly TimeSpan ReadsAppearAfter = TimeSpan.FromMilliseconds(800);

    /// <summary>
    /// The time the click handler of #slow keeps the main thread busy: longer than the click may take (10 s).
    /// </summary>
    public static readonly TimeSpan ReadsSlow = TimeSpan.FromSeconds(11);
}
