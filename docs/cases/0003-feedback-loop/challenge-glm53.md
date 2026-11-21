# Challenge of `proposal.md` (draft 1, #195)

Reviewer: fl-challenge worker, 2026-11-21. Read: proposal.md, R2 sections 1/3/4/5, spec 0002 sections
1/3/5/5.1/9, and the code named in the task. Objections numbered; severity, section, what is wrong, smallest fix.

## Objections

**1. BLOCKER — 3.5, 3.8, H1 — the "false-loop breaker" does not bind the agent it governs.**
The ledger, breaker and stall counter are keyed by check id and live in files under `<state>/<site>`; the
elephant runs shell commands as the same OS user. Escape routes: copy the check to a new id (fresh ledger,
and a pass even decrements the stall counter); edit `basis` from `code` to `guess` after a miss (the guard
watches only `expect` and step drops, so a relabelled premise turns `verified-mismatch` into
`premise-unconfirmed` with no ack); `rm` the ledger; add a second site profile (fresh breaker, fresh stall).
So H1 ("no failure class ends in an unbounded loop or in an edited expectation") is false for a confused or
lazy elephant, which is exactly the failure mode it exists for. Smallest fix: scope the expect-edit and
signature refusals per site, not per id, and reword H1 to "no *accidental* loop"; add the adversarial arm to
section 8 (below).

**2. BLOCKER — 3.3, 3.4(5), 3.2 — `verified-pass` on a claim that was never exercised.**
Nothing requires the claim's from-state to be asserted. Scenario: claim "Remove Hold moves On Hold to Open";
the plan opens SO003414 which is *already* Open, `act ReleaseFromHold` is a no-op, `get Status=Open` passes,
the second route (`net` path of the load response) reads the same server state and agrees: `verified-pass`,
fact untested. R2 4c.5 (negative control) and 4f.3 (pre-conditions) were both dropped from the proposal's
verify. Both routes are also wrong the same way whenever they share one source: the DOM and the load
response come from the same server read, and a wrapper id collision (two fields, one id) makes "another
field that must agree" agree trivially. Smallest fix: `verified-pass` requires a `pre` step asserting the
claim's from-state (else `unverified reason=no-pre`), and the report must name the two routes' common
source so a same-source verify is visible.

**3. BLOCKER — 3.3 (env-transient row), risk 6 — whole-check rerun repeats non-idempotent writes that landed.**
The controller reruns *the whole check* on env-transient wherever the transient hit. Scenario: s4 `act Save`
lands, s6 `net` times out (exit 4) → backoff → attempt 2 re-opens, re-`set`, re-`Save`: a duplicate document
on the owner's real stand. `pre` cannot guard it (no capture of the created key, spec Q-C; `{nonce}` is per
run), and R2's class-6 rule ("a write is read back, never blindly repeated") is applied only *inside* an
attempt (`write-unknown`), not across attempts. Not in section 8 either (F8 is within-attempt). Smallest
fix: before an env-transient rerun, if any write step ran and its post-read did not pass, refuse the rerun
(`blocked reason=write-unknown next=human`); or rerun only from a verified checkpoint.

