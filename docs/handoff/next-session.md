# Handoff: sy11a_uicheck (2026-11-16, matrix running)

## Position
- master `a9145e8`. Open uicheck backlog from the agent runs: #99 (bug: `no profile for site` exits 2, the skill
  says 3), #100 (idea: pick the site from the URL when `--site` is missing), #103 (bug: `install.sh --park-dir`
  writes no `packages.lock.json`, so `uicheck run` refuses the park dir; the first restore is named only in the
  template's `Parked.csproj` comment).
- sy11a_investigations#36 (measured agent runs), master `3452d84`. Merged today: #47 (T7 uicheck park template +
  offline NuGet from a primed read-only folder; reruns on driver-owned inputs only: work reset, live/ allow-list,
  own HOME/TMPDIR per rerun, fresh login per rerun; typed-form T7 note; 4 Opus security rounds, the last without a
  MAJOR), #48 (README: the template keeps `packages.lock.json` from one restore). Gates on #47's head `4fcf84c`:
  unittest 668 OK (3 runs), `--dry-run` 0, `--sandbox-check` 0 (41/41,
  `~/.cache/aut-agent-runs/logs/sandbox-check-t7park.log`). Deferred minors: sy11a_investigations#45.
- Tools (`~/.cache/aut-agent-runs/tools/`): uicheck `0.1.0-dirty-a9145e8` (same src as c56e139), `park-template`
  (install.sh `--park-dir`, plus `packages.lock.json` from one offline restore), `nuget-packages` (primed, `a-w`).
- Smoke results (outside the repo): `~/.cache/aut-agent-runs/smoke-3/` (9 runs: 7 pass; T7-uicheck failed on
  the harness, fixed by #47), `smoke-3b/` (T7 x 3 on #47: pw-mcp pass; pw-cli fail; uicheck fail on #103),
  `smoke-3c/` (T7-uicheck with the lock: pass). T7-pw-cli failed the same way twice on the tool's merits: the
  agent's check runs `playwright-cli run-code` against the browser session of its own session
  (`The browser 'default' is not open`).
- The matrix (`run.py --reps 3`, 63 runs, T1-T7 x 3 arms x 3 reps) runs detached as unit `aut-matrix`, log
  `~/.cache/aut-agent-runs/logs/matrix.log`, rows in `agent-ui-testing/agent-runs/results/runs.jsonl`. The run
  stops cleanly when the login has under 15 min left; a restart of the same command skips the done ids.
- Operator rules (memory `subscription-only-agent-runs`): no real money, no API key, no setup token; the runs
  reuse the existing login; everything is compared in token spending.

## Next step
1. When `aut-matrix` has ended: if it stopped on the login, restart it the same way (`cd
   ~/Repository_v2/sy11a_investigations/agent-ui-testing/agent-runs && systemd-run --user --unit=aut-matrix
   --collect -p WorkingDirectory=$PWD -E PATH="$PATH" -E HOME="$HOME" /bin/sh -c "python3 -I run.py --reps 3 >>
   $HOME/.cache/aut-agent-runs/logs/matrix.log 2>&1"`). A failure caused by the harness is fixed first (writer,
   tests in a separate run; Opus review when it touches the sandbox, rerun or auth).
2. With 63 rows: the report in tokens (`report.py`), per task and arm; then a text PR in sy11a_investigations.

## Open questions
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed. T0 stays disabled.
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server`
  on 0.0.0.0:8009; both open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
