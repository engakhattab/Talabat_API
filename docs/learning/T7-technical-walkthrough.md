# T7 technical walkthrough: delivery failure only after pickup

Ticket: Phase 2 · T7 (GitHub issue 16). Design: `specs/011-order-lifecycle/design.md` D8, D9 and D13, §4 tests 14, 25
(part) and 33 (part), and the §4.1 retirements. Branch: `feat/t7-fail-after-pickup` into
`feature/phase-2-order-lifecycle`.

## 1. Domain and business intent

### The story

A **Delivery Agent** has picked up the food and is on the way, but the drop-off cannot happen: the customer does not
answer, the address is wrong, or the customer refuses the order. The agent reports a **delivery failure**. Before T7
the agent could "fail" a delivery in any active state, even while the restaurant still had the food, and had to type a
free-text reason that customers never saw in a structured way.

T7 makes two changes:

1. **When**: a delivery can fail **only after pickup** (`PickedUp` or `OutForDelivery`). Before pickup the food is
   still at the restaurant, so walking away is a **Release** (T4), which puts the delivery back in the queue for
   another agent. Failing before pickup now returns `409`.
2. **Why**: a failure records a **Reason Code** from the delivery-failure list (`CustomerUnreachable`, `WrongAddress`,
   `CustomerRefused`, `Other`) plus an optional note. The note is required for `Other` and is at most 500 characters.

After a failure the agent is `Available` again. The **Order Fulfillment** stays `HandedOver` because the restaurant
did its part. The customer sees the **Customer Order Status** `DeliveryFailed` with the reason code. Resolving the
failure (refund or re-delivery) is Admin work in Milestone M4.

### Ubiquitous language used

- **Delivery Agent**, **Delivery** (the agent-side lifecycle), **Order Fulfillment** (the restaurant-side lifecycle).
- **Hand-over**: pickup moves the fulfillment to `HandedOver`, so the food is now with the agent.
- **Release**: the before-pickup way out (D6).
- **Reason Code** and note (D13). **Customer Order Status** (D9).

### Business rules fulfilled

| Rule | Where it is enforced |
|---|---|
| D8 / BR-DEL-018: fail only after pickup | `Delivery.FailAssigned` status guard |
| D8: the agent becomes Available | `DeliveryAssignmentDomainService.FailDelivery` |
| D13: a reason code is required and must belong to the delivery-failure list; `Other` needs a note; note ≤ 500 | `FulfillmentReasons.Validate` with the new `DeliveryFail` list |
| D9: `HandedOver` + `Failed` → `DeliveryFailed`, with the reason code | `CustomerOrderStatusMapper` |
| §4.1 retirements | `FailDeliveryHandlerTests`, `DeliveryAssignmentDomainServiceTests` (see section 3) |

`BR-DEL-018` is recorded in `docs/delivery/delivery-business-rules.md` by T9, which owns the business-rule docs.

## 2. Layer-by-layer flow

### Write side: an agent reports a failure (Delivery API)

```text
POST /api/agent/deliveries/{id}/fail  { "reasonCode": "CustomerUnreachable", "note": "No answer" }
  DeliveriesController.FailDelivery          agent id from the token (ICurrentUser), never from the body
    FailDeliveryHandler.Handle(FailDeliveryCommand)
      IDeliveryRepository.GetByIdForAgentAsync   not this agent's delivery → 404 (no information leak)
      IUserRepository.GetByIdAsync
      DeliveryAssignmentDomainService.FailDelivery(delivery, agent, code, note, now)
        EnsureAssignedBusyAgent                  agent must be the assignee and Busy
        Delivery.FailAssigned(agentId, code, note, now)
          status must be PickedUp / OutForDelivery   else InvalidDeliveryStatusTransitionException → 409
          code required                              else ReasonCodeRequiredException → 400
          FulfillmentReasons.Validate(DeliveryFail)  wrong list → 400, Other without note → 400
          Status = Failed, FailureReasonCode, FailureReason (note), FailedAt
        agent.MarkAvailable()
      IUnitOfWork.SaveChangesAsync               delivery and agent in one SaveChanges
  200 { "id": … }
```

