/* Lead capture helper (LM1). External file: no inline script (CSP).
   1) First-touch campaign cookie "bk_utm": utm_* parameters, landing page and referrer of the FIRST visit (30 days).
   2) Fills the hidden fields of every lead form (inputs with data-lead-utm) so the server stores where the lead came from.
   The server never trusts these values for anything but reporting text. */
(function () {
  'use strict';
  if (window.__bkLeadCapture) return;
  window.__bkLeadCapture = true;

  var COOKIE = 'bk_utm';
  var MAX = 400;

  function readCookie() {
    var m = document.cookie.match(new RegExp('(?:^|; )' + COOKIE + '=([^;]*)'));
    if (!m) return null;
    var out = {};
    m[1].split('&').forEach(function (pair) {
      var i = pair.indexOf('=');
      if (i < 1) return;
      try { out[decodeURIComponent(pair.slice(0, i))] = decodeURIComponent(pair.slice(i + 1)); } catch (e) { /* ignore bad value */ }
    });
    return out;
  }

  function clip(v) { return (v || '').toString().slice(0, MAX); }

  function writeCookie(data) {
    var parts = [];
    Object.keys(data).forEach(function (k) {
      if (data[k]) parts.push(encodeURIComponent(k) + '=' + encodeURIComponent(clip(data[k])));
    });
    var secure = location.protocol === 'https:' ? '; Secure' : '';
    document.cookie = COOKIE + '=' + parts.join('&') + '; Max-Age=' + (30 * 24 * 3600) + '; Path=/; SameSite=Lax' + secure;
  }

  function capture() {
    var existing = readCookie();
    if (existing && Object.keys(existing).length) return existing;

    var q = new URLSearchParams(location.search);
    var data = {
      s: q.get('utm_source'), m: q.get('utm_medium'), c: q.get('utm_campaign'), t: q.get('utm_term'), n: q.get('utm_content'),
      lp: location.pathname + (q.toString() ? '?' + q.toString() : ''),
      rf: document.referrer && document.referrer.indexOf(location.origin) !== 0 ? document.referrer : ''
    };
    writeCookie(data);
    return data;
  }

  function fill(data) {
    document.querySelectorAll('input[data-lead-utm]').forEach(function (input) {
      var key = input.getAttribute('data-lead-utm');
      if (!input.value && data[key]) input.value = clip(data[key]);
    });
  }

  var data = capture();
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { fill(data); });
  else fill(data);
})();
