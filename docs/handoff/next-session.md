# Handoff: sy11a_uicheck (2026-11-16, matrix 1 done)

## Position
- master `2c4fd51`. Open uicheck backlog: #99 (bug: `no profile for site` exits 2, the skill says 3), #100 (idea: the
  site from the URL), #103 (bug: `install.sh --park-dir` writes no `packages.lock.json`; `uicheck run` refuses the park
  dir), #105 (bug: `park` writes `ActAsync("ref:eN")`, the replay fails with `ref needs a session`; 2 of 3 matrix
  T7-uicheck runs failed on it alone).
- sy11a_investigations#36: matrix 1 done and reported, master `be00cac` (#51:
  `agent-ui-testing/notes/f-agent-runs-matrix-1.md`, `agent-runs/results/{runs.jsonl,summary.md,issues.md}`). 63 runs:
  pw-mcp 21/21 at 1.78M tokens, uicheck 19/21 at 2.07M, pw-cli 20/21 at 2.54M. Cache reads are 92-95 % of tokens.
  uicheck's results are 10-20x smaller, but it takes about twice pw-mcp's turns. uicheck spends the fewest tokens only on T2
  (stale cache). Harness fixes merged during the run: #47, #48, #49, #50. Deferred minors: #45.
- Raw transcripts: `agent-ui-testing/agent-runs/results/raw/` (573 MB, gitignored). Earlier smokes and the failed
  T6-uicheck attempts are in `~/.cache/aut-agent-runs/` (`smoke-3*`, `matrix-t6-uicheck-*`).
- uicheck usability candidates from `results/issues.md`, not filed (the operator ticks `file?`):
  - `run --screens <screen>` on a non-Acumatica site answers `no parked test in: <screen>`, because the category is the site name.
  - The skill's `net` example would help agents if it showed the quotes: an unquoted `*save*` dies in zsh.

## Next step
1. #105: `park` writes the concrete locator the journal holds for a ref step, or refuses the step. Spec
   `docs/cases/0001-uicheck/spec.md` "Journal (B8)" / "Park (M2, B8)". Writer, then tests in a separate run, then the
   gates.
2. #103: `install.sh --park-dir` does the first restore and keeps `packages.lock.json`, and SETUP.md says so.
3. Then a rerun of T7-uicheck (`run.py --tasks T7 --arms uicheck --reps 3`) after a reinstall into
   `~/.cache/aut-agent-runs/tools/` (the README's "What must exist": install, NuGet priming, template restore).

## Open questions
- File the two usability candidates above?
- D-T0: how T0 (setup from SETUP.md) gets `Sy11a.Analyzers` without the private feed. T0 stays disabled.
- Larger pages: the matrix's pages are small (largest pw-mcp result 8,874 chars). A matrix on larger pages would
  test whether uicheck's small answers pay off.
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it); `http.server`
  on 0.0.0.0:8009; both are open to the LAN.
- Windows checklist `docs/cases/0001-uicheck/windows-run.md`: item 35 (operator), item 50 (unverified).
