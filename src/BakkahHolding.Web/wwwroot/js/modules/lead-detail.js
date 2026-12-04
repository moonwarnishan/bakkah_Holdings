/* LM2 Lead detail: open the tab named by the URL fragment (module panels post back to /Admin/Leads/Details/{id}#tab),
   show the lost-reason field only when a Lost stage is chosen. External file (CSP safe). */
(function () {
  'use strict';

  function activate(id) {
    if (!id) { return false; }
    var btn = document.querySelector('.tabs [data-tab="' + id.replace(/[^A-Za-z0-9_-]/g, '') + '"]');
    if (!btn) { return false; }
    btn.click();
    return true;
  }

  function fromHash() {
    var id = (window.location.hash || '').replace(/^#/, '');
    if (id) { activate(id); }
  }

  window.addEventListener('hashchange', fromHash);
  fromHash();

  // A link whose href is only a fragment of one of our tabs switches the tab without a reload.
  document.addEventListener('click', function (e) {
    var a = e.target.closest ? e.target.closest('a[data-open-tab]') : null;
    if (!a) { return; }
    var id = a.getAttribute('data-open-tab');
    if (activate(id)) { e.preventDefault(); window.history.replaceState(null, '', '#' + id); }
  });

  var stage = document.querySelector('[data-stage-select]');
  var lost = document.querySelector('[data-lost-group]');
  if (stage && lost) {
    var sync = function () {
      var opt = stage.selectedOptions && stage.selectedOptions[0];
      var isLost = !!opt && opt.getAttribute('data-type') === '2';
      lost.hidden = !isLost;
      lost.querySelectorAll('select').forEach(function (el) { el.required = isLost; el.disabled = !isLost; });
    };
    stage.addEventListener('change', sync);
    sync();
  }

  // Confirmation for forms that carry data-confirm (merge / unmerge). Delegated, so no inline handler is needed (CSP).
  document.addEventListener('submit', function (event) {
    var form = event.target instanceof HTMLFormElement ? event.target : null;
    if (!form || !form.hasAttribute('data-confirm')) { return; }
    if (!window.confirm(form.getAttribute('data-confirm'))) { event.preventDefault(); }
  });
})();
