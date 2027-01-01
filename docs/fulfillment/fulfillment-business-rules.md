# Order Fulfillment Business Rules

These rules define the restaurant's handling of an order: the `OrderFulfillment` aggregate in the Restaurant
Operations context (ADR-0001). They implement the accepted order-lifecycle design
(`specs/011-order-lifecycle/design.md`, decisions D2, D3, D5, D7, D9, D10, D13). Delivery-side rules live in
`docs/delivery/delivery-business-rules.md`; vocabulary is in `CONTEXT.md`.

```text
AwaitingRestaurant ──Accept──► Accepted ──StartPreparing──► Preparing ──MarkReady──► ReadyForPickup ──HandOver──► HandedOver
        │                         │                             │                       │
        ├──Reject──► Rejected     └──────────── Cancel (Restaurant | Admin) ────────────┴──► Cancelled
        └──Cancel (Customer | Admin | System)──► Cancelled
```

Until the Restaurant Owner app exists (Milestone M3), an Admin performs the restaurant's steps on its behalf through
the Admin API (`POST /api/orders/{orderId}/accept`, `reject`, `start-preparing`, `mark-ready`, `cancel`). Every step
is guarded by the order's `RestaurantId`; a mismatch is refused.

## Placement and Decision

### BR-FUL-001 - A fulfillment is created at checkout, awaiting the restaurant

Given checkout succeeds,
When the order is persisted,
Then exactly one `OrderFulfillment` in `AwaitingRestaurant` is persisted for it in the same transaction, and no
delivery exists yet. The customer sees `Placed`.

Implementation: `CheckoutHandler` inside `IUnitOfWork.ExecuteInTransactionAsync` (unique `OrderId` index). Tests:
`Checkout_creates_order_and_fulfillment_but_no_delivery`,
`Fulfillment_round_trips_and_enforces_unique_order_and_check_constraints`.

### BR-FUL-002 - The restaurant accepts or rejects only while the order awaits it

Given a fulfillment is `AwaitingRestaurant`,
When the restaurant accepts it,
Then it becomes `Accepted` with a UTC timestamp, and the delivery is created in the same transaction (BR-DEL-001,
BR-DEL-016).

Given a fulfillment is `AwaitingRestaurant`,
When the restaurant rejects it with a reject reason code,
Then it becomes `Rejected` (terminal).

Accepting or rejecting from any other state is refused (`409`). Tests: `Accept_from_awaiting_restaurant_sets_accepted_and_timestamp`,
`Reject_only_from_awaiting_restaurant`, `Accept_twice_conflicts`, `Reject_after_accept_conflicts`.

## Kitchen Progress

### BR-FUL-003 - Preparation starts only after acceptance

Given a fulfillment is `Accepted`,
When the restaurant starts preparing,
Then it becomes `Preparing`. From any other state the request is refused.

Test: `Start_preparing_only_from_accepted`.

### BR-FUL-004 - Ready for pickup from accepted or preparing

Given a fulfillment is `Accepted` or `Preparing`,
When the restaurant marks it ready,
Then it becomes `ReadyForPickup`. `Accepted → ReadyForPickup` directly is allowed for instant items; any other
starting state is refused.

Tests: `Mark_ready_from_accepted_or_preparing`, `Mark_ready_from_other_states_throws`.

### BR-FUL-005 - Hand-over happens only through pickup

Given a fulfillment is `ReadyForPickup` and the assigned delivery agent picks the order up,
When the pickup succeeds,
Then the delivery becomes `PickedUp` and the fulfillment becomes `HandedOver` in one transaction.

No actor hands over directly, and hand-over from any other state is refused. The pickup gate on the delivery side is
BR-DEL-019. Tests: `Hand_over_only_from_ready_for_pickup`, `Pickup_when_ready_hands_over_fulfillment_atomically`.

## Cancellation and Terminal States

### BR-FUL-006 - Cancellation matrix

