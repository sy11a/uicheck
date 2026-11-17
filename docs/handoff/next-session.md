# Handoff: sy11a_uicheck (2026-11-17 afternoon, real Acumatica instance up and measured)

## Position
- master `c03cf72`. #119 closed (matrix 2 evidence; `do` unused, the inline skill saves 21 % of tokens). Filed
  `needs-decision`: #124 skill essentials in the CLAUDE.md block, #125 find and closed tabs, #126 grid by name / CSS
  overcount, #127 zsh glob quoting, #128 unknown refs, #129 acuui URL shapes (`/screen/<id>`, root `/ui/wrappers`),
  #130 no iframe support. Open with `decision:do`: #121 (real instance).
- sy11a_investigations master `15ac836`: note G `agent-ui-testing/notes/g-real-instance-so301000.md` (#60),
  measurements of real SO301000 vs fixture SO301500.
- VM promto-twin: Acumatica 2026 R2 (26.200.0334) instance `AcuDemo`, SalesDemo, `http://localhost/AcuDemo/`;
  `C:\acu-setup\inst.log` (ac exit 0, GET / 200). RabbitMQ needed its systemprofile working folder created by hand
  (in note G). Admin password: `~/.config/sy11a-acu/admin.pass`; Playwright login state:
  `~/.config/sy11a-acu/state.json` (both 600, never in a repo). Host access: unit `acu-tunnel`
  (`ssh -L 127.0.0.1:18080:localhost:80`, holds the VM ssh flock while it runs, RuntimeMaxSec 4 h; stop it before
  other ssh work). Use `http://localhost:18080` (Host `127.0.0.1` gets 400). The contract API wants its own login
  (`POST /AcuDemo/entity/auth/login`, Default endpoint 26.200.001); log out after use (2 concurrent users).
- The screen opens standalone at `/AcuDemo/Scripts/Screens/SO301000.html?OrderType=SO&OrderNbr=SO003414`
  (SO003414: 10 lines, the most in SalesDemo).

## Next step
1. #121 remainder: run L1-L4 against the real screen, one run at a time. This needs a harness extension in
   sy11a_investigations `agent-ui-testing/agent-runs` (code: a delegated writer; tests by a separate Claude worker):
   a real-site mode (base URL, login state for all arms, the direct screen URL, truth from the contract API instead
   of the fixture's control port, no deploy/break switches) and real-data prompts (L1 Description on a test order,
   L2 Ship Via, L3 Quantity of a line, L4 Details row count = 10). The uicheck arm also needs a site profile and
   login for the real instance. Check first how uicheck logs in to a site (`uicheck login` is the operator's in
   project use).
2. Cleanup: VM `C:\acu-setup\AcumaticaERPInstall.msi` (~1.6 GB), now that the install has succeeded.

## Open questions
- For the operator: the VM's e1000 NIC resets constantly (System log NDIS 10400, about 1,390 resets by 10:57;
  one ssh connection was dropped). virtio-net would likely fix it. The VM is shared, so this is the operator's call.
- For the operator: `mitmdump` on 0.0.0.0:8888 has its upstream credential in its argv (rotate it). The host has
  about 0.5 GB free RAM and 12.8 GB of swap in use while the VM runs.
- D-T0 (T0 without the private feed) stays open; Windows checklist items 35 (operator) and 50 (unverified).