Only two aggregates change (the delivery and the agent), and both are saved by one `SaveChangesAsync`, so no
explicit transaction is needed. The fulfillment is not touched: it was already `HandedOver` at pickup.

### Read side

`GetOrderDetails` and the order list call `CustomerOrderStatusMapper.Map(fulfillment, delivery)`. The new arm
`(HandedOver, { Status: Failed })` returns `DeliveryFailed`, `deliveryAgentAssigned: true`, and
`ReasonCode = delivery.FailureReasonCode`. The note stays private.

## 3. File-by-file breakdown

### Domain (`Talabat.Domain`)

- **`Aggregates/RestaurantOperations/FulfillmentReasonCode.cs`**: adds `CustomerUnreachable = 14`, `WrongAddress = 15`
  and `CustomerRefused = 16`. Customers see one `reasonCode` field whether the order was rejected, cancelled or
  failed, so one enum keeps the contract to one vocabulary. The values are appended, so existing numbers stored in the
  database keep their meaning.
- **`Aggregates/RestaurantOperations/FulfillmentReasons.cs`**: adds the `DeliveryFail` list. The existing `Validate`
  method already implements every D13 note rule, so the delivery reuses it instead of duplicating them.
- **`Aggregates/DeliveryManagement/Delivery.cs`**:
  - adds the `FailureReasonCode` property; `FailureReason` now holds the agent's note.
  - `FailAssigned(agentId, reasonCode, note, time)` gains the pickup guard and the reason validation. It is the
    aggregate's own invariant (which states it can fail from), so it lives in the aggregate.
  - removes the public `Fail(string, time)` for unassigned deliveries. An unassigned delivery is always before pickup,
    so under BR-DEL-018 that method could never succeed, and nothing called it.
- **`DomainServices/DeliveryManagement/DeliveryAssignmentDomainService.cs`**: `FailDelivery` passes the code and the
  note through. It stays the place that coordinates the two aggregates (delivery fails, agent becomes Available).
  `FailAssigned` is `internal` so no caller can fail a delivery without freeing the agent.

### Application (`Talabat.Application`)

- **`DeliveryAgents/ProgressFail/FailDeliveryCommand.cs`**: `Reason` becomes `ReasonCode` + `Note`.
- **`DeliveryAgents/ProgressFail/FailDeliveryHandler.cs`**: forwards them. Domain exceptions already flow through
  `DomainExceptionMapper`, so the new 409 and 400 cases need no new mapping.
- **`Ordering/Status/CustomerOrderStatusMapper.cs`**: adds the `DeliveryFailed` arm. The mapper stays the only place
  that combines the two lifecycles (D9); before T7, `HandedOver` + `Failed` threw "broken invariant".

### Infrastructure (`Talabat.Infrastructure`)

- **`Persistence/Configurations/DeliveryConfiguration.cs`**: maps `FailureReasonCode` as a nullable `int`, and adds
  `CK_Deliveries_FailureReasonCode` so the database also refuses codes outside the delivery-failure list
  (13, 14, 15, 16).
- **`Migrations/20261202174903_AddDeliveryFailureReasonCode`** (+ Designer, snapshot): adds the column and the check
  constraint. `Down` removes both.

### API (`Talabat.Delivery.API`)

- **`Controllers/DeliveriesController.cs`**: `FailDeliveryBody` becomes `{ reasonCode, note }`.
- **`openapi/delivery-api.json`**, **`Talabat.API/openapi/customer-api.json`**, **`Talabat.Admin.API/openapi/admin-api.json`**:
  regenerated. The fail body changed, and every document that uses `FulfillmentReasonCode` gains the three values.

### Tests

- **`Talabat.Domain.Tests/DeliveryManagement/DeliveryFailTests.cs`** (new, design test 14):
  `Fail_before_pickup_throws`, `Fail_after_pickup_records_reason_code`, plus the D13 edges (no code, a code from
  another action, `Other` without a note, no note).
