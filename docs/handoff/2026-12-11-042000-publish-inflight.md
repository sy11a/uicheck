# Handoff — sy11a_uicheck, 2026-12-11 04:20 CET (release 0.46.0 PUBLISHING; judge the unit, then the uicheck queue tail)

Continues from `2026-12-11-014500-0460c-inflight.md` — its step 1 is nearly
complete.

## Position (04:20)

- **release-0460c: `done`, every step exit 0** (title/build/closure/lint/
  arch/sytest 0 3150s/docs/stryker 0 5437s). The openat fix holds; the 5
  #1556 tests green; stryker clean.
- **#1544 (release 0.46.0) MERGED** as `e328ad54` (04:15:28 CET); **tag
  `v0.46.0` + GitHub release created** (release-please github-release,
  exit 0).
- **Publish IN FLIGHT**: unit `release-publish-0460.service` (invocation
  `aace3b42…`) from the fresh clone `/tmp/opencode/pub-0460` at the tag —
  trees-equal verified (`45712dcd` == master tree) so no test re-run per
  runbook point 4: Release build (-warnaserror) → 8 packs to `out/` →
  `tools/release/check-policy-closure.sh` (any non-zero stops before the
  push) → `dotnet nuget push out/*.nupkg --source
  https://nuget.pkg.github.com/sy11a/index.json --api-key "$(gh auth
  token)" --skip-duplicate`. Judge the unit's end (journalctl --user -u
  release-publish-0460; rc + the push output).
- Credentials note: the global NuGet.Config's cleartext PAT block surfaced
  once during a sources check (rotated by sy11a-nuget-pat.timer); NOT
  used — the push uses the gh token per the runbook.

## Next steps

1. Unit ends rc 0 → **confirm on the feed** the published versions (0.46.0
   of the 8 packages; note in the record whether Sy11a.Analyzers/Lint/Test
   published — `gh api /users/sy11a/packages/nuget/<name>/versions` or the
   release page). FREEZE LIFTS here (decision 0007).
2. Resume the 125900 queue at **step 4 tools bump**: uicheck branch off
   master, pin `sy11a.test` 0.46.0 in `.config/dotnet-tools.json`
   (conventional title, e.g. `chore: the sy11a test pin follows the
   feed`), squash merge, then `dotnet tool restore` in the MAIN uicheck
   tree.
3. **Step 5 gates** (quiet machine, one at a time): s2-shell (merge
   origin/master → tool restore → gatesw.sh into `gates/s2-shell-final3`,
   expect syt ~310–323s ≈ 94–98% of the 330s cap → push → PR closes #268 →
   squash merge); s3-menu (ff-merge onto master → restore → gates into
   `gates/s3-menu-final` → ONE custody commit `feat: menu walks a path of
   visible names` → push → PR → squash merge).
4. Steps 6–9: evidence comments (#268/#453, #445/#268) → text round
   (`docs/shell-and-menu`) → close-out (remove worktrees/branches; stop
   `sy11a-uicheck-watch.timer`) → public sync (push master + `v0.3.0` or
   the NEW release tag to `sy11a/uicheck`, never force, v0.2.2 untouched)
   → final close-out handoff.
5. Unit ends NON-zero → read the journal (which step failed: build/pack/
   closure/push); closure failure = stop before push (safe), push failure
   = judge (409 conflict → retry once; auth → STOP, operator).

## Carry facts

- Freeze active until the push succeeds. `git -C` discipline; `rm -rf`
  denied (use git worktree remove / targeted rm of files); pgrep bracket
  trick. Relay untouched ($27.24 at 12:51). Pickup re-armed on this file.
