# Handoff: sy11a_uicheck (2026-11-15, afternoon)

## Position
- master `c56e139`. #90 closed (#93 `scripts/install.sh`, #94 `SETUP.md` + README link). #91 closed (#95 fixture
  host `tests/Uicheck.Fixture.Host`). Evidence comments are on #93 and #95; gate logs are in
  `~/.cache/uic-gates/inst-f3c818f/` and `~/.cache/uic-gates/fx-e67129d/`.
- sy11a_investigations#36 (measured agent runs), master `dacd754`: design #37, harness #38 in
  `agent-ui-testing/agent-runs/` (98 unittest OK, `fixture.py --smoke` exit 0, `run.py --dry-run` exit 0). No
  agent run yet.
- uicheck for the harness is installed with `scripts/install.sh --prefix ~/.cache/aut-agent-runs/tools/uicheck
  --bin-dir .../bin --agent none` (exit 0, log `~/.cache/uic-gates/aut-install.log`). The dry-run preflight shows
  every item ok.
- Worker setup in sy11a_investigations: `.lean-worker/profiles.json` now also has `plan-fable`, `code-opus` and
  `code` from this repo, plus `Bash(python3 -I:*)` (backup `profiles.json.bak-2026-11-15`). Workers there cannot
  read outside the repo, so copy references into the task's inbox (`inbox/ar-build/ref/`).
- systemd units need `-p WorkingDirectory=... -E PATH="$PATH" -E HOME="$HOME"` and absolute script paths.

## Next step
0. Security fix first (in progress): a security review of #38 found that T7 lets the agent run its own script with
   the real HOME in reach (and the token in its env), and that the rerun check accepts `parked/../..`. Branch
   `fix/agent-runs-sandbox` in sy11a_investigations; Opus worker `ar-sandbox` (unit `inv-lw-arsandbox`, task
   `.lean-worker/inbox/ar-sandbox/task.md`) wraps every `claude` child and every rerun in bubblewrap and tightens
   `rerun_t7`. Then tests (`code` worker), an Opus review (a security PR), then the PR with the evidence. No real run
   before it is merged.
1. Blocked on the operator (Q2 auth): `claude setup-token`, then store the token at
   `~/.config/aut-agent-runs/oauth-token` (mode 600). Or decide on an API key with `--bare` instead (design 2.5).
2. Then, from `agent-ui-testing/agent-runs`: the isolation check (design section 8), then the smoke run
   `python3 -I run.py --tasks T1 --arms uicheck,pw-mcp,pw-cli --reps 1`, then T2 and T7 once each, then the matrix.
   The smoke run also settles the [K] claims (design section 8 table).

## Open questions
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed: a local folder feed
  (proposed), a scoped token, or T0a only (stop at the feed). T0 is disabled in `tasks.json` until then.
- Building from source on another machine needs `Sy11a.Analyzers` from the private feed (dependency-policy decision,
  not filed).
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator, elevated console), item 50
  (unverified).
