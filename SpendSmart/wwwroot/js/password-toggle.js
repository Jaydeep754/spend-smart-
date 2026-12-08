// Adds a show/hide "eye" button to every password field on the page.
// Self-contained (inline SVG icons, no jQuery / icon font needed) so it also works on the
// standalone auth pages (Login, Register, Change password) that don't load the main layout.
(function () {
    var EYE = '<svg width="18" height="18" viewBox="0 0 16 16" fill="currentColor" aria-hidden="true"><path d="M16 8s-3-5.5-8-5.5S0 8 0 8s3 5.5 8 5.5S16 8 16 8M1.17 8a13 13 0 0 1 1.66-2.04C4.12 4.67 5.88 3.5 8 3.5s3.87 1.17 5.17 2.46A13 13 0 0 1 14.83 8q-.09.13-.2.3c-.35.5-.86 1.17-1.46 1.79C11.87 11.33 10.11 12.5 8 12.5s-3.87-1.17-5.17-2.46A13 13 0 0 1 1.17 8"/><path d="M8 5.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5M4.5 8a3.5 3.5 0 1 1 7 0 3.5 3.5 0 0 1-7 0"/></svg>';
    var EYE_SLASH = '<svg width="18" height="18" viewBox="0 0 16 16" fill="currentColor" aria-hidden="true"><path d="m10.79 12.91-1.62-1.62a3.5 3.5 0 0 1-4.47-4.47L2.62 4.75C.88 6.3 0 8 0 8s3 5.5 8 5.5a7 7 0 0 0 2.79-.59M5.21 3.09A7 7 0 0 1 8 2.5c5 0 8 5.5 8 5.5s-.88 1.7-2.62 3.25l-2.08-2.08a3.5 3.5 0 0 0-4.47-4.47z"/><path d="M5.53 7.47a2.5 2.5 0 0 0 2.97 2.97zm4.94 1.06-2.97-2.97a2.5 2.5 0 0 1 2.97 2.97m3.18 6.18-12-12 .7-.7 12 12z"/></svg>';

    // Styles ship with the script (not site.css) so a cached stylesheet can never leave the button unstyled.
    var CSS =
        '.pw-toggle-wrap{position:relative}' +
        '.pw-toggle-wrap>input{padding-right:2.75rem}' +
        '.pw-toggle-btn{position:absolute;top:50%;right:.35rem;transform:translateY(-50%);display:inline-flex;' +
        'align-items:center;justify-content:center;width:2.1rem;height:2.1rem;padding:0;border:0;border-radius:.4rem;' +
        'background:transparent;color:#6c757d;cursor:pointer}' +
        '.pw-toggle-btn:hover{color:#212529;background:rgba(0,0,0,.05)}' +
        '.pw-toggle-btn:focus-visible{outline:2px solid #0d6efd;outline-offset:1px}' +
        '[data-theme="dark"] .pw-toggle-btn{color:#adb5bd}' +
        '[data-theme="dark"] .pw-toggle-btn:hover{color:#f8f9fa;background:rgba(255,255,255,.08)}';

    function injectStyles() {
        if (document.getElementById('pw-toggle-styles')) return;
        var style = document.createElement('style');
        style.id = 'pw-toggle-styles';
        style.textContent = CSS;
        document.head.appendChild(style);
    }

    function attach(input) {
        if (input.dataset.pwToggle) return;
        input.dataset.pwToggle = '1';

        var wrap = document.createElement('div');
        wrap.className = 'pw-toggle-wrap';
        input.parentNode.insertBefore(wrap, input);
        wrap.appendChild(input);

        var btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'pw-toggle-btn';
        btn.innerHTML = EYE;
        btn.setAttribute('aria-label', 'Show password');
        btn.title = 'Show password';
        btn.addEventListener('click', function () {
            var show = input.type === 'password';
            input.type = show ? 'text' : 'password';
            btn.innerHTML = show ? EYE_SLASH : EYE;
            btn.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
            btn.title = show ? 'Hide password' : 'Show password';
            btn.setAttribute('aria-pressed', show ? 'true' : 'false');
            input.focus();
        });
        wrap.appendChild(btn);

        // Never leave a password visible when the form is submitted (browsers may otherwise save it as plain text).
        if (input.form) input.form.addEventListener('submit', function () { input.type = 'password'; });
    }

    function init() {
        injectStyles();
        document.querySelectorAll('input[type="password"]').forEach(attach);
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
