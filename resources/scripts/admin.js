/**
 * Staff portal interactivity for admin.html.
 * Sign-in is real: POST /api/auth/login checks the password on the server and
 * sets an HttpOnly cookie. Every data call below hits a staff-only ([Authorize])
 * endpoint; if the server answers 401 the portal drops back to the login form.
 */
(function () {
    "use strict";

    var currentUser = null;
    var reservations = [];
    var calendarMonth = null; // first day of the month being shown
    var selectedDay = null;   // yyyy-mm-dd

    document.addEventListener("DOMContentLoaded", function () {
        initLogin();
        initLogout();
        initSectionNav();
        initCalendar();
        initPricingForm();
        initAccountForm();
        checkSession();
    });

    // ===== Session =====

    function checkSession() {
        apiRequest("/api/auth/me").then(function (result) {
            if (result.ok) showDashboard(result.data);
            else showLogin();
        });
    }

    function showLogin(message) {
        currentUser = null;
        document.getElementById("dashboard-view").hidden = true;
        document.getElementById("login-view").hidden = false;
        document.getElementById("login-error").textContent = message || "";
        document.getElementById("staff-username").focus();
    }

    function showDashboard(user) {
        currentUser = user;
        document.getElementById("login-view").hidden = true;
        document.getElementById("dashboard-view").hidden = false;
        document.getElementById("signed-in-as").textContent = "Signed in as " + user.username;
        showSection(location.hash.replace("#", "") || "status");
    }

    function initLogin() {
        var form = document.getElementById("login-form");
        var errorEl = document.getElementById("login-error");

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            var username = document.getElementById("staff-username").value.trim();
            var password = document.getElementById("staff-password").value;

            if (!username || !password) {
                errorEl.textContent = "Enter a username and password.";
                return;
            }

            errorEl.textContent = "";
            apiRequest("/api/auth/login", "POST", { username: username, password: password }).then(function (result) {
                if (!result.ok) {
                    errorEl.textContent = errorText(result);
                    return;
                }
                form.reset();
                showDashboard(result.data);
            });
        });
    }

    function initLogout() {
        document.getElementById("logout-btn").addEventListener("click", function () {
            apiRequest("/api/auth/logout", "POST").then(function () {
                showLogin();
            });
        });
    }

    // ===== Sidebar sections =====

    var sectionLoaders = {
        status: loadRoomStatus,
        reservations: loadReservations,
        rooms: loadRoomsAndPricing,
        account: loadAccount
    };

    function initSectionNav() {
        document.querySelectorAll(".admin-nav a[data-section]").forEach(function (link) {
            link.addEventListener("click", function (event) {
                event.preventDefault();
                showSection(link.dataset.section);
            });
        });
    }

    function showSection(name) {
        if (!sectionLoaders[name]) name = "status";

        document.querySelectorAll(".admin-section").forEach(function (section) {
            var isActive = section.id === "section-" + name;
            section.hidden = !isActive;
            if (isActive) document.getElementById("section-title").textContent = section.dataset.title;
        });
        document.querySelectorAll(".admin-nav a[data-section]").forEach(function (link) {
            link.classList.toggle("active", link.dataset.section === name);
        });
        history.replaceState(null, "", "#" + name);
        sectionLoaders[name]();
    }

    // ===== Room Status =====

    function loadRoomStatus() {
        staffRequest("/api/rooms/status").then(function (data) {
            if (!data) return;
            var counts = { occupied: 0, vacant: 0, "out-of-service": 0 };
            var grid = document.getElementById("room-status-grid");
            grid.replaceChildren();

            data.rooms.forEach(function (room) {
                counts[room.status] += 1;
                var tile = el("div", "room-tile room-tile-" + room.status);
                tile.append(
                    el("span", "room-tile-number", room.number),
                    el("strong", "", room.name),
                    el("span", "room-tile-status", statusLabel(room.status))
                );
                if (room.status === "occupied") {
                    tile.append(el("span", "room-tile-detail",
                        room.currentGuest + " · " + room.currentConfirmation + " · out " + formatDate(room.currentCheckOut)));
                }
                grid.append(tile);
            });

            document.getElementById("count-occupied").textContent = counts.occupied;
            document.getElementById("count-vacant").textContent = counts.vacant;
            document.getElementById("count-out-of-service").textContent = counts["out-of-service"];
            document.getElementById("status-heading").textContent = "Tonight — " + formatDate(data.date);
        });
    }

    function statusLabel(status) {
        return status === "out-of-service" ? "Out of service" : status === "occupied" ? "Occupied" : "Vacant";
    }

    // ===== Reservations calendar =====

    function initCalendar() {
        var today = parseIsoDate(toIsoDate(new Date()));
        calendarMonth = new Date(today.getFullYear(), today.getMonth(), 1);
        selectedDay = toIsoDate(today);

        document.getElementById("cal-prev").addEventListener("click", function () {
            calendarMonth = new Date(calendarMonth.getFullYear(), calendarMonth.getMonth() - 1, 1);
            renderCalendar();
        });
        document.getElementById("cal-next").addEventListener("click", function () {
            calendarMonth = new Date(calendarMonth.getFullYear(), calendarMonth.getMonth() + 1, 1);
            renderCalendar();
        });
        document.getElementById("reservation-filter").addEventListener("change", renderReservationTable);
    }

    function loadReservations() {
        staffRequest("/api/reservations").then(function (data) {
            if (!data) return;
            reservations = data;
            renderCalendar();
            renderReservationTable();
        });
    }

    function renderCalendar() {
        var calendar = document.getElementById("calendar");
        var year = calendarMonth.getFullYear();
        var month = calendarMonth.getMonth();
        var today = toIsoDate(new Date());

        document.getElementById("cal-month").textContent =
            calendarMonth.toLocaleDateString("en-US", { month: "long", year: "numeric" });

        calendar.replaceChildren();
        ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"].forEach(function (name) {
            calendar.append(el("div", "calendar-weekday", name));
        });

        for (var blank = 0; blank < calendarMonth.getDay(); blank++) {
            calendar.append(el("div", "calendar-blank"));
        }

        var daysInMonth = new Date(year, month + 1, 0).getDate();
        for (var day = 1; day <= daysInMonth; day++) {
            var iso = toIsoDate(new Date(year, month, day));
            var booked = reservations.filter(function (r) { return isStayingNight(r, iso); }).length;

            var cell = el("button", "calendar-day");
            cell.type = "button";
            cell.dataset.date = iso;
            if (iso === today) cell.classList.add("is-today");
            if (iso === selectedDay) cell.classList.add("is-selected");
            if (booked > 0) cell.classList.add("has-bookings");
            cell.setAttribute("aria-label", formatDate(iso) + ": " + booked + " of 14 rooms booked");
            cell.append(el("span", "calendar-date", String(day)), el("span", "calendar-count", booked ? booked + "/14" : ""));
            cell.addEventListener("click", onDayClick);
            calendar.append(cell);
        }
    }

    function onDayClick(event) {
        selectedDay = event.currentTarget.dataset.date;
        document.getElementById("reservation-filter").value = "day";
        renderCalendar();
        renderReservationTable();
    }

    function renderReservationTable() {
        var filter = document.getElementById("reservation-filter").value;
        var today = toIsoDate(new Date());
        var heading = document.getElementById("reservations-heading");
        var rows;

        if (filter === "day") {
            heading.textContent = "Reservations for " + formatDate(selectedDay);
            // Guests staying that night plus guests checking out that morning.
            rows = reservations.filter(function (r) {
                return r.status === "Confirmed" && r.checkIn <= selectedDay && selectedDay <= r.checkOut;
            });
        } else if (filter === "upcoming") {
            heading.textContent = "Upcoming & current reservations";
            rows = reservations.filter(function (r) { return r.status === "Confirmed" && r.checkOut >= today; });
        } else if (filter === "past") {
            heading.textContent = "Past reservations";
            rows = reservations.filter(function (r) { return r.status === "Confirmed" && r.checkOut < today; });
        } else if (filter === "cancelled") {
            heading.textContent = "Cancelled reservations";
            rows = reservations.filter(function (r) { return r.status === "Cancelled"; });
        } else {
            heading.textContent = "All reservations";
            rows = reservations.slice();
        }

        var body = document.getElementById("reservations-body");
        body.replaceChildren();
        if (rows.length === 0) {
            var empty = el("tr");
            var cell = el("td", "", "No reservations.");
            cell.colSpan = 11;
            empty.append(cell);
            body.append(empty);
            return;
        }

        rows.forEach(function (r) {
            var status = r.status;
            if (filter === "day" && r.checkIn === selectedDay) status += " · Arriving";
            if (filter === "day" && r.checkOut === selectedDay) status += " · Departing";

            var tr = el("tr");
            [
                r.confirmationNumber, r.guestName, r.guestEmail, r.guestPhone || "—", r.roomNumber, r.bookedAs,
                formatDate(r.checkIn), formatDate(r.checkOut), String(r.guests), formatMoney(r.total), status
            ].forEach(function (value) { tr.append(el("td", "", value)); });
            body.append(tr);
        });
    }

    function isStayingNight(reservation, iso) {
        return reservation.status === "Confirmed" && reservation.checkIn <= iso && iso < reservation.checkOut;
    }

    // ===== Rooms & Pricing =====

    function loadRoomsAndPricing() {
        apiRequest("/api/room-types").then(function (result) {
            if (!result.ok) return;
            result.data.forEach(function (type) {
                var input = document.querySelector("#pricing-form [data-type-key='" + type.key + "']");
                if (input) {
                    input.value = type.pricePerNight;
                    input.dataset.description = type.description;
                }
            });
        });

        staffRequest("/api/rooms/status").then(function (data) {
            if (!data) return;
            var body = document.getElementById("rooms-body");
            body.replaceChildren();
            data.rooms.forEach(function (room) { body.append(roomRow(room)); });
        });
    }

    function roomRow(room) {
        var tr = el("tr");
        var name = el("input");
        name.type = "text";
        name.value = room.name;
        name.maxLength = 80;
        name.setAttribute("aria-label", "Name for room " + room.number);

        var description = el("input");
        description.type = "text";
        description.value = room.description;
        description.maxLength = 300;
        description.setAttribute("aria-label", "Description for room " + room.number);

        var outOfService = el("input");
        outOfService.type = "checkbox";
        outOfService.checked = room.outOfService;
        outOfService.className = "checkbox";
        outOfService.setAttribute("aria-label", "Room " + room.number + " out of service");

        var save = el("button", "btn btn-outline btn-small", "Save");
        save.type = "button";
        save.addEventListener("click", function () {
            var message = document.getElementById("rooms-message");
            staffRequest("/api/rooms/" + room.id, "PUT", {
                name: name.value.trim(),
                description: description.value.trim(),
                outOfService: outOfService.checked
            }, message).then(function (data) {
                if (data) showMessage(message, "Saved " + data.name + ".", false);
            });
        });

        var cells = [el("td", "", room.number), el("td", "", room.typeName), el("td"), el("td"), el("td"), el("td")];
        cells[2].append(name);
        cells[3].append(description);
        cells[4].append(outOfService);
        cells[5].append(save);
        tr.append.apply(tr, cells);
        return tr;
    }

    function initPricingForm() {
        var form = document.getElementById("pricing-form");
        var message = document.getElementById("pricing-message");

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            if (!form.reportValidity()) return;

            var inputs = Array.prototype.slice.call(form.querySelectorAll("[data-type-key]"));
            Promise.all(inputs.map(function (input) {
                return staffRequest("/api/room-types/" + input.dataset.typeKey, "PUT", {
                    description: input.dataset.description || "",
                    pricePerNight: Number(input.value)
                }, message);
            })).then(function (results) {
                if (results.every(Boolean)) showMessage(message, "Prices saved. The public site now shows the new rates.", false);
            });
        });
    }

    // ===== My Account =====

    function loadAccount() {
        document.getElementById("account-username").value = currentUser ? currentUser.username : "";
    }

    function initAccountForm() {
        var form = document.getElementById("account-form");
        var message = document.getElementById("account-message");

        form.addEventListener("submit", function (event) {
            event.preventDefault();
            if (!form.reportValidity()) return;

            if (form.newPassword.value !== form.confirmPassword.value) {
                showMessage(message, "New password and confirmation don't match.", true);
                return;
            }

            staffRequest("/api/auth/credentials", "PUT", {
                currentPassword: form.currentPassword.value,
                newUsername: form.newUsername.value.trim(),
                newPassword: form.newPassword.value || null
            }, message).then(function (data) {
                if (!data) return;
                currentUser = data;
                document.getElementById("signed-in-as").textContent = "Signed in as " + data.username;
                form.reset();
                loadAccount();
                showMessage(message, "Saved. Use your new login next time you sign in.", false);
            });
        });
    }

    // ===== Helpers =====

    /**
     * Calls a staff-only endpoint. Resolves to the response data, or null on
     * failure (shown in messageEl if given). A 401 means the session ended,
     * so the portal returns to the login form.
     */
    function staffRequest(url, method, body, messageEl) {
        return apiRequest(url, method, body).then(function (result) {
            if (result.status === 401) {
                showLogin("Your session has ended. Please sign in again.");
                return null;
            }
            if (!result.ok) {
                if (messageEl) showMessage(messageEl, errorText(result), true);
                return null;
            }
            return result.data || {};
        });
    }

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
        if (result.status === 0) return "Can't reach the server. Is MyApp running?";
        if (result.status === 429) return "Too many attempts. Wait a minute and try again.";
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

    function toIsoDate(date) {
        var month = String(date.getMonth() + 1).padStart(2, "0");
        var day = String(date.getDate()).padStart(2, "0");
        return date.getFullYear() + "-" + month + "-" + day;
    }

    function parseIsoDate(iso) {
        var parts = iso.split("-").map(Number);
        return new Date(parts[0], parts[1] - 1, parts[2]);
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
