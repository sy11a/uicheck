# Handoff (2026-11-22 evening; S10's fixture part is measured on Sonnet and Haiku, the real stand waits for the VM)

## Position
- sy11a_uicheck master: feedback loop merged (#207), section 7's readings (#209), the fixture host's
  `GET /requests` (#210, 5c96f94). Harness uicheck and fixture build are at 5c96f94
  (`~/.cache/aut-agent-runs/tools/uicheck`, `~/.cache/aut-agent-runs/fixture-5c96f94/`).
- S10 = sy11a/sy11a_investigations#101, fixture part done there: no-model arm (#103), model arms (#104,
  5dad783; 1560 unit tests OK on its head), note I (#106, `agent-ui-testing/notes/i-feedback-loop-measurement.md`).
  No-model: every line met. Model (Sonnet): H5 met, H1 `prompt-loop` half not shown, H6 tokens missed as written;
  reported verdict right `loop` 13/13, `today` 9/13, `prompt-loop` 0/13 (one cause in all 13: `cache` as a single
  command after the plan run answers `page="" stale=yes`).
- The model arms were also run on Haiku (operator, 2026-11-22; reading #215): harness
  sy11a/sy11a_investigations#108, results and note I #109 (a48111e; 1580 unit tests OK on its head). Haiku: H1
  `prompt-loop` half not shown, H5 met (5 of 5 refused), H6 tokens missed (`loop` higher on F6 and F7); verdict
  right `loop` 13/13, `today` 8/13, `prompt-loop` 0/13 (the #211 cause again). Raw runs:
  `~/.cache/aut-agent-runs/s10-haiku-results-e442c70/`.
- The raw runs (135 dirs, git-ignored) are kept in `~/.cache/aut-agent-runs/s10-results-878035c/`; the S10
  worktrees and branches are removed. No unit of this session is running.
- #202 decided by the operator (its own namespace) and done: the check code is in `Uicheck.Core/Check/` (#213,
  83e71ef; gates on 153c394 all exit 0, 5901 tests with 0 failed, logs `~/.cache/uic-s1/logs/ns202/`).
- Filed and triaged, all `triage:batch`: #211 here (`Browser/CacheCommand.cs`); in sy11a_investigations #105
  (a `prompt-loop` variant, agent-runs `prompts/`) and #102 (`read_plan`, agent-runs `run.py`).

## Next step
1. #101's open part: the real stand (R1-R4, 3 reps, one `net` route each on the trial instance), the map of its
   `net` responses (D10) and the session-limit message (D11). Needs the VM: on 2026-11-22 the host had 5 GiB
   available (boot threshold 7 GiB), the VM was shut off and another session's unit `acu-vm-when-quiet.service`
   was waiting to boot one. Ask the investigations session before booting.
2. Before the runs: a `check-run` path for real-site tasks in the harness (it refuses them today, `run.py`
   plan-time problems), and check files for R1-R4; the `net` routes come from the D10 map, so the map is first.

## Open (operator's)
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the
  file (`git checkout results/issues.md`) before committing results. A Haiku or other `--model` set needs
  `run.py --checkout <a uicheck checkout at the fixture build's commit>`.
- Workers in an investigations worktree cannot read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material
  into `.lean-worker/inbox/`, and `.lean-worker/profiles.json` into a new worktree before a worker starts.
