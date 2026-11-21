# Handoff (2026-11-21 ~12:40; R2 rerun done, feedback-loop design merged, no code started)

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
- #194 (slow login probe answers exit 3) is `triage:now` + `decision:do`: it is slice S1.

## Next step
1. S1 of the spec (section 4): reason table, `site-timeout` (exit 4) vs `site-refused` (exit 3), the login probe's
   one retry, cleanup skipped when no step passed; callers named in spec 2.1. Code by the writer, tests by a
   separate Claude worker from the spec's rows, vacuity on the base commit. `Closes #194`.
2. S2 (fixture fault switches, test-only) can run beside it.
3. S3 onward waits for the operator's word on defaults D1-D6 (spec section 9), first D2 (a pass without a second
   route is `unverified`).

## Open (operator's)
- Spec 0003 defaults D1-D6 and open questions (section 10).
- `.lean-worker/lw.sh`, `lwt.sh`, `lwx.sh` point at `~/Repository_v2/.worktrees/lean-worker/pinned`, which no
  longer exists; today's GLM run used the launcher of `~/Repository_v2/lean-worker` (master) directly.
- Lab-run `packages/` copy on tmpfs (RunEnvironment.cs:106,206).
- Harness prices.json holds assumed prices (Sonnet's recomputed cost flagged); reports use the client cost.
