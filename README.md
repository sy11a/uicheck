# sy11a_uicheck

Cheap UI checks by an agent, ending in deterministic C# tests.

- **`uicheck`** (core): a .NET tool on Microsoft.Playwright that answers narrow questions about a page in one line
  (a field value, a save status and one body field, a row count, a stale-cache verdict, one element screenshot)
  instead of handing the agent whole pages, trees or bodies. A verified check is parked as a plain C# test that
  re-runs without an agent. Works on any site; it never references Acumatica.
- **`acuui`** (layer, built first): the Acumatica Modern UI on top of the core: the screen field map from
  `/ui/wrappers/<ScreenID>`, fields by view and name, ScreenID test categories, server-cache checks.

Status: design done ([decision 0002](docs/decisions/0002-build-design-b1-b14.md), [case 0001](docs/cases/0001-uicheck/spec.md)); no code yet. Research and the decisions so far: `sy11a/sy11a_investigations`, `agent-ui-testing/`
(PR #34, #35) — see [decision 0001](docs/decisions/0001-investigation-decisions-u1-u6.md).
