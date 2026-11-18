# Handoff: sy11a_uicheck (2026-11-18 late night; spec 9 measurement done on the real site)

## Position
- master: this handoff PR on top of `7fbeed9`. Tags `v0.2.0` (20e65fb), `v0.2.1` (9a3afef). #172 (skill budget 6,000) is
  after the tag.
- Spec 9 measurement, real site, uicheck 0.2.1+7fbeed9 (report: #139 comment; sy11a_investigations note G sections
  "Matrix 3"; thresholds fixed first in investigations #74):
  - harness arm `plan-run` built (investigations #76: code Opus, tests a separate Opus run, Opus security review
    0 MAJOR / 6 minors fixed). Suite 1111 tests, 1 failure = investigations #75 (pre-existing, needs-decision).
  - plan-run R1-R4 3/3 each, P4 seeded defect caught 3/3; read 42-45 tokens per run, 6-10 s; deterministic.
    Thresholds 1-5 met (4 assumes one pw-mcp run as the compile allowance). Round 1 caught a plan defect (r1 cleanup
    saved without waiting), fixed in #77.
  - agent arms with 0.2.1 (#78): uicheck 9/12 (mean 116.8k tokens), uicheck-inline 11/12 (66.6k); fails are R2
    answers not quoted.
- Agents' uicheck (`~/.cache/aut-agent-runs/tools/uicheck`) = 0.2.1+7fbeed9 (park template not refreshed: T7 only).
- Measurement files: `~/.cache/uicheck-measure/` (logs, round-1 R1 records, section-11 backups, plan_demo.py).
- VM promto-twin left running (the acutools session uses it); my tunnel `acu-tunnel` stopped. Warm-up after a boot:
  `run.py --sandbox-check --tasks R1` twice (#162).

## Next step
1. Spec 9 remainder, if wanted: `agent+plan` arm, fixture tasks (L/P), a measured compile cost (orchestrator tokens
   to write a plan from the stand's code). Thresholds for them go into design section 12 before the runs.
2. Optional: Windows suite run covering #171/#172.

## Open questions
- `needs-decision`: #162, #163, #164, #165, #170; investigations #75 (summary byte test), #58, #62, #63, #64.
- #139: Q3, Q4, Q7, Q8. Spec 5.1 ask-queue defaults were the session's choices.
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` credential in argv (rotate); D-T0; Windows checklist
  items 35 and 50.
