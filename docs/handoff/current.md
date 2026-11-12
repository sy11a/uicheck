# Handoff — sy11a_uicheck

## Position (2026-11-12)

- master has S1 (#16), S2 (#17), S3 (#18), S4 the warm host (#20), the state dir guard fix (#23) and S5 sites +
  login (#26, e99fa9f) and S6 core commands (#28, e2e194f: browser in the host, crash restart, open/get/set/act/
  mark/find/tree/net/errors/cache/shot, journal). Issues #2–#8 are closed. 312 tests pass.
- The operator authorised the session to merge code PRs after checking the evidence (autonomous run).
- Operator rulings (2026-11-11): the root refusal of the guard stays; the S4 review minors are filed as #25; the
  #23 guard minors were folded into S5.
- S5 deferred minors are listed in the #26 body (`UICHECK_STATE_DIR` shared by all sites, Windows DACL, macOS owner
  read, link-target ancestors, ownerless `Prepare` overload, `ParentIsSafe` on a missing path, fsync). Not filed:
  issues need the operator's word.
- S6 deferred minors are listed in the #28 body. Two of them S7 has to handle: the 7-step check takes 961 answer
  chars against the ~300 target, and a request in flight when `mark` runs still shows in `net` after the mark
  (the spec doesn't say which is right). `Uicheck.Host.Tests` `Queue_WithNoWait_ABusyRequestAnswersBusyCode4Async`
  failed once (it passed on rerun).
- Playwright 1.64.1 needs Chromium build 1248 (installed on this machine with the pinned driver:
  `src/Uicheck/bin/Debug/net10.0/.playwright/node/linux-x64/node .../package/cli.js install chromium`).
- Launcher: `dotnet run --project ~/Repository_v2/lean-worker-pinned/skills/lean-worker/launcher -c Release --
  --task <task.md> --profile <p> --name <n> --write-scope '<glob>'` (there is no `~/.claude/skills/lean-worker`).
- Worker launches: `systemd-run --user --collect --setenv=PATH="$PATH" --setenv=HOME="$HOME" ...` (without PATH the
  unit cannot find opencode/claude). Give MiniMax small tasks: a large brief ran out of output (`reason=length`,
  nothing changed); split briefs worked.
- `sy11a-test check --affected ...`: run it without `--no-build` in a detached unit.

## Next step

1. S7 (#9, acuui layer): `ISiteLayer`, `map`, View.Field / View[row].Field resolution with label fallback, wrappers
   cache, build marker, cache hints (B3, B5, B7). Spec and plan: `docs/cases/0001-uicheck/`. Then S8 (#10).
   Backlog: #15, #25.

## Open questions (operator)

- File the S5 deferred minors (#26 body) and the S6 deferred minors (#28 body) as backlog issues?
- Census results from work (`dotnet run .\census.cs -- --out census.md`) may revise B6 (the M1 command set).
