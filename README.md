# Daftar ERP · دفتر

An Arabic-first ERP for a company that sells from more than one warehouse: orders, customers, catalogue, stock across warehouses, payments, approvals with per-role ceilings, an audit trail of every change, and reports. The interface is right-to-left Arabic by default with an English switch, and the permission rules are enforced on the API, not hidden in the UI.

Built with **ASP.NET Core 9**, **SQL Server**, **React** and **TypeScript**.

![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4) ![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Web%20API-512BD4) ![SQL Server](https://img.shields.io/badge/SQL%20Server-2022-CC2927) ![React](https://img.shields.io/badge/React-19-61DAFB) ![TypeScript](https://img.shields.io/badge/TypeScript-7-3178C6) ![Vite](https://img.shields.io/badge/Vite-8-646CFF) ![RTL](https://img.shields.io/badge/UI-Arabic%20RTL-0f766e)

**Live demo:** https://daftar-erp.runasp.net

The demo sign-in is `demo@erp.local`. The sign-in page has a **تعبئة** (Fill) button next to the demo account that fills its password, so the demo needs no password printed here. That account holds the read-only Auditor role on purpose: it opens every screen, including the audit trail, the roles screen and the approval ceilings, it shows no write actions at all, and a write forced past the interface is refused by the API with a 403. You can click through the whole product and change nothing. The site runs on a free host, so the first visit after a quiet period can take a few seconds to wake up.

[![20-second tour of Daftar ERP, click to play: the dashboard, an order with its timeline, the approvals board and the audit trail](docs/erp-quick-poster.png)](docs/erp-quick.mp4)

**20-second tour** (click the still to play): the dashboard, an order with its timeline, the approvals board and the audit trail, recorded from the live site, with music and no narration. Music: «Inspired» by Kevin MacLeod ([incompetech.com](https://incompetech.com)), licensed under [Creative Commons BY 4.0](https://creativecommons.org/licenses/by/4.0/).

![Dashboard](docs/screenshots/01-dashboard.png)

## Contents

- [What it is](#what-it-is)
- [Who it is for](#who-it-is-for)
- [Screenshots](#screenshots)
- [Modules](#modules)
- [Roles and permissions](#roles-and-permissions)
- [Approval ceilings](#approval-ceilings)
- [Audit log](#audit-log)
- [Architecture](#architecture)
- [Repository layout](#repository-layout)
- [Run it locally](#run-it-locally)
- [Configuration](#configuration)
- [Tests](#tests)
- [What is deliberately not built](#what-is-deliberately-not-built)
- [Security notes](#security-notes)

## What it is

A company with branches and warehouses has three problems that spreadsheets handle badly.

1. **Stock is counted in more than one place.** The same product sits in Cairo and in Alexandria, gets moved between them, and a sale in one branch has to reduce the right warehouse at the moment the order is confirmed, not at the end of the month.
2. **Discounts and big orders are given away quietly.** A salesperson can shave a price or commit a large order without anyone senior seeing it. The fix is a limit per role and an approval step above it, not a policy document.
3. **Nobody can say who changed what.** When the numbers on an order differ from what someone remembers, there has to be a record of the previous value, the new value, who did it and when.

Daftar ERP is a working implementation of those three ideas in one system, wrapped in an Arabic interface that a branch employee can use without translating anything. Every order line keeps a snapshot of the price it was sold at, stock movements are signed and traceable, every approval decision records the rung it was decided at, and every write goes through an audit trail that stores before and after values.

It is a portfolio project, not a production deployment: the feature set is complete and the rules are enforced on the server, but see [What is deliberately not built](#what-is-deliberately-not-built) for the parts a real deployment would still need.

## Who it is for

- **Wholesale and distribution companies** that sell from a warehouse or two and want orders, stock and money in one place.
- **Branch managers** who need to see their branch's orders and approve what their salespeople cannot.
- **Owners and general managers** who want a ceiling on what anyone can approve alone, and a record of everything that happened.
- **Accountants and auditors** who need payments, reports and an audit trail without edit rights over the sales data.
- **Arabic-speaking teams**, which is why the interface is RTL first and the money, dates and error messages are Arabic rather than translated strings glued onto an English layout.

## Screenshots

All screenshots were taken from the live demo at a 1440 px desktop width and a 390 px phone width, in the Arabic interface.

| | |
|---|---|
| **Orders** — status chips, filters, search, paging, totals per order. | **Order detail** — the order timeline beside the lines, the totals panel, and the payments recorded against it. |
| ![Orders](docs/screenshots/02-orders.png) | ![Order detail](docs/screenshots/03-order-detail.png) |
| **Approvals** — what is waiting, what was decided, and the ladder the requests are distributed over. | **Stock** — quantity per product per warehouse, reorder threshold, and a filter for what is below it. |
| ![Approvals](docs/screenshots/04-approvals.png) | ![Stock](docs/screenshots/05-stock.png) |
| **Audit log** — every change with its action, entity, user, IP and time, expandable to the before and after values. | **Reports** — daily movement, top customers, discounts, stock below threshold, with an Excel export. |
| ![Audit log](docs/screenshots/06-audit-log.png) | ![Reports](docs/screenshots/07-reports.png) |
| **Roles and permissions** — the eight roles with the permissions each one holds. | **Approval ceilings** — the ladder, each rung's discount and order-value ceiling, and who may approve. |
| ![Roles and permissions](docs/screenshots/08-roles-permissions.png) | ![Approval ceilings](docs/screenshots/09-approval-ceilings.png) |
| **Phone view, orders** — the same list at 390 px. | **Phone view, dashboard** — KPIs stacked for a phone. |
| ![Mobile orders](docs/screenshots/10-mobile-orders.png) | ![Mobile dashboard](docs/screenshots/11-mobile-dashboard.png) |

## Modules

### Dashboard

Period KPIs (reserved revenue, order count, average order, stock value at cost, collected), a reserved-revenue chart for the last 30 days, an order-status ring, top items by revenue, the approvals waiting for a decision, the latest orders, items under the reorder threshold, the latest stock movements and revenue per branch. Every number is computed by the API from the orders and payments themselves, not stored as a counter.

### Orders

Draft, confirmed, paid, shipped, completed, cancelled. An order is created with line snapshots (product, quantity, unit price at the time of sale), a discount, tax and notes, and then moves through its lifecycle:

- **Confirm** issues stock from the chosen warehouse inside one transaction, so the order and the stock movement either both happen or neither does.
- **Cancel** returns the stock. Cancelling an order that is already confirmed or paid raises an approval instead of cancelling outright.
- **Ship** and **complete** record the rest of the lifecycle.
- **Edit and delete** are allowed on drafts only, and are scoped by role: a salesperson may only touch orders they raised, a branch manager any order in their branch, and the general manager and administrators any order. Deleting is a soft delete, refused if stock has moved or money has been taken.
- Order numbers come from a database sequence, so two people saving at the same moment never collide.
- Overselling is refused with a conflict rather than silently going negative.

### Customers and catalogue

Customers with contact details, a branch and their order history. A nested category tree and products with SKU, unit, price, cost and a reorder threshold. Product edits are guarded by a row version, so two people editing the same product cannot overwrite each other without noticing.

### Stock

Stock per product per warehouse, with the reorder threshold visible on every row and a filter for what is at or below it. Corrections are signed movements (receipt, issue, transfer, adjustment, return) rather than overwrites, so the movement history explains every number. A transfer between warehouses is two movements written in one transaction. A correction above the configured quantity threshold is queued for approval instead of being applied.

### Payments

Payments against an order with method (cash, card, bank transfer, wallet), partial settlement allowed, and refunds that restore the order's paid amount. The dashboard separates **reserved** money (orders that left draft) from **collected** money (completed payments only), because those are different questions.

### Approvals

A request queue with three states: waiting, approved, rejected. A request carries a machine-readable reason (`order.discount.over_ceiling`, `order.total.over_ceiling`, `order.cancel.after_confirmation`, `stock.adjust.large_correction`, `manual`) plus the facts to display, so an Arabic screen renders the reason in Arabic instead of showing an English sentence the server wrote. Each request records the rung it needs, the roles that can decide it now, and whether the caller is one of them. Self-approval is refused, a request cannot be decided twice, and a reviewer below the required rung is refused while the request stays pending.

### Audit log

Every write produces an audit row with the user, the action, the entity and its id, the IP address, the trace id, the timestamp, and the before and after values as JSON. The log can be filtered and each row expands to a field-by-field diff. `GET /audit-logs/fields` returns the catalogue of audited entities and fields with stable keys, so the UI can label a diff in Arabic without hardcoding English column names.

### Reports

Sales summary for a period with day boundaries in Cairo time, top customers, discounts given, stock below threshold, and revenue per branch. Export to one Excel workbook with a sheet per section, right-to-left, money as numbers and Arabic headers, or a single section as Excel or CSV.

### Organization, employees and users

Branches with a profile (address, phone, working hours, manager, coordinates), warehouses attached to branches, employees optionally linked to a login, and users with roles, lock and unlock. There is no public sign-up: creating a user needs `users.write`.

### Roles and permissions

Roles are bundles of permissions, and the roles screen edits the bundle, the role's ceiling and the role's position on the approval ladder. The permission check runs in the API as a policy per endpoint, so hiding a button in the UI is never the only thing standing between a role and an action.

### Notifications

A per-user inbox with unread counts, pushed live over SignalR: approval requested, approval decided, low stock, order status changed, payment received, account locked. The same payload carries a stable reason code and display facts next to the English text, so the client can render it in Arabic.

## Roles and permissions

Eight roles ship with the system, from a salesperson to the super administrator. The permission count per role is the number of the 23 permissions the role holds.

| Role | Permissions | Can | Cannot |
|---|---|---|---|
| **SuperAdmin** | 23 of 23 | Everything, including users, roles, ceilings, the audit trail and the background jobs dashboard. Sits at the top of the approval ladder. | Nothing is out of scope. |
| **Admin** | 23 of 23 | The same breadth as SuperAdmin, one rung below it on the ladder. | Nothing is out of scope. |
| **GeneralManager** | 14 | Orders, stock adjustments, payments read, approvals decide, reports, employees, branches and warehouses read, the ladder read. Decides anything above a branch manager's ceiling. | No user or role administration, no audit trail, no payments write. |
| **BranchManager** | 14 | The same operational set as the general manager, scoped to their branch, and the ladder read. | No user or role administration, no audit trail, no payments write, and cannot approve above their own ceiling. |
| **Auditor** | 12 | Reads everything: users, roles, branches, warehouses, employees, catalogue, stock, orders, payments, approvals, audit trail, reports. | Writes nothing at all. No orders, no stock, no payments, no decisions. |
| **SalesAgent** | 8 | Creates and edits their own draft orders, records payments, reads the catalogue and stock. | No stock movements, no approvals, no reports, no customers beyond the order screens, no branch or warehouse edits. |
| **Accountant** | 6 | Reads orders, records and refunds payments, reads reports and the audit trail, reads branches. | No orders write, no stock, no approvals, no users or roles. |
| **WarehouseKeeper** | 6 | Reads orders, records stock receipts, issues, transfers and adjustments, reads products, branches and warehouses. | No payments, no reports, no audit trail, no customers, no approvals. |

The 23 permissions, grouped as the API groups them:

| Group | Permissions |
|---|---|
| Users | `users.read`, `users.write` |
| Roles | `roles.read`, `roles.write` |
| Organization | `branches.read`, `branches.write`, `warehouses.read`, `warehouses.write`, `employees.read`, `employees.write` |
| Catalogue | `products.read`, `products.write` |
| Stock | `stock.read`, `stock.adjust` |
| Sales | `orders.read`, `orders.write`, `payments.read`, `payments.write` |
| Governance | `approvals.read`, `approvals.decide`, `audit.read` |
| Reports | `reports.read` |
| Operations | `hangfire.manage` |

Three rules are worth stating explicitly, because they are the ones a reader would test:

- **The server decides, not the menu.** Every endpoint carries a permission policy. A request from a role without the permission gets a 403 with a stable error code, whether or not the button was visible in the UI.
- **Read is not write.** The auditor and the accountant hold read permissions on most of the system and no write permission on the modules they only inspect.
- **Orders are scoped by ownership and branch.** Holding `orders.write` is not enough to edit any order: the API also checks who raised it and which branch the caller belongs to.

## Approval ceilings

A ceiling belongs to a role, not to the system as a whole, and it has three figures the roles screen can edit:

| Figure | Meaning |
|---|---|
| `maxDiscountPercent` | The largest discount this role may give on its own, as a share of the subtotal. Empty means no limit. |
| `maxOrderTotal` | The largest order total this role may commit on its own. Empty means no limit. |
| `approvalLevel` | Where the role sits on the ladder. A higher rung decides more. `0` means the role is on no ladder, so nothing escalates to it. |

The seeded ladder:

| Level | Role | Max discount | Max order value | May approve |
|---|---|---|---|---|
| 50 | SuperAdmin | no ceiling | no ceiling | yes |
| 40 | Admin | no ceiling | no ceiling | yes |
| 30 | GeneralManager | no ceiling | no ceiling | yes |
| 20 | BranchManager | 15% | 50,000 EGP | yes |
| 10 | SalesAgent | 5% | 5,000 EGP | no |

WarehouseKeeper, Accountant and Auditor sit on no rung, so nothing escalates to them and they cannot approve.

How an order is decided when it is created:

1. The API reads the acting user's ceiling from their role, taking the most permissive role when a user holds several.
2. Inside both dimensions at once, the order goes through and no approval exists at all.
3. Above it, the request goes to the lowest rung above the actor whose ceiling still covers the order. A rung that does not hold `approvals.decide` is skipped rather than becoming a dead end.
4. Above every ceiling, the top of the ladder decides, because an order that size is a decision for the person at the top.
5. The required rung is frozen on the request. A reviewer below it is refused, and editing a ceiling afterwards does not move a decision that is already waiting for someone.

The same ladder covers large stock corrections and cancellations after confirmation, and a signed-in user can always read their own ceiling from `GET /auth/me`.

## Audit log

An EF Core `SaveChanges` interceptor writes an audit row for every change, inside the same transaction as the change itself, so there is no window where a write exists without its record. Each row stores the actor, the action, the entity name and id, the IP address, the trace id, the timestamp, and the old and new values as JSON.

- **Before and after.** An edit stores both sides, so the diff is a fact rather than a reconstruction.
- **Deletes keep the contents.** A soft delete records the row's values as they were before the delete, plus the flags that say it is deleted.
- **Stable field keys.** `GET /audit-logs/fields` lists every audited entity and field with a key, which is what lets the Arabic screen label a diff without English column names leaking into the interface.
- **Retention.** A weekly background job removes audit rows older than 12 months.

## Architecture

Clean Architecture, four projects, dependencies pointing inward.

```
Erp.Api              controllers · middleware · SignalR hub · rate limiter · swagger · DI composition
Erp.Infrastructure   EF Core + SQL Server · Redis · RabbitMQ · Hangfire · JWT issuing · seeding
Erp.Application      use cases · DTOs · AutoMapper profiles · paging · interfaces the outer layers implement
Erp.Domain           entities · enums · invariants (no framework, no database)
```

Controllers never touch a `DbContext`, and the domain knows nothing about HTTP, EF Core or Redis.

| Concern | Choice |
|---|---|
| Runtime | .NET 9, ASP.NET Core Web API |
| Data | EF Core 9, SQL Server 2022 (in-memory provider for local development) |
| Caching | Redis via StackExchange.Redis, or in-process memory when none is configured |
| Messaging | RabbitMQ with a dead-letter queue, or an in-process dispatcher when none is configured |
| Realtime | SignalR (notification inbox and live order updates) |
| Background jobs | Hangfire, five recurring jobs |
| Auth | JWT bearer, 15 minute access tokens, refresh tokens stored as SHA-256 hashes and rotated on use, PBKDF2-SHA256 passwords |
| Docs | Swagger / OpenAPI 3 with a bearer scheme |
| Logging | Serilog console and rolling file |
| Front end | React and TypeScript, Arabic RTL first with an English switch |
| Tests | xUnit, EF Core in-memory, SQLite for the concurrency suite, Moq |

Redis and RabbitMQ are optional. With neither configured the API runs on one database: the cache falls back to process memory and integration events are dispatched in the same process, both behind the same interfaces.

```
Client (React, RTL)
   │  HTTPS, JWT bearer
   ▼
Erp.Api  ── permission policy per endpoint ── rate limiter ── ProblemDetails
   │
   ├── Erp.Application  (use cases, approval policy, reports, exports)
   ├── Erp.Infrastructure (EF Core, Redis, RabbitMQ, Hangfire, identity)
   └── SQL Server (orders, stock, payments, approvals, audit)
```

The full API surface, the request and response conventions, the background jobs, the messaging events and the report export format are documented in [backend/README.md](backend/README.md).

## Repository layout

```
.
├── README.md                  this file
├── .gitignore
├── backend/                   the ASP.NET Core 9 solution
│   ├── Erp.sln
│   ├── src/Erp.Api            controllers, middleware, hub, composition root
│   ├── src/Erp.Application    use cases, DTOs, approval policy, exports
│   ├── src/Erp.Domain         entities, enums, invariants
│   ├── src/Erp.Infrastructure persistence, identity, caching, messaging, jobs
│   ├── tests/Erp.UnitTests    the test suite
│   ├── appsettings.example.json
│   ├── .env.example
│   ├── Dockerfile
│   └── docker-compose.yml
├── frontend/                  the React and TypeScript app
└── docs/                      screenshots and the 20-second tour used above
```

## Run it locally

### Prerequisites

- .NET 9 SDK
- Node.js 20 or newer
- SQL Server 2022 (or Docker, for the compose file). The development profile can also run on the in-memory provider with nothing installed.

### Backend, fastest path (no database server)

```bash
cd backend
dotnet restore
dotnet run --project src/Erp.Api
```

`appsettings.Development.json` points the database at the EF in-memory provider and turns Redis and RabbitMQ off, so the API starts with nothing installed. Swagger is at `http://localhost:5080/swagger`. Development seeds an administrator (`admin@erp.local` with the development password from `appsettings.Development.json`) and, when `Seed:DemoData` is on, a demo company.

### Backend, full stack

```bash
cd backend
cp .env.example .env          # then fill in the three blank secrets the file explains
docker compose up --build
```

The compose file runs the API in **Production**, and two secrets have no default: `MSSQL_SA_PASSWORD` and `JWT_SIGNING_KEY`. The stack refuses to start without them rather than falling back to a published value. For a local stack with the developer conveniences, name the override file:

```bash
docker compose -f docker-compose.yml -f docker-compose.development.yml up --build
```

That override is the only place the Development profile appears.

| Service | Address |
|---|---|
| API and Swagger | http://localhost:8080/swagger |
| SQL Server | `localhost:1433` |
| Redis | `localhost:6379` |
| RabbitMQ and its management UI | `localhost:5672`, http://localhost:15672 |

Schema changes are owned by EF Core migrations, applied at startup.

### First administrator

Public sign-up does not exist: `POST /auth/register` needs a signed-in user holding `users.write`. The first account comes from a one-time bootstrap step. Set `Seed__AdminPassword` to a real secret, start the API once, and it creates the first administrator only when the database holds no users at all. Outside the Development environment the shipped development password is refused outright, so a deployment cannot come up with a publicly known administrator password.

### Frontend

```bash
cd frontend
npm ci
npm run dev
```

Vite serves the app on `http://localhost:5173` and proxies `/api` and `/hubs` to `http://127.0.0.1:5080`, so the browser stays on one origin and the API needs no CORS rule. For a split deployment, with the SPA on a static host and the API somewhere else, copy `.env.production.example` to `.env.production`, set `VITE_API_BASE` to your API, then run `scripts/build-prod.sh <api-host>`; the build lands in `dist/`.

The interface is React 19, TypeScript and Vite. Data comes from the API through React Query, live updates through the SignalR client, the Arabic and English switch is a small i18n module, and the motion layer is GSAP with Lenis, respecting `prefers-reduced-motion`. The Arabic and Latin type is self-hosted in `public/fonts` and `public/fonts2` with its licences beside it.

To fill a local database with a realistic working day, run `node scripts/seed.mjs` against the running API. It goes through the public endpoints only, creates a second operator the first time so approvals have a real approver, and is safe to run again.

## Configuration

No real secret is in this repository. The application settings file that ships with the API,
[`backend/src/Erp.Api/appsettings.json`](backend/src/Erp.Api/appsettings.json), carries placeholders only, and
[`backend/.env.example`](backend/.env.example) does the same for the environment variables the compose file reads.
The parts you must fill in look like this:

```json
{
  "ConnectionStrings": {
    "Default": "Server=PLACEHOLDER;Database=PLACEHOLDER;User Id=PLACEHOLDER;Password=PLACEHOLDER;Encrypt=True;TrustServerCertificate=True;MultipleActiveResultSets=True;"
  },
  "Jwt": {
    "SigningKey": "REPLACE_WITH_A_RANDOM_SECRET_AT_LEAST_32_CHARS",
    "AccessTokenMinutes": 15,
    "RefreshTokenDays": 7
  },
  "Seed": {
    "AdminEmail": "admin@erp.local",
    "AdminPassword": "REPLACE_WITH_A_STRONG_ADMIN_PASSWORD"
  }
}
```

What you must set to run it:

| Setting | What it is |
|---|---|
| `ConnectionStrings__Default` | A SQL Server connection string. Migrations are applied at startup. |
| `Jwt__SigningKey` | Your own random secret, at least 32 characters. The API refuses to start with the published placeholder, or with the local development key outside Development. |
| `Seed__AdminPassword` | A strong password for the first administrator, needed once. Empty by default, and then no administrator is created and the log says how. Refused if it is the published placeholder or the development fixture. |
| `ASPNETCORE_ENVIRONMENT` | `Development` for local runs, `Production` on a server. |
| `Seed__DemoData` | Optional: seeds the demo company used in the screenshots. |

The approval thresholds (`Approvals:StockAdjustmentThreshold`, `Approvals:DiscountThresholdPercent`, `Approvals:CancelAfterConfirmationRequiresApproval`), the rate limits and the report time zone are documented in [backend/README.md](backend/README.md).

## Tests

The suite lives in `backend/tests/Erp.UnitTests`: 298 test methods, 360 cases with theory data, and no external services needed.

| Suite | What it covers |
|---|---|
| Domain | Order totals, the state machine, stock deltas, payment transitions, approval decisions |
| Services | Auth, stock adjustments and transfers, orders, payments and refunds, approvals, ceilings and escalation, reports and their caching |
| Api | The real host over HTTP: sign-in, the permission matrix (401 and 403 per role), paging, RFC 7807 errors, approval by a second user, order confirmation dropping stock, oversell conflicts, payments and refunds, reports, audit log |
| Infrastructure | The model and the migration script against the SQL Server provider: row versions, check constraints, filtered indexes, the order-number sequence, no model drift |
| Concurrency | Real concurrency on SQLite: two managers approving one request, two cashiers creating orders at once, the UPDATE statement an approval decision sends |
| Deployment | The compose and Dockerfile wiring, including the provider overrides |

```bash
cd backend
dotnet test
```

## What is deliberately not built

- **Multi-tenancy.** One company per deployment. There is no tenant column and no tenant switching.
- **Email delivery.** There is no SMTP provider in scope, so the notification inbox is in-app and the password-reset flow cannot send a message. Returning the reset token in the response body is an opt-in development setting (`Security:ExposeResetTokenInResponse`), off by default in every environment and refused at startup outside Development.
- **Purchasing and suppliers.** Stock comes in through receipts and adjustments, not through purchase orders or supplier invoices.
- **Payroll, accounting ledgers and tax filing.** The system records payments against orders; it is not a general ledger and does not file anything.
- **Returns as a workflow.** A refund is recorded against a payment; there is no separate return document with its own stock flow.
- **A mobile app.** The web interface is responsive and works at phone width, which is the mobile story here.

## Security notes

Two real secrets were in the deployed configuration and were replaced with placeholders before publication: the JWT signing key and the live administrator password. The placeholders are not decorative: the API refuses to start while `Jwt:SigningKey` is still the published placeholder, and the seeder refuses to create the first administrator with the published placeholder password in every environment, Development included. The development fixture password that appears in the seeder, the compose file, the environment sample and the tests is refused outside the Development environment. The password-reset shortcut that returns a token in the response body is off by default in every environment, and the API refuses to start with it on outside Development. The connection strings, mailboxes and phone numbers of the deployed instance are not in this repository, and the database in the sample configuration points at `PLACEHOLDER`.

One credential is in the source on purpose: the public demo account's password in `frontend/src/pages/Login.tsx`, because the sign-in page's fill button has to type it. That account is the read-only demo described at the top of this file; it is not the administrator, and the fill button is how a visitor meets it. Every other account's password comes from configuration or is created through the API.

The Arabic and Latin type in `frontend/public` is self-hosted with its licences beside it (SIL Open Font License texts in `public/fonts/LICENSE.txt` and `public/fonts2/LICENSE.txt`).

The application enforces its own rules server-side: permission policies per endpoint, order scoping by owner and branch, approval ceilings read from the database, lockout after repeated failed sign-ins, refresh token rotation with reuse detection, rate limiting, and audit rows written in the same transaction as the change they describe.

## License

No license file is included. The source is published for viewing and review; if you want to reuse it, ask the author.
