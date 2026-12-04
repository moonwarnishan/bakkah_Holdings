/* LM2 Lead Kanban board: drag and drop, keyboard moves, per-card "move to" select, lost-reason dialog, load more.
   External file (CSP safe). Hooks are data-* attributes; server rendered HTML is only inserted from our own JSON endpoint.
   Keyboard: focus a card, Space or Enter picks it up, Left/Right choose the target column, Space or Enter drops, Escape cancels. */
(function () {
  'use strict';

  var root = document.querySelector('[data-lead-board]');
  if (!root) { return; }

  var moveUrl = root.getAttribute('data-move-url');
  var columnUrl = root.getAttribute('data-column-url');
  var filter = root.getAttribute('data-filter') || '';
  var perColumn = parseInt(root.getAttribute('data-per-column') || '30', 10);
  var canMove = root.getAttribute('data-can-move') === 'true';
  var status = root.querySelector('[data-board-status]');
  var lostModal = document.getElementById('leadLostModal');
  var lostSelect = lostModal ? lostModal.querySelector('[data-lost-reason]') : null;
  var lostNote = lostModal ? lostModal.querySelector('[data-lost-note]') : null;
  var lostError = lostModal ? lostModal.querySelector('[data-lost-error]') : null;
  var lostConfirm = lostModal ? lostModal.querySelector('[data-lost-confirm]') : null;

  var dragged = null;     // card being dragged with the mouse
  var picked = null;      // card picked up with the keyboard
  var pickedTarget = null; // column currently chosen for the picked card
  var pending = null;     // move waiting for the lost-reason dialog

  function msg(name, a, b) {
    var t = root.getAttribute('data-msg-' + name) || '';
    return t.replace('{0}', a === undefined ? '' : a).replace('{1}', b === undefined ? '' : b);
  }

  function digits(n) {
    var s = String(n);
    if ((document.documentElement.lang || '').indexOf('bn') !== 0) { return s; }
    var map = ['০', '১', '২', '৩', '৪', '৫', '৬', '৭', '৮', '৯'];
    return s.replace(/[0-9]/g, function (d) { return map[+d]; });
  }

  function announce(text, isError) {
    if (!status) { return; }
    status.textContent = text;
    status.classList.toggle('lead-overdue', !!isError);
  }

  function token() {
    var el = document.querySelector('input[name="__RequestVerificationToken"]');
    return el ? el.value : '';
  }

  function columns() { return Array.prototype.slice.call(root.querySelectorAll('.lead-col')); }
  function listOf(col) { return col.querySelector('.lead-cards'); }
  function colOfCard(card) { return card.closest('.lead-col'); }

  function bumpCount(col, delta) {
    var total = parseInt(col.getAttribute('data-total') || '0', 10) + delta;
    if (total < 0) { total = 0; }
    col.setAttribute('data-total', String(total));
    var el = col.querySelector('.lead-col-count');
    if (el) { el.textContent = digits(total); }
    var empty = col.querySelector('.lead-col-empty');
    var list = listOf(col);
    if (empty && list) { empty.hidden = list.children.length > 0; }
  }

  function clearMarks() {
    columns().forEach(function (c) { c.classList.remove('is-over', 'is-target'); });
  }

  function syncSelect(card, col) {
    var sel = card.querySelector('.lead-card-move');
    if (sel) { sel.value = col.getAttribute('data-stage-id'); }
  }

  function post(card, col, lostReasonId, note) {
    var body = new URLSearchParams();
    body.set('leadId', card.getAttribute('data-lead-id'));
    body.set('stageId', col.getAttribute('data-stage-id'));
    if (lostReasonId) { body.set('lostReasonId', lostReasonId); }
    if (note) { body.set('note', note); }
    body.set('__RequestVerificationToken', token());
    card.setAttribute('aria-busy', 'true');
    return fetch(moveUrl, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'RequestVerificationToken': token(), 'X-Requested-With': 'XMLHttpRequest', 'Accept': 'application/json' },
      body: body
    }).then(function (r) {
      return r.json().catch(function () { return { ok: false, error: msg('error') }; });
    }).catch(function () {
      return { ok: false, error: msg('error') };
    }).then(function (data) {
      card.removeAttribute('aria-busy');
      return data;
    });
  }

  function place(card, col) {
    var from = colOfCard(card);
    var list = listOf(col);
    if (!list) { return; }
    list.insertBefore(card, list.firstChild);
    card.setAttribute('data-stage-id', col.getAttribute('data-stage-id'));
    syncSelect(card, col);
    if (from && from !== col) { bumpCount(from, -1); }
    bumpCount(col, 1);
  }

  function requestMove(card, col) {
    if (!canMove || !card || !col) { return; }
    var from = colOfCard(card);
    if (from === col) { syncSelect(card, col); return; }
    var name = card.getAttribute('data-lead-name') || '';
    var stageName = col.getAttribute('data-stage-name') || '';
    // Lost stage (type 2): the reason is mandatory, ask first. The card only moves after the server accepts.
    if (col.getAttribute('data-stage-type') === '2' && lostModal && lostSelect) {
      pending = { card: card, col: col, from: from };
      lostSelect.value = '';
      if (lostNote) { lostNote.value = ''; }
      if (lostError) { lostError.hidden = true; }
      openModal(lostModal);
      lostSelect.focus();
      return;
    }
    doMove(card, col, null, null, name, stageName);
  }

  function doMove(card, col, reasonId, note, name, stageName) {
    announce(msg('moving'));
    post(card, col, reasonId, note).then(function (data) {
      if (data && data.ok) {
        place(card, col);
        announce(msg('moved', name, stageName));
        card.focus();
      } else {
        syncSelect(card, colOfCard(card));
        announce((data && data.error) || msg('error'), true);
      }
    });
  }

  function openModal(el) {
    if (window.Bakkah && typeof window.Bakkah.openModal === 'function') { window.Bakkah.openModal(el); }
    else { el.classList.add('open'); }
  }
  function closeModal(el) {
    if (window.Bakkah && typeof window.Bakkah.closeModal === 'function') { window.Bakkah.closeModal(el); }
    else { el.classList.remove('open'); }
  }

  function cancelPending() {
    if (pending) { syncSelect(pending.card, pending.from); pending = null; }
  }

  if (lostModal) {
    if (lostConfirm) {
      lostConfirm.addEventListener('click', function () {
        if (!pending) { closeModal(lostModal); return; }
        if (!lostSelect || !lostSelect.value) {
          if (lostError) { lostError.hidden = false; }
          lostSelect && lostSelect.focus();
          return;
        }
        var p = pending;
        pending = null;
        closeModal(lostModal);
        doMove(p.card, p.col, lostSelect.value, lostNote ? lostNote.value.trim() : '',
          p.card.getAttribute('data-lead-name') || '', p.col.getAttribute('data-stage-name') || '');
      });
    }
    // Any other way of closing the dialog (cancel button, backdrop, Escape) cancels the move.
    new MutationObserver(function () {
      if (!lostModal.classList.contains('open')) { cancelPending(); }
    }).observe(lostModal, { attributes: true, attributeFilter: ['class'] });
  }

  // ---- mouse drag and drop ----
  root.addEventListener('dragstart', function (e) {
    var card = e.target.closest ? e.target.closest('.lead-card') : null;
    if (!card || !canMove) { return; }
    dragged = card;
    card.classList.add('is-dragging');
    if (e.dataTransfer) {
      e.dataTransfer.effectAllowed = 'move';
      try { e.dataTransfer.setData('text/plain', card.getAttribute('data-lead-id') || ''); } catch (err) { /* old browsers */ }
    }
  });

  root.addEventListener('dragend', function () {
    if (dragged) { dragged.classList.remove('is-dragging'); }
    dragged = null;
    clearMarks();
  });

  root.addEventListener('dragover', function (e) {
    if (!dragged) { return; }
    var col = e.target.closest ? e.target.closest('.lead-col') : null;
    if (!col) { return; }
    e.preventDefault();
    if (e.dataTransfer) { e.dataTransfer.dropEffect = 'move'; }
    clearMarks();
    col.classList.add('is-over');
  });

  root.addEventListener('drop', function (e) {
    if (!dragged) { return; }
    var col = e.target.closest ? e.target.closest('.lead-col') : null;
    if (!col) { return; }
    e.preventDefault();
    var card = dragged;
    dragged = null;
    card.classList.remove('is-dragging');
    clearMarks();
    requestMove(card, col);
  });

  // ---- keyboard ----
  function setPicked(card) {
    if (picked) { picked.classList.remove('is-picked'); picked.removeAttribute('aria-grabbed'); }
    picked = card;
    pickedTarget = card ? colOfCard(card) : null;
    clearMarks();
    if (card) {
      card.classList.add('is-picked');
      card.setAttribute('aria-grabbed', 'true');
      pickedTarget.classList.add('is-target');
    }
  }

  root.addEventListener('keydown', function (e) {
    var card = e.target.closest ? e.target.closest('.lead-card') : null;
    if (!canMove) { return; }
    // Only react when the card itself has focus (links, buttons and the select keep their own keys).
    if (card && e.target === card && !picked && (e.key === ' ' || e.key === 'Enter')) {
      e.preventDefault();
      setPicked(card);
      announce(msg('picked', card.getAttribute('data-lead-name') || ''));
      return;
    }
    if (!picked) { return; }
    var cols = columns();
    var idx = cols.indexOf(pickedTarget);
    if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
      e.preventDefault();
      var rtl = getComputedStyle(root).direction === 'rtl';
      var step = (e.key === 'ArrowRight') !== rtl ? 1 : -1;
      var next = cols[idx + step];
      if (next) {
        pickedTarget.classList.remove('is-target');
        pickedTarget = next;
        pickedTarget.classList.add('is-target');
        announce(msg('target', pickedTarget.getAttribute('data-stage-name') || ''));
      }
    } else if (e.key === ' ' || e.key === 'Enter') {
      e.preventDefault();
      var c = picked;
      var target = pickedTarget;
      setPicked(null);
      requestMove(c, target);
    } else if (e.key === 'Escape') {
      var cancelled = picked;
      setPicked(null);
      if (cancelled) { cancelled.focus(); }
      announce(msg('cancelled'));
    }
  });

  root.addEventListener('focusout', function (e) {
    if (picked && e.target === picked && !root.contains(e.relatedTarget)) { setPicked(null); }
  });

  // ---- per-card "move to" select (touch and screen readers) ----
  root.addEventListener('change', function (e) {
    var sel = e.target.closest ? e.target.closest('.lead-card-move') : null;
    if (!sel) { return; }
    var card = sel.closest('.lead-card');
    var col = root.querySelector('.lead-col[data-stage-id="' + sel.value + '"]');
    if (card && col) { requestMove(card, col); }
  });

  // ---- load more ----
  root.addEventListener('click', function (e) {
    var btn = e.target.closest ? e.target.closest('[data-col-more]') : null;
    if (!btn) { return; }
    var col = btn.closest('.lead-col');
    var list = listOf(col);
    var skip = list.querySelectorAll('.lead-card').length;
    btn.disabled = true;
    var url = columnUrl + (columnUrl.indexOf('?') >= 0 ? '&' : '?') + (filter ? filter + '&' : '') +
      'stageId=' + encodeURIComponent(col.getAttribute('data-stage-id')) + '&skip=' + skip + '&take=' + perColumn;
    fetch(url, { credentials: 'same-origin', headers: { 'Accept': 'application/json', 'X-Requested-With': 'XMLHttpRequest' } })
      .then(function (r) { return r.json(); })
      .then(function (data) {
        btn.disabled = false;
        if (!data || !data.ok) { announce(msg('error'), true); return; }
        // The HTML is rendered and encoded by the server (LeadBoard/_LeadCards partial).
        list.insertAdjacentHTML('beforeend', data.html || '');
        col.setAttribute('data-total', String(data.total));
        var count = col.querySelector('.lead-col-count');
        if (count) { count.textContent = digits(data.total); }
        if (list.querySelectorAll('.lead-card').length >= data.total) { btn.hidden = true; }
        if (!canMove) { list.querySelectorAll('.lead-card').forEach(function (c) { c.removeAttribute('draggable'); }); }
      })
      .catch(function () { btn.disabled = false; announce(msg('error'), true); });
  });
})();
