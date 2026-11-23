# Handoff (2026-11-23; the agent-runs pack is merged and its worktree is removed; nothing is in flight)

## Position
- sy11a_uicheck master is 545a754 (#228) plus the text PR that carries this file. No code changed here since
  #228; no PR is open.
- Checked in three sessions on 2026-11-23 (the last one committed this file): no new word on #121, #222, #223 or
  sy11a/sy11a_investigations#112 (last comments 2026-11-21 / 2026-11-22, `gh issue view`); no `needs-decision`
  issue without a class (`gh issue list --label needs-decision`); master level with origin, no open PR
  (`gh pr list`: `[]`).
- The agent-runs pack (sy11a_investigations #102, #110, #115, #116, #117) is merged: PR #122, head c7b3af7, master
  e427d23, merged 2026-11-22T22:09Z (`gh pr view 122 --json state,mergeCommit`: MERGED, e427d23). Suite on the
  head: 1860 tests, exit 0 (`~/.cache/uic-s10/logs/suite-pack2.log`).
- The 25 check-run records of F1, F2, F3, F9, F12 were rerun on uicheck d0976a5 and replace the old ones (log
  `~/.cache/aut-agent-runs/logs/s10-pack-rerun.log`, raw `~/.cache/aut-agent-runs/s10-pack-rerun-results-fac78f3/`;
  the old raw stays in `s10-results-878035c/`). Check-run records carry `fixture_commit`.
- sy11a_investigations #120 and #121 are `triage:batch` there; its agent-runs batch is #105, #120, #121 (no pack).
- Harness runs now: a real run of a uicheck arm stops unless `--checkout` is the installed build's commit: pass
  `--checkout ~/.cache/aut-agent-runs/uicheck-d0976a5` (the default checkout is uicheck master). A run id already in
  `runs.jsonl` is skipped without `--rerun`.
- VM: promto-twin is shut off since 2026-11-22 22:15 and `acu-tunnel.service` is stopped; start both when the stand
  is needed, nobody else uses the VM.
- The pack worktree and the branch `fix/agent-runs-pack` (local and on origin) are removed (2026-11-23; its 83
  ignored `results/raw/` folders each had an identical copy in the investigations checkout or under
  `~/.cache/aut-agent-runs`).
- Workers for an investigations worktree: `~/.cache/uic-s10/lw.sh <worktree> <name> <profile> <budget> <minutes>
  <scope|-> --model opus --effort high` as `systemd-run --user --collect --setenv=PATH=<with ~/.local/bin>`
  (without the PATH the unit exits 127 at once); a suite unit needs `-p LimitNOFILE=65536`. Workers there cannot
  read `~/Repository_v2/sy11a_uicheck` or `~/.cache`: copy material into the worktree's `.lean-worker/inbox/`, and
  `.lean-worker/profiles.json` into a new worktree. A single test file runs as
  `python3 -I -m unittest discover -s tests -t . -p <file>`.

## Next step
1. No task is in flight. The open `decision:do` task is #121 (the trial instance); it has no step that is not the
   operator's (see Open). Take the operator's next word, or a ruling on #222 / #223.
2. Triage is current (2026-11-23): every open `needs-decision` issue has a class. `triage:batch`: #188, #190, #206,
   #217, #220, #139 share no area of 5, and #121 is open, so no pack is due.

## Open (operator's)
- #223: where the D10 route examples go (the acuui skill is at 5,937 of its 6,000-char budget).
- #222: a third least-privilege user on the trial instance, to observe the session-limit message (D11).
- sy11a/sy11a_investigations#112: whether `sleep N; uicheck ...` stays a failed run for the model arms.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the file
  (`git checkout results/issues.md`) before committing results.
