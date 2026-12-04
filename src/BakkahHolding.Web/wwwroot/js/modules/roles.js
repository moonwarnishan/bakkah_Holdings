/* Roles & permissions module (M4): permission matrix behaviour and confirm prompts.
   No inline handlers; everything is wired through data-* hooks (CSP safe). */
(function () {
  'use strict';

  function qsa(root, sel) { return Array.prototype.slice.call(root.querySelectorAll(sel)); }

  // ---- confirm dialogs: <form data-confirm="Are you sure?"> -------------------------------------------------
  document.addEventListener('submit', function (e) {
    var form = e.target;
    if (!form || !form.getAttribute) { return; }
    var msg = form.getAttribute('data-confirm');
    if (msg && !window.confirm(msg)) { e.preventDefault(); }
  }, true);

  // ---- permission matrix --------------------------------------------------------------------------------------
  var matrix = document.querySelector('[data-role-matrix]');
  if (!matrix) { return; }

  function boxesOf(group) {
    return qsa(matrix, 'input[name="permissions"][data-group="' + group + '"]');
  }

  function refreshGroup(group) {
    var boxes = boxesOf(group);
    var checked = boxes.filter(function (b) { return b.checked; }).length;
    var counter = matrix.querySelector('[data-group-count="' + group + '"]');
    if (counter) { counter.textContent = checked + ' / ' + boxes.length; }
    var toggle = matrix.querySelector('[data-group-toggle="' + group + '"]');
    if (toggle) {
      var changeable = boxes.filter(function (b) { return !b.disabled; });
      var changeableChecked = changeable.filter(function (b) { return b.checked; }).length;
      toggle.checked = changeable.length > 0 && changeableChecked === changeable.length;
      toggle.indeterminate = changeableChecked > 0 && changeableChecked < changeable.length;
    }
  }

  function refreshTotal() {
    var all = qsa(matrix, 'input[name="permissions"]');
    var checked = all.filter(function (b) { return b.checked; }).length;
    var total = matrix.querySelector('[data-perm-total]');
    if (total) { total.textContent = checked + ' / ' + all.length; }
  }

  function refreshAll() {
    qsa(matrix, '[data-group-toggle]').forEach(function (t) { refreshGroup(t.getAttribute('data-group-toggle')); });
    refreshTotal();
  }

  matrix.addEventListener('change', function (e) {
    var t = e.target;
    if (!t || !t.getAttribute) { return; }
    var groupToggle = t.getAttribute('data-group-toggle');
    if (groupToggle) {
      boxesOf(groupToggle).forEach(function (b) { if (!b.disabled) { b.checked = t.checked; } });
      refreshGroup(groupToggle);
      refreshTotal();
      return;
    }
    var group = t.getAttribute('data-group');
    if (group) { refreshGroup(group); refreshTotal(); }
  });

  matrix.addEventListener('click', function (e) {
    var btn = e.target.closest ? e.target.closest('[data-select-all]') : null;
    if (!btn) { return; }
    var on = btn.getAttribute('data-select-all') === 'all';
    qsa(matrix, 'input[name="permissions"]').forEach(function (b) {
      // only boxes that are currently visible (respects the search filter) and not locked
      var item = b.closest('[data-perm-item]');
      if (!b.disabled && !(item && item.hidden)) { b.checked = on; }
    });
    refreshAll();
  });

  // ---- search filter ---------------------------------------------------------------------------------------
  var filter = matrix.querySelector('[data-perm-filter]');
  if (filter) {
    filter.addEventListener('input', function () {
      var q = filter.value.trim().toLowerCase();
      qsa(matrix, '[data-perm-group]').forEach(function (card) {
        var visible = 0;
        qsa(card, '[data-perm-item]').forEach(function (item) {
          var hit = !q || (item.getAttribute('data-search') || '').indexOf(q) !== -1;
          item.hidden = !hit;
          if (hit) { visible++; }
        });
        card.hidden = visible === 0;
      });
    });
    // Enter inside the search box must not submit the form
    filter.addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); } });
  }

  refreshAll();
})();
