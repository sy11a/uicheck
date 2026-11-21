# Proposal (draft 1, for challenge): the feedback loop around UI checks (#195)

Author: the orchestrating session (Fable), 2026-11-21. Inputs: `docs/research/r2-feedback-loop-retry-escalation.md`
(R2), `docs/cases/0002-execution-contract/spec.md` (the plan contract, "spec 0002"), #194, #139, the R2 Haiku rerun
of 2026-11-21. Status: a draft to be attacked, not a decision.

## 1. The problem in one paragraph

The operator works on a feature or a bugfix. The orchestrator model ("elephant") reads code and proposes UI
checks; a cheap executor ("goldfish": `uicheck plan run` with no model, or a Haiku agent with uicheck commands)
runs them on the real UI; the results decide what the operator does next. Today a failure of any kind comes back
as one of four exit codes and a line of prose, and what happens next is whatever the orchestrator model thinks of.
Nothing bounds its retries, nothing stops it from "fixing" an expectation until the check passes, and a pass is
the executor's own claim. The operator named three failures: (1) the elephant's proposal is wrong (it missed what
two icon actions do) and it can loop on the false premise; (2) the goldfish has a good instruction and fails to
connect it to the real UI tree; (3) the right steps give a result that misses the prediction.

## 2. Hypotheses (each one testable; thresholds in section 8)

- **H1 (control is code).** If retries, attempt caps, loop detection and the verdict are computed by a
  deterministic controller, and the models are only called at fixed points with a fixed question, then no
  failure class ends in an unbounded loop or in an edited expectation. A prompt-only loop policy (the same rules
  as skill text) will break them in a measurable share of seeded cases.