| Actor | Allowed while | Effect (one transaction) |
|---|---|---|
| Customer | `AwaitingRestaurant` | Fulfillment `Cancelled(Customer)`; reason optional |
| Restaurant | `Accepted`, `Preparing`, `ReadyForPickup` (before acceptance it rejects instead) | Fulfillment `Cancelled(Restaurant)`; delivery `Cancelled`; assigned agent `Available` |
| Admin | `AwaitingRestaurant` … `ReadyForPickup` | Fulfillment `Cancelled(Admin)`; delivery (if any) `Cancelled`; assigned agent `Available` |
| System (Phase 11) | `AwaitingRestaurant` after the acceptance deadline | Fulfillment `Cancelled(System, AcceptanceTimeout)` |
| Anyone | `HandedOver` | Refused, `409 OrderNoLongerCancellable`; use delivery failure (BR-DEL-018) |

An Admin acting on a restaurant's behalf is always recorded as `Admin`; the restaurant's request is expressed with
the `RestaurantRequested` reason code. Concurrent writers are settled by `RowVersion`: the loser receives
`409 ConcurrencyConflict`.

Customer route: `POST /api/me/orders/{orderId}/cancel`. Tests: `Cancel_matrix_allows_only_permitted_actor_and_state_pairs`,
`Customer_cancel_only_while_awaiting_restaurant`, `Restaurant_cancel_after_accept_cancels_delivery_and_releases_agent`,
`Admin_cancel_records_admin_actor_cancels_delivery_and_releases_agent`, `Cancel_after_handover_conflicts`.

### BR-FUL-007 - Terminal fulfillments are immutable

Given a fulfillment is `HandedOver`, `Rejected`, or `Cancelled`,
When any transition is attempted (accept, start preparing, mark ready, hand over, reject, or any cancel),
Then it is refused and the state, reason code and actor stay unchanged.

Tests: `Every_transition_from_a_terminal_state_throws` (every terminal state × every transition), guarded by
`Terminal_state_theory_covers_every_public_transition`.

### BR-FUL-008 - Acceptance deadline

Given an order is placed,
When its fulfillment is created,
Then `AcceptanceDeadline = PlacedAt + AcceptanceWindow` (configuration `OrderFulfillment:AcceptanceWindow`, default
10 minutes). Every transition records a UTC timestamp that is never earlier than the previous one.

Automatic enforcement (a System cancel with `AcceptanceTimeout`) is Phase 11; until then an Admin cancels manually.
Tests: `New_fulfillment_starts_awaiting_restaurant_with_acceptance_deadline`,
`Transition_timestamps_must_be_utc_and_monotonic`.

### BR-FUL-009 - Reason codes belong to their action

Given an order is rejected, cancelled, or its delivery failed,
When a reason code is recorded,
Then it must belong to that action's list; the optional note is at most 500 characters and is required when the code
is `Other`. Reject, restaurant cancel and Admin cancel require a code; the customer's code is optional.

| Action | Codes |
|---|---|
| Restaurant rejects | `ItemsUnavailable`, `RestaurantBusy`, `RestaurantClosing`, `Other` |
| Restaurant cancels after accepting | `ItemsUnavailable`, `KitchenIssue`, `Other` |
| Customer cancels | `ChangedMind`, `OrderedByMistake`, `Other` |
| Admin cancels | `CustomerRequested`, `RestaurantRequested`, `RestaurantUnresponsive`, `NoDeliveryAgentAvailable`, `SuspectedFraud`, `Other` |
| System cancels (Phase 11) | `AcceptanceTimeout` |
| Delivery agent, or an Admin for them, fails the delivery | `CustomerUnreachable`, `WrongAddress`, `CustomerRefused`, `Other` |

Customers see the code (and `cancelledBy`) on order details, never the note. Tests:
`Reason_code_must_belong_to_its_action`, `Other_reason_requires_note`, `Note_longer_than_500_throws`.

## Customer Order Status

