# Handoff: sy11a_uicheck (2026-11-16, night pause)

## Position
- master `7a2f5e3`. Open uicheck backlog from the agent runs: #99 (bug: `no profile for site` exits 2, the skill
  says 3), #100 (idea: pick the site from the URL when `--site` is missing).
- sy11a_investigations#36 (measured agent runs), master `46bc9bd`. Merged today: #41 (auth = the existing Claude
  Code login, no token file, no API key), #42 (arm skills via `--plugin-dir`; `--restricted` drops user skills),
  #43 (uicheck note names the site), #44 (T2 build block, T7 permissions, hardened rerun), #46 (T7 rerun at the
  script's own path, one command per Bash call). Gates on `46bc9bd`: unittest 541 OK, `--dry-run` 0,
  `--sandbox-check` 0 (36/36). Deferred review minors: sy11a_investigations#45.
- Operator rules (memory `subscription-only-agent-runs`): no real money, no API key, no setup token on this machine;
  the runs reuse the existing login; everything is compared in token spending.
- Isolation check passed (`~/.cache/aut-agent-runs/logs/isolation-2.log`). Smoke results so far are kept outside
  the repo: `~/.cache/aut-agent-runs/smoke-1/`, `smoke-2/`. Smoke run 3 (T1, T2, T7 x 3 arms x 1 rep) on `46bc9bd`
  is paused (operator: night pause): done T1-uicheck, T1-pw-mcp, T1-pw-cli, T2-pw-mcp, all `pass` (`results/runs.jsonl`,
  4 rows); T2-pw-cli-r1 was in flight when the unit was stopped (no row; the driver redoes it). Logs
  `~/.cache/aut-agent-runs/logs/smoke3-part1.log` (the first start, ended with its session) and `smoke3.log`.
- Installed for pw-mcp T7: `~/.cache/ms-playwright/chromium_headless_shell-1254` (with the lab's pinned playwright).

## Next step
0. Resume smoke run 3 detached (a session-shell run dies with the session); it skips the ids in `runs.jsonl`:
   `cd ~/Repository_v2/sy11a_investigations/agent-ui-testing/agent-runs && systemd-run --user --unit=aut-smoke3
   --collect -p WorkingDirectory=$PWD -E PATH="$PATH" -E HOME="$HOME" /bin/sh -c "python3 -I run.py --tasks T1,T2,T7
   --reps 1 >> $HOME/.cache/aut-agent-runs/logs/smoke3.log 2>&1"`.
1. Read smoke run 3 (`results/runs.jsonl`: outcome, reason, usage, calls, denials). A failure caused by the harness
   is fixed first (writer, then tests; Opus review only when it touches the sandbox, rerun or auth).
2. When T1, T2, T7 pass or fail on the tool's merits: move `results/*` to `~/.cache/aut-agent-runs/smoke-3/`, then the
   matrix `python3 -I run.py --reps 3` (all tasks, all arms), then the report in tokens.

## Open questions
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed (local folder feed proposed).
  T0 is disabled; R3 says T0 runs only if the token is kept out of Bash children (to be read from smoke runs).
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server` on
  0.0.0.0:8009; both open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