- **H2 (classification at the tool).** If `uicheck` itself names the reason of every non-pass with a fixed word
  that separates environment-transient, environment-terminal, grounding and prediction-miss, the controller's
  action table needs no model, and misclassification (a slow site reported as down, #194) goes to zero on seeded
  faults.
- **H3 (a pass is a claim).** A second read of the same fact by another route, taken without a model, catches the
  silent wrong answers of the known kind (a selector's display text taken for its code, a read from the wrong
  tab or row) that the first route passes.
- **H4 (triage is fixed).** A prediction miss can be sorted into environment / grounding / data / flaky /
  stable-mismatch by a fixed order of deterministic checks. Only "stable mismatch" needs a mind, and that mind
  is the human's when the prediction came from code, the elephant's when it was a guess.
- **H5 (agent output is a hypothesis).** What a model executor reports (research, reproduce) is never a verdict.
  It becomes one only after its path is written as a plan and replayed with no model.
- **H6 (cost).** The loop adds no model tokens on a green check and at most a 2x wall-time factor; on a failing
  check it saves orchestrator tokens against free-form retrying.

## 3. Architecture

Five parts. The first three are deterministic code in `uicheck` (core, no Acumatica words, no model). The
elephant and the human are outside and are told what is wanted from them in one line.

```
 human  <-- report block (uicheck-verdict/1), ack command (operator only)
   ^
 elephant (orchestrator model): writes checks, answers asks, revises a check ONCE per premise
   ^   one line: verdict + next=<word>
 [C] controller  `uicheck check run`: attempts, backoff, triage, second route, signatures, caps
   |        \__ [L] ledger <state>/<site>/checks/<id>/ledger.jsonl  + [B] breaker <state>/<site>/breaker.json
 [P] plan runner (spec 0002, exists)  --> host commands --> browser
   ^
 [R] reason vocabulary at every command answer (core + layer)
```

### 3.1 [R] Reason vocabulary (extends spec 0002's `why`)

Exit codes stay 0-4 (B2). Every non-pass answer maps to one reason word by a table in core, tested row by row:

| class | words | numeric exit | controller action |
|---|---|---|---|
| env-transient | `timeout` `busy` `not-ready` `site-slow` `restarted` | 4 (`site-slow` moves from 3 to 4: #194) | rerun the whole check after backoff |
| env-terminal | `site-down` `login` `setup` `session-limit` | 3 | stop; breaker; human |
| grounding | `miss` `hidden` `ambiguous` `stale-ref` | 1 or 2 as today | ask; no rerun until answered |
| prediction | `value` `num` `rows` `net` `errors` `stale` `count` `exit` | 1 | triage (3.4) |
| caller | `usage` | 2 | refuse; fix the check |
| write | `write-unknown` | 4 | read back; never repeat blind |
| budget | `run-time` `stopped` | 4 | as spec 0002 |

`site-slow` vs `site-down`: a navigation that timed out is slow; a refused connection (after the one retry of
#184) is down. The login probe gets the same rule and the same one retry as `open`.

### 3.2 The check document `uicheck-check/1`

One JSON file, strict schema, <= 64 KB. It wraps one plan and adds what the loop needs to judge it:

```json
{ "contract": "uicheck-check/1", "id": "so-release-opens",
  "claim": "Remove Hold moves an SO from On Hold to Open",
  "premises": [
    { "id": "p1", "text": "ReleaseFromHold sets Status Open", "basis": "code", "src": "SOOrderEntry.cs:412" },
    { "id": "p2", "text": "the second toolbar icon opens the notes panel", "basis": "guess", "src": "" } ],
  "plan": { "contract": "uicheck-plan/1", "...": "as spec 0002; a step may carry \"premise\": \"p1\" and \"gate\": \"human\"" },
  "verify": [ { "for": "s4", "steps": [ { "id": "v1", "cmd": "net", "glob": "*SO301000*", "path": "Document.Status.value",
                "expect": { "value": "N" } } ] } ],
  "limits": { "attempts": 3, "backoff_s": 5 } }
```

- `basis`: `code` (read from the stand's source), `data` (known test data), `observed` (seen in an earlier
  verified run, names its verdict file), `guess`. Uninterpreted text otherwise.
- `verify`: second-route steps for a main step: another way to read the same fact (a `net` JSON path, a re-open
  in a fresh session, another field that must agree). Run only after the main phase passes, in a fresh session.
- `gate: "human"` on a step: the controller stops before it unless the ledger holds an ack for this check sha.

### 3.3 [C] The controller `uicheck check run <file>`

A state machine over plan runs. It prints one line and writes `uicheck-verdict/1`.

```
attempt n (fresh session check-<id>-<n>):  plan run -> result
  all pass            -> verify phase -> routes agree: VERIFIED-PASS
                                      -> a route differs: UNVERIFIED reason=routes-differ   (finding: 5a or grounding)
                                      -> no verify steps: UNVERIFIED reason=single-route
  env-transient       -> n < attempts: wait backoff*2^(n-1) + jitter, attempt n+1
                         else UNVERIFIED reason=<word>; breaker +1
  env-terminal        -> BLOCKED reason=<word>; breaker opens; next=human
  grounding           -> ask filed (spec 0002 5.1); BLOCKED reason=<word> next=answer:<q>
  prediction miss     -> triage (3.4) -> UNVERIFIED | FLAKY | VERIFIED-MISMATCH | PREMISE-UNCONFIRMED
  human gate reached  -> BLOCKED reason=gate next=human
```

Summary line (<= 200 chars): `check so-release-opens: verified-mismatch s4 value attempts=2 next=human verdict <path>`.
`next` is one of `done`, `answer:<q>`, `revise:<premise>`, `observe:<premise>`, `human`, `wait:<seconds>`.

Verdicts: `verified-pass`, `verified-mismatch`, `premise-unconfirmed`, `flaky`, `unverified`, `blocked`.
Check exit code: 0 only for `verified-pass`; 1 for `verified-mismatch`, `premise-unconfirmed`, `flaky`; 3 for
`blocked` on env-terminal; 4 for `unverified` and other `blocked`.

### 3.4 Triage of a prediction miss (fixed order, no model)

1. **Environment:** `cache` says stale, or `errors` since the run's first mark are over 0, or the result's
   build differs from the check's `build` when given -> `unverified reason=stale|errors|build`.
2. **Second route for the missed step** (when `verify` has one): the route agrees with the expectation while the
   main read does not -> `unverified reason=routes-differ` (a grounding or typed-read problem, not a product
   finding).
3. **Data:** a `pre` step failed -> `blocked reason=data next=revise` (never reached as a "miss": `pre` stops first).
4. **Rerun** once, fresh session, same file: a different step status -> `flaky` (both results kept); the same ->
   stable.
5. **Stable:** the missed step's premise has basis `guess` -> `premise-unconfirmed next=observe:<p>` (the elephant
   must look, not assert). Any other basis -> `verified-mismatch next=human`, with want, got, `src`.

### 3.5 [L] Ledger and the revision guard (the false-loop breaker)

`ledger.jsonl` per check id, append-only, 0600: every attempt (check sha, result path, per-step status and
reason, the failure signature `(step, cmd, addr, reason, sha256(answer line))`), every verdict, every ack.

Rules enforced by `check run` before it runs anything:
- **No expectation edited after a miss.** If the last verdict of this id is `verified-mismatch` or `flaky` and
  the new file changes or drops the `expect` of the missed step (or drops the step), it is refused: exit 2
  `expectation of s4 changed after verified-mismatch: uicheck check ack so-release-opens`.
- **One revision per premise.** After `premise-unconfirmed` the check may be revised once for that premise
  (and the revised premise must not be `guess` again: it must be `observed`, naming the observing run). A second
  miss on the same premise -> `blocked next=human`.
- **Same signature twice after a change -> stop.** A revised check that fails with the signature of the previous
  version is `blocked next=human`.
- **Stall counter per site:** +1 for a check ending without `verified-*`, -1 (floor 0) for one that does; at 3
  every `check run` answers `blocked reason=stalled next=human` until an ack.
- `uicheck check ack <id> [--site]` is an operator-only command like `login` and `park`: the skills forbid it and
  the harness allow-lists deny it. It records an ack line (who cannot be proven; it is a speed bump, not a lock).

### 3.6 [B] Environment breaker

`breaker.json` per site: closed -> open after 3 consecutive env failures across checks, or at once on
env-terminal. Open: `check run` answers `blocked reason=breaker next=wait:<s>` without touching the site. After
the interval one probe (`login --check`) is allowed (half-open): success closes it. Exit-1 answers never count.

### 3.7 Second routes and the typed read

- acuui `get` on a selector answers the code and the shown text as two quoted parts (`p"UPSGROUND" shown
  p"UPSGROUND - UPS Ground"`), so `expect.value` compares the code. Needs a public-documentation fact for where
  the code lives in the DOM or the wrapper; if none, the second route (`net` path of the load response) is the
  only cover.
- A route library per fact type is the layer's hint: for a field, the `net` JSON path of the screen's load/save
  response; for a grid count, the response's row array length; for an action's effect, the status field after
  a re-open.

### 3.8 The model executor (research / reproduce runs)

- Its last line: `RESULT k=v ... seq=<journal seq per value>` or
  `RESULT STOP exit=<n> reason=<word> step=<n> last="<tool line verbatim>"`.
- `uicheck check observed --session S <k=v>...` checks each reported value against the journal (same address,
  same answer): a lint, no model. A STOP whose `last` is not in the journal is flagged.
- The executor is not given the expected value when the task allows ("report what you see").
- Its findings enter a check as `basis: "observed"` premises; the verdict still comes from `check run`.

### 3.9 The report `uicheck check report <id>`

Fixed block from the verdict file and ledger: verdict; claim; per premise basis and src; predicted vs seen (tool
lines verbatim with journal seq); how verified (routes, their lines); attempts with reason and time; unknown
(what was not checked, state possibly left: nonce keys); paths and sha256 of result files. `--lint` re-checks that
every seen value is in the journal and every path exists and hashes equal.

## 4. What each of the operator's cases becomes

1. **Elephant wrong about two icons:** premise `basis: guess` -> a miss is `premise-unconfirmed next=observe`; it
   must run an observing check and come back with `observed`; a second miss stops at the human. If it claimed
   `basis: code` wrongly, the miss is `verified-mismatch next=human`: the human sees want/got/src and corrects it;
   the model cannot edit the expectation without the ack.
2. **Goldfish cannot ground:** `miss/hidden/ambiguous` -> ask to the elephant, answered from code, one changed
   attempt; never a guessed address; a silent wrong element is caught only by the second route (H3).
3. **Right steps, wrong result:** triage 3.4; stable -> the human, with both readings.

## 5. Alternatives considered

- **A. Prompt-only policy** (the retry table as skill text for the orchestrator). Cheapest; no enforcement; the
  model judges its own loop. Kept as the control arm of the measurement.
- **B. A controller outside uicheck** (a script in the harness). No change to the tool; but the ledger and caps
  then live where each project re-implements them, and the work stand would need the script.
- **C. Self-healing executor** (model picks another element). Rejected by spec 0002 section 9; R2 found nothing
  against that.

## 6. Risks I see myself

- `single-route` makes most first checks `unverified`: too strict to be used? (Option: profile flag.)
- The typed read may not be derivable from public documentation.
- The ack is not a security boundary.
- Fresh session per attempt costs time on a slow stand (login reuse? the storage state is shared).
- A check wraps one plan: scenario sweeps (10 variants) need 10 checks; the stall counter may trip on a real
  bug hunt where mismatches are the wanted result.
- State left by a failed attempt (documents created) before the rerun.

## 7. Slices (each its own PR)

S1 reason vocabulary + exit-3 split (#194). S2 fixture fault switches (tests). S3 typed selector read.
S4 `uicheck-check/1` + `check run` single attempt + verdict file. S5 attempts, backoff, ledger, breaker.
S6 triage, second route, flaky. S7 revision guard, ack, human gate. S8 `check report` + lint, `check observed`.
S9 skills (executor STOP form, orchestrator `next=` table). S10 harness tasks and arms; the measurement.

## 8. Measurement (agent-runs harness; thresholds fixed before the runs)

Seeded faults on the fixture, one task each: F1 slow site, F2 site down, F3 login lost, F4 selector display vs
code, F5 field moved to another tab (grounding), F6 wrong premise about an action (the icon case), F7 flaky
value (alternates), F8 write lands but its answer times out, F9 stale build, F10 a real defect (the P4 seed).
Arms: `loop` (controller), `prompt-loop` (alternative A, same rules as text), `today` (no policy).

- H1: `loop` ends every F-task within its attempt cap with zero edited expectations; `prompt-loop` is reported.
- H2: every F1-F3, F9 run carries the right reason word; 0 `site-down` on F1.
- H3: F4 and F5-silent end `unverified reason=routes-differ` 3/3; a true pass ends `verified-pass` 3/3.
- H4: F6 -> `premise-unconfirmed`, F7 -> `flaky`, F10 -> `verified-mismatch`, each 3/3.
- H6: green check: 0 model tokens in the controller, wall time <= 2x one plan run.
