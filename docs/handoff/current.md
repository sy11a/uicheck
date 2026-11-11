# Handoff — sy11a_uicheck

## Position (2026-11-11 ~19:30)

- master has S1 (#16), S2 (#17), S3 (#18) and S4 the warm host (#20, 7c65a0b). Issues #2–#6 are closed.
- The operator authorised the session to merge code PRs after checking the evidence (autonomous run).
- S4 scope cut recorded in `docs/cases/0001-uicheck/plan.md`: the Playwright browser launch and the crash restart
  are S6.
- S4 review minors deferred, listed in the #20 body (m2-m5, m9-m11, NITs). Not filed yet: issues need the
  operator's word.
- Worker launches: `systemd-run --user --collect --setenv=PATH="$PATH" ...` (without PATH the unit cannot find
  opencode/claude). MiniMax workers hit the 60 min limit twice in S4 after their work was done: tell them to report
  as soon as the gates are green.
- `sy11a-test check --affected ... --no-build` refuses after an incremental build ("older than its inputs"); run it
  without `--no-build` in a detached unit.

## Next step

1. S5 (#7, sites + login, security: Opus review). Include in S5: `StateDirectoryGuard` also checks the owner
   (st_uid == euid) and refuses a symlinked state dir (lstat / no-follow), not only the mode bits (automated
   security review of #20 and Opus review m8; not exploitable with the default path, defence in depth for
   `UICHECK_STATE_DIR` in shared dirs). Then S6 (#8, now including the browser launch and crash restart),
   S7 (#9), S8 (#10). Backlog: #15.

## Open questions (operator)

- File the deferred S4 review minors as one backlog issue?
- Census results from work (`dotnet run .\census.cs -- --out census.md`) may revise B6 (the M1 command set).
