# Handoff: sy11a_uicheck (2026-11-14)

## Position
- master `2138fc1`, clean; no open PRs, no open branches, no running workers.
- v0.1.0 released (tag on `a13c4be`): https://github.com/sy11a/sy11a_uicheck/releases/tag/v0.1.0
  (assets: win-x64 zip, `Uicheck.Testing.0.1.0.nupkg`, sha256 file; `scripts/release.sh 0.1.0` + verify-release OK).
- Windows run on VM `promto-twin` (see memory `windows-vm-runs.md`): suite 3861 total, 0 failed;
  acceptance harness `tests/Uicheck.WindowsAcceptance/` 52 PASS / 0 FAIL / 1 SKIP
  (results `.lean-worker/gates/windows-acceptance-results.tsv`). VM left clean (no tasks, no uicheck processes).
- Open issues: only #45 (last item: split `Uicheck.Parked.Tests` when it nears ~200 s of the 300 s limit; was 134 s).

## Operational notes
- Operator, 2026-11-13 evening: EVERYTHING on Opus - this session, every successor session (launch with `claude
  --model opus`), and every worker: code (`code-opus --effort high`), tests (`code --model opus --effort high`),
  plans and REVIEWS (`review --model opus --effort high`). Fable is no longer used. Standing until the operator
  says otherwise.
- Session tools (ignored dir, main checkout): `.lean-worker/lwx.sh <name> <profile> <budget> <timeout> <scope|->
  [launcher args]` starts a worker in a NEW worktree (`--worktree <branch> --worktree-base origin/master`);
  `.lean-worker/lwt.sh <worktree-dir> <name> ...` runs one in an EXISTING worktree; `.lean-worker/gatesw.sh
  <worktree-dir> <abs logdir>` runs the gates there. All through `systemd-run --user --collect --unit uic-<name> -p
  WorkingDirectory=$PWD -E PATH="$PATH" -E HOME="$HOME" /bin/sh ...`.
- A worktree made by hand (not `lwx.sh`) needs the launcher's config: copy `.lean-worker/{profiles.json,project.md,
  code-*.md,system}` into it, or the launch fails with "profiles.json does not exist".
- A worker in a worktree reads ONLY that worktree: put the contract INTO the brief. Workers cannot delete files or
  run the release scripts: the session deletes the emptied files they list and runs `release.sh` itself. When a
  report only says "my report above stands", read the earlier text from the run's `stream.jsonl`.
- After a rebase, CHECK it finished (no conflict) before starting gates; when both sides added members at one spot,
  keep both and check the braces.
- Limits: four worker slots machine-wide, shared with other repositories (an exclusive job of another repository
  can hold all build slots for a while); memory 2-6 GB free. The medium tier kills a test project after 300 s:
  `Uicheck.Parked.Tests` ~90-134 s, `Uicheck.Browser.Tests` ~100-110 s. Known flakes:
  `HostLifecycleTests.Queue_WithNoWait_*`; once `CacheClearTests.Clear_WithNoWait_*`.
- The heavy queue can stall for over an hour (another repository's CI job plus an exclusive nightly; seen
  2026-11-14 04:20-05:55): every brief says builds run in the FOREGROUND with a long timeout; when a worker times
  out, its edits stay in the worktree and the session runs `gatesw.sh`.
- This file is rewritten by idle hooks in the working tree: never stage it in a code PR (stage explicit paths).
- A session that inherited `CLAUDE_CODE_CHILD_SESSION` saves no transcript: see the memory note before launching a
  successor, and close the old session when the successor runs.

## Next step
- Nothing queued. Take the next issue the operator files; watch #45's timing on later gate runs.

## Open questions (Windows checklist `docs/cases/0001-uicheck/windows-run.md`)
- Item 35 (another Windows user cannot reach the host pipe): unchecked; the Task Scheduler does not run a task
  for a second account from non-interactive ssh (Last Result 267011). Needs `acceptance.ps1 -Part elevated` from an
  interactive elevated console (operator by hand, or a way to get an interactive session on the VM).
- Item 50: the second Ctrl+C could not be delivered (attach failed, err=5); "second Ctrl+C does not cut cleanup
  short" unverified.
