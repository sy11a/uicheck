namespace Uicheck.Fixture;

// The page of the dashboards (<root>Scripts/Screens/Dashboard.html), static whatever its query: no shadow DOM, the
// shell of a Modern UI dashboard built by its script. The script:
// - reads the one key id of its query (a GUID), drops the query in place at once (history.replaceState to its path) and
//   writes "query dropped" or "no query" into #query-state, outside the dashboard;
// - after 300 ms reads GET <root>ui/dashboards/<g>/structure and POSTs <root>ui/dashboards/<g> {"isFirstRequest":true},
//   then builds qp-dashboard-container > #dashboard-container.grid-stack and the widgets of the kind the structure names
//   (an id that is not one GUID builds the container alone); #board then reads "board <kind>". Each widget is
//   .grid-stack-item#DashboardWidget-<GUID> > .grid-stack-item-content > .dashboard-widget.dashboard-widget--<token> with
//   #DashboardWidgetCaption-<GUID>[title] in its header. The type tokens are arbitrary labels.
// The page reads the body of every answer it asks for, as the client of a real dashboard does: the browser reports a
// fetch whose body is never read as still loading.
// Kind a:
// - Open Orders: a stock grid (qp-grid > table.grid-content-table with a buffer row and no data row) and a shown
//   qp-loader-indicator; its rows come from POST <root>ui/dashboard/<g>/grid (late, see DashboardScreen), the loader
//   goes when they land: 3 rows (tr[data-index]), the first cell of each with title and aria-label, "1-3 of 5".
// - Revenue: #revenue "249,900".
// - Activity: #ticker changes every 100 ms for 1 s from the build on ("tick 1" .. "tick 10"), then reads "settled".
// - Late Total: #late-total shows "0"; once the rows landed and the ticker settled the page asks GET <root>__late-total,
//   outside the request prefixes and with no loader, and shows its total ("1,200").
// - Controls: #refresh ("Refresh") POSTs <root>ui/dashboard/<g>/refresh with no loader and, once it is answered,
//   #refreshed reads "refresh <n>"; #refresh-push does the same and then pushes ?id=<g>&tab=1 in place, #refresh-replace
//   does the same and then replaces the query with ?view=2 in place; #burst POSTs <root>ui/dashboard/<g>/burst as many times at once as the structure
//   says (answered together after a hold) and #burst-state reads "burst <answered>/<sent> done" when all are settled;
//   #burst-edge and #burst-max POST it the edge and the overflow burst of the structure under a held token and abort
//   every one of them together 1 s later (#burst-state then reads "burst 0/<sent> done"); #to-b links to dashboard
//   B, #to-screen to the page of the screen SO301000.
// Kind b:
// - Pending Stock: a stock grid with no data row and no loader, filled with 2 rows by a timer fillMs after the build.
// - Controls: #refresh-b ("Reload") POSTs <root>ui/dashboard/<g>/refresh and then #refreshed-b reads "refresh <n>";
//   #to-a links to dashboard A.
// Every page with one GUID POSTs <root>ui/dashboard/<g>/early while its document loads, and #refresh-keep of kind a
// POSTs <root>ui/dashboard/<g>/held as a keepalive request, which outlives its document.
// Kind plain: one tile Plain Tile, #plain "ready". Kind empty: no widget.
// Kind slow: #early reads "waiting" until the early request (late for this kind alone) is answered, then its text,
//   with no loader.
// Kind forget: #forget "ready"; the page POSTs <root>ui/dashboard/<g>/forget and never reads the answer's body.
// Kind poll: #poll "ready"; the page holds GET <root>__long-poll open, outside the request prefixes.
internal static class DashboardShell
{
    public const string Page = """
        <!doctype html><html><head><meta charset="utf-8"><title>dashboard lab</title>
        <style>
        [hidden]{display:none !important}
        qp-dashboard-container,qp-loader-indicator,qp-grid{display:block}
        .grid-stack-item{display:block;margin:4px;padding:4px;border:1px solid #ccc}
        </style></head><body><h1>dashboard lab</h1>
        <p id="query-state"></p><p id="board"></p><div id="dashboard-host"></div>
        <script>
        (() => {
          const file = 'scripts/screens/dashboard.html';
          const path = location.pathname;
          const root = path.toLowerCase().endsWith(file) ? path.slice(0, path.length - file.length) : '/';
          const ids = new URLSearchParams(location.search).getAll('id');
          const form = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
          const guid = ids.length === 1 && form.test(ids[0]) ? ids[0].toLowerCase() : null;
          const queryState = document.getElementById('query-state');
          // The early request starts while the document loads, before any command can look at the page.
          const early = guid
            ? fetch(root + 'ui/dashboard/' + guid + '/early', { method: 'POST' }).then(r => r.json()).then(d => d.text)
            : Promise.resolve('none');
          if (location.search) {
            history.replaceState(null, '', location.pathname);
            queryState.textContent = 'query dropped';
          } else {
            queryState.textContent = 'no query';
          }

          const el = (tag, attrs, text) => {
            const e = document.createElement(tag);
            for (const [k, v] of Object.entries(attrs || {})) {
              e.setAttribute(k, v);
            }
            if (text !== undefined) {
              e.textContent = text;
            }
            return e;
          };
          const post = (url, body) => fetch(url, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body || {}) });

          let widgets = 0;
          const widget = (box, caption, token) => {
            widgets++;
            const wg = '00000000-0000-4000-8000-' + String(widgets).padStart(12, '0');
            const item = el('div', { class: 'grid-stack-item', id: 'DashboardWidget-' + wg });
            const content = el('div', { class: 'grid-stack-item-content' });
            const shown = el('div', { class: 'dashboard-widget dashboard-widget--' + token });
            const head = el('div', { class: 'widget-header' });
            head.appendChild(el('span', { id: 'DashboardWidgetCaption-' + wg, title: caption }, caption));
            const body = el('div', { class: 'widget-body' });
            shown.append(head, body);
            content.appendChild(shown);
            item.appendChild(content);
            box.appendChild(item);
            return body;
          };

          const grid = (body, id, columns) => {
            const g = el('qp-grid', { id: 'grid-' + id });
            g.innerHTML = '<div class="grid-header"><div class="grid-header-wrap"><table class="grid-header-table"><thead>'
              + '<tr role="rowheader"><th class="row-selector"></th>'
              + columns.map(c => '<th class="col-header" key="' + c + '">' + c + '</th>').join('')
              + '</tr></thead></table></div></div><div class="grid-content"><div class="grid-content-wrap">'
              + '<table class="grid-content-table"><tbody><tr class="buffer"></tr></tbody></table></div></div>'
              + '<div class="grid-footer"><span class="record-counter"></span></div>';
            body.appendChild(g);
            return g;
          };

          const fill = (g, rows, total) => {
            const tbody = g.querySelector('table.grid-content-table > tbody');
            rows.forEach((row, i) => {
              const tr = el('tr', { 'data-index': String(i) });
              tr.appendChild(el('td', { class: 'row-selector' }));
              row.forEach((text, c) => {
                const td = el('td', c === 0 ? { role: 'gridcell', title: text, 'aria-label': text } : { role: 'gridcell' });
                const span = el('span', { class: 'cell-content' });
                span.appendChild(el('span', { class: 'text' }, text));
                td.appendChild(span);
                tr.appendChild(td);
              });
              tbody.appendChild(tr);
            });
            g.querySelector('.record-counter').textContent = '1-' + rows.length + ' of ' + total;
          };

          const refresher = (one, button, shown, then) => {
            let refreshes = 0;
            button.addEventListener('click', () => {
              post(one + 'refresh', {}).then(r => r.json()).then(() => {
                refreshes++;
                shown.textContent = 'refresh ' + refreshes;
              });
              if (then) {
                then();
              }
            });
          };

          const boardA = (box, one, s) => {
            let landed = false;
            let settled = false;
            const orders = widget(box, 'Open Orders', 'grid');
            const ordersGrid = grid(orders, 'OpenOrders', ['OrderNbr', 'Status', 'Amount']);
            const loader = el('qp-loader-indicator', {}, 'Loading...');
            orders.appendChild(loader);
            widget(box, 'Revenue', 'kpi').appendChild(el('div', { id: 'revenue', class: 'kpi-value' }, '249,900'));
            const ticker = el('div', { id: 'ticker' }, 'tick 0');
            widget(box, 'Activity', 'ticker').appendChild(ticker);
            const lateTile = el('div', { id: 'late-total', class: 'kpi-value' }, '0');
            widget(box, 'Late Total', 'kpi').appendChild(lateTile);
            const late = () => {
              if (landed && settled) {
                fetch(root + '__late-total').then(r => r.json()).then(d => { lateTile.textContent = d.total; });
              }
            };

            const controls = widget(box, 'Controls', 'fancy-new');
            const refresh = el('button', { id: 'refresh', type: 'button' }, 'Refresh');
            const refreshed = el('span', { id: 'refreshed' }, 'refresh 0');
            refresher(one, refresh, refreshed);
            const refreshPush = el('button', { id: 'refresh-push', type: 'button' }, 'Push Tab');
            refresher(one, refreshPush, refreshed, () => history.pushState(null, '', location.pathname + '?id=' + guid + '&tab=1'));
            const refreshReplace = el('button', { id: 'refresh-replace', type: 'button' }, 'Replace View');
            refresher(one, refreshReplace, refreshed, () => history.replaceState(null, '', location.pathname + '?view=2'));
            const keep = el('button', { id: 'refresh-keep', type: 'button' }, 'Hold');
            keep.addEventListener('click', () => { fetch(one + 'held', { method: 'POST', keepalive: true }); });
            const burstState = el('span', { id: 'burst-state' }, 'no burst');
            const fire = (n, abort) => {
              const token = (abort ? 'hold-' : '') + Date.now().toString(36) + Math.random().toString(36).slice(2, 8);
              const stop = new AbortController();
              burstState.textContent = 'burst sent ' + n;
              const all = [];
              for (let i = 0; i < n; i++) {
                all.push(fetch(one + 'burst?b=' + token + '&i=' + i, { method: 'POST', signal: stop.signal }).then(r => r.text().then(() => r.ok), () => false));
              }
              if (abort) {
                setTimeout(() => stop.abort(), 1000);
              }
              Promise.all(all).then(done => { burstState.textContent = 'burst ' + done.filter(ok => ok).length + '/' + n + ' done'; });
            };
            const burst = el('button', { id: 'burst', type: 'button' }, 'Burst');
            burst.addEventListener('click', () => fire(s.burst, false));
            const burstEdge = el('button', { id: 'burst-edge', type: 'button' }, 'Burst Edge');
            burstEdge.addEventListener('click', () => fire(s.edgeBurst, true));
            const burstMax = el('button', { id: 'burst-max', type: 'button' }, 'Burst Max');
            burstMax.addEventListener('click', () => fire(s.overflowBurst, true));
            controls.append(
              refresh, refreshed, refreshPush, refreshReplace, keep, burst, burstEdge, burstMax, burstState,
              el('a', { id: 'to-b', href: s.toB }, 'Second Board'),
              el('a', { id: 'to-screen', href: s.toScreen }, 'Sales Orders'));

            post(one + 'grid', { widget: 'OpenOrders' }).then(r => r.json()).then(d => {
              fill(ordersGrid, d.rows, d.total);
              loader.remove();
              landed = true;
              late();
            });
            let ticks = 0;
            const timer = setInterval(() => {
              ticks++;
              if (ticks > 10) {
                clearInterval(timer);
                ticker.textContent = 'settled';
                settled = true;
                late();
              } else {
                ticker.textContent = 'tick ' + ticks;
              }
            }, 100);
          };

          const boardB = (box, one, s) => {
            const stock = widget(box, 'Pending Stock', 'grid');
            const stockGrid = grid(stock, 'PendingStock', ['InventoryID', 'Qty']);
            setTimeout(() => fill(stockGrid, [['AALEGO500', '12.00'], ['CABLE02', '40.00']], 2), s.fillMs);
            const controls = widget(box, 'Controls', 'links');
            const reload = el('button', { id: 'refresh-b', type: 'button' }, 'Reload');
            const reloaded = el('span', { id: 'refreshed-b' }, 'refresh 0');
            refresher(one, reload, reloaded);
            controls.append(reload, reloaded, el('a', { id: 'to-a', href: s.toA }, 'Customer View'));
          };

          const build = async () => {
            const board = document.getElementById('board');
            const shell = el('qp-dashboard-container');
            const box = el('div', { id: 'dashboard-container', class: 'grid-stack' });
            shell.appendChild(box);
            if (!guid) {
              document.getElementById('dashboard-host').appendChild(shell);
              board.textContent = 'board none';
              return;
            }
            const many = root + 'ui/dashboards/' + guid;
            const one = root + 'ui/dashboard/' + guid + '/';
            const s = await (await fetch(many + '/structure')).json();
            await (await post(many, { isFirstRequest: true })).text();
            document.getElementById('dashboard-host').appendChild(shell);
            board.textContent = 'board ' + s.kind;
            if (s.kind === 'a') {
              boardA(box, one, s);
            } else if (s.kind === 'b') {
              boardB(box, one, s);
            } else if (s.kind === 'plain') {
              widget(box, 'Plain Tile', 'kpi').appendChild(el('div', { id: 'plain' }, 'ready'));
            } else if (s.kind === 'slow') {
              const tile = el('div', { id: 'early' }, 'waiting');
              widget(box, 'Early Tile', 'kpi').appendChild(tile);
              early.then(text => { tile.textContent = text; });
            } else if (s.kind === 'forget') {
              widget(box, 'Forget Tile', 'kpi').appendChild(el('div', { id: 'forget' }, 'ready'));
              post(one + 'forget', {});
            } else if (s.kind === 'poll') {
              widget(box, 'Poll Tile', 'kpi').appendChild(el('div', { id: 'poll' }, 'ready'));
              fetch(root + '__long-poll').then(r => r.text());
            }
          };
          setTimeout(build, 300);
        })();
        </script></body></html>
        """;
}
