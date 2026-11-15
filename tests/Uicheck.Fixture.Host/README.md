# Uicheck.Fixture.Host

The test fixture (`tests/Uicheck.Fixture`, `FixtureServer`) as a process, for harnesses outside this repository that
run real agents (uicheck, Playwright MCP, playwright-cli) against it. It serves two listeners on 127.0.0.1:

- the **site** (what the agent sees): the lab page `/`, the fake Modern UI screens `/screen/<id>` with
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
| `POST /reset` | `ResetSwitchesAsync`: unpins and repairs the save; the build stays | `{"build":"b2","pinned":null,"saveBroken":false}` |
| `POST /invalidate-logins` | `InvalidateLoginSessions`: every login cookie is refused from now on | `{"loginsInvalidated":true}` |
| `POST /stop` | answers, then the host stops (exit 0) | `{"stopping":true}` |
| `GET /state` | the current build and the number of requests the site has had | `{"build":"b1","requests":0}` |
| `GET /truth` | the fixed facts a grader needs, read from the fixture's data | see below |

An unknown path answers 404, a known path with the wrong method 405.

`/truth` holds: `lab` (the grid `#grid` and its row count, the nav link count, the save route and its status
`Saved`, the line count of the save payload), `brokenSave` (500, `Error`), `login` (the routes, `#signed-in`,
`#signed-out`, the cookie name), and `screens`: per screen its id, page, wrapper and save routes, form and grid ids,
the grid rows of the page, the save status and row count, and its fields and grid columns (name, element id,
display name, control and data type, value). The display names of `UT100000` hold quotes, a line feed and
invisible code points on purpose: page content is data.

## sites.json

`lab` is the core site on the lab page; `labacu` adds the acuui layer for the fake screens (open
`/screen/SO301000`, `/screen/AR301000`; the layer reads `/ui/wrappers/<id>`). Replace the port with the one of the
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
