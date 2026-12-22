# P6-T4: The owner's active board, history and order details

Issue: [#73](https://github.com/engakhattab/Talabat_API/issues/73) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections
"Application" (Active board, History, Order details, First names) and "API contract"; user stories 13–22; Seam 1.

## 1. Domain and business intent

- **Restaurant Owner** (see [`CONTEXT.md`](../../CONTEXT.md)): since T3 they can sign in and list their restaurants.
  This ticket lets them see the **orders** those restaurants are working on and have finished. Acting on the orders
  (accept, reject, …) is T5; this ticket only reads.
- **Order Fulfillment** is the kitchen side of an order (one per order). Its status decides where an order shows:
  - **Active board** (Q8): `AwaitingRestaurant`, `Accepted`, `Preparing`, `ReadyForPickup`. Oldest first, because a
    kitchen works in arrival order (story 13). Not paged: an active board is short and the app polls it (story 21).
  - **History**: `HandedOver`, `Rejected`, `Cancelled` — the three ways the restaurant's part ends. Newest first,
    paged with the platform's rules (story 22).
  - **Order details**: one order of any restaurant the caller owns.
- **Delivery** exists only after acceptance (lifecycle design: acceptance creates it), so `deliveryStatus` is null for
  an order awaiting the restaurant. A **Delivery Agent** appears only after a claim, so `deliveryAgentFirstName` is null
  until then — and again after a **Release**, which clears the agent.
- **Privacy (Q7, Q20)**: an owner sees a person's **first name only** (the first word of their full name), never an
  address, phone, email or full name — not for the Customer, not for the agent.
- **Ownership is a scoped read, never a policy** (blueprint D5): a missing restaurant and another owner's restaurant
  give the same `404 RestaurantNotFound`; a missing order and another restaurant's order give the same
  `404 OrderNotFound`.
- **Not in this ticket**: order commands (T5), pause and opening hours (T6), catalog editing (T7).

## 2. Layer-by-layer flow

```text
GET /api/owner/restaurants/{restaurantId}/orders/active          GET /api/owner/orders/{orderId}
GET /api/owner/restaurants/{restaurantId}/orders/history?page&pageSize
  Talabat.RestaurantOwner.API
    RestaurantOwnerAccess policy (T3): token + owner.api + RestaurantOwner role + capability re-read → 401 / 403
    RestaurantsController / OrdersController   ownerId = ICurrentUser.UserId (token sub)
      └─ GetActiveOrdersHandler | GetRestaurantOrderHistoryHandler | GetOwnedOrderHandler   (Application)
           null from the port → RestaurantNotFound / OrderNotFound (404)
           └─ IRestaurantOwnerQueries (Application port)
                └─ RestaurantOwnerQueries (Infrastructure, AsNoTracking)
                     1. board/history: does the caller own the restaurant?  (Restaurants WHERE Id AND OwnerId)
                     2. OrderRows(): one SQL query
                          OrderFulfillments ⋈ Orders ⋈ AspNetUsers (customer)
                            ⟕ Deliveries ⟕ AspNetUsers (agent)
                          first names cut in SQL (CHARINDEX / SUBSTRING)
                          + status filter, ORDER BY, Skip/Take (history), COUNT (history)
                          details: + EXISTS (Restaurants WHERE Id = order's restaurant AND OwnerId = caller)
                     3. WithLinesAsync: the page's order lines in one more query (owned OrderItems)
    OwnerOrderMapping → OwnerActiveOrderResponse[] | OwnerOrderHistoryResponse | OwnerOrderResponse → 200 JSON
```

## 3. File-by-file breakdown

### Application

- **`RestaurantOwners/Queries/OwnerOrderModels.cs`** (new): `OwnerOrder` and `OwnerOrderLine`, plain read records.
  The model has no member that could carry personal data, so no layer above can leak it by accident: the privacy rule
  is enforced by the *shape*, not by remembering to strip fields.
- **`RestaurantOwners/Queries/IRestaurantOwnerQueries.cs`**: three new methods. Each takes the owner id, so every
  read is scoped; "not found / not yours" is `null`. History takes a `PageRequest` (already clamped) and returns the
  shared `PagedResult<T>`.
- **`RestaurantOwners/GetActiveOrders/*`, `GetRestaurantOrderHistory/*`, `GetOwnedOrder/*`** (new): query record +
  handler each, the project's usual shape. The handler owns the 404 decision and the error code; the history handler
  builds the `PageRequest` from raw client values, so clamping happens in one place for every list in the platform.
  The history slice is named `GetRestaurantOrderHistory` because `Ordering.GetOrderHistory` is the Customer's.
- **`DependencyInjection.cs`**: registers the three handlers.

### Infrastructure

- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: the three reads.
  - `OwnsRestaurantAsync`: the board and history first check ownership, so a foreign restaurant gives `null` (404)
    rather than an empty list — an empty list would confirm the restaurant exists.
  - `OrderRows()`: one LINQ query composed by all three reads. Inner joins for the order and the customer (always
    present); left joins (`DefaultIfEmpty`) for the delivery and its agent (optional). The first name is
    `FullName.IndexOf(" ") > 0 ? FullName.Substring(0, IndexOf) : FullName`, which EF translates to
    `CASE WHEN CHARINDEX(...)` in SQL, so the full name never leaves the database.
  - `WithLinesAsync`: reads the lines with `EF.Property<List<OrderItem>>(order, "_items")` (the items are an owned
    collection mapped on the aggregate's private field) for every order on the page at once, then joins them in memory.
    Two queries per page, never one per order.
  - `PlacedAt` is returned with `DateTimeKind.Utc`: SQL Server `datetime2` drops the kind, and without it the JSON has
    no `Z` and a client would read it as local time.

### Owner host

- **`Controllers/RestaurantsController.cs`**: the two restaurant-scoped routes (`/orders/active`, `/orders/history`
  with `page` and `pageSize` query values defaulting to 1 and 20).
- **`Controllers/OrdersController.cs`** (new): `GET /api/owner/orders/{orderId}`, mirroring the Admin host's
  order-scoped routes; T5's commands will join it there. Same `RestaurantOwnerAccess` policy.
- **`Contracts/Orders/OwnerOrderResponses.cs`** (new): `OwnerActiveOrderResponse` (board: no ending fields, an active
  order has not ended), `OwnerOrderResponse` (history and details: adds `cancelledBy`, `reasonCode`, `reasonNote`),
  `OwnerOrderLineResponse`, `OwnerOrderHistoryResponse` (`items`, `page`, `pageSize`, `totalCount` — the Customer
  history's paging shape).
- **`Contracts/Orders/OwnerOrderMapping.cs`** (new): read model → contract, so the HTTP shape can evolve apart from
  the Application models.
- **`openapi/owner-api.json`**: regenerated (its own commit).

### Tests (`tests/Talabat.RestaurantOwner.API.Tests`)

- **`Infrastructure/OrderArrangements.cs`** (new): factory extensions that arrange orders the way production writes
  them — checkout's order + fulfillment, acceptance's delivery, `DeliveryAssignmentDomainService.Assign` for a claim,
  arrive/pick-up/hand-over for `HandedOver`, the real reject and cancel transitions with reason codes and notes. Each
  `OrderStage` is one point in the fulfillment × delivery grid. Also people with an email, a phone and a multi-word
  name (so the privacy test has something to find), and soft-delete helpers.
- **`OwnerOrderReadsTests.cs`** (new): 26 cases (board, history, details, 404 parity, soft deletes, privacy, access).
- **`OwnerContractTests.cs`**: the `owner.api` security check now covers the three new paths.

## 4. Tricky concepts and decisions

- **Why the first name is cut in SQL.** EF Core silently evaluates a *final* projection on the client when it cannot
  translate it. Had that happened, the full name would have been read from the database and cut in .NET — the response
  would look right but the rule "a full name never leaves the database" would be broken invisibly. The generated SQL
  was checked during the ticket (`CASE WHEN CHARINDEX(N' ', [FullName]) - 1 > 0 THEN SUBSTRING(...)`). A one-word name
  is returned whole.
- **Soft-deleted people, soft-deleted orders.** Every auditable table has a global `!IsDeleted` query filter. With an
  inner join on users, an order whose customer deleted their account would vanish from the board — the kitchen would
  lose an order it must still cook. So users are read *without* the filter. The catch: `IgnoreQueryFilters()` in EF
  Core is **query-wide**, so it also let soft-deleted orders, fulfillments and deliveries in. The filter is therefore
  restated by hand for those (and for the restaurant in the details ownership check). Both behaviours have a test,
  and both tests were seen failing first.
- **Same 404 for "missing" and "not yours".** The board/history ownership check and the details `EXISTS` are single
  predicates (`Id = @id AND OwnerId = @owner`): the code cannot tell the two cases apart, so it cannot leak the
  difference. Tests compare status, title, detail and `errorCode`.
- **Why the board/history check ownership in a separate query.** Without it, a foreign restaurant would produce an
  empty list (200) instead of 404, telling the caller nothing is wrong. One extra indexed lookup buys the right status.
- **`cancelledBy` for a rejection is null.** The domain records no canceller for a rejection (it is the restaurant
  declining, lifecycle D2; and the Admin can reject on its behalf, so writing "Restaurant" would invent an actor). The
  reason code and note are present. The Customer API already exposes the same nullable field the same way.
- **Ordering ties.** Board: `PlacedAt`, then `Id`; history: `PlacedAt` desc, then `Id` desc. The tie-breaker makes
  paging stable — without it two orders placed in the same instant could swap between pages. History is ordered by
  when the order was placed, not when it ended ("newest first" = newest order).
- **Money as plain decimals.** `total`, `unitPrice` and `lineTotal` are numbers, not the Customer API's `{ amount }`
  wrapper: there is one currency and the owner contract is new, so the simpler shape was chosen.
- **Line order** is by product id: lines have no position column, and the key is (order, product).
- **Coverage notes.** `An_order_of_an_unowned_restaurant_is_not_found` passed against the red commit only because the
  route was missing; once the route existed it exercises the `EXISTS` ownership predicate (an unowned restaurant has
  `OwnerId = NULL`, which never equals a caller).

## 5. Commit trail

1. `test(owner-api): name the owner board, history and order-details cases before building them` (red): 24 of 25
   cases failed (routes missing); the arrangement helpers were proven by those failures being 404s, not exceptions.
2. `feat(owner-api): let an owner read the active board, history and one order` (green): Application, Infrastructure,
   host; plus the two soft-delete cases, each seen red first. Contract parity was red at this commit by design.
3. `chore(contract): regenerate the Owner API contract with the order reads`: generated, committed on its own;
   parity green; the other three contracts unchanged.
4. `docs(learning): add the P6-T4 walkthrough`: this document.

## 6. Self-check questions

1. Why does the active board of a restaurant you do not own return 404 rather than an empty array?
2. What would go wrong, and how would you notice, if EF evaluated the first-name expression in .NET instead of SQL?
3. Why did adding `IgnoreQueryFilters()` to the users join require restating `!IsDeleted` on the other tables?
4. Why does a rejected order have a reason code but a null `cancelledBy`?
5. Why do both orderings end with the order id?
