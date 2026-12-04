/* Bakkah design system behaviour  -  wwwroot/js/bakkah.js
   No inline handlers: everything is wired through data attributes so it works under a strict CSP.
   Features: theme toggle (cookie + localStorage), language switch links, header shrink, expandable bio,
   mobile drawer, dashboard sidebar toggle, modals, tabs. Plain ES2017, no dependencies. */
(function () {
  'use strict';

  var THEME_KEY = 'bk-theme';
  var root = document.documentElement;

  // ---------- Theme ----------
  function systemPrefersDark() {
    return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
  }
  function storedTheme() {
    try { var t = localStorage.getItem(THEME_KEY); if (t === 'light' || t === 'dark') return t; } catch (e) { /* storage blocked */ }
    var m = document.cookie.match(/(?:^|;\s*)bk-theme=(light|dark)/);
    return m ? m[1] : null;
  }
  function applyTheme(theme) {
    if (theme === 'light' || theme === 'dark') root.setAttribute('data-theme', theme);
    else root.removeAttribute('data-theme');
    document.querySelectorAll('[data-theme-toggle]').forEach(function (btn) {
      var dark = currentTheme() === 'dark';
      btn.setAttribute('aria-pressed', dark ? 'true' : 'false');
    });
  }
  function currentTheme() {
    var t = root.getAttribute('data-theme');
    return t || (systemPrefersDark() ? 'dark' : 'light');
  }
  function persistTheme(theme) {
    try { localStorage.setItem(THEME_KEY, theme); } catch (e) { /* ignore */ }
    var secure = location.protocol === 'https:' ? ';Secure' : '';
    document.cookie = THEME_KEY + '=' + theme + ';path=/;max-age=31536000;SameSite=Lax' + secure;
  }
  // Apply as early as possible (the layout also calls this inline-free via the script in <head> with nonce)
  var initial = storedTheme();
  if (initial) applyTheme(initial);

  document.addEventListener('click', function (e) {
    var toggle = e.target.closest('[data-theme-toggle]');
    if (toggle) {
      var next = currentTheme() === 'dark' ? 'light' : 'dark';
      applyTheme(next);
      persistTheme(next);
      return;
    }

    // Language links keep the current page: <a data-lang-switch="bn">
    var lang = e.target.closest('[data-lang-switch]');
    if (lang) {
      e.preventDefault();
      var url = '/Localization/Set?culture=' + encodeURIComponent(lang.getAttribute('data-lang-switch')) +
        '&returnUrl=' + encodeURIComponent(location.pathname + location.search);
      location.href = url;
      return;
    }

    // Expandable bio
    var bioBtn = e.target.closest('[data-bio-toggle]');
    if (bioBtn) {
      var bio = document.getElementById(bioBtn.getAttribute('data-bio-toggle')) || bioBtn.previousElementSibling;
      if (bio) {
        var expanded = bio.classList.toggle('expanded');
        bioBtn.setAttribute('aria-expanded', expanded ? 'true' : 'false');
        var more = bioBtn.getAttribute('data-more'), less = bioBtn.getAttribute('data-less');
        if (more && less) bioBtn.textContent = expanded ? less : more;
      }
      return;
    }

    // Mobile drawer
    var open = e.target.closest('[data-drawer-open]');
    if (open) { setDrawer(true); return; }
    if (e.target.closest('[data-drawer-close]') || e.target.classList.contains('drawer-backdrop')) { setDrawer(false); return; }

    // Dashboard sidebar
    if (e.target.closest('[data-dash-toggle]')) { setSidebar(true); return; }
    if (e.target.classList.contains('dash-backdrop') || e.target.closest('[data-dash-close]')) { setSidebar(false); return; }

    // Modals
    var mo = e.target.closest('[data-modal-open]');
    if (mo) { var m = document.getElementById(mo.getAttribute('data-modal-open')); if (m) openModal(m); return; }
    if (e.target.closest('[data-modal-close]') || e.target.classList.contains('modal-backdrop')) {
      var host = e.target.closest('.modal'); if (host) closeModal(host); return;
    }

    // Tabs: <button class="tab" data-tab="panelId">
    var tab = e.target.closest('[data-tab]');
    if (tab) {
      var tabs = tab.closest('.tabs');
      if (tabs) tabs.querySelectorAll('[data-tab]').forEach(function (t) {
        var active = t === tab;
        t.classList.toggle('active', active);
        t.setAttribute('aria-selected', active ? 'true' : 'false');
        var panel = document.getElementById(t.getAttribute('data-tab'));
        if (panel) panel.hidden = !active;
      });
    }
  });

  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') {
      document.querySelectorAll('.modal.open').forEach(closeModal);
      setDrawer(false);
      setSidebar(false);
    }
  });

  // ---------- Header shrink ----------
  var header = document.querySelector('.site-header');
  if (header) {
    var ticking = false;
    var onScroll = function () {
      if (ticking) return;
      ticking = true;
      window.requestAnimationFrame(function () {
        header.classList.toggle('is-shrunk', window.scrollY > 24);
        ticking = false;
      });
    };
    window.addEventListener('scroll', onScroll, { passive: true });
    onScroll();
  }

  // ---------- Mobile drawer / sidebar / modal helpers ----------
  function setDrawer(open) {
    var d = document.querySelector('.mobile-drawer'), b = document.querySelector('.drawer-backdrop');
    if (d) d.classList.toggle('open', open);
    if (b) b.classList.toggle('open', open);
    document.body.style.overflow = open ? 'hidden' : '';
  }
  function setSidebar(open) {
    var s = document.querySelector('.dash-sidebar'), b = document.querySelector('.dash-backdrop');
    if (s) s.classList.toggle('open', open);
    if (b) b.classList.toggle('open', open);
  }
  var lastFocus = null;
  function openModal(m) {
    lastFocus = document.activeElement;
    m.classList.add('open');
    document.body.classList.add('modal-open');
    var f = m.querySelector('input,select,textarea,button:not([data-modal-close])');
    if (f) f.focus();
  }
  function closeModal(m) {
    m.classList.remove('open');
    if (!document.querySelector('.modal.open')) document.body.classList.remove('modal-open');
    if (lastFocus && lastFocus.focus) lastFocus.focus();
  }
  window.Bakkah = { openModal: openModal, closeModal: closeModal, setTheme: function (t) { applyTheme(t); persistTheme(t); } };

  // Hide "read more" toggles for bios that are short enough to show fully
  document.querySelectorAll('[data-bio-toggle]').forEach(function (btn) {
    var bio = document.getElementById(btn.getAttribute('data-bio-toggle')) || btn.previousElementSibling;
    if (bio && bio.scrollHeight <= bio.clientHeight + 2) btn.hidden = true;
  });
})();
