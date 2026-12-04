# Ernestine House — Project Notes

MIS 321 Group 6 final project: a boutique hotel website with public booking
and a staff-only admin portal for managing rooms, pricing, and reservations.

## Ground rules from the team

- **Stack is fixed:** HTML, CSS, vanilla JS front end; ASP.NET Core (.NET)
  backend; SQL database (SQL Server hosted on MonsterASP.NET's free plan, via
  `Microsoft.Data.SqlClient`); AI concierge via Anthropic's official `Anthropic`
  NuGet package (Claude). Do **not** add new frameworks,
  libraries, build tools, or languages beyond what is already in the repo,
  with one approved exception: **Bootstrap 5** (see below).
- **Bootstrap is allowed when it's quicker** and still looks good. Load it
  from the jsDelivr CDN (no npm/build step), *before* `styles.css` so our
  palette wins. Map Bootstrap's colors to our `:root` tokens (purples/blues)
  instead of shipping default Bootstrap blue. Good fits: grids, forms,
  tables, modals, alerts. Don't restyle a component half in Bootstrap and
  half in custom CSS. Existing hand-written components don't need to be
  converted. Bootstrap is **not loaded yet**; add it the first time it saves
  real time.
- **Keep the file count small.** We demo to the client every meeting, so the
  site must stay easy to navigate. Prefer sections inside existing pages over
  new pages; avoid one-file-per-feature sprawl.
