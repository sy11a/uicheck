# Handoff (2026-11-21 ~23:20; feedback loop S3-S9 on one branch, code run C and test run B in flight)

## Position
- Operator's word (2026-11-21): implement the whole feedback loop of `docs/cases/0003-feedback-loop/spec.md`
  autonomously and fast: code and tests for every slice first, then one gate run and one review over the whole.
  Spec section 10 is settled by the session on his word as D10 (no route table in v1) and D11 (a session limit
  stays under `login`; observed in S10); D4 is corrected in the spec text.
- Branch `feature/check-run-one-attempt`, worktree `~/Repository_v2/.worktrees/sy11a_uicheck/s3-check`, not
  pushed, head 04ef288: code runs A and B (1f25e65: corrected cleanup rule, second routes S7, fact index S6),
  test run A (b11520b, merged from `test/check-a`), master merged in.
- In flight (detached units; `systemctl --user is-active uic-cC uic-tB`; logs `~/.cache/uic-s1/logs/cC.log`,
  `tB.log`, the report is at each log's end):
  - `uic-cC`: code run C in `s3-check` (evidence shots, `check report` with `--lint`, skill text). Uncommitted
    until the session commits it.
  - `uic-tB`: test run B in worktree `check-tests-b`, branch `test/check-b` at 04ef288 (second routes, fact
    index, flags, concurrency rows).
- Findings of test run A for the writer (`~/.cache/uic-s1/logs/tA.log`), not yet fixed:
  1. `open` cannot name a status in `expect` (`check refused: ... unknown key status`), so D5's exception cannot
     be written.
  2. A stalled `open` answers `timeout`, not `site-timeout`; with all attempts stalled the verdict says
     `reason=timeout`, not `site-down` (`BrowserCommand.Failure`).
  3. `PlanRunnerTests.Run_JudgementThatThrowsOnExitThree`: its act was sent, so the cleanup must run (run B left
     it red; check after B's rule whether the row or the code is wrong).
  4. The cut save reaches the fixture twice within one attempt (`CutSave_OneSaveRequestReachesTheFixture`,
     expected 1, got 2): find who resends before calling it the browser's.
  5. Review finding 6 (a close that outlives its 3 s wait is logged nowhere): a note in the host log.
- A new test worktree needs `.lean-worker/profiles.json`, `project.md` and `system/` copied from `s3-check`
  (they are ignored files); without them the launcher refuses `--profile`.

## Next step
1. When `uic-cC` ends: read its report, commit `src/**` in `s3-check`. When `uic-tB` ends: read its report,
   commit `tests/**` in `check-tests-b`, merge `test/check-b` into the feature branch.
2. Test run C in a third test worktree at C's commit (evidence shots, report golden blocks, lint, skill text;
   spec S8, S9), alongside one fix run of the writer with the findings above plus test run B's.
3. Then once: gates from a detached unit (build, full test, arch, packages, `sy11a-test check --affected`), the
   vacuity note, one Opus concurrency review of the whole branch (host `end`, locks, fact index, files), PR with
   evidence comment, merge, remove the three worktrees and their branches.
4. S10 (measurement in sy11a_investigations, VM and Haiku arms; maps the trial instance's `net` responses and
   observes the session-limit message, D10 and D11) comes after the merge.

## Open (operator's)
- #202: a `Uicheck.Core.Check` namespace in `architecture.yaml`, or the check code stays in `Plan/`.
- Memory: two workers plus another session's VM exhaust the host; `CLAUDE_CODE_DISABLE_BG_SHELL_PRESSURE_REAP=1`
  keeps the session's waiting loops alive.
- `.lean-worker/lw.sh`, `lwt.sh`, `lwx.sh` point at a pinned launcher that no longer exists.
- The harness's uicheck is still 0.2.1+53d5676 (not reinstalled since #199).
