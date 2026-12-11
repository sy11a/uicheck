# Handoff — sy11a_uicheck, 2026-12-10 12:59 CET (MORNING RESUME by operator word; tier-55m local-ci in flight)

**Operator word (2026-12-10 ~12:50 CET, this session, verbatim sense): "yes do
this in automatic mode, go to the finish line."** This lifts the night stop of
`2026-12-10-002003-night-stop.md`: pickups re-armed, the queue below is
approved to run autonomously to the end. Standing 2026-12-09 19:25 word still
carries ("continue autonomously to the end; investigations via the OpenRouter
relay; don't wait"). Relay gates at every point of use (`notice-ctl check
or-relay`, units active, healthz `chainUp:true`, balance ≥ $0.50); balance was
**$27.24** at 12:51.

## Position (updated 15:53 — local-ci pr-1534c judged RED at sytest, SAME environmental cause ×2; tier-55m PR HELD per the pre-registered judging rule)

- **tier-55m-fix1 JUDGED CLEAN + COMMITTED (14:26, this session)**: report at
  `.lean-worker/inbox/tier-55m-fix1/report.md`; helper `AssertHasLines`
  dissolves the SYA1201 clone pair, all nine expectations preserved, tests
  1661 passed / 0 failed / 2 pre-existing Windows skips. Custody-committed
  `9eae097c` (`test: the report sections tests stop copying the package
  test's shape`), pushed; worktree clean at `9eae097c`.
- **local-ci pr-1534c JUDGED: RED at sytest, SAME ENVIRONMENTAL CAUSE (15:52, pickup 20261210-153948)** —
  status ends `sytest 2 205s` / `failed sytest` (`~/.cache/sy11a-ci/pr-1534c.status`); stryker never ran.
  Log `~/.cache/sy11a-ci/pr-1534c.sytest.log` is the same shape as b's: `SY-BUILD: the build failed`,
  24× MSB3021/3027 "Read-only file system" copying into
  `wt-pr-1534c/src/Sy11a.Test/bin/Debug/net11.0/`, 9 read-only hits each log, same 3 affected projects
  vs the same base `9a70f3e`, both runs on head `9eae097c` in FRESH worktrees. Code steps green in both
  runs: build 0 174s, closure 0 127s, lint 0 71s, **arch 0 129s (the SYA1201 clone fix verified green
  in a second independent run)**. **The pre-registered judging rule FIRED (same read-only way twice) —
  this is the same-round-failing-twice legitimate stop.**
- **GATE — exact next actions (need `gh`, verb-blocked in the 15:46 pickup; no third retry on the same
  cause)**: (1) file a needs-decision issue in **sy11a_analyzers** linking #1521/#1527, evidence =
  `~/.cache/sy11a-ci/pr-1534b.sytest.log` + `~/.cache/sy11a-ci/pr-1534c.sytest.log` (two fresh
  worktrees, identical read-only signature, head `9eae097c`, both after the day's two reboots); title
  suggestion: `local-ci sytest: read-only file system copying into Sy11a.Test/bin in fresh CI worktrees
  (pr-1534b/pr-1534c)`. (2) HOLD the tier-55m PR on that issue — environmental blocker, not the branch
  (arch green twice, fix1 report `.lean-worker/inbox/tier-55m-fix1/report.md`).
- local-ci pr-1534b (superseded by the c judgment, kept for the record): RED at sytest
  (`sytest 2 145s`), same read-only signature, judged environmental at 14:52.
- **Machine rebooted twice ~13:33–13:49** (journal evidence, two boot ids);
  the resume fabric lost its OnUnitActiveSec anchor (pickups sat pending
  13:57–14:21) — healed 14:21 by running `lw-resume.service` once; next tick
  14:24. Watch reboots: if pickups sit pending again, check
  `systemctl --user list-timers lw-resume.timer` (NEXT `-` = anchor lost →
  `systemctl --user start lw-resume.service` once). Observed 15:46: a ~24-min
  gap between pickup records (15:08 → 15:39, cadence is ~4 min) — cause
  unverified (pending anchor vs a long-running pickup); if the next pickups
  also gap out, run the anchor check above.
- s2-shell worktree unchanged (`feature/open-shell` @ `e55137f`, clean,
  ahead 3, unpushed, review CLEAN, parked on the tier wall #453). s3-menu
  worktree unchanged (branch at master, all s3 work uncommitted, review3 +
  tests3 CLEAN). No open PRs. Relay $27.24 (12:51), untouched.

## Queue (self-contained; judge by files at every wake; quiet check first)

0. **Quiet check, every wake** (refined 14:42 — the wall gate is HEAVY
   PROCESSES, not the existence of other lanes): `pgrep -af
   'dotnet test|stryker|dotnet build|dotnet pack|LeanWorker'` clean = quiet
   candidate even if `lw-wave*` units exist — `lw-wave-files-chain` spends
   most time as a sleep-90 poll loop (zero load; goes heavy only when its
   slice 2 lands, and cross-lane dotnet work queues on the machine's
   slot/dotnet-lock anyway). `lw-record list sy11a_uicheck` for a newer
   handoff/pickup — continue from the freshest. Judge other lanes BY FILES
   only, never wake messages. Also verify the resume fabric is alive (see
   Position — reboot anchor loss). Then:
1. **local-ci re-run on the committed head** — **RESOLVED: HELD (15:52)**.
   pr-1534c judged RED at sytest, same environmental read-only cause as
   pr-1534b (see Position/GATE) — the pre-registered judging rule fired.
   Do NOT relaunch local-ci on this cause; the queue resumes only after the
   needs-decision issue is filed (gh needed) and the operator/gate rules the
   sandbox question. Arch green twice; the branch itself stays verified.
2. **PR for #1534 (repo sy11a_analyzers) — HELD on the GATE issue** (was:
   `gh pr create --base master --head feat/medium-tier-5m30s --title "feat:
   the medium tier limit is 5.5 minutes" --body "…how verified: local-ci
   pr-1534b green (steps + walls)…Closes #1534"`; squash merge when CI green).
   Body's verification claim must now say: local-ci code steps green twice
   (build/closure/lint/arch), sytest blocked by the environmental read-only
   issue (#<new>), stryker not run.
3. **release-please follow-up**: merge the release PR it opens; confirm on the
   feed which version `Sy11a.Test` published (0.45.0 → next; note for the
   record whether Sy11a.Analyzers/Lint also published).
4. **Tools bump** (uicheck, own PR): branch off up-to-date master, set
   `sy11a.test` in `.config/dotnet-tools.json` to the confirmed published
   version, conventional title (e.g. `chore: the sy11a test pin follows the
   feed`), squash merge; then `dotnet tool restore` in the MAIN tree
   (`~/Repository_v2/sy11a_uicheck`).
5. **Gates — only now** (the syt cap is new): machine quiet; each feature
   worktree first inherits the bumped master, then `dotnet tool restore`
   THERE, then gates, one at a time (never parallel — walls only on a quiet
   machine):
   - s2-shell: `git merge origin/master` in the worktree (ahead 4, clean) →
     `dotnet tool restore` → `sh ~/Repository_v2/sy11a_uicheck/.lean-worker/gatesw.sh
     ~/Repository_v2/.worktrees/sy11a_uicheck/s2-shell
     ~/Repository_v2/sy11a_uicheck/.lean-worker/gates/s2-shell-final3` —
     expect syt green ~310–323 s ≈ 94–98 % of 330 s. Green → push,
     `gh pr create` (closes #268), squash merge.
   - s3-menu: in its worktree `git merge origin/master` — the branch has no
     own commits, so this FAST-FORWARDS it onto new master with the
     uncommitted work on top → `dotnet tool restore` → gates into
     `gates/s3-menu-final` (same shape) → custody-commit the whole working
     tree as ONE commit `feat: menu walks a path of visible names`
     (production + the 8 tests files — this lane's established PR shape) →
     push → PR → squash merge.
   Gate red → fix round per the shapes below; re-run gates.
6. **After both feature PRs merge**: comments with the gate evidence — #268
   and #453 (s2), #445 and #268 (s3).
7. **Text round** (one round, code-glm, fresh docs worktree off NEW master,
   branch `docs/shell-and-menu`): reference.md `open --shell` + `menu`
   sections, §7 known-limits line(s), README rows, SKILL.md lines
   (SKILL.acuui.md if it lists commands). Exact answer shapes: the s2-shell
   tests report (`.lean-worker/inbox/s2-shell-tests/` in the s2 worktree) and
   the s3-menu code/fix2/tests reports (`.lean-worker/inbox/s3-menu-*` in the
   s3 worktree). No issue numbers in docs. PR → squash merge. #448/#449 docs
   fixes stay OUT (needs-decision).
8. **Close-out**: master ff-pull; remove the s2-shell and s3-menu worktrees
   and their branches; delete the tier-55m worktree + branch after its PR
   merges; fresh handoff; **stop the watcher** (`systemctl --user disable
   --now sy11a-uicheck-watch.timer`) — it exists for this train only;
   re-arm a pickup only while mintable work stays open (then #445 slice 4+
   per the 134718 order — observe-first items need a LIVE STAND (operator);
   older queue items stay operator-gated).
9. **Public sync (operator-approved 2026-12-10 ~14:20, this session's final
   act)**: from the main tree after step 9's ff-pull:
   `git push https://github.com/sy11a/uicheck.git master:master` and
   `git push https://github.com/sy11a/uicheck.git v0.3.0` (or the NEW release
   tag if step 4's release produced one — push THAT; only tags over
   shared-history commits, never a force); verify
   `git ls-remote https://github.com/sy11a/uicheck.git refs/heads/master`
   equals the local master SHA. Do NOT touch the public v0.2.2 (different
   object — tag drift filed as a needs-decision issue in the private repo).
   Then stop the watcher (step 9) and end the train with the close-out
   handoff.

## Shapes (if a leg fails)

- Fix rounds: production code via code-glm (default opencode config),
  tests via profile `code` (subscription sonnet — the lane tier-55m-tests
  used; this train's fix1 runs on it), re-review via the OpenRouter relay
  (`google/gemini-3.1-pro-preview`, profile `review`) under its standing
  gates. Launch shape (analyzers worktree has no lw.sh — replicate it):
  `sy11a-unit-run <notify> <unit> --log … --track <unit> -- sy11a-slot
  worker -- dotnet run --project
  ~/Repository_v2/.worktrees/lean-worker/pinned/skills/lean-worker/launcher
  -c Release -- --task .lean-worker/inbox/<n>/task.md --profile <p> --name
  <n> --max-budget-usd <b> --timeout-minutes <t>` from the worktree;
  worker briefs follow the inbox pattern (`task.md` + report at the worktree
  inbox).
- Findings OUTSIDE an approved change → GitHub issue, label
  `needs-decision`; findings ON the change that block it → fix in the change.

## Carry facts (verbatim from 000806/night-stop)

- Env: full parallel suite aborts on this machine (#362) — one test project
  at a time worker-side; heavy-slot waits under load are queueing, not
  failure; gates/local-ci measure walls only on a quiet machine; Host.Tests
  `/tmp Disk quota exceeded` failures are environmental
  (`sy11a-tmp-clean.timer` hourly).
- Wake: `sy11a-uicheck-oc`/`sy11a-analyzers-git-oc` are not live in msg-relay
  (notify fail-logs, harmless) — judge workers BY FILES; wakes = pickup ticks
  (verify-only) + operator poke ("don't wait" standing).
- `rm -rf` is permission-denied on this session config; worktree removal uses
  `git worktree remove` (then delete the branch), which is allowed.
- No operator decisions pending on this path. #434 (Windows capture),
  #430/#440/#444 (budget), #448/#449 docs, MiniMax renewal stay
  operator-claimed.
