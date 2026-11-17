# Handoff: sy11a_uicheck (2026-11-18 night; contract v1 slice 3, the ask queue, merged)

## Position
- master `d9eb232`, clean. Merged 2026-11-17/18 night:
  - #153, #154: spec 5.1, the ask queue as built (no brief yet: the ask file is the cache; numbers never reused).
  - #155: the ask queue (profile `"ask": true`; `asks/q-<n>.json`; hidden `uicheck asks`, `uicheck answer`).
    Opus review: 1 MAJOR (numbers reused after a cancel) fixed, follow-up clean. Gate at 3f47b13: build 0,
    Core 3257/0 fail, Cli 313, Acuui 396, sy11a-test affected small+medium exit 0 (evidence on #155).
  - Not yet run on the real site; agents' uicheck (`~/.cache/aut-agent-runs/tools/uicheck`) is still d7389fd.
- Earlier on 2026-11-17:
  - #142: spec `docs/cases/0002-execution-contract/spec.md` (contract v1; operator approved with the proposed
    defaults, decisions Q-A..Q-G in its section 10).
  - #150: acuui View.Field reads the value element; find matches a field by its label (closes #143).
  - #152: `uicheck plan run` (`uicheck-plan/1` in, `uicheck-result/1` out; result file, CTRF, `--from`). Hidden
    from `--help` until slice 4.
- Real-site proof (uicheck d7389fd, harness sandbox, 3 reps each; sy11a_investigations #71, e991d0e, note G,
  plans `agent-ui-testing/agent-runs/plans/r1..r4.json`):
  - R1 7/7, R2 3/3, R4 2/2 every rep; 5-16 s per run; zero agent tokens; R1 restored "Keurig Order" (API check).
  - R3 fails `not found: Transactions[3].OrderQty` -> #147 (grid cells on the real grid).
  - Result posted on #139.
- Agents' uicheck: `~/.cache/aut-agent-runs/tools/uicheck` = d7389fd.
- Run worktree `~/Repository_v2/.worktrees/sy11a_investigations/real` is detached at 863c6cd (behind master
  e991d0e; update before the next run).
- VM promto-twin: 6 GB, shut off; tunnel unit `acu-tunnel` stopped. Restart: `virsh -c qemu:///session start
  promto-twin`, wait a few minutes (SQL delayed start; the first `open` after boot may time out once), then start
  `acu-tunnel`. See memory `vm-not-needed.md`.

## Next step
1. Slice 4 (spec 9.4): the skill line; unhide `plan` from `--help`.
2. #147 (needed for R3): it is `needs-decision`; confirm with the operator before working it.
3. Measurement: post-fix agent baseline R1-R4, a `plan-run` arm in the harness (thresholds fixed before the runs),
   #149 row count.

## Open questions
- `needs-decision`: #124, #128, #130, #135, #144 (flaky CacheClearTests), #147, #148 (`do` reads local files via
  `@`, security), #149 (SO003105 rows 3 vs 1), #151 (`plan run` result lost on SIGTERM); investigations #58, #62,
  #63, #64.
- #139 still open: Q2 (skill budget), Q3 (extractor location), Q4 (`b"` quote), Q7 (plan cleanup via API), Q8
  (custom-field truth).
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` upstream credential in argv (rotate); host memory tight
  while the VM runs.
- D-T0 stays open; Windows checklist items 35 (operator) and 50 (unverified).
