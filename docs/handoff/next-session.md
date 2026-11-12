# Next session: handoff (2026-11-13)

## Position
- master is at `3b7aadd`. Merged in the last session (each with gates and evidence in the PR comments):
  - #31 S7 the acuui layer (closes #9), #37 its review hardening (closes #35, the flaky host test);
  - #38 S8 delivery: the agent skill, `skill install`, `install-browsers`, `scripts/release.sh` +
    `scripts/verify-release.sh` (closes #10). Gates at the merged head `e7d54cd`: build `-warnaserror`, `dotnet test`
    586/586, `sy11a-arch check`, `verify-packages.sh`, `sy11a-test check --affected` (detached unit), all exit 0.
    Fable review: 1 MAJOR (verify ran a zip whose hash failed) fixed and confirmed, mergeable.
- M1 exit number: the lab 7-step check through acuui takes 298 answer characters (961 on the core path); the test
  limit is 300 (`LabSevenStepAcuuiTests`).
- M1 is code-complete on this machine. Not done, the operator's: the Windows run (`uicheck.exe`, the named pipe,
  `install-browsers` on Windows, the large tier on the VM), and the tag + GitHub release (outward-facing; the zip is
  built by `scripts/release.sh <x.y.z>` on a clean tree and is not published).
- Backlog issues with deferred minors: #25 (S4), #32 (S5), #33 (S6), #34 (S7), #39 (S8).
- Operator rules of 2026-11-12 (in memory): the session is autonomous and never stops to wait - it takes its own
  recommendation, merges code PRs after the evidence, and at the context limit launches a successor session from
  this handoff. Opus writes production code (`code-opus`), Fable reviews, plans and researches (`review`,
  `plan-fable`, `research-fable`), tests are written by `code` (Sonnet).
- Worker notes: do not pass `--allow` to the launcher for a profile run (it replaced the profile's allow-list and
  blocked `dotnet`); workers cannot run `sy11a-arch check` or the release scripts - the session runs those. The
  machine is short of memory: one `dotnet` command at a time, restart a stopped worker when about 4 GB is available.

## Next step
1. M2 (#11) "park and visual": plan first (`plan-fable`; brief it like `.lean-worker/inbox/s8-plan/task.md`, read
   the spec and decision 0002 for the M2 rows), decide its open questions, then parts on `code-opus`, tests on
   `code`, full gates, PR, Fable review when it is security or concurrency work, merge.
2. Then M3 (#12) "runs by screen", the same way.
3. Between milestones, a fix slice of 5-8 items from one backlog issue (#39 or #34 first: security items).

## Open questions (operator; none blocks the next step)
- Tag `v0.1.0` and publish the GitHub release with the zip and its SHA-256? (Waits for the operator's word.)
- Plan/spec mismatches listed in the #31 body (GetByLabel vs role+name, `clicked save` vs `clicked #save`,
  `opened <id>` vs the URL, `IHostLayer`, moved types): accept, or change the spec text?
- The census results may revise B6.