- **Every design decision must trace back to a client need** (see "Client pain
  points" below). Don't add features, sections, or decoration the client
  didn't ask for. Functionality first, decoration after.
- **Ask before major changes** (new pages/files, restructuring, backend
  architecture). Small content/style updates are fine to just do.
- **Every change must work on every device**: phones (360px and up),
  tablets, laptops, and desktops, for **both** the guest site and the staff
  portal. A change isn't done until it passes the responsive checklist under
  "Front-end conventions".

## Running it

> **Staff portal login** (`http://localhost:5069/admin.html`)
> - Username: `wosborne01`
> - Password: `!1234567`
>
> If it doesn't work, someone changed it under **My Account**. See
> "To reset everything" below.

```
cd MyApp
dotnet run --launch-profile http      # then open http://localhost:5069
```

The pages must be opened **through MyApp** (not by double-clicking the HTML
files), because they call the API on the same site. Staff portal:
`http://localhost:5069/admin.html`.

**Viewing on a phone or tablet** on the same Wi-Fi (useful for client demos):

```
cd MyApp
dotnet run --launch-profile http --urls http://0.0.0.0:5069
```

Then open `http://<this-computer's-IP>:5069` on the device. Find the IP with
`ipconfig` (IPv4 Address). Allow the Windows Firewall prompt the first time.
For a quick check without a device, use the browser's device toolbar
(F12 → Ctrl+Shift+M).

**Dev staff login** (seeded from `MyApp/appsettings.Development.json` on
first run): username `wosborne01`, password `!1234567`. Staff can change
their own username/password under **My Account** in the portal, and the
change is saved. Never put real staff passwords in a committed config file.

**Data is saved in a SQL Server database on MonsterASP.NET** (free plan,
EU datacenter; tables `RoomTypes`, `Rooms`, `Reservations`, `Staff`). Every
teammate's copy of the app talks to the same database, so everyone sees the
same bookings. Azure SQL was tried first (2026-11-10) but neither the
Culverhouse nor the Azure for Students subscription could create a SQL
server (provider not registered / no regional capacity). The code works with
any SQL Server, so moving to Azure or another host later only changes the
connection string.

Each machine needs the connection string once (it is **never** committed;
ask the teammate who owns the MonsterASP account for it privately):

```
cd MyApp
dotnet user-secrets set "ConnectionStrings:Hotel" 'Server=dbXXXX.public.databaseasp.net,1433;Database=dbXXXX;User ID=dbXXXX;Password=<db password>;Encrypt=True;TrustServerCertificate=True;'
```

Use the **database** login/password (the `db…` user from the MonsterASP
control panel → Databases → Remote access), not the MonsterASP account
password. Use single quotes in PowerShell so `$`/`!` in the password survive.
`TrustServerCertificate=True` is needed because the host's certificate isn't
trusted by the driver. Remote access must stay **Enabled** in the control
panel. Several failed logins block your IP for 24 hours, so don't retry a
"Login failed" error in a loop. Without the connection string the app stops
at startup and prints the command above.

On first start against an empty database, the app creates the tables and
seeds the 14 rooms, prices, staff login, and, in Development, a few fake
sample reservations (`Hotel:SeedSampleReservations`). **To reset
everything** (including a forgotten password), drop the four tables
(`DROP TABLE dbo.Reservations, dbo.Rooms, dbo.Staff, dbo.RoomTypes;`) from
the MonsterASP control panel's database tools or SSMS, then restart the app.

**AI concierge key (optional):** the chat box on the guest page uses Claude
(Anthropic). Each machine that should run it needs the API key once, sent
privately by the teammate who owns the Anthropic Console account (every chat
message on any machine bills that account; it has a monthly spending limit):

```
cd MyApp
dotnet user-secrets set "Anthropic:ApiKey" 'sk-ant-...'
```

Without the key the site works normally and the chat box shows "call
(901) 555-0197" instead.

## Git / GitHub workflow

- Repo: `github.com/tahyde/Final_Project_Group_10` (renamed from
  `..._Group_6`; GitHub still redirects the old URL). Feature work happens
  on `testtry`, and `main` gets it through pull requests.
- **Before pushing, always `git pull`** (or fetch + merge) so teammates'
  commits are merged in first. A rejected push means someone pushed first:
  merge, check the result, then push again. Never force-push a shared branch.
- **Never commit build output or local data.** `MyApp/bin/`, `MyApp/obj/`,
  and `MyApp/App_Data/` are git-ignored by `MyApp/.gitignore`. `obj/` used to
  be tracked and caused conflicts between machines; it was untracked on
  2026-10-12. If `git status` suddenly lists `bin/`/`obj/`/`App_Data/`, check
  that `MyApp/.gitignore` still exists.
- **The repo lives in OneDrive.** If source files ever go missing on disk
  (they did once, on 2026-10-12: `MyApp/Auth`, `Controllers`, `Data`, and
  `Models` were emptied), don't recreate them by hand. Run
  `git restore <path>` to bring back the committed versions. Consider pausing
  OneDrive sync while running git commands.

## Current state

Two pages only (team decision, ask before adding a third): `Index.html` for
guests, `admin.html` for staff. Both are served by MyApp, which also hosts
the API.

```
Index.html                     Guest site: hero + booking widget, live list of
                                5 bookable options (no room numbers), booking
                                dialog with on-screen confirmation number,
                                amenities, about, "My Reservation" (look up /
                                change dates / cancel), footer, AI concierge
                                chat (bottom-right button + "AI Concierge" in
                                the top menu; any link with
                                `data-open-concierge` opens it)
admin.html                     Staff portal: login + sidebar sections
                                Room Status | Reservations (calendar) |
                                Rooms & Pricing | My Account. "Payment
                                Settings" and "Staff Accounts" links exist but
                                are hidden (`<li hidden>`) until needed.
resources/styles/styles.css    Single shared stylesheet for both pages
resources/scripts/index.js     Guest page behavior + API calls
resources/scripts/admin.js     Staff portal behavior + API calls
resources/images/ernestine-house.png  About-section illustration (drawn
                                in code, 1600x1000; night view of the hotel)
MyApp/Program.cs               Startup: DI, cookie auth (the security gate),
                                rate limiting, serves the 2 pages + resources/
MyApp/Controllers/             API endpoints (see table below);
                                ConciergeController = AI chat (Claude)
MyApp/Models/HotelModels.cs    RoomType, Room, Reservation records
MyApp/Data/HotelStore.cs       Rooms/prices/reservations (SQL queries);
                                holds the double-booking guard.
MyApp/Data/SqlDatabase.cs      Connection string, table creation, the
                                booking lock (BeginLocked), Command helper.
MyApp/Auth/                    StaffAccount / StaffStore: hashed passwords
                                (PasswordHasher), seeded from config on first
                                run, credential changes. Stored in dbo.Staff.
```

Note the entry file is capitalized `Index.html` (matches the original repo
file). Keep that casing in links, or rename deliberately — Linux-based
hosts (including most .NET deployment targets) are case-sensitive about
static file paths, unlike Windows.

### API

| Method & route                            | Who    | Purpose |
|-------------------------------------------|--------|---------|
| GET  `/api/availability?checkIn=&checkOut=` | Public | Bookable options + free-room count + status; no room numbers/ids |
| GET  `/api/room-types`                    | Public | Types and nightly prices |
| POST `/api/reservations`                  | Public | Book an `optionKey`; server assigns the room; 409 if none left |
| POST `/api/reservations/lookup`           | Public | Find booking by confirmation # + email |
| PUT  `/api/reservations/{conf}`           | Public | Change dates (needs email) |
| POST `/api/reservations/{conf}/cancel`    | Public | Cancel (needs email) |
| GET  `/api/reservations`                  | Staff  | Every reservation with guest details |
| GET  `/api/rooms/status`                  | Staff  | Occupied / vacant / out-of-service tonight |
| PUT  `/api/rooms/{id}`                    | Staff  | Edit name/description, out-of-service |
| PUT  `/api/room-types/{key}`              | Staff  | Edit price/description |
| POST `/api/auth/login`, `/logout`         | —      | Staff sign in/out (cookie) |
| GET  `/api/auth/me`, PUT `/api/auth/credentials` | Staff | Session check, change username/password |
| POST `/api/concierge`                     | Public | AI concierge: `{messages:[{role,text}]}` → `{reply}`; 503 if no API key; 10/min per IP |

### Where the client's pain points are handled (for demos)

- **Double booking:** `HotelStore.Book` / `ChangeDates` pick a free room and
  save in one locked step. Tested: 10 simultaneous requests for one room
  produce exactly 1 booking and 9 "just booked" (409) replies. 4 simultaneous
  Suite bookings (3 suites) produce 3 bookings in 3 different rooms and 1
  409. Re-tested against the SQL database on 2026-11-10 with the same results.
  The guest page also refreshes availability every 30 s and right after any
  failed booking. Stays are `[checkIn, checkOut)`, so same-day turnover works.
- **Security:** `Program.cs` "STAFF SECURITY GATE" (HttpOnly, SameSite=Strict
  cookie) + `[Authorize]` on every staff action in `MyApp/Controllers`.
  Without the cookie those endpoints return 401 with no data. admin.html
  itself holds no data. Login is rate limited (5/min per IP), and changing a
  password invalidates old sessions (security stamp). Only `Index.html`,
  `admin.html`, and `resources/` are served; config/source files 404.
- **Reliability:** if the API can't be reached, the guest page shows "call
  (901) 555-0197 to book" instead of a broken list. Real uptime depends on
  hosting (not done yet). The free database host has no uptime guarantee; a
  paid host would be needed for a real launch.
- **Usability:** dates default to tonight, and guests choose from 5 options
  instead of 14 rooms. It's Book → name/email → Confirm (2 clicks + typing).
- **AI concierge (usability):** answers questions about rooms, prices,
  amenities, and Memphis, and checks **live availability** with a read-only
  tool (`check_availability` → `HotelStore.GetAvailability`). Hotel facts and
  current prices are rebuilt from the database for every message, so staff
  price edits show up immediately. It **cannot book, change, or cancel**, never
  sees guest data or room numbers, and points guests to the booking form /
  "My Reservation". Model `claude-opus-5-5` at low effort, with server-side
  refusal fallback. Tested 2026-11-10: check-in times, availability (matched
  the DB), weekend pricing, unknown policy (pets → "call the front desk"),
  off-topic request declined, room-number/booking request redirected.
- **Maintainability:** staff edit prices, room names/descriptions, and
  out-of-service status in the portal. The guest page reads everything from
  the API, so nothing is hardcoded twice anymore.

## Client requirements (from client Q&A)

### Hotel info
- **Name:** Ernestine House
- **Address:** 197 Beale St, Memphis TN 38103
- **Phone:** any 901 (Memphis) number — currently `(901) 555-0197`
- **Email:** info@ernestinehouse.com
- **Check-in:** 3:00 PM · **Check-out:** 10:00 AM
- **Color scheme:** purples and blues (set via `:root` tokens in styles.css)
- **Logo:** none provided. A text logo is fine; don't spend effort on a logo
  at the expense of functionality.
- **Fonts/images/design style:** no client preference. Dribbble.com suggested
  for inspiration.
- **About us (client copy):** "Ernestine House is a 14-room boutique hotel a
  few blocks off Beale Street. We lean hard into Memphis's soul and blues
  heritage, live music in the lobby Thursday nights, decor and room touches
  that nod to that history. The perfect place to stay for your Memphis
  experience."
- **Footer:** no requirements; currently contact info, check-in/out times,
  quick links, staff login link.

### Rooms (14 total)
| Type     | Count | Price/night | Notes                                   |
|----------|-------|-------------|-----------------------------------------|
| Standard | 8     | $135        |                                         |
| Suite    | 3     | $185        |                                         |
| Themed   | 3     | $220        | One each: GloRilla, Elvis, Justin Timberlake |

### Amenities
- Live music in the lobby on Thursday nights
- Complimentary breakfast: continental on weekdays; "Beale Street Breakfast"
  on weekends (BBQ-spiced grits, coffee from local roasters)
- Late checkout on festival weekends (e.g. Mempho Music Festival). We may
  invent festival weekend dates/times for sample data.

### Client pain points (prioritize in this order)
1. **Double booking:** a room must become unavailable the instant it is booked.
2. **Reliability:** downtime before Mempho Music Festival loses customers.
3. **Security:** staff login must be gated, and we must be able to *show the
   client where* the gate is and what stops guests from reaching staff pages.
4. **Usability:** minimize clicks from landing page to a booked room.
5. **Maintainability:** staff edit rooms/prices themselves, no code changes.

### Guest booking behavior
- **Guests never see room numbers.** They book an *option*; staff tell them
  their room number at check-in. The options are:
  - **Standard Room** and **Suite**: booked by type (rooms are
    interchangeable).
  - **Each themed room separately** (GloRilla, Elvis, Justin Timberlake),
    because each theme is a different experience. Decided with the team
    2026-10-12.
- **Badges** (client wants scarcity to encourage booking):
  - Standard/Suite with 2+ free: "N available".
  - Exactly 1 free: **"Only 1 left!"**
  - A themed room that's free: **"Limited availability"** (not "1 left").
- Sold-out options **stay listed** but show a **"Reserved" marker** and a
  **greyed-out, disabled Book button**. Guests can never start a booking on
  an unavailable option.
- Availability must be enforced on the **server/database**, not just the UI
  (the UI greying-out is for usability; the DB is the real guard against two
  guests booking the same room/dates at once).
- After booking, show the **confirmation number on screen**. Confirmation
  email is a nice-to-have, not required this sprint.
- **Cancel/modify reservation** (by confirmation number): requested but
  outside the original sprint scope. Add only if it doesn't compromise core
  booking.

### Room assignment rules (current behavior)
- On booking, the server assigns the **first free room in room-number order**
  for the *whole* stay (one room for all nights, no mid-stay moves). Check
  and assignment happen in the same locked step as the double-booking guard.
- "Free" = not out of service and no overlapping confirmed stay. An option's
  available count is the number of such rooms, so the badge always matches
  what booking will actually do.
- **Changing dates:** the guest keeps their current room if it's free for the
  new dates; otherwise they move to the first free room of the same option.
  If none are free, the original booking is left unchanged.
- Staff see the assigned room number ("Room #") and what the guest booked
  ("Booked as") in the Reservations table and on the Room Status board.
- Which types are booked per-room vs. per-type is set by
  `IndividuallyBookedTypes` in `HotelStore.cs` (currently just `themed`).

### Room assignment: open questions for later sprints
Not built. Raise these with the team/client before building:
- **Fragmentation:** first-fit can leave free nights split across rooms. Example:
  every Standard is free *some* night this week, but no single room is free
  for a 3-night stay, so we'd show "Reserved" even though staff could make it
  work by moving guests. Options: smarter assignment (best-fit), or let staff
  reassign rooms.
- **Staff room reassignment:** a "move to room #" action in the portal for
  upgrades, maintenance, or fixing fragmentation.
- **Out of service with future bookings:** marking a room out of service
  doesn't move guests already booked into it. We could auto-move them to
  another free room of the same type, or warn staff.
- **Assign at booking vs. at check-in:** we assign at booking (simple, and
  staff can see it immediately). Alternatively we could only reserve
  *capacity* per type and assign the real room at check-in. That's more
  flexible but a bigger change.
- **Themed upsell:** when a themed room is reserved, suggest another theme for
  the same dates.

### Staff portal (admin.html)
Staff must be able to:
- Edit room info and prices
- Mark rooms as out of service
- View all reservations, past and upcoming, clearly (client suggested a
  calendar view where you click a day to see its reservations)
- See a room status board: all 14 rooms as occupied / vacant /
  out-of-service at a glance
- See each booking's confirmation number and guest details (name, email,
  dates, room, etc.)

