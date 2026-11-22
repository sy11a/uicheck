# Handoff (2026-11-22 night; the agent-runs pack is built: sy11a_investigations PR #122 waits for its merge)

## Position
- sy11a_uicheck master is at 06403c9 (#225) plus this file. No code changed here in this session.
- The agent-runs pack (sy11a_investigations #102, #110, #115, #116, #117) is PR sy11a/sy11a_investigations#122, head
  c7b3af7, base 88ffebb; worktree `~/Repository_v2/.worktrees/sy11a_investigations/agent-runs-pack`, branch
  `fix/agent-runs-pack`. Sent to `sy11a-investigations-66` for the merge (relay 2026-11-22T22:07Z). Suite on the
  head: 1860 tests, exit 0 (`~/.cache/uic-s10/logs/suite-pack2.log`); vacuity logs
  `~/.cache/uic-s10/logs/vac-test_pack_*.py.log`; Opus review of #102's part: no MAJOR.
- #115's rule made 25 published check-run records (F1, F2, F3, F9, F12) ungradable (#104 had reworded their check
  files). By the investigations session's ruling they were rerun on uicheck d0976a5 (25/25 pass, log
  `~/.cache/aut-agent-runs/logs/s10-pack-rerun.log`, raw `~/.cache/aut-agent-runs/s10-pack-rerun-results-fac78f3/`)
  and replace the old records in that PR; check-run records now carry `fixture_commit`.
- Filed there: #120 (a check file edited after published runs cite it) and #121 (review minors), `needs-decision`.
- After #122: a real run of a uicheck arm stops unless `--checkout` is the installed build's commit: pass
  `--checkout ~/.cache/aut-agent-runs/uicheck-d0976a5` (the default checkout is uicheck master). A run id already in
  `runs.jsonl` is skipped without `--rerun`.
- VM: promto-twin is shut off since 22:15 and `acu-tunnel.service` is stopped (investigations session); start both
  when the stand is needed, nobody else uses the VM.
- Workers for an investigations worktree: `~/.cache/uic-s10/lw.sh <worktree> <name> <profile> <budget> <minutes>
  <scope|-> --model opus --effort high` as `systemd-run --user --collect --setenv=PATH=<with ~/.local/bin>`
  (without the PATH the unit exits 127 at once); a suite unit needs `-p LimitNOFILE=65536`. Workers there cannot
  read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material into the worktree's `.lean-worker/inbox/`, and
  `.lean-worker/profiles.json` into a new worktree. A single test file runs as
  `python3 -I -m unittest discover -s tests -t . -p <file>`.

## Next step
1. When #122 is merged: `git worktree remove` the pack worktree and delete `fix/agent-runs-pack`. A MAJOR from the
   merge check comes back here: fix it in that worktree (Opus writer, tests in a separate run).
2. Here: no `needs-decision` issue is unclassified; the open `decision:do` task is #121 (the trial instance).
   The `triage:batch` issues (#188, #190, #206, #217, #220, #139) share no area of 5.

## Open (operator's)
- #223: where the D10 route examples go (the acuui skill is at 5,937 of its 6,000-char budget).
- #222: a third least-privilege user on the trial instance, to observe the session-limit message (D11).
- sy11a/sy11a_investigations#112: whether `sleep N; uicheck ...` stays a failed run for the model arms.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the file
  (`git checkout results/issues.md`) before committing results.
