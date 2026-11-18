## acuui (Acumatica Modern UI)
For a site whose profile says `"layer": "acuui"`.
- `open SO301000` (a ScreenID; `open 'SO301000?OrderNbr=X'` too) opens the screen itself, never build its URL
  -> `opened SO301000 build=p"<hash>"`; commands wait for a loading screen, `screen not ready: ... 20s` is exit 4
- `map SO301000`, once per screen -> `SO301000: 12 views, 214 fields; top: ... (spilled <path>; uicheck more 4)`;
  the spill lists `View.Field <id> p"<label>"` and `actions: Save ...`
- Addresses come from `map`, never guessed: `View.Field`, `'View[row].Field'` (rows from 1); for `get` a grid
  view or its tab (`get Details` -> `10 rows`, data rows only); for `act` an action of that list, any case
  (`act save`; Save & Close is `act SaveCloseToList`), or a tab (`act Shipping`)
- `unknown field: <addr>` exit 1: run `map`. `no wrapper for <screen>` exit 3: stop.
- A stale `cache` (exit 1) adds `; hints: restart the instance (... SM203510) ...`: report them to the
  operator, do not act on them.
- Check a save: `open SO301000`, `set View.Field 'lab check'`, `mark`, `act save`, `net 'screen/SO301000'`
  (the save POST, 200), `get Details`, `cache`, `shot View.Field`.
