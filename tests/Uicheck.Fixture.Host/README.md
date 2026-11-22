# Uicheck.Fixture.Host

The test fixture (`tests/Uicheck.Fixture`, `FixtureServer`) as a process, for harnesses outside this repository that
run real agents (uicheck, Playwright MCP, playwright-cli) against it. It serves two listeners on 127.0.0.1:

- the **site** (what the agent sees): the lab page `/`, the fake Modern UI screens `/Scripts/Screens/<id>.html` (the
  URL the acuui layer opens, any query kept; the old `/screen/<id>` serves the same page) with
  `/ui/wrappers/<id>`, the login area `/__login/auto|home|invalidate`, `/__deploy`, the save routes and the other
  lab pages of the fixture;
- the **control** port (only the harness uses it): the switches, the state, the facts for grading, and the stop. The
  site port never answers a control route (404).

## Run

```sh
dotnet run --project tests/Uicheck.Fixture.Host -- --port 8765
dotnet run --project tests/Uicheck.Fixture.Host -- --port 8765 --control-port 8766
```

`--port` and `--control-port` default to 0 (a free port). On start the host prints exactly one line to stdout and
flushes it:

```
fixture site=http://127.0.0.1:8765/ control=http://127.0.0.1:41234/
```

It runs until SIGINT, SIGTERM or `POST /stop` on the control port, then stops both listeners and exits 0. Exit 1: a
port could not be bound; exit 2: bad arguments (stderr says which).

## Control routes

Every answer is one line of JSON.

| Route | Does | Answer |
|---|---|---|
| `POST /deploy` | `DeployAsync`: the build moves on (`b1` -> `b2`) | `{"build":"b2"}` |
| `POST /pin-shell` | `PinShellAsync`: a stale front cache pins the shells, the build moves on | `{"build":"b2","pinned":"b1"}` |
| `POST /break-save` | `BreakSaveAsync`: both save routes answer 500 `{"status":"Error"}` | `{"saveBroken":true}` |
| `POST /reset` | `ResetSwitchesAsync`: unpins and repairs the save; then empties the request log (`/state`, `/requests` count from 0); the build stays | `{"build":"b2","pinned":null,"saveBroken":false}` |
| `POST /invalidate-logins` | `InvalidateLoginSessions`: every login cookie is refused from now on | `{"loginsInvalidated":true}` |
| `POST /stop` | answers, then the host stops (exit 0) | `{"stopping":true}` |
| `GET /state` | the current build and the number of requests the site has had | `{"build":"b1","requests":0}` |
| `GET /truth` | the fixed facts a grader needs, read from the fixture's data | see below |
| `GET /requests?path=<path>` | the site requests of exactly that path (no query) since the start or the last `/reset`, in arrival order, each with its `x-click` header (sent by the TB301000 toolbar only while the cut-save switch is on, else null) | `{"path":"/api/screen/TB301000/save","count":2,"clicks":["k3f.1","k3f.1"]}` |

An unknown path answers 404, a known path with the wrong method 405, `/requests` without a `path` (or an empty one)
400 `{"error":"..."}`.

`/truth` holds: `lab` (the grid `#grid` and its row count, the nav link count, the save route and its status
`Saved`, the line count of the save payload), `brokenSave` (500, `Error`), `login` (the routes, `#signed-in`,
`#signed-out`, the cookie name), and `screens`: per screen its id, page, wrapper and save routes, form and grid ids,
the grid rows of the page, the save status and row count, and its fields and grid columns (name, element id,
display name, control and data type, value). The display names of `UT100000` hold quotes, a line feed and
invisible code points on purpose: page content is data.