The status customers see is derived, never stored: `CustomerOrderStatusMapper` is the only place that combines the two
lifecycles (design D9), whether it is asked for the status of an order (`Map`, `StatusOf`) or for every pair of stages
that has a status (`StagesOf`, which the Admin's order list filters on in SQL). Every reachable fulfillment × delivery
pair has one status; every other pair is a broken invariant and throws
(`Status_mapper_maps_every_reachable_combination`, `Status_mapper_rejects_impossible_combinations`, with `Status_mapper_tests_enumerate_every_combination` pinning the
7 × 9 grid). The whole journey is verified on SQL Server by
`Customer_order_accepted_prepared_picked_up_and_delivered_is_visible_to_customer_at_every_step` and
`Agent_release_returns_order_to_queue_and_second_agent_completes_it`.

## Stuck Orders

A **Stuck Order** has waited too long at one step, or its delivery failed, so it needs a person (spec 014, "Stuck Orders
and Handling"). It is worked out on each read and never stored. An order has at most one problem, because each needs a
different state.

Each one has two times. `waitingSince` is when the step it is waiting at started, for the minutes a screen shows.
`problemBeganAt` is the moment it became stuck.

| Problem | State | `waitingSince` | `problemBeganAt` | Limit (default) | Configuration key |
|---|---|---|---|---|---|
| `KitchenNotAnswering` | Fulfillment `AwaitingRestaurant` | placed | Acceptance Deadline | none | — |
| `KitchenSlow` | Fulfillment `Accepted` or `Preparing` | Acceptance | Acceptance + limit | 30 min | `StuckOrders:KitchenSlow` |
| `NoAgent` | `ReadyForPickup`, delivery `PendingAssignment` | ready, or the last Release if later | `waitingSince` + limit | 5 min | `StuckOrders:NoAgent` |
| `AgentNotArrived` | `ReadyForPickup`, delivery `Assigned` | the claim | claim + limit, or ready if later | 15 min | `StuckOrders:AgentNotArrived` |
| `FoodNotPickedUp` | `ReadyForPickup`, delivery `ArrivedAtRestaurant` | ready or arrival, whichever is later | `waitingSince` + limit | 10 min | `StuckOrders:FoodNotPickedUp` |
| `DropOffLate` | delivery `PickedUp` or `OutForDelivery` | pickup | pickup + limit | 45 min | `StuckOrders:DropOffLate` |
| `DeliveryFailed` | delivery `Failed`, with no Resolution (BR-DEL-024) | the failure | the failure | none | — |

- An order is stuck from `problemBeganAt`, that moment included. `GET /api/orders/stuck` is ordered by it, oldest first,
  and then by order id. `GET /api/orders` stays newest placed first, also with the `stuck` filter.
- The last Release comes from the Record, because a Release clears the claim on the delivery.
- Every limit must be greater than zero, or the host does not start.
- `StuckOrderDomainService` (Domain) is the only place that decides. `GET /api/orders/stuck` and the `stuck` filter of
  `GET /api/orders` both ask it. `AdminOrderQueries` first leaves out the orders whose status can't be stuck and the
  failures that have a Resolution, so a problem in a new status needs that list changed too. Tests:
  `StuckOrderDomainServiceTests`, `StuckOrderLimitsTests`, `StuckOrderListTests`, `StuckOrderReleaseTests`,
  `ResolutionTests`.

## Handling

**Handling** is the visible sign that one Admin is looking after a Stuck Order, so two people don't call the same kitchen
(spec 014, "Stuck Orders and Handling"). It is a sign, not a lock: any Admin may still act on the order.

- **Who:** the Admin who last did something to the order while it was stuck. Taking it
  (`POST /api/orders/{id}/handling`) counts, and so does every other Admin action on it.
  An action that itself makes the order stuck doesn't count: the food is marked ready, and the agent should have been
  there by then; or a drop-off that wasn't late yet is marked failed.
- **Until:** the order is no longer stuck, or 15 minutes have passed since that Admin's last step. Exactly 15 minutes
  after it, the name is gone.
- **Taking someone else's order** is refused with `409 OrderAlreadyHandled` and their name. To take over, the request
  names that Admin (`takeOverFromId`). If somebody else has it by then, it is refused with the new name.
- An order that isn't stuck can't be taken: `409 OrderNotStuck`.
- Takes of one order wait for each other, so two Admins who press together can't both get it. Other actions wait for
  nothing: if a take and another Admin's action happen at the same moment, the later step has the name.
- **A name doesn't come back.** It counts only if the step was made since the order last became stuck. When one problem
  turns into the next with no break, the name stays. That happens twice: a slow kitchen finishes and the agent, who
  claimed long ago, isn't there; a late delivery fails.
- Handling isn't stored. An Admin's last step is their newest entry about the order in the Record. So **every Admin entry
  that names an order is a step on that order**: a new Admin action that must not count needs its own decision here.
- `StuckOrder` (Domain) holds the rule. Tests: `StuckOrderDomainServiceTests`, `HandlingTests`, `HandlingRaceTests`.