Organization of these views is up to the team.

### AI concierge
- Built 2026-11-10 (was deferred from the first sprint). See "Where the
  client's pain points are handled" above and `ConciergeController.cs`.
- Its facts live in `BuildSystemPrompt()` in `ConciergeController.cs`. If the
  hotel's info (amenities, times, contact) changes, update it there **and** in
  `Index.html`. Room names/prices come from the database automatically.

## Planned architecture / next steps

- **Backend:** ASP.NET Core in `MyApp/`, serving both the pages and the API
  (decided). Controllers go in `MyApp/Controllers/`.
- **Database (connected 2026-11-10):** SQL Server on MonsterASP.NET. `HotelStore` and
  `StaffStore` run plain parameterized SQL through `SqlDatabase`; the
  controllers didn't change. Tables are created by
  `SqlDatabase.CreateTablesIfMissing()`.
- **Double booking in SQL:** `Book`, `ChangeDates`, `Cancel`, and room edits
  call `SqlDatabase.BeginLocked`: a SERIALIZABLE transaction plus an
  exclusive `sp_getapplock`, so the overlap check and the INSERT/UPDATE are
  one step even across several app servers. Never split them into separate
  calls or drop the lock.
- **Before deploying:** move the seed staff password out of committed config
  (environment variable or user-secrets), and serve over HTTPS (the cookie is
  already HTTPS-only outside Development).
