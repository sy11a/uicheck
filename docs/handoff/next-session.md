# Next session: handoff (2026-11-13, M2 in progress)

## Position
- master is at `e0e69eb`. M2 (#11) code is complete: #41, #42, #43 `park`, #44 `diff-shot`, #46 the
  `Uicheck.Testing` runtime, #48 `cache clear`, #50 the runtime's review minors (part of #45), #51 the package, the
  template and the M2 exit test (`Uicheck.Host.Tests.ParkExitTests`). Left of M2: the text PR (this branch,
  `docs/m2-as-built`: spec, decision 0002 "As built in M2", this handoff), the skill line for `cache clear` (it is
  in `src/`, so it goes with a code PR), then close #11.
- M3 (#12) has started. Plan: `.lean-worker/inbox/m3-plan/plan.md` (its section 8 recommendations are accepted; the
  operator may overrule). Merged: #49 `Uicheck.Core.Run` (targets, TRX reader, answer lines). DESIGN CHANGE after
  the review of the project guard: `run` does not build in the parkDir; it copies the checked files into a private
  folder under the state directory (`ParkProjectCopy`) and builds there.
- Operator, 2026-11-13: the main focus is Opus - use up the weekly Opus allowance. Code, test and plan workers run
  on Opus at high effort (`--model opus --effort high`; tests with profile `code`, plans with `plan-fable`, both with
  the override), several at once in worktrees; reviews stay on Fable (`review`). For this run, not a standing rule.
- Open branches, each in its own worktree `../sy11a_uicheck-<name>` (`git worktree list`); worker reports in
  `.lean-worker/inbox/<name>/launch.log` ("worker report"):
  - `fix/host-dead-page` (`-m2-fix47`, issue #47, CONCURRENCY): a dead page restarts only its own session; one
    restart for a dead browser; cache clear minors. First review 1 MAJOR (a dead driver kept forever), fixed;
    follow-up review "MAJOR fixed"; its minors fixed in a second commit. Round-2 tests run as `uic-m2-fix47-tests2`.
    Then: gates, PR ("Part of #47"), evidence with both reviews, merge. Known wrong answer to file on #47: a
    context TIMEOUT with a working probe answers `login state refused` (should be `timeout: <cmd>`).
  - `fix/acuui-origin-minors` (`-s7-fix34`, issue #34, SECURITY): the layer's site at host start, `SiteOrigin`,
    layer command names, a direct answer with more arguments is a usage refusal. First review 1 MAJOR, fixed;
    follow-up "MAJOR fixed". Round-2 tests run as `uic-s7-fix34-tests2` (they also move `ParkedDirectArgsTests`
    to `Uicheck.Parked.Tests`; delete the emptied files it lists). Then gates, PR, merge. It prints a non-ASCII host
    in punycode in `cache cleared origin=`; #47 keeps the answer as it is: whichever merges second is rebased and
    the test of the other adjusted (decide: punycode everywhere, as `SiteOrigin.Of` gives it).
  - `feature/m3-project-guard` (`-m3-guard`, M3 PR3, SECURITY): `ParkProjectGuard` + `ParkProjectCopy`. First
    review 2 MAJOR (`runtimeconfig.template.json`, a parent `nuget.config`), fixed in the second commit together
    with the private copy; NOT yet re-reviewed. `uic-m3-guard-fix2` reconciles the allow-list with the real template
    (adds `EnableDefaultItems=false` to the template). Then: the test worker (the guard matrix against the files
    `scripts/parked-template.sh` writes; the copy), a Fable follow-up review of the two MAJOR fixes and of the copy,
    `bash scripts/release.sh 0.0.0 --allow-dirty` by the session, gates, PR, merge.
- Session tools (ignored dir, main checkout): `.lean-worker/lwx.sh <name> <profile> <budget> <timeout> <scope|->
  [launcher args]` starts a worker in a NEW worktree (`--worktree <branch> --worktree-base origin/master`);
  `.lean-worker/lwt.sh <worktree-dir> <name> <profile> <budget> <timeout> <scope|-> [launcher args]` runs one in an
  EXISTING worktree; `.lean-worker/gatesw.sh <worktree-dir> <abs logdir>` runs the gates there (`gates.sh <logdir>`
  for the main checkout). All through `systemd-run --user --collect --unit uic-<name> -p WorkingDirectory=$PWD -E
  PATH="$PATH" -E HOME="$HOME" /bin/sh ...`. A worker in a worktree can read ONLY that worktree: put the contract
  (plan sections, the previous worker's report, review findings) INTO the brief. Workers cannot delete files or run
  the release scripts: the session deletes the emptied files they list and runs `release.sh` itself.
- Limits met in this run: four worker slots machine-wide, shared with other repositories; memory fell to about
  1.3 GB and the harness killed a background waiter (wait in the foreground, start nothing new below about 3 GB).
  The API answered 403 (Cloudflare) once for a few minutes: a failed worker was simply started again.
- The medium tier kills a test project after 300 s: `Uicheck.Parked.Tests` runs 195-240 s. Split it again before the
  next helper PR adds much (#45 has the note). Known flakes: `HostLifecycleTests.Queue_WithNoWait_*`; once
  `CacheClearTests.Clear_WithNoWait_ACommandBehindItAnswersBusyCode4Async` (#47).
- This file is rewritten by idle hooks in the working tree: never stage it in a code PR (stage explicit paths).
- This session saves no transcript (it inherited `CLAUDE_CODE_CHILD_SESSION`): see the memory note before launching
  a successor, and close the old session when the successor runs.

## Next step
1. Finish the three open branches above, in the order their workers report (each: commit in the worktree, tests,
   review where named, gates at the head after a rebase onto master, push, PR with the evidence, squash-merge,
   `git worktree remove`).
2. M3, from the plan, each part briefed with the plan INLINE: PR1 the trace switch of `ParkedTest` (security,
   review; it touches `Uicheck.Testing`, so after #34 merges); PR4 the process part in the CLI (`DotnetProcess`: a
   CLEANED environment - MSBuild reads variables as properties -, `--locked-mode`, the private copy as the working
   directory, a forced restore, the kill of the process tree, the run lock; security + concurrency, review); PR5
   the `run` command (the stale check through the host session `run-check`, the answer); the M3 exit test; PR6
   text. Baselines: with the private copy a helper's `[CallerFilePath]` points into the copy, so received files land
   in the run directory - the `run` answer must say where, and the plan's trace paragraph needs the same care.
3. Then the remaining backlog slices (#39 release scripts - partly overtaken by #51: re-read it first; #25, #32, #33).

## Open questions (operator; none blocks the next step)
- Verify 33.x needs a paid licence or a declared exemption (two comments on #11): the session removed Verify and
  uses an in-box image comparison; this departs from B8/B10. Pay/declare, an older Verify, or amend the decision?
- NUnit 4.6.1 instead of 5.0.0; the parked test calls one helper per step instead of inline `Assert.That`: accept?
- A parked test finds its baselines through the compile-time source path (`[CallerFilePath]`), so it runs on the
  machine it was built on: accept, or a `UICHECK_PARK_DIR`-style override?
- `UICHECK_STATE_DIR` is not per site: two sites on one host share cookies in one test run (#45): refuse or key it?
- Tag `v0.1.0` and the GitHub release; the plan/spec mismatches from #31; the Windows run; the census may revise B6.