**4. BLOCKER — 3.2 vs 3.4(2) — the second route for the missed step contradicts its own definition.**
3.2: verify steps "run only after the main phase passes". 3.4 step 2: run the second route for the *missed*
step. If 3.2 holds, triage step 2 is dead code and `unverified reason=routes-differ` can never fire on a
miss (which is H3's F5-silent case); if 3.4 holds, 3.2's ordering text is wrong. Smallest fix: one sentence
in 3.2 — verify steps also run for the single missed step during triage.

**5. MAJOR — 3.4(4) — wrong `flaky` on healthy, deterministic behaviour.**
(a) A value that lands just past the `within_s` boundary (async workflow, t ≈ limit) alternates fail/pass
across the two runs → `flaky`; R2 2.8 ([46]) says flaky results get discounted, so a real race the owner
wants is filed as noise. `within_s` expiry is a `fail value` (StepJudge `Value`), never an env word, so
slowness enters triage as a prediction miss by construction (PlanRunner.cs:233-236 retries only while
within_s lasts). (b) Attempt 1's write landed but its read failed; the rerun's `pre` now fails → "a
different step status" → `flaky`, when the truth is "attempt 1 worked". Smallest fix: `flaky` requires the
*same* step to differ with no write step before it and no `within_s` expiry involved; a pre-fail after a
write is `blocked reason=state-left`.

**6. MAJOR — 3.4(1) vs 3.2 — triage reads a field the schema does not have.**
"the result's build differs from the check's `build` when given" — the check document of 3.2 has no `build`
key (only `id, claim, premises, plan, verify, limits`). Smallest fix: add `"build"` to the document or drop
the clause (the result already carries `build`, spec section 3).

**7. MAJOR — 3.1 — the slow/down split is wrong at the edges, and one class has no word.**
Refused ≠ terminal: a starting stand that drops its first two connections (fixture `FlakyDrops`, the #162
case) exhausts open's single retry (OpenCommand.cs:161-190) and becomes `site-down` via
SiteAddress.cs:45 → env-terminal → breaker open → human woken, for a site up in 30 s. R2 4b had "one probe
after the wait, then still down: stop"; the proposal drops the probe-first rule for `site-down`. A dropped
connection (fixture `/__drop`) is also a navigation failure → exit 3, same wrong class. And a site that
*answers* 500 on every route is exit 0 today ("opened ... status=500", OpenCommand.cs:135-137): the
vocabulary has no word for "up but broken". Smallest fix: `site-down` only after a failed half-open probe;
state that drop/reset-class navigation failures classify as slow until probed.

**8. MAJOR — 3.1 — words without producers, producers without words.**
`session-limit`: R2 5(f) says the tool has no such message; a too-many-users page makes the probe element
absent, so LoginProbe.cs:50-53 answers `login expired` — env-terminal, breaker, human — for a condition
whose fix is "wait", and the word `session-limit` is dead vocabulary. Same conflation: a probe selector
that drifted after a UI update (a *grounding* problem in the profile) also reports `login`. An application
error dialog and "a validation message is the *expected* result" fit no word: dialogs surface as
`errors`-counts or a later `value` miss; no command reads a validation toast, so a negative check
("this input must be refused with message X") is inexpressible. The table also drops today's `cut`
(StepJudge.cs:120,136) and names `restarted` where the code writes `restart` (PlanRunner.cs:277) and spec
section 3's `why` list has neither. Smallest fix: name the exact strings per producer, add `cut`, merge
session-limit into `login` with a note, and add a `validation`/`app-error` word or say negative checks are
out of scope.

**9. MAJOR — 3.1 / S1 — the `site-slow` 3→4 move has callers the proposal does not name.**
Spec section 5: exit 3 stops at once and *skips cleanup* (spec.md:58,182); under exit 4 the run stops as an
error and cleanup is attempted — so a slow site now spends up to 60 more seconds running cleanup against a
slow site, on every affected plan, and R2 5 already flagged this decision as open. Parked tests and
`uicheck run` map exit 3 to a setup/skip outcome and exit 4 to retry (RunAnswer.cs:265 area); SKILL.md:54-57
teaches "exit 3 stop / exit 4 retry once"; the harness outcome table (invalid-setup vs invalid-isolation,
R2 5) needs the same edit. S1 names none of these. Smallest fix: S1 lists every caller and decides
cleanup-on-slow explicitly.

**10. MAJOR — 3.3 — check exit codes break B2's meanings.**
`unverified` and non-env `blocked` map to exit 4, gate-blocked too; B2/ExitCode.cs:29-32 say 4 = timeout or
busy. A stall-guard refusal or `single-route` is not a timeout; every existing script keyed on 4 (skill:
"retry once") will retry them. Smallest fix: exit 1 for every non-`verified-pass` verdict except env-blocked
(3), and say so in the table.

**11. MAJOR — 3.2 — the flagship verify example cannot run as written.**
`v1` is a `net` step with a `glob`, but the verify phase runs in a fresh session with no `open` and no
`mark`; `net` counts requests since the session's last mark (SKILL.md:22-24), so it answers 0 matches and
fails. The "re-open in a fresh session" route is also inexpressible for created records: the key is
assigned on save, v1 has no capture (spec Q-C), and `{nonce}` differs per run/session. Smallest fix: verify
steps are prefixed by the plan's own `open` (and pre) in the same verify run, and the route library
restricts re-open routes to facts addressable from fixed `data`.

**12. MAJOR — 3.5/3.6 — no locking or crash story for the new state files.**
The ask queue needed `asks.lock` and a slice-3 review for exactly this (AskStore.cs:14-18, spec 5.1); the
ledger (append), breaker (read-modify-write) and stall counter get no lock at all, so two `check run` on one
site interleave and lose writes. A crash mid-attempt leaves an attempt line with no verdict while every rule
in 3.5 keys off "the last verdict of this id". Where the per-site stall counter lives (which file, which
scan) is unspecified — and if it is computed by scanning ledgers, deleting one ledger changes it (see 1).
Smallest fix: one per-site lock for check state; write the attempt-open line before the run and a verdict
line after; name the counter's file.

**13. MAJOR — 3.3 — fresh session per attempt, never stopped: the host fills up and every later check blocks.**
Sessions live until `stop`, at most 32 per host (SKILL.md:10). Nothing in 3.3 stops `check-<id>-<n>`
sessions; one check with 3 attempts + verify + triage rerun leaves ~5 live sessions, so ~6 checks exhaust
the host and every subsequent `check run` on a healthy site is blocked. Smallest fix: stop each attempt's
session at its end (verify session included).

**14. MAJOR — 3.5 — the stall counter locks the owner out of a bug hunt; a declined ask is a dead end.**
+1 for any check that ends without `verified-*`: three *wanted* mismatches (the bug-hunt case the proposal
itself names in section 6) freeze the whole site until a human ack — and the human is the solo operator,
stopped from finding his fourth bug. Separately: a grounding miss whose ask was answered `--none` (declined,
cached, spec 5.1) reruns forever as `BLOCKED next=answer:<q>` — the answer already exists; `next` points at
an empty action. Smallest fix: the stall counter counts stalls only (env-unverified, unanswered asks,
breaker), never stable mismatches; a declined ask yields `next=revise`.

**15. MINOR — 3.8/3.9 — lint flags healthy runs when the journal dropped a line.**
Journal writes are best-effort ("a line that cannot be written never fails the command",
HostJournal.cs:10-11); `check observed` and `report --lint` treat a missing journal line as a 5b finding.
Smallest fix: lint says `journal-missing`, a distinct, non-finding outcome.

**16. MINOR — 3.9, 3.2 — the report and the check file need the same quoting/caps discipline as the result.**
"tool lines verbatim" must keep `p"..."` quoting in the human report, or page text reads as report prose
(the human channel is the one injection target left). The check schema caps nothing: `claim`, `premise.text`
and `src` are unbounded strings (the plan caps `src` at 160, spec section 2) echoed into verdicts and the
report. Smallest fix: same caps and quoting rules as `uicheck-result/1` (spec section 7).

**17. MINOR — sections 4, 7 — v1 is twice the size the three cases need; slice order is wrong.**
Case 1 needs premises + `premise-unconfirmed` + the revision guard; case 2 needs the reason words and asks
(which exist); case 3 needs the triage order minus the second route. Not needed for any of the three: S3
(the typed read — 3.7 itself says `net` covers F4 when the DOM fact is not public), S8 entire
(`check report` is a pretty-printer over files that exist; `check observed` serves only the Haiku path),
the breaker file in S5, and second-route-by-default (opt-in per check). Smallest design: S1, S4, S5
(attempts only), S6 without the second route, S7, one skill line. Order: move S7 (guard) before S6 — the
guard is what cases 1 and 3 hang on; the second route covers only the silent variant of case 2.

**18. MAJOR — section 8 — the measurement does not measure the design's centre.**
No seeded fault and no arm exercises the loop itself: the guard's escapes (objection 1), the cross-attempt
duplicate write (3), the vacuous pass (2) are all unseeded, while F1-F10 test single-attempt verdicts the
plan runner mostly already gives. H1's `prompt-loop` arm has no threshold ("is reported"), so it can prove
nothing; H6's "0 model tokens in the controller" is vacuously true of deterministic code. F1 cannot fire as
described: the fixture's slow route is 2 s (FixtureServer.cs:117), under every timeout (open 30 s, ready
20 s), so "0 `site-down` on F1" tests nothing until S2 adds a real >30 s stall. 3 reps cannot separate 3/3
from luck on F4/F5. Smallest fix: add F11 (relabel/new id), F12 (transient after a landed write), F13
(vacuous pass, no pre); give `prompt-loop` a number; raise reps on H3/H4 rows.

