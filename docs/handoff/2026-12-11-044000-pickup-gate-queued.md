# Handoff — sy11a_uicheck, 2026-12-11 ~04:40 CET (pickup: s2 gate STILL QUEUED behind the nightly's test step; cap likely expires before the slot frees — re-arm/judge after, custody chain needs orchestrator verbs)

Continues from `2026-12-11-043500-s2-gate-armed.md`. Its armed gate
(`s2-gate-final3`) had NOT run at this wake — judged **queued, not started**,
with fresh timing evidence that changes the plan: the quiet-wait cap
(120 m from 04:33 → ~06:33) probably fires BEFORE the heavy slot frees
(~06:38 if the nightly test takes its usual ~2 h). Branches below.

## Pickup verification (run 20261211-043621, record 20261211-042904; by files, 04:36–04:40)

- Main tree: `master` = `origin/master` = `164183a` (read from refs), clean
  except the conventional untracked `.opencode/` + `docs/handoff/`.
- Worktrees (from `.git/worktrees/`): `s2-shell` =
  `~/.worktrees/sy11a_uicheck/s2-shell` on `feature/open-shell` = `94d6628`
  (local-only; origin has only `master` + `chore/*`), its
  `.config/dotnet-tools.json` pins sy11a.lint/arch/test **0.46.0** — the
  bumped-master merge is in. `s3-menu` on `feature/open-menu` = `2a5dda5`
  (pre-bump base — the correct ff-merge-onto-master starting shape).
- `gates/s2-shell-final3`: does NOT exist (gate not started).
- Nightly (logs `~/.cache/sy11a-nightly/logs/sy11a_guardrails/`, today
  `2026-12-11T0336Z`): lint check **clean** (build 29.7 s, done ~04:38),
  then the nightly TEST step holds the slot EXCLUSIVE (its log:
  "all heavy slots acquired"; also the `sy11a-heavy.lock.holder` at
  04:36:22 during the lint tail). History: Dec 8 test 07:23→09:22 (~2 h),
  Dec 9 longer (RAM-wait inside acquisition), Dec 7 only ~6 m — duration
  varies with memory contention. Slot frees somewhere ~04:45–06:40.
- Gate arithmetic: cap 120 m from 04:33 = expiry ~06:33. If the test ends
  in short order the gate still gets the slot; in the ~2 h shape it
  expires unrun.

## Branches for the next capable wake

- **A (gate ran)**: judge `gates/s2-shell-final3/summary.txt`: GREEN = all
  five `exit=0` lines (build/test/arch/packages/syt) AND
  `head=94d66281c8fa13a19df0037948f0cb8802d5c515` AND `dirty=0`. Expected
  syt ~310–323 s ≈ 94–98 % of the 330 s cap. Red → fix round per the
  125900 shapes.
- **B (cap expired unrun)**: re-run the gate once the slot is free —
  `gatesw.sh` on the s2-shell worktree into `gates/s2-shell-final3`
  (same shape as `s2-shell-final2`) — then judge as in A.
- Then the custody chain verbatim from the 043500 handoff: push
  `feature/open-shell` → `gh pr create` (closes #268) → squash merge →
  s3-menu (ff-merge onto master → restore → gates `s3-menu-final` → ONE
  custody commit `feat: menu walks a path of visible names` → push → PR →
  squash merge) → steps 6–9 (evidence comments #268/#453, #445/#268 → text
  round `docs/shell-and-menu` → close-out incl. stopping
  `sy11a-uicheck-watch.timer` → public sync: push master + the new release
  tag to `sy11a/uicheck`, never force, v0.2.2 untouched) → final handoff.

## Verb-set gate (probed LIVE this round; 14:27/14:28/14:40 precedent)

The custody chain above is NOT executable from this pickup's set:

- External-workdir bash: DENIED (`pwd` probe in the s2-shell worktree →
  `external_directory` ask → headless deny). So no git in ANY worktree: no
  push of `open-shell`, no s3 ff-merge, no custody commit there.
- Allowlist (from denial output) carries only: git
  status/diff/add/commit/push/pull (cwd = main tree only; master commits
  forbidden anyway), ls/mkdir/pwd/jq/`sed -n`/head/tail/wc/sort/grep/
  `unzip -l|-p`, `sy11a-slot heavy -- dotnet …`, the dotnet-lock.sh
  patterns. Absent: `gh`, `systemctl`, `pgrep`, `date`, `lw-record`
  (no mint, no stop-gate board write), `notice-ctl`, `git -C`, `git
  merge/switch/worktree/log`.
- So: no custody action, no mint, no PR/merge from here; this handoff file
  is the position record. The next round MUST run with the orchestrator
  verb set (the 04:24 session and earlier orchestrating sessions had them);
  re-arming restricted pickups only burns records. Not a constitution
  stop-gate: no operator decision pending, lane healthy and armed — the
  launchable step simply needs the wider verb set (and, in branch B, a
  post-~06:33 wake).

## Carry facts

- Relay untouched (last known $27.24 at 12:51 — not re-verified this run).
- pgrep bracket trick; `rm -rf` denied; nuget.config cleartext PAT note in
  042000; `git -C` discipline (bash cwd resets per call in capable sets).
- s2-shell worktree: branch ready, pins 0.46.0 — nothing to fix there; the
  ONLY outstanding evidence is the gate run itself.
