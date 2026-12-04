/* LM2 Lead list: row selection, sticky bulk bar, per-action parameter fields, lost-reason field for bulk stage moves,
   "select all matching the filter". External file (CSP safe), data-* hooks only. */
(function () {
  'use strict';

  var list = document.querySelector('[data-lead-list]');
  if (!list) { return; }

  var bar = document.querySelector('[data-bulk-bar]');
  var form = document.getElementById('leadBulkForm');
  if (!bar || !form) { return; }

  var checks = Array.prototype.slice.call(list.querySelectorAll('[data-lead-check]'));
  var all = list.querySelector('[data-lead-check-all]');
  var countEl = bar.querySelector('[data-bulk-count]');
  var action = bar.querySelector('[data-bulk-action]');
  var stageSelect = bar.querySelector('[data-bulk-stage]');
  var allBtn = bar.querySelector('[data-bulk-all]');
  var allInput = form.querySelector('[data-bulk-all-input]');
  var total = parseInt(bar.getAttribute('data-total') || '0', 10);
  var maxBulk = parseInt(bar.getAttribute('data-max') || '500', 10);

  function digits(n) {
    var s = String(n);
    if ((document.documentElement.lang || '').indexOf('bn') !== 0) { return s; }
    var map = ['০', '১', '২', '৩', '৪', '৫', '৬', '৭', '৮', '৯'];
    return s.replace(/[0-9]/g, function (d) { return map[+d]; });
  }

  function selected() { return checks.filter(function (c) { return c.checked; }); }

  function refresh() {
    var n = selected().length;
    var matching = allInput && allInput.value === 'true';
    bar.hidden = n === 0 && !matching;
    if (countEl) {
      countEl.textContent = (matching ? digits(Math.min(total, maxBulk)) : digits(n)) + ' ' + (countEl.getAttribute('data-label') || '');
    }
    if (all) {
      all.checked = n > 0 && n === checks.length;
      all.indeterminate = n > 0 && n < checks.length;
    }
    // "Select all matching" is only offered when the filter has more rows than the page shows.
    if (allBtn) { allBtn.hidden = !(total > checks.length && n === checks.length && !matching); }
  }

  function params() {
    var value = action ? action.value : '';
    bar.querySelectorAll('[data-bulk-param]').forEach(function (g) {
      var on = g.getAttribute('data-bulk-param') === value;
      g.hidden = !on;
      g.querySelectorAll('select,input').forEach(function (el) { el.disabled = !on; });
    });
    lost();
  }

  function lost() {
    var group = bar.querySelector('[data-bulk-lost]');
    if (!group) { return; }
    var show = false;
    if (action && action.value === 'ChangeStage' && stageSelect && stageSelect.selectedOptions.length) {
      show = stageSelect.selectedOptions[0].getAttribute('data-type') === '2';
    }
    group.hidden = !show;
    group.querySelectorAll('select').forEach(function (el) { el.disabled = !show; el.required = show; });
  }

  checks.forEach(function (c) { c.addEventListener('change', function () { if (allInput) { allInput.value = 'false'; } refresh(); }); });
  if (all) {
    all.addEventListener('change', function () {
      checks.forEach(function (c) { c.checked = all.checked; });
      if (allInput) { allInput.value = 'false'; }
      refresh();
    });
  }
  if (allBtn) {
    allBtn.addEventListener('click', function () {
      if (allInput) { allInput.value = 'true'; }
      refresh();
    });
  }
  if (action) { action.addEventListener('change', params); }
  if (stageSelect) { stageSelect.addEventListener('change', lost); }

  form.addEventListener('submit', function (e) {
    var matching = allInput && allInput.value === 'true';
    if (!matching && selected().length === 0) { e.preventDefault(); }
  });

  params();
  refresh();
})();