- **`Talabat.Application.Tests/Domain/DeliveryAgents/FailDeliveryHandlerTests.cs`**: §4.1 replaces
  `Handle_FailDelivery_FromAssigned_ShouldSucceed` with `Handle_FailDelivery_AfterPickup_ShouldSucceed` and
  `Handle_FailDelivery_BeforePickup_ShouldReturnConflict`. The reason test now stores a code and a note.
- **`Talabat.Application.Tests/DeliveryDomain/DeliveryAssignmentDomainServiceTests.cs`**:
  `FailDelivery_Fails_AgentAvailable` is re-based (§4.1). It already started after pickup; it now passes a code too.
- **`Talabat.Application.Tests/Ordering/Status/CustomerOrderStatusMapperTests.cs`**: the `HandedOver` + `Failed`
  case, and `Delivery_failed_carries_the_failure_reason_code`.
- **`Talabat.Delivery.API.Tests/FailEndpointTests.cs`** (new, test 33 part): over HTTP and SQL Server, fail before
  pickup is 409 with `errorCode` `InvalidDeliveryStatusTransitionException`, a wrong-list code is 400, and a valid
  failure is 200. The agent is then `Available` and the code and note round-trip through the database.
- **`DeliveriesAuthorizationTests.cs`**, **`DeliveryOwnershipTests.cs`**: their fail requests send the new body shape.
  Their assertions (401, 404) are unchanged.

## 4. Tricky concepts and decisions

- **Release vs fail.** The dividing line is who has the food. Before pickup it is at the restaurant, so the delivery
  can go back to the queue (Release). After pickup it cannot be re-dispatched automatically, so the outcome is a
  terminal `Failed` for Admin to resolve. The guard is a status check inside the aggregate, so no API can skip it.
- **Order of checks.** `FailAssigned` checks the state before the reason code. A fail before pickup is therefore 409
  even with a bad code: the action is impossible, so the details do not matter yet.
- **One enum vs a new `DeliveryFailureReasonCode`.** A separate enum would be more precise in the domain, but the
  customer contract has a single `reasonCode`. Two enums would force a union type into it. The per-action lists keep
  codes from leaking between actions, and the database check constraint backs that up for deliveries.
- **Why the API test claims through the API.** The shared fixture assigns its delivery directly in the database, so
  that agent is never `Busy`, and `EnsureAssignedBusyAgent` correctly answered `AgentNotAvailable`. The test instead
  has agent B go online and claim the pending delivery, as in production. The wrong-code 400 sits in the same flow so
  the test does not depend on xUnit's test order within the shared fixture.
- **Status-code mapping.** Wrong state → `InvalidDeliveryStatusTransitionException` → Conflict (409). Reason-code
  problems → Validation (400). Both mappings already existed in `DomainExceptionMapper`.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(delivery): … (red)` | Design tests 14, 25 (part) and 33 (part) written first. The §4.1 retirements and their replacements are in the same commit (BR-DEL-018). The commit does not compile until the new API exists. |
| `feat(delivery): … (green)` | Domain guard and reason codes, handler, mapper, endpoint, EF mapping and migration. Also corrects the API test's arrangement (see section 4). |
| `chore(openapi): …` | All three contracts regenerated, separate from the feature code. |
| `docs(learning): T7 technical walkthrough` | This document. |
| `style(delivery): …` | Code-review nit: `using` order in `DeliveriesController`. |
| `test(persistence): …` | Design test 29 asserted `AddOrderFulfillment` was the *last* migration. T7's new migration broke that position check although the rule still held, so the test now checks the migration is applied (and that T7's is too). Every other assertion stays. |

## 6. Self-check questions

1. Why is "fail before pickup" a 409 and not a 400, and what should the agent do instead?
2. Which aggregate owns the "only after pickup" rule, and why is `FailAssigned` `internal`?
3. After a failure, what are the Order Fulfillment status, the Delivery status, the agent status and the Customer
   Order Status? Which one is stored, and which one is derived?
4. Why do the Admin and Customer contracts change even though only the Delivery endpoint changed?
5. What stops a `KitchenIssue` code from being stored on a failed delivery, in the domain and in the database?
