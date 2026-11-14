# Next session: handoff (2026-11-13, M2 in progress)

## Position
- master is at `5ec463f`. M2 (#11) and M3 (#12) are complete in code; both issues stay open only for the operator's
  rulings in decision 0002 ("As built in M2", "As built in M3"). M3: #49 `Uicheck.Core.Run`, #55 the project guard
  and the private copy, #57 the trace switch, #60 the process part, #62 the `run` command with the M3 exit test
  (`Uicheck.Host.Tests.RunExitTests`, the real executable). Backlog closed this run: #25 (#61), #33 (#59), #34 (#54);
  partly: #45 (#50), #47 (#53, #58).
- Operator, 2026-11-13 evening: EVERYTHING on Opus - this session, every successor session (launch with `claude
  --model opus`), and every worker: code (`code-opus --effort high`), tests (`code --model opus --effort high`),
  plans and REVIEWS (`review --model opus --effort high`). Fable is no longer used. Standing until the operator
  says otherwise.
- Open branch: `fix/delivery-minors` (worktree `../sy11a_uicheck-s8-fix39`, issue #39, SECURITY): the zip allow-list,
  the copy hashed before it is read, release only from a pushed master, skill install by one open, install-browsers
  with an allow-list environment (the real install was run: it works). Reviews: first 1 MAJOR, follow-ups until
  "MAJOR fixed". Gates and the release run started as `uic-s8-fix39-gates` (logs `.lean-worker/gates/s8-fix39/`,
  `release.txt`). Then: PR ("Closes #39" if every item is done or noted), evidence with the three reviews, merge.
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
- This file is rewritten by idle hooks in the working tree: never stage it in a code PR (stage explicit paths).
- This session saves no transcript (it inherited `CLAUDE_CODE_CHILD_SESSION`): see the memory note before launching
  a successor, and close the old session when the successor runs.

## Next step
1. Finish `fix/delivery-minors` (above).
2. Backlog, in this order: #45 leftovers (cookie domain = bare public suffix; architecture.yaml form; a seam for a
   non-Playwright exception), #47 leftovers (aborted navigation leaves the page off its URL; `IsConnected` on a
   driver death), #32 (sites/login: `UICHECK_STATE_DIR` per site - `RunEnvironment` sets it for the child; Windows
   DACL; macOS owner read), then whatever the operator files.
3. A Windows run is the operator's: `run` (the job object, console signals), `install-browsers` (stderr swap),
   the named pipe.

## Open questions (operator; none blocks the next step)
- M3 departures in decision 0002 "As built in M3" (one answer line, the private copy, only the template's packages,
  traces in the run directory, the stale check, the site target by origin): accept, change or reverse?
- Verify 33.x needs a paid licence or a declared exemption (two comments on #11): the session removed Verify and
  uses an in-box image comparison; this departs from B8/B10. Pay/declare, an older Verify, or amend the decision?
- NUnit 4.6.1 instead of 5.0.0; the parked test calls one helper per step instead of inline `Assert.That`: accept?
- A parked test finds its baselines through the compile-time source path (`[CallerFilePath]`), so it runs on the
  machine it was built on: accept, or a `UICHECK_PARK_DIR`-style override?
- `UICHECK_STATE_DIR` is not per site: two sites on one host share cookies in one test run (#45): refuse or key it?
- Tag `v0.1.0` and the GitHub release; the plan/spec mismatches from #31; the Windows run; the census may revise B6.
