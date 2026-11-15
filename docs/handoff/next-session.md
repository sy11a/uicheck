# Handoff: sy11a_uicheck (2026-11-15)

## Position
- master at the squash of #83 (`013eca1`, the replay tests split into `tests/Uicheck.Parked.Replay.Tests`), no open
  PRs, no worktrees, no running workers. v0.1.0 released (tag on `a13c4be`).
- Medium tier after the split (syt, gates at `bfed707`): Parked.Replay 79.40 s, Parked.Site 64.46 s,
  Parked.Baseline 51.94 s, Parked 11.86 s of 300 s.
- Open issues: only #45. Its last part (the slow test) is answered in its comment of 2026-11-15:
  `AnElementThatIsNotThere_...` is 30 s because it makes six lookups at `AddressResolver.ElementWait` = 5 s each.
  The operator decides: a production seam to shorten the wait in tests, or close #45.
- Known flake seen again: `HostLifecycleTests.Lock_AfterTheFirstHostLeaves_ANewOneStartsAsync` (TimeoutException in
  `Wire.AskAsync` under load); a solo Host.Tests run passed 289/289.
- Never run two jobs in one worktree at once: a Host.Tests rerun next to the gates' packages/syt steps lost
  `src/Uicheck/bin/Debug/.../uicheck.dll` mid-run (5 false failures).

## Next step
- Wait for the operator's word on #45, or the next issue they file.

## Open questions (Windows checklist `docs/cases/0001-uicheck/windows-run.md`)
- Item 35 needs `acceptance.ps1 -Part elevated` from an interactive elevated console (operator by hand).
- Item 50: second Ctrl+C could not be delivered (err=5); unverified.

Operational notes: see git history of this file (`git show bf0ded4:docs/handoff/next-session.md`).
