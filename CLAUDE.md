# Harborview Hotel & Suites — Project Notes

MIS 321 Group 6 final project: a hotel website with public booking and a
staff-only admin portal for managing pricing and payment information.

## Current state

The repo is currently a **static front-end scaffold only** — there is no
backend, no database connection, and no build tooling. Everything runs by
opening the HTML files directly or serving the folder statically.

```
Index.html                     Guest-facing homepage (hero, booking widget,
                                rooms, amenities, about, footer)
admin.html                     Staff portal: login screen + dashboard shell
                                (pricing form, bookings table placeholder)
resources/styles/styles.css    Single shared stylesheet for both pages
resources/scripts/index.js     Behavior for Index.html (mobile nav, booking
                                form validation, newsletter form, footer year)
resources/scripts/admin.js     Behavior for admin.html (login/logout toggle
                                — UI-only, does not check real credentials)
```

Note the entry file is capitalized `Index.html` (matches the original repo
file). Keep that casing in links, or rename deliberately — Linux-based
hosts (including most .NET deployment targets) are case-sensitive about
static file paths, unlike Windows.

## Planned architecture

- **Backend:** ASP.NET Core (.NET) API
- **Database:** SQL (schema not yet defined)
- **Auth:** admin.html's login form is currently a client-side placeholder
  that reveals the dashboard on any non-empty submit. It must be replaced
  with a real call to a `.NET` auth endpoint (session cookie or JWT) before
  any real staff credentials are used.

Not yet decided/built: the concrete .NET project structure, the DB schema
(rooms, bookings, guests, staff, pricing, payments), and how the front end
will be served (Razor Pages/MVC serving these files vs. a separate static
site calling a Web API). Pick this before wiring up fetch() calls.

## Front-end conventions

- All shared visual styling lives in `resources/styles/styles.css`, split
  into commented sections (variables, header/nav, hero, booking widget,
  cards, amenities, about, CTA, footer, **admin portal**, responsive).
  Colors/spacing/fonts are CSS custom properties on `:root` — adjust the
  palette there rather than hardcoding new colors.
- JS is vanilla, no framework, no build step. `index.js` and `admin.js` are
  IIFEs with small named `init*()` functions wired up on `DOMContentLoaded`.
- Forms currently fake their submit behavior (booking check, login,
  newsletter) with placeholder messages/timeouts — each has a `// TODO`
  or comment marking where the real API call goes.
- Room types/prices are currently hardcoded in both `Index.html` (room
  cards) and `admin.html` (pricing form `value=` attributes). Once pricing
  comes from the database, both should read from the same source instead
  of being edited in two places.

## Adding new pages

Reuse `resources/styles/styles.css` rather than starting a new stylesheet.
Guest-facing pages should follow `Index.html`'s header/footer structure;
staff-facing pages should follow `admin.html`'s `.admin-shell` sidebar +
`.admin-main` layout.
