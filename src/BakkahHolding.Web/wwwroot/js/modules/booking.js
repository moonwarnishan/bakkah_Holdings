/* M8 booking form: shows the installment panel and a live schedule preview. No inline handlers, no innerHTML. */
(function () {
    'use strict';

    var form = document.querySelector('[data-booking-form]');
    if (!form) return;

    var panel = form.querySelector('[data-installment-panel]');
    var tenure = form.querySelector('[data-installment-tenure]');
    var down = form.querySelector('[data-installment-down]');
    var preview = form.querySelector('[data-booking-preview]');
    var modeInputs = form.querySelectorAll('input[name="PaymentMode"]');
    var timer = null;

    function isInstallment() {
        var checked = form.querySelector('input[name="PaymentMode"]:checked');
        return !!checked && checked.value === 'Installment';
    }

    function togglePanel() {
        if (!panel) return;
        var on = isInstallment();
        panel.hidden = !on;
        if (on) schedule(); else if (preview) preview.hidden = true;
    }

    function clear(node) {
        while (node.firstChild) node.removeChild(node.firstChild);
    }

    function text(tag, value, cls) {
        var el = document.createElement(tag);
        el.textContent = value;
        if (cls) el.className = cls;
        return el;
    }

    function render(data) {
        clear(preview);
        preview.hidden = false;
        if (!data.ok) {
            preview.appendChild(text('p', data.message || '', 'booking-preview-error'));
            return;
        }
        var wrap = document.createElement('div');
        wrap.className = 'table-wrap';
        var table = document.createElement('table');
        table.className = 'table schedule-table';

        var thead = document.createElement('thead');
        var hr = document.createElement('tr');
        hr.appendChild(text('th', preview.getAttribute('data-col-no') || '#'));
        hr.appendChild(text('th', preview.getAttribute('data-col-due') || ''));
        hr.appendChild(text('th', preview.getAttribute('data-col-amount') || '', 'num'));
        thead.appendChild(hr);
        table.appendChild(thead);

        var tbody = document.createElement('tbody');
        (data.lines || []).forEach(function (line) {
            var tr = document.createElement('tr');
            tr.appendChild(text('td', line.number));
            tr.appendChild(text('td', line.due));
            tr.appendChild(text('td', line.amount, 'num'));
            tbody.appendChild(tr);
        });
        table.appendChild(tbody);
        wrap.appendChild(table);
        preview.appendChild(wrap);

        var financedLabel = preview.getAttribute('data-financed-label') || '';
        preview.appendChild(text('p', financedLabel + ': ' + data.financed, 'form-hint'));
    }

    function load() {
        if (!isInstallment() || !tenure || !down || !preview) return;
        var url = preview.getAttribute('data-url');
        var property = preview.getAttribute('data-property');
        if (!url || !property || !tenure.value) { preview.hidden = true; return; }

        var query = '?propertyId=' + encodeURIComponent(property)
            + '&tenure=' + encodeURIComponent(tenure.value)
            + '&down=' + encodeURIComponent(down.value);

        fetch(url + query, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { return r.ok ? r.json() : { ok: false, message: '' }; })
            .then(render)
            .catch(function () { preview.hidden = true; });
    }

    function schedule() {
        window.clearTimeout(timer);
        timer = window.setTimeout(load, 250);
    }

    Array.prototype.forEach.call(modeInputs, function (input) { input.addEventListener('change', togglePanel); });
    if (tenure) tenure.addEventListener('change', schedule);
    if (down) down.addEventListener('input', schedule);
    togglePanel();
})();
