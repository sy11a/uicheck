# Handoff: sy11a_uicheck (2026-11-17, idle; no open issues)

## Position
- master `7c697ef` (#117) == origin/master; no open PRs, issues, `uic-*`/`aut-*` units or workers.
- Triage 2026-11-16 (operator: "close what we don't need, do the rest autonomously"): #100 closed as not planned
  (explicit `--site` keeps per-site state; missing profile is exit 3 by design); #114 fixed by #116 (skill quotes
  the `net` glob); #113 fixed by #117 (`AcuuiLayer.Category` reads `<base>/screen/<id>`, decision 0002 B8). Gates
  and merge evidence are in each PR's comment.

## Next step
1. Nothing open. New work only from `decision:do` issues or the operator's word (AGENTS.md, Decision gate).
2. Idle sessions here loop (idle wake -> handoff -> relaunch); a successor reads, confirms the position and ends its
   turn briefly.

## Open questions
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed. T0 stays disabled.
- Larger pages: the matrix's pages are small (largest pw-mcp result 8,874 chars).
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server`
  on 0.0.0.0:8009; both are open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
