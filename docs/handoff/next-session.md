# Handoff: sy11a_uicheck (2026-11-17 evening; real-site baseline done, contract spec waiting for the operator)

## Position
- master `dcf9113`. Merged today:
  - #136: open waits for a real screen; wrappers under the vdir.
  - #140: `act` uses `allActions`/`data-cmd`; a bad selector answers exit 2.
  - #145: hidden match named with its tab; grid data rows; refs survive `mark`; quoted, site-neutral skill text.
  - Closed: #119, #125, #126, #127, #129, #134, #137, #138, #141.
- Operator's direction for #139 (the issue comments hold the decisions): uicheck does not guess. The orchestrator
  reads the stand's code and compiles exact instructions. uicheck executes them cheaply and deterministically under
  a versioned contract (`uicheck-plan/1` in, `uicheck-result/1` out, ask on a miss).
  - Draft spec: PR #142 (branch `docs/execution-contract-v1`, worktree
    `~/Repository_v2/.worktrees/sy11a_uicheck/spec-v1`), with note H folded in. Not merged: it waits for the
    operator's approval.
  - Decided: Q1 the installed stock sources may be read, Q5 name the tab, Q6 automatic ask, Q9 generic fixes
    first (done).
  - Open: Q-A..Q-G on #142; Q2, Q3, Q4, Q7, Q8 on #139.
- sy11a_investigations master `863c6cd`:
  - note G: the real instance and the real-site matrix.
  - note H: prior art (#66).
  - `results/runs.jsonl`: R1-R4 rows (#67).
- Real-site baseline (uicheck 3984120, 48 runs):
  - pw-mcp 12/12, 1.32M tokens; pw-cli 12/12, 1.97M.
  - uicheck 6/12, 2.20M; uicheck-inline 4/12, 1.44M.
  - uicheck failed R2 (closed tab; #143 still open) and R4 (12 rows counted for 10; fixed in #145).
- `needs-decision`: #124, #128, #130, #135, #143 (View.Field reads the wrapper element, not the input; R2 needs
  it), #144 (flaky CacheClearTests).
- VM promto-twin: 6 GB, shut down cleanly for host memory (instance AcuDemo on its disk).
  - To restart: `virsh -c qemu:///session start promto-twin`. SQL Server is on delayed start, so allow a few
    minutes.
  - Then start unit `acu-tunnel` (see memory `vm-not-needed.md`).
  - Run worktree: `~/Repository_v2/.worktrees/sy11a_investigations/real` (detached at 863c6cd).
  - Agents' uicheck: `~/.cache/aut-agent-runs/tools/uicheck`, still at 3984120.
  - Reinstall from master (`scripts/install.sh --prefix ... --bin-dir ... --agent none --skip-browsers
    --park-dir ...`) before any new run.

## Next step
1. Operator: approve or change the spec on PR #142, and decide #143.
2. After approval:
   - merge #142 (docs);
   - build the v1 slices in the spec's section 9 order: `plan run`, then the ask queue (security slices get Opus
     review);
   - fix #143 if decided.
3. Measure:
   - reinstall the agents' uicheck from master;
   - restart the VM;
   - rerun R1-R4 (the post-fix baseline);
   - add the `plan-run` arm with thresholds fixed before the runs (spec section 9).

## Open questions
- For the operator:
  - the VM's e1000 NIC resets constantly (virtio-net would likely fix it);
  - `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it);
  - host memory is tight while the VM runs.
- D-T0 (T0 without the private feed) stays open; Windows checklist items 35 (operator) and 50 (unverified).
