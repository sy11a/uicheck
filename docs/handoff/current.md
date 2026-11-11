# Handoff — sy11a_uicheck

## Position (2026-11-11 ~23:30)

- master has S1 (#16), S2 (#17), S3 (#18), S4 the warm host (#20), the state dir guard fix (#23) and S5 sites +
  login (#26, e99fa9f). Issues #2–#7 are closed.
- The operator authorised the session to merge code PRs after checking the evidence (autonomous run).
- Operator rulings (2026-11-11): the root refusal of the guard stays; the S4 review minors are filed as #25; the
  #23 guard minors were folded into S5.
- S5 deferred minors are listed in the #26 body (`UICHECK_STATE_DIR` shared by all sites, Windows DACL, macOS owner
  read, link-target ancestors, ownerless `Prepare` overload, `ParentIsSafe` on a missing path, fsync). Not filed:
  issues need the operator's word.
- Playwright 1.64.1 needs Chromium build 1248 (installed on this machine with the pinned driver:
  `src/Uicheck/bin/Debug/net10.0/.playwright/node/linux-x64/node .../package/cli.js install chromium`).
- Worker launches: `systemd-run --user --collect --setenv=PATH="$PATH" --setenv=HOME="$HOME" ...` (without PATH the
  unit cannot find opencode/claude). Give MiniMax small tasks: a large brief ran out of output (`reason=length`,
  nothing changed); split briefs worked.
- `sy11a-test check --affected ...`: run it without `--no-build` in a detached unit.

## Next step

1. S6 (#8): the browser launch in the host and crash restart, the login probe before each browser command
   (`LoginProbe.CheckAsync`), and the core commands and journal. Then S7 (#9), S8 (#10). Backlog: #15, #25.

## Open questions (operator)

- File the S5 deferred minors (#26 body) as one backlog issue?
- Census results from work (`dotnet run .\census.cs -- --out census.md`) may revise B6 (the M1 command set).
