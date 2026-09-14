/**
 * Staff portal interactivity for admin.html.
 * The sign-in flow below is a UI placeholder only — it does NOT check
 * a real password. Replace initLogin() with a POST to the .NET auth
 * endpoint (e.g. /api/auth/login) that returns a session token/cookie
 * before this page is used with real staff credentials.
 */
(function () {
    "use strict";

    document.addEventListener("DOMContentLoaded", function () {
        initLogin();
        initLogout();
    });

    function initLogin() {
        var form = document.getElementById("login-form");
        var errorEl = document.getElementById("login-error");
        var loginView = document.getElementById("login-view");
        var dashboardView = document.getElementById("dashboard-view");
        if (!form) return;

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            var username = document.getElementById("staff-username").value.trim();
            var password = document.getElementById("staff-password").value;

            if (!username || !password) {
                errorEl.textContent = "Enter a username and password.";
                return;
            }

            // TODO: replace with a real authentication request, e.g.
            // fetch("/api/auth/login", { method: "POST", body: JSON.stringify({ username, password }) })
            errorEl.textContent = "";
            loginView.hidden = true;
            dashboardView.hidden = false;
        });
    }

    function initLogout() {
        var logoutBtn = document.getElementById("logout-btn");
        var loginView = document.getElementById("login-view");
        var dashboardView = document.getElementById("dashboard-view");
        if (!logoutBtn) return;

        logoutBtn.addEventListener("click", function () {
            dashboardView.hidden = true;
            loginView.hidden = false;
            document.getElementById("login-form").reset();
        });
    }
})();
