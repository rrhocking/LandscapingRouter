# Landscaping Router

[![CI](https://github.com/rrhocking/LandscapingRouter/actions/workflows/build.yml/badge.svg)](https://github.com/rrhocking/LandscapingRouter/actions/workflows/build.yml)

Route planning for a small landscaping crew: weekly recurring customers (every other week, twice a month,
monthly), one-time jobs (no contracts), and quick changes on the fly. Built with **C# / .NET 10**,
**Blazor Server**, **EF Core**, and **xUnit**.

The same code runs in two modes:

| | Demo | Private |
|---|---|---|
| Data | Made-up customers, reset on every start | Real customers |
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

## Screens

- **Day plan:** stops, on-site time and driving distance for a day, with the route on a street map (OpenStreetMap tiles, drawn by Leaflet).
  The map loads Leaflet from a CDN with an integrity hash and tiles from OpenStreetMap, so an outside server
  sees which area is viewed. It is on by default; set `App:ShowStreetMap` to `false` to turn it off.
  The **Print day plan** button prints a plain route sheet (stops in order, address, time on site, miles from the
  previous stop, and a box to tick off each one) instead of the screen. It works from the browser's print dialog,
  so "Save as PDF" works too.
- **Customers:** searchable list with frequency badges.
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
- **A smoke test** then checks `/health`, the Day plan page and the Customers page. The last two read the database.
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

## Roadmap

1. Add, edit and skip stops from the UI (commands: SkipStop, MoveStop, AddStop, CrewDelayed).
2. Real driving times (OSRM or similar) instead of straight-line distance.
3. Replace the nearest-neighbor heuristic with Google OR-Tools behind the same `IRouteSolver` interface.
4. Real public-place addresses for the demo data.
5. EF Core migrations, authentication for Private mode, phone-friendly day view (PWA).
6. Voice commands.
