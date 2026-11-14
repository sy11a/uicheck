# Case 0001 — uicheck + acuui: spec

Status: written from [decision 0002](../../decisions/0002-build-design-b1-b14.md) (B1–B14), 2026-11-11. The
decision is the source; this spec says what to build and how it is checked. The plan is in [plan.md](plan.md).

## Goal

The agent checks a UI change on a stand with question-shaped commands. It gets one line per answer instead of
trees, bodies or full screenshots. A check that has been verified becomes a plain NUnit test that the operator
reviews. Target from the lab: the 7-step check (open, fill, save, save status plus one field, row count, stale
verdict, one element shot) costs about 300 chars of answers or fewer.

## Components

| Component | Content | Depends on |
|---|---|---|
| `Uicheck.Core` | CLI (System.CommandLine), host (B1, B14), output contract (B2), site profiles and state (B4), addressing (B5), the core commands (B6), net and stale (B7), journal (B8), skill install (B9) | Microsoft.Playwright |
| `Uicheck.Acuui` | `IHostLayer` implementation (`IHostLayer : ISiteLayer`, in `Uicheck.Core.Host`, carries the layer's commands; `ISiteLayer` has the resolver, the open URL, the build marker and the cache hints): `map`, `view.field` from `/ui/wrappers`, Modern UI build marker, cache hints | Core and Microsoft.Playwright; of Core the namespaces `Uicheck.Core.Host`, `.Sites` and `.Output`; `System.Text.Json.*` (the wrappers) and `System.IO.*` (the map's spill), as `architecture.yaml` lists |
| `uicheck` (exe) | Composes Core + the compiled-in layers | Core, Acuui |
| `Uicheck.Testing` (M2) | Runtime helpers for parked tests: one helper per journal step, the login state, baselines | Core, Acuui, Microsoft.Playwright.NUnit, NUnit |
| `Uicheck.Fixture` | ERP-shaped test site plus a fake `/ui/wrappers` (B12) | ASP.NET Core (in-box) |

## Behaviour

### Host (B1, B14)

- The first command for a site starts the host (same binary, host mode) and waits for its pipe or socket. Later
  commands connect to it.
- One host per site, guarded by a lock file in `<state>`. A lock held by a dead PID is taken over.
- One queue per host. A wait longer than 5 s answers `busy: <cmd> since <t>` with exit 4.
- `--session <name>` opens an isolated context with its own page, marks and journal.
- The host exits on its idle timeout (default 30 min, set in the profile) or on `uicheck stop`.
- When the browser crashes it restarts on the next command, and the answer reports the reopened URL and that the
  marks were lost.
- Pipe or socket access is owner-only: a Unix socket in a 0700 directory, and a named pipe with an ACL for the
  current user.

### Output (B2)

- One line per answer, at most 8,000 chars, with the cap enforced in the host for every command.
- A larger answer spills to `<state>/out/<session>/<seq>-<cmd>.<ext>`. The line gives the count, then the top
  items, then the path and `uicheck more <seq> --from N`.
- Exit codes: 0 ok, 1 check false, 2 usage, 3 site/host unavailable or login expired, 4 timeout or busy.
- Page text: in double quotes, cut to 80 chars per item, with a page-content marker. Never unquoted.

### Sites, state, login (B4)

