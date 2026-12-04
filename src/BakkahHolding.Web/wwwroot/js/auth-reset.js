/* Reset-password page: posts JSON to /Account/ResetPassword (contract unchanged). No inline script. */
(function () {
  'use strict';
  var form = document.getElementById('resetPasswordForm');
  if (!form) return;
  var err = document.getElementById('resetError');
  var ok = document.getElementById('resetOk');
  var btn = document.getElementById('resetBtn');
  var pw = document.getElementById('newPassword');
  var cf = document.getElementById('confirmNewPassword');
  var msg = document.getElementById('passwordMatchMsg');

  document.querySelectorAll('[data-toggle-password]').forEach(function (b) {
    b.addEventListener('click', function () {
      var i = document.getElementById(b.getAttribute('data-toggle-password'));
      var ic = b.querySelector('i');
      var show = i.type === 'password';
      i.type = show ? 'text' : 'password';
      if (ic) { ic.classList.toggle('bi-eye', !show); ic.classList.toggle('bi-eye-slash', show); }
    });
  });

  cf.addEventListener('input', function () {
    if (!cf.value) { msg.textContent = ''; return; }
    msg.textContent = cf.value === pw.value ? form.getAttribute('data-msg-match') : form.getAttribute('data-msg-mismatch');
  });

  function show(el, text) { if (text != null) el.textContent = text; el.hidden = false; }

  form.addEventListener('submit', function (e) {
    e.preventDefault();
    err.hidden = true;
    if (pw.value !== cf.value) { show(err, form.getAttribute('data-msg-mismatch')); return; }
    var tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
    btn.disabled = true;
    fetch('/Account/ResetPassword', {
      method: 'POST', credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': tokenInput ? tokenInput.value : '' },
      body: JSON.stringify({
        email: document.getElementById('resetEmail').value,
        token: document.getElementById('resetToken').value,
        password: pw.value, confirmPassword: cf.value
      })
    }).then(function (r) { return r.json(); }).then(function (d) {
      if (d && d.success) {
        show(ok);
        setTimeout(function () { location.href = form.getAttribute('data-login-url'); }, 1800);
      } else { show(err, (d && d.message) || form.getAttribute('data-msg-error')); btn.disabled = false; }
    }).catch(function () { show(err, form.getAttribute('data-msg-error')); btn.disabled = false; });
  });
})();
