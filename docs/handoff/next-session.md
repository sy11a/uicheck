# Handoff: sy11a_uicheck (2026-11-19 late evening; operator's triage done, nothing approved open)

## Position
- master `441e67b`. Operator 2026-11-19: "close what not important, fix that important; focus: lower token spend on
  uicheck and better Acumatica operation through the browser".
  - Closed not planned: #163 #164 #165 #170.
  - Merged: #182 (#178 `expect` numbers are JSON numbers; #179 acuui skill: a given step runs with its address as
    written), #183 (#177 test sweep of stale `/tmp/uct-*`), #184 (#162 `open` retries one failed navigation after
    2 s; Browser suite 331/331).
- Open `decision:do`: only #121 (its work is done; the operator may close it).
- VM promto-twin: other sessions use it; not this session's to stop.

## Next step
1. Nothing approved is open: check `gh issue list --label decision:do --state open` and take any new one.
2. Measuring the three fixes on the real site (agent-plan R1-R4 rerun) is the operator's call; recipe in
   `git show 3bded23:docs/handoff/next-session.md`.

## Open questions
- #139: Q3, Q4, Q7, Q8; spec 9 "keep only what paid off" (plan-run pays off, agent-plan only on tokens).
- Lab runs put a NuGet `packages/` copy into `<stateDir>/packages` on the tmpfs (`RunEnvironment.cs:106,206`);
  moving it needs a production change (not filed; operator's call).
- VM boot rule 9 GiB vs the 6 GB VM (operator's call).
