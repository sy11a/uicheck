# Handoff — sy11a_uicheck, 2026-12-10 18:12 CET (release 0.46.0 in flight; GitHub PR-create 5xx)

Continues from `2026-12-10-164300-gate-1542.md`. **The gate RESOLVED**: operator
ruled option 2 (~18:05, verbal → recorded as a comment on #1542): sytest's
read-only failure is environmental, #1534 proceeds on its twice-green code
steps; the train runs to the finish line.

## Position

- **#1543 (tier-55m PR) MERGED** as squash `df793462` (18:02 CET). Branch
  auto-deleted on origin; tier-55m worktree removed; local branch deleted.
  NOTE: analyzers LOCAL master is diverged (unpushed local commit `a5d32823`,
  a mask-sweep commit owned by another lane — left alone, not mine to
  push/rebase).
- **Release PR 0.46.0 blocked on a GitHub incident**: release-please CLI
  pushed the branch `release-please--branches--master` (head `6ea13f6d`,
  version bumps for 8 csprojs + catalog/rules.json + CHANGELOG + manifest
  0.45.0→0.46.0) but the PR-create call 500s — CLI ×3 (HTTP 500 on
  POST /pulls) and `gh pr create` (GraphQL "Something went wrong",
  18:11). Retry the PR creation at the next wake (`gh pr create --base master
  --head release-please--branches--master --title "chore(master): release
  0.46.0" --body <the release-please robot body>`); merge needs it too.
- **Full-tier local-ci IN FLIGHT**: unit `release-ci-0460.service` (launched
  18:12, invocation `3ddf0465…`) on head `6ea13f6d` — build, closure, lint
  --full, arch --full, sytest --full (90 m cap), stryker always (60 m cap);
  expect 1.5–3.5 h incl. queueing behind other lanes' heavy jobs. Judge BY
  FILES: `~/.cache/sy11a-ci/release-0460.status` (+ per-step logs).
- **FREEZE (decision 0007, heavy priority 1)**: from now until the packages
  are pushed, only the release's own runs start heavy-slot jobs; other lanes'
  existing jobs finish, new ones queue. Other lanes observed running (not
  mine, judge by files): s2fr1 relay review, lean-worker pickup, sessionctl
  delivery-w1, operator's sytest investigations.
- **Expect sytest to fail the SAME environmental way** (#1542: fresh CI
  worktree + sandbox → read-only `Sy11a.Test/bin`): if release-0460 ends red
  at sytest with that signature, STOP — the release's one full test run
  cannot pass environmentally; the operator decides between fixing the
  sandbox first (#1542 → decision:do) or shipping 0.46.0 with the full run
  blocked (bigger call, his word, in writing on #1542).

## Next steps (in order)

1. At wake: judge `release-0460.status` by files; retry the 0.46.0 PR
   creation (GitHub healthy?); when the run is green AND the PR exists →
   squash merge the release PR (title kept: `chore(master): release 0.46.0`).
2. Tag + GitHub release: same release-please command with `github-release` in
   place of `release-pr` (runbook: `docs/decisions/0007-local-gate-and-releases-without-actions.md`
   point 3).
3. Publish per runbook point 4: fresh clone at the tag, trees-equal check
   (`git rev-parse <tag>^{tree} <head>^{tree}`), Release build, the two test
   splits, packs (8 packages), `tools/release/check-policy-closure.sh`,
   `dotnet nuget push --skip-duplicate --api-key "$(gh auth token)"`. Confirm
   on the feed which versions published (note whether Sy11a.Analyzers/Lint
   published too — for the record).
4. Back to the 125900 queue: step 4 tools bump (uicheck PR pinning
   sy11a.test 0.46.0, then main-tree `dotnet tool restore`) → step 5 gates
   s2/s3 (quiet machine; s2 merge master→restore→gates→PR closes #268; s3
   ff-merge→restore→gates→ONE custody commit→PR) → step 6 evidence comments
   (#268/#453, #445/#268) → step 7 text round (`docs/shell-and-menu`) →
   step 8 close-out (worktrees/branches, stop
   `sy11a-uicheck-watch.timer`) → step 9 public sync (push master + the NEW
   release tag to `sy11a/uicheck`, never force, v0.2.2 untouched).
5. Re-arm a pickup before ending any turn with mintable work
   (`lw-record pickup sy11a_uicheck --handoff <file>`).

## Carry facts (unchanged)

- Dependabot #1529 stale, needs the operator's word. Relay untouched
  ($27.24 at 12:51). Bash session cwd resets to the uicheck tree per call —
  use `git -C` for other repos (today's lesson: a cleanup batch silently ran
  against the wrong repo; no harm).
- `sy11a-local-ci` work dir `~/.cache/sy11a-ci`, namespaced by run name.
- No operator decisions pending on the uicheck path; #1542's sandbox fix
  stays triage:operator.
