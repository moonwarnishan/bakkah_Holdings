/* M1 Public site behaviour  -  wwwroot/js/public.js
   Works with bakkah.js (theme, language, drawer, modals). No inline handlers, no jQuery, no Bootstrap.
   Texts come from <script type="application/json" id="bk-i18n"> rendered by the layout (bilingual). */
(function () {
  'use strict';

  var i18n = {};
  try { var el = document.getElementById('bk-i18n'); if (el) i18n = JSON.parse(el.textContent || '{}'); } catch (e) { i18n = {}; }
  function t(key, fallback) { return (i18n && i18n[key]) || fallback || ''; }
  function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : String(s); return d.innerHTML; }
  function csrf() {
    var m = document.querySelector('meta[name="csrf-token"]');
    return m ? m.getAttribute('content') : '';
  }
  function ready(fn) { if (document.readyState !== 'loading') fn(); else document.addEventListener('DOMContentLoaded', fn); }

  // ---------- Toasts ----------
  function toast(message, kind) {
    var host = document.querySelector('.toast-host');
    if (!host) { host = document.createElement('div'); host.className = 'toast-host'; host.setAttribute('role', 'status'); host.setAttribute('aria-live', 'polite'); document.body.appendChild(host); }
    var n = document.createElement('div');
    n.className = 'toast ' + (kind || 'info');
    n.textContent = message;
    host.appendChild(n);
    setTimeout(function () { n.style.opacity = '0'; setTimeout(function () { n.remove(); }, 300); }, 3600);
  }
  window.BakkahPublic = { toast: toast };

  // ---------- Number / money display for the compare dialog ----------
  function money(v) {
    var n = Number(v);
    if (!isFinite(n)) return '';
    var txt = n.toLocaleString(i18n.locale || undefined, { maximumFractionDigits: 0 });
    var sym = i18n.currencySymbol || '';
    return i18n.symbolBefore === false ? txt + ' ' + sym : sym + txt;
  }

  // ---------- Favorites ----------
  function setFav(btn, on) {
    btn.classList.toggle('active', on);
    btn.setAttribute('aria-pressed', on ? 'true' : 'false');
    var icon = btn.querySelector('.bi');
    if (icon) { icon.classList.toggle('bi-heart-fill', on); icon.classList.toggle('bi-heart', !on); }
    btn.title = on ? t('favRemove', 'Remove from favourites') : t('favAdd', 'Save to favourites');
  }
  function toggleFavorite(btn) {
    var id = btn.getAttribute('data-property-id');
    if (!id) return;
    fetch('/api/property/toggle-favorite/' + encodeURIComponent(id), {
      method: 'POST', credentials: 'same-origin',
      headers: { 'RequestVerificationToken': csrf(), 'X-Requested-With': 'XMLHttpRequest' }
    }).then(function (r) {
      if (r.status === 401 || r.redirected) { location.href = '/Identity/Account/Login?returnUrl=' + encodeURIComponent(location.pathname + location.search); return null; }
      return r.json();
    }).then(function (d) {
      if (!d) return;
      if (d.success) {
        document.querySelectorAll('[data-fav][data-property-id="' + id + '"]').forEach(function (b) { setFav(b, !!d.isFavorited); });
        toast(d.isFavorited ? t('favAdded', 'Saved to your favourites') : t('favRemoved', 'Removed from your favourites'), 'success');
      } else toast(t('genericError', 'Something went wrong. Please try again.'), 'error');
    }).catch(function () { toast(t('genericError', 'Something went wrong. Please try again.'), 'error'); });
  }
  function loadFavoriteStates() {
    if (!document.body.hasAttribute('data-auth')) return;
    if (!document.querySelector('[data-fav]')) return;
    fetch('/api/property/favorites', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
      if (!d || !d.propertyIds) return;
      var ids = d.propertyIds.map(String);
      document.querySelectorAll('[data-fav]').forEach(function (b) { setFav(b, ids.indexOf(b.getAttribute('data-property-id')) >= 0); });
    }).catch(function () { /* decoration only */ });
  }

  // ---------- Share / copy ----------
  function shareProperty(btn) {
    var url = btn.getAttribute('data-url') || location.href;
    var title = btn.getAttribute('data-title') || document.title;
    if (url.charAt(0) === '/') url = location.origin + url;
    if (navigator.share) { navigator.share({ title: title, url: url }).catch(function () { }); return; }
    copyText(url);
  }
  function copyText(text) {
    var done = function () { toast(t('linkCopied', 'Link copied to clipboard'), 'success'); };
    if (navigator.clipboard && navigator.clipboard.writeText) { navigator.clipboard.writeText(text).then(done, function () { fallbackCopy(text); done(); }); }
    else { fallbackCopy(text); done(); }
  }
  function fallbackCopy(text) {
    var ta = document.createElement('textarea'); ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
    document.body.appendChild(ta); ta.select(); try { document.execCommand('copy'); } catch (e) { } ta.remove();
  }

  // ---------- Compare (max 4, kept in localStorage) ----------
  var CMP_KEY = 'bk-compare';
  function cmpList() { try { var l = JSON.parse(localStorage.getItem(CMP_KEY) || '[]'); return Array.isArray(l) ? l.slice(0, 4) : []; } catch (e) { return []; } }
  function cmpSave(l) { try { localStorage.setItem(CMP_KEY, JSON.stringify(l.slice(0, 4))); } catch (e) { } renderCompareBar(); }
  function cmpToggle(btn) {
    var id = parseInt(btn.getAttribute('data-property-id'), 10);
    if (!id) return;
    var l = cmpList();
    var idx = l.findIndex(function (p) { return p.id === id; });
    if (idx >= 0) l.splice(idx, 1);
    else {
      if (l.length >= 4) { toast(t('compareMax', 'You can compare up to 4 properties'), 'warning'); return; }
      l.push({ id: id, title: btn.getAttribute('data-title') || '', image: btn.getAttribute('data-image') || '' });
    }
    cmpSave(l);
  }
  function renderCompareBar() {
    var bar = document.getElementById('compareBar'); if (!bar) return;
    var l = cmpList();
    bar.classList.toggle('open', l.length > 0);
    var items = bar.querySelector('.compare-items');
    if (items) items.innerHTML = l.map(function (p) {
      return '<span class="compare-chip"><img src="' + esc(p.image) + '" alt="" width="28" height="28"><span>' + esc(p.title).slice(0, 28) + '</span>' +
        '<button type="button" data-cmp-remove="' + p.id + '" aria-label="' + esc(t('remove', 'Remove')) + '">&times;</button></span>';
    }).join('');
    var go = bar.querySelector('[data-cmp-open]'); if (go) go.disabled = l.length < 2;
    document.querySelectorAll('[data-compare]').forEach(function (b) {
      var on = l.some(function (p) { return p.id === parseInt(b.getAttribute('data-property-id'), 10); });
      b.classList.toggle('active', on); b.setAttribute('aria-pressed', on ? 'true' : 'false');
    });
  }
  function openCompare() {
    var l = cmpList();
    if (l.length < 2) { toast(t('compareMin', 'Select at least 2 properties to compare'), 'warning'); return; }
    var modal = document.getElementById('compareModal'); if (!modal) return;
    var body = modal.querySelector('.modal-body');
    body.innerHTML = '<p class="text-muted">' + esc(t('loading', 'Loading...')) + '</p>';
    if (window.Bakkah) window.Bakkah.openModal(modal);
    fetch('/api/property/compare?ids=' + encodeURIComponent(l.map(function (p) { return p.id; }).join(',')), { headers: { 'Accept': 'application/json' } })
      .then(function (r) { if (!r.ok) throw new Error(); return r.json(); })
      .then(function (d) {
        var list = (d && d.properties) || [];
        if (list.length < 2) { body.innerHTML = '<p class="text-muted">' + esc(t('compareGone', 'These listings are no longer available to compare.')) + '</p>'; return; }
        body.innerHTML = buildCompare(list);
      }).catch(function () { body.innerHTML = '<p class="text-danger">' + esc(t('genericError', 'Something went wrong. Please try again.')) + '</p>'; });
  }
  function buildCompare(list) {
    var rows = [
      ['cmpPrice', function (p) { return p.price > 0 ? money(p.price) + (p.pricePeriod ? ' / ' + esc(p.pricePeriod) : '') : '-'; }],
      ['cmpPurpose', function (p) { return esc(p.purpose); }],
      ['cmpStatus', function (p) { return esc(p.status); }],
      ['cmpType', function (p) { return esc(p.propertyType); }],
      ['cmpSize', function (p) { return p.size ? Number(p.size).toLocaleString(i18n.locale || undefined) + ' ' + esc(p.sizeUnit || '') : ''; }],
      ['cmpBeds', function (p) { return esc(p.bedrooms); }],
      ['cmpBaths', function (p) { return esc(p.bathrooms); }],
      ['cmpParking', function (p) { return esc(p.parking); }],
      ['cmpYear', function (p) { return esc(p.yearBuilt); }],
      ['cmpArea', function (p) { return esc([p.area, p.district].filter(Boolean).join(', ')); }],
      ['cmpAmenities', function (p) { return esc((p.amenities || []).join(', ')); }],
      ['cmpAgent', function (p) { return esc(p.agentName); }]
    ];
    var html = '<div class="table-wrap"><table class="cmp-table"><thead><tr><th></th>';
    list.forEach(function (p) {
      html += '<th class="cmp-head"><a href="' + esc(safeUrl(p.url)) + '"><img src="' + esc(p.image || '') + '" alt="" loading="lazy"><strong>' + esc(p.title) + '</strong></a></th>';
    });
    html += '</tr></thead><tbody>';
    rows.forEach(function (r) {
      var cells = list.map(r[1]);
      var diff = cells.some(function (c) { return c !== cells[0]; });
      html += '<tr class="' + (diff ? 'is-diff' : 'is-same') + '"><th scope="row">' + esc(t(r[0], r[0])) + '</th>' +
        cells.map(function (c) { return '<td>' + (c || '-') + '</td>'; }).join('') + '</tr>';
    });
    return html + '</tbody></table></div>';
  }
  function safeUrl(u) { return typeof u === 'string' && u.charAt(0) === '/' && u.charAt(1) !== '/' ? u : '#'; }

  // ---------- Hero slideshow ----------
  function initHero() {
    var wrap = document.querySelector('[data-hero-slides]'); if (!wrap) return;
    var slides = wrap.querySelectorAll('.hero-slide'); if (slides.length < 2) return;
    var interval = (parseInt(wrap.getAttribute('data-interval'), 10) || 6) * 1000, i = 0;
    var caption = document.querySelector('[data-hero-caption]');
    function show(n) {
      slides.forEach(function (s, k) { s.classList.toggle('active', k === n); });
      if (caption) {
        var c = slides[n].getAttribute('data-caption'), l = slides[n].getAttribute('data-link');
        caption.textContent = c || ''; caption.hidden = !c;
        if (caption.tagName === 'A') { if (l && l.charAt(0) === '/') caption.setAttribute('href', l); }
      }
    }
    if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    setInterval(function () { i = (i + 1) % slides.length; show(i); }, interval);
  }

  // ---------- Dependent selects (main type -> sub type) ----------
  function initTypeFilters() {
    document.querySelectorAll('[data-main-type]').forEach(function (main) {
      var sub = document.getElementById(main.getAttribute('data-main-type')); if (!sub) return;
      function sync() {
        var v = main.value, any = false;
        Array.prototype.forEach.call(sub.options, function (o) {
          if (!o.value) return;
          var ok = !v || o.getAttribute('data-main') === v;
          o.hidden = !ok; o.disabled = !ok;
          if (ok) any = true;
          if (!ok && o.selected) sub.value = '';
        });
        sub.disabled = !any;
      }
      main.addEventListener('change', sync); sync();
    });
  }

  // ---------- Gallery viewer ----------
  function initGallery() {
    var viewer = document.getElementById('photoViewer'), dataEl = document.getElementById('gallery-data');
    if (!viewer || !dataEl) return;
    var items = []; try { items = JSON.parse(dataEl.textContent || '[]'); } catch (e) { }
    if (!items.length) return;
    var cur = 0, img = viewer.querySelector('[data-viewer-img]'), cap = viewer.querySelector('[data-viewer-caption]'), cnt = viewer.querySelector('[data-viewer-count]');
    function show(n) {
      cur = (n + items.length) % items.length;
      img.src = items[cur].src; img.alt = items[cur].caption || '';
      cap.textContent = items[cur].caption || ''; cnt.textContent = (cur + 1) + ' / ' + items.length;
    }
    function open(n) { show(n); viewer.classList.add('open'); document.body.style.overflow = 'hidden'; viewer.focus(); }
    function close() { viewer.classList.remove('open'); document.body.style.overflow = ''; }
    document.addEventListener('click', function (e) {
      var tile = e.target.closest('[data-gallery-open]');
      if (tile) { open(parseInt(tile.getAttribute('data-gallery-open'), 10) || 0); return; }
      if (e.target.closest('[data-viewer-close]')) close();
      else if (e.target.closest('[data-viewer-prev]')) show(cur - 1);
      else if (e.target.closest('[data-viewer-next]')) show(cur + 1);
    });
    document.addEventListener('keydown', function (e) {
      if (!viewer.classList.contains('open')) return;
      if (e.key === 'Escape') close();
      else if (e.key === 'ArrowLeft') show(cur + (document.dir === 'rtl' ? 1 : -1));
      else if (e.key === 'ArrowRight') show(cur + (document.dir === 'rtl' ? -1 : 1));
    });
  }

  // ---------- Mortgage calculator ----------
  function initMortgage() {
    var form = document.getElementById('mortgageForm'); if (!form) return;
    var out = document.getElementById('mortgageResult');
    function calc() {
      var price = parseFloat(form.price.value) || 0, down = parseFloat(form.down.value) || 0;
      var rate = parseFloat(form.rate.value) || 0, years = parseFloat(form.years.value) || 0;
      var loan = Math.max(price - down, 0), n = years * 12, r = rate / 100 / 12, m;
      if (loan <= 0 || n <= 0) m = 0; else if (r === 0) m = loan / n; else m = loan * r * Math.pow(1 + r, n) / (Math.pow(1 + r, n) - 1);
      out.querySelector('[data-m-monthly]').textContent = money(m);
      out.querySelector('[data-m-total]').textContent = money(m * n);
      out.querySelector('[data-m-interest]').textContent = money(Math.max(m * n - loan, 0));
    }
    form.addEventListener('input', calc);
    form.addEventListener('submit', function (e) { e.preventDefault(); calc(); });
    calc();
  }

  // ---------- Newsletter ----------
  function initNewsletter() {
    document.querySelectorAll('[data-newsletter]').forEach(function (form) {
      var input = form.querySelector('input[type=email]'), status = form.querySelector('[data-newsletter-status]'), btn = form.querySelector('button');
      form.addEventListener('submit', function (e) {
        e.preventDefault();
        if (!input.value.trim() || !input.checkValidity()) { status.textContent = t('emailInvalid', 'Please enter a valid email address.'); input.focus(); return; }
        btn.disabled = true;
        fetch('/api/NewsletterApi/subscribe', {
          method: 'POST', headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ email: input.value.trim(), source: form.getAttribute('data-source') || 'site' })
        }).then(function (r) { return r.status === 429 ? { success: false, limited: true } : r.json(); })
          .then(function (d) {
            status.textContent = d.success ? t('subscribed', 'Thank you for subscribing.') : (d.limited ? t('tooMany', 'Too many attempts. Please try again later.') : t('subscribeFailed', 'We could not subscribe this address. It may already be subscribed.'));
            if (d.success) input.value = '';
          }).catch(function () { status.textContent = t('genericError', 'Something went wrong. Please try again.'); })
          .then(function () { btn.disabled = false; });
      });
    });
  }

  // ---------- AJAX forms (property inquiry) ----------
  function initAjaxForms() {
    document.querySelectorAll('form[data-ajax-form]').forEach(function (form) {
      var status = form.querySelector('[data-form-status]');
      form.addEventListener('submit', function (e) {
        if (!form.checkValidity()) return; // native messages
        e.preventDefault();
        var btn = form.querySelector('[type=submit]'); if (btn) btn.disabled = true;
        fetch(form.getAttribute('action'), { method: 'POST', body: new FormData(form), headers: { 'X-Requested-With': 'XMLHttpRequest' }, credentials: 'same-origin' })
          .then(function (r) { if (r.status === 429) return { success: false, message: t('tooMany', 'Too many attempts. Please try again later.') }; return r.json(); })
          .then(function (d) {
            if (status) { status.textContent = d.message || ''; status.className = 'form-hint ' + (d.success ? 'text-success' : 'text-danger'); }
            if (d.success) form.reset();
          }).catch(function () { if (status) { status.textContent = t('genericError', 'Something went wrong. Please try again.'); status.className = 'form-hint text-danger'; } })
          .then(function () { if (btn) btn.disabled = false; });
      });
    });
  }

  // ---------- Scroll reveal ----------
  function initReveal() {
    if (!('IntersectionObserver' in window) || (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches)) return;
    var els = document.querySelectorAll('[data-reveal]'); if (!els.length) return;
    document.documentElement.classList.add('js-reveal');
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (en) { if (en.isIntersecting) { en.target.classList.add('in'); io.unobserve(en.target); } });
    }, { rootMargin: '0px 0px -8% 0px' });
    els.forEach(function (n) { io.observe(n); });
    setTimeout(function () { els.forEach(function (n) { n.classList.add('in'); }); }, 4000); // safety net
  }

  // ---------- Events ----------
  document.addEventListener('click', function (e) {
    var fav = e.target.closest('[data-fav]');
    if (fav) { e.preventDefault(); toggleFavorite(fav); return; }
    var cmp = e.target.closest('[data-compare]');
    if (cmp) { e.preventDefault(); cmpToggle(cmp); return; }
    var rm = e.target.closest('[data-cmp-remove]');
    if (rm) { var id = parseInt(rm.getAttribute('data-cmp-remove'), 10); cmpSave(cmpList().filter(function (p) { return p.id !== id; })); return; }
    if (e.target.closest('[data-cmp-open]')) { openCompare(); return; }
    if (e.target.closest('[data-cmp-clear]')) { cmpSave([]); return; }
    var sh = e.target.closest('[data-share]');
    if (sh) { e.preventDefault(); shareProperty(sh); return; }
    var cp = e.target.closest('[data-copy-link]');
    if (cp) { e.preventDefault(); copyText(location.href); return; }
    if (e.target.closest('[data-print]')) { e.preventDefault(); window.print(); return; }
    var ft = e.target.closest('[data-filter-toggle]');
    if (ft) {
      var card = document.getElementById(ft.getAttribute('data-filter-toggle'));
      if (card) { var c = card.getAttribute('data-collapsed') === 'true'; card.setAttribute('data-collapsed', c ? 'false' : 'true'); ft.setAttribute('aria-expanded', c ? 'true' : 'false'); }
      return;
    }
    if (e.target.closest('[data-history-back]')) { e.preventDefault(); if (history.length > 1) history.back(); else location.href = '/'; return; }
    var sw = e.target.closest('[data-sort-select]');
    if (sw) return;
  });
  document.addEventListener('change', function (e) {
    var s = e.target.closest('[data-auto-submit]');
    if (s && s.form) s.form.submit();
    if (e.target.id === 'cmpOnlyDiff') { var tb = document.querySelector('.cmp-table'); if (tb) tb.classList.toggle('only-diff', e.target.checked); }
  });

  ready(function () {
    initHero(); initTypeFilters(); initGallery(); initMortgage(); initNewsletter(); initAjaxForms(); initReveal();
    renderCompareBar(); loadFavoriteStates();
  });
})();
