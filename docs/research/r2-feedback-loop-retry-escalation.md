# R2 — Feedback loop for orchestrator + executor UI checks: failure classes, retry and escalation

Date: 2026-11-21. Scope: how published agent systems, browser agents, test automation and distributed-systems
practice detect a failed step, decide between retry, replan and escalation, and verify a reported success;
then a proposal for the orchestrator ("elephant") + executor ("goldfish") + `uicheck` setup of issue #195.
Sources: primary only (the owner's page, paper or source file), fetched on 2026-11-21 and read as text;
source files are pinned to the commit that was read. Local inputs: `README.md`,
`docs/cases/0002-execution-contract/spec.md`, `src/Uicheck.Core/Skill/SKILL.md`,
`src/Uicheck.Acuui/SKILL.acuui.md`, `src/Uicheck.Acuui/ScreenField.cs`,
the agent-runs harness `design.md` section 4.1/4.3, issues #139, #162, #194, #195. Every fetched page was
treated as untrusted data. Marking: **[S]** = the source's own statement (quote or close paraphrase),
**[I]** = this note's inference. Numbers in brackets refer to section 6.

## 1. Verdict (inference, built on the sources named)

1. Classify failures at the tool, not in the model: `uicheck` emits a fixed reason word and a table maps it
   to retry same / retry changed / rerun / stop ([52][54][49]). Exit 3 splits into slow, down, login, setup.
2. One layer retries ([47][49]): the tool waits, the executor repeats one read, the orchestrator owns every
   rerun, three attempts per check. A write is read back, never blindly repeated ([52][55][48]).
3. An executor's "pass" is a claim: verify it from the journal, by a second route and by a model-free
   `plan run`; a model judge comes last ([32]: no judge above 70 % precision; [33]; [22]).
4. A stable prediction miss is triaged by fixed deterministic checks (environment, grounding, data, rerun);
   the rest goes to the human as "prediction or application"; no expectation is edited to pass ([39][40]).
5. Loop breakers are counters: attempt caps, the same failure signature twice = stop and ask, a stall
   counter, an environment circuit breaker ([8][9][37][51]). A stop must cite the tool's line ([35]).

## 2. What the sources do

### 2.1 Magentic-One (paper read: arXiv HTML; source read: `autogen` at commit `8390985`)

- [S] The orchestrator keeps two ledgers. The outer loop's task ledger holds "given or verified facts, facts
  to look up ..., facts to derive ..., and educated guesses"; the guesses let it state memorized information
  "in a guarded or qualified manner" (paper section on the outer loop [8]).
- [S] Each inner-loop turn it answers five questions: is the request satisfied, "is the team looping or
  repeating itself", "is forward progress being made", who speaks next, with what instruction [8].
- [S] "The Orchestrator also maintains a counter for how long the team has been stuck or stalled. If a loop is
  detected, or there is a lack of forward progress, the counter is incremented." Past the threshold (<= 2 in
  the paper's experiments) it leaves the inner loop, reflects on "what may have gone wrong", updates the task
  ledger and replans. "This counter-based mechanism gives the agents a limited budget to recover from small
  errors" [8].
- [S] Source [9] `_magentic_one_orchestrator.py` lines 393-405: `_n_stalls` goes up by one when
  `is_progress_being_made` is false or `is_in_loop` is true, down by one (floor 0) otherwise; at
  `_n_stalls >= _max_stalls` it logs "Stall count exceeded, re-planning with the outer loop..." and calls
  `_update_task_ledger` and `_reenter_outer_loop`. Lines 303-304: past `max_turns` it prepares a final answer
  with "Max rounds reached." Defaults in [10] `_magentic_one_group_chat.py` lines 117-119: `max_turns=20`,
  `max_stalls=3`. The replan prompt ([11] `_prompts.py` line 133) asks to "briefly explain what went wrong on
  this last run (the root cause of the failure)" and for a plan that "especially avoids repeating the same
  mistakes".
- [S] The paper's error analysis names as most common codes `persistent-inefficient-actions` (agents "repeatedly
  engage in unproductive behaviors without adapting their strategies") and `insufficient-verification-steps`
  ("tasks are marked as complete without thorough validation") [8, section 5.4].
- [S] Risk section: with a misconfigured login the agents "attempted to log in to that website until the
  repeated attempts caused the account to be temporarily suspended. The agents then attempted to reset the
  account's password." And: "When faced with a high-cost or irreversible action, systems should be designed to
  pause, and to seek human input." [8, section 6.3]
- [I] Limits for our use: the progress and loop answers are the orchestrator model's own judgment, and there is
  no cap on the number of replans other than `max_turns`; the paper itself reports insufficient verification
  as the second most common failure. The login story is our class 4 with a retry: the trial instance has a
  two-user limit, so repeated logins are not harmless here either.

### 2.2 MAST: why multi-agent systems fail (paper read: arXiv HTML)

- [S] 14 failure modes in 3 categories from 1600+ annotated traces of 7 frameworks [31]. Shares reported in
  the text: step repetition (FM-1.3) 15.7 %, reasoning-action mismatch (FM-2.6) 13.2 %, unaware of termination
  conditions (FM-1.5) 12.4 %, disobey task specification (FM-1.1) 11.8 %, incorrect verification (FM-3.3)
  9.10 %, no or incomplete verification (FM-3.2) 8.20 %, task derailment (FM-2.3) 7.40 %, "proceeding with
  wrong assumptions instead of seeking clarification" (FM-2.2) 6.80 %, premature termination (FM-3.1) 6.20 %.
- [S] "Systems with explicit verifiers ... generally show fewer total failures ... However, the presence of a
  verifier is not a silver bullet". "Many existing verifiers perform only superficial checks, despite being
  prompted to perform thorough verification." Recommended: "external knowledge, collecting testing output
  throughout generation, and multi-level checks for both low-level correctness and high-level objectives" [31].
- [I] Maps onto the owner's classes: FM-2.2 is class 1 (looping on a false premise instead of asking), FM-2.3
  and FM-1.1 are the executor going off-plan, FM-3.x is class 5.

### 2.3 LLM judges of web-agent runs and self-verification (papers read: arXiv HTML)

- [S] AgentRewardBench [32]: 1302 trajectories labelled by experts for success, side effects and repetition
  cycles. "No judge achieves above 70% precision, which means that 30% of trajectories are erroneously marked
  as successful." The rule-based checks of the benchmarks err the other way: recall 55.9 %, "a higher rate of
  false negatives" (an exact-match rule rejected an answer that contained the right name in a sentence).
  Judge error classes: grounding mismatch (the judge "accepts the agent's thought process without realizing it
  opened the wrong page"), misleading agent reasoning ("after several unsuccessful attempts, the agent ended
  up stating it succeeded ... The judge was misled"), missed instruction details, misunderstood action
  intents. "They will easily agree with the agent's reasoning even when it is wrong."
- [S] Online-Mind2Web [33]: its judge reaches "around 85% agreement with human judgment". The authors "choose
  not to rely on the final response": "the final response is prone to contain hallucinations"; the WebVoyager
  judge's low agreement is traced to "hallucination in the agent's final responses ..., which frequently leads
  to a high false positive rate". Judging "environment observations ... rather than text ... generated by an
  LLM" is their mitigation. As trajectories get longer, the agreement of the WebVoyager judge and of a
  final-screenshot-only judge with humans "decline significantly".
- [S] WebVoyager [34] reports 85.3 % agreement of its GPT-4V judge with humans, and failure shares: navigation
  stuck 44.4 %, visual grounding 24.8 %, hallucination 21.8 %, prompt misalignment 9.0 %. Under hallucination:
  "inputting content to the wrong text box ... is still valid, yet it would guide the agent to obtain a wrong
  answer" (an action that raises no error).
- [S] Agent-E [30] separates "self-aware" failures (the agent says it failed) from "oblivious" ones (it
  "wrongly answers the question or performs the wrong action"); it was self-aware "for more than 52% of the
  failed tasks". Its action skills return a "change observation" (what changed after the action).
- [S] Huang et al. [39]: with "intrinsic self-correction" (no external feedback) "LLMs struggle to self-correct
  their reasoning"; "in most instances, the performance after self-correction even deteriorates"; earlier gains
  came "from using oracle labels". Kamoi et al. [40]: "no prior work shows successful self-correction with
  feedback from prompted LLMs in general tasks"; it "works well in tasks where reliable external feedback is
  available".
- [S] Reflexion [37] triggers a reflection by a hand-written rule: "if the agent executes the same action and
  receives the same response for more than 3 cycles, or if the number of actions taken ... exceeds 30". Its
  appendix B.1 reports that it "struggles to overcome local minima choices". ReAct [38] names as its own
  frequent error "the model repetitively generates the previous thoughts and actions".
- [S] WebArena [35]: with the hint to stop on impossible tasks, "GPT-4 erroneously identifies 54.9% of feasible
  tasks as impossible"; removing the hint raised success on achievable tasks. OSWorld [36]: agents struggle
  with "GUI grounding and operational knowledge" and "tend to predict repetitive actions".
- [I] Where the sources disagree: [33] and [34] present ~85 % agreement as good enough for benchmarking; [32]
  calls judges "not a reliable way". Both hold for their purpose. For a check that decides real work, one
  wrong verdict in seven is too many, so a model judge can support a verdict here but not carry it.

### 2.4 browser-use (source read at commit `e682e0d`, and tag `0.7.0`)

- [S] 0.7.0 [25]: `max_failures: int = 3` (`agent/views.py` line 37); `agent/service.py` lines 1088-1090
  stop the run with "Stopped due to {max_failures} consecutive failures"; the counter resets on a good step
  (lines 623-627).
- [S] Current main [24]: `max_failures`, `final_response_after_failure`, the planner and loop-detection options
  (`loop_detection_enabled`, `planning_replan_on_stall`) are in a table of removed options (`agent/service.py`
  lines 107-141) with the note "failed cells are retried by the model within max_steps"; `validate_output`
  became "result.success, the agent's own verdict".
- [S] The judge [22] (`agent/judge.py` lines 37-57) runs by default ([23] `views.py` lines 103-104) and is told:
  "Base every factual claim on the visible trace or screenshots. Do not invent missing evidence.", "Do not
  treat the agent's own claims as proof. Call a claim a hallucination only when visible evidence contradicts
  it.", "Distinguish website responses from model, tool, and environment errors.", "There is no partial
  credit". Its record has `success`, `failure_reason`, and flags for prompt injection and bot blocks. The
  result keeps the agent's own `success` and the `judgement` as separate fields.
- [S] `'judge_llm': "the judge uses the agent's own llm."` ([24] line 114).
- [I] Two points for the design: the project moved from a consecutive-failure counter to a step budget plus a
  judge, and it keeps claim and judgement apart. The judge sharing the agent's model is the weak spot named
  by [33] (self-preference) and [39].

### 2.5 Anthropic (posts and docs read)

- [S] Building effective agents [1]: "it's crucial for the agents to gain 'ground truth' from the environment
  at each step ... Agents can then pause for human feedback at checkpoints or when encountering blockers";
  "it's also common to include stopping conditions (such as a maximum number of iterations)"; autonomy means
  "the potential for compounding errors"; "Poka-yoke your tools. Change the arguments so that it is harder to
  make mistakes."
- [S] Multi-agent research system [2]: each subagent "needs an objective, an output format, guidance on the
  tools and sources to use, and clear task boundaries"; vague instructions made subagents misinterpret the
  task. "Agents are stateful and errors compound ... we built systems that can resume from where the agent was
  when the errors occurred"; "letting the agent know when a tool is failing and letting it adapt works
  surprisingly well. We combine the adaptability of AI agents ... with deterministic safeguards like retry
  logic and regular checkpoints." "Subagent output to a filesystem to minimize the 'game of telephone'":
  subagents store work externally and "pass lightweight references back". For state-changing agents: judge
  the end state at "discrete checkpoints where specific state changes should have occurred".
- [S] Writing tools for agents [3]: error responses should "clearly communicate specific and actionable
  improvements, rather than opaque error codes or tracebacks".
- [S] Computer use docs [5]: "Claude sometimes acts as if its actions succeeded without explicitly checking
  their results"; the suggested prompt asks for a check after each step. Also: ask "a human to confirm
  decisions that might result in meaningful real-world consequences"; instructions in page content "might
  override your instructions".
- [S] Claude Code docs: a subagent "does that work in its own context and returns only the summary" [6]; a
  subagent stopped at `maxTurns` returns output marked partial [6]; hooks run on `PostToolUse`,
  `PostToolUseFailure` and `SubagentStop` [7].
- [I] "Returns only the summary" is exactly the telephone problem of [2]: the orchestrator must read the
  journal or result file, not the executor's prose.

### 2.6 Agent frameworks: budgets, retry policies, interrupts (source and docs read)

- [S] LangGraph `RetryPolicy` ([14] `types.py` lines 428-447): `initial_interval=0.5`, `backoff_factor=2.0`,
  `max_interval=128.0`, `max_attempts=3` ("including the first"), `jitter=True`, `retry_on=default_retry_on`.
  [15] `default_retry_on` retries `ConnectionError` and HTTP 5xx and does not retry `ValueError`, `TypeError`,
  `LookupError`, `RuntimeError`, `OSError` and similar: transient transport errors are retried, programming
  and input errors are not.
- [S] LangGraph interrupts [16]: on resume "the node restarts from the beginning of the node where the
  interrupt was called", hence "side effects called before interrupt must be idempotent", else a resumed node
  may be "creating duplicate records". Recursion limit [17][18]: a `GraphRecursionError` when the step limit is
  reached, "often due to an infinite loop"; the docs give the default as 10,007 super-steps from version 1.1.4.
- [S] AutoGen termination conditions [12][13]: `MaxMessageTermination`, `TokenUsageTermination`,
  `TimeoutTermination`, `HandoffTermination` ("pause the run and allow application or user to provide input"),
  `ExternalTermination`, `FunctionalTermination` and others, combinable with AND / OR.
- [S] OpenAI Agents SDK: `DEFAULT_MAX_TURNS = 10` ([21] `run_config.py` line 45); past it `MaxTurnsExceeded`,
  unless an `error_handlers` entry for `"max_turns"` returns a controlled final output [19]. Output guardrails
  "run only for the agent that produces the final output" and can raise a tripwire [20].
- [I] All four give counters and clocks (turns, tokens, time, attempts). None reads a failure's meaning; the
  retryable/terminal split is left to the exception type, which is what `uicheck`'s reason word would be.

### 2.7 Other browser tools (README or doc read; thin)

- [S] Stagehand README [26]: "act() self-heals when the site redesigns its form". Caching doc [27]: the local
  cache "replays those cached actions on subsequent runs with no LLM calls"; "if the page content or structure
  changes, the action won't get a cache HIT and the LLM will be called".
- [S] Skyvern README [28]: `page.validate(prompt)` returns a bool; "AI fallback - tries selector first, falls
  back to AI if it fails"; a workflow block "Validation".
- [S] Playwright MCP README [29]: acts on "structured accessibility snapshots"; a target is the "exact target
  element reference from the page snapshot".
- [I] Self-healing answers class 2 by letting a model pick another element. The contract spec already rejects
  that inside a run ("no model self-heal inside a run (it hides regressions ...)", spec section 9); nothing
  read here contradicts that choice for checks whose result decides work.

### 2.8 Test automation (docs and post read)

- [S] Playwright retries [41]: "By default failing tests are not retried." With retries, three categories:
  "passed" on the first run, "flaky" ("failed on the first run, but passed when retried"), "failed" (failed
  every retry). A failed test's worker and browser are discarded and a new one started.
- [S] Auto-waiting [42]: actions wait for actionability checks (visible, stable, receives events, enabled) and
  fail with `TimeoutError`. Assertions [43]: auto-retrying assertions re-fetch and re-check until the timeout
  (5 s default); "using non-retrying assertions can lead to a flaky test". Trace [45]: `on-first-retry` records
  "on the first retry of a failed test but not on the first run". Best practices [44]: tests "completely
  isolated"; isolation "prevents cascading test failures".
- [S] Google, 2016 [46]: "almost 16% of our tests have some level of flakiness"; "84% of the transitions we
  observe from pass to fail involve a flaky test"; "it is quite common to ignore legitimate failures in flaky
  tests due to the high number of false-positives"; a test marked flaky reports "a failure only if it fails 3
  times in a row"; quarantine "could easily mask a real race condition or some other bug in the code being
  tested". The author in the comments: "a test that fails reliably is far better than a test that is flaky".
- [I] Rerun-to-classify gives a third verdict (flaky) and it must stay visible: a pass on retry is not a pass.
  `within_s` in the plan contract is the web-first assertion; `--from` resume is the opposite of Playwright's
  fresh worker and should not be used to confirm a result.

### 2.9 Distributed systems (articles, book chapters, specs read)

- [S] AWS, timeouts and retries [47]: "Retries are 'selfish'"; when failures come from overload, retries "can
  make matters significantly worse"; five layers with three tries each multiply load "243x"; "APIs with side
  effects aren't safe to retry unless they provide idempotency"; "a timeout or failure doesn't necessarily mean
  that side effects haven't happened"; capped exponential backoff with jitter; a local token bucket to limit
  retries. AWS, idempotent APIs [48]: a "unique caller-provided client request identifier" makes a retry
  recognisable as a duplicate.
- [S] SRE book, handling overload [49]: "a per-request retry budget of up to three attempts"; "a per-client
  retry budget ... only be retried as long as this ratio is below 10%"; "requests should only be retried at the
  layer immediately above the layer that is rejecting them"; an explicit "overloaded; don't retry" answer.
  Cascading failures [50]: "retries can destabilize a system"; "always use randomized exponential backoff".
- [S] gRPC status codes [52]: "(a) Use UNAVAILABLE if the client can retry just the failing call. (b) Use
  ABORTED if the client should retry at a higher level ... (c) Use FAILED_PRECONDITION if the client should
  not retry until the system state has been explicitly fixed." DEADLINE_EXCEEDED "may be returned even if the
  operation has completed successfully". UNAVAILABLE: "not always safe to retry non-idempotent operations".
  gRPC retry guide [53]: once the response header arrives the call is committed and not retried.
- [S] Temporal [54]: activities retry by default (initial 1 s, coefficient 2.0, maximum interval 100 s,
  unlimited attempts); workflows do not. Errors can be marked non-retryable; "only the implementer can decide
  whether an error should never be retryable out of the box", while the caller sets the policy.
- [S] Circuit breaker [51]: a wrapper "monitors for failures. Once the failures reach a certain threshold, the
  circuit breaker trips, and all further calls ... return with an error, without the protected call being made
  at all"; a half-open state makes "a trial call"; "not all errors should trip the circuit, some should reflect
  normal failures"; alert when it trips. [47] disagrees in part: breakers "introduce modal behavior ... that
  can be difficult to test" and AWS prefers the token bucket.
- [S] RFC 9110 section 9.2.2 [55]: a client "SHOULD NOT automatically retry a request with a non-idempotent
  method unless it has ... some means to detect that the original request was never applied".
- [S] Sagas [56]: a long transaction as a sequence of transactions, each with a compensating transaction that
  is run to amend a partial execution.
- [I] The exit codes map onto [52]: exit 4 on a read = UNAVAILABLE (retry the call); a browser restart or a
  lost session = ABORTED (rerun the whole check); exit 3 login/setup = FAILED_PRECONDITION (no retry until
  fixed); exit 1 = a normal answer that must not trip a breaker; exit 4 on a write = DEADLINE_EXCEEDED.

### 2.10 Human factors (abstract and book chapter read)

- [S] Parasuraman and Manzey 2010 [57] (abstract only): "automation bias results in making both omission and
  commission errors when decision aids are imperfect"; it "occurs in both naive and expert participants,
  cannot be prevented by training or instructions".
- [S] SRE book, monitoring [58]: "Every page should be actionable"; "every page response should require
  intelligence"; "I can only react with a sense of urgency a few times a day before I become fatigued".
- [I] So escalations must be few and each must carry a decision only the human can make; and a report that
  says "pass" will be believed, so it has to show its evidence without being asked.

## 3. Failure taxonomy

"Budget" counts attempts including the first. "Evidence" is what must be on disk afterwards. Rows are [I]
built on the sources in the last column; the local facts are from the spec, the skill and #194.

| # | class | detected how, by whom | who decides | action | budget / breaker | evidence kept | sources |
|---|---|---|---|---|---|---|---|
| 1 | Orchestrator's premise wrong (what an action does, which screen, which flow) | not by the executor: shows as a stable prediction miss, a grounding miss on a correct page, or repeated replans; orchestrator's stall counter; human review | orchestrator once, then human | explore first (`map`, region `tree`, one observing run), then replan once; never retry the same plan | 1 replan per premise; second miss on the same premise = ask the human | the premise with its `src` and "read from code" or "guess"; both plans; the observation that contradicted it | [8][9][31 FM-2.2][37][39] |
| 2 | Grounding (wrong element, closed tab, stale ref, ambiguous label) | `uicheck`: `unknown field`, `not found`, `0 matches`, `hidden`, `(1 of 3)`, `unknown ref`; silent wrong element only by second-route read | executor for the tool's own hint; orchestrator otherwise (ask queue) | retry changed once on the tool's hint (`act <tab>`, `map`); else ask the orchestrator; never guess an address | 1 changed retry by the executor; 1 answered ask; then stop | the tool's answer line, the address tried, the ask id and answer | [34][36][32][29], spec 5 |
| 3 | Right steps, result misses the prediction | `uicheck` comparison (`why=value/num/rows/...`) or the orchestrator comparing the executor's observed value | orchestrator triages (4f); human decides prediction vs application | rerun once from a clean state to classify stable vs flaky; no further retry; never edit the expectation | 2 runs; a stable miss escalates | want, got, `src`, build, both runs' result files, the triage checks | [41][46][39][40], spec 9 |
| 4a | Environment transient (slow page, busy host, first navigation refused) | `uicheck` exit 4, `screen not ready`, `busy`; host load | tool, then executor (reads), then orchestrator | retry same with backoff; a write is read back first | tool: its built-in waits; executor: 1 retry of a read; orchestrator: up to 3 attempts per check; session breaker (4d) | each attempt's answer line and time; host load if known | [47][49][50][52][42] |
| 4b | Environment terminal (login expired, browser missing, no profile, session limit) | `uicheck` exit 3 with its message | human | no retry; stop the whole batch, not only the check | 0 retries; breaker opens at once | the message, the last good command | [52][8 sec. 6.3][58], skill |
| 4c | Session lost mid-check (browser restarted, marks lost) | `browser restarted: ...` | orchestrator | rerun the whole check from the top, not `--from` | counts as one of the 3 attempts | the restart line, both runs | [52 ABORTED][41] |
| 5a | Silent wrong answer reported as success | never by the executor; second-route read, typed read in the tool, model-free replay, negative control | orchestrator verifies; human sees evidence | a retry repeats it: change the route or the tool, not the attempt count | verification is part of every deciding pass, no retry budget | the raw tool line next to the reported value; the second-route line | [32][33][30][31 FM-3.x][22][5] |
| 5b | False failure (executor stops or fails although the check is feasible) | a STOP without a tool line that justifies it; an exact-match miss on an equivalent value; exit 3 on a live site (#194) | orchestrator | re-read the journal; rerun once by `plan run`; fix the classification at the tool | 1 rerun | the journal lines around the stop | [35][32 rule-based recall][46] |
| 6 | Write repeated by a retry (duplicate document, double action) | a timeout or lost answer on `act`/`set`; duplicate found by a read | orchestrator | read back, then decide; never repeat blind; mark runs with `{nonce}` | 0 blind retries | pre-read, write line, post-read, the nonce | [47][48][52][55][16], spec 5 |
| 7 | State left behind by a failed run | cleanup step failed or skipped (exit 3 skips cleanup); `pre` check fails on the next run | orchestrator; human if cleanup is impossible through the UI | compensate (`cleanup`), verify the precondition before the next attempt | 1 cleanup attempt, then report | list of created keys (nonce), cleanup result | [56][44][8], spec 5 |
| 8 | Compounding errors over a long run | step and time caps; errors after the first non-pass | orchestrator | short checks; stop on first non-pass; resume only from a verified checkpoint | spec caps (40 steps, 300 s); 3 `error` steps | per-step results | [1][2][33][4] |
| 9 | Executor goes off-plan ("helpful" extra steps, other route, changed expectation) | journal diff against the instructed steps; side-effect scan | orchestrator | discard the result; rerun as `plan run` or with a tighter brief | 1 rerun | the journal; the diff | [31 FM-1.1, FM-2.3][32 side effects][2] |
| 10 | Orchestrator trusts the summary over evidence | not self-detectable; by rule: no verdict without the journal or result file read | rule, then human | read the artifact, not the prose | none | path and hash of the artifact in the report | [2][6][33][57] |
| 11 | Repetition without progress (either tier) | failure signature equal across attempts; stall counter | counter, not a model | one changed attempt, then stop and ask | same signature twice = stop; 3 stalls = replan once | the signatures | [8][9][37][38][31 FM-1.3][25] |

## 4. Proposal for uicheck and this setup (author's inference throughout)

Everything in this section is [I]: a design proposal derived from sections 2 and 3, not a finding. Numbers
are starting values to be measured with the agent-runs harness, not taken from a source unless one is named.

### 4a. Reason vocabulary

Principle: the reason is produced by `uicheck` (deterministic), carried verbatim by the executor, and mapped
to an action by a fixed table the orchestrator holds ([54]: the implementer says what is never retryable, the
caller owns the policy; [3]: an error should say what to do). The plan result already has a `why` vocabulary
(spec section 3: `value num rows net errors stale count exit miss hidden cut timeout site usage stopped
run-time`); extend that one instead of inventing a second.

| reason | from | class | retry | today |
|---|---|---|---|---|
| `timeout`, `busy`, `not-ready` | exit 4 | env transient | same, with backoff; a write: read back first | `timeout` (one word) |
| `site-slow` | a navigation or probe that timed out | env transient | same, with backoff | exit 3 `site unavailable` (#194) |
| `site-down` | connection refused, after the tool's own second try | env | orchestrator: one probe after a wait, then terminal | exit 3 `site` |
| `login` | `login expired` | env terminal | none; human | exit 3 `site` |
| `setup` | browser missing, no profile, `no wrapper` | env terminal | none; human | exit 3 `site` |
| `restarted` | `browser restarted: ... marks lost` | session | rerun the whole check | an `error`, run stops |
| `miss`, `hidden`, `ambiguous`, `stale-ref` | exit 1/2 address errors | grounding | changed, once, on the tool's hint; else ask | `miss`, `hidden` |
| `value`, `num`, `rows`, `net`, `errors`, `stale`, `count`, `exit` | comparison false | prediction miss | rerun once to classify; then triage 4f | as today |
| `write-unknown` | a write timed out and the read-back could not confirm it | write | none; orchestrator decides | not present |
| `usage` | exit 2 | executor or plan error | changed (fix the command), once | `usage` |
| `unclear` | the executor cannot map the instruction (no tool line) | plan | none; ask the orchestrator | free word |
| `budget` | turn, token or time cap | budget | none | harness outcome `budget` |

The executor's last line keeps the harness form and gains fixed keys:
`RESULT STOP exit=<code> reason=<word from the table> step=<n> last="<the tool's answer line, verbatim>"`.
A STOP whose `last` is not found in the journal is itself a class 5b finding ([35]: do not make stopping
cheap). A normal `RESULT` carries observed values only, never a verdict, and for each value the journal
sequence number it came from. Splitting exit 3 as above is the general form of the fix #194 proposes.

### 4b. Retry and escalation table for the orchestrator

| situation | step 1 | step 2 | then |
|---|---|---|---|
| env transient on a read | executor retries once | orchestrator reruns the check after a wait (start 5 s, doubling, with jitter [47][50]) | third failure: breaker (4d), report `unverified: environment` |
| env transient on a write | read back (`get`, `net`) | landed: continue; not landed: repeat once; unknown: `write-unknown` | human for `write-unknown` on a non-idempotent action |
| `site-down` | one `ping` / `login --check` after the wait | still down: stop the batch | human |
| `login`, `setup` | stop the batch | | human (the skill forbids `login` to the agent) |
| `restarted` | rerun from the top in a fresh session | | counts toward the 3 attempts |
| grounding with a tool hint | executor follows the hint once | ask queue; orchestrator answers from code | unanswerable: human |
| grounding without a hint | ask queue | orchestrator re-reads the code / brief, one changed plan | same signature again: human |
| prediction miss | rerun once, clean state, model-free | stable: triage 4f; flaky: report `flaky`, never `pass` | human |
| `unclear` | orchestrator rewrites the instruction once (objective, format, boundaries [2]) | | human |
| executor off-plan | discard, rerun as `plan run` | | report |
| irreversible or costly action ahead (release, delete, post) | pause before it | | human confirms ([8], [5]) |

Layer rule ([49], [47]): the tool retries inside one command (`open` once after 2 s, `within_s`); the
executor retries one read; nothing else below the orchestrator retries. Attempt cap: three per check ([49]'s
per-request budget), all attempts recorded.

### 4c. Verifying a pass independently of the executor

In order of strength; a deciding pass needs the first two and one of the next three.

1. **Evidence, not prose.** The orchestrator reads the session journal or the plan result file itself. Each
   reported value must equal a journal answer for the same address; the report cites the journal line ([2]
   artifacts over telephone; [22] "do not treat the agent's own claims as proof"; [33]).
2. **Typed reads at the tool.** The UPSGROUND case was not an executor slip: `get` on a selector returns the
   displayed text (`ScreenField.cs` doc comment), and the stored value is the code. A journal check passes
   it. The durable fix is in the layer (answer both, e.g. the code and the display text as separate fields),
   which is [1]'s poka-yoke; the skill line added in #191 is the weaker form.
3. **Second route.** Read the same fact another way: the `net` JSON path of the save or load response, a
   re-open of the record in a fresh session, or the instance's API where the stand has one. Two routes that
   agree are evidence; two that differ are a finding (class 5a or 2).
4. **Model-free replay.** Once the executor has found the path, the orchestrator compiles it into a
   `uicheck-plan/1` and `plan run` reproduces the pass with no model (spec section 9 already demands "a full
   rerun passes" for a repaired plan). A pass that does not replay is `unverified`.
5. **Negative control.** A check that decides something must be able to fail: run it once where it should
   fail (the pre-fix build or state, or a seeded wrong value, as the harness's P4) and see the fail on the
   right step. This is the same idea as the vacuity check used for analyzer rules.
6. **Model judge, last.** Only for facts no deterministic read reaches, on tool output and shots rather than
   on the executor's text, by a different model than the executor, and reported as "judged", never as
   "verified" ([32] precision below 70 %, [33], [24] line 114).

Blind executor: do not hand the executor the expected value where the task allows; it reports what it saw
and the comparison happens outside ([32]: judges and agents agree with stated reasoning; spec section 1:
the executing agent never changes an expectation).

### 4d. Loop breakers for the orchestrator

- **Attempt cap:** 3 per check, 1 replan per premise, 1 changed retry per grounding miss.
- **Failure signature:** `(check id, step, cmd, addr, reason, hash of the answer line)`. The same signature
  after a changed attempt = stop and ask; the same signature after an unchanged attempt is expected only for
  env reasons and counts toward the cap ([37]'s same-action-same-response rule, [9]'s stall counter).
- **Stall counter across checks:** +1 for a check that ends without a verified verdict, -1 for one that does
  (the arithmetic of [9]); at 3, stop proposing checks, write down what is known and unknown, replan once
  with the human's view of the premise.
- **Premise ledger:** every prediction is recorded before the run with its `src` and a flag "read from code"
  or "guess" ([8]'s facts versus educated guesses). A guess about what an action does (the two icon actions)
  is explored first, not asserted. A prediction recorded after the run is not a prediction.
- **Environment breaker:** 3 env failures in a row, or env retries in more than a small share of the last
  checks ([49] uses 10 %), open the breaker: no UI checks, one probe per interval (half-open, [51]), the
  human is told once, not per check ([58]). Exit 1 answers never count toward it ([51]: "not all errors
  should trip the circuit").
- **Budgets:** turns, tokens and wall time per check and per batch, enforced by the runner, not by the
  model ([12], [19], [6] `maxTurns`).
- **Human gate:** before any action marked irreversible in the plan.

### 4e. The report to the human

One block per check, fixed order, so that a wrong one is visible at a glance ([57]: the reader will tend to
accept it; [58]: only what needs him):

1. Verdict, one of: `verified-pass`, `verified-mismatch`, `flaky`, `unverified` (with the reason word),
   `blocked` (needs the human). Never a bare "pass".
2. Predicted: the expectation, its `src`, and whether it was read from code or guessed.
3. Seen: the raw tool line(s), verbatim, with journal sequence numbers; the build; the record key.
4. How verified: which of 4c (second route, replay, negative control) and their lines.
5. Retried: every attempt with its reason word and time; whether a write was involved.
6. Unknown: what was not checked, what the triage could not decide, state possibly left behind.
7. Paths: result file, journal, shots (with hashes), so the claim can be rechecked later.

### 4f. Triage of a prediction miss

Fixed order, each step a deterministic check with its own evidence; the model does not get to pick the
explanation ([39], [40]: without external feedback its second opinion is not better than its first).

1. **Environment:** `cache` (stale build?), `errors` since the mark, login state, the build in the result
   against the build the prediction was made for. A stale page or a console error ends triage: `unverified`.
2. **Grounding:** was the read taken from the intended element and record? Address from `map`, the tab, the
   record key in the URL, and a second-route read (4c.3). Disagreement between routes: class 2 or 5a.
3. **Data:** assert the preconditions the prediction relied on (`pre` steps: the document's status, the
   field values the logic branches on). A failed precondition: fix the data, rerun; not a product finding.
4. **Reproducibility:** one rerun from a clean state by `plan run`. Different result: `flaky`, reported as
   such ([41]); [46] warns that reruns hide real races, so a flaky result in the area under change is
   escalated, not quarantined.
5. **Prediction or application:** what is left is a stable, grounded, data-checked mismatch. The orchestrator
   re-reads the code for the prediction and may add what it finds, with file and line, as a second
   hypothesis. It may not change the verdict by itself: the report says `verified-mismatch` with both
   readings. In a bug hunt this is the result being looked for; in a regression check it is a possible bug.
   The expectation is changed only by a new recorded prediction with a new `src`, with the old one kept
   (spec section 9: a repair never changes an `expect`).

## 5. Open questions and what could not be verified

- **Not verified, left out or weakened:** Skyvern's planner/validator architecture (only the README's
  `validate` and "Validation" block were read, not the source); Stagehand's self-healing mechanism (the README
  claim only; the option and its code were not read); Playwright MCP's behaviour on a stale ref (not found in
  the README); Nygard's "Release It!" (cited only through Fowler [51]); Google's 2017 post on where flaky
  tests come from (the page loaded, the article body was not extracted, so it is not used); Mind2Web
  (offline) and Plan-and-Solve were not read; CrewAI was not read; Microsoft Agent Framework was not read
  (only AutoGen).
- **Abstract only:** Parasuraman and Manzey [57]: the publisher page was not fetched; the PubMed page
  returned an empty body (HTTP 203), the abstract came from the NCBI E-utilities endpoint.
- **Read in part:** OSWorld [36] (abstract-level statements and the infeasible-task description), ReAct [38]
  (the failure-mode table and one footnote), the sagas paper [56] (a scanned PDF; paraphrased, not quoted,
  because the extracted text is OCR-damaged), the Claude Code hooks page [7] (event names only).
- **Sources disagree:** (1) judge reliability, 2.3: ~85 % agreement presented as sufficient [33][34] versus
  "not a reliable way" [32]; (2) circuit breakers recommended [51] versus AWS's reservation and token bucket
  [47]; (3) Magentic-One's paper gives the stall threshold as <= 2, the current source defaults `max_stalls=3`
  with a decrement on progress [8][9][10]; (4) browser-use removed the consecutive-failure stop and loop
  detection that 0.7.0 had [24][25]; the reason is not stated in the files read; (5) Temporal retries
  activities without limit by default [54], SRE caps at three [49]: different goals (durable completion versus
  overload protection); for an interactive check the cap fits.
- **Version drift:** LangGraph's recursion-limit default changed (the docs name 10,000 and 10,007 for recent
  versions [17]); older values seen elsewhere were not verified and are not used.
- **Local mismatches seen while reading:** the harness `design.md` 4.3 lists the outcome `invalid-isolation`;
  issue #194 and the task text use `invalid-setup`; the README of the harness was not checked for which is
  current. Spec section 5 says exit 3 skips cleanup: with `site-slow` split off (4a), cleanup after a slow
  site becomes possible and needs its own decision.
- **Open design questions:** (a) can the acuui layer return a selector's code and its display text separately
  from public-documentation facts alone; (b) which second route exists on the work stand for each fact type
  (the trial instance has an API; the work side is the owner's to say); (c) whether the blind-executor rule
  costs turns (measure with the harness); (d) the starting numbers in 4b and 4d; (e) who holds the premise
  ledger and the failure signatures between sessions (a result-file neighbour would fit the "notebook the
  elephant writes" of spec section 1); (f) the session-limit failure (two users on the trial) has no reason
  word yet: it needs the tool's exact message first.
- **No failed loads** other than the PubMed page above; everything else answered HTTP 200.

## 6. Sources

Anthropic:

1. Building effective agents. https://www.anthropic.com/engineering/building-effective-agents
2. How we built our multi-agent research system. https://www.anthropic.com/engineering/multi-agent-research-system
3. Writing effective tools for agents. https://www.anthropic.com/engineering/writing-tools-for-agents
4. Effective context engineering for AI agents (context rot, note-taking).
   https://www.anthropic.com/engineering/effective-context-engineering-for-ai-agents
5. Computer use tool (docs). https://platform.claude.com/docs/en/agents-and-tools/tool-use/computer-use-tool
6. Claude Code: subagents (docs). https://code.claude.com/docs/en/sub-agents
7. Claude Code: hooks reference (docs). https://code.claude.com/docs/en/hooks

Magentic-One, AutoGen:

8. Fourney et al., Magentic-One: A Generalist Multi-Agent System for Solving Complex Tasks.
   https://arxiv.org/abs/2411.04468 (read: https://arxiv.org/html/2411.04468)
9. `_magentic_one_orchestrator.py`, lines 303-304 and 393-405.
   https://github.com/microsoft/autogen/blob/8390985108cb1e3881f5f7297765758d8ad2540c/python/packages/autogen-agentchat/src/autogen_agentchat/teams/_group_chat/_magentic_one/_magentic_one_orchestrator.py
10. `_magentic_one_group_chat.py`, lines 52-53 and 117-119.
    https://github.com/microsoft/autogen/blob/8390985108cb1e3881f5f7297765758d8ad2540c/python/packages/autogen-agentchat/src/autogen_agentchat/teams/_group_chat/_magentic_one/_magentic_one_group_chat.py
11. `_prompts.py`, lines 76-92 and 133.
    https://github.com/microsoft/autogen/blob/8390985108cb1e3881f5f7297765758d8ad2540c/python/packages/autogen-agentchat/src/autogen_agentchat/teams/_group_chat/_magentic_one/_prompts.py
12. AutoGen AgentChat tutorial: Termination.
    https://microsoft.github.io/autogen/stable/user-guide/agentchat-user-guide/tutorial/termination.html
13. `conditions/_terminations.py` (class list).
    https://github.com/microsoft/autogen/blob/8390985108cb1e3881f5f7297765758d8ad2540c/python/packages/autogen-agentchat/src/autogen_agentchat/conditions/_terminations.py

LangGraph, OpenAI Agents SDK:

14. `langgraph/types.py`, `RetryPolicy`, lines 428-447.
    https://github.com/langchain-ai/langgraph/blob/c6335a4255dc1d8abc25a7677f9c072c7ab27b9c/libs/langgraph/langgraph/types.py
15. `langgraph/_internal/_retry.py`, `default_retry_on`.
    https://github.com/langchain-ai/langgraph/blob/c6335a4255dc1d8abc25a7677f9c072c7ab27b9c/libs/langgraph/langgraph/_internal/_retry.py
16. LangGraph docs: Interrupts. https://docs.langchain.com/oss/python/langgraph/interrupts
17. LangGraph docs: Graph API overview (recursion limit). https://docs.langchain.com/oss/python/langgraph/graph-api
18. LangGraph docs: GRAPH_RECURSION_LIMIT. https://docs.langchain.com/oss/python/langgraph/GRAPH_RECURSION_LIMIT
19. OpenAI Agents SDK docs: Running agents. https://openai.github.io/openai-agents-python/running_agents/
20. OpenAI Agents SDK docs: Guardrails. https://openai.github.io/openai-agents-python/guardrails/
21. `src/agents/run_config.py`, line 45.
    https://github.com/openai/openai-agents-python/blob/6c4e4a29cd08eef454db6980d74da6afc8939d24/src/agents/run_config.py

Browser agents:

22. browser-use `agent/judge.py`, lines 37-88.
    https://github.com/browser-use/browser-use/blob/e682e0dc02d77a307a5b2aedf17142c2cd69af5b/browser_use/agent/judge.py
23. browser-use `agent/views.py`, lines 84-104.
    https://github.com/browser-use/browser-use/blob/e682e0dc02d77a307a5b2aedf17142c2cd69af5b/browser_use/agent/views.py
24. browser-use `agent/service.py`, lines 107-141.
    https://github.com/browser-use/browser-use/blob/e682e0dc02d77a307a5b2aedf17142c2cd69af5b/browser_use/agent/service.py
25. browser-use tag 0.7.0: `agent/views.py` line 37, `agent/service.py` lines 623-627 and 1088-1090.
    https://github.com/browser-use/browser-use/blob/0.7.0/browser_use/agent/views.py
    https://github.com/browser-use/browser-use/blob/0.7.0/browser_use/agent/service.py
26. Stagehand README. https://github.com/browserbase/stagehand/blob/main/README.md
27. Stagehand docs: Caching. https://docs.stagehand.dev/v3/best-practices/caching
28. Skyvern README. https://github.com/Skyvern-AI/skyvern/blob/main/README.md
29. Playwright MCP README. https://github.com/microsoft/playwright-mcp/blob/main/README.md
30. Abuelsaad et al., Agent-E: From Autonomous Web Navigation to Foundational Design Principles in Agentic
    Systems. https://arxiv.org/abs/2407.13032

Papers:

31. Cemri et al., Why Do Multi-Agent LLM Systems Fail? (MAST). https://arxiv.org/abs/2503.13657
32. Lù et al., AgentRewardBench: Evaluating Automatic Evaluations of Web Agent Trajectories.
    https://arxiv.org/abs/2504.08942
33. Xue et al., An Illusion of Progress? Assessing the Current State of Web Agents (Online-Mind2Web, WebJudge).
    https://arxiv.org/abs/2504.01382
34. He et al., WebVoyager: Building an End-to-End Web Agent with Large Multimodal Models.
    https://arxiv.org/abs/2401.13919
35. Zhou et al., WebArena: A Realistic Web Environment for Building Autonomous Agents.
    https://arxiv.org/abs/2307.13854
36. Xie et al., OSWorld: Benchmarking Multimodal Agents for Open-Ended Tasks in Real Computer Environments.
    https://arxiv.org/abs/2404.07972
37. Shinn et al., Reflexion: Language Agents with Verbal Reinforcement Learning. https://arxiv.org/abs/2303.11366
38. Yao et al., ReAct: Synergizing Reasoning and Acting in Language Models. https://arxiv.org/abs/2210.03629
39. Huang et al., Large Language Models Cannot Self-Correct Reasoning Yet. https://arxiv.org/abs/2310.01798
40. Kamoi et al., When Can LLMs Actually Correct Their Own Mistakes? A Critical Survey of Self-Correction of
    LLMs. https://arxiv.org/abs/2406.01297

Test automation:

41. Playwright: Retries. https://playwright.dev/docs/test-retries
42. Playwright: Auto-waiting. https://playwright.dev/docs/actionability
43. Playwright: Assertions. https://playwright.dev/docs/test-assertions
44. Playwright: Best Practices. https://playwright.dev/docs/best-practices
45. Playwright: Trace viewer (intro). https://playwright.dev/docs/trace-viewer-intro
46. Google Testing Blog, Flaky Tests at Google and How We Mitigate Them (2016).
    https://testing.googleblog.com/2016/05/flaky-tests-at-google-and-how-we.html

Distributed systems:

47. AWS Builders' Library, Timeouts, retries, and backoff with jitter.
    https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/
48. AWS Builders' Library, Making retries safe with idempotent APIs.
    https://aws.amazon.com/builders-library/making-retries-safe-with-idempotent-APIs/
49. Google SRE book, Handling Overload. https://sre.google/sre-book/handling-overload/
50. Google SRE book, Addressing Cascading Failures. https://sre.google/sre-book/addressing-cascading-failures/
51. Martin Fowler, CircuitBreaker. https://martinfowler.com/bliki/CircuitBreaker.html
52. gRPC: Status Codes. https://grpc.io/docs/guides/status-codes/
53. gRPC: Retry. https://grpc.io/docs/guides/retry/
54. Temporal: Retry Policies. https://docs.temporal.io/encyclopedia/retry-policies
55. RFC 9110, HTTP Semantics, section 9.2.2 Idempotent Methods. https://www.rfc-editor.org/rfc/rfc9110.txt
56. Garcia-Molina and Salem, Sagas (1987). https://www.cs.cornell.edu/andru/cs711/2002fa/reading/sagas.pdf

Human factors:

57. Parasuraman and Manzey, Complacency and Bias in Human Use of Automation: An Attentional Integration, Human
    Factors 52(3), 2010, doi:10.1177/0018720810376055 (abstract).
    https://eutils.ncbi.nlm.nih.gov/entrez/eutils/efetch.fcgi?db=pubmed&id=21077562&rettype=abstract&retmode=text
    (failed to load: https://pubmed.ncbi.nlm.nih.gov/21077562/)
58. Google SRE book, Monitoring Distributed Systems. https://sre.google/sre-book/monitoring-distributed-systems/
