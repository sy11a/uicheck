namespace Uicheck.Acuui;

/// <summary>
/// The rows of one capability of a candidates table: the concerns one kind of read takes, named
/// for the page they are read from (the readiness of a screen, the readiness of a dashboard, the
/// widgets of a dashboard, the content of a widget, the grids of a screen, the loader of a grid,
/// the empty message of a grid, the record counter of a grid, the tabs of a screen).
/// </summary>
/// <param name="Name">The name of the capability, as the files carry it.</param>
/// <param name="Rows">The rows of the capability, the base first and the rows the overlay added last.</param>
internal sealed record CandidateCapability(string Name, IReadOnlyList<CandidateRow> Rows);
