// Stub Idp site helpers (Task10) — vanilla JavaScript port of the jQuery-era
// helpers from legacy/Sustainsys.Saml2.StubIdp/Scripts/ViewIndex.js:
// show/hide details and the remember-user cookie (js.cookie replaced by
// document.cookie). Also provides the navbar dropdown/collapse toggling that
// the legacy layout got from Bootstrap 3's jQuery plugin, so no jQuery,
// Select2, ICanHaz or js.cookie dependency is reintroduced. Task11 wires the
// remember-user helpers into the assertion form.
(function () {
    "use strict";

    var cookieName = "stubIdp.username";

    // Legacy ViewIndex.js showDetails(show): show=true hides the ".show-details"
    // buttons and reveals the ".hide-details" rows; show=false reverses it.
    function showDetails(show) {
        var showButtons = document.querySelectorAll(".show-details");
        var hideElements = document.querySelectorAll(".hide-details");
        var i;
        for (i = 0; i < showButtons.length; i++) {
            showButtons[i].style.display = show ? "none" : "";
        }
        for (i = 0; i < hideElements.length; i++) {
            hideElements[i].style.display = show ? "" : "none";
        }
    }

    // Reads the remembered user name from the stubIdp.username cookie
    // (legacy Cookies.get(cookieName) via js.cookie). Returns null when unset.
    function readRememberedUser() {
        var cookies = document.cookie ? document.cookie.split("; ") : [];
        for (var i = 0; i < cookies.length; i++) {
            var separator = cookies[i].indexOf("=");
            if (separator > 0 && cookies[i].substring(0, separator) === cookieName) {
                return decodeURIComponent(cookies[i].substring(separator + 1));
            }
        }
        return null;
    }

    // Writes the remembered user name for 365 days (legacy
    // Cookies.set(cookieName, selectedUserId, { expires: 365, path: '' })).
    // The legacy empty path is reproduced by omitting the path attribute: the
    // browser default-path then scopes the cookie to the current directory, so
    // each named sub-IDP gets its own cookie.
    function rememberUser(userId) {
        var expires = new Date(Date.now() + 365 * 24 * 60 * 60 * 1000);
        document.cookie = cookieName + "=" + encodeURIComponent(userId) +
            "; expires=" + expires.toUTCString();
    }

    // Writes the library-generated auto-submit HTML of the SAML POST binding verbatim
    // (Task11). document.write replaces the current page with the auto-post form, whose
    // inline script submits it to the ACS URL. The payload is never rewritten.
    function writeAutoPostForm(html) {
        document.open();
        document.write(html);
        document.close();
    }

    // Exposed for the Task11 assertion form (JS interop / direct calls).
    window.stubIdp = {
        showDetails: showDetails,
        readRememberedUser: readRememberedUser,
        rememberUser: rememberUser,
        writeAutoPostForm: writeAutoPostForm
    };

    function closeDropdowns() {
        var open = document.querySelectorAll(".dropdown.open");
        for (var i = 0; i < open.length; i++) {
            open[i].classList.remove("open");
            var toggle = open[i].querySelector('[data-toggle="dropdown"]');
            if (toggle) {
                toggle.setAttribute("aria-expanded", "false");
            }
        }
    }

    // Delegated click handling, as the legacy $("body").on("click", ...) handlers.
    document.addEventListener("click", function (e) {
        var target = e.target;
        if (!target || !target.closest) {
            return;
        }

        // Legacy $("body").on("click", ".show-details", ...).
        if (target.closest(".show-details")) {
            e.preventDefault();
            showDetails(true);
            return;
        }

        // Navbar dropdowns (legacy Bootstrap 3 data-toggle="dropdown" jQuery plugin).
        var dropdownToggle = target.closest('[data-toggle="dropdown"]');
        if (dropdownToggle) {
            e.preventDefault();
            var dropdown = dropdownToggle.closest(".dropdown");
            var wasOpen = dropdown.classList.contains("open");
            closeDropdowns();
            if (!wasOpen) {
                dropdown.classList.add("open");
                dropdownToggle.setAttribute("aria-expanded", "true");
            }
            return;
        }

        // Mobile navbar collapse (legacy Bootstrap 3 data-toggle="collapse").
        var collapseToggle = target.closest('[data-toggle="collapse"]');
        if (collapseToggle) {
            e.preventDefault();
            var collapseTarget = document.querySelector(collapseToggle.getAttribute("data-target"));
            if (collapseTarget) {
                collapseTarget.classList.toggle("in");
            }
            return;
        }

        // Clicking anywhere else closes open dropdowns (Bootstrap 3 behavior).
        closeDropdowns();
    });
})();