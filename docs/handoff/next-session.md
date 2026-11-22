# Handoff (2026-11-22 night; S10 is measured to the end: the real stand is met, D10's map and D11 are in note I)

## Position
- sy11a_uicheck master is at 118fae4 plus this file. No code changed here in this session.
- S10 = sy11a/sy11a_investigations#101 (still open, only for the two operator decisions below). Merged there on
  2026-11-22: #114 (f670a43, the `check-run` arm on real-site tasks, with the review's two MAJORs fixed and
  `"effect": "read"` allowed on a check's tab click), #118 (03c61cf, `checks/r1.json` ... `r4.json`, one `net`
  route each, R1-R4's `check` and `expect`), #119 (88ffebb, results and note I). Suite on each head: exit 0
  (1723, 1732, 1732 tests; logs `~/.cache/uic-s10/logs/suite-fix.log`, `suite-checks.log`, `suite-stand.log`).
- The real stand (harness 03c61cf, uicheck 0.2.1-dirty-d0976a5, user `uiclab`): `Real stand (R1-R4, 3 reps each,
  verified-pass): R1 3/3, R2 3/3, R3 3/3, R4 3/3: met` (`results/summary.md`; run log
  `~/.cache/aut-agent-runs/logs/s10-real-stand.log`; raw runs
  `~/.cache/aut-agent-runs/s10-real-stand-results-03c61cf/raw/`). Every route agreed on the first attempt; R1
  restored 3 of 3.
- D10: the trial instance's `net` responses are mapped in note I (`agent-ui-testing/notes/
  i-feedback-loop-measurement.md`, "The trial instance's `net` responses"): load and save are one
  `POST /AcuDemo/ui/screen/SO301000`; a form field is `fieldStates.<View>[i].fieldState.value` (positional), a
  grid cell `controlsData.<View>.rows[r].cells.<Field>.value`.
- D11: the session limit was not reached with the instance's two users (3 sessions of one user and 5 sessions of
  two users all stayed signed in); the limit counts distinct users.
- Filed on 2026-11-22: here #222 (D11 needs a third user on the instance) and #223 (D10's examples do not fit the
  skill's 6,000-char budget: 5,937 used), both `triage:operator`; in sy11a_investigations #115, #116, #117
  (review minors, `triage:batch`, area agent-runs `grade.py` / `report.py`).
- VM: handed to the investigations session at 21:09 ("VM free"); it runs an 80-minute acutools run and shuts the
  VM off itself. This session has no unit running and no worktree left; `~/.cache/aut-agent-runs/uicheck-d0976a5`
  (a detached worktree of this repository, the harness's `--checkout`) is kept.
- Workers for an investigations worktree: `~/.cache/uic-s10/lw.sh <worktree> <name> <profile> <budget> <minutes>
  <scope|-> --model opus --effort high` as `systemd-run --user --collect --setenv=PATH=<with ~/.local/bin>`
  (without the PATH the unit exits 127 at once); a suite unit needs `-p LimitNOFILE=65536` (two
  `test_followups_45` tests open about 1500 nested dirs).

## Next step
1. sy11a_investigations has 6 `triage:batch` issues in the tool agent-runs (#102, #105, #110, #115, #116, #117):
   by the decision gate's 5-8 rule the pack becomes one task and one PR (`decision:do`); #105 is a measurement
   variant, not a fix, and can stay out. That repository's session triages it; say so to it or take it.
2. Here: no `needs-decision` issue is unclassified; the open `decision:do` task is #121 (the trial instance).
   The `triage:batch` issues (#188, #190, #206, #217, #220, #139) share no area of 5.

## Open (operator's)
- #223: where the D10 route examples go (raise the skill budget, an on-demand text, or replace a bullet).
- #222: a third least-privilege user on the trial instance, to observe the session-limit message (D11).
- sy11a/sy11a_investigations#112: whether `sleep N; uicheck ...` stays a failed run for the model arms.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the file
  (`git checkout results/issues.md`) before committing results.
- Workers in an investigations worktree cannot read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material
  into the worktree's `.lean-worker/inbox/`, and `.lean-worker/profiles.json` into a new worktree.
