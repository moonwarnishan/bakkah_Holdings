/* Settings CMS behaviour (admin): confirm prompts, colour pickers, theme live preview, image previews, the social-links
   repeater and drag-and-drop menu ordering. No inline handlers: everything is wired through data-* attributes. */
(function () {
  'use strict';

  function qs(sel, root) { return (root || document).querySelector(sel); }
  function qsa(sel, root) { return Array.prototype.slice.call((root || document).querySelectorAll(sel)); }
  function fire(el, name) { el.dispatchEvent(new Event(name, { bubbles: true })); }
  var HEX6 = /^#[0-9a-fA-F]{6}$/;

  // ---- confirm before destructive forms: <form data-sc-confirm="Are you sure?"> ----
  document.addEventListener('submit', function (e) {
    var message = e.target && e.target.getAttribute && e.target.getAttribute('data-sc-confirm');
    if (message && !window.confirm(message)) e.preventDefault();
  });

  // ---- colour picker <-> text input ----
  qsa('input[type="color"][data-sc-color-for]').forEach(function (picker) {
    var text = document.getElementById(picker.getAttribute('data-sc-color-for'));
    if (!text) return;
    picker.addEventListener('input', function () { text.value = picker.value.toUpperCase(); fire(text, 'input'); });
    text.addEventListener('input', function () { if (HEX6.test(text.value.trim())) picker.value = text.value.trim(); });
    if (HEX6.test(text.value.trim())) picker.value = text.value.trim();
  });

  // ---- theme live preview: every token input sets its CSS variable on the matching preview box ----
  function applyToken(input) {
    var box = qs('[data-sc-theme-preview="' + input.getAttribute('data-mode') + '"]');
    if (!box) return;
    var value = input.value.trim();
    var valid = window.CSS && CSS.supports ? CSS.supports('color', value) : true;
    input.classList.toggle('is-invalid', !valid && value !== '');
    if (valid && value) box.style.setProperty(input.getAttribute('data-css-var'), value);
  }
  qsa('[data-sc-theme-input]').forEach(function (input) {
    applyToken(input);
    input.addEventListener('input', function () { applyToken(input); });
  });
  var fontInput = document.getElementById('t_font');
  function applyFont() {
    if (!fontInput) return;
    qsa('[data-sc-theme-preview]').forEach(function (box) { box.style.setProperty('--font-sans', fontInput.value); });
  }
  if (fontInput) { applyFont(); fontInput.addEventListener('input', applyFont); }

  function setDefault(input) {
    input.value = input.getAttribute('data-default') || '';
    fire(input, 'input');
  }
  document.addEventListener('click', function (e) {
    var one = e.target.closest('[data-sc-reset-field]');
    if (one) {
      var field = document.getElementById(one.getAttribute('data-sc-reset-field'));
      if (field) setDefault(field);
      return;
    }
    if (e.target.closest('[data-sc-reset-theme-form]')) {
      qsa('[data-sc-theme-input]').forEach(setDefault);
      if (fontInput) setDefault(fontInput);
    }
  });

  // ---- image preview next to upload / path fields ----
  function showPreview(id, src) {
    var img = qs('[data-sc-preview-for="' + id + '"]');
    if (!img) return;
    if (src) { img.src = src; img.hidden = false; } else { img.hidden = true; }
  }
  qsa('input[type="file"][data-sc-file-preview]').forEach(function (file) {
    file.addEventListener('change', function () {
      var f = file.files && file.files[0];
      if (f) showPreview(file.getAttribute('data-sc-file-preview'), URL.createObjectURL(f));
    });
  });
  qsa('[data-sc-preview-for]').forEach(function (img) {
    var input = document.getElementById(img.getAttribute('data-sc-preview-for'));
    if (input) input.addEventListener('change', function () { showPreview(input.id, input.value.trim()); });
  });

  // ---- social links repeater ----
  var rowsHost = qs('[data-sc-rows]');
  if (rowsHost) {
    var template = qs('template[data-sc-row-template]');
    document.addEventListener('click', function (e) {
      if (e.target.closest('[data-sc-add-row]') && template) {
        rowsHost.appendChild(template.content.cloneNode(true));
        var rows = qsa('[data-sc-row]', rowsHost);
        var first = rows[rows.length - 1].querySelector('input');
        if (first) first.focus();
        return;
      }
      var row = e.target.closest('[data-sc-row]');
      if (!row || !rowsHost.contains(row)) return;
      if (e.target.closest('[data-sc-remove-row]')) { row.remove(); return; }
      var move = e.target.closest('[data-sc-move]');
      if (move) {
        if (move.getAttribute('data-sc-move') === 'up' && row.previousElementSibling) rowsHost.insertBefore(row, row.previousElementSibling);
        if (move.getAttribute('data-sc-move') === 'down' && row.nextElementSibling) rowsHost.insertBefore(row.nextElementSibling, row);
      }
    });
  }

  // ---- menu drag and drop ----
  var table = qs('[data-sc-menu-table]');
  if (table) {
    var tbody = qs('tbody', table);
    var dragged = null;

    function groupOf(row) {
      var group = [row];
      if (!row.getAttribute('data-parent')) {
        var next = row.nextElementSibling;
        while (next && next.getAttribute('data-parent') === row.getAttribute('data-id')) { group.push(next); next = next.nextElementSibling; }
      }
      return group;
    }
    function token() {
      var input = qs('input[name="__RequestVerificationToken"]');
      return input ? input.value : '';
    }
    function persist(row) {
      var parent = row.getAttribute('data-parent') || '';
      var siblings = qsa('[data-sc-menu-row]', tbody).filter(function (r) { return (r.getAttribute('data-parent') || '') === parent; });
      var body = new URLSearchParams();
      body.set('location', row.getAttribute('data-location'));
      if (parent) body.set('parentId', parent);
      body.set('orderedIds', siblings.map(function (r) { return r.getAttribute('data-id'); }).join(','));
      fetch(table.getAttribute('data-reorder-url'), {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token() },
        body: body.toString()
      }).then(function (r) { if (!r.ok) window.location.reload(); }).catch(function () { window.location.reload(); });
    }

    table.addEventListener('dragstart', function (e) {
      var row = e.target.closest && e.target.closest('[data-sc-menu-row]');
      if (!row) return;
      dragged = row;
      e.dataTransfer.effectAllowed = 'move';
      try { e.dataTransfer.setData('text/plain', row.getAttribute('data-id')); } catch (err) { /* IE */ }
      row.classList.add('sc-dragging');
    });
    table.addEventListener('dragend', function () {
      if (dragged) dragged.classList.remove('sc-dragging');
      qsa('.sc-drop-before, .sc-drop-after', table).forEach(function (r) { r.classList.remove('sc-drop-before', 'sc-drop-after'); });
      dragged = null;
    });
    table.addEventListener('dragover', function (e) {
      var target = e.target.closest && e.target.closest('[data-sc-menu-row]');
      if (!dragged || !target || target === dragged) return;
      if ((target.getAttribute('data-parent') || '') !== (dragged.getAttribute('data-parent') || '')) return;
      if (groupOf(dragged).indexOf(target) !== -1) return;
      e.preventDefault();
      var rect = target.getBoundingClientRect();
      var after = e.clientY > rect.top + rect.height / 2;
      qsa('.sc-drop-before, .sc-drop-after', table).forEach(function (r) { r.classList.remove('sc-drop-before', 'sc-drop-after'); });
      target.classList.add(after ? 'sc-drop-after' : 'sc-drop-before');
    });
    table.addEventListener('drop', function (e) {
      var target = e.target.closest && e.target.closest('[data-sc-menu-row]');
      if (!dragged || !target || target === dragged) return;
      if ((target.getAttribute('data-parent') || '') !== (dragged.getAttribute('data-parent') || '')) return;
      e.preventDefault();
      var after = target.classList.contains('sc-drop-after');
      var moving = groupOf(dragged);
      var anchor;
      if (after) {
        var targetGroup = groupOf(target);
        anchor = targetGroup[targetGroup.length - 1].nextElementSibling;
      } else {
        anchor = target;
      }
      moving.forEach(function (r) { tbody.insertBefore(r, anchor); });
      var moved = dragged;
      persist(moved);
    });
  }
})();
