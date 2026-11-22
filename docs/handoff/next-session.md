# Handoff (2026-11-22 night; S10's real stand is met; the agent-runs batch pack is promoted and is this session's to build)

## Position
- sy11a_uicheck master is at 0bc0156 (#224); this file is edited on top of it and NOT committed (written by the
  idle-handoff hook; put it on a `docs/` branch and a text PR first). No code changed here in this session.
- S10 = sy11a/sy11a_investigations#101 (still open, only for the two operator decisions below). Merged there on
  2026-11-22: #114 (f670a43, the `check-run` arm on real-site tasks), #118 (03c61cf, `checks/r1.json` ...
  `r4.json`, R1-R4's `check` and `expect`), #119 (88ffebb, results and note I). Suite on each head: exit 0 (1723,
  1732, 1732 tests; logs `~/.cache/uic-s10/logs/suite-fix.log`, `suite-checks.log`, `suite-stand.log`).
- The real stand (harness 03c61cf, uicheck 0.2.1-dirty-d0976a5, user `uiclab`): `R1 3/3, R2 3/3, R3 3/3, R4 3/3:
  met` (`results/summary.md`; run log `~/.cache/aut-agent-runs/logs/s10-real-stand.log`; raw runs
  `~/.cache/aut-agent-runs/s10-real-stand-results-03c61cf/raw/`).
- D10 (the trial instance's `net` map) and D11 (session limit not reached with two users) are in note I
  (`agent-ui-testing/notes/i-feedback-loop-measurement.md`).
- Filed on 2026-11-22: here #222 and #223 (`triage:operator`); in sy11a_investigations #115, #116, #117.
- The investigations session (`sy11a-investigations-66`, relay of 2026-11-22T20:20Z) promoted the agent-runs pack:
  #102, #110, #115, #116, #117 carry `decision:do` = one task, one PR (fixes in `run.py` / `grade.py` /
  `report.py`); #105 stays `triage:batch`, outside the pack. It gave the build to this session. Not started: no
  worktree, no branch, no worker.
- VM: handed to the investigations session at 21:09; it shuts the VM off itself. This session has no unit running
  and no worktree left; `~/.cache/aut-agent-runs/uicheck-d0976a5` (the harness's `--checkout`) is kept.
- Workers for an investigations worktree: `~/.cache/uic-s10/lw.sh <worktree> <name> <profile> <budget> <minutes>
  <scope|-> --model opus --effort high` as `systemd-run --user --collect --setenv=PATH=<with ~/.local/bin>`
  (without the PATH the unit exits 127 at once); a suite unit needs `-p LimitNOFILE=65536`. Workers there cannot
  read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material into the worktree's `.lean-worker/inbox/`, and
  `.lean-worker/profiles.json` into a new worktree. A single test file runs as
  `python3 -I -m unittest discover -s tests -t . -p <file>`.

## Next step
1. Build the agent-runs pack in sy11a_investigations (#102, #110, #115, #116, #117), one PR: read the five issues,
   `wt-add` a worktree from up-to-date master, Opus writer for the production code, a separate Claude-family run for
   the tests, full suite exit 0, vacuity (the new tests fail on the base commit). Opus review of #102's path/link
   check only (the investigations session classes that part as security). The PR goes to
   `sy11a-investigations-66` for the merge (msg-relay: `~/Repository_v2/sy11a_tools/msg-relay/bin/msg-relay`).
2. Here: no `needs-decision` issue is unclassified; the open `decision:do` task is #121 (the trial instance).
   The `triage:batch` issues (#188, #190, #206, #217, #220, #139) share no area of 5.

## Open (operator's)
- #223: where the D10 route examples go (the acuui skill is at 5,937 of its 6,000-char budget).
- #222: a third least-privilege user on the trial instance, to observe the session-limit message (D11).
- sy11a/sy11a_investigations#112: whether `sleep N; uicheck ...` stays a failed run for the model arms.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the file
  (`git checkout results/issues.md`) before committing results.
