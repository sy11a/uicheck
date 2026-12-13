namespace Uicheck.Fixture;

// The shots lab: a page of fixed boxes for the pictures of the shot (an element in a panel, the panel, an element in a corner of
// the page, an empty box, a hidden one). Its page is served by ShotsLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the shots lab, with no margin and a body of 800x700 px: #panel is a 300x200 px box (border included) at
    /// (100, 100) that holds #inner (a 80x30 px button "Inner") at (110, 110) and #empty (a block of no width and no height);
    /// #corner is a 20x20 px box at the top left of the page; #outside is a 60x20 px box at (500, 400) that is not in the panel;
    /// #hidden is not displayed. No script runs on it, so two pictures of the same words are the same pixels.
    /// </summary>
    public const string ShotsPath = "/__shots";
}
