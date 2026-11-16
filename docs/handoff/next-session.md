# Handoff: sy11a_uicheck (2026-11-16, #105 #103 #99 closed; T7-uicheck 3/3)

## Position
- master `f5e82de`, no open PRs. Open backlog: #100 only (idea: the site from the URL; not accepted yet).
- Closed today: #105 by #107 (park writes `css:` + the journal's locator for a `ref:` step of set/act/get/tree/shot,
  or refuses `step <n> ref has no locator in the journal`), #103 by #108 + #109 (install.sh `--park-dir` does the first
  restore with a fresh NUGET_PACKAGES and keeps `packages.lock.json`; SETUP.md says so), #99 by #110 (`no profile for
  site` exits 3). Gates of each head: `.lean-worker/gates/{g105,g103,g99}/summary.txt`, all exit 0.
- Agent-runs tools reinstalled from `094299b` into `~/.cache/aut-agent-runs/tools/` (uicheck 0.1.0+094299b, template
  with its lock, NuGet folder re-primed, lock byte-equal; log in the session scratch, not kept). `--sandbox-check` exit 0
  (`~/.cache/aut-agent-runs/logs/sandbox-check-t7rerun.log`).
- T7-uicheck rerun: 3/3 pass, 474,429 tokens (matrix 1: 1/3, 715,537; pw-mcp 685,189; pw-cli 735,628). r3 used
  `act ref:e1` and its parked `ActAsync("css:role=button[...] >> nth=0")` passed. Reported in sy11a_investigations#52
  (master `0e20893`, `agent-ui-testing/notes/f-agent-runs-matrix-1.md`); raw in `~/.cache/aut-agent-runs/t7-uicheck-rerun-1/`.
  Matrix-1 data in the repo is unchanged.

## Next step
1. None queued. The operator decides: #100 (accept and spec it?), the two usability candidates below, a larger-page
   matrix.

## Open questions
- File the usability candidates? `run --screens <screen>` on a non-Acumatica site answers `no parked test in:
  <screen>` (the category is the site name); the skill's `net` example could show the quotes (unquoted `*save*`
  dies in zsh).
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed. T0 stays disabled.
- Larger pages: the matrix's pages are small (largest pw-mcp result 8,874 chars).
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server`
  on 0.0.0.0:8009; both are open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
