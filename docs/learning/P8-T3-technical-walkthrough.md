# P8-T3: Orders list and order details

Issue: [#111](https://github.com/engakhattab/Talabat_API/issues/111). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), sections "Orders (T3, Q23)" and
"API contract".

## 1. Domain and business intent

An **Admin** could act on an order only if they already knew its number. Now they can find orders and read one.

- `GET /api/orders`: a paged list, newest placed first. It filters by **Customer Order Status**, restaurant, **Delivery
  Agent** and dates.
- `GET /api/orders/{orderId}`: one order with its lines, people and address, the timelines of its **Order Fulfillment**
  (`fulfillment`) and of its **Delivery** (`delivery`), why it ended early, and its **Record** entries.

| Rule | Where it is enforced |
|---|---|
| The customer status is computed, never stored, and has one rule (order lifecycle design, spec 011, D9) | `CustomerOrderStatusMapper` |
| Admins see full names, phones, emails and addresses (Q23); the list shows names only | `AdminOrderQueries`, the response types |
| A restaurant has no phone, so the kitchen's number is its current owner's | `AdminOrderQueries.GetAsync` |
| Both routes need Admin access | `AdminAccess` on `OrdersController` |

Choices the spec left open:

- **`agentId`** means who holds, or finished with, the delivery *now*. A **Release** clears the agent, so they no longer
  match. "Who ever had this order" is the Record's question (`GET /api/record?personId=`). A cancelled delivery keeps its
  agent, so it still matches.
- **Dates** are the time the order was placed. `from` is included, `to` is not, and a time without an offset is UTC. This
  is the Record's rule, so two neighbouring ranges never show an order twice.
- **The restaurant's name** is the order's own snapshot: what the customer saw, even after a rename.

## 2. Layer-by-layer flow

```text
GET /api/orders?status=&restaurantId=&agentId=&from=&to=&page=&pageSize=
  OrdersController → BrowseOrdersHandler (makes the dates UTC)
                   → IAdminOrderQueries → AdminOrderQueries
                       filter, count, order and page in SQL; compute each row's status in memory

GET /api/orders/{orderId}
  OrdersController → GetOrderForAdminHandler
                       IAdminOrderQueries.GetAsync   the order, or null → 404 OrderNotFound
                       IRecordQueries.GetForOrderAsync
```

The Domain layer is not involved in either read. No aggregate is loaded and nothing is tracked. That is the rule
for every read side here: decision D9 of the backend blueprint, which spec 014 cites. It is not the D9 of the table above.

## 3. File-by-file breakdown

### Application

- **`Ordering/Status/CustomerOrderStatusMapper.cs`**: the grid of fulfillment × delivery is now written once, on the two
  stored statuses. `Map` (the customer's reads) and `StatusOf` (the Admin's) use it. `StagesOf` reads it backwards. It
  stays here because it is the only owner of this rule.
- **`Ordering/Status/CustomerOrderStages.cs`** (new): the answer of `StagesOf`: one fulfillment status and the delivery
  statuses that go with it, where null means "no delivery".
- **`AdminOrders/`** (new): `IAdminOrderQueries`, `AdminOrderFilter`, `AdminOrderSummary`, `AdminOrderDetails` (with its
  parts), `BrowseOrdersHandler`, `GetOrderForAdminHandler`. The read side has its own folder and its own models, as the
  Record and the Owner's reads do.
- **`Common/UtcInput.cs`** (new) and **`RecordEntries/BrowseRecordHandler.cs`**: the "no offset means UTC" rule moves to
  one helper, because two handlers need it.
- **`RecordEntries/IRecordQueries.cs`**: `GetForOrderAsync`, all entries of one order.
- **`DependencyInjection.cs`**: registers the two handlers.

### Infrastructure

- **`Persistence/Queries/OrderRow.cs`** (new): joins order, fulfillment, customer, delivery and agent, and states the
  soft-delete rule once. It is internal: only the read sides of this project use it.
- **`Persistence/Queries/AdminOrderQueries.cs`** (new): the list and the details each select only their own columns from
  `OrderRow.All`. The lines are a second query, ordered by product.
- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: had its own copy of that join and now starts from `OrderRow.All`
  too. Its SQL is the same as before.
- **`Persistence/Queries/RecordQueries.cs`**: the order and the name projection are shared by the paged list and the new
  read, so an entry looks the same in both.
- **`DependencyInjection.cs`**: registers the queries.

### API

- **`Controllers/OrdersController.cs`**: the two `GET` actions. Its summary no longer says it only acts for restaurants.
- **`Contracts/Orders/OrderPageResponse.cs`, `OrderDetailsResponse.cs`** (new): the wire shapes. The API has its own types
  so that an Application model can change without changing the contract by accident. Each type builds itself with `From`,
  so the controller holds no mapping.
- **`Contracts/RecordEntries/RecordResponses.cs`** and **`Controllers/RecordController.cs`**: the entry mapping moves to
  `RecordEntryResponse.From`, because two controllers use it.
- **`openapi/admin-api.json`**: regenerated.

### Docs

- **`docs/fulfillment/fulfillment-business-rules.md`**: the customer status section names `StatusOf` and `StagesOf` too.

### Tests

- **`Talabat.Admin.API.Tests/Infrastructure/OrderArrangements.cs`** (new): places and moves orders with the real handlers,
  one DI scope per step. **`RecordArrangements.cs`** (from T2) places its orders through it.
- **`Infrastructure/AdminAccess.cs`** (new): the four "only an Admin may read this" checks. **`RecordTests.cs`** (from T2)
  uses it with the same four checks as before.
- **`Infrastructure/EveryStage.cs`** (new): a fixture with one order in each of the 17 reachable pairs, arranged once.
- **`OrderListTests.cs`** (new): order, rows, every status, each filter alone and combined, paging, refusals,
  access, and "the Admin sees the status the customer sees" for the list and the details.
- **`OrderDetailsTests.cs`** (new): each kind of order with exact times, the kitchen's number, 404 and access.
- **`DeletedOrderTests.cs`** (new): a deleted customer, agent, order, fulfillment and delivery. It has its own database,
  because it changes what a list returns.
- **`Talabat.Application.Tests/Ordering/Status/CustomerOrderStagesTests.cs`** (new): each reachable pair is in the stages
  of exactly one status, and an impossible pair is in none.

## 4. Tricky concepts and decisions

**Filtering on a value that is not stored.** SQL can't ask for "status = Accepted", because no column holds it. A second
copy of the rule, written as a `WHERE`, would drift from the first. So `StagesOf` runs the grid over every pair and keeps
those that give the wanted status. The query then filters on the stored columns.

This works because each customer status comes from exactly one fulfillment status. If a later change breaks that,
`Single()` throws. Without it, the filter would silently leave orders out.

**Null in the delivery list.** `Placed` is `AwaitingRestaurant` with `[null]`, and `Cancelled` is `Cancelled` with
`[null, Cancelled]`. SQL's `IN` does not match null. EF Core adds the `IS NULL` check itself, and the status tests cover
both cases.

**Reading past the soft-delete filter.** Deleting an account does not undo an order, so the customer and the agent are
still named, and the owner's phone number still shows. EF's `IgnoreQueryFilters` covers the whole query, so it also
switches off the filter on orders, fulfillments and deliveries. `OrderRow.All` writes those three conditions by hand.
Forgetting one would show deleted rows, so each condition has a test of its own.

**Can the list catch an order halfway through a change?** `StatusOf` throws on an impossible pair, such as an old
fulfillment with a new delivery, and one such row would fail the whole page. It can't happen. The row is read by one SQL
statement, and EF Core creates the database with `READ_COMMITTED_SNAPSHOT` on, so a statement sees only what was
committed when it started. An acceptance or a hand-over saves both rows in one transaction, so it is seen whole or not at
all. The details do use three statements, so a Record entry can be one step newer than the status above it. The next
read corrects that.

**Why the Record gives the release history.** A Release puts the delivery back in the queue and clears the agent and the
claim's times. The delivery alone says nobody ever had it. The claim and release entries still say who and when.

**Two sources for one reason.** A rejection or cancellation is stored on the fulfillment. A failure is stored on the
delivery. An order can't have both, so the response has one `reasonCode` and one `reasonNote`.

**The status is computed after paging**, in memory, for at most 50 rows.

**Trade-offs not taken.** The list sorts and filters on the fulfillment's `PlacedAt`, which has no index. With today's
data that is fine; an index needs a migration, and this ticket has none. The details read uses three queries (order,
lines, entries) instead of one large join that would repeat the order on every row.

**A change in the contract to know about.** `CancellationActor` and `FulfillmentReasonCode` now list `null` among their
values. The generator does this when it first meets an enum through a nullable property. It happens in the Owner and
Delivery contracts too. A client generated from this file will allow `null` in those two types.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin): specify the Admin's list of orders` | Red: the route answers 404 |
| `feat(admin): list the orders for an Admin` | The list, and one status rule for both sides |
| `test(admin): specify the status filter of the order list` | Red: the parameter is ignored, `StagesOf` is a stub |
| `feat(admin): filter the order list by customer status` | The grid read backwards |
| `test(admin): specify the other filters of the order list` | Red: the parameters are ignored |
| `feat(admin): filter the order list by restaurant, agent and dates` | The other filters |
| `test(admin): specify the details of one order` | Red: the route answers 404 |
| `feat(admin): show one order with both timelines to an Admin` | The details |
| `chore(contract): regenerate the Admin API contract with the order reads` | The contract |
| `docs(learning): …` | This walkthrough |

