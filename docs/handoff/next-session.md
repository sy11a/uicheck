# Handoff (2026-11-22 ~02:45; the feedback loop's controller is merged, S10 measurement is next)

## Position
- Feedback loop (spec `docs/cases/0003-feedback-loop/spec.md`): S1 (rest), S3-S9 and 2.9 merged in #207
  (9ed75d7), #195 closed. Gates on the PR head 600a5fa all exit 0 (build, 5892 tests with 0 failed, arch,
  packages, `sy11a-test check --affected`); evidence in the PR comment, logs `~/.cache/uic-s1/logs/s39/`.
- Opus concurrency review of the whole branch: 4 MAJOR and 9 minor, all fixed with rows; two follow-up reviews,
  the last says `MAJOR open: 0`. Copies: `~/.cache/uic-s1/reviews/` (`rev2.md`, `rev3.md`, `rev4.md`).
- The stall and cut-save flows are in the large-tier project `tests/Uicheck.Cli.Fault.Tests` (it runs the built
  tool as a child process); `Uicheck.Cli.Tests` runs 175 s of its 300 s tier limit.
- Spec section 10 is closed (#205): D10 no table of second routes in v1, D11 a session limit stays under
  `login`; both are observed in S10.
- Worktrees and branches of the work are removed; no unit is running.
- Triage done at the end of the train: #206 `triage:batch` (area `Plan/CheckReport.cs`), #202
  `triage:operator`; #188, #190, #139 stay `triage:batch`.

## Next step
1. S10: sy11a/sy11a_investigations#101 (seeded faults F1-F13, arms `loop` / `prompt-loop` / `today`, thresholds
   of spec section 7; the trial instance's `net` responses and the session-limit message). First reinstall the
   harness's uicheck (`~/.cache/aut-agent-runs/tools/uicheck`, still 0.2.1+53d5676) from master. The VM is
   shared with the investigations session: ask before booting.
2. Not covered by a test, to keep in mind in S10: a FIFO at a lint path, `index not closed: failed`, the link
   and device rows on Windows.

## Open (operator's)
- #202: a `Uicheck.Core.Check` namespace in `architecture.yaml`, or the check code stays in `Plan/`.
- Memory: two workers plus another session's VM exhaust the host; `CLAUDE_CODE_DISABLE_BG_SHELL_PRESSURE_REAP=1`
  keeps the session's waiting loops alive.
- `.lean-worker/lw.sh`, `lwt.sh`, `lwx.sh` point at a pinned launcher that no longer exists. A new worktree
  needs `.lean-worker/profiles.json`, `project.md` and `system/` copied in before a worker can start there.
- The `review` profile has no file-writing tool: its review comes back in the run's `report.md` only.
