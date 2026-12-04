/*
 * AI assist (external, CSP safe). Hooks are data attributes only; every piece of model output is written with textContent
 * (never innerHTML), so a suggestion can never inject markup. The script only ASKS for suggestions: nothing here sends an email or saves
 * a lead. "Use this reply" copies text into an email box on the same page for the person to review; "Apply score" is a real form the
 * person submits to the normal permission-checked action; the extract box only pre-fills a form that the person submits.
 */
(function () {
    'use strict';
    if (window.__bkAiAssistLoaded) { return; }
    window.__bkAiAssistLoaded = true;

    function antiForgeryToken() {
        var input = document.querySelector('input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    function postJson(url, body) {
        return fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                'RequestVerificationToken': antiForgeryToken()
            },
            body: JSON.stringify(body)
        }).then(function (res) {
            return res.json().then(function (data) { return data; }, function () { return null; });
        });
    }

    function show(el, visible) { if (el) { el.hidden = !visible; } }

    function setText(el, text) { if (el) { el.textContent = text || ''; } }

    function copyText(text) {
        if (navigator.clipboard && window.isSecureContext) {
            return navigator.clipboard.writeText(text);
        }
        return new Promise(function (resolve, reject) {
            var area = document.createElement('textarea');
            area.value = text;
            area.setAttribute('readonly', '');
            area.className = 'ai-offscreen';
            document.body.appendChild(area);
            area.select();
            try { document.execCommand('copy') ? resolve() : reject(); } catch (e) { reject(e); } finally { document.body.removeChild(area); }
        });
    }

    function pageLanguage() {
        var lang = (document.documentElement.getAttribute('lang') || 'en').toLowerCase();
        return lang.indexOf('bn') === 0 ? 'bn' : 'en';
    }

    // ------------------------------------------------------------------ lead panel

    function initPanel(panel) {
        var leadId = parseInt(panel.getAttribute('data-lead-id'), 10);
        var result = panel.querySelector('[data-ai-result]');
        var title = panel.querySelector('[data-ai-result-title]');
        var output = panel.querySelector('[data-ai-output]');
        var status = panel.querySelector('[data-ai-status]');
        var errorBox = panel.querySelector('[data-ai-error]');
        var useReply = panel.querySelector('[data-ai-use-reply]');
        var scoreForm = panel.querySelector('[data-ai-score-form]');
        var lastText = '';

        function busy(on) {
            Array.prototype.forEach.call(panel.querySelectorAll('[data-ai-action]'), function (b) { b.disabled = on; });
            if (on) { setText(status, panel.getAttribute('data-msg-working')); show(result, true); }
        }

        function fail(message) {
            show(errorBox, true);
            setText(errorBox, message || panel.getAttribute('data-msg-error'));
        }

        function tempLabel(name) {
            var key = 'data-msg-temp-' + String(name || '').toLowerCase();
            return panel.getAttribute(key) || name || '';
        }

        function run(button) {
            var action = button.getAttribute('data-ai-action');
            var url = button.getAttribute('data-ai-url');
            var body;
            if (action === 'translate') {
                var textarea = panel.querySelector('[data-ai-translate-text]');
                var lang = panel.querySelector('[data-ai-translate-lang]');
                body = { text: textarea ? textarea.value : '', language: lang ? lang.value : 'en' };
                if (!body.text.trim()) { return; }
            } else if (action === 'reply') {
                var replyLang = panel.querySelector('[data-ai-reply-lang]');
                var intent = panel.querySelector('[data-ai-intent]');
                body = { leadId: leadId, language: replyLang ? replyLang.value : 'en', intent: intent ? intent.value : '' };
            } else {
                body = { leadId: leadId, language: pageLanguage() };
            }

            show(errorBox, false);
            show(scoreForm, false);
            show(useReply, false);
            setText(output, '');
            busy(true);

            postJson(url, body).then(function (data) {
                busy(false);
                setText(status, '');
                if (!data || !data.ok) { show(result, false); fail(data && data.error); return; }

                if (action === 'score') {
                    show(result, false);
                    if (scoreForm) {
                        var valueInput = scoreForm.querySelector('[data-ai-score-value]');
                        var tempInput = scoreForm.querySelector('[data-ai-score-temp]');
                        if (valueInput) { valueInput.value = data.score; }
                        if (tempInput) { tempInput.value = data.temperature || ''; }
                        setText(scoreForm.querySelector('[data-ai-score-summary]'),
                            panel.getAttribute('data-msg-score-label') + ': ' + data.score +
                            (data.temperature ? ' - ' + panel.getAttribute('data-msg-temp-label') + ': ' + tempLabel(data.temperature) : ''));
                        setText(scoreForm.querySelector('[data-ai-score-reason]'), data.reason || '');
                        show(scoreForm, true);
                    } else {
                        // The viewer may not apply scores: show the suggestion as plain text.
                        lastText = panel.getAttribute('data-msg-score-label') + ': ' + data.score + (data.reason ? '. ' + data.reason : '');
                        setText(title, panel.getAttribute('data-title-score'));
                        setText(output, lastText);
                        show(result, true);
                    }
                    return;
                }

                lastText = data.text || '';
                setText(title, panel.getAttribute('data-title-' + action));
                setText(output, lastText);
                show(useReply, action === 'reply');
                show(result, true);
                if (data.warning) { setText(status, data.warning); }
            }).catch(function () {
                busy(false);
                setText(status, '');
                show(result, false);
                fail();
            });
        }

        panel.addEventListener('click', function (event) {
            var target = event.target instanceof Element ? event.target : null;
            if (!target) { return; }

            var actionButton = target.closest('[data-ai-action]');
            if (actionButton && panel.contains(actionButton)) { event.preventDefault(); run(actionButton); return; }

            if (target.closest('[data-ai-copy]')) {
                event.preventDefault();
                copyText(lastText).then(function () { setText(status, panel.getAttribute('data-msg-copied')); }, function () { /* clipboard blocked */ });
                return;
            }

            if (target.closest('[data-ai-use-reply]')) {
                event.preventDefault();
                // The email box of the communication panel marks itself with data-ai-reply-target.
                var box = document.querySelector('textarea[data-ai-reply-target], input[data-ai-reply-target]');
                if (box) {
                    box.value = lastText;
                    box.dispatchEvent(new Event('input', { bubbles: true }));
                    box.dispatchEvent(new Event('change', { bubbles: true }));
                    if (box.scrollIntoView) { box.scrollIntoView({ block: 'center' }); }
                    box.focus();
                    setText(status, panel.getAttribute('data-msg-used'));
                } else {
                    copyText(lastText).then(function () { setText(status, panel.getAttribute('data-msg-no-target')); }, function () { /* clipboard blocked */ });
                }
            }
        });
    }

    // ------------------------------------------------------------------ quick-add extract box

    var FIELD_NAMES = {
        name: ['Name', 'FullName'],
        phone: ['Phone', 'PhoneNumber'],
        email: ['Email'],
        message: ['Message', 'Notes'],
        preferredArea: ['PreferredArea', 'Area'],
        budgetMin: ['BudgetMin'],
        budgetMax: ['BudgetMax'],
        interestType: ['InterestType'],
        language: ['PreferredLanguage', 'Language']
    };

    function findField(root, box, names) {
        for (var i = 0; i < names.length; i++) {
            var candidates = root.querySelectorAll('[name="' + names[i] + '" i]');
            for (var j = 0; j < candidates.length; j++) {
                if (!box.contains(candidates[j]) && candidates[j].type !== 'hidden' && candidates[j].type !== 'file') { return candidates[j]; }
            }
        }
        return null;
    }

    function setField(el, value) {
        var text = String(value);
        if (el.tagName === 'SELECT') {
            var wanted = text.toLowerCase();
            var matched = null;
            Array.prototype.forEach.call(el.options, function (opt) {
                if (!matched && (opt.value.toLowerCase() === wanted || opt.text.trim().toLowerCase() === wanted)) { matched = opt; }
            });
            if (!matched) { return false; }
            el.value = matched.value;
        } else {
            el.value = text;
        }
        el.setAttribute('data-ai-filled', '1');
        el.classList.add('ai-prefilled');
        el.dispatchEvent(new Event('input', { bubbles: true }));
        el.dispatchEvent(new Event('change', { bubbles: true }));
        return true;
    }

    function isEmptyField(el) {
        return el.value === '' || (el.tagName === 'SELECT' && el.value === '0');
    }

    function initExtract(box) {
        var url = box.getAttribute('data-ai-url');
        var textarea = box.querySelector('[data-ai-extract-text]');
        var button = box.querySelector('[data-ai-extract-run]');
        var status = box.querySelector('[data-ai-extract-status]');
        var errorBox = box.querySelector('[data-ai-error]');
        if (!button || !textarea) { return; }

        button.addEventListener('click', function (event) {
            event.preventDefault();
            var text = textarea.value;
            if (!text.trim()) { return; }
            show(errorBox, false);
            setText(status, box.getAttribute('data-msg-working'));
            button.disabled = true;

            postJson(url, { text: text }).then(function (data) {
                button.disabled = false;
                if (!data || !data.ok) {
                    setText(status, '');
                    show(errorBox, true);
                    setText(errorBox, (data && data.error) || box.getAttribute('data-msg-error'));
                    return;
                }
                var targetForm = document.querySelector('[data-ai-extract-target]');
                var root = targetForm || document;
                var filled = 0;
                Object.keys(FIELD_NAMES).forEach(function (key) {
                    var value = data.fields ? data.fields[key] : null;
                    if (value === null || value === undefined || value === '') { return; }
                    var el = findField(root, box, FIELD_NAMES[key]);
                    // Never overwrite something the person typed; fields this box filled earlier may be replaced.
                    if (el && (isEmptyField(el) || el.getAttribute('data-ai-filled') === '1') && setField(el, value)) { filled++; }
                });
                setText(status, filled > 0
                    ? box.getAttribute('data-msg-done').replace('{0}', String(filled))
                    : box.getAttribute('data-msg-nothing'));
            }).catch(function () {
                button.disabled = false;
                setText(status, '');
                show(errorBox, true);
                setText(errorBox, box.getAttribute('data-msg-error'));
            });
        });
    }

    // ------------------------------------------------------------------ settings: test connection

    function initTestButtons() {
        document.addEventListener('click', function (event) {
            var target = event.target instanceof Element ? event.target.closest('[data-ai-test]') : null;
            if (!target) { return; }
            event.preventDefault();
            var kind = target.getAttribute('data-ai-test');
            var out = document.querySelector('[data-ai-test-result="' + kind + '"]');
            setText(out, '...');
            if (out) { out.classList.remove('ai-test-result--ok', 'ai-test-result--fail'); }
            target.disabled = true;

            fetch(target.getAttribute('data-ai-test-url'), {
                method: 'POST',
                credentials: 'same-origin',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                    'Accept': 'application/json',
                    'RequestVerificationToken': antiForgeryToken()
                },
                body: 'provider=' + encodeURIComponent(kind)
            }).then(function (res) {
                return res.json().then(function (data) { return data; }, function () { return null; });
            }).then(function (data) {
                target.disabled = false;
                var ok = !!(data && data.ok);
                setText(out, (data && data.message) || '');
                if (out) { out.classList.add(ok ? 'ai-test-result--ok' : 'ai-test-result--fail'); }
            }).catch(function () {
                target.disabled = false;
                setText(out, '');
                if (out) { out.classList.add('ai-test-result--fail'); }
            });
        });
    }

    function init() {
        Array.prototype.forEach.call(document.querySelectorAll('[data-ai-panel]'), initPanel);
        Array.prototype.forEach.call(document.querySelectorAll('[data-ai-extract]'), initExtract);
        if (document.querySelector('[data-ai-settings]')) { initTestButtons(); }
    }

    if (document.readyState === 'loading') { document.addEventListener('DOMContentLoaded', init); } else { init(); }
})();
