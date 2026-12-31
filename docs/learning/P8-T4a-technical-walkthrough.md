# P8-T4a: Stuck Orders and Tonight's counts

Issue: [#114](https://github.com/engakhattab/Talabat_API/issues/114). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), sections "Stuck Orders and
Handling", "API contract" and "Testing".

## 1. Domain and business intent

Before this ticket a forgotten order stayed forgotten: nothing showed which orders needed a person. Now an **Admin** can
see the **Stuck Orders** and Tonight's counts.

- `GET /api/orders/stuck`: the Stuck Orders, oldest problem first, each with its `problem`, `waitingSince` and
  `problemBeganAt`.
- `GET /api/orders?stuck=true|false`: the list of all orders, narrowed to the stuck ones or to the others.
- `GET /api/overview`: orders moving by **Customer Order Status**, **Delivery Agents** free and on the road, and
  applicants waiting.

A Stuck Order is an order that has waited too long at one step, or whose delivery failed. It is worked out on each read
and never stored. The table of the seven problems is in
[`fulfillment-business-rules.md`](../fulfillment/fulfillment-business-rules.md#stuck-orders).

| Rule | Where it is enforced |
|---|---|
| Which orders are stuck, why, since when (Q3, Q17) | `StuckOrderDomainService` |
| The limits are configuration, and greater than zero | `BindStuckOrderLimits` |
| Who is free: `Available` and seen in the last 15 minutes | `AvailabilityPeriod.IsFreeAt` |
| The customer status has one rule (lifecycle design D9) | `CustomerOrderStatusMapper` |
| Business rules live in Domain (constitution, principle 2) | `StuckOrderDomainService`, `AvailabilityPeriod` |
| `IQueryable` stays in Infrastructure (principle 4) | `QueryableArchitectureTests` |
| All three routes need Admin access | `AdminAccess` |

### Two times, not one

- **`problemBeganAt`** is the moment the order became stuck. An order is stuck when that moment is now or past, so one
  comparison serves all seven problems: exactly at the limit is stuck, one tick before is not. The list is ordered by
  it, then by order id.
- **`waitingSince`** is when the step the order is waiting at started. A screen shows "33 min" as now minus this. It
  can't be worked out from `problemBeganAt` by a client that doesn't know the limits.

They differ by the limit, with two exceptions. An unanswered order has waited since it was placed, and became stuck at
its **Acceptance Deadline**. An **Agent** who claimed before the food was ready has waited since the claim, but nothing
was wrong until there was food to collect, so `problemBeganAt` is the later of "claim plus 15 minutes" and "ready".

### Other choices

- **The last Release comes from the Record**, the latest `DeliveryReleased` entry of the order. A Release clears the
  claim's times on the delivery and stores no time of its own. A Release before the food was ready does not matter,
  because "ready" is later; of several, the last one counts.
- **A missing time gives no problem.** No lifecycle leaves an accepted order without its Acceptance, so the domain
  service does not guess. Every order has a placed time and an **Acceptance Deadline**, so `StuckOrderFacts` requires
  those two: forgetting one does not compile.

## 2. Layer-by-layer flow

```text
GET /api/orders/stuck?page=&pageSize=
  OrdersController → BrowseStuckOrdersHandler → IAdminOrderQueries → AdminOrderQueries
      statement 1   the facts of the orders that can be stuck (Infrastructure)
      in memory     StuckOrderDomainService.Find on each (Domain); order by BeganAt, id; take the page
      statement 2   the columns of the page's rows by id, put back in the stuck order

GET /api/orders?stuck=true|false
      the same facts and service give the stuck ids
      SQL           order id IN / NOT IN those ids, then the other filters, count, order, page

GET /api/overview
  OverviewController → GetOverviewHandler → IAdminOverviewQueries → AdminOverviewQueries
      counts in SQL, except "free": the open Available periods are loaded and each is asked IsFreeAt
```

Nothing is written. No order aggregate is loaded: the service judges plain facts.

## 3. File-by-file breakdown

### Domain

- **`DomainServices/StuckOrders/StuckOrderDomainService.cs`** (new): the rule. It is a business rule, so it is in
  Domain. It is a domain service because it judges a fulfillment, its delivery and the last Release together, and no one
  aggregate holds all three.
- **`DomainServices/StuckOrders/StuckOrderFacts.cs`, `StuckOrder.cs`** (new): the question and the answer. They are here
  because they are the service's interface. They are plain classes, so a read side fills them without loading
  aggregates and a test builds them by hand.
- **`DomainServices/StuckOrders/StuckOrderLimits.cs`, `StuckOrderProblem.cs`** (new): the limits and the problems are
  words of the rule. Domain does not know where the limits come from.
- **`Aggregates/Users/AvailabilityPeriod.cs`**: `IsFreeAt`. The period holds the state, the last sighting and the end,
  so the question is its own. T5a needs the same answer when an Admin assigns an order.

### Application

- **`AdminOrders/StuckOrderSummary.cs`** (new): one row of the list. It is a read model, so it is here and not in Domain.
- **`AdminOrders/BrowseStuckOrdersHandler.cs`** (new): the use case; it asks the read side for a page and returns it
  as a `UseCaseResult`. The controller made the `PageRequest`.
- **`AdminOrders/AdminOrderFilter.cs`**: `Stuck`, one more way to narrow the list.
- **`AdminOrders/IAdminOrderQueries.cs`**: `BrowseStuckAsync`. Application says what it wants to read, not how.
- **`AdminOverview/`** (new): `TonightsCounts`, `IAdminOverviewQueries`, `GetOverviewHandler`: the same three parts as
  any read, in their own folder because the counts are not only about orders.
- **`DependencyInjection.cs`**: the handlers, and the domain service beside the other domain services.

### Infrastructure

- **`Persistence/Queries/AdminOrderQueries.cs`**: fills the facts and asks the service. Loading is a database matter, so
  it is here. It takes `IClock`, so a test moves time.
- **`Persistence/Queries/OrderRow.cs`**: `In`, which narrows orders to the stored statuses behind some customer
  statuses. It is next to `All` because the status filter, the stuck list and the overview all start there.
- **`Persistence/Queries/AdminOverviewQueries.cs`** (new): the counts. Which period means "free" it asks the domain.
- **`DependencyInjection.cs`**: binds and checks the limits. The section name `StuckOrders` is here because reading
  configuration is Infrastructure's work.

### API

- **`Controllers/OrdersController.cs`**: `GET stuck` and the `stuck` parameter, with the other routes about orders.
- **`Controllers/OverviewController.cs`** (new): a resource of its own.
- **`Contracts/Orders/StuckOrderPageResponse.cs`** (new): the wire shape belongs to the host. Flat rows: the ten fields
  of the order list, then `problem`, `waitingSince`, `problemBeganAt`.
- **`Contracts/Overview/OverviewResponse.cs`** (new): the counts on the wire.
- **`appsettings.json`**: the `StuckOrders` section, in the host that reads it.
- **`openapi/admin-api.json`**: regenerated; only additions.

### Docs

- **`docs/fulfillment/fulfillment-business-rules.md`**: the "Stuck Orders" section, because that file holds the rules of
  an order's life.
- **This walkthrough.**

### Tests

- **`Domain.Tests/StuckOrders/StuckOrderDomainServiceTests.cs`** (new): each problem before, at and after its moment,
  with both times; the 17 reachable pairs; all 63 pairs; missing times; the early agent; the Release; each limit changed;
  a fraction of a second. Pure rules are cheapest to test here.
- **`Domain.Tests/AvailabilityPeriodTests.cs`**: `IsFreeAt`, to the tick.
- **`ArchitectureTests/QueryableArchitectureTests.cs`** (new): no member of Domain, Application, `Api.Shared` or a host
  takes or returns `IQueryable`. It reads signatures only, so a query passed as `IEnumerable` gets past it. The project
  file gained a reference to the Admin host.
- **`Infrastructure.Tests/Configuration/StuckOrderLimitsTests.cs`** (new): defaults, binding, refusal at startup.
- **`Admin.API.Tests/StuckOrderListTests.cs`** (new): the list and the filter on SQL Server, over `EveryStage`. All 13
  stuck stages are listed here, so the SQL narrowing is shown to leave none out.
- **`Admin.API.Tests/StuckOrderReleaseTests.cs`** (new): the Release by the agent and by an Admin, the early claim, and a
  limit changed in configuration.
- **`Admin.API.Tests/OverviewTests.cs`** (new): the counts.
- **`Admin.API.Tests/DeletedOrderTests.cs`**: deleted rows are neither stuck nor counted.
- **`Admin.API.Tests/OrderListTests.cs`, `Infrastructure/OrderPages.cs`** (new file): the page readers both list tests
  use.
- **`Admin.API.Tests/Infrastructure/AdminWebApplicationFactory.cs`**: `Settings`, configuration to start the host with.

## 4. Tricky concepts and decisions

**Why the rule is not a query.** The first version was one LINQ expression over `IQueryable` in Application: the database
ran it over orders, and a unit test ran it over an array. It was one copy of the rule, but in the wrong layer twice.
Principle 2 puts business rules in Domain, and principle 4 keeps `IQueryable` inside Infrastructure. The two principles
also explain each other: a rule written for a query provider has to follow what the provider can translate. That is why
the first version rounded limits up to whole seconds (`DATEADD` takes an `int`). In plain C# the problem is gone.

**What it costs.** The stuck list is judged, ordered and paged in memory, unlike the other lists. That is acceptable
because every order it sees has not ended or is waiting for a person, so the number stays small however long the history
grows. The one thing that grows today is failed deliveries, until an Admin can record a Resolution (T5b) and the rule can
leave resolved ones out.

**Narrow in SQL, decide in C#.** The database keeps only the orders whose stored statuses match a status that can be
stuck. It may let through too much, never too little: the service answers "no problem" for what does not fit, and a
narrowing that dropped a status would hide orders for ever.

**Two statements, two moments.** The facts and the page's rows are read separately, so a row can be one step newer than
its problem until the next poll, as the parts of an order's details can: `Accepted` with `KitchenNotAnswering`. Such a
row is not dropped, because the order may still be stuck: a slow kitchen that has just moved from `Accepted` to
`Preparing` is still slow, and hiding it for a poll is worse. An order deleted in between has no row and is left off.

**Many ids in one filter.** For `stuckIds.Contains(id)` EF Core 10 sends one SQL parameter for each id. SQL Server takes
2100 at most, so before that limit EF switches by itself to one JSON parameter, read with `OPENJSON`. An earlier version
forced this with `EF.Parameter`, for a danger that did not exist. Look at the SQL (`ToQueryString()`) before you guard
against it.

**The last Release is read only for candidates**, as a `MAX` for each, over the index on `RecordEntries.OrderId`. The
first version grouped every release there had ever been.

**Never seen is not free.** An agent with no sighting in the open period is not free. Going online in the app is itself a
sighting: `AgentLastSeenFilter` records one after every successful request that changes something. When somebody else
frees the agent (an **Admin's** Release, or a **Restaurant Owner's** or Admin's cancellation), the new period starts with
no sighting, until the agent's app asks again. Only the *open* period counts, so a sighting before the
agent went offline and came back does not.

**Configuration that stops the host.** A limit of zero would list every order. It is refused when the host starts, with
the key and the value, not discovered on a screen.

**Trade-offs not taken.** No stored "stuck" flag or timed job: it would have to be kept right on every transition, and
timed jobs are Phase 11. The overview's counts are separate statements, so they can be a moment apart; the next poll
corrects that.

**A known gap.** No use case deletes a delivery. If someone did it by hand for an accepted or handed-over order, the
order would have an impossible pair, and `StatusOf` would throw when a list shows that row. That was true of the order
list before this ticket.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin): specify which orders are Stuck Orders` | Red: the rule is a stub |
| `feat(admin): work out which orders are Stuck Orders` | The first rule |
| `test(admin): specify the configuration of the Stuck Order limits` | Red: nothing binds the section |
| `feat(admin): bind the Stuck Order limits from configuration` | Defaults, binding, refusal |
| `test(admin): specify the list of Stuck Orders` | Red: the route does not exist |
| `feat(admin): list the Stuck Orders for an Admin` | The list |
| `test(admin): specify the stuck filter of the order list` | Red: the parameter is ignored |
| `feat(admin): filter the order list to the Stuck Orders or the others` | The filter |
| `test(admin): specify Tonight's counts` | Red: the route does not exist |
| `feat(admin): show Tonight's counts to an Admin` | The counts |
| `chore(contract)`, `docs(fulfillment)`, `docs(learning)` | Contract, rule and walkthrough of the first version |

After the review:

| Commit | What it proves |
|---|---|
| `test(admin): specify the Stuck Order rule as a domain service` | Red: the service is a stub, the architecture test names the old rule, the early claim is listed too soon |
| `feat(admin): judge Stuck Orders in a domain service` | The rule is in Domain and the early claim is in its place |
| `refactor(test): share the page helpers …` | Same tests, less repetition |
| `test(admin): specify waitingSince on a Stuck Order's row` | Red: rows have no such field |
| `feat(admin): give a Stuck Order's row the time its step started` | The field |
| `chore(contract): add waitingSince to the Admin contract` | Only that field changed |
| `test(admin): specify when a Delivery Agent is free` | Red: `IsFreeAt` says no |
| `feat(admin): let the period say whether a Delivery Agent is free` | The rule is on the period |
| `test(admin): a deleted Delivery Agent is not free` | Coverage only: see below |
| `docs(fulfillment)`, `docs(learning)` | The rule and this walkthrough, corrected |

After the second review:

| Commit | What it proves |
|---|---|
| `test(architecture): keep IQueryable out of the hosts too` | Coverage only: see below |
| `test(admin): an order without the time its step started has no problem` | Coverage only: see below |
| `refactor(admin): require the two times every order has` | The compiler refuses facts without them |
| `refactor(admin): let EF choose how to send the stuck ids` | Same tests, less code |
| `docs(phase-8)`, `docs(fulfillment)`, `docs(learning)` | The design has `waitingSince` and the early claim; untrue sentences corrected |

**Mutations**, for tests that passed at once and for rules a red stub could not prove:

| Broken on purpose | Tests that fail |
|---|---|
| One limit hard-coded in the service (each of the five in turn) | Its case of `A_changed_limit_changes_the_result` |
| `AgentNotArrived` begins at claim plus limit, ready or not | `An_agent_who_claimed_long_ago_and_is_not_there_is_stuck_from_the_food_being_ready` |
| An unanswered order waits since its deadline | The two `KitchenNotAnswering` cases that read both times |
| `beganAt < now` | 19 cases, the seven "stuck at its moment" ones among them |
| The service ignores the last Release | `No_agent_is_counted_from_ready_or_from_a_later_release` (released 33) |
| The narrowing leaves out `DeliveryFailed` | The `Failed` stage, the whole list and its paging |
| No Release is read | Both cases of `No_agent_is_counted_from_the_last_release_after_the_food_was_ready` |
| The list is ordered by `waitingSince` | The early claim, the whole list and its paging |
| Ties are broken by the highest id | `Of_orders_stuck_since_the_same_moment_the_lower_id_is_first`, the whole list and its paging |
| Any state counts as free | `Only_an_available_agent_is_free` (all three) |
| An ended period counts | `A_period_that_has_ended_says_nothing_about_being_free_now` |
| `<` instead of `<=` for the longest absence | The "exactly the longest absence" case |
| Never seen is counted from the start | `An_agent_nobody_has_seen_in_the_period_is_not_free` |
| One tick too long | `An_available_agent_away_one_tick_longer_is_not_free` |
| The overview counts deleted users' periods | `A_deleted_agent_is_not_free` |
| A missing time is replaced by the placed time | `An_order_without_the_time_its_step_started_has_no_problem` |
| A private method of the Admin's `OrdersController` returns `IQueryable` | The `OrdersController` case of `No_member_takes_or_returns_IQueryable` |

## 6. Self-check questions

1. Why is the Stuck Order rule in Domain, and what did it cost to move it there?
2. An agent claims at 19:02 and the food is ready at 19:25. What are `waitingSince` and `problemBeganAt` at 19:26, and
   why must an order that became stuck at 19:20 be listed first?
3. Why may the SQL narrowing let through too much but never too little? Which tests would notice "too little"?
4. What does `?stuck=true` send to SQL Server for 13 Stuck Orders, and what for 3,000? Who decides?
5. An Admin releases an agent at night. Are they free? What changes when they open the app?
