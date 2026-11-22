namespace Uicheck.Fixture;

// The fault switches of the side screens at the time of one request (spec 0003, S2). None is the state of a fresh
// site: every screen serves the page it served before the switches existed.
// - SelectorShowsDescription (FV301000): the selector Ship Via shows the description only; the load answer the page
//   fetches on every load carries the code.
// - FieldMoved (TS301000): the field Ship Via is on the tab Totals instead of Shipping.
// - ActionSwapped (TB301000): the button of Save posts to the route of Hold.
// - AlternateOdd (FV301000): null when off; else the field External Ref holds its first value on an odd load (true)
//   and its second one on an even load (false).
// - TurnRightAfter (FV301000): null when off; else the field Customer Order shows a wrong value at load and the right
//   one that long after.
// - SaveSendsFields (TB301000): the toolbar posts the edited fields of the form with its command.
// - Landed (TB301000): the values of the form fields a cut save has applied, by field id.
// - FieldMovedStale (TS301000): Ship Via has moved to the tab Totals with a new value, and a stale copy with the old
//   value stays on Shipping under its old id.
internal sealed record ScreenFaults(
    bool SelectorShowsDescription,
    bool FieldMoved,
    bool ActionSwapped,
    bool? AlternateOdd,
    TimeSpan? TurnRightAfter,
    bool SaveSendsFields,
    IReadOnlyDictionary<string, string> Landed,
    bool FieldMovedStale = false)
{
    public static ScreenFaults None { get; } = new(
        SelectorShowsDescription: false,
        FieldMoved: false,
        ActionSwapped: false,
        AlternateOdd: null,
        TurnRightAfter: null,
        SaveSendsFields: false,
        Landed: new Dictionary<string, string>(StringComparer.Ordinal),
        FieldMovedStale: false);

    public bool TouchesFieldScreen => SelectorShowsDescription || AlternateOdd is not null || TurnRightAfter is not null;

    public bool TouchesToolbar => ActionSwapped || SaveSendsFields || Landed.Count > 0;
}
