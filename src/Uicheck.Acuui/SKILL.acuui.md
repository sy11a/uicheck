## acuui (Acumatica Modern UI)
For a site with `"layer": "acuui"`.
- `open SO301000` (a ScreenID; `open 'SO301000?OrderNbr=X'` too) opens the screen itself, never build its URL;
  `open --shell SO301000` opens the shell frame `main` with the screen inside (`frame top` goes back);
  `screen not ready: ...` is exit 4. A step given to you (a plan, a `do`) runs with its address as written.
- `map SO301000`, once per screen -> a spill of `View.Field <id> p"<label>"`, `actions: Save ...`, `net ...`
- Addresses come from `map`, never guessed: `View.Field`, `'View[row].Field'` (rows from 1); for `get` a grid
  view or its tab (`get Details` -> `10 rows`, data rows only); for `act` an action of that list
  (`act save`; Save & Close is `act SaveCloseToList`), or a tab (`act Shipping`)
- A lookup shows `CODE - Description`: report the code (`UPSGROUND`).
- `unknown field: <addr>` exit 1: run `map`. `no wrapper for <screen>` exit 3.
- A stale `cache` adds `; hints: ... SM203510 ...`: report, never act on them.
- Dashboard: `open DB000031`, then `get 'Widget["Caption"]'`; a shared caption is `(ambiguous)`: use
  `'Widget[#<GUID>]'`.
- Check a save: `open SO301000`, `set View.Field 'lab check'`, `mark`, `act save`, `net 'screen/SO301000'`
  (the save POST, 200), `get Details`, `cache`, `shot View.Field`.
