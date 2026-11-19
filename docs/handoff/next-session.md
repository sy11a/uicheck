# Handoff: sy11a_uicheck (2026-11-19 11:35; spec 9 matrix 4 done)

## Position
- master: this handoff on top of `3bded23`. Tags `v0.2.0` (20e65fb), `v0.2.1` (9a3afef). #172 (skill budget 6,000) is
  after the tag.
- Spec 9 matrix 4 is complete (design section 13 in sy11a_investigations, thresholds fixed in #79/#80). Results:
  sy11a_investigations#89 (note G "Matrix 4 C, second half, and B", `results/summary.md`); summary on #139
  (comment of 2026-11-19).
  - A (plan-run, fixture L1-L4): thresholds 1-3 met.
  - B (agent-plan, R1-R4 + P4): threshold 4 met (49,110 <= 58,419 tokens); pass 4/12, P4 caught 0/3.
  - C (compiled plans): threshold 5 missed (C2 3/3, C4 3/3, C3 refused: `num` as a string, C1 no valid plan);
    threshold 6 met for C2-C4.
- Harness fixes merged on the way: sy11a_investigations#87 (quoted `&` in s1 denied), #88 (grader read `p"100.00"`).
- VM promto-twin: running at 11:33 (`virsh -c qemu:///session domstate promto-twin`), in use by other sessions
  (`~/.cache/acutools-t23/vm-train.sh`); not this session's to stop. Booting needs >= 9 GiB MemAvailable (the rule's unit is
  GiB: "Host has 14 GB" = `free -h` 14Gi). Tunnel `acu-tunnel` is down. Reusable run recipe: the previous handoff
  in git (`git show 3bded23:docs/handoff/next-session.md`); detached units need
  `--setenv=PATH=/home/admin/.local/bin:...` (else `missing claude`), and `run.py --claude /home/admin/.local/bin/claude`.

## Next step
1. Wait for the operator's decisions; nothing approved is open here. Investigations #62/#63 (`decision:do`) are the
   sy11a_investigations session's (branch `fix/realsite-62-63`, worktree `.worktrees/sy11a_investigations/realsite-sec`). New `needs-decision` from this run: #177 (`/tmp/uct-*`
   test dirs leak onto the tmpfs), #178 (contract: `num`/`tol` are JSON numbers), #179 (acuui skill "never build its
   URL" vs plans' s1 path), sy11a_investigations #86 (agent-plan gate: `<(...)`, `&x`) and #90 (values with spaces
   squeezed in the RESULT line).

## Open questions
- `needs-decision`: #162, #163, #164, #165, #170, #177, #178, #179; investigations #58, #62, #63, #64, #75, #86, #90.
- #139: Q3, Q4, Q7, Q8; spec 9 "keep only what paid off": plan-run pays off, agent-plan only on tokens (operator's
  call what to keep). Spec 5.1 ask-queue defaults were the session's choices.
- The VM boot rule (9 GiB) was set for an 8 GB VM; it now runs at 6 GB (operator's call whether to lower it).
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` credential in argv (rotate); D-T0; Windows checklist
  items 35 and 50.
