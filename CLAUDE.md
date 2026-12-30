# Talabat backend — project context

Food-delivery platform (Talabat-style) built as a DDD / Clean Architecture modular monolith.
Roles: Customer, Delivery Agent, Admin, Restaurant Owner (backend and app complete).

- Backend (this repo): `D:\link-dev\talabat` → `github.com/engakhattab/Talabat_API`, default branch `main`.
- Frontend: `D:\link-dev\talabat-frontend` → `github.com/engakhattab/talabat-frontend`, default branch `master`
  (Angular 22 workspace in `talabat-web/`; the `customer` and `delivery` apps exist).
- **Master plan: `ROADMAP.md`** — milestones, phases, gates, and the current position. Read it first; it wins over
  older plans. Audit evidence and history: `PROJECT_STATUS_REPORT.md`.
- **Domain language: `CONTEXT.md`** (glossary). Use its terms: *Delivery Agent* (never courier/driver), *Restaurant
  Owner*, *Order Fulfillment*, *Release*, *Hand-over*, *Customer Order Status*, *Reason Code*.
- **Order lifecycle (accepted design): `specs/011-order-lifecycle/design.md`** + ADRs in `docs/adr/`.

## Solution layout (`src/Talabat/Talabat.slnx`, .NET 10, EF Core 10.0.9, Duende IdentityServer 8.0.2)

