# P6-T8: Acceptance Deadline on the owner's active board

Issue: [#86](https://github.com/engakhattab/Talabat_API/issues/86) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), "Active board" (Q8).
Rule: BR-FUL-008 in [`fulfillment-business-rules.md`](../fulfillment/fulfillment-business-rules.md); lifecycle design D10.
Read [`P6-T4`](P6-T4-technical-walkthrough.md) first: it built the reads this ticket extends.

## 1. Domain and business intent

The **Acceptance Deadline** is "the moment after which an order still awaiting the restaurant is cancelled by the
system" ([`CONTEXT.md`](../../CONTEXT.md)). The cancelling itself arrives in Phase 11. Checkout stores the deadline when
it creates the *Order Fulfillment* (BR-FUL-008):
`AcceptanceDeadline = PlacedAt + AcceptanceWindow`. Until now no API returned it.

The Phase 7 board needs a countdown on new orders, so each active-board entry now carries `acceptanceDeadline`.

- **Read, never recalculated.** The window is configuration (`OrderFulfillment:AcceptanceWindow`, 10 minutes by
  default). If someone changes it, orders already placed keep the deadline they were given.
- **Always returned**, in all four active statuses. The app shows it only while the order is `AwaitingRestaurant`.
- **Information only.** Accepting late is still allowed. The job that cancels unanswered orders is Phase 11.
- History and order details do not change. In history the order has already been answered or has ended. Details *can*
  show an order that is still awaiting the restaurant, so the deadline would make sense there; it is left out because
  the countdown lives on the board and issue #86 keeps the change that small. Adding it later is additive.

## 2. Layer-by-layer flow

```text
GET /api/owner/restaurants/{restaurantId}/orders/active
  RestaurantsController.GetActiveOrders            unchanged
    └─ GetActiveOrdersHandler (Application)         unchanged: ownership miss → 404
         └─ IRestaurantOwnerQueries.GetActiveOrdersAsync
              └─ RestaurantOwnerQueries.OrderRows() SELECT … f.PlacedAt, f.AcceptanceDeadline …
              └─ OwnerOrder(…, PlacedAt, AcceptanceDeadline, …)
    ├─ ToActiveResponse() → OwnerActiveOrderResponse  HAS acceptanceDeadline
    └─ (history, details) ToResponse() → OwnerOrderResponse  does NOT
```

The write side is untouched: the column has existed since Phase 2, so there is no migration.

## 3. File-by-file breakdown

### Application

- **`RestaurantOwners/Queries/OwnerOrderModels.cs`**: `OwnerOrder` gains `AcceptanceDeadline`. It is a read model, not
  an aggregate, so adding a column to it changes no business rule.

### Infrastructure

- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: `OrderRows()` selects one more column of the fulfillment it
  already reads; there is no new join or query.

### Owner host

- **`Contracts/Orders/OwnerOrderResponses.cs`**: only `OwnerActiveOrderResponse` gains the field. The HTTP
  shape belongs to the host, so one endpoint's contract can change without touching the others.
- **`Contracts/Orders/OwnerOrderMapping.cs`**: `ToActiveResponse` passes it on; `ToResponse` does not.
- **`openapi/owner-api.json`**: regenerated in its own commit: one required `date-time` property. It is
  committed beside the host that serves it, so a contract change is visible in review and the parity test can compare it.

### Tests (`tests/Talabat.RestaurantOwner.API.Tests`)

- **`Infrastructure/OrderArrangements.cs`**: `PlaceOrderAsync` takes an optional `acceptanceWindow` (default 10 minutes,
  so existing tests are unaffected). The window is an input of the domain constructor, so the test sets it there instead
  of overwriting the column, and the stored row is one production could write.
- **`OwnerOrderReadsTests.cs`**:
  - `Board_entry_carries_the_stored_acceptance_deadline_in_utc`, one case per active status;
  - `History_and_order_details_do_not_carry_the_acceptance_deadline`, which pins the exact members of both responses.

### Documents

- **`specs/013-restaurant-owner-api/design.md`** and **`ROADMAP.md`**: the board entry, the ticket list and T8's row.
  The spec is the accepted design and the roadmap the work order, so an addition after acceptance is recorded in both.

## 4. Tricky concepts and decisions

- **A test that can tell "read" from "calculated".** With the default window, `placedAt + 10 minutes` and the stored
  value are equal, so a wrong implementation would pass. The test stores a 25-minute window. This is the general
  lesson: choose test data for which the likely wrong answer differs from the right one.
- **One read model, two contracts.** The three reads share `OwnerOrder` and `OrderRows()`, so history and details also
  *load* the deadline, but their response type has no such member. Splitting the read model to save one column would
  duplicate the whole projection. The mapping layer is what lets the board's contract change alone.
- **Who restores UTC?** SQL Server `datetime2` drops `DateTimeKind`, and without `Kind = Utc` the JSON has no `Z`, so a
  browser would read local time and the countdown would be wrong by hours. The query calls `DateTime.SpecifyKind` for
  `PlacedAt`, and the new field follows it. A mutation showed that this call is **redundant**: the context-wide
  `UtcDateTimeConverter` (Phase 5 B1, `TalabatDbContext.ConfigureConventions`) already does it. Both calls can be
  removed together in a later cleanup; the tests assert the `Z` either way.
- **Why not return "seconds left"?** That number is stale as soon as it is sent. An absolute UTC time stays correct.
- **Why no "expired" flag or 409 on a late accept?** Nothing enforces the deadline before Phase 11. Refusing here would
  be a new business rule hidden in a read ticket.
- **Why now?** No client uses `owner-api.json` yet, so a new required field breaks nobody.

## 5. Commit trail

1. `test(owner-api): the active board must carry the stored Acceptance Deadline` (red): the 4 board cases fail with
   "The entry has no acceptanceDeadline". The history/details case passes already: it guards an unchanged behaviour.
2. `feat(owner-api): return the Acceptance Deadline on the active board` (green); contract parity is red by design.
3. `chore(contract): regenerate the Owner API contract with the acceptance deadline`: parity green; the Customer,
   Delivery and Admin contracts are unchanged.
4. `docs(...)`: the spec and roadmap entries, then this walkthrough.

Mutations, each run by hand and reverted, never committed:

| Mutation | Result |
|---|---|
| select `PlacedAt.AddMinutes(10)` instead of the stored deadline | all 4 board cases fail |
| add the field to `OwnerOrderResponse` and its mapping | the history/details case fails |
| drop `SpecifyKind` on the deadline | **survives**: the call is redundant (section 4) |

## 6. Self-check questions

1. Why would the board test prove little if it used the default acceptance window?
2. The configured window changes from 10 to 15 minutes. What does the board show for an order placed just before?
3. History shares the board's query and read model. What keeps `acceptanceDeadline` out of its JSON?
4. Which component makes the value end in `Z`, and how do we know it is not the `SpecifyKind` call?
5. A restaurant accepts an order two minutes after its deadline. What happens today, and what changes in Phase 11?
