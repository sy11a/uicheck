namespace Uicheck.Acuui;

/// <summary>
/// The origin of a row of a merged candidates table: the file the row that stands after the
/// merge comes from. A row of the overlay whose id names a row of the base takes its place, so
/// the row the merge carries for that id is a row of the overlay.
/// </summary>
public enum CandidateOrigin
{
    /// <summary>
    /// The row is the row of the base table that ships with the layer.
    /// </summary>
    Base,

    /// <summary>
    /// The row is a row of the overlay of the site: in the place of a row of the base, or beside
    /// them.
    /// </summary>
    Overlay,
}
