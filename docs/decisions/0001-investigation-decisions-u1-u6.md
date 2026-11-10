# 0001 — The operator's decisions U1–U6 (investigation)

- **Date:** 2026-11-10
- **Status:** accepted
- **Source:** `sy11a/sy11a_investigations` `agent-ui-testing/decisions.md` (PR #34, #35), copied below. The research
  behind them: `agent-ui-testing/article.md` (proposal §9), `lab.md`, `notes/a-e`.

## Context

Manual checks of UI changes on the stand are the operator's bottleneck: agent-driven Playwright at work cost many
tokens, with no control over the cost. The lab measured one 7-step check: a question-shaped probe answered it in
~64 tokens, general browser tools in ~850-44,500, and one full page tree costs 22k-39k. The operator's own tests are
personal and local (QA writes the team's tests separately); .NET first, Node only where it clearly pays.

## Decision

| # | Question | Decision |
|---|---|---|
| U1 | Session model | A separate automation profile (dedicated Chrome for Testing profile, login saved once to a storage-state file outside any repo). No attaching to the operator's own browser. |
| U2 | Home of the probe | A new private repo (not inside acutools). |
| U3 | UI scope | Modern UI only. |
| U4 | Visual checks | Verify.Playwright accepted (pinned; single maintainer noted). |
| U5 | P0 first | The operator runs the census at work first (`agent-ui-testing/census/`); P1 is shaped by its numbers. |
| U6 | Scope and name | One tool for Acumatica and for the operator's own sites. Private repo `sy11a/sy11a_uicheck`: a general core `uicheck` (open, get/set, act, net, cache, shot, park) that never references Acumatica, plus the Acumatica layer `acuui` (screen map from `/ui/wrappers`, fields by name, ScreenID categories, server-cache checks), built first. |

Amendment to U6 (operator, 2026-11-10): the repository was created the same day so the build grilling can start
before the census numbers arrive; questions that depend on them stay open until then.

## Consequences

- The build grilling (decision 0002) settles the design; the spec and plan follow as case 0001.
- Open from the investigation: where parked tests live (article §11 Q5).