- `sites.json` lives in user config. State lives in `%LOCALAPPDATA%\uicheck\<site>\` (Linux:
  `~/.local/state/uicheck/<site>/`). Any state path inside a git work tree is refused (exit 2).
- `uicheck login <site>` opens a headed browser; the operator signs in and the storage state is saved. No password
  is ever stored.
- Every command checks the profile's login probe. A failed probe answers `login expired: run uicheck login
  <site>` with exit 3.
- Storage state and traces are never printed or spilled, and their files are owner-only.

### Addressing (B5)

- Prefixes `role:`, `testid:`, `css:`, `ref:`. Bare text means `find`.
- `find <text>`: count, then at most 10 matches as (role, "name", ref).
- `tree <region> [--depth n]`: an aria snapshot of the region, depth 3 by default, within the cap. Refused without
  a region.
- Acuui: `View.Field` and `View[row].Field`, resolved through `/ui/wrappers/<ScreenID>` (cached per ScreenID and
  build) to the element id. When the id is missing it falls back to the field's label (`GetByLabel`, exact).

### Commands, M1 (B6, B7)

| Command | Answer (example) |
|---|---|
| `open <url\|ScreenID>` | `opened <url\|ScreenID> build=<b>` (the target as typed; a URL as the site shows it) |
| `map <ScreenID>` (acuui) | `SO301000: 12 views, 214 fields; top: Document(38) Transactions(61) ...` + spill |
| `get <addr>` / `set <addr> <value>` | `"value"` / `set Document.Description="lab check"` |
| `act <addr\|action>` | `clicked role:button[name="Save"]`; an action as typed: `act save` -> `clicked save` (the address as typed, never the concrete locator, which can hold page text) |
| `mark` | `mark 3` (resets net, errors and the journal step marker) |
| `net <glob> [json path]` | `1 match: POST /api/save 200 78,026 B status=Saved` |
| `errors` | `0 console, 0 page errors since mark 3` |
| `find <text>` | `2 matches: button "Save" e12; menuitem "Save & Close" e40` |
| `tree <region> [--depth n]` | aria snapshot within the cap, or a spill |
| `cache` | `build=b7 page=b6 stale=yes from_cache=yes transfer=0 delivery=cache` (+ acuui hints) |
| `shot <addr>` | `<path> 160x22 tokens=6` |
| `login`, `stop`, `more` | as above |

The stale verdict compares the profile's build marker (JS expression or meta tag) with a no-store fetch of the
server's build URL (a profile's `build.page` overrides the layer's marker; the layer's is used only when the profile
has none), plus the main bundle's Resource Timing (`transferSize`, `deliveryType`).

### Journal (B8)

- `<state>/journal/<session>.jsonl`: one line per command with the command, the resolved address (logical and
  concrete locator), the answer, the exit code and the UTC time. M1 writes it; M2 `park` reads it.

### Park (M2, B8)

- `park <session> --name X [--steps a-b] [--assert-tree n] [--assert-shot n]` writes one NUnit file into
  `<parkDir>/parked/pending/`. The journal is read from `<state>/journal/` only. A `parkDir` inside a git repo with
  any remote is refused, and nothing is ever pushed. The operator accepts a test by moving it (and its baseline
  files) to `parked/`.
- The file derives from `Uicheck.Testing.ParkedTest` and holds ONE helper call per journal step: `OpenAsync`,
  `SetAsync`, `ActAsync`, `ExpectGetAsync`, `ExpectNetAsync` with `NetExpect`, `ExpectFreshAsync`, `MarkAsync`,
  `ExpectTreeAsync`, `ExpectShotAsync`. Journal text reaches the source only as escaped string literals. A step that
  failed in the journal refuses the park.
- A helper replays its step with the page-level work of the host command and fails the test with the command's
  answer line. `mark` and `cache clear` are replayed as `MarkAsync()` when a `net` step follows; a `--steps` range
  whose first `net` cannot be reproduced is refused (`step <n> net needs the steps since the last mark`).
- Baselines live beside the test: `<Name>.step<n>.verified.png` (compared in-box, pixel by pixel) and
  `<Name>.step<n>.tree.verified.yml` (the aria snapshot of the region, compared for equality). A missing or
  differing baseline writes a `.received` file and fails; the operator accepts by renaming.
- The login state is passed to the test's browser context in memory and is never copied or named in a message. A
  state directory serves one site per test process, and a state whose cookies are all for another host is refused.

### Diff-shot and cache clear (M2, B6, B7)

- `diff-shot <a.png> <b.png> [--tolerance 0-255]` is a local command (no host): `diff=37 of 2880 1.28%
  size=120x24`, exit 1 on a difference. The PNG decoder is in-box (8-bit RGB or RGBA, not interlaced).
- `cache clear` clears the browser side only: the HTTP cache and, for the origin of the profile, cache storage and
  service workers; then the session gets a fresh context on the same URL. The login survives (carried in memory),
  and the clear counts as a `mark`. Answer: `cache cleared origin=<origin> context=new`.

### Package and template (M2, B11)

- `scripts/release.sh <version>` builds the zip and `Uicheck.Testing.<version>.nupkg` (Core and Acuui inside; exact
  dependencies on Microsoft.Playwright, Microsoft.Playwright.NUnit, NUnit) and writes one hash file over both;
  `scripts/verify-release.sh <hash file>` checks them. The zip ships `parked-template/`, the project a parkDir
  builds: it compiles `parked/*.cs` only and takes `Uicheck.Testing` from a local folder feed.

### Runs by screen (M3, B13)

- `run (--screens A,B | --all) [--site s] [--allow-stale] [--timeout-seconds 30-7200]` builds and runs the accepted
  parked tests of the site's `parkDir`, one `dotnet test` per category (a screen id for acuui; `--all` takes the
  categories found in `parked/*.cs`). It never writes the `parkDir`.
- First a stale check through the warm host, in the reserved session `run-check` (cleared first): per category the
  build of the page against the server's, bound to the category's page in the same request (`cache expect
  <target>`); the run lock is taken before it. Any stale category
  refuses the whole run before a build (exit 1, with the layer's hint); `--allow-stale` (only at a terminal) runs
  anyway with `fresh=allowed`; an unknown verdict runs with `fresh=unknown`.
- The parkDir is checked by an allow-list (the five template files, only the template's packages at exact pins,
  `parked/*.cs` only, no file MSBuild or the SDK would read implicitly) and copied - exactly the checked bytes - into
  a private run directory `<state>/runs/<id>/`, where the build runs with a cleaned environment and a private home;
  a locked restore from the copy's `nuget.config`.
- One answer line (B2): `<n> tests: <p> passed <f> failed <s> skipped screens=<k> fresh=yes|unknown|allowed <t>s:`
  then the items, failures first: `FAIL <screen> <Name> <d>s <quoted message> trace=<zip>`, `PASS ...`, `SKIP ...`,
  `NONE <screen>`; more than 10 spill. A category passes only when each of its parked tests has exactly one passed
  result. Exit 0 all passed, 1 a failure or stale, 2 usage, 3 a build failure, missing or incomplete results, 4 busy,
  a timeout or a stop.
- A failed test leaves a Playwright trace `<state>/runs/<id>/traces/<Name>.<Name>Async.zip` (0600); a trace holds the
  session's cookies, so it is never printed or opened by the agent. The live trace, the copy and the private home
  are deleted after the run; old runs are swept (the newest 5, at most 500 MB).
- One run per site at a time (`busy: run since <t>`); a signal stops the run and waits for its cleanup (`stopped:
  ...`); uicheck never kills a process it did not start. `run` needs Linux or Windows (Windows untested).
- The host's and the parked test's browsers launch without the desktop variables, so a shot recorded through the
  host and one taken in a run render alike.

### Skill (B9)

- `SKILL.md` stays under 1,500 tokens and holds the B9 rules. `uicheck skill install --claude|--opencode` writes it
  from embedded resources, with the acuui section when the layer is present.

## Boundaries and gates

- Core never references Acuui: sy11a-arch rule, plus a small-tier test that greps Core sources for `Acumatica`,
  `acuui` and `ScreenID`.
- Pins, lock file and signatures as in B10 and B12. No new package without a decision.
- Acumatica facts come from public docs only. The fake `/ui/wrappers` follows the documented shape.
- Opus review: the host and concurrency slice, and the sites, state and login slice.

Acuui's stale check uses the hashed per-screen bundle name, and its hint names Reset Caches on SM203510 (decision
0002, amendments). This repo's own tests use xUnit v3. Package signatures are checked by a gate script (amendments).

## Open

- Census numbers (may revise the M1 command set).