After the review:

| Commit | What it proves |
|---|---|
| `test(admin): cover soft deletes and combined filters of the order reads` | Coverage only: see the mutations below |
| `test(admin): name the order's fulfillment as the glossary does` | Red: the API still sends `kitchen` |
| `feat(admin): call the fulfillment of an order by its name` | The field is `fulfillment` |
| `refactor(infrastructure): state the join behind an order's reads once` | The Owner's SQL is identical before and after |
| `refactor(admin): let the order responses map themselves` | Same responses, no mapping in the controller |
| `docs(fulfillment): name every way to ask for the customer status` | The rules match the code |
| `chore(contract): regenerate the Admin API contract with the fulfillment` | Only the rename changed |
| `docs(learning): …` | This walkthrough, corrected |

**Mutations**, for tests that passed at once:

| Broken on purpose | Tests that fail |
|---|---|
| The list answers `OnTheWay` for a delivered delivery | `Every_row_has_the_status_the_customer_is_told` |
| `status` is read as text and a bad value is ignored | `An_unreadable_filter_is_refused` (`status=Nonsense`, `status=99`) |
| The three hand-written soft-delete conditions are removed | `A_deleted_order_is_neither_listed_nor_found` (both rows), `A_deleted_delivery_is_not_shown` |
| `IgnoreQueryFilters` is removed | `A_deleted_customer_and_a_deleted_agent_are_still_named` |
| Only the first given filter is applied | `Filters_narrow_each_other` (5 cases), `Dates_run_from_an_instant_up_to_but_not_including_another` |

## 6. Self-check questions

1. Why is there no `Status` column, and what would go wrong with a `CASE` expression in the query instead of `StagesOf`?
2. An agent claimed an order and released it. Which endpoint and which filter still finds that?
3. What would the list show if the `!delivery.IsDeleted` condition were removed, and why did the filter not do it already?
4. Why does an order placed at exactly `to` not appear?
5. Why is the join in one place now, and which test notices if one of its three `!IsDeleted` conditions goes missing?
