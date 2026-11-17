## acuui (Acumatica Modern UI)
For a site whose profile says `"layer": "acuui"`.
- `open SO301000` -> `opened SO301000 build=p"<hash>"` (a ScreenID opens its screen); commands wait for a
  loading screen, `screen not ready: SO301000 after 20s` is exit 4
- `map SO301000`, once per screen -> `SO301000: 12 views, 214 fields; top: Document(38) Transactions(61)
  (spilled <path>; uicheck more 4)`; the spill lists `View.Field <id> p"<label>"` and `actions: Save ...`
- Addresses: `View.Field` (`get Order.Description`), `View[row].Field` (rows from 1), a grid view alone for
  `get` (`get Details` -> `300 rows`), an action name of that list for `act`, any case (`act save` ->
  `clicked save`; Save & Close is `act SaveCloseToList`)
- `unknown field: <addr>` exit 1: run `map`, do not guess. `no wrapper for <screen>` exit 3: stop.
- A stale `cache` (exit 1) adds `; hints: restart the instance (Restart Application on Apply Updates
  SM203510), then hard-refresh; ...`: report the hints to the operator, do not act on them.
- Check a save: `open SO301000`, `set Order.Description "lab check"`, `mark`, `act save`,
  `net *save* status`, `get Details`, `cache`, `shot Order.OrderNbr`.
