# Handoff (2026-11-20 ~23:30; model comparison done, skill fix merged)

## Position
- Model comparison on the real site done: 180 runs (R1-R4 x uicheck, uicheck-inline, agent-plan, pw-mcp, pw-cli
  x 3 reps x Haiku/Sonnet/Opus), merged as sy11a/sy11a_investigations#99 (note G "Matrix 5", results/summary.md
  "Per model"). Headline: uicheck on Haiku 12/12 at $0.004 a run; totals Haiku $0.27, Sonnet $2.54, Opus $6.47.
  Summary posted on #139.
- Follow-up merged: #191, SKILL.acuui.md says a lookup's value is its code (the R2 `UPSGROUND - UPS Ground` miss).
- Lab user on the VM: `uiclab` (roles UICLAB = SO301000 Edit only, and branch access role BRANCH HQ, needed to see
  PRODWHOLE orders); ~/.config/sy11a-acu/lab.user, uiclab.pass (0600). VM shut down, acu-tunnel stopped.

## Next step
- Optional: rerun R2 (all arms, haiku) after #191 to confirm the lookup bullet fixes the miss
  (`~/.cache/uic-models/boot.sh` unit, then run.py --tasks R2 --model haiku --rerun as in ~/.cache/uic-models/matrix.sh).
- Run triage of open `needs-decision` issues at session start (CLAUDE.md decision gate).

## Open (operator's)
- Lab-run `packages/` copy on tmpfs (RunEnvironment.cs:106,206).
- prices.json in the harness still holds assumed prices (Sonnet's recomputed cost is flagged); the client cost is used.