- **Nice-to-haves not built:** confirmation email, festival-weekend late
  checkout dates/data, staff-side cancel/edit of reservations.
- **Confirmation email: planned, deferred by the team (2026-10-12).** Agreed
  approach when we pick it up:
  - **Sender:** a dedicated free Gmail account using an app password, sending
    through `smtp.gmail.com:587` with .NET's built-in mail sending. No new
    library.
  - **Secrets:** credentials live in `dotnet user-secrets` (`Email:Username`,
    `Email:Password`), never in the repo.
  - **Demo mode:** with no credentials set, emails are written to
    `App_Data/outbox/` instead of sent.
  - **Background sending:** emails go through a background queue with
    retries. Bookings never wait on or fail because of email.
  - **Emails:** booking confirmed, dates changed, cancelled. HTML + plain
    text, no room number.
  - **Dev safety setting:** redirect all emails to one team inbox, so fake
    `@example.com` sample addresses never get emailed (bounces get a new
    Gmail account flagged).

## Front-end conventions

- All shared visual styling lives in `resources/styles/styles.css`, split
  into commented sections (variables, header/nav, hero, booking widget,
  cards, live room options, booking dialog, manage reservation, amenities,
  about, CTA, footer, **admin portal**, responsive). Colors/spacing/fonts are
  CSS custom properties on `:root`. Adjust the palette there rather than
  hardcoding new colors.
