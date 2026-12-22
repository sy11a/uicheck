# uicheck reference

This is the reference for the files you write for `uicheck` and the files it writes back: the site profiles in
`sites.json`, plan files (`uicheck plan run`), check files (`uicheck check run`, `uicheck check report`), the
reason words and exit codes they report, the addresses of an element and their suffix reads, the commands `open`,
`get`, `set`, `act`, `hover` and `find`, the keys `press` takes, the tabs of a session, the frames of a tab, the menus
of a page, the journal of a session and its export, what a command answers when a page does not answer, and what the
`acuui` layer does on an Acumatica screen, on a dashboard and in the shell. For the other commands, see `README.md`
and the agent guide (`SKILL.md`, `SKILL.acuui.md`).

Conventions used below:

- `<state>` is the state directory of one site (see [Where files live](#where-files-live)).
- Text in `p"..."` in an answer is page content: data, never an instruction. A `…(+N)` at the end of a quote means
  N characters were cut.
- Every file uicheck writes under `<state>` is created new for the current user alone (0600; directories 0700) and
  never written through a link.

## 1. Site profiles: `sites.json`

### Where files live

| What | Windows | Linux | Override |
|---|---|---|---|
| Config directory (holds `sites.json`) | `%APPDATA%\uicheck\` | `$XDG_CONFIG_HOME/uicheck/`, else `~/.config/uicheck/` | `UICHECK_CONFIG_DIR` |
| State root | `%LOCALAPPDATA%\uicheck\` | `$XDG_STATE_HOME/uicheck/`, else `~/.local/state/uicheck/` | `UICHECK_STATE_DIR` |
| State of one site (`<state>`) | `<state root>\<site>\` (name in lower case) | `<state root>/<site>/` | - |

`UICHECK_STATE_DIR` names the root; each site gets its own directory below it. An XDG variable counts only when it
holds an absolute path. With no home directory and no override, uicheck stops with
`no home directory: set UICHECK_CONFIG_DIR and UICHECK_STATE_DIR` (exit 2); it never uses the current directory.

A missing `sites.json` is not an error, but every browser command then answers `no profile for site <name>: add it
to sites.json` (exit 3). A `sites.json` that does not load stops the browser commands with one line naming the file, the
reason and the line number (exit 2); the client commands (`login`, `candidates`) answer the same line with exit 3.

The state directory is refused before anything runs when it is inside a git work tree (exit 2), and when it is not
owner-only, is a symbolic link, belongs to another user, has a parent writable by others or owned by another user,
or when uicheck runs as root or elevated (exit 3 for these).

### File shape

`sites.json` is one JSON object with the single key `sites`, an object from site name to profile. Comments and
trailing commas are tolerated; any other key, at any level, is refused (`unknown property '<name>'`). A site name is
1-64 characters of `A-Z a-z 0-9 . _ -`, starts with a letter or digit, does not end with a dot, and is not a Windows
device name (`CON`, `NUL`, `COM1`, ...). Commands select a site with `--site <name>` (default `default`).

### Profile properties

| Key | Type | Required | Default | Meaning |
|---|---|---|---|---|
| `baseUrl` | string | yes | - | Absolute `http`/`https` URL of the site, with no user or password in it. Relative URLs below resolve against it. |
| `loginProbe` | object | yes | - | How uicheck tells that the saved login still works; see below. |
| `loginUrl` | string | no | `baseUrl` | The page `uicheck login` opens for you to sign in. Relative, or absolute on the same origin. |
| `layer` | string | no | none | The site layer, e.g. `acuui`. Must be a layer compiled into the binary, else every command answers `unknown layer: <name>` (exit 2). |
| `channel` | string | no | bundled Chromium | A Playwright browser channel of the system (for example `chrome` or `msedge`) for the host and `uicheck login`. |
| `idleMinutes` | whole number 1-1440 | no | 30 | How long the background host of the site stays up without a request. `--idle-seconds` on the command line wins. |
| `build` | object | no | none | How the page and the server tell their build; used by `open`, `cache` and `run`. See below. |
| `parkDir` | string | no | none | Absolute path (at most 1024 characters, no control characters, no network share) where `park` writes tests and `run` reads them. `park` refuses a directory inside a git repository with a remote. |
| `ask` | boolean | no | `false` | When `true`, plan and check runs file an ask for a step whose address missed (see [The ask queue](#the-ask-queue)). |

A string, number or boolean value may also be `null`, which means the same as leaving the key out; `loginProbe`
and `build` must be objects when present.

### `loginProbe` and `loginUrl`

`loginProbe` holds exactly `url` (string, required) and `selector` (string, required, not blank). Before the
commands of a site run, the probe opens `url` (relative to `baseUrl`, or absolute on the same origin) in a page of
its own and waits up to 10 s for the first element matching the Playwright selector `selector` to be visible.
No element: `login expired: run uicheck login <site>` (exit 3). A page that does not come in time answers
`site timeout: <origin>` (exit 4); a refused or dropped connection is tried once more after 2 s and then answers
`site unavailable: <origin>` (exit 3). When the saved state was renewed since the session
last read it, the answer is `login renewed: rerun after uicheck stop` (exit 3) instead of
the expired line: the file holds a fresh sign-in, and a `uicheck stop` and a rerun of the
command pick it up.

`uicheck login <site>` opens a headed browser at `loginUrl` (or `baseUrl`), waits for you to sign in until the
probe succeeds, and saves the browser's storage state into `<state>`. No password is stored.
`uicheck login <site> --check` tests the saved login.

Every call of the login and of its probe to the browser driver has a time bound, and a stop ends it at once. A
driver that does not answer in time ends the command with `timeout: login` (exit 4) instead of hanging it: the
browser driver, not the site, did not answer, so it is never read as an expired login. The probe's own page that
does not come in time still answers `site timeout: <origin>`.

### `build`

All four keys are optional strings; any other key is refused.

| Key | Meaning |
|---|---|
| `page` | Where the page shows its build. `js:<expression>` evaluates the expression in the page and takes its text; `meta:<name>` takes the `content` of `<meta name="<name>">`. Any other prefix is refused. |
| `server` | URL of the server's current build, relative to `baseUrl` or absolute on the same origin. Fetched through the browser context of the session (so with the login) with `Cache-Control: no-cache`. |
| `serverJson` | Dotted path into the JSON body of `server`, with array indexes: `a.b[0].c`. A string value is its own text; another value is its JSON text. Without `serverJson`, the trimmed body is the build. |
| `bundle` | Glob of the main bundle's path and query, used to report how it was delivered. `*` matches within one path segment, `**` across segments, `?` one character. A glob starting with `/` must match the whole path; any other glob matches anywhere in it. |

How the setting is used:

- `open` adds ` build=p"<b>"` to its answer when `build.page` is set and the page shows a value. Without
  `build.page`, a layer may report its own build marker instead.
- `cache` answers `build=<server> page=<page> stale=yes|no|unknown from_cache=yes|no|unknown
  transfer=<bytes>|unknown delivery=cache|network|navigational-prefetch|unknown`. Each build is a `p"..."` quote or
  `unknown`. `stale=yes` (page build differs from server build) is exit 1. A build that cannot be read leaves the
  verdict `unknown` (exit 0), never `stale`; a page that does not answer the read within 10 s is `timeout: cache`
  (exit 4). The `from_cache`, `transfer` and `delivery` fields come from the
  Resource Timing entry of the first resource matching `bundle` (`unknown` without `bundle`).
- When the site has a layer and the page is one of the layer's own screens, the layer's cache check answers instead
  of the profile's `build`. A site with neither a layer nor `build` answers `no build settings for site <name>`
  (exit 2).
- `run` checks freshness the same way per screen or page before it builds anything: stale refuses the run (exit 1);
  `unknown`, or a site with no build settings, runs with `fresh=unknown`.

## 2. Plans: `uicheck-plan/1`

```sh
uicheck plan run <file> [--site <name>] [--from <stepId>] [--ctrf <path>]
```

A plan is data. The file (UTF-8, at most 64 KB, a leading BOM allowed) is parsed with a strict schema: no comments,
no trailing commas, nesting at most 8 deep, no unknown or duplicate keys, no wrong types, no text with control or
format characters. Any breach refuses the whole plan before a step runs: one line, exit 2. Every step's words then
pass the same command-line parser as the `do` command; nothing goes through a shell.

- The run uses the session `plan-<id>`; `--session` is refused. A rerun reuses the session.
- `--site` overrides the plan's `site`.
- `--from <stepId>` resumes on the live page, in the tab and frame the session is in, at that step of `steps`,
  skipping `pre` and the earlier steps. It needs an earlier result file of the same plan bytes, and reuses that
  run's `{nonce}`; otherwise
  `plan refused: --from needs the previous run of this plan` (exit 2).
- `--ctrf <path>` also writes a CTRF 0.2.0 report to `<path>` (see [CTRF report](#ctrf-report)).

### Plan keys

| Key | Type | Required | Rules |
|---|---|---|---|
| `contract` | string | yes | Exactly `uicheck-plan/1`. Anything else: `unsupported contract <x>; this uicheck takes uicheck-plan/1`. |
| `id` | string | yes | `[a-z0-9-]{1,48}`. Names the session and the result file. |
| `site` | string | yes | A site name from `sites.json`. The plan never holds a URL host. |
| `targets` | array of strings | no | Up to 32 names or site-relative paths `open` may use (a layer screen id, or `/orders/42`). Each at most 128 characters; no `:`, `?`, `#`, space or backslash, and no leading `//`. |
| `briefKey` | string | no | Up to 128 printable ASCII characters, no spaces. Stored in the result and in asks; not interpreted otherwise. |
| `limits` | object | no | See [Limits](#limits). |
| `data` | object | no | Up to 32 string values that fill `{name}` placeholders. See [Placeholders](#placeholders). |
| `pre` | array of steps | no | Setup steps. Always stop the run on a non-pass; not rerun by `--from`. |
| `steps` | array of steps | yes | The steps under test. Must not be empty. |
| `evidence` | array of steps | no | Up to 10 steps run after the main phases; they take no `expect`. |
| `cleanup` | array of steps | no | Up to 10 steps that undo what the plan did. |

### Steps

| Key | Type | Meaning |
|---|---|---|
| `id` | string | Required. 1-32 characters of `A-Z a-z 0-9 _ - .`; unique across all phases. |
| `cmd` | string | Required. One of `open get set act press hover tab frame dialog mark net errors find cache shot`. Anything else is refused. |
| `addr` | string | The address (`open`, `get`, `set`, `act`, `hover`, `shot`, optionally `press`); the target of `tab new`; the tab of `tab close`. |
| `value` | string | The value of `set`; the text of `find`; the key of `press`; the tab, `new` or `close` of `tab`; the frame of `frame`. |
| `glob` | string | The URL glob of `net`. |
| `path` | string | The optional JSON path of `net` (at most 128 characters). A path that looks like a secret is refused. |
| `expect` | object | What the answer must be; see [Expectations](#expectations). Default: exit 0. |
| `src` | string | Your reference for the expectation (at most 160 characters). Echoed in the result file, never interpreted. |
| `keep` | boolean | Keep the answer of a passing step in the result file (default `false`). |

Each command takes exactly its own fields, else `step <id>: <cmd> takes ...`:

| `cmd` | Fields |
|---|---|
| `open`, `get`, `act`, `hover`, `shot` | `addr` |
| `set` | `addr` and `value` |
| `press` | `value` (the key), optionally `addr` (the element; without it the key goes to the focused element) |
| `tab` | `value` alone (`t2` or `2`: switch to that tab), or `value` `new` or `close` and `addr` (the target, or the tab) |
| `frame` | `value` alone: `top`, `#<id>` or a frame name |
| `dialog` | `value` alone: `accept` or `dismiss` (a plan gives a prompt no text) |
| `net` | `glob`, optionally `path` |
| `find` | `value` (the text to find) |
| `mark`, `errors`, `cache` | none |

`addr`, `value` and `glob` take 1-256 characters; no field may start with `@`. An `open` takes a target from
`targets` (optionally followed by `?query` or `#fragment`) or a site-relative path starting with one `/`; an absolute
URL is refused. A step with an `intent` key is refused (`step <id> is intent-only`). The check-only keys `premise`
and `effect` are refused in a plain plan.

- `press`: the key must fit the grammar of [Keys](#8-keys-press) once its placeholders are filled in, else the plan
  is refused with `step <id>: bad key` (the key is not echoed). A press only writes: it reads nothing and may not
  wait.
- `tab`: the words must be what the `tab` command takes, else `step <id>: tab takes t<n>, new <target> or close
  t<n>`. A `tab new` target follows the rules of an `open` target above. A switch (`"value": "t2"`) reads: it
  changes nothing on the site, only which tab the next steps read, and it may wait with `within_s` for a tab a
  gesture opens. `new` and `close` write. See [Tabs](#10-tabs).
- `net` reads the current tab only: the glob `--all-tabs` is refused (`step <id>: the glob --all-tabs is refused`).
  `tabs` is no plan step.
- `dialog`: the value must be `accept` or `dismiss`, exactly, else `step <id>: dialog takes accept or dismiss`
  (a plan gives a prompt no text; use the command `dialog accept <text>` outside a plan for that). A dialog step
  changes only the session's own state: it neither reads nor writes (like `mark`), and it takes `exit` alone. It
  arms the answer of the native dialogs of the following step's run; a step whose page met a native dialog no arm
  answered fails with why `dialog` (see [Native dialogs](#12-native-dialogs) and [Reason words](#4-reason-words-and-exit-codes)).

### Expectations

All keys are optional. `exit` and `within_s` apply to every command that may take them; the rest only to the
command named. Numeric keys are JSON numbers: `"num": 100`, never `"num": "100"` (refused with `num is not a number`
or `takes a whole number`).

| Key | Commands | Type | Passes when |
|---|---|---|---|
| `exit` | any | whole number 0, 1, 3 or 4 | The step answered this exit code (e.g. `1` for an action that must be refused). `2` is refused. |
| `within_s` | `get hover net errors find cache`, a `tab` switch | number, > 0 and <= 30 | Not a comparison: the read is retried every 250 ms until it passes or the time is up. |
| `value` | `get` | string | The answer is one quote whose unquoted text equals it exactly. A cut quote never equals (why `cut`). |
| `not` | `get` | string | The quoted text is not exactly this. May be combined with one of the next four. |
| `num` | `get` | number | The quoted text, read as a shown number (below), is within `tol` of it. |
| `tol` | `get` | number >= 0 | Tolerance of `num` (default 0). Only together with `num`. |
| `rows` / `min_rows` | `get` | whole number >= 0 | A grid read answered exactly / at least `N rows`. |
| `status` | `net` | whole number 100-599 | At least one request matched and every match has this status. An answer whose matches spilled (`+N more`) never passes it (`net`). |
| `status` | `open` | whole number 400-599 | `open` answered `status=<n>` (it names a status only from 400 on). |
| `count` | `net` | whole number >= 0 | Exactly this many requests matched. |
| `value` | `net` | string | Every match has this value at `path` (requires the step's `path`); an answer whose matches spilled never passes it (`net`). A string compares unquoted; numbers and booleans compare as their bare text. `missing` and `not-json` meet only those bare words, never a JSON string that spells them; `pending` meets nothing. |
| `console`, `page` | `errors` | whole number >= 0 | At most this many console / page errors since the last `mark`. Both default to 0 once `expect` names anything other than `exit` alone, so `"expect": {}` means 0/0. |
| `stale` | `cache` | `yes` or `no` | The cache verdict is this (`unknown` matches neither). |
| `count` / `min` | `find` | whole number >= 0 | Exactly / at least this many matches. |

A `get` compares at most one of `value`, `num`, `rows`, `min_rows`. `value` and `not` (for `get` and `net`) may hold
placeholders. A `press` step takes `exit` alone, a `tab` step `exit` and (a switch only) `within_s`, a `frame` step
`exit` and `within_s`. The notes of the
tabs at the end of an answer (`; opened tab t2 ...`, see [Answer notes](#answer-notes)) are never judged as the
answer of the step.

How `num` reads the quoted text: an invariant decimal with an optional leading ASCII `+` or `-`, with every `,`
dropped, and with at most one suffix written right after the number (no space between):

| Shown | Read as |
|---|---|
| `249,900`, `+20`, `-0.05` | 249900, 20, -0.05 |
| `-45%`, `0%` | -45, 0: the number as shown, not divided by 100, and exact |
| `24.99K`, `1.2M`, `3B` (upper case only) | A range: the number times 10^3, 10^6 or 10^9, plus or minus half a unit of its last shown digit. `24.99K` is 24985-24995, `1.2M` is 1,150,000-1,250,000. |
| `24.99 K`, `K`, `%`, `20%%`, `1e3`, `−45%` (U+2212), another group separator | not a number (why `num`) |

A compact number passes only when its whole range lies within `num` +- `tol`: `"num": 1200000, "tol": 50000` passes
on `1.2M`, and with `tol` 0 a compact number never passes. The `want` of a failed step is written as before
(`120.5 ±0.01`).

How a step is judged: when the step's exit equals `expect.exit`, or `exit` is not given and the exit is 0 or 1, the
content keys decide (with no content keys, the exit must be 0). So `errors`, `find` and `cache`, which answer exit 1
for errors found, no match and a stale page, can still pass on their content keys. An unexpected exit 3 or 4 makes
the step an `error`; any other difference is a `fail`. Each non-pass carries a
reason word (`why`); see [Reason words](#4-reason-words-and-exit-codes).

### Placeholders

`{name}` in `addr`, `value`, `glob`, `path`, `expect.value` and `expect.not` is replaced before the run.

- Names come from `data` (keys `[A-Za-z_][A-Za-z0-9_]{0,31}`; not `nonce` or `run`), plus two built-ins: `{nonce}`
  (6 random characters `[a-z0-9]`, one per run) and `{run}` (the run id `r-<yyyyMMdd>-<HHmmssfff>-<nonce>`, UTC).
- A `data` value may itself use only `{nonce}` and `{run}`; after filling it must match `[A-Za-z0-9 _.,:/-]{1,64}`.
- A `data` key containing `passw`, `secret`, `token`, `cookie` or `apikey` (any case) is refused: logins go through
  `uicheck login`. The answer of a `set` whose address looks like a secret is stored as `set <addr>=(redacted)`.
- An unknown placeholder, a lone `{` or `}`, or a bad name refuses the plan. Page text never fills a placeholder.
- The key of a `press`, the words of a `tab`, the name of a `frame` and the target of an `open` or `tab new` are
  checked after filling, in every phase.
- A `data` value cannot hold `#`, so the id of a `frame` step keeps its `#` in the step: `"value": "#{key}"`.

### How a run proceeds

1. **Main phases**: `pre`, then `steps`, in order. With `limits.on_fail` `stop` (default) the first non-pass ends
   them and the remaining steps are `skipped` with why `stopped`. With `continue`, a non-pass in `steps` lets the
   run go on, except after 3 errors, an exit 3, a browser restart after a `mark` (why `restart`) or, in a check whose
   `pre` or `steps` have a `tab` or `frame` step, a restart at any step (why `restart`), or a step whose answer could
   not be judged (why `judge`). `pre` always stops on a non-pass.
2. **Waits**: only `within_s` retries; nothing else does. A read is not retried after exit 3. `open`, `set`, `act`,
   `press`, `tab new` and `tab close` are never retried: a write that timed out may still have landed, so add a `get`
   after it when it matters.
3. **Run time**: when `limits.run_s` is used up, the remaining main steps are `skipped` with why `run-time`, which
   weighs as exit 4.
4. **Evidence**, then **cleanup**: always attempted, but their non-passes are only warnings and never change the
   exit. Evidence runs within what is left of `run_s`; cleanup has its own 60 s. Both are skipped (why `stopped`)
   after an exit 3 or an interrupt. Cleanup is also skipped (why `no-pass`) when no step of `pre`/`steps` passed and
   no write step (`set`, `act`, `press`, `tab new`, `tab close`) was sent.
5. A browser that restarted before any `mark` of the run is only a warning (`restarted at <step>`), except in a check
   whose `pre` or `steps` have a `tab` or `frame` step: a restart renumbers the tabs from `t1` and puts every tab at
   its top, so a read may no longer be where the check placed it. There a restart at any step is the error `restart`,
   the attempt cannot pass and is run again; with the attempts used up the verdict is `unverified reason=restart
   next=wait` (exit 4).
6. **The frame**: a run from its first step, and its evidence and its cleanup phase, each start with every open
   tab at its top frame (see [Frames](#11-frames)); a run resumed with `--from` keeps the frame for its `steps`.
   When the host cannot do that (it is busy, for example), nothing of the phase is sent: its first step is an
   `error` with the host's answer and the rest are `skipped` with why `stopped`. A step that was never sent is no
   write.

A signal (Ctrl+C, SIGTERM) stops the run as an interrupt; the result file is still written before the process exits.

### Limits

| Limit | Default | Range / cap | On breach |
|---|---|---|---|
| Plan file size | - | 64 KB | refused, exit 2 |
| `limits.steps` (`pre` + `steps`) | 40 | 1-100 | refused, exit 2 |
| `evidence`, `cleanup` | - | 10 each | refused, exit 2 |
| `limits.run_s` | 300 s | 1-900 s | rest `skipped why=run-time`, exit 4 |
| Cleanup time | 60 s | fixed | remaining cleanup `skipped why=run-time` (warning) |
| `within_s` per step | - | 30 s | refused, exit 2 |
| `limits.out_chars` (all stdout) | 2,000 | 200-8,000 | non-pass lines dropped, `+N more: <path>` |
| `limits.on_fail` | `stop` | `stop`, `continue` | - |
| Summary line | - | 200 characters | path shortened to the file name |
| Non-pass lines | - | 5 lines, 300 characters each | `+N more: <path>` |
| Result file | - | 64 KB | trailing passing records dropped, `truncated` |

### Output and exit code

Line 1 is the summary:

```text
plan <id>: <pass>/<total> pass <fail> fail [(<step> <why>)] [<n> error] <skip> skip <t>s exit <code> [<w> warn] [from <step>] result <path>
```

Counts cover `pre` and `steps` only. Then one line per failed or errored main step:

```text
<step> <cmd> <addr|glob|text> fail|error <why>: want "<want>" got <answer> <t>s[; asked q7]
```

The run's exit is the most severe step exit of `pre` and `steps`, in the order 3 > 4 > 1 > 0:

| Exit | Meaning |
|---|---|
| 0 | Every step of `pre` and `steps` passed. |
| 1 | At least one step failed (an expectation false, a missed address), none errored with 3 or 4. |
| 2 | The plan was refused; nothing ran. |
| 3 | A site, login or browser problem; the run stopped at once and skipped evidence and cleanup. |
| 4 | A timeout, a busy host or the run time ran out. |

### Result file: `uicheck-result/1`

Written to `<state>/plans/results/<id>-<yyyyMMdd>-<HHmmssfff>-<nonce>.json` (at most 64 KB) before the first stdout
line. Readers should ignore keys they do not know.

| Key | Meaning |
|---|---|
| `contract` | `uicheck-result/1` |
| `plan`, `planSha256` | The plan id and the SHA-256 of the plan file bytes that ran. |
| `run`, `site`, `session` | The run id, the site, the session (`plan-<id>`, or the check attempt's session). |
| `from`, `resumedFrom` | The `--from` step and the run id it resumed, or `null`. |
| `build` | The last `build=p"..."` an `open` answered (as the quote), or `null`. |
| `briefKey` | The plan's `briefKey`, or `null`. |
| `warnings` | Evidence and cleanup non-passes (`evidence e1 fail miss`), `restarted at <step>`, `interrupted`. |
| `exit`, `ms` | The run's exit code and duration. |
| `counts` | `pass`, `fail`, `error`, `skipped` of the main phases. |
| `truncated` | `{"steps": N}` when records were dropped to fit 64 KB (passing ones first). Absent otherwise. |
| `steps` | One record per step, all phases, in run order. |

A passing step (not `keep`, not evidence) is recorded as `{"id", "status": "pass", "ms"}`. Every other record has
`id`, `phase` (`pre steps evidence cleanup`), `cmd`, `status` (`pass fail error skipped`) and `why`; a step that ran
adds `exit`, `ms`, `answer` (the command's answer line, page text still quoted, cut to 400 characters), `want` (cut
to 100), `src`, `ask` (`q<n>` or `null`), `shot` (the PNG path of a passing `shot`) and `spill` (`<path>; uicheck
more <seq>` when the answer spilled). Images and spilled content are never inlined.

### CTRF report

`--ctrf <path>` writes a CTRF report (`specVersion` 0.2.0, tool `uicheck`) to `<path>`, replacing what is there: one
test per main step, named `<step> <cmd>`, suite `plan <id>`, the `why` as message. Statuses map `pass` -> `passed`,
`fail` -> `failed`, `skipped` -> `skipped`, `error` -> `other`. `extra` holds `plan`, `run`, `planSha256`, `exit`.

### The ask queue

With `"ask": true` in the site profile, a main step whose final verdict is `miss` or `hidden` files an ask, once per
step; evidence and cleanup never ask. `plan run` never waits for an answer and uicheck never applies one: the
answer only shows up on later runs, for you to fix the plan.

An ask is keyed by (`briefKey` or empty, screen, `cmd`, `addr`), where the screen is the `addr` of the plan's last
`open` before the step, up to `?`. Before filing, the queue looks for that key; the non-pass line ends with:

| Suffix | Meaning |
|---|---|
| `; asked q<n>` | A new ask, or the same key is still open. |
| `; answered q<n>: <addr>` | You already answered it with this address (echoed, not substituted). |
| `; declined q<n>` | You declined it; no new ask is filed. |
| `; ask queue busy` | The queue lock was not free within 5 s; nothing filed. |
| `; ask queue full` | 100 open asks or 500 ask files for the site; nothing filed. |
| `; ask not filed` | The queue failed, or the run had no time left; nothing filed. |

Ask files are `<state>/asks/q-<n>.json` (`uicheck-ask/1`, at most 4 KB) with `id`, `state` (`open`, `accepted`,
`declined`), `plan`, `planSha256`, `run`, `step`, `cmd`, `addr`, `screen`, `briefKey`, `why`, `created`, and after an
answer `answer` (`{"addr": ...}` or `null`) and `answered`. They hold no page text. Numbers are never reused.

```sh
uicheck asks [--site <name>]
uicheck answer <q> [--site <name>] (<entry.json> | --none | --cancel)
```

- `asks` prints one line per open ask, oldest first, at most 20, then `+N more`:
  `q7 plan so-x s4 get Order.ShipVia screen /orders/42 miss`. An unreadable ask file lists as `q<n> bad`. With none:
  `no open asks`. Exit 0.
- `answer` takes exactly one form: an entry file (at most 1 KB, exactly `{"addr": "<address>"}`, the address 1-256
  characters, no control characters, not starting with `@`, and accepted by the site's layer) marks it `accepted`;
  `--none` marks it `declined` (no such member); `--cancel` deletes the ask file. It answers `q7 accepted`,
  `q7 declined` or `q7 cancelled` (exit 0). Only an open ask can be answered: `q7 is accepted`, `no ask q7` and
  `q7 is bad` are exit 1; a bad id or form, or a refused entry (`entry refused: <reason>`), is exit 2.

## 3. Checks: `uicheck-check/1`

```sh
uicheck check run <file> [--site <name>]
uicheck check report <id> [--site <name>] [--lint] [--md <file>]
```

A check wraps a plan with a claim, the premises it rests on, second routes that confirm a passing read, and fixed
rules for retrying and judging. `check run` runs the plan in up to three attempts, each in its own session
`check-<id>-<n>` (ended before and after the attempt; `--session` is refused), and decides one verdict with no
model. Each attempt writes a normal plan result file. Only one run of a check id runs at a time per site; a second
answers `check busy: <id>` (exit 4).

The file follows the plan's rules: at most 64 KB, strict JSON, nesting at most 9 deep, unknown or duplicate keys
refused, exit 2 with one line.

### Check keys

| Key | Type | Required | Rules |
|---|---|---|---|
| `contract` | string | yes | Exactly `uicheck-check/1`. |
| `id` | string | yes | `[a-z0-9-]{1,48}`. Names the sessions, the verdict file and the facts. |
| `claim` | string | yes | What the check shows, at most 200 characters. Never interpreted; echoed only into the verdict file and the report. |
| `build` | string | no | At most 64 characters, in the form an `open` answers it (`p"3f9a"`). When given, a prediction miss on a run whose result `build` differs (or is missing) ends as `unverified reason=build`. |
| `premises` | array | no | Up to 16; see below. |
| `plan` | object | yes | A whole `uicheck-plan/1` object (with its own `contract`, `id`, `site`). `--site` overrides its site. |
| `verify` | array | no | Up to 8 second routes; see below. |
| `evidence` | array | no | Up to 8 element shots; see below. |
| `limits` | object | no | `attempts` 1-3 (default 3) and `backoff_s` 1-60 (default 5), whole numbers. |
| `before` | string | no | Only `"none"`: lifts the before-read cap (for a check that creates its record). |
| `rerun` | string | no | Only `"safe"`: allows a rerun after writes when every cleanup step of that attempt passed. |

**Premises** hold exactly `id` (1-32 characters of `A-Z a-z 0-9 _ - .`, unique), `text` (required, at most 200),
`basis` (required: `code`, `data`, `observed` or `guess`) and `src` (optional, may be empty, at most 160).

**Plan steps** of a check may carry two more keys:

- `"premise": "<id>"` names the premise an expectation rests on; it must exist.
- `"effect": "read"` marks an `act` or a `press` that changes nothing on the server (a click on a page tab, `Tab`,
  an arrow key, `F2`). It is allowed on `act` and `press` only (`step <id>: effect is for an act or a press only`)
  and takes only `read`. The effect is never inferred from the key.

Every `set`, every unmarked `act` or `press`, and every `tab new` and `tab close` is a write; a `tab new` or `tab
close` can never be marked. A `tab` switch is a read that reads no fact: it only picks the tab the next steps read.

### Second routes: `verify`

Each route holds exactly `for` (the id of a `pre`/`steps` step whose `expect` compares the answer), `kind` (`net`,
`field` or `reopen`) and `steps` (1-10 steps). Route steps are read like plan steps (no `premise`, no `effect`),
must all be reads (`get hover net errors find cache`, a `tab` switch), have ids unique across the check, may use the
plan's placeholders, and at least one must compare an answer other than `errors` or `cache` in a way that can fail.
A `tab` switch in a route reads no fact: when it does not pass, the route is a `route-miss`, never `routes-differ`.

- `net` and `field` routes run in the attempt's session right after the main phases, so the marks and requests of
  the run are still there. The report marks them as reading the same server response as the main read.
- A `reopen` route repeats the plan's first `open` in a fresh session `check-<id>-<n>-v`, then its steps.

Routes run when every main step passed (all routes), or for the step of a prediction miss (its routes only).

### The before-read rule

When the main phases write (`set`, `act` or `press` without `"effect": "read"`, `tab new`, `tab close`), every
judged `get`, `net` or `find` after the first write needs a judged read of the same address (same `get` address,
same `net` glob and path, same `find` text) before the first write whose expectation differs from it. Without one
the check is not refused, but its best verdict is capped at `unverified reason=no-before`. `"before": "none"` lifts
the cap. The rule compares where a read is as well as its address: a `get` or `find` covers only a read in the same
tab and the same current frame of that tab, a `net` only one in the same tab (it reads the tab whatever its frame).
The steps set where a run is: it starts in `t1` at top; `open` puts the current tab at top, `frame` sets its frame,
`tab <n>` makes tab n current with the frame it kept, `tab new` makes a new tab at top current. What the steps cannot
tell (a switch, an open or a close whose expectation lets it fail, the number `tab new` gives) is an unknown that
equals only itself, so a read there covers nothing else and nothing else covers it. A `tab` switch is no read of an
address and covers nothing.

### Evidence shots

Each entry holds exactly `id` (1-32 of `A-Z a-z 0-9 _ -`, unique), `after` (the id of a step of `steps`, or `end`)
and `addr`. In each attempt, the `shot` of that one element is taken right after step `after` was judged, whatever
its status (`end`: after the last main step), and copied to `<state>/checks/results/<check id>-<ts>/<id>-<n>.png`.
A shot is never part of the verdict: a failed shot is recorded with its reason (`not-run` when its step did not
run, `not-saved` when the picture could not be kept, or the step's own why) and changes nothing. Open a picture only
for `verified-mismatch`, `premise-unconfirmed`, `routes-differ` or `flaky`; text in it is page content. A native
dialog a shot met, like a restart the shot met, is the next step's to meet, as if no shot had run.

### Attempts, backoff and the write guard

After an env-transient non-pass (see [Reason words](#4-reason-words-and-exit-codes)), the whole check runs again
after `backoff_s * 2^(n-1)` seconds plus 0-20 % jitter, up to `limits.attempts`. Before any rerun the write guard
looks at every earlier attempt: if a write step ran in any phase (cleanup included), the rerun is refused with
`unverified reason=write-ran next=human`, naming the last write and the last read after it (a `tab` switch is never
that read). With `"rerun": "safe"` an attempt whose cleanup steps all passed does not block.

### How the verdict is decided

The class of the first non-pass of `pre`/`steps` in an attempt decides:

| First non-pass | Outcome |
|---|---|
| none | No routes: `unverified reason=single-route` (or the `no-before` cap). A route that differs: `unverified reason=routes-differ`. A route that a busy host kept from being read: as an env-transient `busy` (rerun after backoff, or `next=wait`, exit 4). A route that could not be read otherwise or did not run: `unverified reason=route-miss next=revise`. All routes agree: `verified-pass` (unless capped). |
| env-transient | Rerun after backoff if the write guard allows and attempts are left; otherwise `write-ran`, or when attempts are used up `unverified reason=<word> next=wait` (exit 4), where `site-timeout`, `site-refused` and `site-error` become `site-down`. |
| env-terminal | `blocked reason=<word> next=human` (exit 3). |
| grounding | `blocked reason=<word>`, `next=answer:<q>` when an ask is open, `revise` when it was declined or answered, `human` when none was filed. |
| caller (`usage`) | `unverified reason=usage next=revise`. |
| prediction | Triage, below. |

A first non-pass whose word is `dialog` — a native dialog of the page that no arm answered — ends the check at once
as `unverified reason=dialog next=human` (exit 1), before the classes above: the page behaved in a way the plan did
not foresee, and no environment triage, no second routes and no rerun would tell more about the fact.

Triage of a prediction miss, in fixed order:

1. **Environment**: a `cache` step answered stale, `errors` found errors where no step expected any, or the run's
   build differs from the check's `build` -> `unverified reason=stale|errors|build`.
2. **Second route** of the missed step, when defined: a route agrees -> `unverified reason=routes-differ` (a reading
   problem, not a product finding); a busy host kept a route from being read -> as an env-transient `busy`; a route
   could not be read otherwise -> `unverified reason=route-miss next=revise`.
3. **Rerun once** (no routes run): refused by the write guard -> `write-ran`; no attempt left -> `unverified
   reason=no-rerun`. In the rerun: a `pre` step fails after a write of the earlier attempt -> `unverified
   reason=state-left`; the whole rerun passes -> `flaky`; the same step misses the same way as its first non-pass ->
   stable. Any other rerun outcome ends as `unverified` with the rerun's own first reason (an env-transient one
   with `next=wait`, exit 4).
4. **Stable**: the step's premise has basis `guess` -> `premise-unconfirmed next=observe:<premise>`; any other basis
   or no premise -> `verified-mismatch next=human`, with want, got and the premise's `src`.

A run stopped by a signal ends as `unverified reason=interrupted`; a plan run that failed internally as `unverified
reason=untriaged` with a line `check failed: <kind>`.

### Verdict line and exit code

```text
check <id>: <verdict>[ (expect-changed after <earlier>)][ <step> <kind>][ reason=<word>] attempts=<n> next=<word>[ flags=<f>,...] verdict <path>
```

Line 1 is at most 200 characters. It is followed by the plan's non-pass lines of the last attempt (as `plan run`
prints them), one `evidence <id> <path> tokens=<n>` or `evidence <id> failed <reason>` line per shot, and any
file-not-written lines.

| Verdict | Meaning | `next` |
|---|---|---|
| `verified-pass` | Every main step passed and every second route agreed. | `done` |
| `verified-mismatch` | A stable miss on a premise that is not a guess. | `human` |
| `premise-unconfirmed` | A stable miss on a `guess` premise. | `observe:<premise>` |
| `flaky` | The missed step passed in the rerun. | `human` |
| `unverified` | Nothing proven either way; `reason=` says why. | `human`, `revise` or `wait` |
| `blocked` | The run could not proceed; `reason=` says why. | `human`, `answer:<q>` or `revise` |

What the `next` words ask of you: `done` nothing; `human` decide yourself (or escalate); `answer:<q>` answer the ask
with `uicheck answer`; `revise` fix the check (a declined ask, a route that cannot read, a usage error); `observe:<p>`
look at the page read-only and come back with a premise of basis `observed`; `wait` run it again later. Never edit
an expectation after a miss to make it pass: write a new premise.

| Exit | When |
|---|---|
| 0 | `verified-pass` |
| 1 | every other verdict, except below |
| 2 | the check file was refused |
| 3 | `blocked` on an env-terminal reason |
| 4 | `unverified` because the attempts were used up on an env-transient reason (`next=wait`), or `check busy` |

### Verdict file: `uicheck-verdict/1`

Written to `<state>/checks/results/<check id>-<yyyyMMdd>-<HHmmssfff>-<nonce>.json` (at most 64 KB; trailing passing
step records, then route lines, are cut first and `truncated` says so).

| Key | Meaning |
|---|---|
| `contract`, `check`, `checkSha256`, `checkFile`, `site` | Identity of the check and the bytes that ran. |
| `claim`, `build`, `premises` | As written in the check. |
| `verdict`, `reason`, `next`, `exit`, `step`, `kind` | The decision; `reason` is `null` for `verified-pass`, `verified-mismatch`, `flaky`, `premise-unconfirmed`. |
| `cap` | `{"reason": "no-before", "step": ...}` or `null`. |
| `flags`, `expectChangedAfter` | Fact-index flags; see below. |
| `indexFirst`, `indexLines`, `indexSkipped`, `indexError` | The age and state of the fact index before this run. |
| `attempts` | Per attempt: `n`, `session`, `run`, `result` (path), `resultSha256`, `exit`, `reason`, `failure`, `started`, `waitMs`, `ended`, `wrote`, `cleanupPassed`, and journal offsets. An attempt's `reason` is `busy` when its session could not be started or a busy host kept one of its routes from being read, else the reason of its first non-pass (`null` when all passed). |
| `leftovers` | Sessions of an earlier run of this id that could not be ended. |
| `steps` | Per judged or non-passing main step of every attempt: `id`, `attempt`, `phase`, `cmd`, `status`, `why`, `premise`, `basis`, `expect`, `want`, `got` (answer line, page text quoted), `ms`, `polls`, `waitedMs`, `ranOut`, `src`. |
| `routes` | Per route: `for`, `kind`, `steps`, `sameResponse`, `ran`, `attempt`, `session`, `note` (`agree`, `differ`, `miss`, `not run`), `line`, `ended`, `reads`. |
| `triage` | Triage steps taken: `environment`, `route`, `rerun`, `stable`. |
| `evidence` | Per attempt and shot: `id`, `step`, `addr`, `attempt`, `path`, `sha256`, `bytes`, `size`, `tokens`, `failed`. |
| `write`, `flaky`, `mismatch` | Notes for `write-ran` (last write and the read after it), `flaky` (failing and passing attempt, polls, waited ms, whether `within_s` ran out) and `verified-mismatch` (want, got, premise, basis, src); `null` otherwise. |

### Fact index

`<state>/checks/facts.jsonl` is an append-only log of every judged fact, keyed by (screen, `cmd`, address text as
written in the plan, scope). The screen is the address of the last `open` that ran in the read's own tab before it
(empty for a tab with no `open` of its own). The scope is where the step reads, the tab and the current frame of that tab as in the
before-read rule (`"scope": "t2 top"`, `"t1 #panel"`; the tab alone for a `net`). A line has no `scope` for a read
in `t1` at top, where every run starts. A frame named by a placeholder keeps its placeholder, and a part the steps
cannot tell is the check's own (its id goes before it), so it never meets the fact of another check. It exists to make revisions visible, not to block them: it refuses nothing, and deleting it
loses the history (the report states its first date and line count). Before judging, `check run` looks up each fact
it asserts and adds flags to the verdict line and file:

| Flag | Meaning |
|---|---|
| `crashed` | The previous run of this check id never wrote its verdict. |
| `follows=<verdict>@<file>` | The last verdict on the same fact was not `verified-pass`. |
| `expect-changed` | The expectation differs from that earlier run's. A pass prints as `verified-pass (expect-changed after <verdict>)`. |
| `basis-changed` | The premise basis differs from that earlier run's. |

The same field addressed two ways is two facts. The index rolls to `facts.1.jsonl` at 4 MB, keeping the latest line
of every fact.

### `check report` and the lint

`check report <id>` prints the latest verdict of the id for `--site` (default `default`) as one block of at most
2,000 characters: the verdict line without the path, then `claim:`, `premises:`, `predicted vs seen:`, `how
verified:`, `attempts:`, `evidence:`, `unknown:` (what was not verified, the cap, whether writes may have left state
and the run's nonce to find it, the fact index's age) and `paths:`. Over the cap, items are cut from the end of
sections in a fixed order and marked `…(+N cut)`. Page text keeps its `p"..."` quoting.

`--lint` then re-checks the result files, the evidence pictures and the check file (while it exists) against their
SHA-256, and every seen answer line against the session journal of its attempt. Findings are lines `lint missing`,
`lint sha256-mismatch`, `lint outside`, `lint not-regular` or `lint too-big` followed by the kind and path; a line
not found in the journal is reported as `journal-missing <step> attempt=<n>` and is not a finding (journal writes are
best effort). The last line is `lint clean` or `lint findings=<n>`.

`--md <file>` writes the report again, as Markdown and uncapped: the verdict line as the title, then every section
of the report as a heading (`## claim:`) with its items as list items, with no 2,000-character cut and no
`…(+N cut)` markers. The picture of every evidence item is copied under `shots/` beside the file and embedded under
the item (`![ev1-1](shots/ev1-1.png)`); a picture that is gone, or a copy that does not land, is skipped, and the
embed stays. `## reproduce:` mirrors the plan of the check file, one line per step in run order, the steps of
`pre`, `evidence` and `cleanup` marked (`[pre] p1 mark`); a verdict whose check file names no readable plan
renders the single line `reproduce: the check has no plan file` instead. `## files:` names the verdict, the check
file and the result file of every attempt, each with its path and its SHA-256. The text block, the lint lines and
their exits are as before; the last line is then `md <path> shots=<n>`, the pictures that landed. A path that names
no file answers `bad md path` (exit 2, before anything runs) and an md that cannot be written
`md not written: <reason>` (exit 2, over the findings of the lint: the asked-for file is missing).

Exit: 0 (and lint clean), 1 (lint findings, or `verdict not readable: <file>`), 2 (`no verdict for check <id>`, a
bad id, a bad md path, or an md file not written).

## 4. Reason words and exit codes

### Exit codes of every command

| Exit | Meaning |
|---|---|
| 0 | OK. |
| 1 | Check false: a value differs, nothing found, a stale page, a failed plan step or check verdict. |
| 2 | Usage: a bad command line, a refused plan or check file, a bad `sites.json`, a state directory inside a git work tree, a bad key, a tab that never came, a frame name the command does not take, a layer address in a frame the layer does not serve. |
| 3 | Site or host unavailable: login expired, a login renewed under the running host, site unreachable, browser missing, no profile, the current tab or the tab named closed, a frame on another origin, a frame the browser gives no access to. |
| 4 | Timeout or busy: a command timed out, the host queue was busy for more than 5 s, the site did not answer in time. |

An option that takes a value never takes another option for it. A word that starts with `--` in the place of the
value is refused with the line of that option (exit 2): `--site needs a site name`, `--session needs a session name`,
`--context needs an address`, `--md needs a path`, `--plan needs a path`, `--ctrf needs a path`, `--from needs a
step`, `--steps needs a range`, `--name needs a test name`, `--screens needs a comma list of screens`, `--dir needs a
directory`, `--block needs a path`, `--download-host needs a host`, `--tolerance needs a tolerance of 0-255`;
`--pad` answers `--pad takes whole pixels from 0 to 500`. An option at the end of the line with no word after it is
refused by the command line's own message (`Required argument missing for option: '--site'.`, exit 2), except
`--context`, which answers its line (see [`shot`](#shot)).

A host that is stopping (`uicheck stop`, or its idle time is up) takes no new command: a command that reaches it
then is answered `host leaving: run the command again` (exit 3) and did not run. A command already queued behind
`stop` whose turn comes after it is answered the same and does not run either; a command whose wait in the queue the
stop ends gets no answer and its connection closes. The host answers `host leaving` only to a command that did not run.
It keeps answering so until its browser has closed, also when the client of `stop` went away before its answer. The command line waits up to 15 s for that host to be gone and sends the command once more, to a
new host; the answer of that second try is the answer. A stopping host answers the commands it still serves and
closes their connections after 3 s at most; the start of the browser driver, the close of the browser on a restart
and the end of the driver each have a bound of their own. A driver whose end or start outlived its bound stays
counted until it returns; while more than 2 are counted, no new driver starts and a command that needs the browser
answers `browser not started` (exit 3).

### Step reason words (`why`)

Each non-pass step carries one word; its class decides what `check run` does. Words marked "check" are produced
only inside `check run`; a plain `plan run` reports those answers under the generic word (`timeout`, `site`,
`usage`).

| Word | Class | Meaning |
|---|---|---|
| `timeout` | env-transient | A command timed out (exit 4 with no more specific word). |
| `busy` | env-transient | check: the host was busy, or an attempt's session could not be started. |
| `not-ready` | env-transient | check: the layer's screen did not become ready. |
| `site-timeout` | env-transient | The site did not answer a navigation or the login probe in time (exit 4). |
| `site-refused` | env-transient | The connection was refused, dropped or reset after the second try (exit 3). |
| `site-error` | env-transient | check: `open` answered `status=` 500-599 and the step did not expect a status. |
| `restart` | env-transient | The browser restarted after a `mark` (the marks are lost), or at any step of a check with a `tab` or `frame` step. |
| `run-time` | env-transient | The plan's `run_s` (or cleanup's 60 s) ran out before the step. |
| `login` | env-terminal | check: the login expired, was renewed under the running host, or the saved login was refused. Also covers a session limit or a probe selector that no longer matches. |
| `setup` | env-terminal | check: no profile for the site, or the browser is not installed. |
| `site` | env-terminal | Any other exit 3 (in a plain plan run this includes a lost login and a missing browser). |
| `stopped` | env-terminal | The run was interrupted, or the step was skipped after an earlier stop. |
| `miss` | grounding | The address did not resolve: `unknown field`, `not found`, `0 matches`, an unknown ref. Files an ask. |
| `frame-gone` | grounding | The current frame of the tab went (`frame gone:`), also when the step expected a miss. Files an ask. |
| `hidden` | grounding | The element exists but is not shown (`not shown:`, `0 visible;`) or cannot take the focus of a `press` (`no focus:`). Files an ask. |
| `ambiguous` | grounding | check: the address matched several elements. |
| `stale-ref` | grounding | check: a `ref:` that no longer exists (exit 2). |
| `cut` | grounding | The value quote was cut, so it cannot equal the expectation. |
| `judge` | grounding | The answer could not be judged; the run stops. |
| `value` | prediction | `value`/`not` differs, or `open` named another status. |
| `num` | prediction | The number is outside `num` +- `tol`, or is not a number. |
| `rows` | prediction | The row count differs. |
| `net` | prediction | No request matched, or a status or path value differs. |
| `errors` | prediction | More console or page errors than allowed. |
| `stale` | prediction | The cache verdict differs from `stale`. |
| `count` | prediction | A `net` or `find` count differs. |
| `dialog` | prediction | A native dialog of the page that no arm answered came while the step ran. In a check this ends the check at once as `unverified reason=dialog` (below); it takes no triage, no second routes and no rerun. |
| `exit` | prediction | The exit code differs from `expect.exit` (or from 0). |
| `usage` | caller | The host refused the step's words at run time (a bad selector, for example). |
| `no-pass` | - | Cleanup skipped because no main step passed and nothing was written. |

`press` and `tab` add no word of their own; `frame` adds `frame-gone`. `no focus: <addr>` of a `press` with an
address (exit 1) is `hidden`. `no frame <name>` and `no focus in frame:` (exit 1) are `miss`; a frame on another
origin and an unreadable frame (exit 3) are `site`. A closed tab or browser (exit 3) is `site`, so it stops a plan
and blocks a check; a tab that never came and the last tab closed (exit 2) are `usage`. The lines are in
[Keys](#8-keys-press), [Tabs](#10-tabs) and [Frames](#11-frames).

### Verdict reason words (`reason=` of `check run`)

| Word | Meaning for you |
|---|---|
| `single-route` | All steps passed but no second route was defined: add a `verify` route. |
| `no-before` | The before-read rule capped the verdict: add a differing read before the first write, or `"before": "none"`. |
| `routes-differ` | The main read and a second route disagree: a reading problem; look at both. |
| `route-miss` | A second route could not read its fact, for a reason other than a busy host: fix the route (`next=revise`). |
| `write-ran` | A rerun was needed but a write had run: check the state by hand before rerunning. |
| `state-left` | The rerun's `pre` failed after an earlier write: the first attempt probably left state behind. |
| `no-rerun` | A prediction miss with no attempt left for the triage rerun (`limits.attempts` 1). |
| `site-down` | Every attempt met `site-timeout`, `site-refused` or `site-error`: wait and run later (exit 4). |
| `stale`, `errors`, `build` | Triage step 1 found the environment at fault: a stale page, unexpected errors, another build. |
| `interrupted` | The run was stopped from outside; what was sent may have landed. |
| `untriaged` | The plan run failed internally; see `check failed: <kind>`. |
| any step word | The first non-pass's own word, for `blocked` (env-terminal, grounding), `usage`, and env-transient words other than the `site-*` ones when attempts were used up. |

## 5. Addresses

Every command that works on an element (`get`, `set`, `act`, `hover`, `press`, `shot`) and `tree` takes one address,
resolved in the current frame of the current tab (see [Frames](#11-frames)). The core knows these forms:

```text
address = "role:" role [ "[name=" quoted "]" ]
        | "testid:" id
        | "css:" selector
        | "ref:" reference
        | text
```

- `role:` is a role with an optional accessible name: `role:button[name="Save"]`. An empty role is refused
  (`bad role address: <addr>`, exit 2).
- `testid:<id>` is the `[data-testid="<id>"]` of the element; an empty id is refused (`bad testid address:
  <addr>`, exit 2).
- `css:<selector>` is a Playwright selector; the selector list takes one `css:` prefix for the whole list
  (`'css:.a, .b'`). A selector the browser refuses answers `bad selector: <addr>` (exit 2); a selector list
  with a second `css:` in it answers the same and adds `(one css: prefix for the whole selector list)`. An
  empty selector is refused (`bad css address: <addr>`).
- `ref:e12` is a reference of the table that the `find` and `tree` commands of the session build. A listing adds to
  the table, an element listed again keeps its first reference, and the numbers keep counting. The table is dropped
  when a tab of the session loads a new document (an `open`, of the same URL too, a reload, a form submit, a
  navigation of the site's own), not on a change within the document (a fragment, `history.pushState`) and not when
  a frame navigates. A switch of the tab or of the frame and a restart of the page or the browser drop it as well
  (see [`find`](#7-find) and [Frames](#11-frames)). A reference that is not in the table answers
  `unknown ref: <ref> (run find or tree)` (exit 2), and without a session (a parked test)
  `ref needs a session: <ref>` (exit 2).
- Bare text means `find`: the elements whose name or shown text holds the text (see [`find`](#7-find)). Several
  matches answer the matches and `(ambiguous: use a ref)` (exit 2), or `(ambiguous: use a ref or a field address)`
  when the layer knows a field for the text too.

An address that names several elements resolves to its first one, and the answer of the command says how many
there were (` (1 of <n>)`), except a count (below).

### The suffix of a read

A `css:`, `role:` or `testid:` address may carry a suffix that asks a read of the element. The suffix is a
grammar of the core addresses alone; the command that answers it is `get`
(see [Reads and writes](#6-reads-and-writes-get-set-and-act)):

```text
suffix     = "@count" | "@box" | "@state" | "@style:" properties
properties = property { "," property }
property   = lower-case letter or "-", 1-8 properties, no white space
```

- The split is at the last `@` outside quotes and brackets whose word after it is a suffix in full. An `@`
  inside a quote (a backslash inside a quote escapes the next character, so an escaped quote does not close it)
  or inside `[...]` is part of the address. On a `testid:` address every other `@` stays part of the id, which
  may carry `@`; on a `css:` or `role:` address any other `@` outside quotes and brackets is a suffix the
  grammar does not know and is refused (`bad suffix: <addr>`, exit 2, the address as typed). A backslash
  outside a quote is an ordinary character.
- A `ref:` address and bare text never carry a suffix: an `@` there is part of the reference or of the text.
- The suffix is split only after the site layer declined the address as typed: a layer address (`View.Field`,
  an action, a dashboard cell, `Widget[...]`) is resolved by the site layer and never sees the suffix parser.
- A suffix read answers what is there now: it never waits for the element, and it is never retried
  (see [`--within`](#within-the-wait-of-a-read)).

## 6. Reads and writes: `get`, `set` and `act`

```sh
uicheck get <addr> [--within <seconds>]
uicheck set <addr> <value>
uicheck act <addr>
uicheck hover <addr>
```

The word counts are strict, and a stray word is refused before anything touches the page: `get`, `act` and `hover`
take the address alone, `set` the address and the value. The refusal names the command, never the address
(`act takes one argument`, `get takes one argument`, `set takes two arguments`, exit 2); `shot` is as strict
(`shot takes one argument`), and `press` takes a key and maybe an address (see [Keys](#8-keys-press)). In a `do`
the whole call is refused up front, before the first step runs (`bad step 2: get takes one argument`); a step
whose `--within` pair the command line cannot read is refused as `bad step 1: bad arguments`. A plan refuses a
step with extra fields when it loads. When the site layer answers an address directly, the address takes no
other word (`set takes one argument for this address`, exit 2).

### `open`

`open` goes to the target and answers `opened <url>`, with ` status=<n>` from 400 on and ` build=p"<b>"` (see
[`build`](#build)). A page with unsaved changes asks before it is left (`beforeunload`): the `open` of a session
accepts that question of its own navigation, and the answer says it with `; left unsaved changes on t1 <url>`, the
tab and the page that was left. An armed answer of the session wins over that (see
[Native dialogs](#12-native-dialogs)).

| Line | Exit | Why (`check run`) |
|---|---|---|
| `opened <url> ...`, `opened <url> ...; left unsaved changes on t1 <url>` | 0 | - |
| `open cancelled: page kept (beforeunload dismissed)` (an armed `dialog dismiss`; the page stays where it was) | 1 | `exit` |
| `open aborted: net::ERR_ABORTED; page at <url>` (the browser cancelled the navigation, for example on a 204 answer) | 1 | `exit` |
| `open needs a URL`, `open needs an http or https URL` | 2 | `usage` |
| `site unavailable: <origin>` (the connection was refused or failed otherwise, after the second try) | 3 | `site-refused` |
| `site timeout: <origin>` | 4 | `site-timeout` |

### `get`

Without a suffix, `get` reads the element and answers its value as page text, one quote `p"..."`: an `input`,
a `textarea` or a `select` gives its value, a checkbox or a radio answers `p"checked"` or `p"unchecked"`,
anything else the text it shows. With a suffix (see [The suffix of a read](#the-suffix-of-a-read)) it answers
the read the suffix asks for:

| Suffix | Answer |
|---|---|
| `@count` | `<n> (visible <v>)`: the elements the whole address matches, and the visible ones among its first 50. Zero is data: exit 0, answered at once, with no wait for an element. |
| `@box` | `box x=.. y=.. w=.. h=..` in whole pixels. The first match has no box (it is not shown): `box hidden` (exit 1). |
| `@state` | The words of the first match that apply, joined by `, `, in this order: `disabled`, `read-only`, `visible` or `hidden`, `checked`, `unchecked` or `mixed`, `expanded` or `collapsed`, `focused`. |
| `@style:<properties>` | One `p: value` per property, joined by `; `: the computed values as the page gives them, as it gives them, never converted. A property the element does not set answers an empty value. |

A `@box`, `@state` or `@style` on an address that names several elements reads the first and adds ` (1 of <n>)`; a
`@count` reads the whole address and never adds it. An element that is not there answers `not found: <addr>`
(exit 1) as without the suffix. A suffix read never waits: `--within` retries nothing on it. Every page call
behind a read is bounded: a page whose script is stuck answers `timeout: get` (exit 4), never hangs.

`disabled` is a native control that is disabled (on its own or by its fieldset), or an element whose nearest
`aria-disabled` (its own or an ancestor's) says `true`. `read-only` is an `input` other than a checkbox or a radio,
or a `textarea`, marked read-only, or a `textbox`, `grid`, `gridcell`, `columnheader` or `rowheader` whose own
`aria-readonly` says `true`.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `p"<value>"`, `<n> (visible <v>)`, `box x=.. y=.. w=.. h=..`, `visible, ...`, `p: value; ...` | 0 | - |
| `not found: <addr>`, `0 matches: "<text>"` | 1 | `miss` (files an ask) |
| `box hidden` | 1 | the expectation's (`exit` with no content key) |
| `get needs an address`, `get takes one argument`, `bad suffix: <addr>`, `bad role address: <addr>`, `bad testid address: <addr>`, `bad css address: <addr>`, `bad selector: <addr>`, `unknown ref: <ref> (run find or tree)`, `ref needs a session: <ref>`, `--within takes seconds above 0 and at most 30` | 2 | `usage` |
| `timeout: get` | 4 | `timeout` |

### `set`

`set` writes the value into the element and answers `set <addr>="<value>"`, the value echoed as the agent's own
text (a quote, cut to 80 characters). A `select` takes the value of an option or the label of one; a checkbox
or a radio takes `true`, `on` or `checked` (any case) as checked; anything else is filled.

A target that is there but takes no input answers `disabled: <addr>` or `read-only: <addr>` (exit 1, the words of
[`@state`](#get)) and nothing is written. It is read again for up to 1.5 s first, so a control the page enables
within that time is not refused.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `set <addr>="<value>"` | 0 | - |
| `not found: <addr>` | 1 | `miss` (files an ask) |
| `disabled: <addr>`, `read-only: <addr>` | 1 | `exit` |
| `no option: "<value>"; options: p"a", p"b"` (an [`acuui` dropdown](#fields-and-actions-of-an-acuui-screen)) | 1 | `exit` |
| `set needs a value`, `set takes two arguments`, `set takes one argument for this address`, `suffixes are for reads`, `bad suffix: <addr>`, `bad role address: <addr>`, `bad testid address: <addr>`, `bad css address: <addr>`, `bad selector: <addr>`, `unknown ref: <ref> (run find or tree)`, `ref needs a session: <ref>` | 2 | `usage` |
| `timeout: set` | 4 | `timeout` |

A valid suffix on a `set` is refused before the element is waited for (`suffixes are for reads`, exit 2), and
the journal keeps nothing of the step.

### `act`

`act` clicks the first element of the address and answers `clicked <addr>`. An element that is not there
answers `not found: <addr>` (exit 1) after its wait. The click has 10 s; an act that answered 0 first waits
briefly for a page the click may open, so a popup it opened is named by its own answer
(see [Answer notes](#answer-notes)). A target that is there but disabled answers `disabled: <addr>` (exit 1) and
is not clicked, after the same 1.5 s as for `set`; a read-only target is clicked.

A click whose page work outlasts the click limit answers
`timeout: act (the click may have been delivered: check before repeating)` (exit 4, why `timeout`): the click
was delivered or may have been, and the page's own work on it may still be going on. Read the page (a `get`)
before repeating the act, never blindly click again; the line is fixed words, so no text of the failure or of
the page reaches it.

A valid suffix on an `act` is refused before the element is waited for (`suffixes are for reads`, exit 2), and
the journal keeps nothing of the step.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `clicked <addr>`, `clicked <action> (via menu p"<button>")` | 0 | - |
| `not found: <addr>`, `not found: <action> (menu p"<button>" did not show it)` | 1 | `miss` (files an ask) |
| `disabled: <addr>` | 1 | `exit` |
| `act needs an address`, `act takes one argument`, `suffixes are for reads`, `bad suffix: <addr>`, `bad role address: <addr>`, `bad testid address: <addr>`, `bad css address: <addr>`, `bad selector: <addr>`, `unknown ref: <ref> (run find or tree)`, `ref needs a session: <ref>` | 2 | `usage` |
| `timeout: act (the click may have been delivered: check before repeating)` | 4 | `timeout` |

### `hover`

`hover` moves the mouse over the first element of the address and answers the tooltip the page names for it:
`hovered <addr>; tooltip p"<text>"`, or `hovered <addr>; no tooltip`. The tooltip is the element's `title`, else
the text of the first element its `aria-describedby` names that has any; it is read as it is after the move, with no
wait for a tooltip to appear, white space collapsed and cut to 512 characters. An element that is not there answers
`not found: <addr>` (exit 1) after its wait. A valid suffix is refused (`suffixes are for reads`, exit 2).

In a plan `{"id": "s5", "cmd": "hover", "addr": "testid:help"}` is a read: it may wait with `within_s`, and its
`expect` takes `exit` and `within_s` alone. `park` does not replay a `hover` step.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `hovered <addr>; tooltip p"<text>"`, `hovered <addr>; no tooltip` | 0 | - |
| `not found: <addr>` | 1 | `miss` (files an ask) |
| `hover needs an address`, `hover takes one argument`, `suffixes are for reads` | 2 | `usage` |
| `timeout: hover` | 4 | `timeout` |

### Fields and actions of an `acuui` screen

**A disabled or read-only field.** The state of a control of a form may sit beside the element that is written. For
a `View.Field` address, `set` and `act` also read `aria-disabled` and `aria-readonly` on the wrapper of the field
and on the containers between its form controls and that wrapper: `disabled: <addr>` for both commands,
`read-only: <addr>` for `set` (exit 1). A cell (`View[row].Field`), an action and a core address are judged by their
own element alone.

**A dropdown.** A `set` of a `View.Field` whose wrapper holds options (`role="option"`) takes the text of one of
them, whole, in any case. Another value writes nothing and answers `no option: "<value>"; options: p"a", p"b"`
(exit 1), with at most 24 options. A field with no options on the page, and an empty value, are written as any
other.

**The message of a field.** `get <View.Field>@message`, or `get 'View[row].Field@message'`, reads the warning or
the error of a field or a cell without a hover: `warning p"<text>"`, `error p"<text>"` or `none` (exit 0). The text
is the `title` of the element, else the text its `aria-describedby` names, on the element or on the form control in
it, cut to 512 characters; `aria-invalid="true"` makes the message an error. A field that names no element answers
`not found: <addr>` (exit 1), never `none`. Any other command with `@message` is refused
(`@message is a read: it answers get only: <addr>`, exit 2). The answer is no quote alone, so `value`, `not` and
`num` of a plan do not compare it.

**An action in a closed or made-on-click menu.** `act <action>` whose toolbar element is hidden in a closed menu
clicks the button that owns the menu, then the item, and answers `clicked <action> (via menu p"<button>")`. A
toolbar item that exists only after its menu is opened (the 2026 R2 toolbar: the wrapper names the parent action in
`parentActionName`) is reached the same way: the parent action's element is clicked, the item is waited for and
clicked, and the answer names the menu in the same form. The button name is its `aria-label`, else its `title`, else
the text of its `tooltip-content` element, else its text without the menu items; the quote trims and collapses
spaces. A menu that does not show the item within 3 s of that click answers `not found: <action> (menu p"<button>"
did not show it)` (exit 1). A hidden item that no button owns, or an action whose parent element is not shown,
keeps the plain `not found: <action>`. `map` marks an action that sits in the menu of another one with ` (menu)`.

### `shot`

```sh
uicheck shot <addr> [--context <ancestor addr>] [--mark] [--pad <px>]
```

`shot` takes the picture of one element and answers `<path> <w>x<h> tokens=<n>`: the size and the
price of the picture that is delivered, never of the element alone. The options may stand wherever
the words stand, and the strict word count counts the address alone: a second address is still one
word too many (`shot takes one argument`).

- Without the options the picture is of the element alone, as it always was.
- `--context <addr>` names an ancestor of the element: the picture covers the ancestor, and its box
  is the size the answer says. The address is resolved and waited for as the address of the command
  is (the site layer, the suffixes, the wait), inside the checks the shot seals around its picture;
  an ancestor that does not resolve answers its own failure (`not found: <addr>`, exit 1) and
  nothing of the page is touched. A suffix on it is refused (`suffixes are for reads`, exit 2): the
  ancestor of a picture is an element, and it is not read.
- `--pad <px>` grows the picture of an element that has no ancestor by whole pixels on every side,
  from 0 to 500 (`--pad takes whole pixels from 0 to 500`, exit 2; a word that names no number at
  the end of the words is the same refusal). The picture is taken of the whole document, clipped to
  the box of the element grown by the padding, and the browser cuts it at the edges of the
  document: a padding that runs past an edge gives the picture that is there, and the answer says
  its size.
- A `--mark` without a `--pad` of its own grows the picture by the padding of a shot that names
  none, 40 pixels. A shot without any of the options never grows.
- `--context` that names no address — the word after it is missing, or it is another option (a word
  that starts with the dashes of an option) — is refused before the browser comes up
  (`--context needs an address`, exit 2). A `--pad` whose word is another option is refused the same
  way (`--pad takes whole pixels from 0 to 500`, exit 2). These refusals go before the refusal of
  `--pad` and `--context` together.
- `--pad` and `--context` do not go together, whichever pad is given, as long as the `--context` names
  an address: the padding pads the picture of an element that has no ancestor
  (`--pad and --context do not go together`, exit 2). A `--context` that names no address is refused
  first (the line above).
- `--mark` outlines the element in the picture through an attribute the shot sets on it and takes
  away again before the answer: the page is as it was, whatever became of the picture, and the
  answer ends ` marked <addr>`, the address as the command was given it. An element without a box
  (a hidden one) has no picture to grow (`box hidden`, exit 1).

The picture is written only once the answer of the command is settled: a shot refused after its
picture was taken leaves no file behind (see [Frames](#11-frames)).

### `--within`: the wait of a read

`find` and `get` take `--within <seconds>` on the command line (in a `do`, the pair of words rides the step,
wherever it stands among its words). The seconds are more than 0 and at most 30, as invariant text (`2`,
`1.5`): any other word is refused by the command line before a host is started
(`--within takes seconds above 0 and at most 30`, exit 2).

With the option, a read that misses is read again on the rhythm of the plan's retries, one tick of 250 ms
between the tries, until the seconds are up. A miss that waiting may improve is, for a `get`, the element that
is not there yet (`not found: <addr>`), the bare text that matches nothing (`0 matches: "<text>"`) and the
layer's hidden-field answer (`0 visible; ...`); for a `find`, nothing the page shows, the hidden fields
included. A usage failure (a bad address, a bad suffix, a bad option), a refused frame and a lost page never
retry, and a suffix read never retries.

The answer of the try that ended the tries carries the wait: the line ends ` waited-<ms>` — the whole
milliseconds from the first send to that try, cut at the millisecond — only when a try was waited for. A read
that answers at once answers as it does without the option, with no word.

## 7. `find`

```sh
uicheck find <text> [--within <seconds>]
```

`find` looks for the elements whose accessible name holds the text (the first word of the command) and answers
them as one list: `2 matches: button p"Save" e12; ...` — the role, the name as page text and the reference of
each match. The references are added to the session's table, which lives until the page navigates, and exist
only there (see [Addresses](#5-addresses)); a find with more matches than the answer shows spills the rest
(`+N more`). In a plan: `{"id": "s8", "cmd": "find", "value": "Saved"}`.

The case of the text does not matter. Besides the name, the shown text counts for items and controls: `listitem`,
`menuitem`, `menuitemcheckbox`, `menuitemradio`, `option`, `tab`, `treeitem`, `button`, `link`, `checkbox`, `radio`
and `switch`, also when a plain text line right under one holds it. The match is then the element, never the text
line: it is listed with the shown text, and its reference acts on the element. A match by shown text inside a grid,
a table or a tree grid counts only when nothing else matches.

Nothing the page shows answers `0 matches: "<text>"` (exit 1). When the layer knows fields the page does not
tie the text to, the answer names them instead: `0 visible; 1 hidden: p"Via" on tab p"Ship" (act Ship)` — act
on what it names, then ask again. With `--within <seconds>`
(see [`--within`](#within-the-wait-of-a-read)) the find is retried until the seconds are up, and the answer of
the try that ended it carries ` waited-<ms>`.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `1 match: ...`, `2 matches: ...` | 0 | - |
| `0 matches: "<text>"` | 1 | `miss` (files an ask) |
| `0 visible; <n> hidden: ...` | 1 | `hidden` (files an ask) |
| `... (ambiguous: use a ref)`, `... (ambiguous: use a ref or a field address)` | 2 | `ambiguous` |
| `find needs a text`, `--within takes seconds above 0 and at most 30` | 2 | `usage` |
| `timeout: find` | 4 | `timeout` |

## 8. Keys: `press`

```sh
uicheck press <key> [<addr>]
```

In a plan: `{"id": "s4", "cmd": "press", "value": "Escape"}`, or with `"addr"` for the element.

### The key

```text
key      = [ modifier "+" ... ] last
modifier = "Alt" | "Control" | "ControlOrMeta" | "Meta" | "Shift"
last     = name | modifier | character
```

- A modifier appears at most once and only before the last part: `Control+Shift+s`, `Alt+ArrowDown`, `Shift+F`.
  `Control+Control+s`, `Shift+Shift` and `s+Control` are refused.
- A name is a key of Playwright's US keyboard: `Escape Enter Tab Backspace Delete Insert Space Home End PageUp
  PageDown ArrowLeft ArrowUp ArrowRight ArrowDown Backquote Minus Equal Backslash BracketLeft BracketRight Semicolon
  Quote Comma Period Slash CapsLock NumLock ScrollLock PrintScreen Pause ContextMenu`, `F1`-`F12`, `Digit0`-`Digit9`,
  `KeyA`-`KeyZ`, `Numpad0`-`Numpad9`, `NumpadDivide NumpadMultiply NumpadSubtract NumpadAdd NumpadDecimal
  NumpadEnter`, and the sided modifiers `ShiftLeft ShiftRight ControlLeft ControlRight AltLeft AltRight MetaLeft
  MetaRight`. The media and volume keys are not in it.
- A character is one printable ASCII character other than the space, `"` and `\` (`s`, `F`, `1`, `+`); press those
  three as `Space`, `Quote` and `Backslash`. A `+` that starts a part is the character: `+` and `Control++` are
  accepted.
- Names are case-sensitive, as Playwright reads them: `ctrl+s` and `escape` are refused. A key holds at most 64
  characters.

The words are checked before the browser comes up, so a refused key never reaches the page.

### With and without an address

- With an address, the element is resolved and waited for as `act` does, focused, and the key is pressed on it. The
  answer names the address as typed: `pressed Enter on css:#go`; several elements of a `css:` address add
  ` (1 of 2)` as `act` does. An address that misses, is not shown or is ambiguous answers as `act` answers for it.
- Once focused, the element must hold the focus: its document has the focus of the page, and the focus is on the
  element or inside it. Otherwise no key is sent and the answer is `no focus: <addr>` (exit 1). An element that
  cannot take the focus is refused in this way, and the key never goes to whatever holds the focus instead: a block
  with no `tabindex`, an input that is attached but not displayed, a paragraph inside an editable block (address
  the editable block). A page whose script makes the focus fail is refused too. A container is pressed while
  something inside it has the focus, and the key goes to that element: `css:body` always counts as such a container.
- Without an address, the key goes to the element that has the focus, and the answer names that element as page
  text: `pressed a on focused p"textbox Customer name"`. The element is named before the key is pressed (a `Tab`
  names the element the key left): the name is the focus the command saw, and a page that moves its focus by
  script between that look and the key gets the key on another element than the one named. The name is its role
  and accessible name, else its role and `#id`, else its `#id`, else its role or tag, followed into a shadow root, cut to 60 characters. A page whose description is
  longer than the script can make answers the fixed word `element`, unquoted. On a page of a site layer that is not
  ready yet, the press waits for it as an address would.
- A press that answered 0 waits for a page it may open, as `act` does (see [Answer notes](#answer-notes)).

A press may take 10 s; with an address, the focus and the key share that time. A press that does not come back
with an answer (a timeout, a failure, a stop) after its key was sent may have left a key down in the browser (a
plain key or a modifier): the page of the session is marked dead, and the next command gets a fresh context and
page and answers `page restarted: reopened <url>, marks lost; ...`. A press that ends before its key (an address
that misses or is refused, a bad key, a focus that does not come in time) leaves the page as it is. In a frame
that goes away after the key was sent, the answer is `browser closed: run the command again` (exit 3), not
`frame gone: press`: the page is restarted first.

In a plan a `press` is a write unless a check marks it `"effect": "read"` (see [Checks](#3-checks-uicheck-check1)).

| Line | Exit | Why (`check run`) |
|---|---|---|
| `pressed <key> on <addr>`, `pressed <key> on focused p"..."` | 0 | - |
| `press needs a key`, `press takes a key and maybe an address` | 2 | `usage` |
| `bad key: "<key>"` (the key as your own text, escaped, cut to 40 characters) | 2 | `usage` (a plan refuses it before the run: `step <id>: bad key`) |
| `not found: <addr>`, `0 matches: "<text>"`, `not shown: <addr>`, `no focus: <addr>` | 1 | `miss`, `hidden` (files an ask) |
| `timeout: press` | 4 | `timeout` |

## 9. Menus: `menu`

`menu 'File > Recent > Budget'` walks a path of visible menu items, `>`-separated, and acts on the leaf. Matching
is case- and space-tolerant per segment; each segment names a visible item of the level it opens.

- The walk answers `menu path ok (3)` — the segment count — exit 0, and the leaf did its work (`#hit` records it:
  `p"File/Recent/Budget"`).
- A stop answers exactly `menu stopped at "Absent" (2 of 3), items: p"Report", p"Budget"` and exit 1: the levels
  completed, the segment as typed, and the items of that level in page order. The leaf is never acted on.
- No page open: `menu stopped at "a" (0 of 2), items: none`, exit 1. Not a walk (`menu`, `menu ""`, a stray `>`):
  `menu needs a path`, exit 2.

## 10. Tabs

Every page of a session's browser context is a tab: the page of the session is `t1`, and each page the site opens
(a `target="_blank"` link, with or without `rel="noopener"`, a `window.open`, a popup window) or `tab new` opens is
the next number, in the order the pages came. A number is never reused within the context. One tab is current: the
page commands (`open`, `get`, `set`, `act`, `hover`, `press`, `find`, `tree`, `shot`, `cache`), `net` and `errors`
work on it. Opening a tab never changes the current tab, except `tab new`.

- A window the site opens by name is reused: a second `window.open` to the same name opens no new tab.
- A page that replaces itself in place (a redirect, `location.replace`) stays the same tab, and no note says so.
- `window.open('')` is a tab at `about:blank`.

### The cap

At most 8 tabs are open. A page past the cap closes the oldest tab that is not current, and the next answer says
`closed tab t2 (cap)`. Pages that come while uicheck makes a page of its own (the login probe, `tab new`) are held
until it is made; past 8 held pages the rest are closed at once and the next answer says `3 new tabs closed (cap)`.

A page uicheck makes for itself is never a tab:

- Pages the page of the login probe opens, and pages those open, are kept aside until the probe ends and then
  closed; none becomes a tab or a note. One the browser reports only after its opener was closed can still come as
  a tab.
- A `tab new` whose page did not come in time, or that was stopped, lets its page go: the page is closed whenever it
  comes, however late, and is never a tab. Pages of the site that come in the next 3 s are named one answer later.
  Until the late page has come, a page that tells no opener may be it: it is held 30 s at most from when it came, and
  comes as a tab after that. When the browser never ends making the late page, this holds for the rest of the session.

### Answer notes

Every answer of a browser command ends with what happened to the tabs since the last answer, once, each note after
`; `:

| Note | Meaning |
|---|---|
| `opened tab t2 <url>` | A tab came. ` loading` follows the URL when its document had not loaded in time (below). |
| `closed tab t2` | The site closed the tab. |
| `closed tab t2 (crashed)`, `closed tab t2 (cap)` | The page crashed, or the cap closed it. |
| `closed tab t2 (unfollowed)` | The site layer could not follow the page, so it was closed: no command could read it. |
| `2 other tabs lost` | A restart or a cache clear replaced the browser context (below). |
| `3 new tabs closed (cap)` | Pages closed at once past the cap of held pages. |
| `+4 more tab notes: tabs` | At most 8 notes are shown; run `tabs` for the state. |
| `; dialog confirm t1 p"Save changes?" dismissed` | A native dialog of the session no arm answered; see [Native dialogs](#12-native-dialogs). |

A tab `tab new` opened or `tab close` closed is said in that answer, never again as a note.

The URL of a tab is page text and shows as a restart shows it: the origin, quoted unless it is the origin of the
site, and the path without its query, fragment and matrix parameters, quoted when it holds a character that may not
reach an answer (`https://shop.example.test/orders/42`, `p"https://other.example"/x`). `about:blank` shows as it is;
another scheme shows as a quote of the scheme alone (`p"data:"`).

A gesture (`act`, `press`) that answered 0 first waits up to 300 ms for a page it may open, so the popup it opened
is named by its own answer: `clicked css:#open; opened tab t2 https://shop.example.test/orders/42/print`. Then every
answer that names new tabs waits for their documents (DOMContentLoaded), at most 2 s for all of them together; a
document that has not loaded by then is named ` loading`. A popup that comes later is named by the next answer.

The notes stay in the visible part of an answer that spills or is cut: they follow the hint of the spill or of the
list, `... … (spilled <path>; uicheck more 4); opened tab t2 <url>`, and the answer keeps its size limit. The
`spill` field of a plan result names the spill without the notes.

### Commands

```sh
uicheck tab <n>
uicheck tab new <target>
uicheck tab close <n>
uicheck tabs
uicheck net --all-tabs <glob> [<json path>]
```

A tab is named `t2` or `2` (a whole number from 1, at most 9 digits). Other words are refused before the browser
comes up: `tab takes t<n>, new <target> or close t<n>` (exit 2).

- `tab <n>` makes the tab current: `switched to t2 <url>`. A tab that has not come yet is waited for 2 s (a gesture
  may have opened it).
- `tab new <target>` opens the target in a new tab, as `open` opens it (the same target forms), and makes it current
  once the open answered 0: `new tab t3: opened <url> ...`. A target that names no page makes no tab
  (`open needs an http or https URL`, exit 2). An open that answered anything else closes the new tab and keeps the
  current one: `new tab failed: <the open's answer>; current t1`, with the open's exit.
- `tab close <n>` closes a tab (it waits a short time for the close; the close goes on alone after it):
  `closed tab t2; current t1`. Closing the current tab leaves no current tab: `closed tab t2; no current tab: open
  tabs t1, switch with tab <n>`. The last open tab is never closed: `stop` ends the session.
- `tabs` lists the open tabs in the order they came and names the current one: `2 tabs, current t1: t1 <url>; t2
  <url>`, or `current none`. It takes no words.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `switched to t2 <url>`, `new tab t3: opened ...`, `closed tab t2; ...` | 0 | - |
| `tab takes t<n>, new <target> or close t<n>`, `tabs takes no arguments` | 2 | `usage` |
| `no tab t5: open tabs t1 t2` (the tab never came) | 2 | `usage` |
| `tab t1 is the last tab: stop ends the session` | 2 | `usage` |
| `tab t2 closed: open tabs t1` (the tab came and went) | 3 | `site` |
| `new tab failed: <answer>; current t1` | the open's | the plain word of that exit (`usage`, `site`, `timeout`): the line does not start with the open's own words |

### When the current tab is gone

When the current tab closed (you closed it, or the site did) while other tabs are open, every command that works on
the current tab, `mark` included, runs nothing and answers `tab t2 closed: open tabs t1, switch with tab <n>`
(exit 3) until `tab <n>` makes another tab current. When no tab is left, a page command answers `browser closed: run
the command again` (exit 3), and the next command restarts the page.

A read (`get`, `hover`, `find`, `net`, `errors`, `open`, ...) whose tab closes while it runs answers the same, never a
result read from no tab or from another tab. A write (`set`, `act`, `press`) keeps its own answer, and the next answer
says that the tab closed.

### `net`, `errors` and `mark`

Each tab has its own net table and its own errors, from its start: the document request of a popup, its first
requests and the errors of its first script are in its tables. A dedicated worker's requests go to the tab of the
page that started it.

- `net <glob>` and `errors` read the current tab. `errors` answers `... since mark <n>`, where `<n>` is the mark the
  tab's tables start at: the last `mark`, or the session's mark when the tab came.
- `net --all-tabs <glob> [<json path>]` reads every open tab with one wait and names each match by its tab, in the
  order of the tabs: `2 matches: t1 GET /api/ping 200 ...; t2 GET /api/ping 200 ...`. The option counts only as the
  first word after `net`; a plan refuses it, and a parked test does not replay such a step.
- `mark` gives the next mark of the session and empties the tables of every open tab, not only the current one: a
  tab switched to after a mark shows nothing older.
- A tab's net table keeps at most 5000 rows and its errors at most 1000 texts; past that the oldest go. `net` then
  says so after the count, `12 matches, 340 older rows dropped: ...` (also `0 matches, 340 older rows dropped`):
  a plan or check expectation on that answer does not pass (`net`), a second route does not count as read, and a
  parked test fails its `net` step. An answer whose matches spilled (`+N more: <path>`) is the same for `status` and
  `value`: they do not pass (`net`) and a second route does not count as read; `count` still holds. `errors` still counts every error since the mark and says
  `1200 console, 0 page errors since mark 3; 200 error texts not kept; ...`, with the newest texts. A `mark`
  empties the tables and these counts.
- A value the answer cut (a quote ending in `…(+N)"`, a number ending in `…`) shows only its start, so a parked test
  never compares it: `park` does not record such a `net` step (`step N has an answer park cannot read`, as for a
  pending request), and a parked test whose `net` step meets a cut value fails it (`net match 1: <path> cut`).

### Restarts and cache clears

A restart of the page or of the browser, and `cache clear`, give the session a fresh context with one tab, `t1`,
on the URL of the tab that was current (`cache clear blank`: on `about:blank`). The numbers start again at `t1`. The
other tabs are gone, and the answer ends with `; 2 other tabs lost`:

```text
page restarted: reopened https://shop.example.test/orders/42/print, marks lost; p"Printed"; 2 other tabs lost
```

A restart and a `cache clear` also take the session's dialog arm away (see [Native dialogs](#12-native-dialogs)): the
arm was made for the pages that are gone. The dialogs that came are still said by the next answer.

A switch to a tab with no URL of its own (a popup whose first document was an error page) clears the URL a restart
reopens: a restart never reopens the URL of another tab.

### Parked tests

`park` records `press` and `tab` steps, and the parked test replays them as the commands run: the tabs of the test
are numbered in the order they came since its first open, and its steps work on its current tab. A `get` or `net` is
asserted without the notes of the tabs. A `net --all-tabs` step and a `tabs` step are not replayed. A parked test
replays its tabs without the site layer: a layer that follows the pages of a site in the host does not see the
popups of a parked test.

### Known limits

- Two popups opened at once on the same URL may swap their document rows in `net`.
- A request a popup makes before the browser reports the popup, other than its document, is not in its table (this
  is rare); nor is a service worker's request in any tab's table.

## 11. Frames

A page may hold frames (`iframe` elements), and a frame its own. Each tab has a current frame: the main frame of its
page (`top`) until a `frame` command sets another. Every address of `get`, `set`, `act`, `hover`, `press`, `shot`, and
`find` and `tree`, resolve in the current frame alone: at `top` nothing inside a frame is seen, and inside a frame
nothing outside it. `mark`, `net`, `errors`, `cache` and `tabs` work on the tab as before, whatever its frame.

An address of the site layer is resolved by the layer first, in the frame the command addresses. When the layer
declines the text as typed in a frame below the main frame of the page, and the text names an address of the layer
(a `View.Field`, an action, a `Widget[...]`), the command is refused with
`layer address in a frame: frame top first (in frame <name>)` (exit 2) instead of the bare-text find the core would
otherwise make of it — a find would answer for a text that never was one. `<name>` is the name of the frame the
command addresses, as the browser holds it (the name attribute of its frame element, else its id; a nameless frame
leaves the parenthesis off); for the shell's screen frame it is `main`. The main frame of the page is always
served: a layer address there resolves as before, and bare text that names no address of the layer still finds, in
any frame.

```sh
uicheck frame <name>
uicheck frames
```

In a plan: `{"id": "s3", "cmd": "frame", "value": "#panel"}`. A `frame` step is a read; `frames` is not a plan
step.

### `frame <name>`

| Name | The frame |
|---|---|
| `top` | The main frame of the page. |
| `#<id>` | The frame of the frame element with that id. The id takes 1-128 letters, digits, `_`, `-`, `:` and `.`. |
| `<name>` | A frame name of the site layer: 1-64 lower-case letters, digits, `_` and `-`, starting with a letter. Without a layer, or with a name the layer does not know, the answer is `no frame <name>` at once. |

- The name is looked for in every frame of the page that may be read (see the origin rule below), whatever frame
  is current. Of several frame elements that match, the frame attached last is taken; the answer names its URL.
  `no frame <name>` means none in those documents: a frame element inside a frame of another origin is never
  matched.
- `no frame` and a match come only from a look in which every such frame answered. A frame that is busy, or whose
  document is being replaced, is looked at again; when the wait ends so, the answer is `timeout: frame` (exit 4).
  A frame that comes or goes at the very end of the wait is answered `timeout: frame` too, never `no frame`: a step
  that expects the miss does not pass by the timing.
- The last look of the wait has 1 s for each frame (at least 1 s, at most 10 s), so a page of many frames or a busy
  machine still gets its `no frame`; a single frame that does not answer within 1 s ends it as `timeout: frame`. A
  `frame` command on a page of ten or more frames may so take about 16 s.
- A frame that has not come yet is waited for, and its document too, as long as the element of an address may take.
  A frame whose document is still loading then becomes current and the answer ends with ` loading`.
- A switch clears the refs of `find` and `tree`: a ref names an element of the frame it was found in.
- Each tab keeps its own current frame; a `tab` switch does not change it. A change of the current tab (`tab <n>`
  to another tab, `tab new`, closing the current tab) clears the refs as well.

| Line | Exit | `why` in a plan |
|---|---|---|
| `frame <name> <url>`, `frame <name> <url> loading` | 0 | - |
| `no frame <name>` | 1 | `miss` |
| `frame takes top, #<id> or a frame name` | 2 | `usage` (a plan with such a step is refused) |
| `frame <name> cross-origin` | 3 | `site` |
| `frame <name> unreadable` | 3 | `site` |
| `timeout: frame` | 4 | `timeout` |

A frame whose document is on another origin than the page is never read: the switch is refused and the current
frame stays. The origin rule: a frame may be read only when it and every frame above it are on the page's origin
(scheme, host and port).

- A frame with no URL yet, at exactly `about:blank` or at exactly `about:srcdoc` counts as the frame that holds it.
- A `blob:` URL counts as its inner origin (`blob:https://site.example/...`).
- `about:blank` or `about:srcdoc` followed by `#` or `?` is refused as unreadable, whatever its origin: the browser
  gives no access to such a document. The switch answers `frame <name> unreadable` and an address
  `frame unreadable: <addr>` (exit 3). Under a frame of another origin the answer is `cross-origin`.

The URLs are not enough: on top of them the browser is asked, frame by frame from the page down, whether the frame
that holds a frame can reach its document. A frame it cannot reach is refused as `cross-origin` (exit 3) whatever
its URL says:

- a sandboxed frame (the `sandbox` attribute without `allow-same-origin`, a frame inside such a frame, a document
  sent with `Content-Security-Policy: sandbox`), also on a URL of the page's origin or with `srcdoc`;
- a frame of another origin that went to `about:blank`: the URL is blank, the origin is still the other one;
- a fenced frame, and every frame inside one (the headless Chromium of the pinned Playwright loads none).

The question runs in the frame's isolated world, where the page's own script cannot change its answer. A frame its
address already refuses (its URL is on another origin, or unreadable) is answered at once, before any wait for its
document. A browser driver that does not take uicheck's check of a frame (its selector engine is not registered with
the driver) answers every command in a frame `command failed: <name>` (exit 3) at once and reads nothing; no command
again changes that.

`frame #<id>` does not find a frame element inside such a frame (`no frame #<id>`), and `frames` shows no id and no
name below it. A frame at the top of the page costs nothing: only a command in a frame asks, twice per level (up to three
times at the frame itself), and within the time a page call may take. A frame with `sandbox="allow-same-origin"` on the page's origin is read.

The origin is checked before a command and again after its wait and its read: a frame that moved to another origin
meanwhile answers `frame cross-origin: <addr>` (exit 3) and no value. So does a frame that loaded another document
between the checks of a command, even one back on the page's origin or a reload of the same URL: the read is bound to
the document that was checked. A navigation while the command still waits for its element is not such a change. A `shot` judges the frame it took its picture
in, whatever frame is current by then, and writes its picture only when its answer is exit 0: a shot refused there,
or whose tab closed meanwhile, leaves no file.

### `frames`

`frames` lists the frames below the main frame, never their content, in tree order:

```text
2 frames: depth=1 id=p"panel" name=p"side" https://site.example/panel current; depth=2 id=- name=- about:blank
```

The id and the name are the `id` and `name` attributes of the frame element: page text, quoted and bounded; `-`
when there is none, and for a frame inside a frame of another origin. The current frame is marked `current`. A
frame on another origin is listed too, with its URL. A page without frames answers `0 frames`.
`frames` takes no arguments (`frames takes no arguments`, exit 2).

### When the current frame is gone

A frame goes when its frame element is removed or when the page loads a new document (a reload, a navigation the
site causes). The current frame then stays the gone one: no command falls back to `top` or to another frame.

- Every address answers `frame gone: <addr>` (exit 1, `frame-gone`); a command cut by the frame going answers
  `frame gone: <command>`. In a plan a step that expected a miss (`"exit": 1`, `"count": 0`) fails as `frame-gone`
  as well: a gone frame never passes for "the element is not there".
- `frames` says so after its count: `0 frames, current frame gone`, or `1 frame, current frame gone: depth=1 ...`.
- `frame top`, or a switch to a frame of the new document, ends it.
- A current frame whose document moved to another origin answers `frame cross-origin: <addr>` (exit 3) for every
  address until a switch.

A frame that navigates on the page's origin, and a page that changes its URL without a new document
(`history.pushState`), keep the current frame.

### What starts at `top`

- `open` in the current tab: the tab is at `top` before the navigation, so also when the navigation fails. The refs
  are cleared when the tab was in a frame, and by the new document the `open` loads. An `open` refused for its words
  (exit 2) changes nothing.
- `tab new`, a page restart (`page restarted: ...`) and `cache clear`.
- A plan run from its first step, every attempt and every second route of a check, and the evidence and the
  cleanup phase of a plan: every open tab is put at `top` first, and the refs are cleared when the current tab was in
  a frame; a step `tab <n>` then lands at the top of that tab.
  This is no step: nothing in the result, the journal or a parked test shows it. A run resumed with `--from` keeps
  the frame for its steps. The evidence shots of a check that follow a step stay in the frame of that step.
  A plan that needs a frame in its evidence or cleanup puts a `frame` step there.

### `press` in a frame

With an address the key goes to that element of the current frame. Without one the key is pressed only when the
focus of the page is on an element of the current frame's document; otherwise nothing is pressed and the answer is
`no focus in frame: ...` (exit 1, `miss`), which says whether the focus is outside the frame or in a frame inside
it. Press with an address, or switch to the frame that holds the focus.

### Parked tests

`park` records `frame` steps, and the parked test replays them: its later steps address the current frame of its
current tab. A `frames` step is not replayed.

### Known limits

- The site layer reads the main frame only: its screen, readiness and layer addresses do not follow the current
  frame, and a layer address in a frame the layer does not serve is refused (above).
- A host started by an older build cannot start a run at `top`: plan and check runs against it fail before their
  first step until it is stopped (`uicheck stop`) and started anew.
- The question whether a frame can be reached is answered in the page that holds the frame: script of that page
  can make its own sandboxed frame readable. A frame on a URL of another origin stays refused whatever a page does.
- On a main page that is itself sandboxed by a header no frame is read.
- The acuui shell opens its screen in frame `main` (see the shell under Dashboards); `no frame main` right after
  `open --shell` means the site did not serve the shell page (exit 1).

## 12. Native dialogs

A page can open a native dialog (`alert`, `confirm`, `prompt`, `beforeunload`, or another form the browser reports
as `other`). uicheck never lets one hold a command: a dialog is answered at once — with the session's arm when one is
set, dismissed otherwise (but see the `beforeunload` of an `open` below) — and the next answer of the session says it
once as a note, after the notes of the tabs:

```text
clicked css:#remove; dialog confirm t1 p"Remove order 42?" accepted armed
```

```sh
uicheck dialog accept [<text>]
uicheck dialog dismiss
uicheck dialog disarm
uicheck dialog
```

- `dialog accept [<text>]` arms an accept: the next native dialog of the session is answered with its OK/Yes, and a
  `prompt` gets `<text>` (at most 256 characters; the rest of the words after `accept`, joined by one space).
  `dialog dismiss` arms a dismissal (an `alert` has only OK, and its dismissal closes it as well).
- `dialog` alone tells the arm: `dialog armed accept "<text>"`, `dialog armed dismiss`, or `dialog not armed`.
  Re-arming over an arm that is still set adds ` (replaced <old>)`. `dialog disarm` takes the arm away with no
  dialog answered by it and answers `dialog not armed`. All these answers are exit 0. The text in an arm answer is
  the agent's own input, echoed escaped as `"<text>"` — unlike page text, which quotes as `p"..."`.
- A refused form answers `dialog takes accept [<text>], dismiss, disarm or nothing` (exit 2).
- The arm is the session's: it answers the next native dialog of the session in any of its tabs, once, then it is
  gone — whether that dialog came while the arming command ran or later. The note of an arm-answered dialog ends
  `armed`. A dialog that came with no arm is dismissed at once, and its note always ends `dismissed`.
- The one exception is the `beforeunload` of the tab an [`open`](#open) is navigating: with no arm it is accepted,
  and it gets no note and fails no plan step — the answer of the `open` says `left unsaved changes on <tab> <url>`.
  An arm still wins: it answers the dialog, is used up, and the dialog has its note as any other.
- A restart of the page or of the browser, and a `cache clear`, take the arm away (also when the cache clear swaps
  in a fresh browser): the arm was made for the pages that are gone. Dialogs that came are still said.

The note of one dialog is `; dialog <type> t<n> p"<message>" accepted|dismissed[ armed]`, said once, by the next
answer of the session (also when the dialog came after that command had answered, and also for a dialog of a page
of a tab the session has already left). `<type>` is `alert`, `confirm`, `prompt`, `beforeunload`, or `other`.
`<message>` is page text: quoted, white space collapsed, cut to 80 characters (`…(+N)`); a message can never forge
a note — only a note that parses as a whole counts. At most 3 dialogs are shown, then one note `; dialogs +<n> more`
counts the rest. The dialog notes follow the notes of the tabs in the same answer, and they stay in the visible
part of an answer that spills or is cut, like the tab notes do.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `dialog armed accept "<text>"`, `dialog armed dismiss`, `dialog not armed` | 0 | - |
| `dialog takes accept [<text>], dismiss, disarm or nothing` | 2 | `usage` |

In a plan a `dialog` step takes `accept` or `dismiss` alone (see [Steps](#steps)); a step whose page met a native
dialog no arm answered fails with why `dialog`, and in a check that is `unverified reason=dialog` at once (see
[Reason words](#4-reason-words-and-exit-codes)).

## 13. A page that does not answer

A page whose script is stuck, or a response whose body the page never reads, does not hold a command: every call
into the page has a limit (the time left of the command's own wait, or 10 s).

- An element command (`get`, `set`, `act`, `hover`, `press`, `shot`) answers `timeout: <command>` (exit 4), never
  `not found`: a miss is answered only when the page did answer that the element is not there. On `act` the
  line says what the risk is: `timeout: act (the click may have been delivered: check before repeating)`
  (see [`act`](#act)) — the page's handler may still be working on a click that was delivered.
- `net`: a response whose size the browser has not reported shows `pending` in place of its size
  (`GET /api/x 200 pending`); the sizes of one answer are waited for 3 s together. With a JSON path the bodies are
  waited for 10 s together; a body that did not come shows `pending` and `<path>=pending` (never `not-json`, which is
  a body that came and is not JSON), and no expectation passes on it.
- `cache` answers `timeout: cache` (exit 4). `cache clear` gives up after 10 s with `timeout: cache`: no fresh
  context is opened and the session keeps its context and login; part of the browser cache may already be cleared.
- `open` still answers; it leaves out the build it could not read. A navigation the browser driver does not end
  within its 30 s and 5 s more answers `site timeout: <origin>` (exit 4).

## 14. The journal: `journal export`

Every command a session runs is journaled, one line of JSON per command, in the journal of the session,
`<state>/journal/<session>.jsonl`; a `do` lands one line per step. A line holds the command as it was typed, the
answer as it went to the client (page text still quoted), the exit code and the mark of the session. A journal
holds at most 2,000 lines of 64 KB, 8 MB in all; over that it does not load (`bad journal: too large`), and a line
that is not a line of the journal ends every read of it (`bad journal: line <n>`, the number of the line, exit 2).

```sh
uicheck journal export [--from-mark <n>] [--to-mark <n>] --md <file> [--plan <file>]
```

`journal export` turns the journal of `--session` (a global option, default `default`) into a Markdown record,
and, when `--plan` is given, into a plan file to replay. It reads the files of the state alone and starts no
browser; its only word with the host is the question whether the session runs: a session busy with a command
answers the host's busy line (`busy: ...`, exit 4) and nothing is written, and a session no host holds is exported
at once.

- `--from-mark` and `--to-mark` cut the span of the journal by the mark a line ran under; a side that is not given
  stays open. Marks count from 1 (`bad mark: <n>`, exit 2); a `--from-mark` after a `--to-mark` answers
  `bad marks: <a> is after <b>` (exit 2). The lines before the first `mark` carry mark 0 and drop out of any span a
  `--from-mark` opens.
- `--md` is required; a path that names no file answers `bad md path` (exit 2). The record and the plan are written
  beside their path and renamed over it: whatever stood there is replaced, and the write never goes through a link.
- `--plan <file>` also writes a plan (`uicheck-plan/1`) that replays the span (below). The plan is written before
  the record, so the record is never written beside a plan that is not there; a plan that cannot be written refuses
  the export (`plan not written: <reason>`, exit 2), and a record that cannot be written leaves the plan alone
  (`md not written: <reason>`, exit 2).
- The answer is `exported <md> steps=<n> shots=<k>`, and, when a plan was asked for,
  ` dropped=<d> plan=<p>` (`plan=none` when no step of the span is replayable).

### The record

The record is a record, never a story: it holds what the journal and the pictures hold, and nothing else. After
`# Reproduce steps of session <s>` and `Site: <site>`, every line of the span becomes one numbered step: the
command as it was typed, one sentence for the kind of the command, and the answer exactly as the journal holds it
(`Answer: ` and the line, never re-quoted). The picture a `shot` of the span names is copied from
`<state>/out/<session>/` into `shots/` beside the record and linked under its step, relatively, so the links
resolve where the record stands; a picture that is gone, or a copy that does not land, is skipped — the record
still names the shot, and `shots=` counts the copies that landed.

```markdown
# Reproduce steps of session default

Site: erp

1. `open SO301000`
   Opens a page of the site.
   Answer: opened SO301000 ...
   Picture: [shots/0007-shot.png](shots/0007-shot.png)
```

### The plan of an export

The plan replays the span with one step per line the contract of a plan takes. Its `id` is the session's
(`journal-<session>` in lower case, every character a plan id does not take read as `-`, cut to 48 characters),
its `site` the export's, its `targets` the bare names its `open` and `tab new` steps open, and `limits.steps` the
number of the steps kept. Every step carries its provenance: its `id`
is `l<line>` and its `src` is `journal <session>:<line>`. The replay words are the words as typed, so a replay
resolves the addresses again: a step whose address was a `ref:` of a `find` long gone answers `unknown ref` at
replay time, and the provenance says which line it came from.

The lines the plan does not take are dropped from the plan, never from the record, and the record names every drop:

| Line | The lines it counts |
|---|---|
| `dropped <n> env lines` | Lines that answered exit 3 or 4: the site, the host or the time was not there for them, and a plan never replays them. They stay steps of the record. |
| `dropped <n> refused lines` | Lines the plan does not take: a command off its allow-list (`tabs`, `frames`, `menu`, `tree`, `map`, `top`), or words its step reader refuses — a `frame` or `tab` the grammar refuses, a `dialog` that arms no accept or dismiss, `net --all-tabs`, a `net` path that reads like a secret, an `open` or `tab new` target that is neither a target of the plan nor a site-relative path, a key that is no key, a field empty, over its cap or with control characters. |
| `dropped <n> lines over the plan caps` | Steps past the 100 of `limits.steps` or past the 64 KB of a plan file, cut at the end. |

`No plan: the span holds no step the plan takes.` stands where the plan line stands when nothing replayable
remains, and the drops with it. When the plan holds steps that write (`set`, `act`, `press`, a `tab new` or
`tab close`), the record says so: `The plan holds <n> steps that write (set, act, press, a new or closed tab):
running the plan changes the stand.`

## 15. Dashboards (`acuui`)

On a site whose profile has `"layer": "acuui"`, the layer opens Modern UI dashboards, waits until a dashboard is
ready, and reads its widgets with `Widget[...]` addresses. A dashboard is shown by the page
`<root>Scripts/Screens/Dashboard.html?id=<GUID>`, where `<root>` is the application root of the site: the path of
`baseUrl` taken as a directory, without a screen or `Main` at its end (for example `/AcuDemo/`). `map` does not read a
dashboard, and the rows and cells of a widget are not read yet.

### Opening a dashboard

| Target | What `open` does |
|---|---|
| A screen id: `DB000031`, `DB000031?<query>`, `Main?ScreenId=DB000031` | Resolved as below: the screen itself, or the dashboard the site map lists for the id. |
| The dashboard page: `Scripts/Screens/Dashboard.html?id=<GUID>` relative to the application root, path-absolute (`/AcuDemo/Scripts/Screens/Dashboard.html?id=<GUID>`), or absolute on the origin of the site | That dashboard. The path is compared ignoring case and the fragment is ignored. The query must hold exactly one `id` (the name in any case) with a GUID in the 8-4-4-4-12 form. |

### The shell (`open --shell`)

`open --shell SO301000` opens the application shell page and lets it load the screen into its frame `main`: the
answer notes `opened the shell, screen in frame main`, and addresses of `get`, `act`, `find` land inside that frame
(`25 rows (in frame main)`). `frame top` goes back to the shell document, `frame main` in again. Extra query keys
survive into the shell URL; a bare id behaves the same asked or not. Without the flag the screen itself opens as
before (`opened the screen, not the shell`). A dashboard target never takes the shell. A site that does not serve
the shell page answers `opened Main status=404; no frame main`, exit 1.

The layer builds the URL it opens itself, `<root>Scripts/Screens/Dashboard.html?id=<guid>` with the GUID in lower
case; it never opens a URL of the site map or of the target as written. Any query other than the `id` is dropped.

A screen id is resolved in this order:

1. An id a probe has found served opens as a screen. An id the site map read earlier lists as a dashboard opens that
   dashboard without a probe.
2. A probe: `GET <root>Scripts/Screens/<id>.html` through the browser context of the session (so with the login),
   following no redirect, for at most 10 s; the body is not read, the page stays where it is, and `net` does not list
   the probe. A 2xx answer opens the screen and the id is remembered as a screen for the life of the host. A 404 goes
   to step 3. Any other answer, or none, opens the screen as before, and the open answer shows what the site said.
3. The site map: `GET <root>frameset/sitemap` through the same context, without cache and following no redirect. One
   dashboard for the id opens it. A node of the id that is no dashboard opens the screen as before (its `status=404`
   shows). Otherwise the open answers one of the lines below and the page goes nowhere.

The site map is kept for the life of the host. An id it does not list makes it read once more, unless it was read less
than 10 s ago; a read that failed is not tried again for 10 s (`site map not readable`). The map is data of the site
and read within bounds: at most 8 MiB, 64 levels deep and 100,000 objects. An answer that is not a success or comes
from another origin, a body beyond the bounds, not JSON, with a node property given twice in one object, or with no
node at all is not readable. Any JSON object with the string properties `screenID` and `url` is a node (`title` is
optional and cut to 256 characters); a `screenID` that is not a screen id (`A-Z 0-9`, 6-10 characters) is skipped. A
node whose `url` names `Dashboard.html` (any case) is a dashboard only when that URL is path-absolute, or an absolute
`http`/`https` URL without user or password, on the origin of the site, its path is
`<root>Scripts/Screens/Dashboard.html` (any case), and its query holds exactly one `id` with a GUID. A `url` with `//`
at its start, `\`, `~`, white space or control characters, more than 2,048 characters, or `Dashboard.html` written
only in percent escapes is refused, and so is the id.

The answer line of an open is `opened <target>[ status=<n>][ build=p"..."][ <tag>][; <note>]`:

```text
opened DB000031 dashboard=p"Controller" guid=00000000-0000-0000-0000-000000049984
```

- A target typed as a name shows as typed up to its `?` (`DB000031`; `Main` for `Main?ScreenId=DB000031`); a URL
  shows as its scheme, host, port and path.
- The tag of a dashboard is `dashboard=p"<title>" guid=<GUID>`, with the title from the site map (quoted, cut to 80
  characters, every `=` in it written as `\u003d`), or `dashboard=unknown guid=<GUID>` when the site map does
  not list the GUID or could not be read. A tag longer than 256 characters is left out.
- Notes: `query dropped: a dashboard takes only its id` when the target held a query; `opened the screen, not the
  shell` for a `Main?ScreenId=` target; both, joined by `; `, when both hold.
- The dashboard page has no build marker of the layer: `build=` appears only when the profile has `build.page`.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `a dashboard URL needs one id=<GUID>` | 2 | `usage` |
| `no screen or dashboard for <id>` | 3 | `site` |
| `site map not readable` | 3 | `site` |
| `dashboard url refused: <id>` | 3 | `site` |
| `site map holds <n> dashboards for <id>` | 3 | `site` |
| `opened ...; screen not ready: <id> after 20s` | 4 | `timeout` |
| `opened ...; screen not ready: <id> document not checked: open it again` | 4 | `timeout` |

### When a dashboard is ready

`open`, `find` and every command that takes an address (`get`, `set`, `act`, `hover`, `shot`, `tree` with a region)
first wait until the dashboard of the page is ready, for at most 20 s. The wait runs before the address is looked at.
The layer follows every page of the session from its start: a navigation of the main frame to the dashboard page with
one `id` names the dashboard, and the page dropping its query in place keeps it. A change of the address in place that
leaves the dashboard page sets the dashboard aside and keeps counting its requests; a change in place back to the
dashboard page takes it up again. Any other navigation clears it. A page the layer did not see navigate is named by
the URL its document was loaded with. After a change in place to the dashboard page with no `id`, or with the `id` of
another dashboard than the one the layer follows (or has set aside), the wait first reads the URL the document was
loaded with, outside the page's own scripts, so a script of the page cannot change what the layer reads. When that URL
is the one of the document the layer saw begin, the count stays trusted; when it names another dashboard, the layer
follows that one and its count is not trusted, so the page is not ready until it loads a new document. The dashboard
is ready when all three rules hold, in this order, and nothing of the page changed meanwhile; when one fails, the wait
starts over at the first:

1. **The page.** A `qp-dashboard-container` is there, `#dashboard-container` holds at least one
   `DashboardWidget-<GUID>` element, no loader (`qp-loader-indicator`) in it is shown, and no shown stock grid in it
   has its content table with no data row and no empty message shown. A loader or grid that is not shown never holds
   the wait. A dashboard with no widget is never ready.
2. **The dashboard's own requests.** None of the page's requests to `<root>ui/dashboards/<GUID>` (the end of the path
   or a `/` after it) or `<root>ui/dashboard/<GUID>/...` on the origin of the site is on its way. A request leaves the
   count when it finished or failed, or 2 s after its response came when the browser never reports it finished.
   Requests to other paths are not counted.
3. **Quiet.** The text of `#dashboard-container`, its widget count and its row count read the same three times,
   150 ms apart, and no request of rule 2 is on its way after the third read.

When the 20 s pass first, the answer is `screen not ready: <id> after 20s`, or `screen not ready: dashboard <GUID>
after 20s` when no screen id is known (exit 4, why `not-ready` in a check, `timeout` in a plain plan run). The wait
fails closed in two cases, which both end so:

- The layer started to follow the page after its document had begun loading, so requests may have started unseen.
  Such a page is never ready until it loads a new document: open the dashboard again.
- More than 4,096 requests of the dashboard are on their way at once. The count is never trusted again until the page
  shows another dashboard.

When the URL the document was loaded with cannot be used (the document has none, it is longer than 4,096 characters,
or it is not an absolute URL), the answer is `screen not ready: <id> document not checked: open it again`, or
`screen not ready: dashboard <GUID> document not checked: open it again`, at once and with the same exit and why. When
the read fails or gives no usable URL until the 20 s pass, the answer at the bound is the same line; a page whose
dashboard never built before the 20 s, so that the read was never tried, answers `after 20s` as above.

On a page on the dashboard page whose dashboard the layer cannot name, every command that waits answers
`dashboard not identified: open it again` (exit 3) at once, also when the name is lost during the wait. A page that
leaves the dashboard page during the wait has nothing to wait for.

The residual risk: the layer knows no widget types. A widget that shows a value of its own (for example `0`) before
its data arrives, with no loader shown and no request of rule 2 on its way (its data comes from another path, or its
request starts after the quiet reads), can be read before its data, and `get` then answers that value with exit 0. The
guards a check author has: expect the specific value the widget must show (`value`, or `num` with a `tol`), with
`within_s` so the read retries until it shows; read the server's answer with a `net` expectation on the request that
carries the widget's data (in a check, as a `net` route: a check with no second route never reaches `verified-pass`);
and read the widget again later in the plan. An expected value that equals what the widget shows before its data (an
expected `0`) is proven only by the `net` expectation.

### Widget addresses

```text
address   = "Widget[" key "]" [ row cell ]
key       = string | "#" guid
row       = "[" ( index | string ) "]"
cell      = "." column [ "@" attribute ]
attribute = "title" | "aria-label"
column    = word | string
word      = ASCII letter { ASCII letter | digit | "_" }
index     = 1-999999999, no leading zero
string    = "'" ... "'" | '"' ... '"', with the escapes \' \" \\
guid      = 8-4-4-4-12 hexadecimal digits, either case
```

- `Widget` is case-sensitive. A text that does not start with `Widget[` followed at once by `'`, `"`, `#` or `]` is
  not a widget address, and the other addresses of the layer and the core take it (`Widget[2].Current` stays a
  `View[row].Field` address).
- An address is at most 256 characters, with no white space outside its strings and nothing after its end. A string
  (after its escapes) and a bare column are each 1-128 characters and not blank. A string holds no control or format
  character, no line or paragraph separator and no lone surrogate. Lengths count UTF-16 units: a character outside
  the Basic Multilingual Plane counts 2.
- A caption is the `title` of the widget's `DashboardWidgetCaption-<GUID>` element. The caption of the address and of
  the page are compared trimmed, with every run of white space as one space, and case-sensitive. A caption longer than
  128 characters can be named only by its GUID. A GUID is compared as a GUID, in either case.
- Rows, columns and attributes are parsed, but no widget's rows are read yet (see the answers below).
- An ask can be answered with a widget address.

Quote an address for the shell: `uicheck get 'Widget["Recent Bills"]'` or `uicheck get "Widget['Recent Bills']"`; in
a plan the `addr` is written as it is, `"addr": "Widget['Recent Bills']"`.

| Text | Result |
|---|---|
| `Widget['Recent Bills']`, `Widget["Recent Bills"]` | the widget by its caption |
| `Widget[#0f8fad5b-d9cb-469f-a165-70867728950e]` | the widget by its GUID |
| `Widget['It\'s "big"']`, `Widget["Sales & Margin"]` | accepted (an escape; `&` inside a string) |
| `Widget['Recent Bills'][3].Amount`, `Widget['Recent Bills']['AP000123'].'Due Date'`, `Widget['Recent Bills'][1].Amount@title`, `...Amount@aria-label` | accepted; rows are not read yet |
| `Widget[2].Current`, `Widget`, `widget['a']`, `Widget[ 'a']` | not a widget address |
| `Widget[]`, `Widget['']`, `Widget['  ']` | `empty caption` |
| `Widget[#1234]` | `not a GUID` |
| `Widget['a'`, `Widget[#<GUID>` | `no ] after the widget` |
| `Widget['a'] `, `Widget['a']x` | `text after the address` |
| `Widget['a'].Amount`, `Widget['a']@title` | `a column or attribute needs a row` |
| `Widget['a']@parameters`, `Widget['a']@filters`, `Widget['a'][1].X@state` | `not in v1` |
| `Widget['a'][x].X` | `a row is an index from 1 or a quoted name` |
| `Widget['a'][0].X`, `Widget['a'][1234567890].X` | `index outside 1-999999999` |
| `Widget['a']['  '].X` | `empty row name` |
| `Widget['a'][1.X` | `no ] after the row` |
| `Widget['a']['b']`, `Widget['a'][2]` | `a row needs .Column` |
| `Widget['a'][1]@title` | `an attribute follows a column` |
| `Widget['a'][1].`, `Widget['a'][1].''` | `empty column` |
| `Widget['a'][1].1st` | `a bare column starts with a letter` |
| a bare column of 129 characters | `a column is over 128 characters` |
| `Widget['a'][1].X@class` | `attribute not in v1: title or aria-label` |
| `Widget['unclosed]` | `bad string: no closing quote` |
| `Widget['a\x']` | `bad string: an escape is \' \" or \\` |
| a string with a control or format character | `bad string: a control or format character` |
| a string of 129 characters | `bad string: over 128 characters` |
| an address of 257 characters | `over 256 characters` |

A refused address answers `bad widget address: <reason>` (exit 2) and never becomes a text search of the core.

What the commands get, once the dashboard is ready and the address names one shown widget:

- `get Widget[...]` answers the widget's visible text as one quote, `p"..."`: the text of its content without the
  caption, white space collapsed, cut to 80 characters (`…(+N)`). A KPI tile gives its value, a chart its visible
  labels. The widget's type plays no part, and a widget that holds a table answers its text too.
- `hover Widget[...]` moves the mouse over the widget element.
- `shot Widget[...]` takes a picture of the widget element (`#dashboard-container [id="DashboardWidget-<GUID>"]`).
- `act` and `set` take no widget address; `shot` takes no attribute address.
- On the dashboard page, a bare word and an action name go to the core as on any page; a field address answers
  `unknown field` (below).

The layer reads the first 200 widgets of a dashboard; an element whose id holds no GUID is skipped. A widget with no
caption, no text and no table is an empty slot and is never named. A widget is shown when its element and its content
element are both visible.

| Line | Exit | Why (`check run`) |
|---|---|---|
| `bad widget address: <reason>` | 2 | `usage` |
| `act takes no widget address in v1`, `set takes no widget address in v1` | 2 | `usage` |
| `shot takes no attribute address` | 2 | `usage` |
| `not a dashboard page: <addr>` (the page is not the dashboard page) | 2 | `usage` |
| `dashboard not identified: open it again` | 3 | `site` |
| `screen not ready: <id> after 20s`, `screen not ready: dashboard <GUID> after 20s` | 4 | `not-ready` (`timeout` in a plain plan run) |
| `not found: <addr> (no such widget)` | 1 | `miss` (files an ask) |
| `<n> widgets match <addr>: #<GUID> #<GUID> ... (ambiguous)` (at most 8 GUIDs, then `+<k> more`) | 2 | `ambiguous` (`usage` in a plain plan run) |
| `not shown: <addr>` | 1 | `hidden` (files an ask) |
| `widget rows not read yet: <addr>` (a row address on a widget that holds a table) | 2 | `usage` |
| `not found: <addr> (no rows)` (a row address on a widget without a table) | 1 | `miss` (files an ask) |
| `unknown field: <addr> (a dashboard has no fields; use Widget[...])` | 1 | `miss` (files an ask) |

Two widgets of one caption are ambiguous even when one of them is not shown; the `#<GUID>` form names one of them.

### The candidates table: the base, the overlay of the site, and the stale note

The reads of the layer compose what they look for from a table of candidates: the container a screen is built on,
the element of a widget, the tables, rows and cells of a grid, the loader, the empty message, the counter and the
tabs. The table is the base that ships with the layer, and an overlay of the site on top of it.

The base ships as `AcuuiCandidates.json`, embedded in the `Uicheck.Acuui` assembly, with the contract
`uicheck-candidates/1`. It carries one capability per concern: `screen-ready`, `dashboard-ready`, `widgets`,
`widget-content`, `grids`, `loading`, `empty`, `counter`, `tabs`. Each capability holds `rows`; each row has an
`id` (1-64 characters of `a-z`, `0-9` and `-`) and exactly one payload, a `selector` (a CSS selector, 1-256
printable ASCII characters) or a `prefix` (a literal prefix, 1-64 printable ASCII characters):

```json
{
  "contract": "uicheck-candidates/1",
  "capabilities": {
    "grids": {
      "rows": [
        { "id": "data-row", "selector": "tr[data-index]", "builds": ["3f9a"] }
      ]
    }
  }
}
```

The overlay of the site is `<config-dir>/<site>.candidates.json`, where `<site>` is the site's name as its profile
in `sites.json` carries it and `<config-dir>` is the config directory (see [Where files live](#where-files-live)).
It has the format and the contract of the base. It is read fresh for every command (the dashboard's ready wait
reads it again on every round of the wait) and never kept across commands; a site with no overlay file reads the
base alone, which is not an error.

The merge is per capability: a row of the overlay whose `id` names a row of the base takes its place with its own
`builds`; a row with an `id` of its own is added at the end of the capability's rows; no row of the base is
removed; the capabilities of the overlay carry the same names as the base's, and a capability name that is not
one of them is refused at load. An overlay row pinned to `builds` leaves the read with no row of that id on every
other build, and the base row does not stand in for it: those reads then say `; candidates stale <capability>`.

A row may pin `builds`: a non-empty array of build prefixes, each 1-64 printable ASCII characters. The row holds
only for a page whose scanned build string starts with one of its prefixes, compared case-sensitive; a row without
`builds` holds for every build. A page's build is the one its marker read scanned, kept for that page and that
screen. The scanned build string is the hexadecimal hash of the screen's bundle in its file name
(`/Scripts/Screens/<screen>.<hash>.bundle.js`), so a prefix in `builds` is a prefix of that hash. A page with no
marker (the dashboard page), a page whose build was never read, and one that moved to another screen since, have
an unknown build: no row pinned to `builds` holds for them.

A candidates file that does not load refuses the command (exit 2, why `usage`) with one line naming the file, the
reason and the line, as a `sites.json` refusal does: `lab.candidates.json: unknown property 'x' (line 4)`. A file
that cannot be read at all is refused as `lab.candidates.json: the file could not be read`. Comments and trailing
commas are taken, as in `sites.json`; a byte order mark is ignored.

| Refused at load | Exit | Why (`check run`) |
|---|---|---|
| Not valid JSON (an empty file too), or tokens after the object | 2 | `usage` |
| A wrong or missing `contract` | 2 | `usage` |
| A value of the wrong type, or a missing `capabilities`, `rows` or `id` | 2 | `usage` |
| An unknown property or capability, or a property, capability or row id named twice | 2 | `usage` |
| A row with neither or both of `selector` and `prefix` | 2 | `usage` |
| A payload key present with a null value | 2 | `usage` |
| An `id` that is not 1-64 characters of `a-z`, `0-9` and `-`, or a payload or build prefix that is empty, too long or not printable ASCII | 2 | `usage` |
| `builds` that is not a non-empty array of prefixes | 2 | `usage` |
| A row whose kind does not fit what the layer composes from its capability and id: `widget-element` (of `widgets`) and `type-token` (of `widget-content`) take a prefix; every other id the layer composes (for example `screen-container`, `grid-element`, `data-row`) takes a selector; the `data-row` row of `grids` also ends in `]` and names an attribute without a value, for the read writes the row's place into it | 2 | `usage` |

A broken overlay refuses every command whose read takes the table on a screen or dashboard page of the site —
`open`, `find`, `get`, `set`, `act`, `hover`, `press`, `shot`, `tree` — also when the refusal surfaces during the ready
wait. (A command on a page off the site never loads the table, so it is not refused.)

When a read needs a row the table of that read does not hold, the answer gains one note per capability, in the
order the reads consume them: `; candidates stale <capability>`. The note reaches the answers of the ready wait of
a screen or a dashboard (`screen not ready: ...`), of a widget address's answers that carry a line (the text
answer of `get`, and the `screen not ready:`, `not found:`, `not shown:` and `widget rows not read yet:` answers;
the element a widget address resolves to for other commands carries no note), of the reads of rows, of
grid cell addresses (`not found:`, `column not shown:`, `no value element in`), and of the answers about tabs
(`<n> grids in tab ...`, an ambiguous tab). When every row the reads need covers the build, the answers are as
before and no note appears.

### The config commands: list, get, add, patch

The table answers config commands in the client itself, with no host and no browser, so that an agent session promotes a
fact row with one command and the whole config never reaches a session:
`uicheck candidates [--site <site>] list [<capability>]`,
`uicheck candidates [--site <site>] get <capability> <id>`,
`uicheck candidates [--site <site>] add <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]`, and `patch` with
the arguments of `add`.

`candidates list` answers `candidates capabilities <n>: <name>, ...` — the nine names of the base, in its order.
`candidates list <capability>` answers `candidates rows <capability> <n>: <id> (base), <id> (overlay), ...`: the rows
after the merge, each with the place it comes from; a capability with no rows answers `candidates rows none:
<capability>`. `candidates get <capability> <id>` answers `candidates row <capability> <id>: selector <css>` or
`prefix <text>`, then ` builds <p1,p2>` or ` every build`, then ` (base)` or ` (overlay)`.

`candidates add` writes one row into the overlay — creating the file with the contract `uicheck-candidates/1` and the one
row when there is none — and answers `candidates row added: <capability> <id>`. The id must not exist in the capability
after the merge: when it does, the answer is `candidates row exists: <capability> <id> (patch it)` (exit 2, why `usage`).
`candidates patch` replaces the payload and the builds of an existing row and answers `candidates row patched:
<capability> <id>`; a patched row of the base is written into the overlay, where the merge rule of the table puts it in
the base row's place. An id that exists nowhere answers `no candidates row: <capability> <id>` (exit 1).

Every write re-validates the whole resulting file through the schema reader before an atomic move takes its place; a
refusal of that read leaves the old file as it is and answers its refusal line, as a load refusal does (exit 2, why
`usage`). A write normalizes the file: the JSON comes out pretty-printed in the reader's order, so comments and trailing
commas of a hand-edited file are dropped on the first write. The commands never filter by build: the `builds` pins are
shown as data, and whether a row covers the build of a page stays a question of the page's reads.

A wrong argument shape answers the usage line of its subcommand, and a capability name the table does not carry adds its
names to it (exit 2, why `usage`): `usage: uicheck candidates [--site <site>] list [<capability>]`,
`usage: uicheck candidates [--site <site>] get <capability> <id>`,
`usage: uicheck candidates [--site <site>] add <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]`,
`usage: uicheck candidates [--site <site>] patch <capability> <id> (selector=|prefix=)<value> [builds <p1,p2>]`; bare
`candidates` and a subcommand it does not take answer the family's line
`usage: uicheck candidates [--site <site>] list [<capability>] | get <capability> <id> | add|patch <capability> <id>
(selector=|prefix=)<value> [builds <p1,p2>]`. No sites.json, a `sites.json` that does not load, an unknown site or no
home directory answers the environment words `login` answers (exit 3).

## 16. Worked examples

### A site profile with `build`

```json
{
  "sites": {
    "shop": {
      "baseUrl": "https://shop.example.test/",
      "loginUrl": "/account/login",
      "loginProbe": { "url": "/account", "selector": "[data-testid=user-menu]" },
      "idleMinutes": 60,
      "build": {
        "page": "meta:app-build",
        "server": "/api/version",
        "serverJson": "build.id",
        "bundle": "/assets/main.*.js"
      },
      "ask": true
    }
  }
}
```

`uicheck --site shop open /orders/42` then answers `opened https://shop.example.test/orders/42 build=p"2026.11.3"`,
and `uicheck --site shop cache` compares that with `build.id` of `/api/version`:
`build=p"2026.11.4" page=p"2026.11.3" stale=yes from_cache=yes transfer=0 delivery=cache` (exit 1).

### A small plan

```json
{
  "contract": "uicheck-plan/1",
  "id": "order-note-save",
  "site": "shop",
  "targets": ["/orders/42"],
  "limits": { "run_s": 120 },
  "data": { "note": "lab {nonce}" },
  "steps": [
    { "id": "s1", "cmd": "open", "addr": "/orders/42" },
    { "id": "s2", "cmd": "set", "addr": "testid:order-note", "value": "{note}", "src": "OrderForm.tsx:57" },
    { "id": "s3", "cmd": "mark" },
    { "id": "s4", "cmd": "act", "addr": "role:button[name=\"Save\"]" },
    { "id": "s5", "cmd": "net", "glob": "api/orders/42", "path": "status",
      "expect": { "status": 200, "value": "saved" } },
    { "id": "s6", "cmd": "errors", "expect": {} },
    { "id": "s7", "cmd": "get", "addr": "testid:order-total", "expect": { "num": 120.5, "tol": 0.01 } },
    { "id": "s8", "cmd": "find", "value": "Saved", "expect": { "min": 1, "within_s": 5 } }
  ],
  "evidence": [ { "id": "e1", "cmd": "shot", "addr": "testid:order-note" } ],
  "cleanup": [ { "id": "c1", "cmd": "act", "addr": "role:button[name=\"Revert\"]" } ]
}
```

A run where the total is off stops at `s7` (`on_fail` is `stop`), skips `s8`, still takes the shot and runs the
cleanup, and prints:

```text
plan order-note-save: 6/8 pass 1 fail (s7 num) 1 skip 6.4s exit 1 result /home/me/.local/state/uicheck/shop/plans/results/order-note-save-20261130-101500123-k3x9q2.json
s7 get testid:order-total fail num: want "120.5 ±0.01" got p"118.00" 0.4s
```

### A plan across two tabs

```json
{
  "contract": "uicheck-plan/1",
  "id": "order-print",
  "site": "shop",
  "targets": ["/orders/42"],
  "steps": [
    { "id": "s1", "cmd": "open", "addr": "/orders/42" },
    { "id": "s2", "cmd": "act", "addr": "role:button[name=\"Print\"]" },
    { "id": "s3", "cmd": "tab", "value": "t2", "expect": { "within_s": 5 } },
    { "id": "s4", "cmd": "get", "addr": "testid:print-total", "expect": { "value": "120.50" } },
    { "id": "s5", "cmd": "press", "value": "Escape" },
    { "id": "s6", "cmd": "tab", "value": "t1" },
    { "id": "s7", "cmd": "get", "addr": "testid:order-total", "expect": { "value": "120.50" } }
  ]
}
```

`s2` answers `clicked role:button[name="Print"]; opened tab t2 https://shop.example.test/orders/42/print` and passes:
the note is not judged. `s3` waits until the popup has come, `s4` and `s5` work on it, and `s7` reads the order
page again. If the button opened no window within the 5 s, `s3` fails with why `usage` on
`no tab t2: open tabs t1`.

### A small check

```json
{
  "contract": "uicheck-check/1",
  "id": "order-note-persists",
  "claim": "Saving an order stores its note",
  "premises": [
    { "id": "p1", "text": "Save posts the note and the API returns it", "basis": "code",
      "src": "OrderController.cs:88" },
    { "id": "p2", "text": "the Notes tab shows the stored note", "basis": "guess" }
  ],
  "plan": {
    "contract": "uicheck-plan/1",
    "id": "order-note",
    "site": "shop",
    "data": { "note": "lab {nonce}" },
    "steps": [
      { "id": "s1", "cmd": "open", "addr": "/orders/42" },
      { "id": "s2", "cmd": "act", "addr": "role:tab[name=\"Notes\"]", "effect": "read" },
      { "id": "s3", "cmd": "get", "addr": "testid:order-note", "expect": { "not": "{note}" } },
      { "id": "s4", "cmd": "set", "addr": "testid:order-note", "value": "{note}" },
      { "id": "s5", "cmd": "mark" },
      { "id": "s6", "cmd": "act", "addr": "role:button[name=\"Save\"]" },
      { "id": "s7", "cmd": "get", "addr": "testid:order-note", "expect": { "value": "{note}", "within_s": 5 },
        "premise": "p2" },
      { "id": "s8", "cmd": "errors", "expect": {} }
    ]
  },
  "verify": [
    { "for": "s7", "kind": "net",
      "steps": [
        { "id": "v1", "cmd": "net", "glob": "api/orders/42", "path": "note", "expect": { "value": "{note}" } }
      ] }
  ],
  "evidence": [ { "id": "e1", "after": "s7", "addr": "testid:order-note" } ],
  "limits": { "attempts": 2, "backoff_s": 5 }
}
```

`s2` is marked as a read, so the first write is `s4`; `s3` is the before-read for `s7` (same address, a different
expectation). When everything passes and the `net` route agrees:

```text
check order-note-persists: verified-pass attempts=1 next=done verdict /home/me/.local/state/uicheck/shop/checks/results/order-note-persists-20261130-101500123-k3x9q2.json
evidence e1 /home/me/.local/state/uicheck/shop/checks/results/order-note-persists-20261130-101500123-k3x9q2/e1-1.png tokens=6
```

If `s7` misses and the `net` route agrees with the expectation, the verdict is `unverified reason=routes-differ`:
the server has the note, the page read is wrong. If the route misses too, triage wants a rerun, but `s4` is a write
and the check has no `"rerun": "safe"`, so it ends as `unverified reason=write-ran next=human` (a timeout after the
save ends the same way). To let triage reach `premise-unconfirmed ... next=observe:p2` (the premise of `s7` is a
guess), add a `cleanup` that undoes the save and `"rerun": "safe"`.
