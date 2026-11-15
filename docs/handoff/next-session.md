# Handoff: sy11a_uicheck (2026-11-15)

## Position
- master `47b2aa5` (#86 handoff tidy), no open PRs, no open issues, no worktrees, no running workers
  (`gh issue list --state open`, `gh pr list --state open`, `git worktree list`: empty). v0.1.0 released (tag on
  `a13c4be`).
- #45 closed on 2026-11-15 (done in #50, #67, #83; the 30 s `AnElementThatIsNotThere_...` = six lookups at
  `AddressResolver.ElementWait` 5 s; no seam at 26.5 % of the limit).
- Medium tier (syt, gates at `bfed707`): Parked.Replay 79.40 s, Parked.Site 64.46 s, Parked.Baseline 51.94 s,
  Parked 11.86 s of 300 s.
- Known flake: `HostLifecycleTests.Lock_AfterTheFirstHostLeaves_ANewOneStartsAsync` (TimeoutException in
  `Wire.AskAsync` under load); a solo Host.Tests run passed 289/289.
- Never run two jobs in one worktree at once (a parallel rerun lost `src/Uicheck/bin/Debug/.../uicheck.dll`).

## Next step
- Wait for the next issue the operator files (`gh issue list --state open`). If the replay tier nears ~200 s,
  reopen the element-wait seam idea (#45 comment of 2026-11-15).

## Open questions (Windows checklist `docs/cases/0001-uicheck/windows-run.md`)
- Item 35 needs `acceptance.ps1 -Part elevated` from an interactive elevated console (operator by hand).
- Item 50: second Ctrl+C could not be delivered (err=5); unverified.

Operational notes: see git history of this file (`git show bf0ded4:docs/handoff/next-session.md`).
