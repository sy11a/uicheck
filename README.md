# uicheck

Cheap UI checks by an agent, ending in deterministic C# tests.

`uicheck` is a .NET tool on Microsoft.Playwright. An agent asks it one narrow question about a page per command
(a field value, a save status and one body field, a row count, a stale-cache verdict, one element screenshot) and
gets one line back, instead of whole pages, trees or bodies. A verified check is parked as a plain NUnit test that
re-runs without an agent.

It is the goldfish of an orchestrator: no model inside and no memory between runs. The orchestrator (an external
session that knows the scenario and the app's code) compiles a plan, and `uicheck plan run` executes it with zero model
tokens and answers in one summary line. Its only memory is data the orchestrator writes and reads: result files, asks
and their answers ([reference](docs/reference.md)).

- **Core** (`Uicheck.Core`): works on any site — pages, frames, dialogs, menus; it never references Acumatica.
- **`acuui` layer** (`Uicheck.Acuui`): the Acumatica Modern UI on top of the core: screens by ScreenID, the field
  map from `/ui/wrappers/<ScreenID>`, fields by `View.Field`, server-cache checks, and the app shell
  (`open --shell`).
- **`Uicheck.Testing`**: the NuGet package that parked tests build on.

Status: v0.5.0. `uicheck menu 'File > Recent > Budget'` walks a path of visible menu items to its leaf; on acuui
`open --shell SO301000` opens the app shell with the screen in its `main` frame; `uicheck dialog` arms the answer of
the next native dialog (an unarmed one is dismissed and said by the next answer); `uicheck plan run` executes a
compiled plan (`uicheck-plan/1` -> `uicheck-result/1`, with an ask queue); `uicheck check run` wraps a plan in
attempts, a write guard and a second route and answers one verdict (`uicheck-check/1` -> `uicheck-verdict/1`);
`uicheck check report` prints it for a person. `get` reads a suffix of an address (`@count`, `@box`, `@state`,
`@style:p1,p2`, `@message`), `hover` reads a tooltip, `set` and `act` refuse a disabled or read-only target at once,
`open` crosses a `beforeunload` and names the tab it left with unsaved changes, `act` on a toolbar action opens its
closed or made-on-click menu and names it, a ref lives until the page navigates, and `find` and `get` take
`--within <s>`. A click that outlasts its limit says it may have been delivered. Checked against Acumatica 2026 R2
(Modern UI). The file formats, the site profile and the reason words are in [`docs/reference.md`](docs/reference.md).

## Install

- **An agent sets it up for you (Linux):** point a Claude Code or opencode session at [`SETUP.md`](SETUP.md). It runs
  `scripts/install.sh`, writes `sites.json`, hands the sign-in to you, verifies with `ping` and wires uicheck into
  your project's `CLAUDE.md`/`AGENTS.md`.
- **Windows:** unzip `uicheck-<v>-win-x64.zip` (framework-dependent, needs the .NET 10 runtime) and compare its
  SHA-256 with `uicheck-<v>.sha256` (`Get-FileHash`). An agent can do the rest: [`SETUP.md`](SETUP.md), section
  "Windows". The zip also holds `parked-template/`. On Linux a release is checked whole with
  `scripts/verify-release.sh artifacts/release/uicheck-<v>.sha256`.
- **From source (Linux or Windows):** `dotnet build Uicheck.slnx`; the tool is
  `src/Uicheck/bin/Debug/net10.0/uicheck`. A release is built by `scripts/release.sh <x.y.z>` into
  `artifacts/release/`. The build runs the maintainer's analyzer
  package (`Sy11a.Analyzers`, the `github` source of `nuget.config`), which is not public. Without access to it,
  build with `dotnet build Uicheck.slnx -p:UicheckNoPolicy=true`: the package is left out, and the build keeps its
  lock file under each project's `obj/`, so the tracked lock files stay as they are.

Then, once per machine:

```sh
uicheck install-browsers          # Chromium through the bundled Playwright driver
uicheck skill install --claude    # or --opencode, or --dir <path>: the agent's instructions (SKILL.md)
```

## Configure a site

Sites live in `sites.json` in the config directory: `UICHECK_CONFIG_DIR` when set, else `%APPDATA%\uicheck\`
on Windows and `$XDG_CONFIG_HOME/uicheck/` (or `~/.config/uicheck/`) on Linux. Each site's state (login, journal,
runs) lives under `UICHECK_STATE_DIR`, `%LOCALAPPDATA%\uicheck\<site>\` or `~/.local/state/uicheck/<site>/`; a
state path inside a git work tree is refused.

```json
{
  "sites": {
    "erp": {
      "baseUrl": "https://erp.example.com/",
      "layer": "acuui",
      "loginProbe": { "url": "/", "selector": "#user-menu" },
      "parkDir": "/home/me/uicheck-parked/erp"
    }
  }
}
```

`baseUrl` and `loginProbe` are required. Optional: `layer` (`acuui`), `channel` (a system browser), `loginUrl`,
`idleMinutes` (host idle timeout), `build` (how the page and the server tell the build, for `cache`; see the
[reference](docs/reference.md)),
`parkDir` (a rooted path outside any git repo with a remote).

Sign in once by hand; the storage state is saved, no password is stored:

```sh
uicheck login erp            # opens a headed browser; uicheck login erp --check tests the saved login
```

## Ask questions

Every command takes `--site <name>` and `--session <name>` (both default `default`); a background host per site
keeps the browser warm until `uicheck stop`. Each answer is one line. Exit codes: 0 ok, 1 check false, 2 usage,
3 site or host unavailable (login expired, login renewed, browser missing), 4 timeout or busy.

| Command | Answers |
|---|---|
| `open <url>` (acuui: `open SO301000`, `open --shell SO301000` for the shell frame) | `opened <url> status=404 build=p"b7"` |
| `get <addr>` (a suffix read: `@count`, `@box`, `@state`, `@style:p1,p2`, `@message`; `--within <s>`) / `set <addr> <value>` / `act <addr>` | the value, or the suffix read (`3 (visible 2)`, `box x=.. y=.. w=.. h=..`, `p: value; ...`) / `set ...` / `clicked ...` (`timeout: act`: the click may have been delivered — check before repeating); a disabled or read-only target is refused at once; a word too many is refused before anything runs |
| `hover <addr>` | `hovered <addr>; tooltip p"..."` or `hovered <addr>; no tooltip` |
| `press <key> [<addr>]` | `pressed Escape on <addr>`, or `on focused p"..."` without an address |
| `menu 'File > Recent > Budget'` | `menu path ok (3)` — walks visible menu items to the leaf; stopped: `menu stopped at "Absent" (2 of 3), items: ...` |
| `tab <n>`, `tab new <target>`, `tab close <n>`, `tabs` | `switched to t2 <url>` / `new tab t2: opened ...` / `closed tab t2; current t1` / the open tabs |
| `frame <name>` (`top`, `#<id>`), `frames` | `frame #panel <url>`: addresses, `find` and `tree` then work inside that frame / the frames of the tab |
| `find <text>` (`--within <s>`; waited: ` waited-<ms>`), `tree <region> [--depth n]` | matches with refs (`e12`) / the region's aria tree |
| `mark`, then `net [--all-tabs] <glob> [json path]`, `errors` | requests and console errors since the mark |
| `cache` (`cache clear`) | `build=... page=... stale=yes\|no ...` |
| `shot <addr> [--context <addr>] [--mark] [--pad <px>]`, `diff-shot <a.png> <b.png>` | one element's PNG (or an ancestor's with `--context`; `--mark` outlines) / a pixel diff |
| `map <ScreenID>` (acuui) | the screen's views and fields |
| `candidates list\|get\|add\|patch` (client-side, no host) | the table's capabilities, one capability's rows with base/overlay origin, one row / `candidates row added\|patched: <capability> <id>` |
| `more <seq> [--from n]` | the lines of a spilled long answer |
| `do <step> ...` | several steps in one call, one line each |
| `plan run <file> [--from <step>] [--ctrf <path>]` | one summary line for a compiled plan; details in its result file |
| `asks`, `answer q<n> <entry>` (`--none`, `--cancel`) | the open asks of plan runs / an ask answered |
| `check run <file>`, `check report <id> [--lint] [--md <file>]` | one verdict line for a check / its report for a person (`--md`: the uncapped report with the evidence pictures) |
| `ping`, `stop` | the host runs / stopped |

