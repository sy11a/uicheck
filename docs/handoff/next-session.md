# Handoff: sy11a_uicheck (2026-11-15, late evening)

## Position
- master `ccd6150`. #90 closed (#93 `scripts/install.sh`, #94 `SETUP.md` + README link), #91 closed (#95 fixture
  host). Gate logs: `~/.cache/uic-gates/inst-f3c818f/`, `~/.cache/uic-gates/fx-e67129d/` (all exit 0).
- sy11a_investigations#36 (measured agent runs), master `59aa060`: design #37, harness #38, sandbox #39, and #40
  (fix: `report.keep_dict` NameError found by the automated security review of #39; 11 regression tests that fail
  on the old code). In `agent-ui-testing/agent-runs/`: unittest 261 OK, `python3 -I run.py --sandbox-check` exit 0
  (36/36). No agent run yet.
- uicheck for the harness: installed with `scripts/install.sh --prefix ~/.cache/aut-agent-runs/tools/uicheck
  --bin-dir .../bin --agent none` (exit 0, log `~/.cache/uic-gates/aut-install.log`).
- Worker setup in sy11a_investigations: `.lean-worker/profiles.json` has `plan-fable`, `code-opus`, `code`, `review`
  (backup `profiles.json.bak-2026-11-15`). Workers there cannot read outside the repo; copy references into the
  task inbox.

## Next step
1. Blocked on the operator (Q2 auth): `claude setup-token`, store the token at `~/.config/aut-agent-runs/oauth-token`
   (mode 600). Or decide on an API key with `--bare` instead (design 2.5).
2. Then, from `agent-ui-testing/agent-runs`: the isolation check (design section 8), the smoke run
   `python3 -I run.py --tasks T1 --arms uicheck,pw-mcp,pw-cli --reps 1` (~$0.50-1), T2 and T7 once each, then the
   matrix (~$20). The smoke run settles the [K] claims (design section 8 table).

## Open questions
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed: a local folder feed
  (proposed), a scoped token, or T0a only. T0 is disabled in `tasks.json` until then.
- Building from source on another machine needs `Sy11a.Analyzers` from the private feed (dependency-policy decision,
  not filed).
- For the operator, not touched: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (it appeared in
  a session transcript via `ps`; rotate it), and `python3 -m http.server` on 0.0.0.0:8009 serves `/tmp/opencode/srv`;
  both are open to the LAN. The sandbox blocks them for agents.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator, elevated console), item 50
  (unverified).
