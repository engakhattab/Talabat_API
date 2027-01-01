# Delivery Business Rules

These rules define the Delivery Extension for MVP v2. They extend the original MVP v1 without changing the ownership boundaries of Catalog, Basket, Customer, or Ordering.

## Delivery Creation

### BR-DEL-001 - Delivery is created when the restaurant accepts the order

Given an order's fulfillment is `AwaitingRestaurant`,  
When the restaurant (or an Admin on its behalf) accepts it,  
Then a delivery task in `PendingAssignment` is created for that order, with the pickup snapshot taken from the
restaurant at acceptance time and the delivery address copied from the order.

Checkout creates no delivery, so delivery agents only ever see accepted orders and a restaurant can never reject an
order an agent already holds. Tests: `Accept_creates_pending_delivery_with_pickup_snapshot_in_one_transaction`.

**Revised 2026-12-02** (design D3, ADR-0002): this rule previously read "Delivery is created after successful
checkout".

### BR-DEL-002 - Delivery starts pending assignment

Given a delivery is created,  
When its initial state is established,  
Then its status should be `PendingAssignment`.

## Assignment

### BR-DEL-003 - Only available agents can be assigned

Given a delivery agent is `Offline`, `Busy`, or `Suspended`,  
When assignment is attempted,  
Then the system rejects the assignment.

### BR-DEL-004 - Agent can have only one active delivery

Given an agent already has an active delivery,  
When another delivery is assigned,  
Then the system rejects the assignment.

### BR-DEL-005 - Delivery can only be assigned once

Given a delivery is already assigned,  
When assignment is attempted again,  
Then the system rejects it.

## Delivery Lifecycle

### BR-DEL-006 - Delivery cannot be picked up before assignment

Given delivery is not assigned,  
When pickup is attempted,  
Then the system rejects the action.

### BR-DEL-007 - Agent must arrive at restaurant before pickup

Given delivery is `Assigned`,  
When pickup is attempted before `ArrivedAtRestaurant`,  
Then the system rejects it.

### BR-DEL-008 - Delivery cannot be delivered before pickup and out-for-delivery

Given delivery is not `OutForDelivery`,  
When its agent attempts delivered,  
Then the system rejects it.

An Admin who marks it delivered for the agent may do so from `PickedUp` too (BR-DEL-023).

**Revised 2027-01-01** (spec 014, P8-T5b): the rule used to hold for everyone.

### BR-DEL-009 - Terminal delivery cannot be changed

Given delivery is `Delivered`, `Cancelled`, or `Failed`,  
When a lifecycle update is attempted,  
Then the system rejects it.

The steps after pickup (out for delivery, delivered, failed) are refused with `409 DeliveryTerminalStateException`, for
its agent and for an Admin, also when the agent is free again or carries another order by then. So is releasing it, if it
had an agent. A Resolution (BR-DEL-024) changes no status, so it is not such an update. Tests:
`Acting_on_a_delivery_that_is_over_says_it_is_over`, `EndedForAgentTests`, `EndDeliveryForAgentTests`,
`A_deleted_agents_delivery_that_is_over_is_refused_as_over`.

### BR-DEL-010 - Agent becomes busy after assignment

Given an available agent is assigned to a delivery,  
When assignment succeeds,  
Then agent status becomes `Busy`.

### BR-DEL-011 - Agent becomes available after delivery completion

Given a delivery is delivered,  
When completion succeeds for the assigned agent,  
Then agent status becomes `Available`.

## References And Snapshots

### BR-DEL-012 - Delivery stores delivery address snapshot

Given delivery is created,  
When its initial state is established,  
Then it stores the delivery address snapshot copied from the order.

### BR-DEL-013 - Delivery references related concepts by IDs

Given delivery belongs to an order,  
When the delivery is created or assigned,  
Then it stores `OrderId`, `CustomerId`, `RestaurantId`, and an optional `AssignedAgentId`.

Delivery does not contain navigation object references to Order, Customer, Restaurant, or DeliveryAgent in the Domain model.

## Agent Location

### BR-DEL-014 - Agent current location is optional

Given an agent is created,  
Then current location may be null.

Given an agent location is updated,  
When latitude or longitude is outside its valid range,  
Then the system rejects the location.

Valid latitude is between -90 and 90. Valid longitude is between -180 and 180.

### BR-DEL-015 - Assigned agent is released after terminal cancellation or failure

Given an assigned delivery is cancelled or failed,
When the terminal transition succeeds through delivery coordination,
Then the assigned Busy agent becomes `Available`.

Since Phase 2 a delivery is cancelled only by a restaurant or Admin cancelling the order (BR-FUL-006); a delivery
agent never cancels, they release (BR-DEL-017) or, after pickup, fail (BR-DEL-018).

### BR-DEL-016 - Acceptance and its delivery are persisted atomically

Given the restaurant accepts an order,
When the fulfillment moves to `Accepted`,
Then the new delivery task is persisted in the same database transaction.
If the delivery cannot be created, the acceptance fails, nothing is committed, and the order stays
`AwaitingRestaurant` so the acceptance can be retried.