- **Cache busting:** both pages load CSS/JS with a version tag, e.g.
  `styles.css?v=2026-11-10c`. The server also sends `Cache-Control: no-cache`,
  but browsers that saved a copy *before* that header keep using it. If a
  change to `styles.css`, `index.js`, or `admin.js` doesn't show up for
  someone, bump the `?v=` date in **both** `Index.html` and `admin.html`.
- `[hidden]` is forced to `display: none !important`, so toggling the
  `hidden` attribute always works even on elements whose class sets display.
- JS is vanilla, no framework, no build step. `index.js` and `admin.js` are
  IIFEs with small named `init*()` functions wired up on `DOMContentLoaded`.
  Each has its own small `apiRequest()` helper (fetch wrapper that never
  throws). Kept duplicated on purpose to avoid an extra file.
- Build dynamic content with `textContent` / `createElement` (the `el()`
  helper), never `innerHTML`, because room names and guest names are
  user-entered.
- Room types, prices, and room info come from the API. Don't hardcode them in
  the HTML. The newsletter form is still a placeholder (no backend).
- **Booking links:** any link that should take a guest to booking uses
  `href="#booking"` (the booking form's id). `initBookNowLinks()` in
  `index.js` handles all of them automatically:
  - If the form starts within the first screen (it's in the hero today),
    scroll to the very top of the page.
  - Otherwise, scroll so the form sits just below the sticky header.
  - Either way, the cursor goes into Check-in.

  So if the booking form is ever moved, keep `id="booking"` on it and every
  "Book Now" button keeps working. Don't hand-roll a different scroll for new
  booking buttons.
- **In-page anchors:** every element with an `id` gets `scroll-margin-top`
  (header height + a little space) in `styles.css`. Links like `#rooms` and
  `#manage` therefore stop below the sticky header instead of under it. Keep
  that rule if the header height changes; it reads `--header-height`.

### Responsive design (required for every change)

Breakpoints live in the **Responsive** section at the bottom of
`styles.css`. Add new rules for a component *there*, in the matching tier;
don't invent new breakpoints:

| Max width | Device            | What changes |
|-----------|-------------------|--------------|
| 960px     | tablet landscape  | Guest nav collapses to the hamburger menu |
| 900px     | tablet portrait   | Single-column layouts; hero text stacks above the booking form; staff sidebar becomes a top bar |
| 720px     | phone             | Forms stack, spacing tightens, staff tabs wrap to 2 rows, calendar cells shrink, dialog scrolls |
| 480px     | small phone       | Smallest type and padding tweaks |

Rules that keep it working:
- **No horizontal page scrolling, ever.** Wide content (tables) goes inside
  a `.table-scroll` wrapper, so only the table scrolls.
- **Grids and flex children that hold wide content need `min-width: 0` /
  `minmax(0, 1fr)`.** Otherwise they stretch the page (this is what broke the
  staff portal on phones).
- Prefer `repeat(auto-fill, minmax(Npx, 1fr))` grids over fixed column
  counts, so cards reflow on their own.
- Don't hide controls on small screens. Wrap them instead (e.g. the staff
  tabs). Everything a desktop user can do, a phone user can do.
- Form inputs stay at least 16px font size (smaller makes iOS zoom in on
  focus), and tap targets stay roughly 40px+ tall.
- Both pages keep `<meta name="viewport" content="width=device-width,
  initial-scale=1.0">`. Any new page needs it too.
- If Bootstrap is added later, use its grid/breakpoints *consistently with*
  the table above rather than mixing two sets of breakpoints.

**Checklist before calling a UI change done:** check the guest page **and**
the staff portal (every section: Room Status, Reservations, Rooms & Pricing,
My Account) at **375px, 768px, and desktop** in the browser's device toolbar:
- No sideways scrolling.
- Nothing cut off or overlapping.
- Every button is reachable.
- The booking dialog and "My Reservation" work.

All of the above was verified at 360, 375, 768, 1024, and 1300px on
2026-10-12.

## Adding new pages

Avoid new pages where possible (see ground rules). If one is truly needed,
reuse `resources/styles/styles.css` rather than starting a new stylesheet.
Guest-facing pages follow `Index.html`'s header/footer structure;
staff-facing pages follow `admin.html`'s `.admin-shell` sidebar +
`.admin-main` layout.