| Project | Notes |
|---|---|
| `Talabat.Domain` | Aggregates `User` (unified identity + customer/agent/admin/restaurant-owner capabilities), `Restaurant` (nullable owner, RowVersion)/`Product`, `Cart`, `Order` (immutable, **no status**), `OrderFulfillment` (kitchen lifecycle, one per order, RowVersion), `Delivery` (8-state lifecycle, RowVersion). Repository interfaces live here. |
| `Talabat.Application` | Plain handler classes (no MediatR) registered in `DependencyInjection.cs`; return `UseCaseResult<T>`. |
| `Talabat.Infrastructure` | `TalabatDbContext` (Identity DbContext over `User`), repositories, `UnitOfWork`, `UserCapabilityService`, migrations, E2E provisioner. |
| `Talabat.Api.Shared` | Plumbing every API host uses: scope and persisted-capability authorization, `UseCaseResult` → ProblemDetails, `DomainExceptionHandler`. References only Application; never copy it into a host. |
| `Talabat.API` | **Folder name ≠ assembly**: it builds `Talabat.Customer.API`. Routes `/api/me/*`, `/api/catalog/*`. |
| `Talabat.Delivery.API` | Routes `/api/agent/*`. |
| `Talabat.Admin.API` | Routes `/api/delivery-agent-applications/*` (approve/reject/suspend/reactivate agents) and `/api/orders/{id}/*` (act on a restaurant's behalf: accept, reject, start-preparing, mark-ready, cancel, release-agent). |
| `Talabat.RestaurantOwner.API` | Owner host (Phase 6): audience `talabat.owner.api`, scope `owner.api`, policy = scope + `RestaurantOwner` role + persisted capability. Routes `/api/owner/*` (my restaurants, details, pause/resume, opening hours, description, product catalog, active board, history, order details and order commands). Reads go through `IRestaurantOwnerQueries` (Application contract, EF `AsNoTracking` projections in Infrastructure); a foreign restaurant is 404 like a missing one. Contract `openapi/owner-api.json`, not copied to the frontend yet. |
| `Talabat.Identity` | OIDC provider + Razor login/register (`/auth/*`); `--e2e-provision` CLI: Customer/Admin/agent/Restaurant Owner test fixtures, `advance-order`, Delivery fixtures (`prepare-delivery` / `restore-delivery`). |
| `tests/*` | Domain, Application, Architecture, Infrastructure, Identity, Customer.API, Delivery.API, Admin.API, RestaurantOwner.API. |

## Architecture rules (enforced by `tests/Talabat.ArchitectureTests`)

- Dependency direction: hosts → Application → Domain; Infrastructure implements Domain/Application abstractions.
- Domain may reference only `Microsoft.Extensions.Identity.Stores` (so `User : IdentityUser<int>`) — a sanctioned
  exception in `.specify/memory/constitution.md`. No EF, ASP.NET Core, Duende, or JWT types in Domain/Application.
- Business keys stay `CustomerId` / `Delivery.AssignedAgentId`; both reference `AspNetUsers.Id`.
- Cross-aggregate work goes through domain services (e.g. `DeliveryAssignmentDomainService`) or an Application use
  case — never through controllers. No domain events/outbox exist yet.

## Conventions

- **Errors**: domain exceptions → `DomainExceptionMapper` → `ApplicationError` category → HTTP status via
  `UseCaseResultExtensions.ToProblemDetails()` (Validation 400, NotFound 404, Conflict 409, Unavailable 422,
  OwnershipMismatch 403). ProblemDetails carry a root `errorCode`. The global `DomainExceptionHandler` uses the same
  mapping, so exceptions escaping a handler keep their status.
- **Identity of the caller** always comes from the token `sub` via `ICurrentUser`; `me` routes never accept user IDs.
  Policies = scope + role + persisted-capability check (`CurrentUser` re-reads `UserType` from the DB).
- **Atomic multi-aggregate writes**: `IUnitOfWork.ExecuteInTransactionAsync`. Checkout saves order + fulfillment + cart
  in one transaction (BR-FUL-001); acceptance saves the fulfillment + the new delivery in one (BR-DEL-016); pickup
  saves the delivery + the hand-over in one (BR-FUL-005). Rules: `docs/fulfillment/fulfillment-business-rules.md`
  and `docs/delivery/delivery-business-rules.md`.
- **Paging**: `PageRequest` clamps page ≥ 1 and pageSize 1..50; repositories page in SQL and return real totals.
- **OpenAPI contracts are committed** (`*/openapi/*-api.json`) and parity-tested against the runtime document. If a
  contract changes intentionally, regenerate it, then byte-copy it to `talabat-frontend/talabat-web/openapi/`
  (`npm run api:copy` in the frontend does exactly that) and regenerate the frontend client.
- Checkout's 422 returns the typed `CheckoutUnavailableResponse` (the SPA depends on `unavailableItems`); it is the
  one sanctioned non-ProblemDetails error response.
- **Test-first (mandatory):** name the test cases, write them and see them fail before writing production code for any
  feature, bug fix, or domain transition; production code only makes those tests pass. Never weaken, skip, or delete
  tests to pass a gate. A test may be rewritten or removed only when an accepted design revises the rule it encodes:
  the commit names the rule ID and the replacement test lands in the same red commit.
  Coverage-only tickets (no new production code): when new tests pass at once against existing behaviour, prove they
  catch regressions with temporary mutations (break the target behaviour, see the new tests fail, revert) and record
  each mutation and its failing tests in the commit message and the walkthrough.
- **Learning walkthrough (mandatory, permanent):** every change ships `docs/learning/<ticket>-technical-walkthrough.md`
  before its PR opens. It explains the what, how and why of each file touched, for the owner's learning. The format
  and required sections are in `docs/learning/README.md`.
- **Phase discipline (strictly sequential):** work only on the current `ROADMAP.md` phase; no parallel tracks; do not
  start the next one until its gate passes. Every progress update states the current milestone/phase, completed
  phases, and the next phase. Multi-task phases use an integration branch `feature/phase-<n>-<slug>` with one task
  branch + PR per task into it, then one PR into `main` at the gate.
- Commits: Conventional Commits whose body explains the bug, root cause, and fix.
- **Git attribution (strict, permanent):** Never add Claude, Anthropic, or AI attribution as git commit author or via
  `Co-authored-by` trailer. All commits must strictly use the local git config user and email with zero AI
  co-authorship metadata.

## Commands (run from repo root)

```bash
dotnet build src/Talabat/Talabat.slnx
dotnet test src/Talabat/Talabat.slnx
dotnet test tests/Talabat.Delivery.API.Tests --filter "FullyQualifiedName~AssignmentConcurrency"
dotnet list src/Talabat/Talabat.slnx package --vulnerable --include-transitive
dotnet ef migrations add <Name> --project src/Talabat/Talabat.Infrastructure --startup-project src/Talabat/Talabat.API
dotnet ef database update --project src/Talabat/Talabat.Infrastructure --startup-project src/Talabat/Talabat.API
```

- CI (`.github/workflows/ci.yml`) = Release build + full `dotnet test` (SQL Server container) + the vulnerability gate,
  on pushes and pull requests to `main` and `feature/**`.
  The full suite takes ~6 min locally; Infrastructure/Identity tests fall back from Testcontainers to LocalDB (no Docker).
- Hosts: `.claude/launch.json` (Identity https://localhost:7237, Customer :7056, Delivery :7225, Admin :7310, Owner :7410).
  SPA clients: `talabat-customer-spa` (4200), `talabat-delivery-spa` (4300), `talabat-admin-spa` (4400),
  `talabat-owner-spa` (4500).
- GitHub: use `gh` (logged in as `engakhattab`); if Bash cannot find it, use `"/c/Program Files/GitHub CLI/gh.exe"`.

## Local environment gotchas

- DB: `Server=.\SQLEXPRESS;Database=talabat` (Windows auth). Integration tests create and drop their own
  `TalabatTest_*` databases; they never touch `talabat`.
- The repos were copied from another machine, so git reports "dubious ownership". Prefix git with
  `git -c safe.directory=*` (or the owner can add a global `safe.directory`).
- Node 24 (`C:\Program Files\nodejs`) and OpenJDK 21 are installed; shells started before the install may need them
  prepended to PATH. The `customer-web` launch entry serves the Angular app on http://localhost:4200.
- Bash on Windows: escaping `\` in JSON/connection strings is error-prone; prefer the Edit tool or PowerShell literals.
- `dotnet run --environment X` (.NET 10) sets an **environment variable** (`-e NAME=VALUE`), not the hosting
  environment; use a launch profile or `-e ASPNETCORE_ENVIRONMENT=Development`. Check the "Hosting environment" log
  line: only Development validates every DI registration at startup.

## E2E provisioner, `advance-order` and Delivery fixtures (dev only)

Run from repo root with `ASPNETCORE_ENVIRONMENT=Development` (or `E2E`) and `E2E__Provisioning__Enabled=true`;
refused in Production. Credentials come only from environment variables (never commit them): `E2E_CUSTOMER_EMAIL`,
`E2E_CUSTOMER_PASSWORD`, and optionally `E2E_ADMIN_PASSWORD` / `E2E_AGENT_PASSWORD` / `E2E_OWNER_PASSWORD` (without
them the test Admin, test agent and test Restaurant Owner exist but cannot sign in). Their emails are
`E2E:Provisioning:AdminEmail` / `DeliveryAgentEmail` / `RestaurantOwnerEmail` in `Talabat.Identity/appsettings.json`.

```bash
dotnet run --project src/Talabat/Talabat.Identity -- --e2e-provision prepare --output json
dotnet run --project src/Talabat/Talabat.Identity -- --e2e-provision advance-order --order <id> --to <state> --output json
dotnet run --project src/Talabat/Talabat.Identity -- --e2e-provision prepare-delivery --output json
dotnet run --project src/Talabat/Talabat.Identity -- --e2e-provision restore-delivery --output json
```

- `prepare` also creates/repairs the test Admin and an approved, online test Delivery Agent (marker-owned; ids and
  emails in the JSON, never passwords).
- `prepare` also creates/repairs the test Restaurant Owner (Phase 6, issue #71; marker-owned): grants the capability
  through `IUserCapabilityService.GrantRestaurantOwnerAsync` (role + security stamp in step), makes them owner of
  restaurant 1 "Cairo Grill" and leaves it listed. The JSON's `restaurantOwner` holds `id`, `email` and
  `restaurantId`, never a password. A damaged fixture (capability, role, ownership or listing) is repaired.
- `<state>` is `Accepted`, `Preparing`, `ReadyForPickup`, `PickedUp`, `OutForDelivery` or `Delivered`. It runs the real
  use cases step by step (restaurant steps as the Admin on the restaurant's behalf, delivery steps as the test agent),
  so every rule applies. Re-running a reached target is a no-op; going backwards (`order_past_target`) or advancing an
  ended order (`order_terminal`) fails. Past `ReadyForPickup` it needs `prepare` to have created the test agent, and
  the agent must be free (it can hold only one active delivery).
- `prepare-delivery` (Phase 4, spec `specs/012-delivery-test-readiness/design.md`) needs `prepare` first (else
  `delivery_prerequisites_missing`). It gives the Delivery E2E suite two orders of a dedicated, password-less fixture
  Customer (`E2E:Provisioning:DeliveryFixtureCustomerEmail`), both with an unassigned `Pending` delivery:
  `orders.notReady` (accepted; pickup refused with `FulfillmentNotReady`) and `orders.readyForPickup`. Untouched
  fixtures → same ids, `healed: false`; anything else → restore + recreate, `healed: true`.
- `restore-delivery` ends the fixture Customer's open orders through the real use cases (Admin cancel before the
  Hand-over, delivery failure after it), then sets the test agent Available/online with no location. It deletes
  nothing, never touches the Phase 3 E2E Customer, and is a no-op on a clean state.

## Domain & test gotchas

- Seeded catalog: restaurants 1 "Cairo Grill" and 2 "Nile Pizza"; product IDs start at **101** (101, 102, …).
- `RestaurantSummaryDto.IsActive` actually carries "is open now" (misleading name kept for contract stability).
- Approving an agent sets status `Offline`; it must `GoOnline` (Available) before claiming deliveries or updating location.
- **Checkout no longer creates the delivery**: an order has only a fulfillment (`AwaitingRestaurant`, customer sees
  `Placed`) until the restaurant/Admin accepts it; agents' pending queue is therefore empty for unaccepted orders.
- **There is no agent "cancel"**: an agent *releases* (`/release`, back to the queue for another agent) before pickup,
  or *fails* (`/fail`, with a reason code) after pickup. Only a restaurant/Admin order cancel cancels a delivery.
- Pickup needs the fulfillment `ReadyForPickup` (else `409 FulfillmentNotReady`); arrange tests with a ready
  fulfillment. A Busy agent cannot be suspended (release them first).
- The customer status is derived by `CustomerOrderStatusMapper` only, never stored; an impossible fulfillment ×
  delivery pair throws. The mapper test enumerates the whole grid, so a new state needs a row there.
- End-to-end lifecycle tests (design 35–36) live in `tests/Talabat.Infrastructure.Tests/EndToEnd` and drive the real
  use cases on SQL Server via `E2ETestHost` (one DI scope per step).
- Customer API test factory: the default test user (Id 1) **has** a profile — use `CreateUserWithoutProfile()` for
  "profile not created" scenarios.
- SQL Server `datetime2` loses `DateTimeKind`; `Delivery` restores UTC before ordering checks.

## Current status (2026-12-23)

- Position, completed phases and next phase: see "Current position" in `ROADMAP.md` (kept up to date there only).
- **Phase 2 (order lifecycle backend) is complete and on `main`**: checkout creates the fulfillment only, acceptance
  creates the delivery, agents release or fail (never cancel). `feature/phase-2-order-lifecycle` is finished; do not
  branch from it.
- **Phase 3 (Customer order tracking) is complete** (frontend `master` at `88368dd`, 2026-12-09), which completes M1.
- **Phase 4 (Delivery app test & contract readiness, backend) is complete and on `main`** (PR #56): parity tests
  compare whole contracts; `prepare-delivery` / `restore-delivery` provide the Delivery E2E fixtures.
- **Phase 5 (Delivery Agent app, frontend) is complete** (frontend `master` at `02e609b`, 2026-12-11), which completes M2.
- **Phase 6 (Restaurant Owner capability and API, backend) is complete** with its gate PR into `main`; PKCE sign-in
  evidence: `docs/gate/phase-6/pkce-smoke.md`. `feature/phase-6-restaurant-owner` is finished; do not branch from it.
- **Phase 6b (Otlob design in the existing apps) is complete.** Its backend part was small: B1 and B2 added
  fields to the Customer and Delivery contracts (additive, no migration), and B3 restyled the `Talabat.Identity` pages.
- **Phase 7 (Restaurant Owner app, frontend) is complete**, which completes M3. **Phase 8 (Admin operations, backend) is
  current**: design in `specs/014-admin-operations/design.md`, tickets in the Phase 8 plan of `ROADMAP.md`.
- **UI design (Otlob)** lives in the frontend repository: `docs/design/otlob-design-report-2026-12.md` (what a screen looks
  like) and `talabat-web/DESIGN.md` (values and rules for code; §8.4 covers the Identity pages). Users see "Otlob"; code,
  namespaces and client ids stay "Talabat".
- A local `talabat` database from before Phase 6 needs `dotnet ef database update` (`AddRestaurantOwnership`,
  `AddRestaurantPause`, `AddProductRemoval`), then `prepare` with `E2E_OWNER_PASSWORD` for the test owner.
- Phase 2 needs the local `talabat` database dropped and recreated once (`AddOrderFulfillment`, no backfill; owner
  approved).

## Agent skills

Which skill to run when, and in what order: `docs/agents/skills-workflow.md`.

### Issue tracker

Issues and tickets live in GitHub Issues for engakhattab/Talabat_API, managed with `gh`. See `docs/agents/issue-tracker.md`.

### Triage labels

Default five-role vocabulary (needs-triage, needs-info, ready-for-agent, ready-for-human, wontfix). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: root `CONTEXT.md` + `docs/adr/`. See `docs/agents/domain.md`.