Implementation: `AcceptOrderHandler` (Application) saves the fulfillment transition and the new
`Delivery` inside `IUnitOfWork.ExecuteInTransactionAsync`. Neither `Order` nor `OrderFulfillment`
creates or mutates a `Delivery`; the orchestration lives in the Application use case. Tests:
`Accept_creates_pending_delivery_with_pickup_snapshot_in_one_transaction` and the SQL Server test
`Failed_accept_rolls_back_fulfillment_and_delivery`.

**Revised 2026-12-02** (design D3, ADR-0002): from 2026-10-13 until Phase 2 this rule read "An order
and its delivery are persisted atomically" and applied to checkout. Checkout now saves the order,
its fulfillment and the cart transition atomically instead (BR-FUL-001).

**Earlier history**: until 2026-10-13 this rule read "Delivery creation failure does not invalidate a
committed order": the order was committed first, `CheckoutController` created the delivery
best-effort in a second transaction, and failures were only logged, with reconciliation deferred.
That reconciliation was never built, so a failed delivery creation left an order that would never
be dispatched (project audit, defect D1). Committing both together removes the failure mode
instead of mitigating it. A transactional outbox (`OrderPlaced` event) remains the target design
once cross-context domain events are introduced.

## Order Lifecycle (Phase 2)

These rules come from the accepted order-lifecycle design (`specs/011-order-lifecycle/design.md`, D4–D8). The
restaurant side is in `docs/fulfillment/fulfillment-business-rules.md`.

### BR-DEL-017 - A delivery agent releases a delivery instead of cancelling it

Given a delivery is `Assigned` or `ArrivedAtRestaurant`,
When the assigned agent releases it (`POST /api/agent/deliveries/{deliveryId}/release`),
Then the same delivery row returns to `PendingAssignment` with its assignment cleared, the agent becomes `Available`,
and the order's fulfillment is untouched, so another agent can claim it.

An Admin can release on behalf of an unresponsive agent (`POST /api/orders/{orderId}/release-agent`) with the same
effect. Release after pickup is refused, and another agent's delivery is not found. The former agent cancel endpoint
no longer exists. Every release is kept in the Record, with who did it. Tests:
`Release_from_assigned_or_arrived_returns_to_pending_and_clears_assignment`, `Release_after_pickup_throws`,
`Release_returns_agent_to_available`, `Admin_release_returns_agent_to_available`,
`AgentB_Release_OnAgentADelivery_Returns404`, `Agent_release_returns_order_to_queue_and_second_agent_completes_it`.

### BR-DEL-018 - A delivery fails only after pickup

Given a delivery is `PickedUp` or `OutForDelivery`,
When the assigned agent, or an Admin on their behalf (BR-DEL-023), fails it with a delivery-failure reason code
(BR-FUL-009),
Then it becomes `Failed`, the agent becomes `Available`, the fulfillment stays `HandedOver`, and the customer sees
`DeliveryFailed` with the reason code.

Before pickup, failing is refused (`409`); the delivery is released instead (BR-DEL-017). Another agent can't fail it:
for them it is not found. An Admin then records how the failure was settled (BR-DEL-024). Tests:
`Fail_before_pickup_throws`, `Fail_after_pickup_records_reason_code`, `AgentB_Fail_OnAgentADelivery_Returns404`,
`EndDeliveryForAgentTests`.

**Revised 2027-01-01** (spec 014 "Acting for others", P8-T5b): until then only the assigned agent could fail a delivery,
so an agent whose phone died after pickup stayed `Busy` for ever.

### BR-DEL-019 - Pickup requires the food to be ready

Given an agent is at the restaurant (`ArrivedAtRestaurant`),
When pickup is attempted while the fulfillment is not `ReadyForPickup`,
Then it is refused with `409 FulfillmentNotReady`.

A delivery is claimable as soon as it exists, and arriving is allowed in any fulfillment state from `Accepted`, so the
agent can travel while the kitchen cooks. A successful pickup also hands the order over (BR-FUL-005). Tests:
`Pickup_before_ready_returns_FulfillmentNotReady`,
`Customer_order_accepted_prepared_picked_up_and_delivered_is_visible_to_customer_at_every_step`.

### BR-DEL-020 - Agents see the kitchen state of their deliveries

Given a delivery is pending or is the agent's active delivery,
When the agent lists pending deliveries or reads the active one,
Then the response carries `fulfillmentStatus`, so the agent knows whether the food is ready before trying to pick it
up. A pending delivery shows `Accepted`, `Preparing` or `ReadyForPickup`; the active delivery shows the same before
pickup and `HandedOver` after it.

Test: `Pending_and_active_deliveries_include_fulfillment_status`.

## Admin operations (Phase 8)

These rules come from the accepted Admin operations design (`specs/014-admin-operations/design.md`, "Acting for others").

### BR-DEL-021 - An Admin sends an agent to a delivery

