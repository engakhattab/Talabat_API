# Phase 4 — Delivery app test & contract readiness (design)

Status: Draft (awaiting owner acceptance) · Milestone M2 Delivery Agent · Roadmap Phase 4 · Date 2026-12-09

Source decisions: Phase 4 grilling Q1–Q15 (2026-12-09). Blueprint: `docs/delivery-backend-readiness-plan.md`
"Phase 5 — Test and Contract Readiness"; `ROADMAP.md` wins wherever they differ. Domain language: `CONTEXT.md`.

## Problem Statement

The Delivery Agent app (Phase 5, frontend) cannot start until its end-to-end tests have deterministic backend state
and its contracts are trustworthy.

- There is no command that puts an order in front of the test Delivery Agent. The E2E provisioner creates a Customer,
  a catalog, a test Admin and an approved, online test agent, and `advance-order` can push an existing order forward,
  but nothing creates the order. Somebody must check out by hand first.
- There is no way to return the delivery side to a known state. A test that claims, picks up or fails a delivery
  leaves the agent Busy or the order half-way, and the agent can hold only one active delivery, so the next run is
  blocked.
- The committed OpenAPI contracts are not really guarded (issue #46). The parity tests compare only `paths`, compare
  raw text, and pass silently when the committed file is missing, so a schema change in `components` goes unnoticed
  and the frontend clients can drift from the running API.

## Solution

1. The committed-contract parity tests for the Customer, Delivery and Admin APIs compare the **whole** OpenAPI
   document semantically (independent of whitespace and property order) and fail when the committed file is missing.
   A green parity test in CI (which runs on a fresh SQL Server) is the proof that contracts are reproducible from a
   clean database.
2. A new provisioner operation `prepare-delivery` creates a fixed, named set of two orders for the Delivery app,
   owned by a dedicated marker-owned fixture Customer, through the real use cases:
   - **notReady** — the order is accepted (fulfillment `Accepted`), its Delivery is `Pending` and unassigned;
   - **readyForPickup** — fulfillment `ReadyForPickup`, its Delivery is `Pending` and unassigned.
   It is idempotent: untouched fixtures are returned as they are; anything else is healed (restored, then recreated).
3. A new provisioner operation `restore-delivery` ends every non-terminal order of the fixture Customer through the
   real use cases and returns the test agent to Available and online with no location. It deletes nothing.

## User Stories

1. As the owner, I want one command that gives the Delivery E2E suite an accepted-but-not-ready order and a
   ready-for-pickup order, so that I never check out by hand before a test run.
2. As the Delivery E2E suite, I want the two fixture orders identified by name (`notReady`, `readyForPickup`), so that
   each scenario picks the right order without relying on ordering.
3. As the Delivery E2E suite, I want each fixture order's `orderId` and `deliveryId`, so that I can call the agent
   routes and assert on the right Delivery.
4. As the Delivery E2E suite, I want the test agent's id and email and the pickup restaurant's id and name in the
   output, so that I can assert on queue entries and sign in the right user.
5. As the Delivery E2E suite, I want `notReady` to exist, so that I can prove claim → arrive → pickup is refused with
   `FulfillmentNotReady` until the restaurant marks the order ready.
6. As the Delivery E2E suite, I want to move `notReady` to `ReadyForPickup` with the existing `advance-order`, so that
   I can continue the same scenario to pickup and delivery.
7. As the Delivery E2E suite, I want `readyForPickup` to exist, so that I can run the full deliver, release and
   fail-after-pickup scenarios.
8. As the owner, I want `prepare-delivery` to be a no-op when the fixtures are untouched, so that running it twice
   returns the same ids.
9. As the owner, I want `prepare-delivery` to heal itself after a test run or an interrupted run, so that the E2E
   preflight is a single command.
10. As the Delivery E2E suite, I want a `healed` flag in the output, so that I know why the ids changed.
11. As the owner, I want `restore-delivery` to end leftover fixture orders, so that the test agent is free and the
    queue holds no stale fixture orders.
12. As the owner, I want `restore-delivery` to use the real Admin cancel before the Hand-over, so that every business
    rule (BR-FUL-006) still applies.
13. As the owner, I want `restore-delivery` to use a real delivery failure after the Hand-over, so that the rule that
    a handed-over order cannot be cancelled (BR-DEL-018) still holds.
14. As the owner, I want `restore-delivery` to put the test agent back to Available, online, with no location, so
    that the next run starts from the same agent state.
15. As the owner, I want `restore-delivery` on a clean state to change nothing, so that it is safe to run any time.
16. As the owner, I want restore to keep ended orders as history instead of deleting rows, so that no code bypasses
    the aggregates.
17. As the owner, I want the Delivery fixtures owned by their own fixture Customer, so that the Customer E2E suite
    (Phase 3) and the Delivery E2E suite never cancel or see each other's orders.
18. As the owner, I want the fixture Customer to have no password, so that no new credential or environment variable
    is needed.
19. As the owner, I want `prepare-delivery` to fail with a clear error code when `prepare` has not been run, so that I
    know which command is missing.
20. As the owner, I want both new operations refused outside Development/E2E and without explicit enablement, so that
    they can never touch production data.
21. As the owner, I want both operations to refuse to touch users or orders that are not marker-owned, so that a
    real account is never modified.
22. As the owner, I want the JSON output versioned and free of passwords, tokens, connection strings and Customer
    PII, so that it is safe to log in CI.
23. As the owner, I want the existing `prepare`, `restore` and `advance-order` operations unchanged, so that the Phase 3
    Customer E2E keeps working.
24. As a developer, I want a parity test to fail when any part of a committed contract differs from the runtime
    document, so that schema changes cannot slip in unnoticed.
25. As a developer, I want a parity test to fail when the committed contract file is missing, so that deleting a
    contract cannot make the test pass.
26. As a developer, I want the parity comparison to ignore formatting and property order, so that the test fails only
    on real differences.
27. As a developer, I want the same parity rules for the Customer, Delivery and Admin APIs, so that every committed
    contract is guarded equally.
28. As the frontend developer (Phase 5), I want the Delivery and Admin contracts to be trustworthy, so that generated
    clients match the running API without hand edits.

## Implementation Decisions

### Contract parity (issue #46)

- One semantic JSON comparison is used by the parity test in each of the three API test projects. It compares the
  whole document (at least `paths` and `components`), ignores whitespace and object property order, and keeps array
  order.
- A missing committed contract file fails the test with a message naming the file and how to regenerate it.
- No contract content changes are expected. If the stricter test reveals drift, the contract is regenerated in its own
  commit and the frontend copy (`npm run api:copy`) is noted as a follow-up in the ticket.
- "Reproducible from a clean DB" means the parity tests pass in CI on a fresh SQL Server. No extra
  regenerate-and-diff CI step.

### Fixture operations

- Two new values of the existing provisioning operation, exposed on the existing CLI as `prepare-delivery` and
  `restore-delivery`. No new public provisioner, no HTTP surface. The existing operations are unchanged.
- Same safety gates as today: Development/E2E environment only, explicit enablement, marker ownership verified before
  any mutation, refusal before database access when unsafe.
- `prepare-delivery` requires the fixtures of `prepare` (catalog restaurant and products, test Admin, approved test
  agent). If any is missing it fails with a dedicated error code and does not create them itself.
- **Fixture Customer**: a second marker-owned Customer (with a delivery address) dedicated to the Delivery fixtures. It
  has no password and never signs in. `prepare-delivery` creates or repairs it.
- **Order creation** runs through the real use cases: fill the fixture Customer's cart from the marker-owned catalog,
  check out (order + fulfillment `AwaitingRestaurant`), then use the existing order advancer as the Admin on the
  restaurant's behalf: accept (creates the Delivery, BR-DEL-016) for `notReady`; accept, start preparing and mark
  ready for `readyForPickup`.
- **Pristine** means: exactly two non-terminal fixture-Customer orders, one with fulfillment `Accepted` and one with
  `ReadyForPickup`, both Deliveries `Pending` with no assigned agent, and the test agent Available.
- **Idempotency**: pristine → return the existing ids, `healed: false`. Otherwise (claimed, progressed, extra or
  missing order, agent Busy, interrupted run) → run `restore-delivery`, then create both orders anew, `healed: true`.
- **Restore** ends every non-terminal fixture-Customer order with the real use cases and a Reason Code:
  before the Hand-over → Admin cancel (cancels the Delivery and frees the agent, BR-FUL-006); after the Hand-over
  (`PickedUp` / `OutForDelivery`) → delivery failure as the test agent (BR-DEL-018, frees the agent per BR-DEL-015).
  Then the test agent is set Available and online with its location cleared. Ended orders stay as history; nothing is
  deleted. Restore on a clean state is a no-op.
- **Output** (versioned JSON, ids only):

  ```json
  {
    "schemaVersion": 1,
    "operation": "prepare-delivery",
    "healed": false,
    "agent": { "id": 0, "email": "…" },
    "restaurant": { "id": 0, "name": "…" },
    "orders": {
      "notReady": { "orderId": 0, "deliveryId": 0 },
      "readyForPickup": { "orderId": 0, "deliveryId": 0 }
    }
  }
  ```

  No passwords, tokens, connection strings, or fixture-Customer name/address. `restore-delivery` reports the same
  `schemaVersion`/`operation` and the agent, with no orders.
- No migrations, no domain changes, no API routes or contracts change.

## Testing Decisions

- Good tests drive the public entry points and assert on observable results (the returned JSON and the persisted
  aggregate state), never on internal helper calls.
- **Seam 1 — provisioner entry point on real SQL Server** (Infrastructure tests, Testcontainers with LocalDB fallback):
  - idempotency sequence: prepare-delivery twice (same ids, `healed: false`) → mutate (claim/pickup through the use
    cases) → restore-delivery twice (orders ended by the right path, agent Available/online/no location, second run a
    no-op) → prepare-delivery again (`healed` reflects the state, two pristine orders);
  - self-heal after a simulated interruption and with a Busy agent;
  - pickup of `notReady` is refused with `FulfillmentNotReady`;
  - fixture orders belong only to the fixture Customer; the Phase 3 E2E Customer's orders are untouched by restore;
  - missing `prepare` fixtures → dedicated error code; unsafe environment/configuration → refused before DB access;
    non-marker-owned fixture Customer → refused;
  - output contains no credentials or Customer PII.
  - Prior art: the existing provisioner idempotency, unsafe-configuration and marker-ownership tests, and the order
    advancer tests.
- **Seam 2 — CLI parsing** (Identity tests): the two new operation names are recognised and the usage text lists them.
  Prior art: the existing provisioning command tests.
- **Seam 3 — runtime OpenAPI document** (Customer, Delivery and Admin API tests through their test factories): the
  strengthened parity test. Coverage-only rule applies: prove it with temporary mutations of the committed contracts
  (e.g. remove `restaurantName` from `OrderSummaryDto` in the Customer contract, a schema change in each of the Delivery
  and Admin contracts, and a deleted committed file), see the tests fail, revert, and record each mutation in the commit
  message and the walkthrough.

## Out of Scope

- A pending-applicant fixture and any applicant-state contract (frontend roadmap Phase G).
- The real-token (PKCE) smoke test; it becomes the Phase 5 preflight.
- A CI step that regenerates contracts and diffs them.
- Any change in the frontend repository, including `npm run api:copy`, unless a ticket changes a contract.
- Hard deletion of fixture orders; configurable fixture counts or states.

## Further Notes

- Integration branch: `feature/phase-4-delivery-readiness`; one task branch and PR per ticket into it; one PR into
  `main` at the gate. Merge commits only, CI green.
- Gate: fixture operations idempotent on SQL Server (Seam 1 sequence green in CI) and contracts reproducible from a
  clean DB (Seam 3 green in CI).
- No new glossary terms and no ADR: the decisions follow existing rules (BR-FUL-006, BR-DEL-015/016/018).
