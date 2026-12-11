## acuui (Acumatica Modern UI)
For a site with `"layer": "acuui"`.
- `open SO301000` (a ScreenID; `'SO301000?OrderNbr=X'` too) opens the screen, never build its URL;
  `open --shell SO301000` opens the shell frame `main` (`frame top` back);
  Exit 4: `screen not ready: ...`. A given step (a plan, `do`) runs with its address as written.
- `map SO301000`, once per screen, spilling `View.Field <id> p"<label>"`, `actions: Save ...`, `net ...`
- Addresses come from `map`, never guessed: `View.Field`, `'View[row].Field'` (rows from 1); `get` takes a grid
  view or tab (`get Details` -> `10 rows`, data rows only); `act` an action of that list
  (`act save`; Save & Close: `act SaveCloseToList`) or a tab (`act Shipping`)
- A lookup `CODE - Description`: report the code (`UPSGROUND`).
- `unknown field: <addr>` exit 1: `map`. `no wrapper for <screen>` exit 3.
- A stale `cache` adds `; hints: ... SM203510 ...`: report only.
- Dashboard: `open DB000031`, then `get 'Widget["Caption"]'`; a shared caption `(ambiguous)`: use `'Widget[#<GUID>]'`.
- Check a save: `open SO301000`, `set View.Field 'lab check'`, `mark`, `act save`, `net 'screen/SO301000'`
  (the POST, 200), `get Details`, `cache`, `shot View.Field`.
