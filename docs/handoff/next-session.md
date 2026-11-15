# Handoff: sy11a_uicheck (2026-11-15)

## Position
- master `7216378` (#89 README rewrite), no open PRs, no worktrees, no running workers. Open: #90 (agent-run
  setup: `scripts/install.sh` code PR, then `SETUP.md` text PR, Linux first), #91 (runnable fixture host, tests side),
  sy11a_investigations#36 (measured agent runs: uicheck vs Playwright MCP vs playwright-cli, Sonnet, 3 reps; harness
  lives in `agent-ui-testing/` there). v0.1.0 released (tag on
  `a13c4be`).
- #45 closed on 2026-11-15 (done in #50, #67, #83; the 30 s `AnElementThatIsNotThere_...` = six lookups at
  `AddressResolver.ElementWait` 5 s; no seam at 26.5 % of the limit).
- Medium tier (syt, gates at `bfed707`): Parked.Replay 79.40 s, Parked.Site 64.46 s, Parked.Baseline 51.94 s,
  Parked 11.86 s of 300 s.
- Known flake: `HostLifecycleTests.Lock_AfterTheFirstHostLeaves_ANewOneStartsAsync` (TimeoutException in
  `Wire.AskAsync` under load); a solo Host.Tests run passed 289/289.
- Never run two jobs in one worktree at once (a parallel rerun lost `src/Uicheck/bin/Debug/.../uicheck.dll`).

## Next step
- #90 first (task 0 of the measurement is "set up from SETUP.md"), then #91, then investigations#36. If the replay
  tier nears ~200 s, reopen the element-wait seam idea (#45 comment of 2026-11-15).

## Open questions (Windows checklist `docs/cases/0001-uicheck/windows-run.md`)
- Item 35 needs `acceptance.ps1 -Part elevated` from an interactive elevated console (operator by hand).
- Item 50: second Ctrl+C could not be delivered (err=5); unverified.

Operational notes: see git history of this file (`git show bf0ded4:docs/handoff/next-session.md`).
