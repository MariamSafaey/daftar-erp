# ERP Backend

This is the API half of Daftar ERP. The project overview, the screenshots and the roles table are in the [root README](../README.md); this file is the API reference.

A single-tenant ERP API for a company that runs branches, warehouses, staff, a catalogue, stock, sales, payments and approvals. ASP.NET Core 9, Clean Architecture, SQL Server, Redis, RabbitMQ, SignalR and Hangfire.

![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4) ![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Web%20API-512BD4) ![SQL Server](https://img.shields.io/badge/SQL%20Server-2022-CC2927) ![Redis](https://img.shields.io/badge/Redis-7-DC382D) ![RabbitMQ](https://img.shields.io/badge/RabbitMQ-3-FF6600) ![Tests](https://img.shields.io/badge/tests-302%20methods-2ea44f)

## What it does

- **Identity and access.** Administrative account creation (no public sign-up), login, JWT access tokens (15 min) with role and permission claims, refresh tokens (7 days) stored only as SHA-256 hashes and rotated on every use with reuse detection, account lockout after repeated failures, password reset with single-use tokens, 23 permissions grouped into 8 seeded roles.
- **Organization.** Branches, warehouses and employees, with an employee optionally linked to a login.
- **Catalogue and stock.** Categories (nested), products, stock per warehouse, signed adjustments, transfers between warehouses as two movements in one transaction, full movement history, low-stock views.
- **Sales.** Customers, orders with line snapshots, discounts and tax, an order state machine, stock issued at confirmation inside one transaction, payments with partial settlement and refunds. Order numbers come from a database sequence, so two cashiers saving at the same moment never collide.
- **Reporting.** The sales summary reports **invoiced** money (orders that left draft, cancelled excluded) and **collected** money (completed payments only) as two separate figures, with day boundaries in Cairo time rather than UTC.
- **Governance.** Approval ceilings that belong to a role rather than to one global number: an order inside the acting user's ceiling goes through untouched, and one above it escalates up the ladder to the lowest role that can still cover it. Plus approval requests for large stock corrections and cancellations after confirmation, an audit trail written by a `SaveChanges` interceptor and readable field by field through a translatable key catalogue, and a per-user notification inbox pushed over SignalR.
- **Operations.** Redis cache-aside with version-counter invalidation, five Hangfire recurring jobs, a RabbitMQ consumer with retries and a dead-letter queue, rate limiting, global exception handling as RFC 7807, Serilog, health checks, API versioning.

## Architecture

```
Erp.Api              controllers · middleware · SignalR hub · rate limiter · swagger · DI composition
Erp.Infrastructure   EF Core + SQL Server · Redis · RabbitMQ · Hangfire · JWT issuing · seeding
Erp.Application      use cases · DTOs · AutoMapper profiles · paging · interfaces the outer layers implement
Erp.Domain           entities · enums · invariants (no framework, no database)
Erp.UnitTests        xUnit suite over the domain and the application services
```

Dependencies point inward. `Domain` references nothing, `Application` references `Domain`, `Infrastructure` references `Application`, and `Api` is the only composition root. Controllers never touch a `DbContext`; the domain never knows about HTTP, EF Core or Redis.

| Layer | Must not contain |
|---|---|
| Domain | EF Core attributes, HTTP types, configuration |
| Application | `DbContext`, `HttpContext`, Redis, RabbitMQ, Hangfire |
| Infrastructure | business rules, controllers |
| Api | business rules, direct `DbContext` use |

## Stack

| Concern | Choice |
|---|---|
| Runtime | .NET 9, ASP.NET Core Web API |
| Data | EF Core 9, SQL Server 2022 (in-memory provider for local development) |
| Caching | Redis 7 via StackExchange.Redis, or in-process memory when none is configured |
| Messaging | RabbitMQ 3 (topic exchange, durable queues, DLQ), or an in-process dispatcher when none is configured |
| Realtime | SignalR |
| Background jobs | Hangfire (SQL Server storage in production, in-memory for development) |
| Auth | JWT bearer, PBKDF2-SHA256 password hashing (100k iterations) |
| Mapping | AutoMapper 15 |
| Docs | Swagger / OpenAPI 3 with a bearer scheme |
| Logging | Serilog console + rolling file |
| Tests | xUnit, EF Core in-memory, Moq |
| Container | Dockerfile + docker-compose (SQL Server, Redis, RabbitMQ, API) |

## Run it locally

Redis and RabbitMQ are optional. With neither configured the API runs on SQL Server alone: the cache
falls back to process memory and integration events are dispatched in the same process, both behind the
same interfaces. Configure a connection string for either and the real one is used instead. The shipped
`appsettings.json` enables neither, so a bare deployment needs one database and one container.

### Fastest path: no Docker, in-memory database

```bash
dotnet restore
dotnet run --project src/Erp.Api
```

`appsettings.Development.json` points the database at the EF in-memory provider, turns Redis and RabbitMQ off and carries a local signing key, so the API starts with nothing installed. That key is in the repository and is refused outside Development, where a real `Jwt__SigningKey` is required. Open http://localhost:5080/swagger (or whatever port the console prints).

Development seeds an administrator: **admin@erp.local / ChangeMe-Development-Only-1** — development only, change it before
this runs anywhere real. Outside Development the first administrator is created by the one-time bootstrap
step below, never from a password in this repository.

### The demo company's month

`Seed:DemoData` seeds more than a catalogue: it fills the demo company with a month of trading, so the
dashboard, the reports and the approvals board have something real to draw instead of one afternoon of
orders. Orders are spread over the last 30 days with a weekday shape (busy days, quiet days, weekends that
barely move), a mix of statuses, payments that land after the goods, stock movements that explain the stock
on hand, and a set of approval requests: some waiting on a branch manager or the general manager, some
already approved or rejected.

The generator is seeded with a constant, so every clone, container and demo deployment gets the same month.
Two settings control it:

| Setting | Default | Effect |
|---|---|---|
| `Seed:DemoHistoryDays` | 30 | How far back the month reaches. |
| `Seed:DemoReset` | false | Deletes the demo company's trading data (orders, lines, payments, stock movements, approval requests) and rebuilds it. Accounts, roles, branches, warehouses, customers, products and stock on hand are not touched. |

```bash
# Rebuild the demo month in place, then start normally again
Seed__DemoReset=true dotnet run --project src/Erp.Api
```

In Development the same step creates the demo staff the history needs, linked to the seeded employees: a
branch manager, a warehouse keeper and a salesperson, plus the read-only `demo@erp.local` account. It never
creates an account that already exists, so a deployment's own accounts and passwords are left alone.

### Full stack: SQL Server, Redis, RabbitMQ, API

```bash
cp .env.example .env        # then fill in the three blank secrets, as the file explains
docker compose up --build
```

The compose file runs the API in **Production**, so a stack someone deploys is not the development one:
no developer exception page, no reset token in a response, no well-known administrator password. Two
secrets have no default and the stack refuses to start without them, because both are the difference
between a deployment and an open door: `MSSQL_SA_PASSWORD` and `JWT_SIGNING_KEY`. The first administrator
password is described under [First administrator](#first-administrator-one-time-bootstrap).

| Service | Address |
|---|---|
| API + Swagger | http://localhost:8080/swagger |
| SQL Server | `localhost:1433` (sa / value of `MSSQL_SA_PASSWORD`) |
| Redis | `localhost:6379` |
| RabbitMQ + management UI | `localhost:5672`, http://localhost:15672 |

To run the API against SQL Server outside Docker, set `Database:Provider` to `SqlServer` and point `ConnectionStrings:Default` at your instance.

The shipped `appsettings.json` already selects SQL Server and leaves Redis and RabbitMQ off, so the `api` service turns the cache and the broker on explicitly. Without those three lines the stack would come up healthy and then ignore Redis and RabbitMQ completely.

### Local development with the full stack

The Development profile is opt-in, in a file you have to name:

```bash
docker compose -f docker-compose.yml -f docker-compose.development.yml up --build
```

`docker-compose.development.yml` is the only place that sets `ASPNETCORE_ENVIRONMENT=Development`. It also
turns on the two conveniences that profile is for, and nothing else enables them:

- `Security:ExposeResetTokenInResponse=true`, so `POST /auth/forgot-password` returns the reset token in its
  response body. This build has no email provider, and without the token the flow cannot be finished.
- The well-known development administrator password, `ChangeMe-Development-Only-1`.

Both are refused outside Development: the seeder will not create an administrator with the development
password, and the API refuses to start at all if the reset-token shortcut is on outside Development. That
is deliberate — the environment name is not what makes these safe, the fact that you asked for them is.

### First administrator (one-time bootstrap)

Registration over HTTP is not a way in: `POST /auth/register` requires a signed-in user holding
`users.write`, and returns an account, not a session. That leaves one chicken-and-egg problem, solved by a
single bootstrap step:

1. Set `Seed__AdminPassword` to a real secret (environment variable or secret store) and start the API.
2. The seeder creates the first administrator **only when the database holds no users at all**, and logs a
   warning saying so. The step is inert afterwards: it never recreates a deleted account and never resets a
   password.
3. Remove `Seed__AdminPassword` from the environment.

Outside Development the shipped development password (`ChangeMe-Development-Only-1`) is refused outright and no account is
created, so a deployment cannot end up with a publicly known administrator password.

### Schema changes

The SQL Server schema is owned by EF Core migrations, not by `EnsureCreated`. On startup the API applies any pending migration before it seeds anything; the in-memory provider used in Development and tests still builds its store from the model.

```bash
dotnet tool install --global dotnet-ef            # once
dotnet ef migrations add <Name> --project src/Erp.Infrastructure --startup-project src/Erp.Api
dotnet ef migrations script --idempotent --project src/Erp.Infrastructure --startup-project src/Erp.Api
dotnet ef database update --project src/Erp.Infrastructure --startup-project src/Erp.Api
```

`src/Erp.Infrastructure/Persistence/DesignTimeDbContextFactory.cs` gives the tools a SQL Server context, so no host, database or signing key is needed to add a migration. `InitialCreate` carries the whole model: `RowVersion` columns on products, stock rows and orders, the three check constraints, the soft-delete filtered unique indexes and every other index. A test fails if the model drifts from the snapshot.

### Tests

```bash
dotnet test
```

302 test methods (364 cases with theory data), no external services needed:

| Suite | What it covers |
|---|---|
| `Domain` | Order totals, state machine, stock deltas, payment transitions, approval decisions |
| `Services` | Auth, stock adjustments and transfers, orders, payments and refunds, approvals including the queued stock change, approval ceilings and escalation, reports and their caching |
| `Api` | The real host over HTTP: sign-in, the permission matrix (401/403 per role), paging envelope, RFC 7807 errors, stock threshold 201 vs 202, approval by a second user, order confirmation dropping stock, oversell 409, payments and refunds, reports, audit log |
| `Infrastructure` | The model and migration script against the SQL Server provider: row versions, check constraints, filtered indexes, the order-number sequence, and no model drift since `InitialCreate`. Also the cache/bus selection when Redis and RabbitMQ are absent, present, or misconfigured |
| `Concurrency` | Real concurrency on SQLite, a real relational engine: two managers approving one request, two cashiers creating orders at once, the UPDATE statement actually sent for an approval decision |
| `Deployment` | The compose/Dockerfile wiring, including the provider overrides above |

Service and endpoint tests run the real `DbContext` on the in-memory provider with the real repositories,
unit of work, password hasher and token service.

The `Concurrency` suite is the exception on purpose. The in-memory provider has no schema, no unique
indexes and no transactions, which is exactly why the original concurrency defects were invisible to a
148-test suite. Those tests use SQLite: real DDL, real indexes, real `BEGIN`/`COMMIT`, real `UPDATE`
statements. What that does **not** prove is SQL Server's own behaviour, because there is no SQL Server in
this environment. SQLite has no `rowversion`, so the approval guard proven there is the `Status`
concurrency token inside a real transaction; the SQL Server `rowversion` column and the `OrderNumbers`
sequence are pinned by reading the DDL the migration generates. The order-number tests exercise the
generator's non-sequence fallback for the same reason.

## API surface

All routes are versioned: `api/v1/...`. The version is negotiated through `Asp.Versioning` and reported in the `api-supported-versions` header.

| Group | Endpoints |
|---|---|
| Auth | `POST /auth/register`, `/login`, `/refresh`, `/logout`, `/forgot-password`, `/reset-password`, `/change-password`, `GET /auth/me` |
| Users | `GET/POST /users`, `GET/PUT/DELETE /users/{id}`, `POST /users/{id}/roles`, `/lock`, `/unlock` |
| Roles | `GET/POST /roles`, `GET/PUT/DELETE /roles/{id}`, `PUT /roles/{id}/permissions`, `PUT /roles/{id}/ceiling`, `GET /roles/approval-chain`, `GET /permissions` |
| Branches | `GET/POST /branches`, `GET/PUT/DELETE /branches/{id}` |
| Warehouses | `GET/POST /warehouses`, `GET/PUT/DELETE /warehouses/{id}` |
| Employees | `GET/POST /employees`, `GET/PUT/DELETE /employees/{id}` |
| Categories | `GET/POST /categories`, `PUT/DELETE /categories/{id}` |
| Products | `GET/POST /products`, `GET/PUT/DELETE /products/{id}`, `GET /products/{id}/stock` |
| Stock | `GET /stock`, `POST /stock/adjustments`, `POST /stock/transfers`, `GET /stock/movements` |
| Customers | `GET/POST /customers`, `GET/PUT/DELETE /customers/{id}` |
| Orders | `GET/POST /orders`, `GET/PUT/DELETE /orders/{id}`, `POST /orders/{id}/confirm`, `/cancel`, `/ship`, `/complete` |
| Payments | `POST/GET /orders/{id}/payments`, `GET /payments/{id}`, `POST /payments/{id}/refund` |
| Approvals | `GET/POST /approvals` (`?awaitingMe=true` for an approver's own inbox), `GET /approvals/{id}`, `POST /approvals/{id}/approve`, `/reject` |
| Notifications | `GET /notifications`, `POST /notifications/{id}/read`, `/read-all` |
| Audit | `GET /audit-logs`, `GET /audit-logs/fields` (every audited entity and field, with a stable key to translate) |
| Reports | `GET /reports/sales-summary`, `/reports/low-stock`, `GET /reports/export` (one workbook, every section), `GET /reports/export/sections`, `GET /reports/export/{section}?format=xlsx\|csv` |
| Realtime | `GET /hubs/notifications` (SignalR, JWT in `access_token`); server pushes `ReceiveNotification` and `OrderChanged` |
| Ops | `GET /healthz`, `/healthz/ready`, `/hangfire` |

### Editing and deleting an order

`PUT /orders/{id}` replaces a draft order's contents (customer, branch, warehouse, lines, discount, tax,
notes). `DELETE /orders/{id}` removes it. Both are scoped by role and refused once the order has left draft,
because past that point stock has been issued and money may have been taken: the answer there is cancel or
return, and the refusal says so in Arabic with a stable `code`.

| Caller | May change |
|---|---|
| SalesAgent | only orders they raised (`CreatedBy`) |
| BranchManager | any order in the branch on their employee record |
| GeneralManager, Admin, SuperAdmin | any order |

- A delete is a **soft delete**: the order and its lines stay in the table with `IsDeleted`/`DeletedAt`, and
  the audit trail keeps the row's contents as they were before the delete (`oldValues`) and as they now
  stand (`isDeleted`, `deletedAt`). It is refused if any stock movement names the order or any completed
  payment exists.
- Refusals: `403 order_not_owned`, `403 order_out_of_branch`, `409 order_not_editable`,
  `409 order_not_deletable`, `409 order_delete_stock_issued`, `409 order_delete_payments_recorded`.
- A ceiling decision is about the figures it was raised for: once an edit changes the discount or total, an
  older pending or rejected request no longer blocks confirmation.

### Realtime order updates

Connections whose token carries `orders.read` join the hub group `orders` and receive `OrderChanged` with the
row and the facts to translate, so a list and an open order view update without refetching:

```json
{ "orderId": "…", "orderNumber": "ORD-202612-00005", "status": "Confirmed", "previousStatus": "Draft",
  "paymentStatus": "Pending", "subTotal": 45, "discount": 0, "tax": 0, "total": 45, "paidAmount": 0,
  "branchId": "…", "customerId": "…", "customerName": "Delta Schools Group",
  "change": "status", "reasonCode": "order.status.changed",
  "details": { "orderNumber": "ORD-202612-00005", "fromStatus": "Draft", "toStatus": "Confirmed",
               "total": "45.00", "paidAmount": "0.00", "customerName": "Delta Schools Group" },
  "occurredAtUtc": "2026-12-20T12:36:37.56Z" }
```

`change` is one of `created`, `status`, `updated`, `deleted`. The payload carries `branchId`, so a
branch-scoped screen can ignore what is not its own.

### Report export

`GET /reports/export?from&to&branchId` returns one `.xlsx`: sheet 1 is the summary (period, branch, the four
sales figures, and what the other sheets hold), then a sheet per report — `المبيعات حسب الفرع` and
`النواقص`. Every sheet is right-to-left, fit to one page wide, with money as numbers and Arabic headers. The
workbook is written by `Erp.Application/Common/Export/XlsxWriter.cs`: SpreadsheetML in a zip, no package
dependency. `GET /reports/export/{section}?format=xlsx|csv` keeps the single-table case, with a UTF-8 BOM on
the CSV so Excel reads the Arabic headers.

### Branch profile

`GET /branches` returns each branch's aggregates plus a `profile` object — `address`, `phone`,
`workingHours`, `managerName`, `latitude`, `longitude`, `hasCoordinates`. `PUT /branches/{id}` (with
`branches.write`) edits it. Coordinates are a pair or absent, never `0,0`, and a branch that is not placed
reports `hasCoordinates: false` instead of a marker in the Atlantic.

### Conventions

- **Paging:** `?page=1&pageSize=20` (max 100), every list returns `{ items, page, pageSize, totalCount, totalPages, hasNext, hasPrevious }`.
- **Sorting:** `?sortBy=name&sortDir=desc` against a per-endpoint whitelist; anything else falls back to the default order.
- **Filtering:** named query parameters only.
- **Errors:** RFC 7807 `ProblemDetails` with a stable `code` and a `traceId`; validation adds an `errors` dictionary.
- **Concurrency:** `RowVersion` on products, stock rows, orders and approval requests on SQL Server, plus a `Status` concurrency token on approval requests so a decision can never be applied twice; a stale write returns 409.
- **Permissions:** `[HasPermission("orders.write")]` resolved by a custom policy provider; roles are bundles of permissions.

## Approval ceilings

The ceiling comes from the acting user's role, not from one number for everybody. Each role carries three
figures, and the roles screen edits all three:

| Field | Meaning |
|---|---|
| `maxDiscountPercent` | The largest discount this role may give on its own, as a share of the subtotal. `null` = no limit. |
| `maxOrderTotal` | The largest order total this role may commit on its own. `null` = no limit. |
| `approvalLevel` | Where the role sits in the ladder; higher decides more. `0` means the role is on no ladder, so nothing escalates to it. |

The seeded defaults are data, not a switch on a name: salesperson 5% and 5,000 EGP on rung 10, branch
manager 15% and 50,000 on rung 20, general manager unlimited on rung 30, with Admin and SuperAdmin above
them. Change any of those figures and the next order behaves differently; insert your own rung between two
of them and escalation walks through it.

How an order is decided when it is created:

1. Read the acting user's ceiling from their role (the most permissive role if they hold several).
2. Inside it, both dimensions at once, the order goes through and no approval exists at all.
3. Above it, the request goes to the lowest rung above the actor whose ceiling still covers the order. A
   rung that does not hold `approvals.decide` is skipped rather than becoming a dead end.
4. Above every ceiling, the top of the ladder decides, because an order that big is a decision for the
   person at the top rather than a reason to wave it through.
5. The required rung is frozen on the request. A reviewer below it is refused (403), whether approving or
   rejecting, and the request stays pending. Editing a ceiling afterwards does not move a decision that is
   already waiting for someone.

`GET /approvals/{id}` and the list return `requiredApprovalLevel`, `awaitingRoles` (the roles that can
decide it now, lowest first) and `canDecide` (whether the caller is one of them), which is what the UI needs
to show who a request is waiting on.

A request says why it exists as data, not as a sentence: `reasonCode` (`stock.adjust.large_correction`,
`order.discount.over_ceiling`, `order.total.over_ceiling`, `order.cancel.after_confirmation`, `manual`) plus
`details`, an object of display-ready facts (`quantity`, `productSku`, `warehouseCode`, `orderNumber`,
`discountPercent`, `orderTotal`, ...). `comments` carries only what a person typed, so an Arabic screen
renders the reason in Arabic instead of showing an English sentence the server wrote. Rows raised before
reason codes existed have `reasonCode: null` and keep their original text in `comments`, which the client
shows as free text; no data migration was needed for them.

Notifications carry the same pair. The SignalR `ReceiveNotification` payload and the REST inbox row both
include `reasonCode` and `details` beside the English `title` and `body`, so a client renders the message in
the reader's language while anything that consumes it as text still has a sentence to show. An
`ApprovalDecided` notification adds two facts of its own to `details`: `decision` (`approved` or `rejected`)
and `decidedBy` (the reviewer's name), because the outcome otherwise only exists in the English title.

A signed-in user can also read their own ceiling without holding `roles.read`: `POST /auth/login`,
`POST /auth/refresh` and `GET /auth/me` all carry an `approvalCeiling` object, or `null` when there is no
ceiling to show (no role, nothing configured on it, or an unlimited role such as the administrators').

```json
"approvalCeiling": { "maxDiscountPercent": 5, "maxOrderTotal": 5000, "approvalLevel": 10, "roleName": "SalesAgent" }
```

## Approvals, thresholds and configuration

| Setting | Default | Effect |
|---|---|---|
| `Approvals:StockAdjustmentThreshold` | 50 | An inventory correction above this absolute quantity is queued, not applied. Response is `202` with the approval instead of `201` with the movement. |
| `Approvals:DiscountThresholdPercent` | 10 | Fallback only: the discount ceiling for a user whose roles carry no ceiling at all, so an unconfigured account cannot grant itself an unlimited discount. A role ceiling always wins over this figure. |
| `Approvals:CancelAfterConfirmationRequiresApproval` | true | Cancelling a confirmed or paid order returns `202` with an approval instead of cancelling. |
| `Security:MaxFailedLoginAttempts` / `LockoutMinutes` | 5 / 15 | Account lockout. |
| `Security:ExposeResetTokenInResponse` | false everywhere | Opt-in, not an environment default. When on, `POST /auth/forgot-password` returns the reset token in the response body, because this build has no email provider. The API refuses to start with it on outside Development, and the shipped compose file leaves it off. |
| `RateLimiting:*` | 100/min global, 30/min writes, 5/5 min auth | Fixed-window limits per user or IP. |
| `Redis:Enabled`, `RabbitMq:Enabled` | false | Off by default so the API starts on a single database. Each degrades on its own: the cache fails open, the bus logs and continues. |
| `Hangfire:Enabled` | true | Background jobs; in-memory storage in Development, SQL Server storage otherwise. |
| `Reports:TimeZoneId` | `Africa/Cairo` | The zone the sales report measures its business day in. |

## Background jobs

| Job | Schedule | What it does |
|---|---|---|
| `low-stock-scan` | every 30 min | Notifies warehouse keepers and admins, publishes `stock.low` per line |
| `pending-order-expiry` | every 15 min | Cancels draft orders older than 48 hours |
| `daily-sales-summary` | 23:55 daily | Per-branch totals, cached and sent to the branch |
| `refresh-token-cleanup` | 02:00 daily | Hard-deletes refresh and reset tokens older than 30 days |
| `audit-retention` | weekly | Hard-deletes audit rows older than 12 months |

The dashboard is at `/hangfire` and requires the `hangfire.manage` permission; in Development it can be opened without a token through `Hangfire:DashboardOpenInDevelopment`.

## Messaging

Topic exchange `erp.events`, durable queue `erp.notifications`, dead-letter queue `erp.notifications.dlq`.

| Event | Published when |
|---|---|
| `order.created`, `order.status` | Order created or moved through its lifecycle |
| `payment.completed`, `payment.refunded` | Payment recorded or refunded |
| `stock.low` | Low-stock scan finds a line at or below its reorder level |
| `approval.requested`, `approval.decided` | Approval raised or decided |
| `user.locked` | Account locked after failed sign-ins |

The consumer retries three times through the queue (`x-retry` header), then parks the message in the DLQ. Every event is applied once: a `ProcessedEvents` row records the event id. The synchronous path stays synchronous where correctness needs it — stock, movements and the order are written in one transaction — and the broker only carries side effects that may lag.

## What is verified, and what is not

Verified by running the API and the tests in this environment:

- `dotnet build`: 0 errors. `dotnet test`: 295 passing.
- Startup with the shipped configuration and no Redis, no RabbitMQ: the host builds, `/healthz` and the
  Swagger document answer 200, and the log says the in-process dispatcher took over.
- The first-administrator bootstrap: refused outside Development with the development password; with a
  real secret it creates the account once and that account signs in.
- The migration path: `InitialCreate` generated from the model, the idempotent script inspected, `dotnet ef database update` reaching a real SQL Server connection attempt, and the API started with `Database:Provider=SqlServer` stopping at the same connection attempt instead of silently creating a schema. The Development in-memory path still starts with nothing installed.
- Auth flows end to end: login, permission-gated 403, refresh rotation, reuse detection revoking every session, lockout after five failures, password reset single use.
- Catalogue, stock adjustments, transfers, order creation, confirmation issuing stock, oversell rejection leaving stock untouched, cancellation returning stock, partial and full payments, refunds.
- Approvals: threshold queuing, self-approval blocked, double decision blocked, approval applying the stock change, discount approval blocking confirmation.
- Approval ceilings end to end: an order inside the role's ceiling passing with no request, a salesperson's
  over-ceiling order escalating to the branch manager, a branch manager's to the general manager, the
  general manager needing no approval, a ceiling edited on a role changing the next order immediately, and
  a reviewer below the required rung being refused (403) while the request stays pending. The seeded
  defaults are read back from a database the real initializer built.
- Audit rows with old and new values, notification inbox, SignalR hub negotiation with and without a token.
- Hangfire with the five recurring jobs registered, health checks green.
- The reset-token shortcut as an opt-in: with the setting absent the `forgot-password` response carries no
  token in Development, with `Security__ExposeResetTokenInResponse=true` it does, and with the same setting
  on in Production the API refuses to start and names the setting.
- The no-Docker path still starts with no configuration: `appsettings.Development.json` carries a local
  signing key, and the API refuses that same key outside Development.
- The compose files as files: `docker-compose.yml` defaults `ASPNETCORE_ENVIRONMENT` to `Production`,
  requires `MSSQL_SA_PASSWORD` and `JWT_SIGNING_KEY`, leaves the administrator password empty, and sets the
  reset-token shortcut to false; `docker-compose.development.yml` is the only place Development appears.

Not verified here, because this environment has no Docker daemon:

- SQL Server itself: no server was reachable here, so the migration has never been executed against a live instance. What is checked is the DDL it generates (row versions, check constraints, filtered indexes), that the snapshot matches the model, and that startup calls the migrator rather than `EnsureCreated`. The first real `docker compose up` is still the first real SQL Server run.
- Redis and RabbitMQ: both are switched off in Development. The cache and the consumer are covered by unit tests and by their failure paths, but no live broker or cache was exercised.
- A live SignalR push arriving in a browser client: only hub negotiation, auth and the publisher code path.
- `docker compose up` and the Dockerfile: not built here, and no compose CLI was available either, so the
  compose changes are checked as files and by the deployment tests, not by a real `up`. The startup guard
  and the reset-token behaviour were run for real with `dotnet run`, in both environments.

Two more honest notes: AutoMapper 15 is patched against the recursion advisories but is commercially licensed, and there is no email delivery and no multi-tenancy. The web interface lives in [`../frontend`](../frontend).

## Layout

```
Erp.sln
Directory.Build.props
docker-compose.yml · docker-compose.development.yml · Dockerfile · .env.example
src/Erp.Domain/           Common, Entities, Enums, Exceptions
src/Erp.Application/      Common (interfaces, options, caching, approvals), DTOs, Interfaces, Mapping, Services
src/Erp.Infrastructure/   Persistence (context, configurations, repositories, migrations, seeding), Identity, Caching, Messaging, BackgroundJobs
src/Erp.Api/              Controllers, Middleware, Security, Services, Hubs, Notifications
tests/Erp.UnitTests/      Domain, Services, Api, Infrastructure, Deployment
```

Seeded data on first run: 23 permissions, 8 roles with their approval ceilings, the admin account, 2 branches, 3 warehouses, 4 categories, 8 products, 16 stock rows, 3 customers and 3 employees.
