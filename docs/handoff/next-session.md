# Next session: handoff (2026-11-14 ~13:30, operator rulings recorded; #11/#12 closed; no open branch)

## Position
- M2 (#11) and M3 (#12) are complete and closed: the operator accepted every "As built" item on 2026-11-14
  (decision 0002, "Rulings"). Backlog closed: #25 (#61), #33 (#59), #34 (#54),
  #39 (#64), #15 (#69: signer patterns are an exact id or `prefix.*`, never Microsoft's ids), #47 (#53, #58,
  #65, #70: the cache clear test seams, the stopped detach observed), #32 (#66: `UICHECK_STATE_DIR` is a ROOT `<root>/<site>`, links resolved on disk, a user-only DACL and
  owner check on Windows, fsync after the rename); partly: #45 (#50, #66, #67: one-label and host-only cookie domains, a pre-read size guard, a step-failure
  seam, the Testing rules in one form).
- Operator, 2026-11-13 evening: EVERYTHING on Opus - this session, every successor session (launch with `claude
  --model opus`), and every worker: code (`code-opus --effort high`), tests (`code --model opus --effort high`),
  plans and REVIEWS (`review --model opus --effort high`). Fable is no longer used. Standing until the operator
  says otherwise.
- No open branch.
- A worktree made by hand (not `lwx.sh`) needs the launcher's config: copy `.lean-worker/{profiles.json,project.md,
  code-*.md,system}` into it, or the launch fails with "profiles.json does not exist".
- Session tools (ignored dir, main checkout): `.lean-worker/lwx.sh <name> <profile> <budget> <timeout> <scope|->
  [launcher args]` starts a worker in a NEW worktree (`--worktree <branch> --worktree-base origin/master`);
  `.lean-worker/lwt.sh <worktree-dir> <name> ...` runs one in an EXISTING worktree; `.lean-worker/gatesw.sh
  <worktree-dir> <abs logdir>` runs the gates there. All through `systemd-run --user --collect --unit uic-<name> -p
  WorkingDirectory=$PWD -E PATH="$PATH" -E HOME="$HOME" /bin/sh ...`. A worker in a worktree reads ONLY that
  worktree: put the contract INTO the brief. Workers cannot delete files or run the release scripts: the session
  deletes the emptied files they list and runs `release.sh` itself. When a report only says "my report above
  stands", read the earlier text from the run's `stream.jsonl`. After a rebase, CHECK it finished (no conflict) before
  starting gates; when both sides added members at one spot, keep both and check the braces.
- Limits met: four worker slots machine-wide, shared with other repositories (an exclusive job of another repository
  can hold all build slots for a while); memory 2-6 GB free. The medium tier kills a test project after 300 s:
  `Uicheck.Parked.Tests` ~90-130 s, `Uicheck.Browser.Tests` ~100-110 s. Known flakes:
  `HostLifecycleTests.Queue_WithNoWait_*`; once `CacheClearTests.Clear_WithNoWait_*`.
- The heavy queue stalled 04:20-05:55 on 2026-11-14 (another repository's CI job plus an exclusive nightly): workers
  that ran builds in the background lost them to a 10-minute limit. Every brief now says: builds in the FOREGROUND
  with a long timeout; when a worker times out, its edits stay in the worktree and the session runs `gatesw.sh`.
- This file is rewritten by idle hooks in the working tree: never stage it in a code PR (stage explicit paths).
- This session saves no transcript (it inherited `CLAUDE_CODE_CHILD_SESSION`): see the memory note before launching
  a successor, and close the old session when the successor runs.

## Next step
1. The operator's Windows run: [windows-run](../cases/0001-uicheck/windows-run.md) (68 items). After it passes, tag
   `v0.1.0` and make the GitHub release (`scripts/release.sh`, run by the session).
2. Take whatever the operator files (`gh issue list --label backlog`). #45 keeps one item: split
   `Uicheck.Parked.Tests` when it nears ~200 s of the 300 s medium tier (134 s on 2026-11-14).

## Open questions (operator; none blocks the next step)
- #31 (the S7 PR) names six plan/spec mismatches, all still open; in each the code is the better choice, so the
  recommendation is to change the documents: (1) the label fallback is `GetByLabel` exact, not role+name (spec:63,
  B5); (2) `IHostLayer : ISiteLayer` in `Uicheck.Core.Host` carries the layer commands (B3, spec:18); (3) `act`
  answers the address as typed (`clicked save`; spec:72); (4) `open <ScreenID>` answers the target as typed (spec:69);
  (5) a profile's `build.page` overrides the layer's build marker (spec:82 or B7); (6) Acuui may also use Playwright,
  `Uicheck.Core.Host/Sites/Output`, JSON and IO (spec:18).
- Windows, found while writing the checklist: parkDir is not checked for owner or write access on Windows (Linux
  refuses another user's or a world-writable parkDir), and `run` runs what is in it: file an issue to close it?
  An elevated prompt is accepted (Linux refuses root), and a state folder made elevated is then refused from a
  normal prompt: refuse elevation as on Linux?
