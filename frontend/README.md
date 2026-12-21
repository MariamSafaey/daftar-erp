# Daftar ERP - web interface

The front end for the Erp.sln .NET 9 API. React 19 + TypeScript + Vite, Arabic-first RTL with an English toggle.
Every screen reads the real API. There is no mock layer and no fixture data in the UI.

## Prerequisites

- Node 20 or newer
- .NET 9 SDK (for the API)

## 1. Run the API (port 5080)

```bash
cd erp-backend
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080
dotnet run --project src/Erp.Api
```

`appsettings.Development.json` sets `Database.Provider` to `InMemory`, so no SQL Server instance is needed for
local work and the database starts empty on every launch. On start the API seeds the admin user and the demo
master data (`Seed.Enabled`, `Seed.DemoData`).

To use SQL Server instead, set `Database.Provider` to `SqlServer` and provide a connection string named
`Default` (for example in `appsettings.Development.json` or with
`ConnectionStrings__Default="Server=localhost;Database=Erp;Trusted_Connection=True;TrustServerCertificate=True"`),
then apply the EF migrations.

Health check: `curl -s -o /dev/null -w "%{http_code}" http://127.0.0.1:5080/swagger/index.html` should print 200.

## 2. Run the UI (port 5173)

```bash
npm ci
npm run dev
```

Open http://127.0.0.1:5173. `vite.config.ts` proxies `/api` and `/hubs` to `http://127.0.0.1:5080`, so the browser
stays on one origin and the API needs no CORS rule. The API base path used by the client is `/api/v1`
(`src/lib/api.ts`). If the API runs somewhere else, change the two proxy targets in `vite.config.ts`.

Production build: `npm run build` (type-checks with `tsc -b`, then `vite build` into `dist/`).

## 3. Logins

The API seeds one account, the administrator (`admin@erp.local`), with the development password from
`appsettings.Development.json`. The demo seeder in `scripts/seed.mjs` creates a second operator the first time it
runs, so approvals have a real approver and the permission differences are visible: a branch manager sees fewer
actions than the super admin.

The sign-in screen shows a demo hint with a fill button for the public demo account, `demo@erp.local`. On the live
demo that account is read-only, so a visitor can open every screen and change nothing. If your demo account
differs, change it in `fillDemo` in `src/pages/Login.tsx` and the `auth.demo` line in `src/lib/i18n.tsx`.

## 4. Re-seed demo data

The default seed leaves the figures at zero. One command fills a realistic working day - customers, products,
stock, orders across the state machine, payments, an approval request - through the public API only:

```bash
node scripts/seed.mjs
```

Run it against a running API on 5080. The two accounts it signs in with come from `SEED_ADMIN_EMAIL`,
`SEED_ADMIN_PASSWORD`, `SEED_APPROVER_EMAIL` and `SEED_APPROVER_PASSWORD`; the defaults are local development
values. It is safe to run again: it reuses what already exists instead of
duplicating it. Because the Development provider is in-memory, the data lasts until the API restarts.

## Deployment

`scripts/build-prod.sh https://your-host` bakes the API address into the bundle at build time. The notification
hub follows that address; set `VITE_HUB_URL` only if the hub lives somewhere else.

Routing is client-side: any static host needs to serve `index.html` for unknown paths (`public/_redirects`).

## Layout of the source

```
src/pages        one file per route (Dashboard, Orders, OrderDetail, Customers, Catalogue, Stock,
                 Approvals, Audit, Reports, Org, Employees, Users, Roles, Login)
src/ui           shared primitives (Card, Drawer, Pill, Pager, ...) and the motion components
src/layout       the app shell: sidebar, mobile nav drawer, top bar, language switch
src/lib          api client, auth context, i18n (ar/en), formatters, GSAP + Lenis setup
src/styles       design tokens, pages, components
scripts          the demo data seeder and the production build helper
```

## Notes for whoever picks this up

- **Language and direction.** Arabic is the default; the toggle switches to English and sets `dir="ltr"`. The
  layouts are built for both directions, so check a screen in both before calling it done. Latin names and codes
  inside Arabic tables go through `<Bdi>` so they do not scramble.
- **Numbers.** Latin digits everywhere, including in Arabic, per the brief.
- **Table folding.** On phones the wide tables do not scroll sideways. They carry a `.table--fit` class and their
  secondary columns are marked `.col-opt` / `.col-date` / `.col-cost` / `.col-status` / `.col-actions`; the hidden
  values are repeated inside the row (`.only-narrow`) or in a detail drawer. Adding a column to one of those tables
  means deciding which side of the fold it belongs on.
- **Class naming.** The mobile nav wrapper is `.navdrawer`, deliberately not `.drawer`, because `.drawer` belongs to
  the slide-over primitive. Two components sharing that class name and a `drawer-in` keyframe will hide each other.
- **Motion.** GSAP + ScrollTrigger and Lenis are wired in `src/lib`, and the entrance components respect
  `prefers-reduced-motion`.

## Live updates

`src/lib/realtime.ts` connects to `/hubs/notifications` with the access token and listens for
`ReceiveNotification`. The payload is not used to patch a screen: the notification only means "something
changed for this user", and the affected queries refetch from the API. If the socket cannot connect or drops,
nothing breaks - the app falls back to React Query's normal refetch on navigation, and the sidebar badge keeps
its 60-second poll.

The server emits a notification per user (approval requested, approval decided), so a change that produces no
notification for the signed-in user will not arrive live.

## Delete and edit

Delete is wired on every controller that exposes it: products, categories, customers, branches, warehouses,
employees, users and roles. Each one asks for confirmation first, and when the API refuses (a customer with
orders, a branch that still has warehouses) the dialog stays open and shows the server's own message. System
roles have no delete button. Orders and payments have no delete anywhere - the API does not expose one.

Edit uses the same drawer as create: customers, branches, warehouses, employees and users send a PUT. Codes and
email addresses are fixed once created, matching what the API's update requests accept.

## Not wired yet

- No live per-entity broadcast: see "Live updates" above.
- Categories can be created and deleted but not renamed in the UI (the API has a PUT for it).
- Orders and payments cannot be deleted, by design.
