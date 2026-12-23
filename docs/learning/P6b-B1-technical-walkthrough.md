# P6b-B1: What the Otlob Customer app needs from the Customer contract

Issue: [#92](https://github.com/engakhattab/Talabat_API/issues/92). Spec: frontend
[`specs/008-otlob-first-version/design.md`](https://github.com/engakhattab/talabat-frontend/blob/master/specs/008-otlob-first-version/design.md),
"What the backend adds" and test catalogue 1 to 8; decisions D3, D4, D5, D10, D13, D15, D16.

## 1. Domain and business intent

The Otlob design asks the Customer app to say things it could not say before: "Opens at 10:00 AM", "Closed for now",
"Accepted at 7:02 PM", "Waiting for Omar to collect it", and "Order again". All of these facts were **already stored**.
The Customer contract simply never sent them. So this ticket is **additive only**: new fields, no migration, no changed
field, no new rule in the Domain.

Glossary terms involved ([`CONTEXT.md`](../../CONTEXT.md)):

- **Opening Hours**: one daily range per restaurant, in Cairo time (`Restaurant.OpeningHours`, a `TimeRange`). A range
  whose end is before its start crosses midnight.
- **Paused**: the owner stopped new orders for now (`Restaurant.IsPaused`). **Listed**: the Admin shows the restaurant
  (`Restaurant.IsActive`). **Open** = Listed, not Paused, and within the Opening Hours (`Restaurant.IsOpenAt`).
- **Order Fulfillment**: the kitchen lifecycle (`AcceptedAt`, `PreparingAt`, `ReadyAt`, `HandedOverAt`, `RejectedAt`,
  `CancelledAt`).
- **Delivery** and **Delivery Agent**: the road (`AssignedAgentId`, `PickedUpAt`, `DeliveredAt`, `FailedAt`).
- **Release**: an agent gives a delivery back before pickup. `Delivery.Release` clears `AssignedAgentId`.
- **Customer Order Status**: derived, never stored, by `CustomerOrderStatusMapper`.

Decisions fulfilled:

| Spec decision | What it needs | Field(s) added |
|---|---|---|
| D3, D4 | Opening and closing time in the list and the menu | `opensAt`, `closesAt` |
| D4 | "Closed, opens at…" vs "Closed for now" | `openState`: `Open`, `OutsideOpeningHours`, `ClosedForNow` |
| D4, D5, D10 | Menu: open now, photo, description | `isOpen`, `imageUrl` (`null` when empty), `description` |
| Boards 62, 63; D15 | Time of each stage | `timeline.acceptedAt/preparingAt/readyAt/onTheWayAt/deliveredAt/endedAt` |
| D13 | Agent's first name once assigned | `deliveryAgentFirstName` |
| D16 | "Order again" needs the product | `items[].productId` |

The one real rule this ticket decides: **a Paused restaurant is `ClosedForNow` whatever the hour.** A paused kitchen
may stay paused past its next opening time, so the app must never promise "Opens at 10:00 AM" for it. An unlisted
restaurant (only reachable through a menu link) is treated the same way.

## 2. Layer-by-layer flow

```text
GET /api/catalog/restaurants            GET /api/catalog/restaurants/{id}/menu
        │                                        │
CatalogController ──► BrowseRestaurantsHandler   CatalogController ──► GetRestaurantMenuHandler
        │                 │ IClock + IRestaurantLocalTimeProvider (Cairo time)   │ same two (new)
        │                 └─► RestaurantOpening.StateAt(restaurant, localTime)  ◄─┘
        ▼
RestaurantSummaryDto / MenuResponse (+ opensAt, closesAt, openState; menu also isOpen, imageUrl, description)

GET /api/me/orders/{id}
        │
OrderController ──► GetOrderDetailsHandler
                       ├─ IOrderRepository, IOrderFulfillmentRepository, IDeliveryRepository   (as before)
                       ├─ CustomerOrderStatusMapper.Map(fulfillment, delivery)              (as before)
                       ├─ OrderTimelineMapper.Map(fulfillment, delivery)                    (new)
                       └─ IUserRepository.GetByIdReadOnlyAsync(delivery.AssignedAgentId)    (new, only if assigned)
                              └─ agent.GetFirstName()   (Domain: User)
        ▼
OrderDetailResponse (+ timeline, deliveryAgentFirstName; items[] + productId)
```

Nothing goes through the Domain differently: the handlers only *read* aggregates. No write, no transaction, no
RowVersion is involved.

## 3. File-by-file breakdown

### Application: catalog

- **`Catalog/Models/RestaurantOpenState.cs`** (new): the three-value enum, with `JsonStringEnumConverter` like
  `CustomerOrderStatus`, so it leaves the API as a string and the OpenAPI schema is a string enum. It lives in
  Application, not in the API project, because the handlers decide it; the contract only carries it.
- **`Catalog/Models/RestaurantOpening.cs`** (new): `StateAt(restaurant, localTime)`. `Open` exactly when
  `Restaurant.IsOpenAt` is true; a closed restaurant that is Paused or unlisted is `ClosedForNow`; any other closed one
  is `OutsideOpeningHours`. It asks the aggregate for "Open" instead of repeating the rule (review of PR #96), so if
  that rule ever gains a condition, `isOpen` and `openState` still agree. It is a pure function of facts the
  aggregate exposes, so it is a static helper in the use-case layer. It is a *presentation of* the "Open" rule for
  customers, not a new invariant, so it does not belong in `Restaurant`.
- **`Catalog/Models/RestaurantSummary.cs`, `RestaurantMenu.cs`** (modified): the read models gain the new values.
- **`Catalog/BrowseRestaurants/BrowseRestaurantsHandler.cs`** (modified): fills `OpensAt`, `ClosesAt` and
  `OpenState` from the local time it already computed.
- **`Catalog/GetRestaurantMenu/GetRestaurantMenuHandler.cs`** (modified): now takes `IRestaurantLocalTimeProvider` and
  `IClock`, the same two the list and checkout use. So the list, the menu and checkout agree on "open now" (D10: the
  tray reads the menu; checkout still has the last word).

### Application: ordering

- **`Ordering/Models/OrderTimeline.cs`** (new): six nullable UTC times. A stage not reached is `null`.
- **`Ordering/Mapping/OrderTimelineMapper.cs`** (new): reads the stage times from the fulfillment and the delivery.
  `onTheWayAt` is the delivery's `PickedUpAt`, because the Customer Order Status turns `OnTheWay` at pickup.
  `endedAt` is `RejectedAt ?? CancelledAt ?? FailedAt`: at most one exists, since a fulfillment ends before the
  Hand-over and a delivery fails only after it. It sits next to `OrderMapper` because it is the same kind of mapping:
  aggregates in, read model out.
- **`Ordering/Models/OrderDetails.cs`** (modified): gains `Timeline` and `DeliveryAgentFirstName`.
- **`Ordering/Mapping/OrderMapper.cs`** (modified): `ToDetails` takes the timeline and the first name.
- **`Ordering/GetOrderDetails/GetOrderDetailsHandler.cs`** (modified): takes `IUserRepository`. It reads the agent, with
  the no-tracking read, only when `CustomerOrderProgress.DeliveryAgentAssigned` is true, so `deliveryAgentFirstName`
  is set exactly when `deliveryAgentAssigned` is. That covers three cases: a Release clears `AssignedAgentId`; a cancel
  after a claim *keeps* it (`Delivery.CancelAssigned` leaves it for the agent's history) but the customer sees no
  agent, so no name; after Delivered or DeliveryFailed the agent stays named (board 63: "Omar brought it at 8:44").

### Domain

- **`Aggregates/Users/User.cs`** (modified): new `GetFirstName()`: the full name up to its first space, or the whole
  name when it is one word. It started as a static helper in Application (`OrderMapper.FirstNameOf`) and moved here at
  the owner's request, because B2 needs the same rule for the Customer's name. Constitution principle 2 says business
  rules live in Domain aggregates and domain services only: "what part of my name may others see" is a rule about a
  person, so it belongs to the aggregate that owns `FullName`. One place means B1 and B2 can never drift apart. B2
  adds the same method and test letter for letter, so git merges them without a conflict. `FullName` is always trimmed
  on the way in (`Guard.RequiredText`), so the method need not trim. The Restaurant Owner reads repeat the rule in SQL,
  because EF cannot translate a C# method into a projection.

### API (`Talabat.API`, assembly `Talabat.Customer.API`)

- **`Contracts/Catalog/RestaurantListResponse.cs`, `MenuResponse.cs`** (modified): new positional parameters, always
  *appended*, so no existing property moves or changes. `TimeOnly` becomes `{"type":"string","format":"time"}`, sent
  as `"10:00:00"`.
- **`Contracts/Orders/OrderContracts.cs`** (modified): `OrderDetailResponse` gains `Timeline` (new `OrderTimelineDto`)
  and `DeliveryAgentFirstName`; `OrderLineItemDto` gains `ProductId` (the Application model already had it).
- **`Controllers/CatalogController.cs`, `OrderController.cs`** (modified): map the new values. The menu's photo goes
  through `CatalogImageUrls.ToAbsolute`, which already turns an empty path into `null`.
- **`openapi/customer-api.json`** (regenerated in its own commit): only additions.

### Tests

- **`tests/Talabat.Domain.Tests/UserFirstNameTests.cs`** (new): four names, including a one-word name and extra
  spaces, pin `User.GetFirstName()`.

- **`tests/Talabat.Customer.API.Tests/OtlobCustomerContractTests.cs`** (new): 28 cases over HTTP, the spec's seam 3.
  Restaurants and orders are arranged through real domain transitions (`Accept`, `StartPreparing`, `MarkReady`,
  `DeliveryAssignmentDomainService.Assign/ReleaseDelivery/CompleteDelivery/FailDelivery`), then read as a Customer.
  "Outside its hours" is built from the host's own `IRestaurantLocalTimeProvider`: hours that start two hours after the
  current Cairo hour.
- **`tests/Talabat.Application.Tests/.../GetRestaurantMenuHandlerTests.cs`, `GetOrderDetailsHandlerTests.cs`**
  (modified): only the constructor calls gain the new dependencies (`FakeRestaurantLocalTimeProvider`, `FakeClock`,
  `FakeUserRepository`). No assertion changed.

## 4. Tricky concepts and decisions

- **Why an enum and not two booleans?** `isPaused` + `isOpen` would leak the word "Paused" (D4 says customers never
  see it) and allow four combinations for three real cases. One enum names exactly the three things the screen says.
- **Why keep `opensAt`/`closesAt` for a paused restaurant?** They are facts about the restaurant, useful on its page.
  The promise "opens at" is controlled by `openState`, not by hiding the time. Taking them away would make the fields
  nullable for no gain.
- **`isOpen` and `openState` both on the menu.** The brief asks for "open now" explicitly, and the old list already has
  it (as the misnamed `isActive`). `isOpen` is `true` exactly when `openState` is `Open`; the tests check both.
- **Privacy of the agent.** The test asserts the only agent fields are `deliveryAgentAssigned` and
  `deliveryAgentFirstName`, and that the last name and phone never appear in the raw JSON. The id never leaves the
  handler.
- **Two fields that must agree (found in review).** The first version read the name whenever
  `Delivery.AssignedAgentId` was set. But that id means "who held this delivery", not "does the customer have an
  agent": `CancelAssigned` keeps it after a cancel. So the order said `deliveryAgentAssigned: false` and still named
  Omar. The lesson: derive a customer-facing field from the *same* decision as its neighbour
  (`CustomerOrderProgress`), not from a lower-level fact that only usually matches it.
- **UTC.** The times come back from SQL Server through the `UtcDateTimeConverter`, so they serialize with a trailing
  `Z`, like `placedAt`. A test checks it.
- **A skipped `Preparing`.** `MarkReady` is allowed from `Accepted`; then `PreparingAt` stays `null`, and the timeline
  sends `null`. Nothing is inferred.
- **Constructor change vs. extra query.** The details handler now makes one more query, only when an agent is assigned.
  A join in a dedicated read query would save it, but the handler is per-order and the existing repositories already
  fit; the Restaurant Owner side uses a projection because it reads boards of many orders.
- **Additive check (test 8).** Besides the parity test, a theory compares each pre-B1 property schema with the runtime
  one and asserts it is still required. A rename or a type change fails it even after someone regenerates the contract.

## 5. Commit trail

1. `test(customer-api): add failing tests for the Otlob Customer contract (B1)`: 19 of 23 new cases fail, all on
   missing fields (the four "existing fields unchanged" cases pass from the start, as they should).
2. `feat(customer-api): send opening hours, open state, stage times and agent first name`: all 23 pass; only the
   parity test fails, because the committed contract is now stale.
3. `chore(openapi): regenerate the Customer contract for B1`: parity passes; the diff is additions only.
4. `docs(learning): add the P6b-B1 walkthrough`: this file.

After the code review of PR #96:

5. `test(customer-api): a cancelled order must not name the agent who claimed it`: a cancel after a claim still
   sent the name (fails); delivered and failed keep it (pass, and guard the fix from going too far).
6. `fix(customer-api): name the agent only when the order shows one assigned`: the name follows
   `DeliveryAgentAssigned`.
7. `refactor(catalog): derive Open from Restaurant.IsOpenAt and drop OrderTimeline.Empty`: no behaviour change.
8. `test(customer-api): cover an unlisted menu and a cancel before acceptance`: coverage only; both passed at once, so
   each was proved with a temporary mutation, then reverted:
   - `StateAt`: `!IsActive || IsPaused` → `IsPaused`. Failed: `Unlisted_restaurant_menu_is_closed_for_now`.
   - `OrderTimelineMapper`: `endedAt` without `CancelledAt`. Failed:
     `Order_details_of_an_order_cancelled_before_acceptance_send_only_the_ending` and
     `Order_details_keep_reached_stages_and_the_ending_of_a_cancelled_order`.
9. `docs(learning): update the P6b-B1 walkthrough after review`: this update.

One rule for the first name (owner's request):

10. `test(domain): the first-name rule belongs to the User aggregate`: red, the method does not exist.
11. `refactor(domain): move the first-name rule to User.GetFirstName`: the handler calls it; `OrderMapper.FirstNameOf`
    is deleted. Nothing a customer sees changes, and the contract is the same.
12. `docs(learning): explain where the first-name rule lives`: this section.

## 6. Self-check questions

1. A restaurant is Paused and it is 3 AM, outside its 10:00–23:00 hours. What `openState` does the list send, and why
   not `OutsideOpeningHours`?
2. An agent claims a delivery, then the Admin cancels the order. `AssignedAgentId` is still set: why does the
   customer get no name, and why would checking `AssignedAgentId` alone be wrong?
3. Why is `onTheWayAt` read from `Delivery.PickedUpAt` and not from `OutForDeliveryAt`?
4. Which test would fail if someone renamed `isActive` to `isOpen` in `RestaurantSummaryDto` and regenerated the
   contract, and why does the parity test alone not catch it?
5. Why does `GetRestaurantMenuHandler` now need `IClock` and `IRestaurantLocalTimeProvider`, and what would go wrong if
   it used `DateTime.Now` instead?
