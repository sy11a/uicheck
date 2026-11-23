# Handoff (2026-11-23; #223 and investigations#112 are merged; #222 waits for the VM)

## Position
- sy11a_uicheck master is 70e734e (#230) plus the text PR that carries this file; no other PR is open.
- Operator's word of 2026-11-23 on the three open questions: "do as you recommend there". Recorded as a ruling
  comment on each issue, all relabelled `decision:do`:
  - #223 (option b): done. PR #230, merged 70e734e, issue closed. `map <ScreenID>`'s spill ends with three `net`
    route lines; the composed skill is at 6,000 of 6,000 chars (master was at 5,992, not 5,937). Gates on 0f20fd3:
    build, test (5933 passed, 0 failed, 4 skipped), arch, packages, syt all exit 0
    (`~/.cache/uic-223/gates1/summary.txt`). Not yet seen on the trial instance (fixture only).
  - sy11a/sy11a_investigations#112: done. PR #123, merged 96e63cb, issue closed. `sleep N; uicheck ...` stays a
    failed run; the prompt-loop arm alone allows `Bash(sleep *)` (joined forms denied) and `loop-rules.txt` says to
    wait with `sleep 5` as its own call; `hand_writes` and `plan_run_gaps_s` are recorded only. Suite on 9ddf00b:
    1891 tests, OK (`~/.cache/uic-223/g112-suite.log`); Opus review clean, three minors fixed. No real agent run
    was made with the new rules text (`loop_rules_sha256` changed: new runs form a new set).
  - #222 (third least-privilege user on the trial instance): NOT started. It needs the VM.
- VM: promto-twin is shut off and `acu-tunnel.service` is inactive (16:59 local). The investigations session's
  acutools run on it is over (its handoff: VM shut off), so the VM is free. `uic-boot.service` (detached,
  `~/.cache/uic-models/boot.sh`) has waited for >= 7 GiB MemAvailable since 12:12 local and never saw it (3.2 GiB
  at 16:59; analyzers CI builds, a securityLabs worker and an ffmpeg job hold the memory); the operator said to let
  the other repositories' runs finish and not to lower the threshold. The unit boots the VM, starts the tunnel and
  writes `~/.cache/uic-models/ready|failed`; check those, `systemctl --user is-active uic-boot` and
  `virsh -c qemu:///session domstate promto-twin` before any VM step.
- The session's background waiters were reaped twice for low memory (Claude Code); detached units were not
  affected. Do not rely on background shells to wake the session while memory is short.
- Workers: `~/.cache/uic-s10/lw.sh <worktree> <name> <profile> <budget> <minutes> <scope|-> --model opus --effort
  high` as `systemd-run --user --collect --setenv=PATH=<with ~/.local/bin>`. A new worktree needs
  `.lean-worker/profiles.json` of ITS OWN repository (the uicheck one has no `python3 -I` allowance; the
  investigations one has). `.lean-worker/gatesw.sh` is not executable: run it as `/bin/sh gatesw.sh <wt> <logdir>`.
  A worker's `sy11a-slot heavy` build dies after 10 min of waiting for a slot: when the heavy slots are full, run
  the build in a detached unit first, then the worker.

## Next step
1. #222, when the VM is free and up: create a third least-privilege user on AcuDemo the way `uiclab` was made
   (admin UI session, helper `~/.cache/uic-models/lab/acu.py`; role UICLAB + `BRANCH HQ`; credentials 0600 under
   `~/.config/sy11a-acu/`), sign in three distinct users, record the page or message the signed-out session gets,
   then decide D11's reason word: spec text PR (`docs/cases/0003-feedback-loop/spec.md` D11, about line 460), and
   a code PR only if `LoginProbe` gets a word of its own. Sign every session out; shut the VM off afterwards
   (ssh `shutdown /s /t 0`, flock) unless another session holds it.
2. While the VM is up: run `map SO301000` on the trial instance and check the three route lines of #230 against a
   real `net` answer.

## Open (operator's)
- None new. Triage is current: `triage:batch` #139, #188, #190, #206, #217, #220 (no area of 5); `decision:do`
  #121 and #222.
- `report.py` rebuilds `results/issues.md` from the raw folders present only; in a fresh worktree restore the file
  (`git checkout results/issues.md`) before committing results.
