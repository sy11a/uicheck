# Handoff — sy11a_uicheck

## Position (2026-11-10)

Repository created (private, Actions off, squash merges only). On master: README, AGENTS.md, decision 0001 (U1-U6
from the investigation). No code, no spec yet. The census numbers from work have not arrived.

## Next step: grill the build with the operator

Use the `grilling` skill, one question at a time, a recommendation with each. Read first: decision 0001 and, in
`/home/admin/Repository_v2/sy11a_investigations/agent-ui-testing/`, `article.md` §4-§9 and `lab.md` (read-only).
Record the answers as decision 0002 (B1..Bn), then write case 0001 (spec + plan, milestones) and file the milestones
as issues. Questions marked (census) can be asked, but their answer may be revised when the census arrives.

Agenda (order is a suggestion):

1. **Process model.** A warm browser held by a small local host process that commands talk to, vs each command
   launching Playwright and re-attaching to a persistent context. Latency per command vs moving parts. Windows first.
2. **Output contract.** One line per answer within ~2,000 tokens (D1 of agent-tool-output); larger output spilled
   to files with deterministic names; exit codes; counts first, then top items, then an expand command.
3. **Core / layer boundary.** How `acuui` plugs into `uicheck` (separate assembly and command set, an extension
   interface, a per-site profile), and how "the core never references Acumatica" is enforced (sy11a-arch rule).
4. **Sites and login.** Site profiles (base URL, profile dir, storage state path outside any repo), login refresh
   when the state expires, where secrets never go.
5. **Addressing.** Core: role+name, test id, CSS; `find <text>` and `tree <region> --depth n` budgets. `acuui`:
   `view.field` from `/ui/wrappers/<ScreenID>`, and how that maps to Modern UI DOM.
6. **Command set for M1** (census). Which of open, get/set, act, net, errors, find, tree, cache, shot, diff-shot,
   journal come first.
7. **Network and cache.** `net <glob> [json path]`; the generic stale verdict (page build vs server build,
   transferSize 0, deliveryType cache); `acuui` server-side cache hints.
8. **Journal and park.** Journal format; `park` output: test framework (NUnit recommended), aria snapshots,
   Verify for chosen elements, `[Category(ScreenID)]`; **where parked tests live** (investigation Q5 still open:
   a local repo next to the work tree, never pushed to the work remote?); the operator's review step.
9. **Agent delivery.** CLI plus a skill file (no MCP); the skill's rules (never the whole tree, one body field,
   element-only shots); use from Claude Code at work and from lean-worker/opencode here.
10. **Trust and pinning.** Microsoft.Playwright exact pin, signature check, browser download location, lock file;
    Verify.Playwright pin; no other dependencies without a decision. Page text as untrusted input in answers.
11. **Shipping to work.** How the tool reaches the work machine (built from this repo there, a release zip, a
    private feed) given that nothing flows back.
12. **Testing this repo.** The lab fixture site (port from `agent-ui-testing/lab/fixture/`) as the test stand on
    Linux; Windows checks on the test VM; sy11a gates (analyzers, arch, test tiers) like agentdesk.
13. **Test graph (P3), scope only.** Whether acutools change -> screens -> filtered runs is in this repo or in
    acutools, and when.

## Open questions (operator)

- Census results from work (`dotnet run .\census.cs -- --out census.md`).
