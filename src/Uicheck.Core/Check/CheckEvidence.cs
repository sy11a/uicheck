using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// One evidence shot of a check (docs/cases/0003-feedback-loop, section 2.9): its id, the main step
// it follows (or "end"), its address as the check wrote it, and the shot step bound with the
// placeholders of the plan. A read: never a write for the guard, never a basis of the verdict.
internal sealed record CheckEvidence(string Id, string After, string Addr, PlanStep Step);
