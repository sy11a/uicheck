namespace Uicheck.Acuui;

/// <summary>
/// One row of a merged candidates table, with the origin the row that stands after the merge
/// comes from.
/// </summary>
/// <param name="Row">The row as the merge carries it.</param>
/// <param name="Origin">Where the row comes from: the base the layer ships, or the overlay of the site.</param>
public sealed record CandidateOriginRow(CandidateRow Row, CandidateOrigin Origin);
