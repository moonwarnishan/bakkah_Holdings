// LM5 lead insights: scoring rule form toggles, conversion form toggles and confirm prompts. No inline handlers (CSP safe).
(function () {
    'use strict';

    // Confirm before submitting forms marked with data-lead-confirm="message".
    document.addEventListener('submit', function (event) {
        var form = event.target;
        if (!(form instanceof HTMLFormElement)) return;
        var message = form.getAttribute('data-lead-confirm');
        if (message && !window.confirm(message)) event.preventDefault();
    }, true);

    // Scoring rule form: show only the parameter input that belongs to the chosen condition.
    var condition = document.querySelector('[data-lead-condition]');
    if (condition) {
        var sync = function () {
            var value = condition.value;
            var numeric = !isNaN(parseInt(value, 10)) ? String(parseInt(value, 10)) : value;
            document.querySelectorAll('[data-param-for]').forEach(function (el) {
                var list = (el.getAttribute('data-param-for') || '').split(',');
                el.hidden = list.indexOf(numeric) === -1 && list.indexOf(value) === -1;
            });
            document.querySelectorAll('[data-repeat-for]').forEach(function (el) {
                var list = (el.getAttribute('data-repeat-for') || '').split(',');
                el.hidden = list.indexOf(numeric) === -1 && list.indexOf(value) === -1;
            });
        };
        condition.addEventListener('change', sync);
        sync();
    }

    // Booking form: installment fields only for the installment payment mode.
    var mode = document.querySelector('[data-lead-paymode]');
    if (mode) {
        var syncMode = function () {
            var installment = mode.value === 'Installment' || mode.value === '2';
            document.querySelectorAll('[data-installment-only]').forEach(function (el) { el.hidden = !installment; });
        };
        mode.addEventListener('change', syncMode);
        syncMode();
    }

    // Lease form: copy the listed monthly rent of the chosen property when the rent field is still empty or untouched.
    var property = document.querySelector('[data-lead-rent-source]');
    var rent = document.querySelector('[data-lead-rent-target]');
    if (property && rent) {
        var touched = rent.value !== '' && parseFloat(rent.value) > 0;
        rent.addEventListener('input', function () { touched = true; });
        property.addEventListener('change', function () {
            var option = property.options[property.selectedIndex];
            var amount = option ? option.getAttribute('data-amount') : null;
            if (!touched && amount) rent.value = amount;
        });
    }
})();
