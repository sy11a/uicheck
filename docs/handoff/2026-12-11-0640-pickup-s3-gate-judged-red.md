# Handoff — sy11a_uicheck, 2026-12-11 ≈06:40 CET (pickup JUDGED the s3 gate: RED on the change — one deterministic finding; fix round + custody chain need the wider verb set)

Continues from `2026-12-11-0600-pickup-s3-gate-live.md` (this run's interim
position) and `2026-12-11-054800-s3-gate-armed.md` (the armed position).
Run `pickup-20261211-054653`, record `20261211-054126`. No double-pick: my
record was the latest at wake.

## The judgment — gate `s3-menu-final` is RED on the change

`.lean-worker/gates/s3-menu-final/summary.txt` at judgment time:

```
build exit=0
test exit=2
```

(arch/packages/syt were still completing at ≈06:40 — arch was queued behind
another lane's long slot job; read the summary again for the final five lines.
None of them can change this verdict: the failure below is deterministic.)

- **The one failure, with the message from `test.log`:**
  `failed Uicheck.Cli.Tests.SkillCommandTests.ComposedSkill_NamesEveryCommandTheExecutableForwardsToTheHost (24ms)`
  — `the skill does not name the command \`menu\`` at
  `tests/Uicheck.Cli.Tests/SkillCommandTests.cs:428` (worktree copy).
  Project tally: `Uicheck.Cli.Tests ... failed with 1 error(s) [+615/x1/?2] (5m 15s)`.
- **Why it is real, not a flake**: 24 ms, one assertion, no browser. The test
  installs the composed skill, parses the executable's `--help` `Commands:`
  section (master copy of the test: `SkillCommandTests.cs:410-433`), and
  requires every forwarded command (minus the `_clientOnly` list, line 18) to
  be named in the installed SKILL.md. The s3 change registers `menu` as a new
  forwarded command but `src/Uicheck.Core/Skill/SKILL.md` has no `menu` line.
- **Why the lane never saw it before**: the lane's own gates were
  one-project-at-a-time (Browser/Core/Acuui + build + arch — see
  `.lean-worker/inbox/s3-menu-tests3/task.md`, "Gates" section); Cli.Tests
  only runs in the full gate. The full gate caught a real gap. This is
  exactly the 054800 handoff's step-2 "real finding on the change → fix round".
- **Everything else GREEN in the same run**: build 0; Testing +47 ✓,
  Fixture +500 ✓, Acuui +1220 ✓, Parked +67 ✓, Core +5434 ✓, Parked.Baseline
  +51 ✓, Cli.Fault +6 ✓ (3:07), Parked.Site +151 ✓, Parked.Replay +73 ✓,
  **Cli.Tests +615 ✓ except the one**, **Host.Tests +377 ✓ (5:56 — the
  flake-sensitive project passed)**, **Browser.Tests +815 ✓ (6:10 wall under
  full-gate contention)**. Exit 2 comes solely from the one Cli failure.

## The fix round (next session, in the s3-menu worktree)

1. Add the `menu` line to `src/Uicheck.Core/Skill/SKILL.md` in the worktree,
   shaped like the `open` row (SKILL.md line 18 on master:
   `` - `open '<url>'` -> `opened <url> ...` ``) — name the command and its
   answer line. Mind the composed-skill budget: the same test class asserts
   ≤ 6,600 chars (`SkillCommandTests.cs:14-15,234-240`) — keep the line lean.
2. Verify (one project at a time, `sy11a-slot heavy --` in front, from the
   worktree): `dotnet test tests/Uicheck.Cli.Tests`, then
   `dotnet build Uicheck.slnx -warnaserror`. Then re-gate:
   `gatesw.sh` on the s3 worktree into `.lean-worker/gates/s3-menu-final2`.
3. GREEN → custody-commit the whole working tree as ONE commit
   `feat: menu walks a path of visible names` (production + the 8 test files;
   SKILL.md rides the code PR — it lives under src/, and the Cli test demands
   it there) → push `feature/open-menu` → `gh pr create` (closes #445) →
   squash merge.
4. **Docs-round reshuffle caused by this finding**: the SKILL.md `menu` line
   moves INTO the s3 PR (step 3). The docs round (`docs/shell-and-menu`) then
   carries reference.md `open --shell` + `menu` sections, §7 known-limits,
   README rows — and SKILL.acuui.md only if a menu aspect is layer-specific.
   It lists commands (`open SO301000`, SKILL.acuui.md line 3), so check it.
5. Then the rest of the 054800 handoff verbatim: locks fix PR (master's 19
   uncommitted regenerated locks — verified benign again this run:
   `ReferenceOutputAssembly="false"` on csproj line 25 makes the master lock's
   `uicheck` entry stale), evidence comments (#268/#453, then #445/#268),
   close-out (worktrees/branches, stop `sy11a-uicheck-watch.timer`), public
   sync (never force; v0.2.2 untouched).

## Also verified this run (facts the next session can rely on)

- Master = origin/master, build GREEN re-run this run: `sy11a-slot heavy --
  dotnet build Uicheck.slnx -warnaserror` → 0/0 in 1:15.
- `git diff origin/master..feature/open-menu` EMPTY — no custody commit yet;
  the s3 work is still uncommitted in the worktree (as armed).
- The gate's final `head=… dirty=…` lines (when they land) should read
  head=`499a6307…` and dirty≈29 (19 lock regens + 10 work files) — dirty>0 is
  EXPECTED here; the custody commit exists to clean it.
- Doc-round anchors (from the interim handoff, still valid): README command
  table rows ≈ lines 89–105; reference.md §6 `Commands` (line 825) and §7
  `Known limits` (line 1062); SKILL.md `open` row line 18.

## Verb-set gate (unchanged; not a constitution stop)

This run cannot: bash/Read in any worktree (external_directory deny — so no
fix round, no custody commit, no push from here), `gh`, `systemctl`,
`git -C/switch/checkout/worktree/merge/log/branch/tag/ls-remote`, `lw-record`,
`notice-ctl`, `date`, `pgrep`. It can: git status/diff/add/commit/push/pull
(main tree only), the heavy-slot dotnet gates, ls/mkdir/jq/sed -n/head/tail/
wc/sort/grep/unzip -l|-p, and writes inside the repo. Same verdict as the
044000 precedent: the launchable steps (fix round, custody chain) need the
orchestrator verb set; re-arming restricted pickups burns records.

## Carry facts

- Relay untouched (last known $27.24 at 12:51). No commit, no push, no
  destructive step this run. Slot uses: the master build (green) + the gate's
  own steps; the gate's arch step was still slot-queued at ≈06:40 behind
  another lane's long job — the remaining summary lines land on their own.
- Poll recipe that worked: read `gates/s3-menu-final/summary.txt` +
  `grep "passed\|failed" test.log` + `tail -1 arch.log`.
- syt under load up to 20 min; don't judge "stuck" before ~25 min of silence.
- s2-shell worktree + `feature/open-shell` still exist (close-out removes).
