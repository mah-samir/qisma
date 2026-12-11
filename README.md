# Qisma — split shared expenses, settle up with the fewest payments

[![CI](https://github.com/mah-samir/qisma/actions/workflows/ci.yml/badge.svg)](https://github.com/mah-samir/qisma/actions/workflows/ci.yml)

Qisma (قسمة, "a split") keeps track of who paid what in a group (a trip, a shared flat, a dinner) and
tells everyone who should pay whom to be even. It works on a phone, installs as an app, handles
expenses in more than one currency, and keeps balances correct when two people edit at once or a
button gets pressed twice.

<!-- Add a short GIF here once the demo is live: add an expense, watch balances update, settle up. -->

**Try it:** the live demo has a **Try the demo** button that makes you a throwaway account with two
groups already filled in. Nothing to sign up for. The first load can take about a minute while the free
server wakes up.

## What it does

- Groups with a currency, people who haven't joined yet, and invite links that hand someone their seat
- Expenses split **equally**, **by amount**, **by percentage** or **by shares**, with a live preview that
  shows exactly what each person will owe before you save
- Expenses in another currency, converted at the day's exchange rate or one you type in
- Balances, a **settle up** plan with the fewest payments, and one tap to mark a payment done
- Undo for deleted expenses, an activity feed, and a dashboard by category and by person
- Sign in with e-mail and password, or with Google
- Installable PWA: opens offline and shows the last balances it saw

## Stack

| | |
|---|---|
| API | ASP.NET Core (.NET 10) Minimal APIs as vertical slices, EF Core 10 + PostgreSQL, ASP.NET Core Identity (cookies), FluentValidation, OpenAPI + Scalar |
| Client | Angular 22 (standalone, zoneless, signals), NgRx SignalStore, Tailwind CSS 4, Angular CDK, Chart.js via ng2-charts, service worker |
| Local dev | .NET Aspire (Postgres, API and Angular dev server in one command), OpenTelemetry |
| Tests | xUnit v3, FsCheck (property-based), Shouldly, Testcontainers + Respawn, Vitest, Playwright |
| Delivery | Docker (one image serves the API and the Angular app), GitHub Actions |

```mermaid
flowchart LR
  Browser["Angular PWA<br/>(signals, SignalStore)"] -- "same origin, cookie + XSRF token" --> Api
  subgraph Container["One Docker container"]
    Api["ASP.NET Core Minimal APIs<br/>Features/* vertical slices"]
    Static["wwwroot<br/>built Angular app"]
  end
  Api --> Db[("PostgreSQL")]
  Api -- "typed HttpClient<br/>retry, timeout, circuit breaker<br/>HybridCache" --> Rates["open.er-api.com<br/>daily exchange rates"]
```

More detail in [docs/architecture.md](docs/architecture.md).

## Run it locally

You need the .NET 10 SDK, Node 22 and Docker.

**With Aspire** (Postgres in Docker, the API and the Angular dev server, plus a dashboard with logs and traces):

```bash
cd client && npm ci && cd ..
dotnet run --project src/Qisma.AppHost
```

**Without Aspire**, as one container, the way it's deployed:

```bash
docker compose up --build
# then open http://localhost:8080
```

Interactive API docs are at `/scalar`.

## Tests

```bash
dotnet test --project tests/Qisma.UnitTests          # splits, rounding, balances, settle up (FsCheck properties)
dotnet test --project tests/Qisma.IntegrationTests   # every endpoint against real PostgreSQL (needs Docker)
cd client && npm run test:ci                         # Vitest: money formatting, split preview, the expense form
cd client && npx playwright test                     # end to end, against docker compose
```

GitHub Actions runs all four on every push: [.github/workflows/ci.yml](.github/workflows/ci.yml).

## Decisions

**Money is stored as whole minor units (piastres, cents) in `long`, never as floating point.**
Floats can't hold 0.10 exactly, and the errors add up across a group. When EGP 100.00 is split three
ways, the **largest remainder** method gives 33.34 / 33.33 / 33.33: everyone gets the whole piastres of
their exact share, then the leftover piastres go one each to the largest remainders. The parts always add
up to the total, and no one is more than one piastre off. The Angular form runs the same rule, so the
preview is exactly what gets saved. Property-based tests (FsCheck) check both promises for thousands of
random splits.

**Settle up uses a greedy method, not an exact one.** The person who owes the most pays the person owed
the most, as much as either side allows, and that repeats. Each payment clears at least one person, so
*n* people never need more than *n − 1* payments. Finding the true minimum is NP-hard (it hides a
subset-sum problem), and for real groups the greedy plan is almost always already the shortest. The order
is stable, so the plan doesn't jump around between refreshes.

**Idempotency keys and ETags stop double clicks and stale edits from corrupting balances.**
Every write from the app sends an `Idempotency-Key`. If the same request arrives twice (a double tap, a
retry on a bad connection) the server returns the first answer with `Idempotent-Replayed: true` instead
of adding the expense twice. Edits send `If-Match` with the expense's version (PostgreSQL's `xmin`).
If someone else changed it first, the server answers `412` with the latest version, and the form shows it
so nothing is silently overwritten.

**Vertical slices and cookies here; Clean Architecture and JWT in my helpdesk project.**
This app is a small set of features that each touch the database once or twice, so each feature lives in
one folder (`Features/Expenses`, `Features/Balances`, ...) with its endpoints, validation and queries
together. Layers would mostly forward calls. The Angular app and the API are served from one origin, so
an HttpOnly cookie with antiforgery tokens is simpler and safer than keeping a JWT in the browser.

**Free libraries only.** Shouldly instead of FluentAssertions, plain handlers instead of MediatR, and
Tailwind + Angular CDK instead of a component suite that needs a licence key. FsCheck (BSD-3),
Testcontainers, Respawn and Playwright (Apache 2.0), Chart.js and ng2-charts (MIT).

Smaller choices (why the demo deletes itself after a day, where Data Protection keys live, what the
service worker caches) are in [docs/decisions.md](docs/decisions.md).

## Deploy

One container on a free Render web service with a free Neon PostgreSQL database. Steps in
[docs/deploy.md](docs/deploy.md).

---

Exchange rates: <a href="https://www.exchangerate-api.com">Rates By Exchange Rate API</a>
