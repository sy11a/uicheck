# Handoff (2026-11-22 evening; S10's fixture part is measured on Sonnet and Haiku and prompt-loop rerun on the #211 fix; the real stand waits for the VM)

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
- #211 fixed on the operator's word (#219, d0976a5: `cache` on a page with no build answers `stale=unknown`;
  gates on f7a3261 all exit 0, 5918 tests with 0 failed, logs `~/.cache/uic-s1/logs/fix211/`), and `prompt-loop`
  rerun on it as the set `fix211` (reading #218; harness `--set` sy11a/sy11a_investigations#111; results and
  note I #113, 91ef408): verdict right Sonnet 10/13, Haiku 8/13 (F7 and F10 right in every run; F6 2/5 and 0/5,
  cause #220: `plan run`'s answer does not show the cleanup result). The first sets stand. Raw runs:
  `~/.cache/aut-agent-runs/s10-fix211-results-6d24a12/`.
- The harness's uicheck is now 0.2.1-dirty-d0976a5 (`tools/uicheck/current`), fixture build
  `~/.cache/aut-agent-runs/fixture-d0976a5/`; the 5c96f94 builds are still there.
- The raw runs (135 dirs, git-ignored) are kept in `~/.cache/aut-agent-runs/s10-results-878035c/`; the S10
  worktrees and branches are removed. No unit of this session is running.
- #202 decided by the operator (its own namespace) and done: the check code is in `Uicheck.Core/Check/` (#213,
  83e71ef; gates on 153c394 all exit 0, 5901 tests with 0 failed, logs `~/.cache/uic-s1/logs/ns202/`).
- Filed on 2026-11-22 evening: here #217 and #220 (`triage:batch`); in sy11a_investigations #110
  (`triage:batch`) and #112 (`triage:operator`: what counts as a pass for the model arms).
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
- sy11a/sy11a_investigations#112: whether `sleep N; uicheck ...` stays a failed run for the model arms.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the
  file (`git checkout results/issues.md`) before committing results. A Haiku or other `--model` set needs
  `run.py --checkout <a uicheck checkout at the fixture build's commit>`.
- Workers in an investigations worktree cannot read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material
  into `.lean-worker/inbox/`, and `.lean-worker/profiles.json` into a new worktree before a worker starts.
