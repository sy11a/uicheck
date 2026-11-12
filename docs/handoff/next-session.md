# Next session: handoff (2026-11-12, night)

## Position
- master is at `bf4a45e`: S7 merged (#31, closes #9). Gates at the merged head `9f88a1d`: build `-warnaserror`,
  `dotnet test` 492/492, `sy11a-arch check`, `verify-packages.sh`, `sy11a-test check --affected` (detached unit),
  all exit 0; Fable review mergeable, no MAJOR (evidence in the #31 comments).
- In work: branch `fix/s7-review-minors` (local, not pushed), uncommitted:
  - fix 2 (Opus): nine review minors in `src/Uicheck.Acuui` (brief and report: `.lean-worker/inbox/s7-fix2/`);
  - tests round 2 (Sonnet, `.lean-worker/inbox/s7-tests2/task.md`): the worker follows the fix and covers it. The
    solution does not build until it finishes. Its report lands in `.lean-worker/inbox/s7-tests2/launch.log`.
- Backlog issues filed: #32 (S5 minors), #33 (S6 minors), #34 (S7 review minors not in fix 2), #35 (flaky
  `HostLifecycleTests.Queue_WithNoWait_ABusyRequestAnswersBusyCode4Async`, fails under machine load).
- Operator rules of 2026-11-12 (in memory): the session is autonomous and never stops to wait - it takes its own
  recommendation, merges code PRs after the evidence, and at the context limit launches a successor session from
  this handoff. Opus writes production code (`code-opus`), Fable reviews, plans and researches (`review`,
  `plan-fable`, `research-fable`), tests stay on `code` (Sonnet).
- The machine is short of memory (other repositories' workers): background workers were stopped three times. One
  `dotnet` command at a time; restart a stopped worker when `free -m` shows about 4 GB available.

## Next step
1. `fix/s7-review-minors`: when the test worker reports (or restart it: profile `code`, `--write-scope "tests/**"`),
   run the gates (build, test, arch, verify-packages, sy11a-test affected in a detached unit), commit the fix and
   the tests, push, PR (`fix: ...`, refs #34), evidence comment, squash-merge. No further review round: these are
   review minors (the redirect/size items are covered by tests).
2. S8 (#10): delivery - skill, install commands, release zip. Plan first (`plan-fable`), then the parts
   (`code-opus`), tests (`code`).

## Open questions (operator; none blocks the next step)
- Plan/spec mismatches listed in the #31 body (GetByLabel vs role+name, `clicked save` vs `clicked #save`,
  `opened <id>` vs the URL, `IHostLayer`, moved types): accept, or change the spec text?
- The 7-step total through acuui is asserted <= 350 characters; the measured number was not captured.
- The census results may revise B6.
