# Handoff: sy11a_uicheck (2026-11-19 night; spec 9 matrix 4 under way)

## Position
- master: this handoff on top of `5408fa7`. Tags `v0.2.0` (20e65fb), `v0.2.1` (9a3afef). #172 (skill budget 6,000) is
  after the tag.
- Spec 9 remainder = matrix 4 (sy11a_investigations design section 13, thresholds fixed first in #79/#80):
  - A, plan-run on the fixture L1-L4: done, 12/12, read 42-45 tokens, deterministic; thresholds 1-3 met (#81 code,
    #82 results).
  - C, measured compile (Opus, Read/Glob/Grep over the stand's SO301000 sources + plan contract): compile runs done,
    46.9k-52.3k tokens per plan; C2-C4 valid, C1 a miss (`open` with `path`) (#83 arms, #84 policy fix, #85 note).
    Still to run: the compiled plans on the real site (thresholds 5, 6).
  - B, agent-plan arm (agent given the plan steps, graded from the uicheck journal): built (#83), not run
    (threshold 4: mean <= 58,419 tokens on R1-R4).
- Bundle: `~/.cache/aut-agent-runs/tools/compile-bundle` (copy of `~/.cache/uicheck-measure/compile-bundle`).
- VM promto-twin: shut down cleanly at 01:31 by another session; the shared rule is boot only with >= 9 GB
  MemAvailable (host had 6.7 GB). Tunnel `acu-tunnel` (holds the ssh flock while up; stop it after the runs):
  `systemd-run --user --unit=acu-tunnel /usr/bin/flock /home/admin/vm/promto-twin.ssh.lock ssh -N -o BatchMode=yes
  -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -L 127.0.0.1:18080:localhost:80 -p 2222 -i
  /home/admin/.ssh/promto_twin_key lab@127.0.0.1`. Warm-up after a boot: `run.py --sandbox-check --tasks R1` twice.
- Run from the main checkout `sy11a_investigations/agent-ui-testing/agent-runs` (raw/ lives there), detached units,
  `--dll /home/admin/Repository_v2/sy11a_uicheck/tests/Uicheck.Fixture.Host/bin/Debug/net10.0/Uicheck.Fixture.Host.dll`
  (from that cwd `dotnet` picks SDK 11 and the analyzers refuse the build). Workers: the prebuilt launcher
  `~/Repository_v2/lean-worker/skills/lean-worker/launcher/bin/Release/net8.0/LeanWorker` (same SDK reason).

## Next step
1. When the VM runs (or memory allows a boot): tunnel up, warm-up, then
   `run.py --dll <dll> --tasks C2,C3,C4 --arms plan-run --reps 3 --compiled-from C2=C2-compile-r1,C3=C3-compile-r1,C4=C4-compile-r1`
   (C1 has no valid plan), then `run.py --dll <dll> --tasks R1,R2,R3,R4,P4 --arms agent-plan --reps 3`; tunnel down;
   `report.py`; results + note G "Matrix 4" sections + #139 comment.

## Open questions
- `needs-decision`: #162, #163, #164, #165, #170; investigations #75 (summary byte test), #58, #62, #63, #64.
- #139: Q3, Q4, Q7, Q8. Spec 5.1 ask-queue defaults were the session's choices.
- Operator: VM e1000 NIC resets (virtio-net); `mitmdump` credential in argv (rotate); D-T0; Windows checklist
  items 35 and 50.
