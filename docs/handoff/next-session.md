# Handoff: sy11a_uicheck (2026-11-15, evening)

## Position
- master `c56e139`. #90 closed (#93 `scripts/install.sh`, #94 `SETUP.md` + README link). #91 closed (#95 fixture
  host `tests/Uicheck.Fixture.Host`). Evidence comments are on #93 and #95; gate logs are in
  `~/.cache/uic-gates/inst-f3c818f/` and `~/.cache/uic-gates/fx-e67129d/`.
- sy11a_investigations#36 (measured agent runs), master `ec72b68`: design #37, harness #38, sandbox #39 in
  `agent-ui-testing/agent-runs/` (250 unittest OK, `fixture.py --smoke` exit 0, `run.py --dry-run` exit 0). No
  agent run yet.
- uicheck for the harness is installed with `scripts/install.sh --prefix ~/.cache/aut-agent-runs/tools/uicheck
  --bin-dir .../bin --agent none` (exit 0, log `~/.cache/uic-gates/aut-install.log`). The dry-run preflight shows
  every item ok.
- Worker setup in sy11a_investigations: `.lean-worker/profiles.json` now also has `plan-fable`, `code-opus` and
  `code` from this repo, plus `Bash(python3 -I:*)` (backup `profiles.json.bak-2026-11-15`). Workers there cannot
  read outside the repo, so copy references into the task's inbox (`inbox/ar-build/ref/`).
- systemd units need `-p WorkingDirectory=... -E PATH="$PATH" -E HOME="$HOME"` and absolute script paths.

## Next step
0. Done: the sandbox fix is sy11a_investigations#39 (`ec72b68`). Every `claude` child, rerun and pre-login runs in
   pasta (own netns, only the site port forwarded, host addresses and private ranges unreachable) + bwrap (real HOME
   not mounted). Readers treat the stream as hostile (input caps, a `python3 -I` child per run). Evidence:
   `python3 -I run.py --sandbox-check` exit 0 (36/36), unittest 250 OK. The uicheck pre-login is headless (the
   driver writes the storage state; `uicheck login` stays headed, the operator's).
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
- Not ours, for the operator: `mitmdump` (since 11-12) listens on 0.0.0.0:8888 with its upstream credential in
  its argv (readable via `ps`), and `python3 -m http.server` on 0.0.0.0:8009 serves `/tmp/opencode/srv`: both are
  open to the LAN. The sandbox blocks them for agents; the session did not touch them.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator, elevated console), item 50
  (unverified).
