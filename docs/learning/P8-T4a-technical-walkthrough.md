# P8-T4a: Stuck Orders and Tonight's counts

Issue: [#114](https://github.com/engakhattab/Talabat_API/issues/114). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), sections "Stuck Orders and
Handling", "API contract" and "Testing".

## 1. Domain and business intent

Before this ticket a forgotten order stayed forgotten: nothing showed which orders needed a person. Now an **Admin** can
see the **Stuck Orders** and Tonight's counts.

- `GET /api/orders/stuck`: the Stuck Orders, oldest problem first, each with its `problem` and `problemBeganAt`.
- `GET /api/orders?stuck=true|false`: the list of all orders, narrowed to the stuck ones or to the others.
- `GET /api/overview`: orders moving by **Customer Order Status**, **Delivery Agents** free and on the road, and
  applicants waiting.

A Stuck Order is an order that has waited too long at one step, or whose delivery failed. It is worked out on each read
and never stored. The table of the seven problems is in
[`fulfillment-business-rules.md`](../fulfillment/fulfillment-business-rules.md#stuck-orders).

| Rule | Where it is enforced |
|---|---|
| Which orders are stuck, since when, and why (Q3, Q17) | `StuckOrderRule` |
| The limits are configuration, and greater than zero | `StuckOrderLimits`, `BindStuckOrderLimits` |
| The customer status has one rule (lifecycle design D9) | `CustomerOrderStatusMapper` |
| "Free" is `Available` and seen in the last 15 minutes | `AdminOverviewQueries`, `AvailabilityPeriod.LongestAbsence` |
| All three routes need Admin access | `AdminAccess` |

### Choices the spec left open

- **`problemBeganAt` is the moment the order became stuck**, not the moment the waiting started: the time the problem is
  counted from plus its limit. An order is stuck when that moment is now or past. So one comparison serves all seven
  problems, the **Acceptance Deadline** included: exactly at the limit is stuck, one tick before is not.
- **Oldest first** is `problemBeganAt` ascending, then order id ascending.
- **The last Release comes from the Record**, the latest `DeliveryReleased` entry of the order. A Release clears the
  claim's times on the delivery and stores no time of its own. A Release before the food was ready does not matter,
  because "ready" is later; of several, the last one counts.
- **An agent who claimed early and is not at the kitchen** is `AgentNotArrived` as soon as the food is ready, counted
  from the claim. So `problemBeganAt` can be earlier than the time the food was ready. An agent who is already there is
  `ArrivedAtRestaurant`, so is never `AgentNotArrived`.
- **A limit with a part of a second** is rounded up to the next whole second (see section 4).
- **`LongestAbsence` became public.** "Free" reuses the 15 minutes of the availability log instead of writing them
  again, and they are not configuration.

## 2. Layer-by-layer flow

```text
GET /api/orders/stuck?page=&pageSize=
  OrdersController → BrowseStuckOrdersHandler → IAdminOrderQueries → AdminOrderQueries
                       Facts()                 one row of facts per order, from OrderRow.All and the Record
                       StuckOrderRule.Among()  Application: keeps the stuck ones, with problem and moment
                       count, order, page      in SQL
                       join to OrderRow        the columns of the row; the status is computed in memory

GET /api/orders?stuck=                          the same rule, as a condition: order id IN (stuck ids), or NOT IN

GET /api/overview
  OverviewController → GetOverviewHandler → IAdminOverviewQueries → AdminOverviewQueries   four counts in SQL
```

The Domain layer only lends its statuses and the 15 minutes. No aggregate is loaded and nothing is written.

## 3. File-by-file breakdown

### Domain

- **`Aggregates/Users/AvailabilityPeriod.cs`**: `LongestAbsence` is public, for the overview.

### Application

- **`AdminOrders/StuckOrderProblem.cs`** (new): the seven problems, numbered in the order of the spec's table.
- **`AdminOrders/StuckOrderLimits.cs`** (new): the five limits with their defaults. An unanswered order has none; its
  deadline was stored at checkout.
- **`AdminOrders/StuckOrderFacts.cs`** (new): `StuckOrderFacts`, what the rule needs to know about one order, and
  `StuckOrder`, its answer. Neither is an EF type, so a test builds facts by hand.
- **`AdminOrders/StuckOrderRule.cs`** (new): the rule. It lives in Application because it combines two aggregates and
  the Record, so no single aggregate owns it.
- **`AdminOrders/StuckOrderSummary.cs`, `BrowseStuckOrdersHandler.cs`** (new): one row and the use case.
- **`AdminOrders/AdminOrderFilter.cs`**: `Stuck`.
- **`AdminOrders/IAdminOrderQueries.cs`**: `BrowseStuckAsync`.
- **`AdminOverview/`** (new): `TonightsCounts`, `IAdminOverviewQueries`, `GetOverviewHandler`, laid out like
  `AdminOrders`.
- **`DependencyInjection.cs`**: registers the two handlers and the rule.

### Infrastructure

- **`Persistence/Queries/AdminOrderQueries.cs`**: `Facts()` turns orders into facts for the rule. The stuck list and the
  `stuck` filter both use it. The two lists now share one projection of a row (`Columns` and `Summary`). It takes
  `IClock`, so a test moves time.
- **`Persistence/Queries/AdminOverviewQueries.cs`** (new): the counts.
- **`DependencyInjection.cs`**: binds and checks the limits, registers the overview queries.

### API

- **`Controllers/OrdersController.cs`**: `GET stuck` and the `stuck` parameter.
- **`Controllers/OverviewController.cs`** (new).
- **`Contracts/Orders/StuckOrderPageResponse.cs`** (new): flat rows, the ten fields of the order list plus two.
- **`Contracts/Overview/OverviewResponse.cs`** (new): the counts on the wire.
- **`appsettings.json`**: the `StuckOrders` section.
- **`openapi/admin-api.json`**: regenerated; only additions.

### Docs

- **`docs/fulfillment/fulfillment-business-rules.md`**: the "Stuck Orders" section.
- **This walkthrough.**

### Tests

- **`Application.Tests/AdminOrders/StuckOrderRuleTests.cs`** (new): each problem before, at and after its moment; the 17
  reachable pairs; all 63 pairs; the early agent; the Release; a changed limit; rounding.
- **`Infrastructure.Tests/Configuration/StuckOrderLimitsTests.cs`** (new): defaults, binding, refusal at startup.
- **`Admin.API.Tests/StuckOrderListTests.cs`** (new): the list and the filter on SQL Server, over `EveryStage`.
- **`Admin.API.Tests/StuckOrderReleaseTests.cs`** (new): the Release by the agent and by an Admin, and a limit changed in
  configuration.
- **`Admin.API.Tests/OverviewTests.cs`** (new): the counts.
- **`Admin.API.Tests/DeletedOrderTests.cs`**: deleted rows are neither stuck nor counted.
- **`Admin.API.Tests/Infrastructure/AdminWebApplicationFactory.cs`**: `Settings`, configuration to start the host with.

## 4. Tricky concepts and decisions

**One rule, run by the database and by a test.** `Among` takes and returns `IQueryable`. Over an EF query it becomes SQL,
so the database filters, counts, orders and pages. Over `new[] { facts }.AsQueryable()` it runs in memory, so the unit
tests need no database. Two copies of the rule would drift.

**Whole seconds.** EF Core translates `AddSeconds(x)` to `DATEADD(second, CAST(x AS int), ...)`. A limit of 1.5 seconds
would be 1 second in SQL and 1.5 in memory. So the rule rounds the limit up before it adds it, and both give the same
answer. Rounding up also means a small positive limit never becomes zero.

**One problem per order.** The rule first picks the problem from the two statuses, in one chain of conditions, then
computes the moment for that problem. A chain can only give one answer. Seven separate queries joined with `UNION` would
repeat the order join seven times and could list an order twice.

**What the SQL looks like.** EF Core does not keep the picked problem in a variable: it writes the `CASE` for it again
wherever it is read. The SQL is long, but that is cheap work on columns already in the row. The last Release would not be
cheap, so it is a grouped derived table joined once, not a subquery inside the rule's conditions.

**Why the stuck list is one statement.** The stuck orders are joined to the columns of their rows. Reading the page of
ids first and the rows second could show a `Delivered` row under `DropOffLate`, if the order moved in between. The total
is a separate statement, as in every list here.

**Ended orders and the overview.** The statuses that are moving are asked from `StagesOf`, which gives the stored
statuses behind each one. The query keeps only those, so delivered and cancelled orders never leave the database. It then
groups by the pair and counts. A pair that no lifecycle allows, such as a handed-over order whose delivery row was
deleted, matches no status and is left out instead of throwing.

**Never seen is not free.** `LastSeenAt >= seenSince` is false for null in SQL, which is the rule: an Admin freeing an
agent, or going online itself, is not the agent being seen. Only the *open* period counts, so a sighting before the agent
went offline and came back does not.

**Configuration that stops the host.** A limit of zero would list every order. It is refused when the host starts, with
the key and the value, not discovered on a screen.

**Trade-offs not taken.** No stored "stuck" flag or timed job: it would have to be kept right on every transition, and
timed jobs are Phase 11. A stuck read looks at every order, ended ones too, and the release table groups every release.
With today's data that is fine; an index or a pre-filter can come with real volume. The overview's four counts are four
statements, so they can be a moment apart; the next poll corrects that.

**A known gap.** No use case deletes a delivery. If someone did it by hand for an accepted or handed-over order, the
order would have an impossible pair, and `StatusOf` would throw when a list shows that row. That was true of the order
list before this ticket. The overview and the rule's "no delivery" cases do not depend on it.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin): specify which orders are Stuck Orders` | Red: the rule is a stub |
| `feat(admin): work out which orders are Stuck Orders` | The rule |
| `test(admin): specify the configuration of the Stuck Order limits` | Red: nothing binds the section |
| `feat(admin): bind the Stuck Order limits from configuration` | Defaults, binding, refusal |
| `test(admin): specify the list of Stuck Orders` | Red: the route does not exist |
| `feat(admin): list the Stuck Orders for an Admin` | The list, in SQL |
| `test(admin): specify the stuck filter of the order list` | Red: the parameter is ignored |
| `feat(admin): filter the order list to the Stuck Orders or the others` | The filter |
| `test(admin): specify Tonight's counts` | Red: the route does not exist |
| `feat(admin): show Tonight's counts to an Admin` | The counts |
| `chore(contract): …` | The contract |
| `docs(fulfillment): …` | The business rule |
| `docs(learning): …` | This walkthrough |

**Mutations**, for tests that passed at once:

| Broken on purpose | Tests that fail |
|---|---|
| An order is stuck one tick early (`BeganAt <= now.AddTicks(1)`) | The seven "not stuck one tick before" cases and the three "No agent is counted from" cases |
| `<` instead of `<=` | The seven "stuck at its moment" cases and six others, among them `A_changed_limit_changes_the_result` |
| Delivered and Cancelled deliveries count as `DropOffLate` | `Every_reachable_pair_has_its_problem_or_none` for (HandedOver, Delivered) and (Cancelled, Cancelled) |
| The two branches of the `stuck` filter are swapped | All six cases of `The_stuck_filter_combines_with_the_others`, `stuck=true&agentId=` among them |

`No_fulfillment_and_delivery_pair_has_two_problems` also passed against the stub. It guards the shape of the rule: a
rewrite as several queries joined together could break it, while the chain of conditions cannot.

## 6. Self-check questions

1. Why does a Release need the Record, and what would `NoAgent` show without it?
2. A limit is set to 90.5 seconds. What would SQL and memory do without the rounding, and which test notices?
3. An agent claims at 19:02 and the food is ready at 19:40. What are the problem and `problemBeganAt` at 19:40, and what
   if the agent arrived at 19:04?
4. Why does the overview not count a delivered order, and why did that not need a second copy of the status grid?
5. Which of the free agent's conditions would let in an agent freed by an Admin last night, if it were removed?