**19. MINOR — 3.3 — `within_s` convergence is invisible in the verdict.**
A pass achieved on the last `within_s` poll is a clean `verified-pass`; nothing in the verdict or report
says the check is timing-marginal, so a performance regression later flips it to `flaky` with no history.
Smallest fix: the verdict file records each verified step's poll count / final ms against its `within_s`.

## The five to fix first

1. Objection 2 (vacuous `verified-pass`) — it is the one verdict the owner cannot afford to be wrong.
2. Objection 3 (rerun repeats landed writes) — it damages the owner's data on the real stand.
3. Objection 5 (wrong `flaky`) — it buries exactly the races a bug hunt is for.
4. Objection 1 (guard scoping and H1's honesty) — the design's name promise is its weakest claim.
5. Objection 11 (verify phase unrunnable) — the second route is the load-bearing wall of H3 and today it
   cannot execute as specified.

## The alternative I would build

Not A: R2's own sources ([39],[40]) say prompt-only self-correction does not hold, and the operator's case 1
is a prompt failure. Between the proposal's controller-in-the-binary and B (outside script): the binary's
real advantage is only what it can *enforce per invocation* — the verdict vocabulary, the attempt cap, the
triage order, the no-rerun-after-a-write rule — all of which are stateless or nearly so. The ledger, breaker,
stall counter and ack are the parts that fail (objections 1, 12, 14): they are per-user files the elephant
can edit, guarding an agent that owns the shell. So I would build the thin stateless controller inside
`uicheck check run` (verdict + triage + caps + write-guard, objections 17's slice), and move the ledger and
revision guard into the orchestrator's notebook — spec 0002 section 1 already names it: "a notebook the
elephant writes and uicheck reads as data" — where a diff (the orchestrator session's own transcript) makes
editing an expectation after a miss *visible to the human in the channel he already reads*, which 0600 file
modes never achieve. B's script gets nothing the binary slice does not, and the work stand would have to
install it. Keep the skill line as the tie: the binary enforces what it computes; the notebook holds what
must survive across runs; the human sees both.
