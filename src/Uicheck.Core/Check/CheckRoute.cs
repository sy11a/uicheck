using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// One verify route of a check (section 2.2): the main step it is the second route for, its kind
// (net, field or reopen) and its steps, reads only. S3 reads and checks a route; it never runs one.
internal sealed record CheckRoute(string For, string Kind, IReadOnlyList<PlanStep> Steps);
