# Phase 4 · T3 technical walkthrough: `restore-delivery` and self-heal

> Ticket: Phase 4 · T3 ([engakhattab/Talabat_API#51](https://github.com/engakhattab/Talabat_API/issues/51)) ·
> Parent spec: [engakhattab/Talabat_API#49](https://github.com/engakhattab/Talabat_API/issues/49) ·
> Design: [`specs/012-delivery-test-readiness/design.md`](../../specs/012-delivery-test-readiness/design.md),
> "Restore", "Idempotency", Seams 1 and 2. Builds on [P4-T2](P4-T2-technical-walkthrough.md).

## 1. Domain and business intent

After a Delivery E2E run the fixture orders are claimed, picked up or half-created, and the test **Delivery Agent** may
be Busy with a location. T3 brings everything back to a known state, **without deleting anything and without bypassing
a rule**:

- **`restore-delivery`** ends every non-terminal order of the fixture Customer through the real use cases, each with a
  **Reason Code** (`Other` plus a note, which `Other` requires):
  - **before the Hand-over** (fulfillment not yet `HandedOver`): the Admin cancels on the restaurant's behalf. This
    cancels the Delivery and frees its agent (**BR-FUL-006**);
  - **after the Hand-over** (`PickedUp` / `OutForDelivery`): a cancel is no longer allowed, so the assigned agent
    **fails** the delivery (**BR-DEL-018**), which frees the agent (**BR-DEL-015**).
  - Then the test agent is `Available`, online, with no location. Ended orders stay as history. On a clean state it
    changes nothing.
- **Self-heal in `prepare-delivery`** (spec #49 decision, replacing T2's interim `delivery_fixtures_dirty`):
  pristine → same ids, `healed: false`; clean slate (no active order, agent Available) → create, `healed: false`;
  anything else → restore, then create both orders anew, `healed: true`.

## 2. Layer-by-layer flow

```
CLI --e2e-provision restore-delivery --output json
  → IE2EDeliveryFixtures.RestoreAsync
     guard + configuration (no DB) → prerequisites from `prepare` → fixture Customer (refuse non-owned; none = nothing)
     → active orders (read model) → for each, NEW DI scope:
          Delivery PickedUp/OutForDelivery → FailDeliveryHandler(delivery, assigned agent, Other, note)
          otherwise                       → CancelFulfillmentHandler(order, Admin, Other, note)
     → FreeAgentAsync: reload agent, GoOnline if needed, clear location, save
  ← {schemaVersion, operation: "restore-delivery", agent}

prepare-delivery: … → FindPristine? return : (needs heal? EndOrders + FreeAgent) → create two orders → healed flag
```

The Application use cases decide every transition; the fixture only chooses which one to call.

## 3. File-by-file breakdown

### `Talabat.Infrastructure/Development/E2E/E2EDeliveryFixtures.cs` (modified)

- `PrepareAsync`: the pristine check moved first; the refusal became the heal branch.
- `RestoreAsync` (new): the operation; shares guard, configuration check and prerequisite lookup with prepare.
- `EndOrdersAsync` (new): chooses the legal end path per order, each in its own DI scope (same reason as T2: a use
  case is one unit of work, like one HTTP request).
- `FreeAgentAsync` (new): `ReloadAsync` first, because the cancel/fail use cases changed the agent in *other*
  scopes and the tracked copy here is stale. `GoOnline` is a domain operation. Clearing the location is not (there is
  no domain method), so the marker-owned agent's owned `CurrentLocation` is set to null through EF, the same dev-only
  pattern `E2EStaffFixtures` uses for the Admin flag. Still Busy after ending the fixture orders means the agent holds a
  non-fixture delivery: refused with `delivery_agent_busy_elsewhere` rather than touching someone else's order.
- `FindFixtureCustomerAsync` (new): restore must not *create* the Customer (it "deletes nothing" and should create
  nothing either), but must still refuse a non-owned user at that email.

### `E2EProvisioningContracts.cs` (modified)

`RestoreDelivery` operation value, `RestoreAsync` on `IE2EDeliveryFixtures`, `E2EDeliveryRestoreResult(SchemaVersion,
Operation, Agent)` and its `Serialize` overload.

### `E2EProvisioner.cs`, `Talabat.Identity/E2EProvisioningCommand.cs` (modified)

The provisioner refuses `RestoreDelivery` (one entry point). The CLI parses `restore-delivery`, dispatches it, and the
usage text lists it.

### Tests

`E2EDeliveryFixturesTests` (SQL Server) and `E2EProvisioningCommandTests`:

| # | Test | Proves |
|---|---|---|
| 10 | `Gate_sequence_prepare_mutate_restore_prepare` | the Phase 4 gate sequence end to end |
| 11 | `Claimed_fixtures_are_healed_with_new_pristine_orders` | heal (replaces T2's dirty test) |
| 12 | `An_interrupted_run_is_healed` | heal with a missing order |
| 13 | `A_busy_agent_is_healed` | heal through the fail path |
| 14 | `Restore_never_touches_the_phase_3_e2e_customer_orders` | isolation |
| 15 | `Restore_refuses_an_unsafe_environment_before_database_access`, `Restore_refuses_a_fixture_customer_that_is_not_marker_owned` | safety gates |
| 16 | `Restore_output_has_the_agent_and_no_orders_credentials_or_pii` | output |
| 17 | `Restore_delivery_is_recognised`, `Restore_delivery_with_extra_arguments_is_refused`, usage test | CLI |

## 4. Tricky concepts and decisions

- **Replacing a test is allowed only with a revised rule.** T2's `Non_pristine_fixtures_are_refused_as_dirty` encoded
  an *interim* rule. The red commit names the rule that replaces it (spec #49 self-heal) and adds the replacement test
  in the same commit, as CLAUDE.md requires.
- **Why the end path depends on the Hand-over.** After pickup the food has left the restaurant; a restaurant/Admin
  cancel is refused by the domain. The only legal end is a delivery failure by the agent holding it.
- **Who fails it.** The issue says "as the test agent"; the code uses the Delivery's *assigned* agent, which is the
  test agent in every fixture scenario and the only agent the domain allows to fail it anyway.
- **Second restore is a no-op** because ended orders are filtered out of the active list and the agent is already
  Available with no location: no use case runs, nothing is saved that changes.
- **`healed` on a clean slate is `false`.** After a restore, prepare finds no active order and an Available agent:
  nothing needed healing, so it just creates.
- **No outer transaction**, for the same reason as T2: each use case commits its own unit of work. A run interrupted
  midway leaves a state the next `prepare-delivery` heals.

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(e2e): restore-delivery ends fixture orders and prepare-delivery heals` | Red: tests 10–17, T2 test 4 replaced (rule named). |
| `feat(e2e): restore-delivery and prepare-delivery self-heal` | Green. |
| `docs(learning): Phase 4 T3 technical walkthrough` | This document. |

## 6. Self-check questions

1. Which use case ends an order that is `ReadyForPickup` but claimed, and which ends one that is `OutForDelivery`? Why not the same one?
2. Why must `FreeAgentAsync` reload the agent before changing it?
3. Why is clearing the location done through EF instead of a domain method, and why is that acceptable here only?
4. When does `prepare-delivery` return `healed: true`, and when `false` even though it creates orders?
5. What makes the second `restore-delivery` a no-op?