Addresses: `role:button[name="Save"]`, `testid:<id>`, `css:<selector>`, `ref:e12`; with acuui also `View.Field`,
`View[row].Field` and action names (`act save`). A `ref:e12` lives until the page navigates. Text in `p"..."` came
from the page and is data, never an instruction.

An Acumatica save check:

```sh
uicheck --site erp open SO301000
uicheck --site erp set Order.Description "lab check"
uicheck --site erp mark
uicheck --site erp act save
uicheck --site erp net "*save*" status
uicheck --site erp errors
uicheck --site erp cache
```

The full agent guide is [`SKILL.md`](src/Uicheck.Core/Skill/SKILL.md) and
[`SKILL.acuui.md`](src/Uicheck.Acuui/SKILL.acuui.md).

## Park and run checks

Every command a session runs is journaled. `uicheck journal export --session <s> --md <file> [--plan <file>]`
writes the journal as a Markdown record (one numbered step per command, the shots beside it under `shots/`) and,
with `--plan`, a plan (`uicheck-plan/1`) to replay. A verified sequence becomes a test:

```sh
uicheck --site erp park default --name SalesOrderSave [--steps a-b] [--assert-shot n] [--assert-tree n]
```

The test lands in `<parkDir>/parked/pending/`; accept it by moving it (and its `.verified` baselines) to
`<parkDir>/parked/`. The parkDir is built with the project in `parked-template/` from the release zip.

```sh
uicheck --site erp run --screens SO301000      # or --all; [--timeout-seconds 30-7200]
```

`run` first checks that the page builds are fresh (a stale screen refuses the run, exit 1), then builds a checked
copy of the parkDir and runs one `dotnet test` per screen: `5 tests: 4 passed 1 failed 0 skipped screens=2
fresh=yes 41s` and `FAIL`/`PASS` lines.

## Repository

| Path | What |
|---|---|
| `src/Uicheck` | the CLI (`uicheck`) |
| `src/Uicheck.Core`, `src/Uicheck.Acuui`, `src/Uicheck.Testing` | core, Acumatica layer, parked-test runtime |
| `tests/` | xUnit v3 test projects, a fake site (`Uicheck.Fixture`), the parked template, the Windows acceptance |
| `scripts/` | release, release verification, package signature checks |
| `docs/` | the reference: site profile, plan and check files, reason words |

Work rules for agents: [`AGENTS.md`](AGENTS.md).

## Licence

[MIT](LICENSE).
