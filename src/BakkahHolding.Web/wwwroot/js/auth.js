/* M1 Auth pages  -  wwwroot/js/auth.js
   Google sign-in through Firebase (SDK is loaded lazily, only when the Google button is on the page).
   Configuration comes from data-* attributes on [data-social-auth]; texts from <script id="bk-i18n">. */
(function () {
  'use strict';

  var host = document.querySelector('[data-social-auth]');
  if (!host) return;
  var i18n = {};
  try { var el = document.getElementById('bk-i18n'); if (el) i18n = JSON.parse(el.textContent || '{}'); } catch (e) { }
  function t(k, f) { return i18n[k] || f; }

  var btn = host.querySelector('[data-google-btn]');
  var errBox = host.querySelector('[data-social-error]');
  var returnUrl = host.getAttribute('data-return-url') || '';
  var auth = null, loading = null;

  function showError(msg) { if (!errBox) return; errBox.textContent = msg || ''; errBox.hidden = !msg; }
  function loadScript(src) {
    return new Promise(function (res, rej) {
      var s = document.createElement('script'); s.src = src; s.onload = res; s.onerror = rej; document.head.appendChild(s);
    });
  }
  function ensure() {
    if (auth) return Promise.resolve();
    if (loading) return loading;
    loading = loadScript(host.getAttribute('data-sdk-app'))
      .then(function () { return loadScript(host.getAttribute('data-sdk-auth')); })
      .then(function () {
        window.firebase.initializeApp({
          apiKey: host.getAttribute('data-api-key'), authDomain: host.getAttribute('data-auth-domain'),
          projectId: host.getAttribute('data-project-id'), storageBucket: host.getAttribute('data-storage-bucket'),
          messagingSenderId: host.getAttribute('data-sender-id'), appId: host.getAttribute('data-app-id')
        });
        auth = window.firebase.auth();
      }).catch(function (e) { loading = null; throw e; });
    return loading;
  }
  function setBusy(b) { if (btn) btn.disabled = b; }

  function handleToken(idToken) {
    return fetch('/api/FirebaseAuth/social-login', {
      method: 'POST', credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ idToken: idToken, returnUrl: returnUrl })
    }).then(function (r) { return r.json(); }).then(function (d) {
      if (d && d.success) { location.href = d.redirectUrl || '/'; return; }
      showError((d && d.message) || t('socialFailed', 'Sign-in failed. Please try again.'));
      setBusy(false);
    }).catch(function () { showError(t('genericError', 'Something went wrong. Please try again.')); setBusy(false); });
  }

  if (btn) {
    ['pointerenter', 'focus', 'touchstart'].forEach(function (ev) {
      btn.addEventListener(ev, function () { ensure().catch(function () { }); }, { once: true, passive: true });
    });
    btn.addEventListener('click', function () {
      showError('');
      if (!auth) {
        showError(t('socialLoading', 'Social sign-in is still loading. Please click the button again in a moment.'));
        ensure().then(function () { showError(''); }).catch(function () { showError(t('socialUnavailable', 'Social sign-in could not be loaded. Please use your email and password.')); });
        return;
      }
      setBusy(true);
      auth.signInWithPopup(new window.firebase.auth.GoogleAuthProvider())
        .then(function (r) { return r.user.getIdToken(); })
        .then(handleToken)
        .catch(function (err) { setBusy(false); showError(err && err.message ? err.message : t('socialFailed', 'Sign-in failed. Please try again.')); });
    });
  }
})();
