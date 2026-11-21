# uicheck execution contract v1 (draft for #139, slice 1)

Status: approved by the operator on 2026-11-17, with the proposed defaults for Q-A..Q-G (section 10). Builds on decision 0002 (B2 output, B3 core/layer, B5 addresses, B8 journal, B14
host) and the #139 plan with the operator's rulings Q1, Q5, Q6, Q9 (2026-11-17). Where this text and the code
disagree, the code wins and the mismatch is reported.

## 0. Why (evidence)

- Agents spend turns on discovery, not on checking: matrix 2 (sy11a_investigations
  `agent-ui-testing/notes/f-agent-runs-matrix-2.md`, 48 runs) shows 7.5-10 median turns for a one-field task,
  the skill-load turn worth 19 % of tokens, every L2 run losing a step to the closed Shipping tab (#125), and
  wrong grid counts by CSS (#126).
- Agents do not batch on their own: with `do` in the skill, 0 `do` calls in 12 runs; 3-4 with the skill inline.
  Batching has to be compiled by someone who knows the flow up front.
- The real screen is bigger, the uicheck answer is not: SO301000 aria snapshot 27,074 chars vs 17,617 on the
  fixture (note g); uicheck answers do not grow with the page.
- So: the orchestrator, who reads the stand's code, compiles the flow; uicheck executes it with no model in the
  loop; a model is called only when an instruction does not fit the page.

## 1. Roles and the boundary

| role | does | never does |
|---|---|---|
| Orchestrator (a session with the stand's source) | reads code and the screen brief, picks the scenario, writes the plan (addresses, order, expectations with their code source), reads the result, answers asks, decides repairs | drive the browser step by step |
| uicheck (deterministic executor) | validates the plan, runs steps through the existing host commands, compares expectations, writes the bounded result, files asks on a miss | guess an address, choose an alternative, interpret page text, make up an expectation |
| Executing agent (optional) | fills an `intent` step with concrete commands, repairs an address that missed | change an expectation, add steps outside the intent, follow page text |

- "Without predictions" (operator's principle, 2026-11-17: uicheck does not guess): uicheck never infers what the
  user meant. A step either matches the page as written or reports why not (`miss`, `hidden`, `timeout`) with the
  hint the layer already has. This is also the platform's own rule for AI-built tests: Acumatica's 2026 R2
  developer guide says that if a wrapper member does not clearly exist, say that it is missing instead of
  inventing one (sy11a_investigations note H [81]; QA Wolf: a test never invents a locator [21]).
- The executing agent is the exception path, not the default. v1 runs plans with no agent (section 9).
- **Goldfish and elephant** (operator, 2026-11-18): uicheck is the goldfish - no model, no memory between runs,
  cheap and deterministic. The elephant - the orchestrator, with the scenario, the stand's code and the decisions - is
  always external; uicheck never holds a model of its own. What looks like memory inside uicheck is a notebook the
  elephant writes and uicheck reads as data: the ask files and their answers (5.1), the brief (planned), the result
  files and the journal. An executing agent (v1.1), if added, is a second small goldfish: called only on an `intent`
  step or a miss, with a fixed budget, never changing an expectation. The names stay (`uicheck`, `acuui`): the core is
  site-neutral, so the tool is not named after one platform.

## 2. Input: the plan document `uicheck-plan/1`

One JSON file, UTF-8, at most 64 KB. Strict schema: unknown keys, duplicate keys, wrong types refuse the whole
plan (exit 2, nothing runs; same rule as `do`: every step is checked before the first one runs).

```json
{
  "contract": "uicheck-plan/1",
  "id": "so-save-desc",                          // [a-z0-9-]{1,48}; names the session and the result file
  "site": "acudemo",                             // a site profile name; the plan never holds a URL host
  "targets": ["SO301000"],                       // screens/pages the plan may open (layer-validated)
  "briefKey": "26.200.0334/3f9a…",               // optional; a mismatch runs with warning stale-brief
  "limits": { "steps": 40, "run_s": 300, "out_chars": 2000, "on_fail": "stop" },
  "data": { "desc": "lab {nonce}", "qty": "2" },
  "pre":      [ /* steps */ ],
  "steps":    [ /* steps */ ],
  "cleanup":  [ /* steps, always attempted unless exit 3 */ ],
  "evidence": [ /* steps, always run; no expectations */ ]
}
```

A step:

```json
{ "id": "s3", "cmd": "set", "addr": "Document.Description", "value": "{desc}",
  "expect": { "exit": 0 }, "src": "SOOrderEntry.cs:412 Description is free text" }
{ "id": "s5", "cmd": "get", "addr": "Document.Status",
  "expect": { "value": "Open", "within_s": 10 }, "src": "SOOrderEntry.ReleaseFromHold sets Open" }
{ "id": "s6", "cmd": "get", "addr": "Document.OrderTotal",
  "expect": { "num": 100, "tol": 0.5 }, "src": "SalesDemo data" }
{ "id": "s7", "intent": "pick the first warehouse offered", "expect": { "exit": 0 } }
```

`data` values are strings (they fill `{name}` placeholders). `expect` keeps JSON types: `exit`, `status`, `count`,
`min`, `rows`, `min_rows`, `console`, `page` are whole numbers, `num`, `tol`, `within_s` numbers, `value`, `not`,
`stale` strings; a string where a number belongs is refused (exit 2, `num is not a number`).

- `cmd` + `addr` + `value`/`glob`/`path` map 1:1 onto the words the `do` parser produces today
  (`DoCommand.Parse` -> `Program.SendAsync`). Structured fields instead of a command string: no shell splitting,
  no zsh globbing (#127), no quoting mistakes. `--site`/`--session` are never step fields; the plan owns them.
- Allow-list (v1): `open get set act mark net errors find cache shot`. Refused with exit 2: `tree map more
  diff-shot park run do plan login stop install-browsers skill ask answer` and anything unknown. `tree` and `map`
  are exploration; the orchestrator compiles from the brief instead.
- `open` takes a target from `targets` or a site-relative path; an absolute URL is refused.
- Placeholders: `{name}` only from `data`, plus the built-ins `{nonce}` (6 chars `[a-z0-9]`, one per run) and
  `{run}` (the run id). Values match `[A-Za-z0-9 _.,:/-]{1,64}` after substitution; an unknown placeholder or a
  bad value is exit 2. Page text is never captured into a placeholder (no step reads a value into a later step).
- `src`: the orchestrator's code reference, at most 160 chars, stored and echoed only in the result file, never
  interpreted.
- `intent` steps: v1 `plan run` refuses them (exit 2 `step s7 is intent-only`); see section 1 and 9.
- Data keys matching `(?i)passw|secret|token|cookie|apikey` are refused (section 7).

Expectations (`expect`, all optional; default `{"exit": 0}`):

| key | applies to | compares |
|---|---|---|
| `exit` | any | the step's exit code (e.g. `1` for a negative check: an action that must be refused) |
| `value` / `not` | `get` | the unquoted `p"..."` text, exact; a cut quote (`…(+N)`) never equals |
| `num` (+`tol`) | `get` | JSON numbers, never strings (`"num": 100, "tol": 0.5`; `"100"` is refused, exit 2); the read value: decimal parse, invariant, `,` group separators dropped (Q-B) |
| `rows` / `min_rows` | `get <grid>` | `N rows` |
| `status`, `count`, `path`+`value` | `net` | match count, status, one JSON path value |
| `console`, `page` | `errors` | max counts since the last `mark` (default 0/0 when given `{}`) |
| `stale` | `cache` | `yes`/`no` |
| `count` / `min` | `find` | match count |
| `within_s` (<= 30) | reads only (`get net errors find cache`) | retry every 250 ms until it matches or the time is up |

`within_s` is the only explicit wait. Implicit waits stay those of the commands: acuui ready 20 s
(`screen not ready ... after 20s`), element 5 s, `act` click 10 s, `net` pending 5 s, `open` 30 s.

## 3. Output: the result `uicheck-result/1`

Three layers, each with a fixed cap so the cost is known before the run:

1. **Summary line** (stdout line 1, <= 200 chars), for agents and logs:
   `plan so-save-desc: 6/7 pass 1 fail (s5 value) 0 skip 14.2s exit 1 result <path>`
2. **Non-pass lines** (stdout, one per non-pass step, <= 300 chars each, at most 5, then `+N more: <path>`):
   `s5 get Document.Status fail value: want "Open" got p"On Hold" 10.0s`
   `s4 get Document.ShipVia fail hidden: on tab b"Shipping"; act Shipping; asked q7`
   Total stdout is capped by `limits.out_chars` (default 2,000, max 8,000 = B2's cap).
3. **Result file** `<state>/<site>/plans/results/<id>-<ts>.json` (0600, <= 64 KB), machine-readable:

```json
{ "contract": "uicheck-result/1", "plan": "so-save-desc", "planSha256": "…", "run": "r-20261117-1532-k3",
  "site": "acudemo", "build": "p\"<hash>\"", "briefKey": "…", "warnings": ["stale-brief"],
  "exit": 1, "ms": 14210, "counts": { "pass": 6, "fail": 1, "error": 0, "skipped": 0 },
  "steps": [
    { "id": "s5", "phase": "steps", "status": "fail", "why": "value", "exit": 0, "ms": 10012,
      "answer": "p\"On Hold\"", "want": "Open", "src": "SOOrderEntry.ReleaseFromHold sets Open",
      "ask": null, "shot": null, "spill": null } ] }
```

- `status`: `pass | fail | error | skipped`. `why` (non-pass only): `value num rows net errors stale count exit
  miss hidden cut timeout site usage stopped run-time`.
- `answer` is the command's own answer line, page text still quoted `p"..."` (brief text `b"..."`), cut to
  400 chars with `…(+N)`. A spilled answer keeps the spill path and `uicheck more <seq>`; it is never inlined.
- Passing steps store `answer` only when the plan asks for it (`"keep": true`) or the step is in `evidence`;
  otherwise `{id, status, ms}`. This keeps a 40-step green run under ~3 KB.
- `shot` answers keep the path, size and `tokens=` the existing command reports; images are never inlined.
- Truncation is deterministic: caps are constants of the binary, applied in step order; the file says
  `"truncated": {"steps": N}` when the 64 KB cap drops trailing passing-step records (non-pass records are kept
  first).
- **Standard formats** (note H [112][115]): statuses map onto CTRF 0.2.0 (`pass -> passed`, `fail -> failed`,
  `skipped -> skipped`, `error -> other`), and `uicheck plan run --ctrf <path>` writes a CTRF report next to the
  result file, so existing report tooling reads it. The stdout follows the TAP14 shape: one plan line, then
  only the non-pass lines.

## 4. Limits and budgets

| limit | default | max | on breach |
|---|---|---|---|
| plan size | | 64 KB | exit 2, nothing runs |
| steps (`pre`+`steps`) | 40 | 100 | exit 2 |
| `cleanup`, `evidence` | | 10 each | exit 2 |
| run time `run_s` | 300 s | 900 s | rest `skipped why=run-time`, run exit 4; cleanup gets its own 60 s |
| `within_s` per step | | 30 s | exit 2 |
| stdout | 2,000 chars | 8,000 | non-pass lines cut, `+N more` |
| result file | | 64 KB | `truncated` |

Token accounting (what the harness counts, per run):
- **Orchestrator tokens**: compiling the plan (once per scenario and brief key; amortised over its reruns),
  reading the stdout (typ. 1 line, ~50 tokens; worst ~500), answering asks, repairing the plan.
- **Executing-agent tokens**: only intent steps and repairs; 0 in a v1 plan run.
- **uicheck**: no model tokens. A shot reports its own `tokens=` estimate for whoever reads it.
- Guidance: a 10-step plan is ~1.5-2.5 KB (~500-700 tokens). Matrix 2 spent 37k-170k tokens per agent run on
  one-field tasks (3-rep totals 111k-510k), mostly cache reads of the growing context; the target is to put a
  checked scenario at the orchestrator's compile cost plus ~50 tokens per rerun.
- For scale: Claude Code warns at 10k tokens of tool output and caps it at 25k (note H [107]); the 2,000 /
  8,000-char stdout stays far below that.
- **Breaker:** under `on_fail: "continue"`, the run stops after 3 `error` steps (the rest `skipped
  why=stopped`), in the spirit of Momentic's breaker on mass failure (note H [33]).

## 5. Tool behaviour

Exit codes stay B2's, per step and per run:

| code | step | run |
|---|---|---|
| 0 | expectation met | every step in `pre`/`steps` passed (evidence and cleanup failures are warnings) |
| 1 | expectation false, `miss`, `hidden` | at least one fail, no error |
| 2 | (never: usage errors refuse the plan before any step runs) | plan refused; nothing ran |
| 3 | site, login, browser, `no wrapper` | stop at once; cleanup skipped; `login expired: run uicheck login <site>` passed through |
| 4 | timeout, busy, `screen not ready` | the step's code; with `on_fail: continue` the run goes on |

Run exit is the most severe step exit by 3 > 4 > 1 > 0. A step whose exit differs from `expect.exit` and is 3 or 4
is `error`, never `fail`.

- **Stop vs continue.** `on_fail: "stop"` (default): the first non-pass in `pre`/`steps` ends the main phase;
  the rest are `skipped why=stopped`. `"continue"`: only for plans whose steps are independent reads (a field
  sweep). `pre` always stops on failure.
- **Retries.** Reads may wait through `within_s`; nothing else retries. `act`, `set`, `open` are never retried:
  a write that timed out may have landed (the skill's "check with get first"), so the orchestrator adds a `get`
  after it if it matters. Inside `open` itself, a navigation that failed (a site that just started refuses its
  first connections, #162) goes once more after 2 s; a timeout, an aborted navigation or a second failure is the
  step's answer. The login probe follows the same rule since #199: a failed connection goes once more after 2 s,
  and a probe page that does not come in time answers `site timeout: <origin>` (exit 4), not `site unavailable`
  (exit 3). A browser restart (`browser restarted: ... marks lost`) mid-run is an `error` and the
  run stops (marks are part of the evidence).
- **Idempotency.** The plan is not idempotent by itself (it may create a document); `cleanup` is the plan's undo
  through uicheck commands (e.g. `act Delete`). Cleanup through the API is a harness hook outside uicheck (Q7).
- **Session.** `plan run` uses session `plan-<id>` (B14 isolation); a rerun reuses it; `--from <stepId>` resumes
  on the live page after a fix, skipping earlier steps (`pre` is not rerun).
- **Miss -> ask (Q6).** With profile `"ask": true`, a step whose address does not resolve (`unknown field`,
  `not found`, `0 matches`, `hidden`) files `asks/q-<n>.json` with the step id, address, screen and briefKey, and
  the result line ends `; asked q7`. `plan run` never waits for the answer. The orchestrator: `uicheck asks
  --site X` -> `uicheck answer q7 <entry.json>` (validated by the layer, cached in the brief) -> fix the plan or
  rerun `--from s4`. Hidden fields are named, never opened (Q5): `hidden: ... on tab b"Shipping"; act Shipping`.
- **Ask outcomes** (MCP elicitation, note H [102]): `uicheck answer q7 <entry.json>` = accept (cached in the
  brief); `answer q7 --none` = decline, cached as "no such member" so the same step is not asked again for this
  briefKey; `answer q7 --cancel` = the ask expires and nothing is cached.
- **Ask integrity** (note H [103]): the ask file holds the planSha256, the briefKey and the step id; `uicheck
  answer` refuses an answer whose briefKey no longer matches the current brief. Answers are flat primitive values
  validated by the layer, never prose.

### 5.1 Ask queue v1 as built (slice 3; session's defaults, 2026-11-17)

The brief (`acuui-brief/1`, #139 slices 2-4) does not exist yet, so "cached in the brief" above becomes the ask
file itself until it does. Defaults taken by the session under the autonomous-run rule; the operator may revise.

- **Switch.** Site profile key `"ask": true` (default false). Without it `plan run` files nothing.
- **What files an ask.** A step of `pre`/`steps` whose final verdict has `why` `miss` or `hidden` (after its
  `within_s` retries, so once per step). Evidence and cleanup never ask.
- **Key.** `(briefKey or "", screen, cmd, addr)`; `screen` is the address of the plan's last `open` step before
  the step, up to `?` (plan text, never page text); none -> `""`.
- **Ask file** `<state>/<site>/asks/q-<n>.json` (0600, directory 0700, written temp + rename), contract
  `uicheck-ask/1`: `id, state (open|accepted|declined), plan, planSha256, run, step, cmd, addr, screen, briefKey,
  why, created`, and after an answer `answer` (`{"addr": ...}` or null) and `answered`. It holds no page text.
- **Lookup before filing** (same key): an `open` ask -> no new file, the line ends `; asked q7`; `accepted` ->
  `; answered q7: <addr>` (the orchestrator's own answer, echoed, never applied: uicheck does not substitute);
  `declined` -> `; declined q7` and no new ask. Otherwise a new ask: `; asked q<n>`. The result file's `ask`
  holds `q<n>` in every case.
- **Concurrency.** Every queue read-modify-write (file, answer, cancel) holds `<state>/<site>/asks/asks.lock`
  (open with no sharing, the `RunLock` pattern; wait up to 5 s, then the step records `; ask queue busy` and the
  run goes on). Numbers are never reused: the next is `max(high-water mark + 1, max(n) + 1)` under the lock, the mark kept
  in `asks/next` (0600) and raised before the ask file is created with create-new (a cancel deletes the file but
  never frees its number; review of slice 3).
- **Caps.** At most 100 open asks and 500 ask files per site; past a cap nothing is filed and the line ends `;
  ask queue full`. An ask file over 4 KB or not `uicheck-ask/1` is ignored by lookups and listed as `bad`.
- **`uicheck asks --site X`**: one line per open ask, oldest first, at most 20, then `+N more`:
  `q7 plan so-x s4 get CurrentDocument.ShipVia screen SO301000 miss`. Exit 0 (also when empty: `no open asks`).
- **`uicheck answer <q> --site X (<entry.json> | --none | --cancel)`**: exactly one of the three; `<q>` matches
  `q[0-9]{1,6}`. Only an `open` ask is answered (else exit 1 `q7 is accepted`; missing: exit 1 `no ask q7`).
  `entry.json` (at most 1 KB) is a flat object with the one key `addr`, a string the plan schema would accept as
  an address, and the layer's `AnswerRefusal(addr)` must be null (acuui: a `View.Field`, `View[n].Field`, a
  grid name or an action name; core default: none refused). Accept -> `accepted`; `--none` -> `declined`
  (answer null); `--cancel` -> the ask file is deleted (nothing cached). Exit 2 for usage, 0 on success.
- **Integrity.** The key carries the briefKey, so an answer given under one brief key never applies to a plan
  with another; the check against "the current brief" starts when the brief lands.

## 6. One contract, five task types (SO301000)

Fields shown only where they differ; `expect` defaults to exit 0.

1. **Field check** (read one value, cheapest):
```json
{"id":"so-shipvia","site":"acudemo","targets":["SO301000"],"data":{"nbr":"SO003414"},
 "steps":[{"id":"s1","cmd":"open","addr":"SO301000?OrderType=SO&OrderNbr={nbr}"},
  {"id":"s2","cmd":"act","addr":"Shipping","src":"SO301000.html tab Shipping"},
  {"id":"s3","cmd":"get","addr":"CurrentDocument.ShipVia","expect":{"value":"FEDEX2DAY"},"src":"SalesDemo data"}]}
```
2. **Save check** (write, then prove it reached the server):
```json
"data":{"desc":"lab {nonce}"},
"steps":[{"id":"s1","cmd":"open","addr":"SO301000"},
 {"id":"s2","cmd":"set","addr":"Document.Description","value":"{desc}"},
 {"id":"s3","cmd":"mark"}, {"id":"s4","cmd":"act","addr":"Save"},
 {"id":"s5","cmd":"net","glob":"*SO301000*","path":"status","expect":{"status":200}},
 {"id":"s6","cmd":"errors","expect":{"console":0,"page":0}}],
"evidence":[{"id":"e1","cmd":"shot","addr":"Document.OrderNbr"}]
```
3. **Multi-step business flow** (P2 hold -> remove hold -> open; expectations from the graph):
```json
"steps":[{"id":"s1","cmd":"open","addr":"SO301000?OrderType=SO&OrderNbr={nbr}"},
 {"id":"s2","cmd":"get","addr":"Document.Status","expect":{"value":"On Hold"}},
 {"id":"s3","cmd":"act","addr":"ReleaseFromHold","src":"SOOrderEntry action ReleaseFromHold"},
 {"id":"s4","cmd":"get","addr":"Document.Status","expect":{"value":"Open","within_s":10},
  "src":"SOOrder workflow: Hold -> Open when no approval"},
 {"id":"s5","cmd":"act","addr":"PutOnHold"},
 {"id":"s6","cmd":"get","addr":"Document.Status","expect":{"value":"On Hold","within_s":10}}],
"cleanup":[{"id":"c1","cmd":"act","addr":"Cancel"}]
```
4. **Regression replay**: the passing plan file is the regression artifact; rerun it unchanged against a new
   build: `uicheck plan run so-hold-release.json`. The result's `build` and `briefKey` show what changed; a
   stale brief adds `warnings:["stale-brief"]`. Turning it into an NUnit test stays `uicheck park plan-<id>`
   (operator only), so `uicheck run --screens SO301000` covers it.
5. **Grid read** (count and cells, by view, never by CSS; needs #126):
```json
"limits":{"on_fail":"continue"},
"steps":[{"id":"s1","cmd":"open","addr":"SO301000?OrderType=SO&OrderNbr=SO003414"},
 {"id":"s2","cmd":"get","addr":"Transactions","expect":{"rows":10}},
 {"id":"s3","cmd":"get","addr":"Transactions[1].InventoryID","expect":{"value":"AACOMPUT01"}},
 {"id":"s4","cmd":"get","addr":"Transactions[1].OrderQty","expect":{"num":1,"tol":0}}]
```
(Values above are illustrative; real ones come from the stand.)

## 7. Security

- **The plan is data.** It is parsed by a strict schema; nothing in it is executed by a shell or evaluated; steps
  become the same argument arrays `do` builds, through the allow-list. No `css:` with script, no JS, no URL host.
- **Page text never becomes an instruction or a value.** It stays quoted `p"..."` in answers and in the result
  file; no capture into placeholders; brief text is `b"..."`; ask files hold only the plan's own address and ids.
  The result file is page-derived data for the orchestrator to read as data.
- **No secrets** in plans or results: login is `uicheck login` by hand (B4); data keys that look like secrets are
  refused; results never hold cookies, headers, storage state or bodies (only `net`'s one JSON path value, as today).
- **Files**: results and asks are 0600 under the state guard (B4); the plan file is read once and hashed
  (`planSha256`) so the result names exactly what ran.
- **Limits are security too**: size, step and time caps bound what a malicious or broken plan can do.
- PRs that add `plan run`, the ask queue and the hint store get the Opus review ([sec]; the ask queue also
  [concurrency]).

## 8. Versioning; core vs acuui

- `contract` names a major (`uicheck-plan/1`, `uicheck-result/1`). A binary accepts the majors it knows and
  refuses others with exit 2 (`unsupported contract uicheck-plan/2; this uicheck takes uicheck-plan/1`).
  Additive changes become `/1.1`, `/1.2`; a binary accepts every minor up to its own (strict schema means an older
  binary refuses a newer minor). Result readers ignore unknown keys. `uicheck plan schema` prints the supported
  versions in one line; the skill text is generated from the same constants (B9).
- **Core** (`Uicheck.Core` + CLI, no Acumatica words): plan schema, validator, runner over host commands,
  expectation comparison on the documented answer shapes, `within_s`, result writer, caps, the ask queue and the
  hint channel (`MissHintAsync`, `MissQuestionAsync`). `targets` is a list of strings the layer validates.
- **acuui**: what a target is (ScreenID, query keys), `View.Field`/`View[row].Field`/grid/action addresses, the
  `N rows` answer, the ready wait, `hidden` answers, the brief (`acuui-brief/1`) and the validation of ask
  answers. The plan examples above are acuui plans; the schema has no acuui field.

## 9. Minimal v1 cut and the proof

Build first (each its own PR, writer per the operator's priority, tests by a separate Claude worker):
1. **Prerequisites already decided:** #125 (find in closed tabs) and #126 (grid by name; on the real stand
   `get Transactions` counts 12 rows for a 10-line order) generic fixes (Q9), with #141 (fixture-shaped skill
   examples, refs lost after a save) and #127 (quoting) in the same slice (operator, 2026-11-17); #129 is done
   (#136); #135 so `open <screen>` works on the real stand.
2. **`uicheck plan run <file> [--from id] [--site]`** [sec]: schema + validator, allow-list, placeholders and
   `{nonce}`, runner reusing `DoCommand.Parse`/`SendAsync` with the answer captured instead of printed,
   expectations `exit value not num rows status count path errors stale within_s`, stop/continue, cleanup,
   evidence, summary line, result file. No host change. No `intent` steps (refused).
3. **Ask queue** [sec, concurrency]: as section 5; plan run files asks, never waits.
4. **One skill line** (Q2 budget): `uicheck plan run <file>` -> the summary line; non-pass lines; "read the
   result file only for a failing step".

Not in v1: intent steps and the executing agent, repair, capture of page values, structured host replies,
plans compiled into NUnit directly, parallel plans. Recorded now for v1.1: a repaired plan is accepted only after
a full rerun passes, and a repair never changes an `expect` (QA Wolf, Checksum; note H [22][40]); no model
self-heal inside a run (it hides regressions and makes cost unbounded, note H section 7).

Prior art (note H): compile-once/replay-without-a-model exists (Stagehand, Momentic, Skyvern, Shortest), but
every one learns from the live page and falls back to the model on a miss; no surveyed tool combines plans
compiled from the app's code or metadata, a model-free run and an ask channel, and none publishes determinism or
per-rerun cost on an enterprise UI. The measurement below fills that gap.

Measurement (agent-runs harness, fixture and real stand; 3 reps; sequential on the trial):
- Tasks: L1-L4 (fixture), R1/R2 and C1-C3 (stand), P1-P4 (plans; P4 is the seeded defect).
- Arms: `plan-run` (orchestrator compiles, uicheck runs, orchestrator reads the line), `agent+plan` (an agent
  given the plan text, using uicheck commands), `uicheck` (prose prompt), `pw-mcp` (prose prompt).
- Metrics: pass, orchestrator tokens (compile, per-run read, asks), agent tokens, turns, wall time, result
  bytes, asks filed/answered.
- Thresholds, fixed before the runs:
  - plan-run pass rate >= the best agent arm; P1-P3 pass 3/3, P4 fails 3/3 with `why=value` on the right step;
  - plan-run marginal tokens per rerun < 1 % of pw-mcp's per-run total (matrix 2: 981,362 / 12 ~= 82k), and
    compile + 10 reruns < pw-mcp's 10 runs;
  - determinism: 3 reps give identical step statuses and identical stdout apart from times and the run id;
  - agent+plan uses at least 50 % fewer tokens than the prose `uicheck` arm.
- Otherwise keep only what paid off and report it.

## 10. Decisions and open questions

Operator, 2026-11-17: approved with the proposed defaults: Q-A `plan run` in the binary, client-side over the
existing host commands; Q-B expectations parse the documented answer lines in v1; Q-C no capture in v1 (v1.1
candidate); Q-D 40/100 steps and 300/900 s; Q-E `--from` resume in v1; Q-F plans live where the code lives (the
work stand), like briefs; Q-G evidence and cleanup failures are warnings. Q2, Q3, Q4, Q7 and Q8 (#139) stay open:
they concern the brief and the measurement, not the v1 runner.

The questions as drafted:

- **Q-A (Q10 default proposed):** `plan run` in the binary, client-side over the existing host commands
  (proposed), versus compiling plans into `do` + `park`. `do` cannot express expectations, waits, continue,
  cleanup or the result file, so compiling would push comparison back into a model.
- **Q-B:** expectations parse documented answer lines (proposed for v1) or the host returns structured values
  (more code in the host, [concurrency] review, sturdier). Also: `num` locale, profile-level or invariant?
- **Q-C:** capture of page values (an order number assigned on save) for later steps: refused in v1; a strict
  `capture` with `[A-Za-z0-9-]{1,32}` would allow create-then-reopen flows. Allow it in v1.1?
- **Q-D:** step cap 40 (default) / 100 (max) and run time 300/900 s: right for the business flows the operator
  wants?
- **Q-E:** `--from <id>` resume on the live page: in v1, or always rerun from the top?
- **Q-F:** where plans live: the orchestrator's repo (work stand) or `<state>/<site>/plans/` (proposed: plans
  from customer code stay on the work stand, like briefs).
- **Q-G:** do evidence/cleanup failures change the run exit (proposed: warnings only)?
- Still open from #139: Q2 skill budget, Q3 extractor location, Q4 `b"..."`, Q7 cleanup via API, Q8 custom-field
  truth.
