# P6b-B2: order total, dish count and first name for agents; ready food first

Issue: [#93](https://github.com/engakhattab/Talabat_API/issues/93) (parent: talabat-frontend
[#65](https://github.com/engakhattab/talabat-frontend/issues/65)).
Spec: talabat-frontend `specs/008-otlob-first-version/design.md`: decision **D20**, the table "What the backend adds",
and test catalogue entries **9 to 11**.
Read [`P6-T4`](P6-T4-technical-walkthrough.md) first if you have not: it introduced the "first name only" rule this
ticket reuses.

## 1. Domain and business intent

A **Delivery Agent** chooses work from the **Queue** (the deliveries still `PendingAssignment`) and then **Claims** one.
Before this ticket the queue told them the restaurant, its street and the *Order Fulfillment* status, but not two things
they need to decide:

- **How much cash to collect.** Payment is cash on delivery, so the agent must know the amount before they take the
  order and again at the door.
- **How big the order is.** One sandwich fits in a pocket; six plates need the box on the scooter.

And the order of the queue was wrong for the food: oldest first, even when a newer order was already
`ReadyForPickup` and getting cold on the counter.

What the ticket adds, all additive and with no migration (everything was already stored):

| Response | New member | Meaning |
|---|---|---|
| Queue entry (`PendingDeliveryResponse`) | `orderTotal` (number) | The order total, as stored at checkout. |
| Queue entry | `dishCount` (integer) | The number of dishes, counted by quantity: 2 plates + 1 sandwich = 3. |
| Active delivery (`ActiveDeliveryResponse`) | `orderTotal`, `dishCount` | The same two values. |
| Active delivery | `customerFirstName` (string) | The customer's first name, for the agent at the door. |

Rules and decisions fulfilled:

- **D20, ready food first.** The queue lists deliveries whose Order Fulfillment is `ReadyForPickup` first, then the
  rest; inside each group the oldest first.
- **Privacy (spec 008, "What the backend adds").** The queue still carries no customer name, address or phone. An agent
  sees them only after the Claim, on the active delivery. That rule already existed (Phase 2 kept the queue free of
  personal data); this ticket adds a test that pins the queue entry's exact members, so a future field cannot leak
  without someone changing that test on purpose.
- **The total is read, never recalculated.** The order's `TotalAmount` was fixed at checkout. Prices on the menu may
  change afterwards; the cash the customer owes does not.
- **First name = the full name up to its first space**, or the whole name when it is one word. That is exactly the
  rule the Restaurant Owner's reads already use (spec 013 Q20), so a person is called the same in every app. The full
  name never leaves the API. The rule lives once, on the `User` aggregate (`User.GetFirstName()`), shared with B1.

## 2. Layer-by-layer flow

```text
GET /api/agent/deliveries/pending
  DeliveriesController.GetPendingDeliveries               unchanged except the mapper
    └─ GetPendingDeliveriesHandler (Application)
         ├─ IDeliveryRepository.GetPendingAssignmentAsync     SQL: LEFT JOIN OrderFulfillments
         │                                                     ORDER BY ready ? 0 : 1, CreatedAt, Id
         ├─ IOrderFulfillmentRepository.GetByOrderIdsAsync     (as before) status per order
         ├─ IOrderRepository.GetByIdsAsync                     NEW: one read for the page's orders
         │    └─ DeliveryOrderSummary.Of(order)                Total = order.GetTotal().Amount
         │                                                     DishCount = order.CountDishes()  (Domain)
         └─ PendingDeliveryDto(…, OrderTotal, DishCount)
    └─ MapToPendingDelivery → PendingDeliveryResponse(…, orderTotal, dishCount)

GET /api/agent/deliveries/active
  DeliveriesController.GetActiveDelivery
    └─ GetActiveDeliveryHandler
         ├─ IDeliveryRepository.GetActiveByAgentIdAsync    (as before)
         ├─ IUserRepository.GetByIdReadOnlyAsync           (as before; already read for the phone)
         ├─ fulfillment lookup                              (as before)
         ├─ IOrderRepository.GetByIdAsync → DeliveryOrderSummary   NEW
         └─ ActiveDeliveryDto(…, OrderTotal, DishCount, customer.GetFirstName())   (Domain)
```

The write side is untouched. No column, index or migration changes.

## 3. File-by-file breakdown

### Domain

- **`Talabat.Domain/Aggregates/Ordering/Order.cs`**: new `CountDishes()`, the sum of every line's `Quantity`.
  *Why here:* "how many dishes does this order have" is a fact about the order's own lines, so the aggregate answers
  it. A handler that summed `Items` itself would put a small business rule ("count by quantity, not by line") outside
  the model, where the next reader would copy it differently. It is a method, not a property, so EF Core never tries
  to map it as a column.
- **`Talabat.Domain/Interfaces/IOrderRepository.cs`**: new `GetByIdsAsync(orderIds)`. *Why:* the queue shows many
  deliveries; loading their orders one by one would be N+1 queries. The same batch shape already exists on
  `IDeliveryRepository.GetByOrderIdsAsync` and `IOrderFulfillmentRepository.GetByOrderIdsAsync`.
- **`Talabat.Domain/Aggregates/Users/User.cs`**: new `GetFirstName()`, the full name up to its first space, or the
  whole name when it is one word. *Why here:* it is a business rule about a person ("others know you by your first
  name only"), and constitution principle 2 puts business rules in the Domain. B1 needs the same rule for the agent's
  name in the Customer contract, so both tickets add this method letter for letter and git merges them into one. The
  Restaurant Owner reads still repeat the rule in SQL, because they project straight from the database and never load
  a `User`; the method's comment points there.

### Application

- **`DeliveryAgents/DeliveryOrderLookup.cs`** (new): `DeliveryOrderSummary(Total, DishCount)` plus three extension
  methods: one order for the active delivery, one batch for the queue, and a dictionary lookup per delivery. A
  delivery whose order is missing throws `InvalidOperationException` naming the order. *Why:* that is corrupt data
  (a delivery is only ever created from an order), not a "404 not found" the caller can fix. It mirrors
  `DeliveryFulfillmentLookup`, which treats a missing fulfillment the same way.
- **`GetPendingDeliveries/GetPendingDeliveriesHandler.cs`** and **`PendingDeliveryDto.cs`**: the handler takes
  `IOrderRepository`, loads the summaries once, and fills `OrderTotal` and `DishCount`. The handler does **not** sort:
  the order comes from the repository, so it stays correct if the endpoint is ever paged.
- **`GetActiveDelivery/GetActiveDeliveryHandler.cs`** and **`ActiveDeliveryDto.cs`**: the handler takes
  `IOrderRepository` and adds `OrderTotal`, `DishCount` and `CustomerFirstName`. It already read the customer for the
  phone number, so the first name costs no extra query.

### Infrastructure

- **`Persistence/Repositories/DeliveryRepository.cs`**: `GetPendingAssignmentAsync` now left joins
  `OrderFulfillments` and orders by `ReadyForPickup ? 0 : 1`, then `CreatedAt`, then `Id`. *Why a left join:* with an
  inner join, a delivery that lost its fulfillment would silently vanish from the queue. With a left join it is still
  returned, and the handler's `RequiredStatusFor` reports the broken invariant loudly. *Why `Id` last:* two deliveries
  created in the same tick would otherwise come back in an unspecified order, and a stable order is what makes paging
  safe.
- **`Persistence/Repositories/OrderRepository.cs`**: `GetByIdsAsync`, no tracking, with the `_items` owned collection
  included (as `GetByIdAsync` does), filtered by `Contains`, which EF translates to `IN (…)`.

### API (`Talabat.Delivery.API`)

- **`Contracts/Deliveries/PendingDeliveryResponse.cs`** and **`ActiveDeliveryResponse.cs`**: the new members, appended
  at the end so no existing position changes.
- **`Controllers/DeliveriesController.cs`**: the two mappers pass the new values through. No route, status code or
  policy changes.
- **`openapi/delivery-api.json`**: regenerated in its own commit. The diff is 30 added lines: three properties on the
  active delivery, two on the queue entry, and their names in `required`.

### Tests

- **`tests/Talabat.Delivery.API.Tests/QueueAndActiveDeliveryOtlobTests.cs`** (new, catalogue 9 to 11). The tests go
  through HTTP into the Delivery host, which runs on a real SQL Server database (LocalDB locally, a container in CI),
  so the ordering is proven in SQL, not in a fake. The class has its own fixture, and so its own database.
  - *Test 9:* an order of 2 × 80 + 1 × 35 must show `orderTotal` 195 and `dishCount` 3, both in the queue and on the
    active delivery.
  - *Test 10:* five deliveries are arranged with explicit ages: ready ones 20 and 10 minutes old, Accepted ones 30 and
    5 minutes old, and a Preparing one 15 minutes old. The test expects ready 20, ready 10, Accepted 30, Preparing 15,
    Accepted 5. The Preparing order sits by age between the Accepted ones on purpose: "the rest" is **one** group, so
    a sort that ranked Preparing before or after Accepted fails (added after code review). The test then checks that
    the **whole** queue obeys the rule, so deliveries other tests created cannot hide a bug.
  - *Test 11:* the fixture's active delivery belongs to "Test Customer" and must say `Test`, and the body must never
    contain `Test Customer`. A one-word name ("Mona") is sent whole. The queue entry's members are compared with the
    exact expected list, and the body must not contain the customer's name, phone or drop-off street.
  - Agent B's active delivery is arranged once and shared by two tests, because the database allows each agent **one**
    active delivery (the filtered unique index `UX_Deliveries_AssignedAgentId_Active`).
- **`tests/Talabat.Domain.Tests/Ordering/OrderDishCountTests.cs`** (new): `CountDishes()` across two lines and on one
  line with quantity 4.
- **`tests/Talabat.Domain.Tests/UserFirstNameTests.cs`** (new, the same file as on the B1 branch): two words, three
  words, one word, and a name with extra spaces, which `Register` trims first.
- **`tests/Talabat.Application.Tests/…/GetPendingDeliveriesHandlerTests.cs`**, **`GetActiveDeliveryHandlerTests.cs`**,
  **`DeliveryFulfillmentStatusTests.cs`**: these build the handlers by hand, so they now pass a `FakeOrderRepository`
  that holds the stored order. Only the arrangement changed; no assertion was touched.
- **`DeliveryFulfillmentStatusTests.Delivery_without_its_order_is_reported_as_a_broken_invariant`** (added after code
  review): with fulfillments but no orders, both the queue and the active delivery must throw, naming the missing order
  (`has no order 398` / `has no order 399`). It is the twin of the missing-fulfillment test beside it.
- **`tests/Talabat.Application.Tests/TestDoubles/FakeOrderRepository.cs`**: implements `GetByIdsAsync`.

No existing test encoded the old queue order, so none had to be rewritten under ROADMAP working rule 3.

## 4. Tricky concepts and decisions

- **Why sort in the repository and not in the handler?** The handler sees only what the repository returns. If the
  queue is ever paged (`Skip`/`Take`), sorting after paging would sort each page on its own, and a ready order on page 2
  would never reach the top. Sorting in the `ORDER BY` of the same query that pages is the only correct place.
- **Which "oldest"?** `Delivery.CreatedAt`, as before: the moment the order was accepted and entered the queue. The
  ticket changed the grouping, not the meaning of age.
- **`orderTotal` is a plain number, not the Customer contract's `MoneyDto`.** The Delivery contract has never had a
  money type, and the Owner contract also sends `total` as a number. Everything is in EGP. A `MoneyDto` would need a
  new schema in this contract for no gain today; it can be added later without breaking anyone, under a new name.
- **Where should the first-name rule live?** On the `User` aggregate, as `User.GetFirstName()`. It is a business rule,
  and constitution principle 2 puts business rules in the Domain. The first version of this ticket kept it in an
  Application helper (`CustomerFirstName`) so that B1, running at the same time and needing the *agent's* first name,
  would not collide with B2 in `User.cs`. That left the same rule in two places. The owner chose one home instead: both
  tickets add the same test and method letter for letter, so git merges the two copies into one without a conflict, and
  the helper was deleted. The Restaurant Owner reads keep a SQL copy because they never load a `User`.
- **Missing order → exception, not 404.** A 404 tells the client "this does not exist, change your request". A
  delivery without its order is a bug in our data that no client can fix, so it surfaces as a 500 with a message
  naming the order, the same policy `DeliveryFulfillmentLookup` uses.
- **Privacy is tested by an allow-list, not a deny-list.** Checking "no `customerName` member" would pass if someone
  added `customerFullName`. Comparing the queue entry's members with the exact expected list fails on *any* new
  member, so every addition to the queue becomes a conscious decision.
- **E2E fixtures and the queue order.** `prepare-delivery` / `restore-delivery` find their deliveries by order id, and
  the frontend's `e2e-delivery` specs find a queue card by `data-delivery-id`. Neither depends on the position in the
  queue, so the new order cannot break them.

## 5. Commit trail

1. `test(delivery-api): specify order total, dish count, first name and ready-first queue`: six HTTP tests fail (the
   members are missing; the queue comes back as `[6, 8, 7, 9]` instead of `[8, 7, 6, 9]`), and the Domain test does not
   compile because `CountDishes()` does not exist.
2. `feat(delivery-api): send order total, dish count and first name; ready food first`: the domain method, the batch
   read, the sorted query, the handlers and the contracts. All new tests pass. Only the contract parity test fails, on
   exactly the 7 added members.
3. `chore(contract): regenerate the Delivery API contract with B2's fields`: the committed contract matches the runtime
   document again. The Customer, Admin and Owner contracts are unchanged.
4. `docs(learning): add the P6b-B2 walkthrough`: this file.
5. `test(delivery-agents): cover a delivery without its order and Preparing in the queue order`: code review follow-up.
   Both tests passed at once (they add no production code), so each was proven with temporary mutations, all reverted:

   | Mutation | Test that failed | How it failed |
   |---|---|---|
   | M1a: `RequiredSummaryFor` returns a zero summary instead of throwing | `Delivery_without_its_order_…` | No exception (queue) |
   | M1b: `GetRequiredSummaryAsync` returns a zero summary for a missing order | `Delivery_without_its_order_…` | No exception (active) |
   | M2a: the SQL sort ranks Preparing before Accepted | `Queue_lists_ready_orders_first_…` | `[5, 4, 7, 3, 6]` instead of `[5, 4, 3, 7, 6]` |
   | M2b: the SQL sort ranks Preparing after Accepted | `Queue_lists_ready_orders_first_…` | `[5, 4, 3, 6, 7]` instead of `[5, 4, 3, 7, 6]` |

6. `refactor(delivery-agents): read each queue entry's order summary once`: the queue handler looked the summary up
   twice per entry. It now reads the fulfillment status, then the summary, once each; behaviour is unchanged.
7. `docs(learning): record the P6b-B2 review follow-up`: the mutations and these commits.
8. `test(domain): one first-name rule on the User aggregate`: `UserFirstNameTests` (4 cases). Red: the Domain tests do
   not compile, `User.GetFirstName()` does not exist.
9. `refactor(domain): move the first-name rule to User.GetFirstName()`: the method, its use in
   `GetActiveDeliveryHandler`, and `CustomerFirstName.cs` deleted. The new test passes; `customerFirstName` and the
   contract are unchanged.
10. `style(delivery-api-tests): wrap the long summary above ArrangePendingDeliveryAsync`: comment only.
11. `docs(learning): the first-name rule now lives on User`: this update.

## 6. Self-check questions

1. A customer orders 3 × Koshary and 2 × Rice pudding. What are `dishCount` and the number of order lines?
2. Why would sorting the queue inside `GetPendingDeliveriesHandler` give a wrong result once the endpoint is paged?
3. The repository joins the fulfillment with a *left* join. What would an inner join hide, and who would notice?
4. Someone adds `customerCity` to `PendingDeliveryResponse` "to help agents plan". Which test fails, and which rule
   does that protect?
5. The menu price of a dish rises after an order is placed. Which number does the agent see, and why is that right?
