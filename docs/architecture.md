# Architecture

## One container, one origin

The Docker image holds the ASP.NET Core API and the built Angular app (in `wwwroot`). The API serves the
app's files and falls back to `index.html` for any path that isn't a file or under `/api`, so Angular's
routes work on refresh. Because the browser only ever talks to one origin, the auth cookie can be
`HttpOnly` and `SameSite`, and no CORS setup is needed.

In development, Aspire runs the API and `ng serve` separately; the Angular dev server proxies `/api`,
`/signin-google`, `/health`, `/scalar` and `/openapi` to the API (`client/proxy.conf.mjs`), so the
browser still sees one origin.

## API layout (`src/Qisma.Api`)

```
Domain/           Money, splits (largest remainder), balances, settle-up planner, entities. No ASP.NET here.
Infrastructure/   EF Core DbContext and migrations, startup migration, static file options.
Common/           Endpoint filters (validation, group access, idempotency), ProblemDetails helpers,
                  antiforgery for the API, the activity log writer.
Features/
  Auth/           register, sign in and out, current user, Google sign-in
  Demo/           "Try the demo" sandbox and the hosted service that deletes old ones
  Groups/         groups, people in a group, invite links
  Expenses/       add, edit (If-Match), delete, restore, list
  Balances/       balances, settle-up plan, payments, activity feed, dashboard
  Rates/          typed HttpClient for open.er-api.com, cached rates, fallback to stored rates
```

Each feature file maps its endpoints and holds its request types, validators and queries. Cross-cutting
rules are endpoint filters added per route:

| Filter | What it does |
|---|---|
| `ValidationFilter<T>` | Runs FluentValidation, answers `400` with field errors |
| `GroupAccessFilter` | Loads the group, answers `404` to non-members (so group ids don't leak), `403` for owner-only actions, `409` when archived |
| `IdempotencyFilter` | Stores the first answer to each `Idempotency-Key` for 24 hours and replays it; a different body with the same key is `422` |

Errors are `ProblemDetails` everywhere. Domain rule breaks (a split that doesn't add up, a missing
exchange rate) are `422` with a stable `code`, for example `split.exact_total` or `rate.unavailable`.

## Data

PostgreSQL with snake_case names. Money is `bigint` minor units. Each expense stores its original amount
and currency, the rate used, the amount in the group's currency, and one share row per person, so balances
are plain sums in SQL. Deleted expenses are soft-deleted, so they can be restored. Links to people never
cascade, so someone with expenses can't be deleted by accident. PostgreSQL's `xmin` is the row version
behind the ETags. The activity feed stores a small `jsonb` payload per event.

## Client layout (`client/src/app`)

```
core/        API service (adds Idempotency-Key and If-Match), auth store, guards, money and split helpers
shared/      money pipe
features/    home, auth, groups, group (store + tabs + dialogs), join
```

Each group page provides a `GroupStore` (NgRx SignalStore) built on `httpResource`s for the group, its
expenses and balances. Writes go through the store, which reloads what changed. Components are standalone,
`OnPush` and zoneless. Chart.js is only loaded with the dashboard tab, to keep the first load small.

The service worker caches the app shell and, with a network-first rule, the group reads, so the app opens
offline and shows the last balances it saw. Writes are disabled while offline.

## Tests

| Project | What it covers |
|---|---|
| `tests/Qisma.UnitTests` | Split rules, rounding, balances and settle-up, with FsCheck properties (parts add up to the total, balances sum to zero, at most n − 1 payments) |
| `tests/Qisma.IntegrationTests` | Every endpoint through `WebApplicationFactory` against PostgreSQL in Testcontainers, reset with Respawn between tests; a fake clock and a fake rates handler |
| `client` Vitest specs | Money formatting, the split preview, the expense form |
| `client/e2e` Playwright | The demo, an exact split, undo, and joining through an invite, on desktop and phone sizes, against the Docker image |
