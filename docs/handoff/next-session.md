# Handoff (2026-11-21 ~00:00; paused by the operator for a PC reboot, R2 Haiku rerun not started)

## Position
- Model comparison done and merged: sy11a/sy11a_investigations#99 (note G "Matrix 5", results/summary.md
  "Per model"); summary on #139. uicheck on Haiku 12/12 at $0.004 a run; totals Haiku $0.27, Sonnet $2.54,
  Opus $6.47 (client cost).
- Skill fix merged: #191 (a lookup's value is its code; the R2 `UPSGROUND - UPS Ground` miss).
- Harness uicheck reinstalled from master 53d5676 (`~/.cache/aut-agent-runs/tools/uicheck/bin/uicheck --version`
  0.2.1+53d5676...; its installed skill holds the UPSGROUND bullet, checked with `skill install --claude` into a
  temp HOME).
- Paused on the operator's word: units uic-r2, uic-models-boot, acu-tunnel stopped; no R2 rerun record written;
  VM shut down from inside (ssh `shutdown /s /t 0`; `virsh shutdown` is ignored by this VM).
- Lab user `uiclab` (UICLAB = SO301000 Edit + branch role BRANCH HQ), files ~/.config/sy11a-acu/lab.user,
  uiclab.pass (0600).

## Next step (after the reboot)
1. Check `free -g` and `virsh -c qemu:///session domstate promto-twin` (should be shut off).
2. `rm -f ~/.cache/uic-models/{ready,failed}`; `systemd-run --user --unit=uic-models-boot ~/.cache/uic-models/boot.sh`
   (boots at >= 7 GiB MemAvailable, starts the acu-tunnel unit, writes `ready`).
3. `systemd-run --user --unit=uic-r2 --setenv=PATH=/home/admin/.local/bin:/home/admin/.nvm/versions/node/v24.22.1/bin:/usr/local/bin:/usr/bin:/bin
   -p StandardOutput=file:$HOME/.cache/uic-models/r2.log -p StandardError=file:$HOME/.cache/uic-models/r2.log
   ~/.cache/uic-models/r2.sh` (waits for `ready`, then R2 x 5 arms x 3 reps --model haiku --rerun).
4. Compare with matrix 5's R2 on Haiku: uicheck 3/3, uicheck-inline 1/3, agent-plan 3/3, pw-mcp 1/3, pw-cli 1/3.
   uicheck/uicheck-inline/agent-plan carry the new skill text; pw-mcp/pw-cli are the control.
5. report.py, add the result to note G (investigations PR), shut the VM down via ssh, report to the operator.

## Open (operator's)
- Lab-run `packages/` copy on tmpfs (RunEnvironment.cs:106,206).
- Harness prices.json holds assumed prices (Sonnet's recomputed cost flagged); reports use the client cost.
