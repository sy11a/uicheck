/* Bundle of the fake Modern UI screen: /Scripts/Screens/<ScreenID>.<hash>.bundle.js
   The hash is substituted by the server. */
window.__SCREEN_BUNDLE__ = "__BUNDLE_HASH__";

(function () {
  'use strict';

  var saveBtn = document.getElementById('save');
  var screenId = document.body.getAttribute('data-screen');

  // The inputs of the page whose state differs from their default: { id: value } (checkboxes "true"/"false").
  function editedFields() {
    var fields = {};
    var inputs = document.querySelectorAll('input[id], select[id], textarea[id]');
    for (var i = 0; i < inputs.length; i++) {
      var input = inputs[i];
      if (input.id === 'menuSearch' || input.type === 'search') { continue; }
      if (input.type === 'checkbox') {
        if (input.checked !== input.defaultChecked) { fields[input.id] = input.checked ? 'true' : 'false'; }
      } else if (input.tagName === 'SELECT') {
        var changed = false;
        for (var o = 0; o < input.options.length; o++) {
          if (input.options[o].selected !== input.options[o].defaultSelected) { changed = true; }
        }
        if (changed) { fields[input.id] = input.value; }
      } else if (input.value !== input.defaultValue) {
        fields[input.id] = input.value;
      }
    }
    return fields;
  }

  saveBtn.addEventListener('click', function () {
    saveBtn.disabled = true;
    var edited = editedFields();
    window.__LAST_SAVE__ = { httpStatus: 0, ok: false, jsonStatus: 'Pending' };
    fetch('/api/screen/' + screenId + '/save', {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ fields: edited })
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
