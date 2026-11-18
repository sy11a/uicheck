# Handoff: sy11a_uicheck (2026-11-18 night; v0.2.1 released, skill budget 6,000)

## Position
- master `6f6bad5`, clean apart from this file. Tags `v0.2.0` (20e65fb) and `v0.2.1` (9a3afef, #171: parallel ask
  filings never fail; ParkFile link checks look once). Releases verified (`verify-release: OK`).
- After the tag: #172 skill budget 6,000 chars (operator, #139 Q2); the audit cut the skill to 5,027 chars.
- Contract v1 complete (slices 1-4). Closed 2026-11-18: #124 #128 #130 #135 #144 #147 #148 #149 #151; Windows result
  writing (#166).
- Evidence: real Acumatica 2026 R2 (harness sandbox): grid cells 7/7, row counts 7/7, R1/R2/R4 pass (warm). Windows 11
  VM full suite on master b622cdd (0.2.0 code): 5,219 tests, 0 failed; not re-run for #171/#172 (runner
  `run-suite.ps1`, scheduled task `uicheck-suite` `/RL LIMITED`, `C:\work\uicheck`).
- Agents' uicheck (`~/.cache/aut-agent-runs/tools/uicheck`) = 0.1.0-dirty-ac61ace: reinstall from master before the
  next harness run.
- VM promto-twin shut off (6 GB; shut it down when idle, it blocks host builds); tunnel `acu-tunnel` stopped. After a
  boot, warm up with one `open` (#162).

## Next step
1. Measurement (spec 9): agent baseline R1-R4 with the current build, a `plan-run` arm in the harness, thresholds
   fixed before the runs.
2. Optional: a Windows suite run covering #171/#172.

## Open questions
- `needs-decision`: #162 (cold-start open exit 3 vs 4), #163 (same-user link gaps: asks.lock, asks dir),
  #164 (Windows CTRF report not user-only), #165 (Windows Browser timing flakes), #170 (ParkDirGuard.IsLink race
  copy); investigations #58, #62, #63, #64.
- #139: Q3, Q4, Q7, Q8. Spec 5.1 ask-queue defaults were the session's choices.
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` credential in argv (rotate); D-T0; Windows checklist
  items 35 and 50.
