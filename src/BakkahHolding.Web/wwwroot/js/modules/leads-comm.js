/* Leads communication panel (LM4): fills the email composer from a template preview.
   No inline handlers; hooks are data-* attributes (CSP safe). The server renders the template and
   encodes lead values; nothing is sent until the user submits the form. */
(function () {
  'use strict';
  if (window.__leadsCommInit) { return; }
  window.__leadsCommInit = true;

  document.addEventListener('change', function (e) {
    var select = e.target;
    if (!select || !select.matches || !select.matches('[data-template-select]')) { return; }
    var form = select.closest('form');
    if (!form || !select.value) { return; }

    var token = form.querySelector('input[name="__RequestVerificationToken"]');
    var data = new FormData();
    data.append('leadId', form.getAttribute('data-lead-id') || '');
    data.append('templateId', select.value);

    var subject = form.querySelector('[data-email-subject]');
    var body = form.querySelector('[data-email-body]');
    var err = form.querySelector('[data-preview-error]');
    if (err) { err.hidden = true; }

    fetch(form.getAttribute('data-preview-url'), {
      method: 'POST',
      body: data,
      credentials: 'same-origin',
      headers: { 'RequestVerificationToken': token ? token.value : '' }
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res && res.ok) {
        if (subject) { subject.value = res.subject || ''; }
        if (body) { body.value = res.body || ''; }
      } else if (err) {
        err.textContent = (res && res.error) || form.getAttribute('data-error-text') || '';
        err.hidden = false;
      }
    }).catch(function () {
      if (err) { err.textContent = form.getAttribute('data-error-text') || ''; err.hidden = false; }
    });
  });
})();