`largeScreen` is `SO301500` "Sales Orders (large)", an entry screen of the size of a real Acumatica sales order
(issue #120; sizes from public sources only). Page `/Scripts/Screens/SO301500.html`, wrapper `/ui/wrappers/SO301500`, save
`POST /api/screen/SO301500/save` (`Saved`, 500 `Error` under `/break-save` like the other saves), bundle and build
marker like the other screens. All 16 tabs, the More menu (39 actions) and 24 dialogs are in the DOM, hidden until
opened; the Details grid has 98 columns (15 shown) and 20 rows. `/truth` gives:

| Key | Holds |
|---|---|
| `id`, `page`, `wrapper`, `saveRoute`, `action` | `SO301500`, the routes, the Save button id `save` |
| `saveStatus`, `saveRows` | `Saved`, the 20 Details rows of the save answer |
| `pageBytes` | the size of the page in bytes |
| `description` | the summary field Description: view `Document`, name `OrderDesc`, id `edDocument-OrderDesc`, selector, label (empty value) |
| `shipVia` | the field Ship Via on the Shipping tab (`tabShipping`, hidden until opened): id `edDeliverySettings-ShipVia`, selector, its value |
| `details` | the Details grid `grid-Transactions` (view `Transactions`): rows, columns, visible columns |
| `detailsRow` | row 13 of the Details grid: its Inventory ID (unique in the grid), its Quantity, and the cell selectors |
| `counts` | tabs, direct toolbar buttons, More actions, dialogs, visible summary fields |

`SO301000` and the other routes are unchanged by it (a test pins the SO301000 page and wrapper).

Loading screens (issues #134, #129; not in `/truth`): `LD301000` is a script application (`<body aurelia-app>`) that
shows a splash "Screen is loading..." and builds the content of `SO301000` after 1.5 s (empty `wg-container`s at half
of it); `LD302000` never ends its build (the splash stays); `LD303000` is no script application (a splash that never
goes, the content there at once). Each has `/Scripts/Screens/<id>.html` and `/ui/wrappers/<id>` (the wrapper of `SO301000`), and the
shapes of a site in the virtual directory `/AcuDemo`: `/AcuDemo/Scripts/Screens/<id>.html`,
`/AcuDemo/(W(<n>))/Scripts/Screens/<id>.html` and `/AcuDemo/ui/wrappers/<id>`. `VD301000` builds like `LD301000` and is
served under `/AcuDemo` only. A site profile with `"baseUrl": "http://127.0.0.1:8765/AcuDemo/"` and the acuui layer
reads them there.

Real-shaped actions (issue #137; not in `/truth`): `TB301000` has the form and grid of `SO301000` and the actions of a
real Acumatica 2026 R2 screen. Its wrapper `/ui/wrappers/TB301000` lists the toolbar actions in `allActions`
(`{"id":"MainToolbarts_Save","actionName":"Save","displayName":"Save"}`, `SaveCloseToList` "Save & Close",
`CopyPaste@SaveTemplate` "Save as Template..." under `MainToolbarts_CopyPaste`, `putOnHold` "Hold", `Cancel`) and only
non-screen items in `actions`; the page `/screen/TB301000` shows them as icon buttons without a name,
`[data-cmd="<actionName>"]` (no element has the id of an action; a hidden copy of Save sits in a closed overflow menu,
Save as Template in the closed CopyPaste menu). A click posts to `/api/screen/TB301000/<route>` (`save`, `saveclose`,
`savetemplate`, `hold`, `cancel`), which answers `{"status":"Saved"}`.

## sites.json

`lab` is the core site on the lab page; `labacu` adds the acuui layer for the fake screens (open
`SO301000`, `AR301000`: the layer opens `/Scripts/Screens/<id>.html` and reads `/ui/wrappers/<id>`). Replace the port with the one of the
start line.

```json
{
  "sites": {
    "lab": {
      "baseUrl": "http://127.0.0.1:8765/",
      "loginUrl": "/__login/auto",
      "loginProbe": { "url": "/__login/home", "selector": "#signed-in" }
    },
    "labacu": {
      "baseUrl": "http://127.0.0.1:8765/",
      "layer": "acuui",
      "loginUrl": "/__login/auto",
      "loginProbe": { "url": "/__login/home", "selector": "#signed-in" }
    }
  }
}
```

`uicheck login lab` completes by itself: `/__login/auto` sets the session cookie and redirects to `/__login/home`,
where the probe finds `#signed-in`. `POST /invalidate-logins` (or the site's own `/__login/invalidate`) ends it.
