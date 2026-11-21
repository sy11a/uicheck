# Handoff (2026-11-21 ~13:50; R2 rerun done, feedback-loop design merged, the #194 probe fix merged)

## Position
- R2 Haiku rerun done: sy11a/sy11a_investigations#100 (note G, last section; 44 records in
  `results/r2-haiku-rerun-2026-11-21.jsonl`). No uicheck arm reported the display form (0 of 20 graded runs);
  pw-cli without skill text also 0 of 9, so the bullet's effect is not separated from the spread. Rounds 1-2 lost
  seven runs to host load (36-41); round 3 at load 1-2 passed 15/15.
- VM shut off 12:33 (`virsh domstate` shut off), units acu-tunnel, uic-r2* inactive. The VM is shared with the
  investigations session over msg-relay (`~/Repository_v2/sy11a_tools/msg-relay/bin/msg-relay`): ask before
  booting, hand over with "VM free", report "VM off".
- Feedback loop (#195, `decision:do`): research #196 (`docs/research/r2-feedback-loop-retry-escalation.md`),
  design #197 (`docs/cases/0003-feedback-loop/spec.md`: challenged by GLM-5.3, rulings in section 8, slices S1-S10
  with test rows, thresholds in section 7). The operator asked for it on Fable; he has not read the spec yet.
- #194 closed by #199 (9771f12): the login probe answers `site timeout` (exit 4) on a timeout and tries a failed
  connection once more; gates and a real vacuity run in the PR. This is the first part of slice S1 only. The
  harness's uicheck (`~/.cache/aut-agent-runs/tools/uicheck`) is still 0.2.1+53d5676, not reinstalled.

## Next step
1. Wait for the operator's word on spec 0003's defaults D1-D6 (section 9), first D2 (a pass without a second route
   is `unverified`) and D4 (cleanup skipped when no step passed).
2. Then the rest of S1 (reason table in core, `why` through the table, the cleanup rule), S2 (fixture fault
   switches, test-only; needs no ruling and may start first), S3 onward as the spec's section 4 says.

## Open (operator's)
- Spec 0003 defaults D1-D6 and open questions (section 10).
- `.lean-worker/lw.sh`, `lwt.sh`, `lwx.sh` point at `~/Repository_v2/.worktrees/lean-worker/pinned`, which no
  longer exists; today's GLM run used the launcher of `~/Repository_v2/lean-worker` (master) directly.
- Lab-run `packages/` copy on tmpfs (RunEnvironment.cs:106,206).
- Harness prices.json holds assumed prices (Sonnet's recomputed cost flagged); reports use the client cost.
