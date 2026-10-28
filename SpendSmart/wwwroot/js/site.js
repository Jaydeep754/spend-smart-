// SpendSmart Interactive UI: Dark Mode & Mobile Menu
(function () {
    function initTheme() {
        var toggleBtn = document.getElementById("themeToggle");
        var themeIcon = document.getElementById("themeIcon");

        var savedTheme = localStorage.getItem("spendsmart_theme") ||
            (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

        applyTheme(savedTheme);

        if (toggleBtn) {
            toggleBtn.addEventListener("click", function () {
                var current = document.documentElement.getAttribute("data-theme") === "dark" ? "dark" : "light";
                var next = current === "dark" ? "light" : "dark";
                localStorage.setItem("spendsmart_theme", next);
                applyTheme(next);
            });
        }

        function applyTheme(theme) {
            if (theme === "dark") {
                document.documentElement.setAttribute("data-theme", "dark");
                if (themeIcon) {
                    themeIcon.classList.remove("bi-moon");
                    themeIcon.classList.add("bi-sun");
                }
            } else {
                document.documentElement.removeAttribute("data-theme");
                if (themeIcon) {
                    themeIcon.classList.remove("bi-sun");
                    themeIcon.classList.add("bi-moon");
                }
            }
        }
    }

    function initMobileMenu() {
        var mobileBtn = document.querySelector(".mobile-menu");
        var sidebar = document.querySelector(".sidebar");
        if (mobileBtn && sidebar) {
            mobileBtn.addEventListener("click", function () {
                sidebar.classList.toggle("mobile-open");
            });
        }
    }

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", function () {
            initTheme();
            initMobileMenu();
        });
    } else {
        initTheme();
        initMobileMenu();
    }
})();
