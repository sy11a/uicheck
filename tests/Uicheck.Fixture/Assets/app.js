/* Bundle for the agent-ui-testing lab fixture.
   The build id is substituted by the server: /static/app.<build>.js */
window.__BUILD__ = "__BUILD_ID__";

(function () {
  'use strict';

  var saveBtn = document.getElementById('btn-save');
  var statusEl = document.getElementById('status');
  var toastEl = document.getElementById('toast');
  var descEl = document.getElementById('desc');

  function finish(state) {
    saveBtn.disabled = false;
    if (state.ok && state.jsonStatus === 'Saved') {
      statusEl.value = 'Saved';
      toastEl.textContent = 'Document saved';
    } else {
      statusEl.value = 'Failed';
      toastEl.textContent = 'Save failed';
    }
  }

  // A request whose query holds a token: the tests check the query never reaches an answer.
  document.getElementById('btn-refresh').addEventListener('click', function () {
    fetch('/__build?token=secret').then(function (res) { return res.text(); });
  });

  saveBtn.addEventListener('click', function () {
    saveBtn.disabled = true;
    window.__LAST_SAVE__ = { httpStatus: 0, ok: false, jsonStatus: 'Pending' };
    fetch('/api/save', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ description: descEl.value, build: window.__BUILD__ })
    }).then(function (res) {
      return res.text().then(function (text) {
        var data = {};
        try {
          data = JSON.parse(text);
        } catch (err) {
          data = { status: 'Unparsable' };
        }
        window.__LAST_SAVE__ = {
          httpStatus: res.status,
          ok: res.ok,
          jsonStatus: data.status,
          id: data.id,
          build: data.build,
          lines: (data.lines && data.lines.length) || 0,
          bodyBytes: text.length
        };
        finish(window.__LAST_SAVE__);
      });
    }).catch(function (err) {
      window.__LAST_SAVE__ = {
        httpStatus: 0, ok: false, jsonStatus: 'Error', error: String(err)
      };
      finish(window.__LAST_SAVE__);
    });
  });
})();
