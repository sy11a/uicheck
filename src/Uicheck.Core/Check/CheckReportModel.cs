namespace Uicheck.Core.Check;

// The model of the report of a verdict: the verdict line and the sections of items, every
// item within its own cap, the whole without one. Both renderers of check report consume
// it, so the text and the md cannot disagree: the text cuts it to the cap of the block,
// the md takes it whole.
// Head: the verdict line as line 1 of check run has it, without the path (paths says it).
// Sections: the sections of the block in the order of the text form; the claim's text
// stands in its title.
// Pictures: the picture of every item of the evidence section, in the order of the items;
// null where the verdict names none, so an embed of the md pairs with its item.
internal sealed record CheckReportModel(
    string Head,
    IReadOnlyList<CheckReportModel.Section> Sections,
    IReadOnlyList<string?> Pictures)
{
    // One section of the report: its title as the text form shows it, and its items, each
    // one line of the block with its two spaces of indent.
    internal sealed record Section(string Title, IReadOnlyList<string> Items);
}
