# T6 technical walkthrough: restaurant and Admin cancel after acceptance

> Ticket: Phase 2 · T6 ([engakhattab/Talabat_API#15](https://github.com/engakhattab/Talabat_API/issues/15)) ·
> Design: [`specs/011-order-lifecycle/design.md`](../../specs/011-order-lifecycle/design.md) D7, D9, D12, D13
> (Q2, Q18, Q20) · Branch: `feat/t6-cancel-after-acceptance` → `feature/phase-2-order-lifecycle`

This document explains what T6 built, where each piece lives, and why it lives there. It assumes you have read
[`CONTEXT.md`](../../CONTEXT.md) and the [T5 walkthrough](T5-technical-walkthrough.md).

---

## 1. Domain and business intent

### The story

T5 let an order end **before** the restaurant took it (rejection, customer cancellation). T6 lets it end **after**:

> **Restaurant cancellation**: the restaurant cancels an order it already accepted, any time up to ready for pickup
> (for example the fryer broke). It exists as a use case now; the Owner API that calls it comes in Phase 6.
>
> **Admin cancellation**: an Admin cancels any order from `Placed` through `ReadyForPickup`. The recorded actor is
> always `Admin`, even when the restaurant asked for it (that request is the `RestaurantRequested` reason code).

Once an order is accepted it has a **Delivery**, and maybe a **Delivery Agent** travelling to the restaurant. So a
cancellation now reaches three aggregates at once: the order fulfillment becomes `Cancelled`, the delivery becomes
`Cancelled`, and the agent becomes `Available` again. After **Hand-over** (the food is with the agent) nobody may cancel:
`409 OrderNoLongerCancellable`; that situation is a delivery failure (T7).

The agent is never pushed a notification (Q20). On the next poll the Delivery app finds no active delivery, the
history shows the delivery `Cancelled` with its reason code, and any further action on it returns the existing
terminal-state `409`.

### Ubiquitous language used

| Term | Meaning in T6 |
|---|---|
| **Cancellation** | Ending an order before hand-over. T6 adds the restaurant's and the Admin's rows of the D7 matrix. |
| **Reason Code** | Restaurant list: `ItemsUnavailable`, `KitchenIssue`, `Other`. Admin list: `CustomerRequested`, `RestaurantRequested`, `RestaurantUnresponsive`, `NoDeliveryAgentAvailable`, `SuspectedFraud`, `Other`. |
| **Hand-over** | The point of no return for cancellation. |
| **Delivery Agent** | Freed (`Available`) when the delivery they hold is cancelled, but stays recorded on it for history. |

### Business rules fulfilled

| Rule | Source | Where it is enforced |
|---|---|---|
| Cancellation matrix (actor × state) | D7, test 7 | `OrderFulfillment.CancelByRestaurant` / `CancelByAdmin` / `CancelByCustomer` |
| Restaurant cancels only from `Accepted`…`ReadyForPickup`; before that it rejects | D7, Q2 | `CancelByRestaurant` throws `InvalidOrderFulfillmentStatusTransition` on `AwaitingRestaurant` |
| Nobody cancels after hand-over | D7, test 24 | `EnsureCancellable` → `OrderNoLongerCancellable` |
| Admin is always the recorded actor | D7, Q18, test 23 | `CancelByAdmin` sets `CancellationActor.Admin` |
| Each action has its own codes; restaurant and Admin must give one | D13 | `FulfillmentReasons.RestaurantCancel` / `AdminCancel`, `ReasonCodeRequired` |
| Fulfillment, delivery and agent change in one transaction | D7, D12, tests 22–23 | `CancelFulfillmentHandler` + `ExecuteInTransactionAsync` |
| Agent freed but kept on the delivery for history | Q20 | `Delivery.CancelAssigned` + `DeliveryAssignmentDomainService.CancelDelivery` |
| Customer sees `Cancelled` when both are cancelled | D9, test 25 (part) | `CustomerOrderStatusMapper` |
| History shows the cancellation reason | Q20 | `GetDeliveryHistoryHandler` (only for fulfillments in `Cancelled`) |

`BR-FUL-006` (cancellation matrix) is written into the business-rule docs in T9. No existing tests are retired.

---

## 2. Layer-by-layer flow

### Write side: an Admin cancels (Admin API)

1. `POST /api/orders/{orderId}/cancel` with `{ reasonCode, note? }` hits `OrdersController.Cancel`. The `AdminAccess`
   policy (scope `admin.api` + Admin role + persisted capability) has already run.
2. The controller builds `CancelFulfillmentCommand(orderId, FulfillmentActor.Admin, reasonCode, note)`. It does no
   business work; it only translates HTTP into a command and the result back into HTTP.
3. `CancelFulfillmentHandler` loads the fulfillment (404 `OrderNotFound` if missing), the order's delivery (if any),
   and the delivery's assigned agent (if any).
4. It asks the **fulfillment** to cancel itself (`CancelByAdmin` or `CancelByRestaurant`, chosen by the actor), then
   asks the **domain service** to cancel the delivery and free the agent.
5. If any domain rule fails, nothing has been saved: the exception is mapped by `DomainExceptionMapper` to a result
   (400 / 403 / 409) and returned.
6. Otherwise one `SaveChangesAsync` runs inside `ExecuteInTransactionAsync`, so the three rows commit together.
   `RowVersion` on fulfillment and delivery makes a racing writer lose with `409 ConcurrencyConflict`.
7. The controller returns `orderId`, `fulfillmentStatus`, `cancelledBy`, `reasonCode`, `cancelledAt`.

### Restaurant cancel (no endpoint yet)

The same handler with `FulfillmentActor.Restaurant(restaurantId)`. The domain checks the restaurant owns the order
(`OrderFulfillmentRestaurantMismatch` → 403). The Owner API (Phase 6) will only need a controller action.

### Read side

- **Customer**: order details already go through `CustomerOrderStatusMapper`; it now accepts
  `(Cancelled, delivery Cancelled)` and shows `Cancelled`, `cancelledBy` and `reasonCode`.
- **Delivery Agent**: `GET /api/agent/deliveries/active` returns 404 (the delivery is no longer active).
  `GET /api/agent/deliveries/history` lists it as `Cancelled` with the new `reasonCode` field.

---

## 3. File-by-file breakdown

### Domain (`Talabat.Domain`)

- **`Aggregates/RestaurantOperations/OrderFulfillment.cs`**: adds `CancelByRestaurant` and `CancelByAdmin`, plus two
  private helpers. `EnsureCancellable` holds the "before hand-over and not already ended" rule once for both actors;
  `CancelAs` records actor, time, code and note. These are **aggregate invariants**: whoever calls them, the
  fulfillment cannot enter an illegal state, so they live on the aggregate, not in a handler.
- **`Aggregates/RestaurantOperations/FulfillmentReasons.cs`**: adds the `RestaurantCancel` and `AdminCancel` code
  lists from D13. Keeping every list in one class makes the D13 table reviewable in one place.
- **`Aggregates/DeliveryManagement/Delivery.cs`**: adds `internal CancelAssigned(agentId, time)`. The public `Cancel`
  still refuses when an agent is assigned (`DeliveryAgentCoordinationRequired`) because cancelling must also free the
  agent, which is another aggregate. `internal` means only the domain service (same assembly) can call it.
  `AssignedAgentId` is deliberately **not** cleared, so the delivery stays in that agent's history.
- **`DomainServices/DeliveryManagement/DeliveryAssignmentDomainService.cs`**: adds `CancelDelivery(delivery, agent?,
  time)`. A pending delivery is cancelled directly; an assigned one is checked (`EnsureAssignedBusyAgent`), cancelled
  through `CancelAssigned`, and the agent is marked `Available`. This is the same pattern as `ReleaseDelivery` and
  `FailDelivery`: a **domain service** coordinates two aggregates whose rules depend on each other.

### Application (`Talabat.Application`)

- **`Fulfillment/CancelOrder/CancelFulfillmentCommand.cs`**, **`CancelledFulfillment.cs`**: the input and output
  records of the use case.
- **`Fulfillment/CancelOrder/CancelFulfillmentHandler.cs`**: the **use case**. It loads, calls the domain, and owns the
  transaction boundary. Domain failures become `UseCaseResult` failures; only a successful run saves.
- **`Ordering/Status/CustomerOrderStatusMapper.cs`**: `(Cancelled, null or Cancelled delivery)` → `Cancelled`.
- **`DeliveryAgents/GetDeliveryHistory/GetDeliveryHistoryHandler.cs`** and **`DeliveryHistoryDto.cs`**: the history now
  carries `ReasonCode`. The handler loads the fulfillments of the cancelled deliveries in **one batched query**
  (`GetByOrderIdsAsync`, no N+1) and only takes the code from fulfillments that are themselves `Cancelled`.
- **`DependencyInjection.cs`**: registers `CancelFulfillmentHandler`.

### API

- **Admin `Controllers/OrdersController.cs`** + **`Contracts/Orders/CancelOrderRequest.cs`**, **`CancelOrderResponse.cs`**:
  the `cancel` action, documented with every status it can return so the OpenAPI document is accurate.
- **Delivery `Contracts/Deliveries/DeliveryHistoryResponse.cs`** and **`Controllers/DeliveriesController.cs`**: the
  history response gains a nullable `reasonCode`.
- **`openapi/admin-api.json`**, **`openapi/delivery-api.json`**: regenerated contracts (own commits).

### Tests

- **Domain `OrderFulfillmentTests`**: test 7 as a 15-row theory over (actor, state), plus reason-list, required-code,
  ownership and after-hand-over tests.
- **Application `DeliveryAssignmentDomainServiceTests`**: `CancelDelivery` with and without an agent, after pickup, and
  with the wrong or missing agent.
- **Application `CancelFulfillmentHandlerTests`**: tests 22, 23, 24 plus pending delivery, before acceptance, ownership,
  invalid reasons and not found. Each failure case asserts `SaveChangesCount == 0`.
- **Application `CustomerOrderStatusMapperTests`**: the `(Cancelled, Cancelled)` row of test 25.
- **Application `GetDeliveryHistoryHandlerTests`**: reason code only when the order itself was cancelled.
- **Infrastructure `CancelFulfillmentPersistenceTests`**: the three rows commit together on real SQL Server.
- **Admin API `OrderCancellationTests`**: test 34 (cancel): authorization, success, 409 after hand-over, 400, 404.
- **Delivery API `CancelledUnderAgentTests`**: Q20 end to end for the agent.

---

## 4. Tricky concepts and decisions

- **Why `CancelAssigned` is `internal`.** If the delivery could be cancelled publicly while an agent holds it, a caller
  could forget to free the agent and leave them `Busy` forever. Forcing the path through the domain service makes the
  "delivery cancelled ⇒ agent freed" pair impossible to split.
- **Why the agent stays on the cancelled delivery.** Release (T4) clears the agent because the delivery goes back to the
  queue for someone else. Cancellation ends it, so keeping `AssignedAgentId` is what puts it into that agent's history.
- **Validate everything before saving.** The handler mutates fulfillment, delivery and agent in memory first; any
  exception returns before `SaveChangesAsync`, so nothing partial reaches the database. The transaction then protects
  against database-level failures between the three updates.
- **Error mapping.** `OrderNoLongerCancellable` and `InvalidOrderFulfillmentStatusTransition` → 409; reason-code errors →
  400; restaurant mismatch → 403; missing order → 404. All via the shared `DomainExceptionMapper`, nothing custom.
- **Terminal-state 409 after cancellation.** We reuse `DeliveryTerminalStateException` instead of inventing a
  "cancelled" error: the agent's app already handles that code.
- **Reason code on history comes from the fulfillment.** The delivery has no reason code of its own; the cancellation
  belongs to the order. Copying it onto `Delivery` would duplicate state that could drift. The review caught that the
  first version copied the code from *any* fulfillment status; now only `Cancelled` fulfillments contribute.
- **Busy agent required.** `CancelDelivery` refuses if the assigned agent is not `Busy`. In real flows a claim always
  makes the agent Busy; a mismatch means corrupt data, and failing loudly is safer than silently "fixing" it.
- **Trade-offs not taken.** A reason value object (code + note) would remove the repeated parameter pair; it would
  touch T5 code too, so it is left for a refactor. The restaurant cancel endpoint waits for the Owner API.

---

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(domain) … (red)` | The matrix, reason lists and agent-freeing delivery cancel do not exist yet |
| `feat(domain) … (green)` | Domain methods and domain service make them pass (one red expectation corrected to the existing terminal-state exception) |
| `test(fulfillment) … use case (red)` | Tests 22–24 and the mapper row fail: no handler |
| `feat(fulfillment) … use case (green)` | `CancelFulfillmentHandler` + mapper change (red assertion aligned with T5's error-code constant) |
| `test(fulfillment) … on SQL Server` | Guard test: the existing schema already stores everything atomically |
| `test(api) … (red)` / `feat(api) … (green)` | Admin endpoint and history `reasonCode` over HTTP |
| `chore(openapi)` ×2 | Admin and Delivery contracts regenerated |
| `test(delivery)` / `fix(delivery)` | Review fix: reason code only for cancelled orders; explicit Admin actor |

---

## 6. Self-check questions

1. Why can a restaurant not cancel an order in `AwaitingRestaurant`, and what does it do instead?
2. Why does `Delivery.Cancel` still refuse when an agent is assigned, and which path cancels such a delivery?
3. What would go wrong if the handler saved the fulfillment, then the delivery, in two separate `SaveChangesAsync`
   calls without a transaction?
4. Why is `AssignedAgentId` cleared on release but kept on cancellation?
5. Where does the agent's history `reasonCode` come from, and why is it not stored on the delivery?
