# Handoff: sy11a_uicheck (2026-11-16, night)

## Position
- master `3246aad`. Open uicheck backlog from the agent runs: #99 (bug: `no profile for site` exits 2, the skill
  says 3), #100 (idea: pick the site from the URL when `--site` is missing).
- sy11a_investigations#36 (measured agent runs), master `46bc9bd`. Merged today: #41 (auth = the existing Claude
  Code login, no token file, no API key), #42 (arm skills via `--plugin-dir`; `--restricted` drops user skills),
  #43 (uicheck note names the site), #44 (T2 build block, T7 permissions, hardened rerun), #46 (T7 rerun at the
  script's own path, one command per Bash call). Gates on `46bc9bd`: unittest 541 OK, `--dry-run` 0,
  `--sandbox-check` 0 (36/36). Deferred review minors: sy11a_investigations#45.
- Operator rules (memory `subscription-only-agent-runs`): no real money, no API key, no setup token on this machine;
  the runs reuse the existing login; everything is compared in token spending.
- Isolation check passed (`~/.cache/aut-agent-runs/logs/isolation-2.log`). Smoke results so far are kept outside
  the repo: `~/.cache/aut-agent-runs/smoke-1/`, `smoke-2/`. Smoke run 3 (T1, T2, T7 x 3 arms x 1 rep) was started on
  `46bc9bd`: log `~/.cache/aut-agent-runs/logs/smoke3.log`, results in `agent-ui-testing/agent-runs/results/`.
- Installed for pw-mcp T7: `~/.cache/ms-playwright/chromium_headless_shell-1254` (with the lab's pinned playwright).

## Next step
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
