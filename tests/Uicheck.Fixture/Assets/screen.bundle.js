/* Bundle of the fake Modern UI screen: /Scripts/Screens/<ScreenID>.<hash>.bundle.js
   The hash is substituted by the server. */
window.__SCREEN_BUNDLE__ = "__BUNDLE_HASH__";

(function () {
  'use strict';

  var saveBtn = document.getElementById('save');
  var screenId = document.body.getAttribute('data-screen');

  saveBtn.addEventListener('click', function () {
    saveBtn.disabled = true;
    window.__LAST_SAVE__ = { httpStatus: 0, ok: false, jsonStatus: 'Pending' };
    fetch('/api/screen/' + screenId + '/save', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: '{}'
    }).then(function (res) {
      return res.text().then(function (text) {
        var data = {};
        try { data = JSON.parse(text); } catch (err) { data = { status: 'Unparsable' }; }
        window.__LAST_SAVE__ = {
          httpStatus: res.status,
          ok: res.ok,
          jsonStatus: data.status,
          rows: (data.rows && data.rows.length) || 0,
          bodyBytes: text.length
        };
        saveBtn.disabled = false;
      });
    }).catch(function (err) {
      window.__LAST_SAVE__ = { httpStatus: 0, ok: false, jsonStatus: 'Error', error: String(err) };
      saveBtn.disabled = false;
    });
  });
})();
