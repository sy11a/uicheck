# Next session: handoff (2026-11-14 ~12:30, backlog done except operator rulings; no open branch)

## Position
- master is at `aa1ab54`. M2 (#11) and M3 (#12) are complete in code; both issues stay open only for the operator's
  rulings in decision 0002 ("As built in M2", "As built in M3"). Backlog closed: #25 (#61), #33 (#59), #34 (#54),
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
1. Nothing actionable is left on the backlog. Open: #11 and #12 (only the operator's rulings in decision 0002), #45
   (one item: split `Uicheck.Parked.Tests` when it nears ~200 s of the 300 s medium tier; 134 s on 2026-11-14).
   Take whatever the operator files next (`gh issue list --label backlog`).
2. A Windows run is the operator's: `run` (the job object, console signals), `install-browsers` (stderr swap), the
   named pipe, and #66's Windows code (the user-only DACL, the owner check, junctions, lower-cased site directories).

## Open questions (operator; none blocks the next step)
- M3 departures in decision 0002 "As built in M3" (one answer line, the private copy, only the template's packages,
  traces in the run directory, the stale check, the site target by origin): accept, change or reverse?
- Verify 33.x needs a paid licence or a declared exemption (two comments on #11): the session removed Verify and
  uses an in-box image comparison; this departs from B8/B10. Pay/declare, an older Verify, or amend the decision?
- NUnit 4.6.1 instead of 5.0.0; the parked test calls one helper per step instead of inline `Assert.That`: accept?
- A parked test finds its baselines through the compile-time source path (`[CallerFilePath]`), so it runs on the
  machine it was built on: accept, or a `UICHECK_PARK_DIR`-style override?
- #66 changed the meaning of `UICHECK_STATE_DIR` (now a root; an old-layout file stops with one line): accept?
- Tag `v0.1.0` and the GitHub release; the plan/spec mismatches from #31; the Windows run; the census may revise B6.
