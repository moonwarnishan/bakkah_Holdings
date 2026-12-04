/* Dashboards (admin / agent / user) behaviour - module M2. Plain ES2017, no inline handlers (CSP safe).
   Works next to bakkah.js (theme toggle, language switch, sidebar drawer, modals). */
(function () {
  'use strict';

  var LS_GROUPS = 'bk.dash.groups';
  var SS_SCROLL = 'bk.dash.scroll';

  function readJson(key) {
    try { return JSON.parse(localStorage.getItem(key) || '{}') || {}; } catch (e) { return {}; }
  }

  // ---------- Sidebar groups: remember which are collapsed; the group with the active page is always open ----------
  function initGroups() {
    var state = readJson(LS_GROUPS);
    document.querySelectorAll('.dash-group[data-dash-group]').forEach(function (g) {
      var key = g.getAttribute('data-dash-group');
      var hasActive = g.getAttribute('data-has-active') === '1';
      if (hasActive) g.open = true;
      else if (Object.prototype.hasOwnProperty.call(state, key)) g.open = !!state[key];
      else g.open = true;
      g.addEventListener('toggle', function () {
        var s = readJson(LS_GROUPS);
        s[key] = g.open;
        try { localStorage.setItem(LS_GROUPS, JSON.stringify(s)); } catch (e) { }
      });
    });
  }

  // ---------- Sidebar scroll position survives navigation ----------
  function initSidebarScroll() {
    var nav = document.getElementById('dashNav');
    if (!nav) return;
    var scroller = nav.closest('.dash-sidebar') || nav;
    try {
      var saved = sessionStorage.getItem(SS_SCROLL);
      if (saved !== null) scroller.scrollTop = parseInt(saved, 10) || 0;
    } catch (e) { }
    var active = nav.querySelector('.dash-sidebar-link.active');
    if (active) {
      var a = active.getBoundingClientRect(), n = scroller.getBoundingClientRect();
      if (a.top < n.top || a.bottom > n.bottom) scroller.scrollTop += a.top - n.top - n.height / 3;
    }
    function save() { try { sessionStorage.setItem(SS_SCROLL, String(scroller.scrollTop)); } catch (e) { } }
    var t;
    scroller.addEventListener('scroll', function () { clearTimeout(t); t = setTimeout(save, 80); }, { passive: true });
    nav.addEventListener('click', save, true);
    window.addEventListener('pagehide', save);
  }

  // ---------- User menu (<details>): close on outside click / Escape ----------
  function initUserMenu() {
    document.addEventListener('click', function (e) {
      document.querySelectorAll('details.dash-user[open]').forEach(function (d) {
        if (!d.contains(e.target)) d.removeAttribute('open');
      });
    });
    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') return;
      document.querySelectorAll('details.dash-user[open]').forEach(function (d) { d.removeAttribute('open'); });
    });
  }

  // ---------- Hooks that used to live in the public site script ----------
  function initHooks() {
    document.addEventListener('submit', function (e) {
      var msg = e.target.getAttribute && e.target.getAttribute('data-confirm');
      if (msg && !window.confirm(msg)) e.preventDefault();
    });
    document.addEventListener('click', function (e) {
      var btn = e.target.closest('[data-confirm]');
      if (btn && btn.tagName !== 'FORM') {
        var msg = btn.getAttribute('data-confirm');
        if (msg && !window.confirm(msg)) { e.preventDefault(); return; }
      }
      var open = e.target.closest('[data-open-url]');
      if (open) {
        var url = open.getAttribute('data-open-url');
        if (url && /^(\/(?!\/)|https?:\/\/)/i.test(url)) { e.preventDefault(); window.open(url, '_blank', 'noopener'); }
      }
      var dismiss = e.target.closest('[data-dash-dismiss]');
      if (dismiss) {
        var box = dismiss.closest('.alert');
        if (box) box.remove();
      }
      var pw = e.target.closest('[data-toggle-password], .toggle-password');
      if (pw) {
        var id = pw.getAttribute('data-toggle-password');
        var input = id ? document.getElementById(id) : null;
        if (!input) {
          var grp = pw.closest('.input-group, .input-icon');
          input = grp ? grp.querySelector('input[type="password"], input[type="text"]') : null;
        }
        if (input) {
          var icon = pw.querySelector('i');
          var show = input.type === 'password';
          input.type = show ? 'text' : 'password';
          if (icon) { icon.classList.toggle('bi-eye', !show); icon.classList.toggle('bi-eye-slash', show); }
        }
      }
    });
    document.addEventListener('change', function (e) {
      var el = e.target.closest('[data-submit-on-change]');
      if (el && el.form) { if (typeof el.form.requestSubmit === 'function') el.form.requestSubmit(); else el.form.submit(); }
    });
  }

  // ---------- Broken images fall back to a placeholder ----------
  var FALLBACKS = [
    [/\/images\/(agents|profiles|testimonials)\//i, '/images/agent-placeholder.jpg'],
    [/\/images\/blogs?\//i, '/images/blog-placeholder.jpg'],
    [/\/images\/projects?\//i, '/images/project-placeholder.jpg'],
    [/\/images\/(properties|areas|cities|sliders|pages|hero)\//i, '/images/property-placeholder.jpg']
  ];
  function fallback(img) {
    if (!img || img.tagName !== 'IMG' || img.dataset.fallbackApplied) return;
    var src = img.getAttribute('src') || '';
    for (var i = 0; i < FALLBACKS.length; i++) {
      if (FALLBACKS[i][0].test(src) && src !== FALLBACKS[i][1]) { img.dataset.fallbackApplied = '1'; img.src = FALLBACKS[i][1]; return; }
    }
  }
  document.addEventListener('error', function (e) { fallback(e.target); }, true);

  // ---------- Wide tables get an edge hint when they scroll ----------
  function markScrollableTables() {
    document.querySelectorAll('.table-responsive, .table-wrap').forEach(function (el) {
      el.classList.toggle('has-h-scroll', el.scrollWidth > el.clientWidth + 1);
    });
  }

  window.BakkahCurrencySymbol = document.body.getAttribute('data-currency-symbol') || '';

  // ---------- Toasts (safe: text only) ----------
  window.showToast = function (message, type) {
    var host = document.getElementById('toastContainer');
    if (!host) { host = document.createElement('div'); host.id = 'toastContainer'; host.className = 'toast-host'; document.body.appendChild(host); }
    var t = document.createElement('div');
    t.className = 'toast toast-' + (type === 'error' || type === 'danger' ? 'danger' : type === 'warning' ? 'warning' : 'success');
    t.setAttribute('role', 'status');
    t.textContent = String(message == null ? '' : message);
    host.appendChild(t);
    setTimeout(function () { t.remove(); }, 4000);
  };

  // ---------- Email verification reminder ----------
  function initVerifyReminder() {
    var modal = document.getElementById('verifyEmailReminderModal');
    if (!modal) return;
    var B = window.Bakkah;
    if (B && B.openModal) B.openModal(modal);
    document.querySelectorAll('[data-verify-open]').forEach(function (b) {
      b.addEventListener('click', function () { if (B && B.openModal) B.openModal(modal); });
    });
    var send = document.getElementById('sendVerifyReminderBtn');
    var msg = document.getElementById('verifyReminderMsg');
    if (!send || !msg) return;
    send.addEventListener('click', function () {
      send.disabled = true;
      msg.hidden = true;
      var tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
      var token = tokenInput ? tokenInput.value : '';
      fetch('/Account/SendVerificationReminder', { method: 'POST', headers: { 'RequestVerificationToken': token }, credentials: 'same-origin' })
        .then(function (r) { return r.json(); })
        .then(function (data) {
          msg.textContent = data && data.message ? data.message : '';
          msg.className = 'alert ' + (data && data.success ? 'alert-success' : 'alert-danger');
          if (data && data.success) send.hidden = true;
        })
        .catch(function () {
          msg.textContent = send.getAttribute('data-error') || '';
          msg.className = 'alert alert-danger';
        })
        .then(function () { msg.hidden = false; send.disabled = false; });
    });
  }

  function init() {
    initGroups();
    initSidebarScroll();
    initUserMenu();
    initHooks();
    initVerifyReminder();
    markScrollableTables();
    window.addEventListener('resize', markScrollableTables);
    Array.prototype.forEach.call(document.images, function (img) {
      if (img.complete && img.naturalWidth === 0 && img.getAttribute('src')) fallback(img);
    });
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init); else init();
})();
