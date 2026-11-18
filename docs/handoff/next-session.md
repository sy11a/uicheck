# Handoff: sy11a_uicheck (2026-11-18 night; v0.2.1 released, skill budget 6,000)

## Position
- master `5840eca`. Tags: `v0.2.0` (20e65fb), `v0.2.1` (9a3afef: #171 parallel ask filings never fail - ParkFile link
  checks look once; 0.2.0's AskStoreTests failed 4/10). Releases: zip, Uicheck.Testing nupkg, sha256, `verify-release: OK`.
- #172 (after 0.2.1, untagged): skill budget 6,000 chars (operator, #139 Q2) and an audit: 5,027 chars used.
- Contract v1 complete: slices 1-4 (#142, #152, #155, #167). The goldfish/elephant roles are in spec section 1 (#160).
- Fixed and closed today (operator: "go through this and fix"): #144 (#157), #148 #151 (#158), #135 #130 (#159),
  #147 (#161), #149 (no change: 1 row = API truth), #124 #128 (#167), Windows result writing (#166).
- Evidence:
  - Real Acumatica 2026 R2 (harness sandbox, uicheck 0.1.0+ac61ace): grid cells 7/7 and row counts 7/7 twice
    (warm); R1 7/7, R2 3/3, R4 2/2. Plan driver: `/tmp/claude-1000/.../437b3809.../scratchpad/plan_demo.py` (from the
    previous session's scratchpad; copy it before it is cleaned). Corrected `plans/r3.json` (row 2) in
    sy11a_investigations #73.
  - Windows 11 VM, master b622cdd (0.2.0 code): 5,219 tests, 0 failed; not re-run for #171/#172 (runner `run-suite.ps1`, scheduled task `uicheck-suite`,
    `/RL LIMITED`; work folder `C:\work\uicheck`).
- Agents' uicheck: `~/.cache/aut-agent-runs/tools/uicheck` = 0.1.0-dirty-ac61ace (before #166/#167/#171/#172);
  reinstall from master before the next harness run.
- VM promto-twin: shut off; tunnel unit `acu-tunnel` stopped. Host memory is tight: the VM (6 GB) blocks other
  builds; shut it down when idle. The first opens after a boot fail (#162): warm up with one `open`.

## Next step
1. Measurement (spec 9): agent baseline R1-R4 with 0.2.0, a `plan-run` arm in the harness (thresholds fixed before
   the runs).
2. Operator decisions below.

## Open questions
- `needs-decision`: #162 (cold-start open: exit 3 vs 4), #163 (asks.lock open can follow a swapped link),
  #164 (Windows CTRF report not user-only), #165 (two Browser timing tests flaky on Windows under memory pressure), #170 (ParkDirGuard.IsLink copy of the race),
  older: #124-era items done; investigations #58, #62, #63, #64.
- #139: Q3, Q4, Q7, Q8 (Q2 decided: 6,000); spec 5.1 ask-queue defaults were the session's choices.
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` upstream credential in argv (rotate); D-T0; Windows
  checklist items 35 (operator) and 50 (unverified).
