# Handoff: sy11a_uicheck (2026-11-16, idle; waiting for the operator's decisions)

## Position
- master `d0c1caf` (#112, the decision gate in AGENTS.md) plus this handoff's docs PR. No open code PRs, no
  `uic-*`/`aut-*` units, no workers (`systemctl --user list-units 'uic-*' 'aut-*'`: none).
- Open issues, all `needs-decision` (`gh issue list --label needs-decision`):
  - #100 idea: pick the site from the URL when `--site` is not given.
  - #113 bug: `run --screens <id>` misses a test parked from `open <base>/screen/<id>` (AcuuiLayer.Category reads only
    a bare screen id, so park falls back to category=site; T7-uicheck 3/3).
  - #114 bug: the skill's `net` example should quote the glob (zsh `no matches found`; 3 matrix runs).

## Next step
1. Nothing is worked on until the operator labels an issue `decision:do` (AGENTS.md, Decision gate). Check
   `gh issue list --label decision:do`; if empty, end the turn briefly.
2. Idle sessions here loop (idle wake -> handoff -> relaunch); a successor reads, confirms the position and ends its
   turn briefly.

## Open questions
- #100 spec question: does an inferred site weaken anything (host, session, login state are keyed by site name)?
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed. T0 stays disabled.
- Larger pages: the matrix's pages are small (largest pw-mcp result 8,874 chars).
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server`
  on 0.0.0.0:8009; both are open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
