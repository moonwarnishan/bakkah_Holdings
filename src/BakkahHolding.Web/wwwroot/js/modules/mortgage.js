/* Mortgage calculator popup (partial Views/Shared/_MortgageModal.cshtml).
   Currency symbol, symbol position, digit grouping, unit words and language digits are read from data-* attributes that the
   partial renders from the site settings, so nothing about the currency is hardcoded here. */
(function () {
  'use strict';
  var modal = document.getElementById('mortgageModal');
  if (!modal) return;

  var cfg = modal.dataset;
  var symbol = cfg.symbol || '';
  var symbolBefore = cfg.symbolBefore !== 'false';
  var lakhCrore = cfg.grouping !== 'international';
  var bangla = cfg.lang === 'bn';
  var BN = '০১২৩৪৫৬৭৮৯';
  var TAX_RATE = 0.01;        // estimated property tax per year, share of price
  var INSURANCE_RATE = 0.004; // estimated insurance per year, share of price

  function $(id) { return document.getElementById(id); }
  var price = $('mcPrice'), priceRange = $('mcPriceRange'), down = $('mcDown'), rate = $('mcRate'), rateRange = $('mcRateRange');
  var state = { price: +cfg.defaultPrice || 5000000, downPct: 20, rate: 9, years: 20 };
  var CURRENCY_KEYS = { monthly: 1, pi: 1, tax: 1, ins: 1, loan: 1, loanShort: 1, interest: 1, total: 1 };

  function digits(s) {
    if (!bangla) return s;
    return String(s).replace(/[0-9]/g, function (d) { return BN.charAt(+d); });
  }
  function latinDigits(s) {
    return String(s).replace(/[০-৯]/g, function (d) { return String(BN.indexOf(d)); });
  }
  function money(n) {
    return digits(Math.round(n).toLocaleString(lakhCrore ? 'en-IN' : 'en-US'));
  }
  function cur(text) {
    if (!symbol) return text;
    return symbolBefore ? symbol + (symbol.length > 1 ? ' ' : '') + text : text + ' ' + symbol;
  }
  function trim(v, d) { return digits(String(parseFloat(v.toFixed(d)))); }
  function words(n) {
    if (lakhCrore) {
      if (n >= 10000000) return trim(n / 10000000, 2) + ' ' + cfg.unitCrore;
      if (n >= 100000) return trim(n / 100000, 1) + ' ' + cfg.unitLakh;
    } else {
      if (n >= 1000000) return trim(n / 1000000, 2) + ' ' + cfg.unitMillion;
      if (n >= 1000) return trim(n / 1000, 1) + ' ' + cfg.unitThousand;
    }
    return money(n);
  }
  function num(el) { return parseFloat(latinDigits(el.value).replace(/[^\d.]/g, '')) || 0; }
  function out(key, text) {
    var value = CURRENCY_KEYS[key] ? cur(text) : text;
    modal.querySelectorAll('[data-mc-out="' + key + '"]').forEach(function (e) { e.textContent = value; });
  }
  function fill(range) {
    var p = (range.value - range.min) / (range.max - range.min) * 100;
    range.style.setProperty('--fill', Math.max(0, Math.min(100, p)) + '%');
  }

  function render() {
    var principal = Math.max(0, state.price * (1 - state.downPct / 100));
    var r = state.rate / 100 / 12, n = state.years * 12;
    var pi = r > 0 ? principal * r * Math.pow(1 + r, n) / (Math.pow(1 + r, n) - 1) : principal / n;
    var tax = state.price * TAX_RATE / 12, ins = state.price * INSURANCE_RATE / 12;
    var monthly = pi + tax + ins, total = pi * n;

    out('monthly', money(monthly)); out('pi', money(pi)); out('tax', money(tax)); out('ins', money(ins));
    out('loan', money(principal)); out('loanShort', words(principal));
    out('interest', money(total - principal)); out('total', money(total));
    out('downPct', digits(Math.round(state.downPct))); out('years', digits(state.years)); out('rate', digits(+state.rate.toFixed(2)));
    modal.querySelector('[data-mc-words="price"]').textContent = words(state.price);

    var piDeg = monthly ? pi / monthly * 360 : 0, taxDeg = monthly ? tax / monthly * 360 : 0;
    var donut = modal.querySelector('[data-mc-donut]');
    donut.style.setProperty('--a', piDeg + 'deg');
    donut.style.setProperty('--b', (piDeg + taxDeg) + 'deg');

    modal.querySelectorAll('[data-mc-down]').forEach(function (b) { b.classList.toggle('is-active', +b.dataset.mcDown === Math.round(state.downPct)); });
    modal.querySelectorAll('[data-mc-term]').forEach(function (b) { b.classList.toggle('is-active', +b.dataset.mcTerm === state.years); });
    fill(priceRange); fill(rateRange);
  }

  function setPrice(v, from) {
    state.price = Math.max(0, Math.min(v, 1000000000));
    if (from !== 'input') price.value = money(state.price);
    if (from !== 'range') priceRange.value = Math.min(Math.max(state.price, priceRange.min), priceRange.max);
    down.value = money(state.price * state.downPct / 100);
    render();
  }

  price.addEventListener('input', function () { setPrice(num(price), 'input'); });
  price.addEventListener('blur', function () { price.value = money(state.price); });
  priceRange.addEventListener('input', function () { setPrice(+priceRange.value, 'range'); });
  down.addEventListener('input', function () {
    var d = Math.min(num(down), state.price);
    state.downPct = state.price ? d / state.price * 100 : 0;
    render();
  });
  down.addEventListener('blur', function () { down.value = money(state.price * state.downPct / 100); });
  modal.querySelectorAll('[data-mc-down]').forEach(function (b) {
    b.addEventListener('click', function () { state.downPct = +b.dataset.mcDown; down.value = money(state.price * state.downPct / 100); render(); });
  });
  rate.addEventListener('input', function () { state.rate = Math.min(num(rate), 30); rateRange.value = state.rate; render(); });
  rate.addEventListener('blur', function () { rate.value = digits(state.rate.toFixed(2).replace(/0$/, '')); });
  rateRange.addEventListener('input', function () { state.rate = +rateRange.value; rate.value = digits(state.rate.toFixed(2).replace(/0$/, '')); render(); });
  modal.querySelectorAll('[data-mc-term]').forEach(function (b) {
    b.addEventListener('click', function () { state.years = +b.dataset.mcTerm; render(); });
  });

  // Older triggers still carry Bootstrap attributes (data-bs-target="#mortgageModal"); open them with the design-system modal.
  document.addEventListener('click', function (e) {
    var trigger = e.target.closest('[data-bs-target="#mortgageModal"]');
    if (!trigger) return;
    e.preventDefault();
    e.stopPropagation();
    if (window.Bakkah && window.Bakkah.openModal) window.Bakkah.openModal(modal);
  }, true);

  setPrice(state.price);
})();
