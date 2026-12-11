# Handoff — sy11a_uicheck, 2026-12-09 ~05:00 CET (#447 merged; #445 slice 1 built+reviewed, gates queued behind the nightly)

## Position

master = **d0261b6** (`docs: the candidates table answers the config commands - the
reference section and the README row (#447)`), clean, == origin/master. `docs/handoff/`
untracked, never commit it. Worktree `~/Repository_v2/.worktrees/sy11a_uicheck/s2-frame`
on branch `feature/layer-follows-frame` holds the #445 slice 1 (17 files, +649/-215,
uncommitted). **The heavy slot is held by the nightly** (`sy11a-nightly.service`, since
03:38, waiting-for-memory) — the slice's final gate chain is queued detached
(`.lean-worker/gates/s2-frame-final/chain.sh`, pid 3391981; summary.txt gets one line
per gate + `ALL DONE`). The chain's slot waiter has a ~7200 s give-up bound (started
~04:52) — if the summary never grows past `build`, requeue the chain.

## What landed this session

1. **PR #447 merged (squash)** — the interrupted docs leg of #446, finished from the
   abandoned `cand-docs` worktree (draft found uncommitted there; worktree + branch
   removed after the merge; its 380 K run store copied into the main `.lean-worker/runs/`).
   Review rounds on glm-5.3-flash (relay suspended tonight per the operator's
   2026-12-08 night word): r3 NIT "when it does", r4 NIT environment sentence + the
   broken-sites.json exit-3 fact, r5 NIT README pipes `\|`, r6 MINOR "why `miss` does
   not hold" + NIT reflow to §10 width, r7 **CLEAN**. Four fix commits, 0202f56..1655fc1
   squashed into d0261b6.
2. **#448 filed** (needs-decision): §1 says a broken sites.json stops every command with
   exit 2, but login/candidates answer its error with exit 3 (SiteConfig.Find refusal vs
   Program.cs Load). Pre-existing, outside #447.
3. **#449 filed** (needs-decision): README line 96 `stale=yes|no` unescaped pipes in a
   GFM table cell (pre-existing; the same flaw fixed on the new row in #447).

## What is running / staged now: #445 slice 1 (the #268 S2 prerequisite)

The operator's #445 spike (`decision:do`, `triage:now`, items 1-3 first). Master survey
changed the plan: `press` (item 3) **already exists** on master (reference §5 — full
keys, focus naming, frames, plan steps); frames core S1 exists (§7). The real gap:
the site layer reads the top document only (§7 known limit). So:

- **Slice 1 (this branch)** — acuui registers `FrameSelector("main")` → `iframe#main`;
  the layer's reads (marker/build scan, ready wait, cache, resolve, hidden/labeled)
  follow the tab's current frame via six new `IFrame`-taking default methods on
  `ISiteLayer` (page-fallback bodies); layer answers read in a non-top frame carry
  ` (in frame main)` (byte-for-byte unchanged on top); gone/cross-origin/document-swap
  seals at every layer call site (find labeled+hidden, resolve, press-ready, cache both
  paths, the parked cache step).
- Train so far (all workers; MiniMax down tonight — "no active token plan (2062)" —
  GLM wrote, per the standing fallback): code round (45 min timeout hit, resumed via
  `--continue-from`) → tests round (shell page `/__frames/shell/<screenId>` in the
  fixture; 1220 Acuui + 5434 Core + build green; Browser 797/798 **exposing a real
  defect**: cache answered a gone frame's verdict) → fix1 (`frame gone: cache`, exit 1;
  CacheCommand + ParkedTest) → tests2 (exact pins; 798 Browser, 73 Replay) → review r1
  (1 MINOR seal gaps + 2 NIT) → fix2 (seal labeled+resolve, refusal word unified) →
  review r2 (hidden-read half still open) → fix3 (seal hidden) → review r3 (1 MINOR
  ready-wait unsealed ×3 spots + NIT widget note + NIT docs-line) → fix4 (timeout mid-
  gates, resume also stalled on the busy slot — edits had landed) → **review r4
  (1 NIT rename, otherwise CLEAN)** → fix5 (rename, no-gates round, applied).
- **Remaining for slice 1**: the queued gates (build, arch, packages, Core, Browser,
  Acuui, Parked.Replay, syt small/medium) → then commit (writer left the tree
  uncommitted) → push → PR `feat: the site layer follows the current frame of the tab`
  → merge (squash) → remove worktree + branch (worktree run store → copy to main
  `.lean-worker/runs/` first, as with cand-docs).

## Next steps after slice 1 merges

1. **Slice 2** — `open --shell` (#445 item 1): profile key `openShell: false` +
   per-command flag; the acuui open leaves `Main?ScreenId=` unrewritten; answer ends
   `; opened the shell, screen in frame main`; the shell auto-frames `main` for layer
   reads (slice 1 makes this possible). Chrome addressed in the top document.
2. **Slice 3** — `menu '<a > b > c>'` (#445 item 2): generic core command (click →
   hover → keyboard fallback, visible name trimmed case-insensitive), answers
   `menu path ok (n)` / `menu stopped at "<name>" (k of n), items: ...`; fixture menus.
3. **Text PR** — reference §7 known-limits line (r3's NIT 2: still says "main frame
   only"), §10/open sections for `open --shell` and `menu`, README rows, exit-code
   table rows if needed. (Code and text never share a PR.)
4. **#434 Phase 2 / #435 / #436 / the #430-#440-#444 budget decision** — unchanged
   from the 2026-12-08 15:50 handoff.

## Mechanics that worked (keep)

- `lwt.sh <worktree> <name> <profile> <budget> <timeout> - [extra]` — but the worktree
  needs `.lean-worker/profiles.json` + `project.md` copied in first (the launcher
  refuses without them); the inbox task must exist in the MAIN tree inbox.
- `--continue-from <run-dir>` resumes a timed-out worker cleanly (used twice).
- Review rounds tonight: `review` profile + `--model zai-coding-plan/glm-5.3-flash`
  (the relay is suspended; MiniMax is down — GLM writes and reviews this train).
- glm writer rounds that run gates need **>45 min**; two rounds died at the 45-min cap
  with edits landed and gates half-run. For code rounds that run two test projects,
  budget 60 min; for no-gates rounds 20 min is plenty.
- A tests worker that finds a production defect leaves the failing test in and says so
  — the writer then fixes to the test. This worked (cache gone-frame defect).

## Cautions (unchanged + tonight's)

- Full parallel test suite aborts (#362) — the queued chain runs projects one at a
  time; keep it that way.
- The nightly holds the heavy slots when memory is tight; do not preempt it. The
  stall-check timer (`sy11a-slot-stall.timer`) watches the holders.
- `rm -rf`, `git push --force`, `git reset --hard` are deny-listed.
- Spend this session ≈ **$3-4** so far (glm code rounds ×7, sonnet tests ×2, glm
  reviews ×7, all on zai/subscription — no relay use tonight).
