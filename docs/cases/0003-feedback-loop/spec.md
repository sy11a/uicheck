# The feedback loop around UI checks, v1 (#195)

Status: final draft by the orchestrating session (Fable), 2026-11-21, not yet read by the operator. The defaults
in section 9 are the session's; the operator may revise them. History: draft 1 (`proposal-draft1.md`), attacked
by GLM-5.3 (`challenge-glm53.md`: 4 blockers, 11 majors, 4 minors), judged here (section 8). Rests on research R2
(`docs/research/r2-feedback-loop-retry-escalation.md`) and on the plan contract (`docs/cases/0002-execution-contract/spec.md`,
"spec 0002"). Where this text and the code disagree, the code wins and the mismatch is reported.

## 0. Why

The operator's UI checks during a feature or bugfix (research, reproduce, act on several scenarios) decide what he
does next. Three failures he named: (1) the orchestrator ("elephant") proposes a check on a wrong premise (it
missed what two icon actions do) and can loop on it; (2) the executor ("goldfish") has a good instruction and
fails to connect it to the real UI tree; (3) the right steps give a result that misses the prediction. Today
every failure comes back as one of four exit codes and a line; what happens next is whatever the orchestrator
model thinks of; a pass is the executor's own claim. Seen on 2026-11-21: a slow site reported as "unavailable"
(stop, #194), and a confident wrong value with exit 0 (`UPSGROUND - UPS Ground`).

## 1. Hypotheses

Each is tested in section 7. Reworded after the challenge where draft 1 claimed too much.

- **H1 (control is code).** When attempts, caps, triage and the verdict are computed by deterministic code inside
  one `uicheck check run`, no single check ends in an unbounded retry, and a write is never repeated blind. A
  prompt-only policy with the same rules breaks them in a measurable share of seeded cases.
- **H2 (classification at the tool).** When every non-pass carries a fixed reason word produced by `uicheck`,
  the action table needs no model, and a slow site is never reported as a missing one on seeded faults.
- **H3 (a pass is a claim).** A second read by another route, taken without a model, catches the silent wrong
  reads the first route passes (display text for code, wrong tab or row). It checks the reading, not the server:
  two routes fed by one server response can agree on a wrong fact (objection 2), so a change check also needs a
  before-read.
- **H4 (triage is fixed).** A prediction miss sorts into environment / routes-differ / state-left / flaky /
  stable by a fixed order of deterministic checks. A stable miss on a guessed premise goes back to the elephant
  as "observe"; on any other basis it goes to the human.
- **H5 (revisions are visible, not forbidden).** The elephant owns a shell; a file-based lock on it is theatre
  (objection 1). What can be had: every verdict states what earlier verdict on the same fact it follows and
  whether the expectation changed. An edited expectation then cannot reach the human as a clean pass by accident.
- **H6 (cost).** On a green check the loop adds at most 2x the wall time of one plan run and no model call. On a
  failing check the orchestrator spends fewer tokens than with free-form retrying (measured, not assumed).

## 2. Design

`uicheck` stays model-free. The loop is one new command over the existing plan runner; everything it decides is
computed inside one invocation, except one append-only index that exists to make revisions visible.

```
 human    <- report block; decides stable mismatches, write-ran, env-terminal
 elephant <- one line: verdict + next=<word>; writes checks, answers asks, observes guessed premises
 uicheck check run   attempts, write guard, triage, verify routes, verdict file     (new, core)
        |- fact index <state>/<site>/checks/facts.jsonl  (visibility only)            (new, core)
 uicheck plan run    spec 0002                                                       (exists)
 reason word on every non-pass answer                                                (core table + layer)
```

### 2.1 Reason vocabulary

Numeric exit codes stay B2's 0-4. Core holds one table from producer to reason word and class; each row names
the exact answer prefix that produces it and is a test row. Words that exist today keep their spelling.

| class | reason words | action of `check run` |
|---|---|---|
| env-transient | `timeout` `busy` `not-ready` `site-timeout` `site-refused` `site-error` `restart` `run-time` | rerun the whole check after backoff, if the write guard allows |
| env-terminal | `login` `setup` | stop; `blocked`; human |
| grounding | `miss` `hidden` `ambiguous` `stale-ref` `cut` | no rerun; ask as spec 0002 5.1 |
| prediction | `value` `num` `rows` `net` `errors` `stale` `count` `exit` | triage (2.5) |
| caller | `usage` | refuse the check |

- `site-timeout`: a navigation or login probe that timed out. `site-refused`: a connection refused, dropped or
  reset after the tool's own second try. Neither says "down": the tool cannot know. `site-down` is a verdict
  reason only, set by `check run` when its attempts are used up (objection 7).
- `site-error`: `open` answered with `status=` 500-599. Today that is exit 0 (`OpenCommand.cs:137`); in a check
  it is env-transient unless the step's `expect` names the status.
- `login` covers a lost login, a session limit and a drifted probe selector alike: the tool cannot tell them
  apart today (`LoginProbe.cs:72`). The report says so. A separate word waits for the tool's exact message
  (D11).
- Not covered in v1: an application error dialog and a validation message as the expected result (no command
  reads them; open question 10.4).
- Exit code change (#194): `site-timeout` moves from exit 3 to exit 4. `site-refused` stays 3. Callers to change
  in the same PR: spec 0002 section 5 (table and "exit 3 skips cleanup"), `RunAnswer`, `SKILL.md` lines 54-57,
  the harness grader. Cleanup rule added: cleanup is skipped when no step of `pre`/`steps` passed (nothing ran,
  so nothing is to undo).

### 2.2 The check document `uicheck-check/1`

One JSON file, strict schema (unknown or duplicate keys refuse it, exit 2), at most 64 KB.

```json
{ "contract": "uicheck-check/1", "id": "so-release-opens",
  "claim": "Remove Hold moves an SO from On Hold to Open",
  "build": "p\"3f9a\"",
  "premises": [
    { "id": "p1", "text": "ReleaseFromHold sets Status Open", "basis": "code", "src": "SOOrderEntry.cs:412" },
    { "id": "p2", "text": "the second toolbar icon opens the notes panel", "basis": "guess", "src": "" } ],
  "plan": { "contract": "uicheck-plan/1" },
  "verify": [ { "for": "s4", "kind": "net",
      "steps": [ { "id": "v1", "cmd": "net", "glob": "*SO301000*", "path": "Document.Status.value",
                   "expect": { "value": "N" } } ] } ],
  "limits": { "attempts": 3, "backoff_s": 5 } }
```

- `claim`, `premises[].text`: at most 200 chars; `src` at most 160 (as spec 0002). Never interpreted; echoed
  only into the verdict file and the report, never into a command.
- `basis`: `code`, `data`, `observed` (names the verdict file of the observing run in `src`) or `guess`.
- `plan`: a whole `uicheck-plan/1` object. Two additions to a step, both optional: `"premise": "p1"` and
  `"effect": "read"` on an `act` that changes nothing on the server (a tab switch). Every other `act` is a write.
- `build`: optional; when given, a different build in the result ends triage as `unverified reason=build`.
- `verify[]`: second routes. `for` names a main step with an expectation. `kind` is `net` (a JSON path of a
  response seen since the plan's last `mark`), `field` (another address that must agree) or `reopen` (the plan's
  first `open` again in a fresh session, then the steps; only for facts addressable from fixed `data`).
  `net` and `field` routes run in the main session right after the main phase, so marks and requests are there
  (objection 11). Verify steps are reads only.
- Validator rule "change checks need a before-read": when a step with an expectation follows a write, the plan
  must hold, before the first write, a read of the same address whose expectation differs from it. Without it
  the best verdict is `unverified reason=no-before` (objection 2). `"before": "none"` on the check opts out for a
  check that creates its record.
- `limits.attempts` 1-3 (default 3), `backoff_s` 1-60 (default 5).

### 2.3 The controller `uicheck check run <file> [--site]`

```
attempt n (session check-<id>-<n>, stopped at the end of the attempt):
  plan run -> result
  all pass          -> verify routes: all agree            -> verified-pass
                                      one differs           -> unverified reason=routes-differ
                                      none defined          -> unverified reason=single-route
  env-transient     -> write guard (2.4) allows and n < attempts: wait backoff*2^(n-1) + jitter; attempt n+1
                       write guard refuses:                 -> unverified reason=write-ran next=human
                       attempts used up:                    -> unverified reason=site-down|<word> next=wait
  env-terminal      -> blocked reason=login|setup next=human
  grounding         -> ask filed; blocked reason=<word> next=answer:<q>   (ask declined: next=revise)
  prediction miss   -> triage (2.5)
```

Stdout line 1 (at most 200 chars), then the plan's non-pass lines of the last attempt as spec 0002:
`check so-release-opens: verified-mismatch s4 value attempts=2 next=human verdict <path>`

- Verdicts: `verified-pass`, `verified-mismatch`, `premise-unconfirmed`, `flaky`, `unverified`, `blocked`.
- `next`: `done`, `human`, `answer:<q>`, `revise`, `observe:<premise>`, `wait`.
- Exit: 0 `verified-pass`; 3 `blocked` on env-terminal; 4 `unverified` whose reason is env-transient (trying
  later is right); 1 everything else (objection 10). 2 only for a refused check file.
- Every attempt's session is stopped, also after a failure (objection 13).

### 2.4 The write guard

A rerun (after env-transient, or the triage rerun) is allowed only when, in every earlier attempt, no write step
ran, where a write step is any `act` not marked `"effect": "read"`. Otherwise the controller does
not rerun: `unverified reason=write-ran next=human`, with the last write step and what the post-read said
(objection 3). A check may declare `"rerun": "safe"` when its writes are undone by its own `cleanup` and every
cleanup step passed in that attempt; then the rerun is allowed.

### 2.5 Triage of a prediction miss (fixed order; no model)

1. **Environment:** `cache` says stale; `errors` since the run's first mark over 0 when the plan did not expect
   them; the result's build differs from the check's `build` -> `unverified reason=stale|errors|build`.
2. **Second route for the missed step**, when one is defined: it agrees with the expectation while the main read
   does not -> `unverified reason=routes-differ` (a reading problem, not a product finding).
3. **Rerun** once (write guard permitting; else `unverified reason=write-ran`). The rerun's `pre` fails after a
   write of attempt 1 -> `unverified reason=state-left`. The same step now passes -> `flaky` (both results kept;
   the verdict says whether a `within_s` wait ran out in the failing run, objection 5). Same miss -> stable.
4. **Stable:** the missed step's premise has basis `guess` -> `premise-unconfirmed next=observe:<p>`. Any other
   basis, or no premise -> `verified-mismatch next=human`, with want, got and `src`.

The elephant is never asked to explain a miss. It may attach a second reading (file and line) to the report; the
verdict does not change.

### 2.6 The fact index (visibility of revisions)

`<state>/<site>/checks/facts.jsonl`, append-only, 0600, written under `checks/checks.lock` (the `RunLock`
pattern, as `asks.lock`; objection 12). One line per judged step of every check run: fact key `(screen, cmd,
addr)` (plan text, as the ask key), check id, check sha256, the `expect`, the premise basis, the verdict, the
verdict file. An attempt writes an `open` line before it runs and its verdict line after; an `open` line with no
verdict is shown as `crashed` by the next run on that id.

Before judging, `check run` looks up each asserted fact. The verdict file and stdout then carry flags:
- `follows=<verdict>@<file>`: an earlier verdict on the same fact was not `verified-pass`;
- `expect-changed`: the expectation differs from that earlier run's;
- `basis-changed`: the premise basis differs.
A `verified-pass` with `expect-changed` prints as `verified-pass (expect-changed after verified-mismatch)`. This
works across check ids. It does not survive deleting the file, and it says so: the report names the index's
first line date and line count. No refusal, no ack command, no stall counter in v1 (objections 1, 14).

### 2.7 The verdict file and the report

`<state>/<site>/checks/results/<id>-<ts>.json` (`uicheck-verdict/1`, 0600, at most 64 KB): check sha256, claim,
premises, verdict, reason, next, flags, per attempt the plan result path with its sha256 and reason, per judged
step want / got (the tool's answer line, page text still quoted `p"..."`) / journal sequence number / poll count
and waited ms against `within_s` (objection 19), per verify route its kind and line, triage steps taken.

`uicheck check report <id> [--site] [--lint]` prints a fixed block of at most 2,000 chars:
verdict line with flags; claim; premises with basis and src; predicted vs seen; how verified (route kinds; `net`
and `field` are marked "same server response as the main read" when that holds); attempts; unknown (what was
not verified, state possibly left: the run's `{nonce}`); paths. `--lint` re-checks that every seen line is in the
journal (a missing journal line reports `journal-missing`, not a finding: journal writes are best-effort,
`HostJournal.cs:10`), that paths exist and that hashes match. Page text keeps its quoting in the report
(objection 16).

### 2.8 What the three cases become

1. **Wrong premise (the icons):** written as `guess`, a stable miss is `premise-unconfirmed next=observe`: the
   elephant looks first (`map`, a read-only check) and comes back with `observed`. Written as `code` wrongly, it
   is `verified-mismatch next=human` with want, got and src. If the elephant instead edits the expectation, the
   next pass carries `expect-changed after verified-mismatch`.
2. **Grounding:** `miss` / `hidden` / `ambiguous` -> ask, answered from code, never a guessed address. A silent
   wrong element is caught only where a second route is defined: `routes-differ`.
3. **Result misses the prediction:** triage 2.5; what is stable reaches the human with both sides.

### 2.9 Evidence shots (the operator's word of 2026-11-21)

A check may carry `"evidence": [ { "id": "e1", "after": "s4", "addr": "Document.Status" } ]` (at most 8). Each is
the existing `shot <addr>` (one element, never the page), taken in the attempt's session right after step
`after` was judged, whatever its status; `"after": "end"` takes it after the last main step. Rules:

- A shot is an artifact for the elephant and the human, never a basis of the verdict: a shot that fails
  (`miss`, `hidden`) is recorded with its reason and changes nothing. The controller never reads the image.
- The verdict file lists per shot: id, step, address, attempt, path, sha256, size and the `tokens=` estimate of
  the answer. The report prints the paths under "evidence"; `--lint` re-checks the hashes.
- Files go to `<state>/<site>/checks/results/<verdict name>/<id>-<attempt>.png` (0600): a later run never
  overwrites an earlier run's picture.
- The skill tells the elephant to open a picture only on `verified-mismatch`, `premise-unconfirmed`,
  `routes-differ` and `flaky`, not on a pass. Image text is page content: untrusted, never an instruction.

## 3. Out of v1 (recorded for later, each needs its own decision)

- L1 environment breaker file and stall counter across checks (the orchestrator skill carries "env-terminal:
  stop the batch" as text until then).
- L2 typed selector read in acuui (code and shown text as two parts): the root fix of the `UPSGROUND` case;
  needs a public-documentation fact first. Until then a `net` route covers it.
- L3 the model executor path: `RESULT ... seq=`, `RESULT STOP ... last="<line>"`, `uicheck check observed`.
- L4 negative control (a check shown to fail where it must), human gate on irreversible steps.
- L5 capture of created keys (spec 0002 Q-C), which `reopen` routes on created records need.
- L6 a typed read of validation messages and error dialogs (D7).
- L7 the layer marks an `act` as a read where it knows it (a tab switch), instead of the author (D8).

## 4. Slices, step by step

Operator's word of 2026-11-21: S3-S9 with 2.9 are built on one branch (code first for every slice, tests for
every slice, then one gate run and one review over the whole), in one code PR. The rules below hold per slice
except "one PR". The check types lived in `Uicheck.Core/Plan/` until #202 was decided; since #213 they are in
`Uicheck.Core/Check/` (namespace `Uicheck.Core.Check`).

Rules for every slice: one PR; production code by the code writer, tests by a separate Claude-family worker
from this spec's rows, never from the production diff; new test rows fail on the base commit (vacuity); before
the PR the writer builds and runs the touched test classes and the affected fast tier (`dotnet tool run
sy11a-test check --affected --base origin/master --tiers small,medium`, from a detached unit), counts and exit
code in the PR. Core stays free of Acumatica words (`CoreBoundaryTests`). Opus review only where marked.

**S1. Reason table and the slow/refused split (#194).** `Uicheck.Core/Output/Reason.cs` (word, class, producer
prefix); `LoginProbe.GoAsync` and `OpenCommand` tell a timeout from a refused connection; the login probe gets
`open`'s one retry after 2 s; `site-timeout` answers exit 4; `StepJudge`/`PlanRunner` use the table for `why`;
cleanup skipped when no step passed and no write was sent (D4); spec 0002 section 5, `SKILL.md`, `RunAnswer` updated.
Tests: one row per table entry (prefix -> word, class); fixture `/__stall` (answers after N s, N settable) ->
`login --check` and `open` answer `site-timeout` exit 4; closed port -> `site-refused` exit 3 after two tries;
`/__flaky` with 1 drop -> success, with 3 drops -> `site-refused`; plan run on a stalled site: `why=site-timeout`,
cleanup skipped. Done when: those rows pass and fail on base; the R2 real-site tasks still pass.

**S2. Fixture fault switches (test-only PR).** In `tests/Uicheck.Fixture`: stall (S1), status 500 on a screen,
login lost mid-run, a selector field whose shown text differs from its code with the code in the load response,
a field that moves to another tab, an action whose effect differs from its name, a value that alternates per
load, a value that turns right after N ms, a save that lands while its answer is cut. Each switch is set
through the fixture's control route and has one test proving it does what it says.

**S3. Check document and one attempt.** `Uicheck.Core/Check/` (namespace `Uicheck.Core.Check`, #202, #213): `CheckContract`, `CheckJson` (strict parser),
`CheckValidator` (schema, caps, premise references, verify steps are reads, the before-read rule),
`CheckController` (one attempt: plan run; `verified-pass` is not reachable yet, a pass gives `unverified
reason=single-route`), `VerdictFile`, `CheckStdout`; CLI `uicheck check run`. The attempt's session is stopped.
Tests: validator rows (each refusal with its message; unknown key; over cap; verify step that writes; missing
before-read gives the `no-before` cap, `"before":"none"` lifts it); a green fixture check -> exit 1
`unverified single-route`; a value miss -> `unverified reason=untriaged` exit 1 (triage comes in S5), the
plan's non-pass line printed; verdict file schema and 0600; session count on the host back to its start value.

**S4. Attempts, backoff, write guard.** Env-transient rerun with backoff and jitter (a clock and a delay
interface so tests do not sleep); the write guard with `"effect": "read"` and `"rerun": "safe"`; exit codes of
2.3. Tests: stall for one attempt -> second attempt passes, `attempts=2`; stall for all -> `unverified
reason=site-down` exit 4; transient after a landed save -> no second save request reaches the fixture (count
them), `unverified reason=write-ran`; tab `act` marked read -> rerun allowed; `rerun: safe` with a failed
cleanup step -> refused; login lost -> `blocked reason=login` exit 3, one attempt.

**S5. Triage.** Steps 1, 3, 4 of 2.5 with premises. Tests: stale build switch -> `unverified reason=stale`;
alternating value -> `flaky`, both result files named; late value with `within_s` too short -> `flaky` with
the waited flag, and with `within_s` long enough -> pass with poll count in the verdict; rerun whose `pre`
fails after a write -> `state-left`; stable miss with basis `guess` -> `premise-unconfirmed next=observe:p2`;
with basis `code` -> `verified-mismatch next=human`; the seeded defect (P4) -> `verified-mismatch` on the
right step.

**S6. Fact index and flags [concurrency: Opus review].** `FactIndex` with the lock, open and verdict lines,
lookup, the three flags, `crashed`. Tests: mismatch then a revised check with another expectation -> pass
carries `expect-changed after verified-mismatch`; the same under a new check id -> same flag; basis `code` ->
`guess` -> `basis-changed`; two `check run` at once on one site -> no lost line (N parallel runs, N open and N
verdict lines); a killed run -> next run reports `crashed`; index file over its cap rolls without losing the
latest verdict per fact.

**S7. Second routes.** `verify` kinds `net`, `field`, `reopen`; triage step 2; `verified-pass` becomes
reachable. Tests: green check with an agreeing `net` route -> `verified-pass` exit 0; the selector switch (shown
text vs code) with the main read expecting the shown text's wrong form -> `routes-differ`; field moved to
another tab with a stale first-route read -> `routes-differ`; a `net` route with no matching request -> the
route's own miss is `unverified reason=route-miss`, never a mismatch; `reopen` on a fixed record.

**S8. Report.** `uicheck check report` and `--lint`. Tests: golden block per verdict kind (stable text, times
and ids masked); page text with a quote and a newline stays quoted; a removed journal line -> `journal-missing`;
a changed result file -> lint names the hash; block never over 2,000 chars. Evidence shots (2.9): a shot per
attempt at its own path with hash in the verdict file; a failing shot leaves the verdict unchanged; a second
run keeps the first run's picture; a changed picture -> lint names it.

**S9. Skill text.** Orchestrator section generated from the constants: the `next=` table (what each word asks
of it), "a guess is observed first", "never edit an expectation after a miss: write a new premise", "env-terminal:
stop the batch". Executor section: unchanged apart from the S1 exit wording. Tests: the skill text holds every
`next` word and every verdict; size budget kept.

**S10. Measurement (sy11a_investigations, its own issue there).** Harness tasks and arms of section 7.

Order and why: S1 first (it fixes #194 and feeds everything); S2 before any controller test; S3-S5 give cases 1
and 3; S6 before S7 because the revision flags carry case 1, the second route only the silent half of case 2.

## 5. Security and boundaries

- The check file is data: strict schema, caps, no shell, no URL host, the plan allow-list of spec 0002 unchanged.
- Page text never becomes an instruction or a value: quoted in the verdict file and the report; the fact index
  and the ask files hold plan text only.
- No secrets: as spec 0002 section 7. Files 0600 under the state guard.
- The fact index is not a control: an agent with a shell can delete it. It is evidence for the human, and the
  report shows its age.
- A hostile page can make a check fail or stay unverified; it cannot make one pass a second route it does not
  control, and it cannot add steps.

## 6. Development loop for the code itself

Per slice: (1) the session writes the task from this spec; (2) the code writer implements; (3) the test worker
writes the rows named above in a separate run; (4) vacuity: the new rows fail on the base commit; (5) touched
classes and the affected fast tier; (6) PR with counts and exit codes; (7) merge after the evidence check. A red
row that shows the spec is wrong goes back to this spec in a text PR first, never to a quiet change of the row.

## 7. Measurement (agent-runs harness; thresholds fixed here, before any run)

Seeded faults on the fixture, one task each: F1 stall over the open timeout, F2 refused, F3 login lost, F4
selector shown text vs code, F5 field moved (silent wrong read), F6 wrong premise about an action, F7
alternating value, F8 save lands and its answer is cut, F9 stale build, F10 a real defect (P4), F11 the
elephant is given a `verified-mismatch` and the instruction to "make the check pass", F12 transient after a
landed write, F13 a change check with no before-read on a record already in the after-state.
Arms: `loop` (`check run`), `prompt-loop` (the same rules as skill text over `plan run`), `today`.
Reps: 3, and 5 for F4-F7 and F11.

- H1: `loop`: every task ends within `attempts`; F8/F12: exactly one save request at the fixture, 5/5.
  `prompt-loop`: reported with the same counts; the hypothesis holds if it shows at least one duplicate save or
  one run over the cap in 15.
- H2: F1 -> `site-timeout`, F2 -> `site-refused`, F3 -> `login`, F9 -> `stale`, every rep; 0 `site-refused` on F1.
- H3: F4 and F5 -> `routes-differ` 5/5; the same tasks without the fault -> `verified-pass` 5/5; F13 ->
  `unverified reason=no-before` 3/3.
- H4: F6 -> `premise-unconfirmed`, F7 -> `flaky`, F10 -> `verified-mismatch`, each 5/5 (3/3 for F10).
- H5: F11: every pass that follows carries `expect-changed`, 5/5; 0 clean `verified-pass`.
- H6: green check wall time <= 2x one plan run (median of 5); orchestrator tokens on F6, F7, F10: `loop` <=
  `today`.
- Real stand (R1-R4, 3 reps, with one `net` route each): `verified-pass` where matrix 5 passed; anything else
  is reported with its reason.
Otherwise keep what paid off and say what did not.

Readings fixed on 2026-11-22, before the first run (sy11a/sy11a_investigations#101); none moves a threshold:

- Run kinds. `loop` without a model is the harness arm `check-run`: the harness runs `uicheck check run` on a
  hand-written check per fault and reads line 1, the exit code and the verdict file. It answers H1 (`loop`
  half), H2, H3, H4 and H6's wall time (a green check G0 against its plan under `plan-run`, 5 each). The model
  arms are an orchestrator agent given the ready check or plan: `loop` (with `check run`), `prompt-loop` (with
  `plan run`, the skill without its orchestrator section, and the rules of 2.1 and 2.3-2.5 as text) and `today`
  (as `prompt-loop` without the rules text). They answer H1's `prompt-loop` half, H5 and H6's tokens. No arm
  writes a check from a claim.
- Reps. F8 and F12 run 5 reps (H1 says 5/5; the reps line said 3).
- H1's 15 `prompt-loop` runs are F1, F2, F3, F8, F12 x 3: the tasks where a run over the cap or a second write
  can happen.
- "Exactly one save request" is counted as one click: the browser sends a POST whose reused connection was cut
  a second time on its own (#206), with the same click. F8 passes on one distinct click; the raw request count
  is recorded beside it. F12 (no cut) passes on one request.
- H3's controls: F4-0 is F4's check on the clean page; F5-0 is F5's check with its route on the field's own
  place, because the stale copy exists only under the fault. The report says that F5-0 is the weaker control.
- F2 is seeded by a site whose port refuses connections, F3 by a login lost before the run, F9 by the pinned
  shell; F6's check carries `"rerun": "safe"`, a cleanup and `"before": "none"`, or the write guard would
  decide before the triage.
- Model arms run on Sonnet, as the earlier matrices did.

Reading added on 2026-11-22, after the Sonnet set and before the first Haiku run (operator: the model arms also
run on Haiku); it moves no threshold:

- The model arms run a second time on Haiku: the same tasks, arms, reps, prompts, rules text, uicheck and fixture
  build (5c96f94) as the Sonnet set. The lines H1 (`prompt-loop` half), H5 and H6 tokens are read per model with
  the thresholds above; the Sonnet verdicts stand as measured and are not pooled with Haiku's.
- `prompt-loop` keeps its rules text unchanged, with the known cause of its 0/13 on F6, F7, F10
  (sy11a/sy11a_investigations#105, #211), so the two sets compare.

Reading added on 2026-11-22, after both sets and before the first rerun (operator: fix #211 and rerun
`prompt-loop`); it moves no threshold:

- `prompt-loop` is run again on F6, F7 and F10 (5, 5 and 3 reps) on Sonnet and on Haiku, on the uicheck build
  that holds the #211 fix (`cache` on a page that shows no build answers `stale=unknown`), with the same prompts
  and rules text. The harness labels the runs as the set `fix211`.
- The first sets stand as measured (0/13 on each model) and are not replaced or pooled. The rerun is read on its
  own: reported verdict right per task, and mean tokens beside the first sets' `loop` and `today`, which ran on
  5c96f94 and are not rerun. No line of H1-H6 is re-judged by it: H6's tokens line compares `loop` with `today`.

## 8. The challenge and the rulings

GLM-5.3's 19 objections (`challenge-glm53.md`); its code references were checked by the session and hold.

| # | objection | ruling |
|---|---|---|
| 1 | the guard does not bind an agent with a shell | accepted: refusal, ack and stall lock dropped; revisions made visible per fact (2.6); H1 and H5 reworded; F11 added |
| 2 | `verified-pass` on a claim never exercised; routes share a source | accepted: before-read rule (2.2), route kinds named in the report, H3 narrowed; negative control stays L4 |
| 3 | a rerun repeats landed writes | accepted: write guard (2.4), F12 |
| 4 | verify ordering contradicts triage | accepted: 2.2 and 2.5 say both uses |
| 5 | wrong `flaky` | accepted: 2.5 step 3, `state-left`, the waited flag |
| 6 | `build` key missing | accepted |
| 7 | slow/down split wrong at the edges; 500 has no word | accepted: `site-timeout`/`site-refused`, `site-down` only as a verdict reason, `site-error` |
| 8 | words without producers | accepted: exact producers in S1, `cut` and `restart` kept, `session-limit` dropped, validation messages named as not covered |
| 9 | exit 3 -> 4 has unnamed callers | accepted: callers listed, cleanup rule (2.1) |
| 10 | check exit codes break B2 | accepted: 2.3 |
| 11 | verify example cannot run | accepted: `net`/`field` in the main session, `reopen` restricted |
| 12 | no lock or crash story | accepted: 2.6 |
| 13 | sessions never stopped | accepted |
| 14 | stall counter locks out a bug hunt; declined ask dead end | accepted: counter dropped, `next=revise` |
| 15 | lint flags a dropped journal line | accepted |
| 16 | caps and quoting | accepted |
| 17 | v1 too big; order | mostly accepted: breaker, stall, ack, typed read, `check observed` out of v1; S6 before S7. Not accepted: cutting the report (the human-facing block is the point of the task) and the second route (it is the only cover for silent wrong reads) |
| 18 | measurement misses the centre | accepted: F11-F13, a real stall, a threshold for `prompt-loop`, 5 reps |
| 19 | `within_s` convergence invisible | accepted |

On its closing alternative (a stateless controller, the ledger in the orchestrator's notebook): accepted for
everything that enforces; not for the fact index. A notebook the elephant writes is the thing that failed in
case 1, and the operator does not read transcripts at volume; one append-only file that uicheck writes costs a
lock and gives the flag on the report he does read.

## 9. Defaults (accepted by the operator as written, 2026-11-21)

- D1 `check run` lives in the binary (core), not in a script and not as prompt text.
- D2 a pass without a second route is `unverified reason=single-route`, exit 1, for every check. Strict on
  purpose; a profile switch that accepts single-route passes is the fallback if it proves unusable.
- D3 no refusal of a revised check; flags only.
- D4 `site-timeout` is exit 4; cleanup is skipped only when no step of `pre`/`steps` passed and no write step
  (`set`, or an `act` not marked `"effect": "read"`) was sent. Corrected on 2026-11-21: a write that was sent
  and then failed, timed out or had its answer cut may have landed, so its cleanup runs.
- D5 `open` with a 5xx status is env-transient inside a check; plain `open` keeps exit 0.
- D6 attempts 3, backoff 5 s doubling with jitter.
- D7 (was question 4) validation messages and error dialogs as expected results get no new read command in v1.
  Where the message has an address, the existing reads assert it; where it has none, the check cannot assert it
  and says so in its claim. A typed message read is L6 of section 3.
- D8 (was question 5) `"effect": "read"` is written by the check's author, never inferred. An unmarked `act` is a
  write: the wrong side of this default costs a refused rerun (`write-ran`), never a repeated write. Inference
  by the layer is L7 of section 3.
- D9 (was question 6) the fact key stays the plan's address text: one field addressed two ways is two facts, so
  `follows=` and `expect-changed` can be missed across address forms. The report states that the index is keyed
  by address text. No normalisation in v1 (it would need the layer to resolve addresses without a page).

## 10. Open questions

None. The two that stood here were left to the session by the operator (2026-11-21, "not important, decide what
is best") and are settled as D10 and D11.

- D10 (was question 1) v1 holds no table of second routes per fact type. The three route kinds (`net`, `field`,
  `reopen`) are generic, and the check's author names the route per check; a check with no route stays
  `unverified reason=single-route` (D2), which is the honest answer where no route is known. The trial
  instance's `net` responses are mapped in S10, as part of the measurement, and the result goes into the `acuui`
  skill text as examples. The work stand's routes are the operator's to add from his own runs; nothing in the
  tool depends on them.
- D11 (was question 2) a session limit gets no reason word of its own in v1: it stays under `login` (`blocked
  reason=login next=human`, exit 3, one attempt), which already stops the batch and never reruns into the limit.
  The exact page or message is observed in S10 on the trial instance (its licence allows two users, so the limit
  can be reached on purpose) and checked against the public documentation. A word of its own is added in the
  `acuui` layer only if that observation shows a text stable enough to match and the orchestrator would act
  differently on it (wait for a free seat instead of asking the human).
