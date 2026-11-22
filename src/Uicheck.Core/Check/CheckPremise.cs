namespace Uicheck.Core.Check;

// One premise of a check (section 2.2): its id, its text, its basis (code, data, observed or
// guess) and its source. The text and the source are never interpreted: they are echoed only
// into the verdict file.
internal sealed record CheckPremise(string Id, string Text, string Basis, string Src);