Given a delivery is `PendingAssignment`,
When an Admin sends an agent (`POST /api/orders/{orderId}/send-agent` with `agentId`),
Then the agent isn't asked: the delivery is `Assigned` to them and they become `Busy`, as after a claim. They can still
release it (BR-DEL-017).

Only a **Free** agent can be sent: `Available`, and last seen at most 15 minutes ago in the present availability period.

| The chosen agent | Answer |
|---|---|
| is `Offline`, `Busy` or `Suspended` | `409 AgentNotAvailableException`, as for a claim (BR-DEL-003) |
| is `Available`, but was last seen more than 15 minutes ago, or not at all since they became `Available` | `409 AgentNotSeenRecently` |

A delivery that is over (delivered, failed or cancelled) is refused first, with `409 DeliveryTerminalStateException`,
whatever the state of the agents.

An agent whom an Admin has just freed is therefore not Free until their app asks something again: an Admin's action is
not the agent being seen. `GET /api/agents?free=true` lists the Free agents, the most recently seen first. It is a
picture of one moment, so the send checks again.

Tests: `DeliverySendAgentTests`, `SendAgentTests`, `AgentListTests`, `SentAgentTests`.

### BR-DEL-022 - An Admin replaces an agent in one step

Given an agent holds a delivery and has not picked it up,
When an Admin sends another agent and names the holder (`releaseAgentId`),
Then the holder is released and the other agent is assigned in one transaction. If the other agent can't take it, the
holder keeps the delivery. If either agent or the delivery changed in the meantime, the answer is
`409 ConcurrencyConflict` and nothing of the replacement happens.

- **The holder must be named.** If somebody holds the delivery and the request names nobody, or somebody else, it is
  refused with `409 DeliveryAlreadyAssignedException`. An Admin never removes an agent they did not know about.
- If the named holder has already given the delivery back, there is nobody to release and the other agent is sent.
- After pickup it is refused (`409`), like a release.
- The Record gets two entries by the Admin: `DeliveryReleased` about the holder, then `AgentSent` about the other agent.
  A plain send leaves only `AgentSent`. Both name the order, so the Admin is Handling it if it is still a Stuck Order.

Tests: `SendAgentTests`, `SendAgentRaceTests`, `RecordAtomicityTests`.

### BR-DEL-023 - An Admin ends a delivery for an agent who can't

Given a delivery is `PickedUp` or `OutForDelivery`,
When an Admin marks it failed (`POST /api/orders/{orderId}/fail-delivery` with `reasonCode` and `note`) or delivered
(`POST /api/orders/{orderId}/deliver` with `note`),
Then it becomes `Failed` or `Delivered`, its agent becomes `Available`, and the customer sees the new status.

| Request | Answer |
|---|---|
| has no note, for any order | `400 NoteRequired` |
| fails the delivery with a code that isn't a delivery failure's (BR-FUL-009) | `400 ReasonCodeNotAllowedException` |
| comes before pickup | `409 InvalidDeliveryStatusTransitionException`; release instead (BR-DEL-017) |
| comes before anyone has claimed the delivery | `409 DeliveryNotAssignedException` |
| is about a delivery that is over | `409 DeliveryTerminalStateException` |
| loses a race with the agent's own step | `409 ConcurrencyConflict` |

- `deliver` works from `PickedUp`, because an agent whose phone died may never have reported setting out.
  `outForDeliveryAt` then stays empty: no time is made up.
- The agent is `Available` but not Free (BR-DEL-021) until their app asks something again.
- The Record gets `DeliveryFailed` or `OrderDelivered` by the Admin, with the note. An agent's own failure or completion
  has no entry, as before.

Tests: `DeliveryDeliverForAgentTests`, `EndDeliveryForAgentTests`, `EndDeliveryRaceTests`, `EndedForAgentTests`,
`RecordAtomicityTests`.

### BR-DEL-024 - One Resolution settles a failed delivery

Given a delivery is `Failed` and has no Resolution,
When an Admin records one (`POST /api/orders/{orderId}/resolution` with `outcome` and an optional `note`),
Then the order is no longer a Stuck Order, and the delivery stays `Failed`.

- The outcome is `CustomerReordered`, `CustomerNoLongerWantsIt`, `CustomerNotReached` or `Other`. Only `Other` needs a
  note (`400 NoteRequired`).
- A delivery that didn't fail is refused with `409 DeliveryNotFailed`.
- It is never changed: a second one is refused with `409 DeliveryAlreadyResolved`. Of two at once, one is kept and the
  other gets `409 ConcurrencyConflict`.
- The order's details show the outcome, the note and the time. The Record says who recorded it
  (`ResolutionRecorded`, with the note). Customers and agents see nothing of it.
- The database stores a whole Resolution of a failed delivery or none (`CK_Deliveries_Resolution`).

Tests: `DeliveryResolutionTests`, `ResolutionTests`, `EndDeliveryRaceTests`, `RecordAtomicityTests`,
`A_delivery_has_a_whole_resolution_of_a_failure_or_none`.
