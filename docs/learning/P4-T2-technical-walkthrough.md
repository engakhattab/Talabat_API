# Phase 4 · T2 technical walkthrough: `prepare-delivery`

> Ticket: Phase 4 · T2 ([engakhattab/Talabat_API#50](https://github.com/engakhattab/Talabat_API/issues/50)) ·
> Parent spec: [engakhattab/Talabat_API#49](https://github.com/engakhattab/Talabat_API/issues/49) ·
> Design: [`specs/012-delivery-test-readiness/design.md`](../../specs/012-delivery-test-readiness/design.md),
> "Fixture operations", Seams 1 and 2. (`T2-technical-walkthrough.md` belongs to Phase 2, hence the `P4-` prefix.)

## 1. Domain and business intent

The Delivery app (Phase 5) needs an E2E suite, and every run of it needs two orders a **Delivery Agent** can work on:

- **`notReady`**: the restaurant accepted it (Order Fulfillment `Accepted`), so its Delivery exists and is
  `PendingAssignment` with no agent. An agent can claim it and arrive, but **pickup is refused** with
  `FulfillmentNotReady` (BR-FUL-005: the Hand-over needs a `ReadyForPickup` fulfillment).
- **`readyForPickup`**: fulfillment `ReadyForPickup`, Delivery `PendingAssignment`, unassigned. The full
  claim → arrive → pickup → out for delivery → deliver path works.

Rules this ticket relies on, never bypasses:

- **Checkout** creates the order and its fulfillment `AwaitingRestaurant` only (BR-FUL-001); **acceptance** creates the
  Delivery (BR-DEL-016). So the only legal way to get a pending Delivery is cart → checkout → accept.
- The orders belong to a dedicated **fixture Customer**: marker-owned (its display name carries the marker), with an
  address, **no password** and never signing in. It is separate from the Phase 3 E2E Customer, so the Customer
  journey and the Delivery journey cannot disturb each other.
- **Pristine** (design): exactly two non-terminal fixture-Customer orders, one `Accepted`, one `ReadyForPickup`, both
  Deliveries pending with no agent, and the test agent `Available`. Pristine → return the same ids (`healed: false`).
- **Interim rule for T2** (issue #50): anything not pristine fails with `delivery_fixtures_dirty`. T3 replaces this with
  "restore, then recreate" (`healed: true`).

## 2. Layer-by-layer flow

```
Talabat.Identity CLI: --e2e-provision prepare-delivery --output json
  E2EProvisioningCommand.Parse → Operation = PrepareDelivery
  RunAsync → scope → IE2EDeliveryFixtures.PrepareAsync()           (Infrastructure, dev-only)
    1. E2EEnvironmentGuard (Development/E2E + Enabled) + configuration check   ← no DB access yet
    2. prerequisites from `prepare`: owned restaurant + available happy product,
       test Admin, approved test agent (E2EStaffFixtures.FindAsync)            → else delivery_prerequisites_missing
    3. fixture Customer: create (no password, Customer role, owned address) or repair;
       a non-owned user at that email                                         → delivery_customer_fixture_not_owned
    4. load the Customer's non-terminal orders (Order ⨝ OrderFulfillment ⟕ Delivery, no tracking)
       none + agent Available → create both orders:
          new DI scope → ClearCartHandler → AddCartItemHandler → CheckoutHandler      (Application use cases)
                       → IE2EOrderAdvancer.AdvanceAsync(order, Accepted | ReadyForPickup)
                            → AcceptOrderHandler (creates the Delivery) → StartPreparing → MarkReady
       pristine → same ids; otherwise → delivery_fixtures_dirty
  ← E2EProvisioningJson.Serialize(E2EDeliveryFixturesResult) on stdout
```

Domain and Application are unchanged: the fixture only *calls* the existing use cases.

## 3. File-by-file breakdown

### `src/Talabat/Talabat.Infrastructure/Development/E2E/E2EDeliveryFixtures.cs` (new)

The operation. It lives in Infrastructure next to `E2EProvisioner` and `E2EOrderAdvancer` because it is a dev-only
tool that needs EF (`TalabatDbContext`), ASP.NET Core Identity (`UserManager<User>`) and the DI container, none of
which Application may reference. It orchestrates use cases rather than writing states: it is a *client* of the
Application layer, like a controller, and that keeps every business rule in force.

- `ValidateConfiguration`: marker length, the fixture Customer email must contain the e2e email marker, the catalog
  names exist. Runs before the database is touched, so an unsafe configuration never reaches SQL Server.
- `LoadPrerequisitesAsync`: finds `prepare`'s fixtures by the same ownership descriptions `E2EProvisioner` writes
  (`[marker] fixture:restaurant`, `[marker] fixture:happy-product`). It never creates them, so `prepare` stays the one
  owner of the catalog and staff baseline.
- `EnsureFixtureCustomerAsync`: create or repair. Ownership = exact display name
  `Talabat E2E Delivery Fixture Customer [marker]`. Created with `UserManager.CreateAsync(user)` (no password).
- `LoadActiveOrdersAsync` / `FindPristine`: a read model with `AsNoTracking`, so the check cannot accidentally change
  anything. "Ended" = fulfillment Rejected/Cancelled or Delivery Delivered/Cancelled/Failed.
- `CreateOrderAsync`: **one DI scope per order** (see §4).
- The private `ActiveOrder` record keeps the pristine rule readable in one place.

### `E2EProvisioningContracts.cs` (modified)

`E2EProvisioningOperation.PrepareDelivery`; `IE2EDeliveryFixtures`; result records `E2EDeliveryFixturesResult`,
`E2EDeliveryFixtureOrders`, `E2EDeliveryFixtureOrder`; a `Serialize` overload (web casing gives `schemaVersion`,
`notReady`, `readyForPickup`). A separate interface mirrors `IE2EOrderAdvancer`: the output shape differs from
`prepare`'s, and forcing it through `E2EProvisioningResult` would mean nullable fields for every operation.

### `E2EProvisioningOptions.cs`, `Talabat.Identity/appsettings.json` (modified)

New `DeliveryFixtureCustomerEmail` (`e2e.delivery.customer@talabat.test`). An email is not a secret, and like the Admin
and agent emails it is configuration; passwords are not involved at all.

### `E2EProvisioner.cs` (modified)

`ExecuteAsync(PrepareDelivery)` throws `unsupported_operation`, like `AdvanceOrder`, so the operation has one entry
point.

### `Talabat.Infrastructure/DependencyInjection.cs` (modified)

Registers `IE2EDeliveryFixtures` as scoped (it holds the scoped `DbContext`).

### `Talabat.Identity/E2EProvisioningCommand.cs` (modified)

Parses `prepare-delivery` (exactly `--output json`, no other arguments), dispatches it, and the unknown-operation
message now lists every supported operation (the "usage text").

### Tests

- `tests/Talabat.Infrastructure.Tests/Development/E2E/E2EDeliveryFixturesTests.cs` (new): Seam 1, tests 1–8, on SQL
  Server (Testcontainers, LocalDB fallback), each in its own database.
- `tests/Talabat.Infrastructure.Tests/Development/E2E/E2ETestHost.cs` (modified): configures the fixture Customer email.
- `tests/Talabat.Identity.Tests/E2EProvisioningCommandTests.cs` (modified): Seam 2, test 9 (parse, extra arguments
  refused, usage lists `prepare-delivery`).

| # | Test | Proves |
|---|---|---|
| 1 | `Fresh_run_creates_not_ready_and_ready_for_pickup_orders_for_the_fixture_customer` | states, ownership, no password, JSON shape |
| 2 | `Second_run_on_pristine_fixtures_returns_the_same_ids_and_changes_nothing` | idempotency |
| 3 | `Pickup_of_the_not_ready_order_is_refused_with_fulfillment_not_ready` | the fixture really is "not ready" |
| 4 | `Non_pristine_fixtures_are_refused_as_dirty` | interim `delivery_fixtures_dirty` |
| 5 | `Missing_prepare_fixtures_fail_with_a_dedicated_code_and_create_nothing` | `delivery_prerequisites_missing` |
| 6 | `Unsafe_environment_is_refused_before_database_access`, `An_existing_fixture_customer_that_is_not_marker_owned_is_refused` | safety gates |
| 7 | `Output_contains_no_credentials_or_fixture_customer_pii` | no secrets / PII |
| 8 | `Orders_of_the_phase_3_e2e_customer_are_untouched` | fixture isolation |
| 9 | `Prepare_delivery_is_recognised`, `Prepare_delivery_with_extra_arguments_is_refused`, `Usage_for_an_unknown_operation_lists_prepare_delivery` | CLI |

## 4. Tricky concepts and decisions

- **One DI scope per order.** The first green run failed: `OrderItem.UnitPrice#Money.OrderItemOrderId is part of a key
  and so cannot be modified`. Two checkouts in one `DbContext` make EF's change tracker see the second order's owned
  `Money` rows as re-parenting the first's. In production every checkout is its own HTTP request (its own scope), and
  the E2E lifecycle tests already use "one DI scope per step" for the same reason. So each order is created in a fresh
  scope via `IServiceScopeFactory`: it matches how the use cases are meant to run.
- **No outer transaction.** `prepare` wraps its work in one transaction, but checkout and acceptance commit through
  `IUnitOfWork.ExecuteInTransactionAsync` themselves (BR-FUL-001, BR-DEL-016). Nesting them is not possible, so an
  interrupted run can leave one order behind. That is exactly the "interrupted run" case: T2 reports it as dirty, T3
  heals it.
- **Why refuse "dirty" instead of fixing it now?** Healing means ending orders through the real cancel/fail use cases
  and resetting the agent: that is T3's `restore-delivery`. Doing half of it here would duplicate T3; the issue makes
  the refusal explicit and temporary.
- **Agent `Available` is part of pristine.** A Busy agent cannot claim, so returning "ready" fixtures with a Busy agent
  would make the E2E suite fail later and further from the cause.
- **Ownership before mutation.** The fixture Customer is looked up with `IgnoreQueryFilters()` (soft-deleted users
  count) and refused unless its display name is the marker-owned one; a real user who happens to have that email is
  never taken over, and no order is placed for them (test 6).
- **Output hygiene.** The result type has no field that could carry a password, the Customer's email, name or address;
  test 7 also asserts on the serialized text, so a future field cannot leak them silently.

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(e2e): prepare-delivery gives the Delivery suite two named orders` | Red: tests 1–9 named; stubs compile; 10 Seam-1 cases and 2 Seam-2 cases fail. |
| `feat(e2e): prepare-delivery creates the Delivery fixture orders` | Green: the operation, CLI and option. |
| `docs(learning): Phase 4 T2 technical walkthrough` | This document. |

## 6. Self-check questions

1. Why can `prepare-delivery` not insert a `Delivery` row directly, and which rule creates it?
2. Which test proves `notReady` is really not ready, and through which use case does it fail?
3. Why does each fixture order run in its own DI scope? What error appears otherwise, and why does production never see it?
4. What exactly makes the fixtures "pristine", and why is the agent's status part of it?
5. What does T3 change about the `delivery_fixtures_dirty` path, and why was it left out of T2?
