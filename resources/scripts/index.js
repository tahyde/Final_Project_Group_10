/**
 * Harborview Hotel & Suites — front-end interactivity for Index.html.
 * No backend calls yet: form handlers just validate and show a status
 * message, ready to be wired up to the .NET API once it exists.
 */
(function () {
    "use strict";

    document.addEventListener("DOMContentLoaded", function () {
        initMobileNav();
        initBookingWidget();
        initNewsletterForm();
        initFooterYear();
    });

    /** Toggles the mobile nav menu and closes it when a link is clicked. */
    function initMobileNav() {
        var toggle = document.getElementById("nav-toggle");
        var nav = document.getElementById("main-nav");
        if (!toggle || !nav) return;

        toggle.addEventListener("click", function () {
            var isOpen = nav.classList.toggle("is-open");
            toggle.setAttribute("aria-expanded", String(isOpen));
        });

        nav.querySelectorAll("a").forEach(function (link) {
            link.addEventListener("click", function () {
                nav.classList.remove("is-open");
                toggle.setAttribute("aria-expanded", "false");
            });
        });
    }

    /**
     * Sets sensible date defaults/constraints and validates the booking
     * form on submit. Replace the setTimeout block with a real fetch()
     * to the availability API once the backend is in place.
     */
    function initBookingWidget() {
        var form = document.getElementById("booking");
        if (!form) return;

        var checkIn = document.getElementById("check-in");
        var checkOut = document.getElementById("check-out");
        var message = document.getElementById("booking-message");

        var today = new Date().toISOString().split("T")[0];
        checkIn.min = today;
        checkOut.min = today;

        checkIn.addEventListener("change", function () {
            if (!checkIn.value) return;
            var nextDay = new Date(checkIn.value);
            nextDay.setDate(nextDay.getDate() + 1);
            var minCheckout = nextDay.toISOString().split("T")[0];
            checkOut.min = minCheckout;
            if (checkOut.value && checkOut.value < minCheckout) {
                checkOut.value = minCheckout;
            }
        });

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            message.classList.remove("error");

            if (!checkIn.value || !checkOut.value) {
                showMessage(message, "Please select both a check-in and check-out date.", true);
                return;
            }
            if (checkOut.value <= checkIn.value) {
                showMessage(message, "Check-out must be after check-in.", true);
                return;
            }

            showMessage(message, "Checking availability...", false);
            // Placeholder for the real API call, e.g.:
            // fetch("/api/bookings/availability", { method: "POST", body: new FormData(form) })
            window.setTimeout(function () {
                showMessage(message, "Availability lookup isn't connected yet — check back soon!", false);
            }, 600);
        });
    }

    function initNewsletterForm() {
        var form = document.getElementById("newsletter-form");
        if (!form) return;

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            form.reset();
        });
    }

    function initFooterYear() {
        var yearEl = document.getElementById("year");
        if (yearEl) yearEl.textContent = String(new Date().getFullYear());
    }

    function showMessage(element, text, isError) {
        element.textContent = text;
        element.classList.toggle("error", Boolean(isError));
    }
})();
