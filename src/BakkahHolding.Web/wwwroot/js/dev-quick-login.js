// DEV ONLY: fills the login form from a data-dev-login button. Safe to delete together with _DevQuickLogin.cshtml.
document.addEventListener('click', function (e) {
    var btn = e.target.closest && e.target.closest('[data-dev-login]');
    if (!btn) return;
    var email = document.getElementById('Input_Email');
    var password = document.getElementById('Input_Password');
    if (!email || !password) return;
    email.value = btn.getAttribute('data-email') || '';
    password.value = btn.getAttribute('data-password') || '';
    email.dispatchEvent(new Event('input', { bubbles: true }));
    password.dispatchEvent(new Event('input', { bubbles: true }));
    var submit = document.getElementById('login-submit');
    if (submit) submit.focus();
});
