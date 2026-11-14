# Next session: handoff (2026-11-14 ~21:45, v0.1.0 released; no open branch)

## Position
- M2 (#11) and M3 (#12) are complete and closed: the operator accepted every "As built" item on 2026-11-14
  (decision 0002, "Rulings"). Backlog closed: #25 (#61), #33 (#59), #34 (#54),
  #39 (#64), #74 (#75: Windows refuses elevation; parkDir, park project and cookie file checked through the
  DACL, the rule in `Sites.WindowsDacl`), #15 (#69: signer patterns are an exact id or `prefix.*`, never Microsoft's ids), #47 (#53, #58,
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
1. `v0.1.0` is released (tag on `a13c4be`, https://github.com/sy11a/sy11a_uicheck/releases/tag/v0.1.0) after the Windows
   run on the local VM: the suite 3861 / 0 failed (#77), the acceptance harness `tests/Uicheck.WindowsAcceptance/`
   (#80) 52 PASS / 0 FAIL / 1 SKIP, fixes #77 and #78. How to run on the VM: the memory note `windows-vm-runs`.
2. Open on Windows: checklist item 35 (another user cannot reach the host pipe; needs an interactive elevated console)
   and the second Ctrl+C of item 50.
3. Backlog: #45 keeps one item (split `Uicheck.Parked.Tests` near ~200 s of 300 s). Then whatever the operator files.

## Open questions (operator; none blocks the next step)
- None open: #31 ruled (docs follow the code, #73); the Windows parkDir and elevation gaps fixed (#74, #75).
