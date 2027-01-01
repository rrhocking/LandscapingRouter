# Landscaping Router

[![CI](https://github.com/rrhocking/LandscapingRouter/actions/workflows/build.yml/badge.svg)](https://github.com/rrhocking/LandscapingRouter/actions/workflows/build.yml)

Route planning for a small landscaping crew: weekly recurring customers (every other week, twice a month,
monthly), one-time jobs (no contracts), and quick changes on the fly. Built with **C# / .NET 10**,
**Blazor Server**, **EF Core**, and **xUnit**.

The same code runs in two modes:

| | Demo | Private |
|---|---|---|
| Data | 150 customers (30 real public places, 120 made-up "Sample customer" entries), reset on every start | Real customers |
| Time on site | Each customer's usual time (40 min to start), three-quarters of it in Nov, Dec and Jan (40 becomes 30) | Each customer's own time |
| Database | SQLite (enforced) | SQLite or SQL Server |
| Seeding | Yes | Never |
| Safe to show publicly | Yes | No |

## Run it

Prerequisite: the .NET 10 SDK. Trust the HTTPS dev certificate once: `dotnet dev-certs https --trust`

```powershell
dotnet build
dotnet test

# Demo mode (fake data)
dotnet run --project src/LandscapingRouter.Web --launch-profile Demo

# Private mode (empty database; set up your own connection string first)
dotnet run --project src/LandscapingRouter.Web --launch-profile Private
```

### Using a real database in Private mode

1. Copy `src/LandscapingRouter.Web/appsettings.Private.example.json` to `appsettings.Private.json`
   (that file is git-ignored).
2. Or keep the connection string out of files entirely by setting an environment variable
   (a double underscore stands for the colon): `ConnectionStrings__Default`.

   Note: .NET user-secrets are only loaded when the environment is named `Development`, so they are not
   used by the `Demo` and `Private` environments.

### Optional settings

| Setting | Meaning | Default |
|---|---|---|
| `App:DepotLatitude` / `App:DepotLongitude` | Where the crew's day starts and ends (the shop) | 34.0232, -84.3616 |
| `RoadRouting:ApiKey` | Key for road routing (see below). Demo mode only | not set (straight lines) |
| `Employees:EditPassphrase` | Passphrase that unlocks editing on the Employees page (Demo mode only). Set it as the application setting `Employees__EditPassphrase`, never in a file that is committed | not set (editing stays locked) |
| `Employees:ContactMessage` | Message shown above the passphrase box on the Employees page. Set it as `Employees__ContactMessage` | a short "editing is locked" line |
| `RoadRouting:BaseUrl` | Routing service address. Must be `https` | `https://api.heigit.org/openrouteservice/` |

### Road routing (Demo mode only)

By default the route is drawn as straight lines between stops and distances are straight-line distances. With a free
[openrouteservice.org](https://openrouteservice.org/) key (created in a HeiGIT account), the Demo draws the route along real roads (OpenStreetMap data)
and shows road distance and drive time.

- Set the key as an environment variable, never in a file that is committed: `RoadRouting__ApiKey` (a double underscore
  stands for the colon). On Azure, add it as an application setting on the App Service.
- It only works in **Demo** mode. In Private mode the setting is ignored, so real customer locations are never sent to an
  outside service.
- One request covers a whole day. Answers are remembered for hours, and the app limits itself to 20 requests a minute and
  1,500 a day, well under the free plan's limits (40 a minute, 2,000 a day).
- If the key is missing, the service is down or the limit is reached, the page keeps working with straight lines.
- The map credits openrouteservice.org and OpenStreetMap when a road route is shown.

## Screens

- **Month plan** (the home page): the month at a glance, Monday to Saturday, with the number of houses planned each day
  and for each week. **Previous month**, **Next month** and **This month** move around, and today is highlighted.
  Clicking a week opens its Week plan, and clicking a day opens that day's tab. It only reads data.
- **Week plan** (`/week`, or `/week/2026-12-28` for the week of a date): an **Overview** tab and a tab for each day,
  Monday to Saturday. The Overview shows each day's houses, time on site and crews, and the week's total. A day's tab shows
  every crew working that day as its own card: the ordered stops, time on site, driving (by road when road routing is on),
  optional written directions, and the street map. A day with nothing planned says **Not planned yet**, so a week can be
  planned one day at a time. A day's road routes are requested only when its tab is opened, so the page stays inside the
  road routing limits. Times and notes include any changes saved on the Day plan. It only reads data.
  The Overview tab and each planned day tab have **Print**, **Text**, **Email** and **Copy text** buttons. Print shows
  a plain black-and-white sheet (the whole week, or the one day; Save as PDF works from the print dialog). Text and Email
  open the phone's own text or mail app with the schedule already typed in, and Copy puts the same text on the
  clipboard. The text has only each crew's name and its stops in order with address, time on site and notes, the same
  as the screen. Nothing is sent by the server, and there are no accounts or keys.
  In the Demo each planned day is **Draft** or **Confirmed**, kept for each day so a week can be partly confirmed.
  The week page shows the week's status and each day's, and the Month plan shows a Draft or Confirmed label on each
  planned day and week. **Confirm week** (or **Confirm day** on a day tab) is locked until you click **Edit** and enter
  the passphrase, and the server checks the unlock again when you press it. A confirmed day can still be edited and
  stays confirmed. A stop placed or moved by hand is marked **Placed by hand** on its day tab (the Demo has one sample).
  In the Demo, once you click **Edit** and enter the passphrase, each stop on a day tab has **up** and **down** buttons
  and a **Move to...** button that sends it to another day of the week and/or another crew (at the end of that crew's
  stops). The two crew-days involved are renumbered, the totals update, and the stop is marked **Placed by hand**.
  Moves are saved in the Demo database until the demo restarts. The server checks every move: the stop and crew must
  exist, the day must be Monday to Saturday, and a customer cannot have two stops on one day. While locked, no move
  controls show.
  Each day tab also has a **Crews on this day** panel showing who is on each crew, with each crew's people against its size
  (a crew with more people than its size is flagged "(over)"). Once you click **Edit** and enter the passphrase you can
  **Remove** a person or **Add** one from a list of active employees. A person is on only one crew each day, so adding
  someone who is already on another crew moves them, and a message says so. It is the same data as the week grid on the
  Crews tab, so a change in one shows in the other.
  **Plan helper** (Demo, behind the passphrase unlock): **Propose week** and, on each day tab, **Propose this day** fill the
  days that have nothing planned, so a single day can be planned on its own. They follow each customer's How often and
  preferred day (a customer is due once, so nobody is planned twice), split each day's houses between the crews by area with
  about equal time on site, put each crew's stops in driving order, and, for days with nobody on the crews yet, suggest
  who works on which crew: only active people who are available that weekday, one crew each, never more than a crew's size.
  A crew's day over 9 hours on site is flagged **Long day** (a flag, never a block). **Re-propose keeping my changes**
  plans the days again but leaves stops you placed by hand where you put them, and never changes confirmed days. The same
  input always gives the same proposal.
  **Completion tracking:** once you click **Edit** and enter the passphrase, **Mark done or skipped...** on a stop records
  **Completed** (with the actual minutes, optional) or **Skipped** (with a reason, required, plain text, at most 200
  characters). The mark shows on the stop, the Overview shows how many of a day's stops are done, and the Month plan shows
  "5 of 8 done" for a day and a **Done** chip when every stop is completed. A completed stop stays where it is. A skipped
  stop keeps its reason and can be moved to another day, where it shows "Planned again (skipped earlier: ...)".
  Re-proposing never plans over a completed or skipped stop. Marks are kept in the Demo database until the demo restarts.
  **Rain day:** on a day tab, **Move day...** (after Edit and the passphrase) asks you to confirm, saying how many stops
  will move and to which day, then moves every stop that is not completed to the next work day (Sunday is skipped),
  with the same crews and after that day's own stops. Completed stops stay. Skipped stops keep their reason. It is all or
  nothing, and the total number of stops stays the same.
  The Demo plans each day across three crews: the day's houses are put in order by compass direction around the depot
  and cut into three neighbourhoods with about the same time on site (`CrewSplitter`).
- **Day plan** (`/day`, or `/day/2026-12-28` for a given date; `?crew=2` opens one crew). When several crews work the
  day, buttons at the top pick which crew's route is shown, and its stops, time, distance, map and printed sheet are for
  that crew: stops, on-site time and driving distance for a day, with the route on a street map (OpenStreetMap tiles, drawn by Leaflet).
  The map loads Leaflet from a CDN with an integrity hash and tiles from OpenStreetMap, so an outside server
  sees which area is viewed. It is on by default; set `App:ShowStreetMap` to `false` to turn it off.
  The **Print day plan** button prints a plain route sheet (stops in order, address, time on site, miles from the
  previous stop, and a box to tick off each one) instead of the screen. It works from the browser's print dialog,
  so "Save as PDF" works too. After each stop the sheet has a **Next:** line (the next stop's name and address, the
  miles, and the drive time when road routing is on). The **Written directions** box next to the button adds the
  turn-by-turn steps to the sheet and to the Route order table, where each step list can be folded. The box needs road
  routing and is greyed out without it.
  **Language:** next to that box, a **Language** list switches the written steps between **English**, **Español** and
  **English and Español** (each English step with its Spanish line under it). It is on the Day plan page and on each crew
  on the Week plan, and the printed sheet follows the choice. Spanish comes from the routing service as a second request
  that is made only when Español or both is chosen (and remembered for the same day), so it also counts toward the
  request limits. If Spanish is not available the sheet says so in Spanish and the English steps stay.
  In the Route order table the **Time** and **Notes** of each stop can be edited. The change shows on screen and on the
  printed sheet, applies to that stop on that day only, and stays while you move between days. On its own it is not
  saved: a page refresh clears it, and **Reset edits** puts the day's original values back. Edits belong to the browser
  session that typed them and are not seen by other visitors.
  **Save day plan (Demo mode only):** on the Demo site the Time and Notes boxes are read-only until you click **Edit**
  and enter the passphrase (the same unlock as Employees, Crews and Customers). Then the button saves that day's changed times and notes to the database (the `SavedVisitEdits` table). They then
  show for everyone who opens that day, and on the printed sheet. A badge shows **Unsaved changes** or **All changes
  saved**. The server checks again before saving: the unlock is still open, the time is 5 to 480 whole minutes, notes are
  plain text up to 200 characters, and only customers with a stop that day are accepted. The demo database is rebuilt
  on every start, so saved changes last until the next restart. Saving is not offered in Private mode, because a Private
  database has no migrations yet and a new table cannot be added to it safely.
- **Employees (Demo mode only):** 15 made-up landscaper employees (names, contact details and availability are all invented)
  with job title, crew, hire date, Active/Inactive status and weekly availability. The **Edit** button asks for a passphrase;
  once unlocked (for 30 minutes, or until **Lock editing**), each row can be edited: name, job title, crew, phone, email,
  hire date, Active, notes and availability windows. Everything typed is checked on the server again before it is saved.
  Edits are saved to the demo database, which is wiped and re-seeded each time the app starts. Employees cannot be added
  or deleted here. The passphrase and the message above the box live only in Azure application settings
  (`Employees__EditPassphrase`, `Employees__ContactMessage`), never in the repository. With no passphrase set, editing
  stays locked. Wrong guesses are slowed down per browser session (5 free tries, then waits that double) and for the
  whole site, and the passphrase is compared in constant time.
- **Crews (Demo mode only):** up to 5 crews, each with a name, size, color and notes, plus a week grid that sets which
  crew each employee works on each day (an employee is on at most one crew per day). **Previous week / This week / Next
  week** move between weeks, **Copy previous week** fills the grid from the week before, and nothing is saved until
  **Save week**. Crew totals under each day show how many people are on each crew against its size, and warn when it is
  over. It uses the same passphrase unlock as Employees, so unlocking once covers both tabs. Everything can be edited
  or deleted. Deleting a crew moves its planned visits to the oldest remaining crew, clears it as people's usual crew and
  removes its day assignments; the last crew cannot be deleted. Edits are saved to the demo database, which is
  re-seeded on every start. The Employees tab's crew is each person's usual crew; the Crews tab sets who really works where.
  Editing a crew opens its form in a row right under that crew. Each day's dropdown offers **Available**, **Not scheduled**
  and the crew names. With no crew chosen, a day shows **Available** when it is one of the person's regular days and
  **Not scheduled** when it is not. Choosing Available or Not scheduled by hand only lasts until the week is saved or
  reloaded; it is never stored. Inactive employees do not appear and cannot be put on a crew (the server refuses it too),
  and making someone inactive on the Employees tab clears their saved crew days.
- **Customers:** searchable list with How often, Usual day (or service date for one-time customers) and Time on site. In
  Demo mode the **Edit** button (same passphrase unlock as Employees and Crews) lets you change a customer's **Time**
  (whole minutes, 5 to 480), **How often**, and the **Usual day** (Monday to Saturday) or **Service date** that goes with
  it. Everything is checked again on the server and saved to the demo database, which is re-seeded on every start.
  Changing a customer does not move visits that are already planned; it affects the schedule the program proposes next.
- **About:** a short explanation for visitors of the public demo.
- **/health:** answers `200 Healthy` when the app is running. Deployment checks call it after each release. It shows nothing else.

## Architecture

```mermaid
flowchart LR
    Web["Web (Blazor)"] --> App["Application<br/>interfaces, WeekPlanner, solver"]
    Infra["Infrastructure<br/>EF Core, seeder, DI"] --> App
    App --> Domain["Domain<br/>Customer, Crew, Visit"]
    Web --> Infra
    Infra --> Sqlite[("SQLite<br/>Demo")]
    Infra --> SqlServer[("SQL Server<br/>Private")]
```

| Project | Responsibility |
|---|---|
| `Domain` | Plain entities. No dependencies. |
| `Application` | Interfaces (`ICustomerRepository`, `IRouteSolver`) and pure logic (`WeekPlanner`). No database. |
| `Infrastructure` | EF Core `DbContext`, repositories, demo seeder, the provider switch. |
| `Web` | Blazor pages and per-mode configuration. |
| `Tests` | Unit tests for logic, integration tests for the demo/private behaviour. |

## Build and deployment

- **Every pull request** is restored, built and tested by GitHub Actions. The `main` branch only accepts a pull request
  whose `build-and-test` check has passed.
- **Every merge to `main`** runs the *Deploy demo* workflow: it tests, publishes the Web project, and deploys the
  public demo to Azure App Service. It signs in to Azure with a short-lived token (OpenID Connect), so no password
  is stored in GitHub.
- **A smoke test** then checks `/health`, the Month plan, Week plan and Day plan pages and the Customers page. The last four read the database.
- **If the smoke test fails,** the workflow redeploys the last good package, checks it again, and leaves the run
  red so the failed release is not missed.
- Only the Demo is deployed this way. Private mode, with real data, is not part of this pipeline.

## Design decisions worth explaining

- **Demo and Private are separate deployments of the same code,** not just different screens. The public demo
  never has a connection to real data.
- **Fail-safe defaults.** A missing or unknown `App:Mode` means Private, so fake data is never seeded by accident.
  Demo mode throws at startup if pointed at anything but SQLite.
- **Dependency inversion.** The planner and UI depend on interfaces. Swapping the database or the solver does not
  touch them.
- **`IDbContextFactory`, not a scoped `DbContext`,** because Blazor Server components live as long as the browser
  connection.
- **`TimeProvider` instead of `DateTime.Now`,** so tests can freeze the clock.
- **Seeded randomness (`new Random(42)`)** keeps the demo identical every time.
- **The seasonal time on site is a small pure function** (`ServiceTime`) in the Application layer, so it is unit tested and
  the Demo rule can never override a real customer's own time in Private mode.

## Roadmap

1. Add, edit and skip stops from the UI (commands: SkipStop, MoveStop, AddStop, CrewDelayed).
2. Road routing is done for the Demo (see above). Still to do: order the stops by real driving time, and Private mode (needs a decision, because customer locations would go to an outside service unless routing is self-hosted).
3. Replace the nearest-neighbor heuristic with Google OR-Tools behind the same `IRouteSolver` interface.
4. Real public-place addresses for the demo data.
5. EF Core migrations, authentication for Private mode, phone-friendly day view (PWA).
6. Voice commands.

## Keeping edits while testing the Demo

The Demo database is normally wiped and re-seeded on every start, so the public demo always begins the same. To test edits
on the Customers, Employees, Crews and plan pages without them reverting, set **`App:KeepDemoData`** to `true` (as an
environment variable or Azure app setting: `App__KeepDemoData`). The database is then kept between starts and only seeded
when it is empty. Two things to know:

- The database file must be somewhere that survives a restart or deploy. Locally `demo.db` is fine. On Azure App Service,
  also set `ConnectionStrings__Default` to a path under `/home`, for example `Data Source=/home/data/demo.db` (create the
  folder once), because the app's own folder is replaced on every deploy.
- **New builds keep your edits.** If a new version of the app adds a table or column, the app notices at start and adds
  just what is missing to the saved database (nothing is removed or changed), so settings such as an employee's
  Active/Inactive stay after a deploy. Only if that cannot be done safely does it log a warning and reset the Demo
  database (fake data only). Turn the setting off, or delete the file, to get the fresh sample data again at any time.
  It is ignored in Private mode, and it is off by default.
