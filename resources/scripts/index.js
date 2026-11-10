/**
 * Ernestine House — front-end interactivity for Index.html.
 * Talks to the .NET API in MyApp/ (served from the same site):
 *   GET  /api/availability                  bookable options + how many are free
 *   POST /api/reservations                  book a room
 *   POST /api/reservations/lookup           find a booking (confirmation # + email)
 *   PUT  /api/reservations/{conf}           change dates
 *   POST /api/reservations/{conf}/cancel    cancel
 *
 * Guests choose an option (Standard Room, Suite, or a specific themed room),
 * never a room number. The server assigns the first free room; staff tell the
 * guest their room number at check-in.
 */
(function () {
    "use strict";

    var REFRESH_MS = 30000;
    var FRONT_DESK = "(901) 555-0197";

    // What the guest is currently searching for; drives the room list and booking.
    var search = { checkIn: "", checkOut: "", guests: 2, roomType: "any" };
    var roomData = null;

    document.addEventListener("DOMContentLoaded", function () {
        // Each feature starts on its own: if one fails in some browser, the rest
        // (booking, chat, ...) still work, and the error shows in the F12 console.
        [
            initMobileNav,
            initConcierge,
            initBookNowLinks,
            initBookingWidget,
            initBookingDialog,
            initManageReservation,
            initNewsletterForm,
            initFooterYear,
            loadAvailability,
            initAutoRefresh,
        ].forEach(function (init) {
            try {
                init();
            } catch (error) {
                console.error("Ernestine House: " + init.name + " failed to start", error);
            }
        });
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
     * Every link to #booking ("Book Now", "Book Your Room", ...) goes to the
     * booking form, wherever it lives on the page:
     *   - form starts within the first screen (it's in the hero today):
     *     scroll to the very top so the headline and form are both in view
     *   - form is further down: scroll so it sits just below the sticky header
     * Then put the cursor in Check-in so the guest can start right away.
     */
    function initBookNowLinks() {
        var form = document.getElementById("booking");
        var header = document.getElementById("site-header");
        if (!form) return;

        document.querySelectorAll('a[href="#booking"]').forEach(function (link) {
            link.addEventListener("click", function (event) {
                event.preventDefault();
                var headerHeight = header ? header.offsetHeight : 0;
                var formTop = form.getBoundingClientRect().top + window.scrollY;
                var target = formTop < window.innerHeight
                    ? 0
                    : formTop - headerHeight - 16;

                // Focus first: some browsers cancel a smooth scroll when focus moves.
                document.getElementById("check-in").focus({ preventScroll: true });
                history.replaceState(null, "", "#booking");
                window.scrollTo({ top: Math.max(0, target), behavior: "smooth" });
            });
        });
    }

    /**
     * Defaults to tonight so the room list is useful on first load; the guest
     * can change dates and press Check Availability to refresh the list.
     */
    function initBookingWidget() {
        var form = document.getElementById("booking");
        if (!form) return;

        var checkIn = document.getElementById("check-in");
        var checkOut = document.getElementById("check-out");
        var message = document.getElementById("booking-message");

        var today = toIsoDate(new Date());
        checkIn.min = today;
        checkIn.value = today;
        checkOut.min = addDays(today, 1);
        checkOut.value = addDays(today, 1);
        readSearch();

        checkIn.addEventListener("change", function () {
            if (!checkIn.value) return;
            var minCheckout = addDays(checkIn.value, 1);
            checkOut.min = minCheckout;
            if (!checkOut.value || checkOut.value < minCheckout) {
                checkOut.value = minCheckout;
            }
        });

        document.getElementById("room-type").addEventListener("change", function () {
            readSearch();
            renderRooms();
        });

        form.addEventListener("submit", function (event) {
            event.preventDefault();

            if (!checkIn.value || !checkOut.value) {
                showMessage(message, "Please select both a check-in and check-out date.", true);
                return;
            }
            if (checkOut.value <= checkIn.value) {
                showMessage(message, "Check-out must be after check-in.", true);
                return;
            }

            showMessage(message, "", false);
            readSearch();
            loadAvailability().then(function () {
                document.getElementById("rooms").scrollIntoView({ behavior: "smooth" });
            });
        });
    }

    function readSearch() {
        search.checkIn = document.getElementById("check-in").value;
        search.checkOut = document.getElementById("check-out").value;
        search.guests = Number(document.getElementById("guests").value);
        search.roomType = document.getElementById("room-type").value;
    }

    /** Fetches live availability from the API and re-renders the room list. */
    function loadAvailability() {
        var summary = document.getElementById("availability-summary");
        var url = "/api/availability?checkIn=" + encodeURIComponent(search.checkIn) +
            "&checkOut=" + encodeURIComponent(search.checkOut);

        return apiRequest(url).then(function (result) {
            if (!result.ok) {
                roomData = null;
                document.getElementById("room-groups").replaceChildren();
                showMessage(summary, "We can't load live availability right now. Please call " + FRONT_DESK + " to book.", true);
                return;
            }
            roomData = result.data;
            renderRooms();
        });
    }

    /** Keeps Reserved markers current while the page sits open (e.g. two guests eyeing the same room). */
    function initAutoRefresh() {
        window.setInterval(function () {
            var dialog = document.getElementById("booking-dialog");
            if (document.visibilityState === "visible" && !dialog.open) loadAvailability();
        }, REFRESH_MS);

        document.addEventListener("visibilitychange", function () {
            if (document.visibilityState === "visible") loadAvailability();
        });
    }

    function renderRooms() {
        var container = document.getElementById("room-groups");
        var summary = document.getElementById("availability-summary");
        if (!roomData) return;

        var nights = nightsBetween(roomData.checkIn, roomData.checkOut);
        var visible = roomData.options.filter(function (option) {
            return search.roomType === "any" || option.typeKey === search.roomType;
        });
        var openCount = visible.filter(function (option) { return option.status === "available"; }).length;

        showMessage(summary, "Showing " + formatDate(roomData.checkIn) + " – " + formatDate(roomData.checkOut) +
            " (" + nights + (nights === 1 ? " night" : " nights") + "): " + openCount + " of " + visible.length +
            " options available. Change dates above.", false);

        var grid = el("div", "card-grid room-grid");
        visible.forEach(function (option) { grid.append(optionCard(option)); });
        container.replaceChildren(grid);
    }

    /**
     * One card per bookable option. Badge rules (client request):
     *   themed room free  -> "Limited availability" (each theme is one of a kind)
     *   exactly 1 left    -> "Only 1 left!" to encourage booking
     *   none left         -> "Reserved" + greyed-out button (still listed)
     */
    function optionCard(option) {
        var isOpen = option.status === "available";
        var card = el("article", "card room-card" + (isOpen ? "" : " is-reserved"));
        var body = el("div", "card-body");

        var badge;
        if (!isOpen) badge = ["status-" + option.status, option.status === "reserved" ? "Reserved" : "Unavailable"];
        else if (option.isIndividualRoom) badge = ["status-limited", "Limited availability"];
        else if (option.availableRooms === 1) badge = ["status-limited", "Only 1 left!"];
        else badge = ["status-available", option.availableRooms + " available"];

        var top = el("div", "room-card-top");
        var title = el("div");
        if (option.isIndividualRoom) title.append(el("span", "room-card-eyebrow", "Themed Room"));
        title.append(el("h3", "", option.name));
        top.append(el("span", "status-badge " + badge[0], badge[1]), title);

        var footer = el("div", "card-footer");
        var button = el("button", "btn btn-small " + (isOpen ? "btn-primary" : "btn-disabled"), isOpen ? "Book" : badge[1]);
        button.type = "button";
        button.disabled = !isOpen;
        if (isOpen) {
            button.setAttribute("aria-label", "Book " + option.name);
            button.addEventListener("click", function () { openBookingDialog(option); });
        }
        footer.append(priceTag(option.pricePerNight), button);

        body.append(top, el("p", "", option.description), footer);
        card.append(body);
        return card;
    }

    // ===== Booking dialog =====
    var selectedOption = null;

    function initBookingDialog() {
        var dialog = document.getElementById("booking-dialog");
        var form = document.getElementById("booking-form");
        var message = document.getElementById("booking-form-message");

        dialog.querySelectorAll("[data-close-dialog]").forEach(function (button) {
            button.addEventListener("click", function () { dialog.close(); });
        });
        dialog.addEventListener("close", function () { loadAvailability(); });

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            if (!form.reportValidity()) return;

            var submit = form.querySelector("button[type=submit]");
            submit.disabled = true;
            showMessage(message, "Booking your room...", false);

            apiRequest("/api/reservations", "POST", {
                optionKey: selectedOption.key,
                guestName: form.guestName.value.trim(),
                guestEmail: form.guestEmail.value.trim(),
                guestPhone: form.guestPhone.value.trim() || null,
                guests: search.guests,
                checkIn: roomData.checkIn,
                checkOut: roomData.checkOut
            }).then(function (result) {
                submit.disabled = false;
                if (!result.ok) {
                    showMessage(message, errorText(result), true);
                    // 409 = someone else just took the last one. Refresh so it shows Reserved.
                    if (result.status === 409) loadAvailability();
                    return;
                }
                showMessage(message, "", false);
                form.hidden = true;
                document.getElementById("booking-success").hidden = false;
                document.getElementById("confirmation-number").textContent = result.data.confirmationNumber;
                fillSummary(document.getElementById("success-summary"), result.data);
                form.reset();
            });
        });
    }

    function openBookingDialog(option) {
        selectedOption = option;
        var nights = nightsBetween(roomData.checkIn, roomData.checkOut);

        document.getElementById("booking-room-name").textContent = option.name;
        setSummary(document.getElementById("booking-summary"), [
            ["Check-in", formatDate(roomData.checkIn) + ", 3:00 PM"],
            ["Check-out", formatDate(roomData.checkOut) + ", 10:00 AM"],
            ["Guests", String(search.guests)],
            ["Total", formatMoney(option.pricePerNight * nights) + " (" + nights + " × " + formatMoney(option.pricePerNight) + ")"]
        ]);
        document.getElementById("booking-form-message").textContent = "";
        document.getElementById("booking-form").hidden = false;
        document.getElementById("booking-success").hidden = true;
        document.getElementById("booking-dialog").showModal();
        document.getElementById("guest-name").focus();
    }

    // ===== Manage reservation =====
    var managed = null; // { confirmationNumber, email }

    function initManageReservation() {
        var lookupForm = document.getElementById("lookup-form");
        var changeForm = document.getElementById("change-dates-form");
        var cancelButton = document.getElementById("cancel-reservation-btn");
        var lookupMessage = document.getElementById("lookup-message");
        var manageMessage = document.getElementById("manage-message");
        var newIn = document.getElementById("manage-check-in");
        var newOut = document.getElementById("manage-check-out");

        newIn.min = toIsoDate(new Date());
        newIn.addEventListener("change", function () {
            if (newIn.value) newOut.min = addDays(newIn.value, 1);
        });

        lookupForm.addEventListener("submit", function (event) {
            event.preventDefault();
            if (!lookupForm.reportValidity()) return;

            var request = {
                confirmationNumber: lookupForm.confirmationNumber.value.trim(),
                email: lookupForm.email.value.trim()
            };
            showMessage(lookupMessage, "Looking up your reservation...", false);
            apiRequest("/api/reservations/lookup", "POST", request).then(function (result) {
                if (!result.ok) {
                    document.getElementById("manage-result").hidden = true;
                    showMessage(lookupMessage, errorText(result), true);
                    return;
                }
                showMessage(lookupMessage, "", false);
                managed = request;
                showManagedReservation(result.data);
                showMessage(manageMessage, "", false);
            });
        });

        changeForm.addEventListener("submit", function (event) {
            event.preventDefault();
            if (!newIn.value || !newOut.value || newOut.value <= newIn.value) {
                showMessage(manageMessage, "Choose a new check-in and a later check-out date.", true);
                return;
            }
            apiRequest("/api/reservations/" + encodeURIComponent(managed.confirmationNumber), "PUT", {
                email: managed.email,
                checkIn: newIn.value,
                checkOut: newOut.value
            }).then(function (result) {
                if (!result.ok) {
                    showMessage(manageMessage, errorText(result), true);
                    return;
                }
                showManagedReservation(result.data);
                showMessage(manageMessage, "Your dates have been updated.", false);
                loadAvailability();
            });
        });

        cancelButton.addEventListener("click", function () {
            if (!window.confirm("Cancel this reservation? This can't be undone.")) return;
            apiRequest("/api/reservations/" + encodeURIComponent(managed.confirmationNumber) + "/cancel", "POST", {
                email: managed.email
            }).then(function (result) {
                if (!result.ok) {
                    showMessage(manageMessage, errorText(result), true);
                    return;
                }
                showManagedReservation(result.data);
                showMessage(manageMessage, "Your reservation has been cancelled.", false);
                loadAvailability();
            });
        });
    }

    function showManagedReservation(reservation) {
        var isActive = reservation.status === "Confirmed" && reservation.checkIn >= toIsoDate(new Date());
        document.getElementById("manage-result").hidden = false;
        document.getElementById("manage-title").textContent =
            reservation.confirmationNumber + (reservation.status === "Cancelled" ? " (Cancelled)" : "");
        fillSummary(document.getElementById("manage-summary"), reservation);
        document.getElementById("change-dates-form").hidden = !isActive;
        document.getElementById("cancel-reservation-btn").hidden = !isActive;
        document.getElementById("manage-check-in").value = reservation.checkIn;
        document.getElementById("manage-check-out").value = reservation.checkOut;
    }

    function fillSummary(list, reservation) {
        setSummary(list, [
            ["Room", reservation.roomName],
            ["Guest", reservation.guestName],
            ["Check-in", formatDate(reservation.checkIn) + ", 3:00 PM"],
            ["Check-out", formatDate(reservation.checkOut) + ", 10:00 AM"],
            ["Guests", String(reservation.guests)],
            ["Total", formatMoney(reservation.total)]
        ]);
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

    // ===== AI concierge =====

    /**
     * Chat box (bottom-right). Sends the conversation to POST /api/concierge, which asks
     * Claude on the server. The greeting is display-only; `history` holds only real turns
     * (guest, concierge, guest, ...) because the API expects them to alternate.
     */
    function initConcierge() {
        var toggle = document.getElementById("concierge-toggle");
        var panel = document.getElementById("concierge-panel");
        if (!toggle || !panel) return;

        var closeButton = document.getElementById("concierge-close");
        var list = document.getElementById("concierge-messages");
        var form = document.getElementById("concierge-form");
        var input = document.getElementById("concierge-input");
        var sendButton = form.querySelector('button[type="submit"]');
        var history = [];

        addBubble("assistant", "Hi! I'm the Ernestine House AI concierge, an automated chatbot. Ask me about " +
            "our rooms, prices, availability for your dates, breakfast, or things to do on Beale Street. " +
            "For anything important, the front desk can confirm at " + FRONT_DESK + ".");

        function setOpen(open) {
            panel.hidden = !open;
            toggle.hidden = open;
            toggle.setAttribute("aria-expanded", String(open));
            if (open) input.focus(); else toggle.focus();
        }
        toggle.addEventListener("click", function () { setOpen(true); });
        // "AI Concierge" link in the top menu opens the same chat box.
        document.querySelectorAll("[data-open-concierge]").forEach(function (link) {
            link.addEventListener("click", function (event) {
                event.preventDefault();
                setOpen(true);
            });
        });
        closeButton.addEventListener("click", function () { setOpen(false); });
        panel.addEventListener("keydown", function (event) {
            if (event.key === "Escape") setOpen(false);
        });

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            var text = input.value.trim();
            if (!text || sendButton.disabled) return;

            input.value = "";
            addBubble("user", text);
            history.push({ role: "user", text: text });
            var typing = addBubble("assistant typing", "Checking...");
            sendButton.disabled = true;

            apiRequest("/api/concierge", "POST", { messages: history.slice(-19) }).then(function (result) {
                typing.remove();
                sendButton.disabled = false;
                if (result.ok && result.data && result.data.reply) {
                    history.push({ role: "assistant", text: result.data.reply });
                    addBubble("assistant", result.data.reply);
                } else {
                    // Drop the unanswered question so the history keeps alternating.
                    history.pop();
                    addBubble("assistant error", errorText(result));
                }
                input.focus();
            });
        });

        function addBubble(kind, text) {
            var bubble = el("p", "concierge-bubble " + kind.split(" ").map(function (k) {
                return "concierge-" + k;
            }).join(" "), text);
            list.append(bubble);
            list.scrollTop = list.scrollHeight;
            return bubble;
        }
    }

    // ===== Helpers =====

    /** fetch() wrapper: resolves to { ok, status, data } and never rejects. */
    function apiRequest(url, method, body) {
        var options = { method: method || "GET", headers: {} };
        if (body !== undefined) {
            options.headers["Content-Type"] = "application/json";
            options.body = JSON.stringify(body);
        }
        return fetch(url, options)
            .then(function (response) {
                return response.text().then(function (text) {
                    var data = null;
                    try { data = text ? JSON.parse(text) : null; } catch (e) { data = null; }
                    return { ok: response.ok, status: response.status, data: data };
                });
            })
            .catch(function () {
                return { ok: false, status: 0, data: null };
            });
    }

    function errorText(result) {
        if (result.status === 0) return "We couldn't reach the hotel system. Please try again or call " + FRONT_DESK + ".";
        if (result.status === 429) return "Too many attempts. Please wait a minute and try again.";
        var data = result.data || {};
        if (data.message) return data.message;
        if (data.errors) {
            var first = Object.keys(data.errors)[0];
            if (first) return data.errors[first][0];
        }
        return "Something went wrong. Please try again.";
    }

    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    }

    function priceTag(amount) {
        var price = el("span", "price", formatMoney(amount));
        price.append(el("small", "", "/night"));
        return price;
    }

    function setSummary(list, rows) {
        list.replaceChildren();
        rows.forEach(function (row) {
            list.append(el("dt", "", row[0]), el("dd", "", row[1]));
        });
    }

    /** yyyy-mm-dd in the visitor's local time (toISOString would use UTC and can be a day off). */
    function toIsoDate(date) {
        var month = String(date.getMonth() + 1).padStart(2, "0");
        var day = String(date.getDate()).padStart(2, "0");
        return date.getFullYear() + "-" + month + "-" + day;
    }

    function parseIsoDate(iso) {
        var parts = iso.split("-").map(Number);
        return new Date(parts[0], parts[1] - 1, parts[2]);
    }

    function addDays(iso, days) {
        var date = parseIsoDate(iso);
        date.setDate(date.getDate() + days);
        return toIsoDate(date);
    }

    function nightsBetween(checkIn, checkOut) {
        return Math.round((parseIsoDate(checkOut) - parseIsoDate(checkIn)) / 86400000);
    }

    function formatDate(iso) {
        return parseIsoDate(iso).toLocaleDateString("en-US", { weekday: "short", month: "short", day: "numeric" });
    }

    function formatMoney(amount) {
        return "$" + Number(amount).toLocaleString("en-US", { maximumFractionDigits: 2 });
    }

    function showMessage(element, text, isError) {
        element.textContent = text;
        element.classList.toggle("error", Boolean(isError));
    }
})();
