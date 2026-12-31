# P8-T4b: Handling

Issue: [#116](https://github.com/engakhattab/Talabat_API/issues/116). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), sections "Stuck Orders and
Handling" and "The Record". Builds on [P8-T4a](P8-T4a-technical-walkthrough.md).

## 1. Domain and business intent

T4a shows which orders need a person. With two **Admins** on the same evening, both would phone the same kitchen. Now
one of them can say "this one is mine". That sign is called **Handling**.

- `POST /api/orders/{id}/handling` takes a **Stuck Order**.
- `GET /api/orders/stuck` shows `handledById` and `handledByName` on each row, null when nobody is Handling it.
- Every other Admin action on a Stuck Order (accept, reject, start preparing, mark ready, cancel, release the agent)
  puts the Admin's name on it too.

Handling is a sign, not a lock. It never stops another Admin from acting. The full rule is in
[`fulfillment-business-rules.md`](../fulfillment/fulfillment-business-rules.md#handling).

| Rule | Where it is enforced |
|---|---|
| A step counts for 15 minutes, and only if it was made after the order became stuck (Q7) | `StuckOrder.IsHandledAt` |
| Since when the order has been stuck without a break | `StuckOrderDomainService`, as `StuckOrder.StuckSince` |
| Only a Stuck Order can be taken | `TakeHandlingHandler` |
| Someone else's order needs an explicit take-over | `HandlingAdmin.CanBeTakenBy` |
| Two Admins who press together can't both get it (story 32) | `IOrderRepository.LockAsync` |
| Taking and taking over are in the **Record** (ADR-0003) | `TakeHandlingHandler` |

## 2. Layer-by-layer flow

```text
POST /api/orders/{id}/handling   { "takeOverFromId": null }
  OrdersController → TakeHandlingHandler, all in one transaction:
      LockAsync              another take of this order waits here            no such order → 404 OrderNotFound
      FindStuckAsync         is it stuck, and who is Handling it?            not stuck     → 409 OrderNotStuck
      someone else has it, and takeOverFromId isn't them                                   → 409 OrderAlreadyHandled
      RecordEntry.ByAdmin    HandlingTaken, or HandlingTakenOver from that Admin
      save and commit        the lock ends

GET /api/orders/stuck
  AdminOrderQueries
      statement 1   the facts of the orders that can be stuck; StuckOrderDomainService judges them (T4a)
      statement 2   the columns of the page's rows (T4a)
      statement 3   the newest Admin entry of the Record for each order of the page, with the Admin's name
      in memory     StuckOrder.IsHandledAt(now, that entry's time) → the name, or null

POST /api/orders/{id}/accept, /reject, /cancel, ...
      unchanged. They have written an entry with the Admin's id since T2, and that entry is the step.
```

## 3. File-by-file breakdown

### Domain

- **`DomainServices/StuckOrders/StuckOrder.cs`**: `StuckSince` and `IsHandledAt`. When a name counts is a business rule,
  so it is in Domain, and it needs only what a Stuck Order knows about itself. The 15 minutes are a constant, like the
  15 minutes of an Availability Period: the design makes the *limits of the problems* configuration, not this.
- **`DomainServices/StuckOrders/StuckOrderDomainService.cs`**: works out `StuckSince`, because only it knows the limits.
- **`DomainServices/StuckOrders/HandlingAdmin.cs`** (new): who is Handling an order, and who may take it from them.
- **`Aggregates/RecordEntries/RecordAction.cs`**: `HandlingTaken` and `HandlingTakenOver`, at the end, because the
  numbers are stored.
- **`Interfaces/IOrderRepository.cs`**: `LockAsync`. Application has to say "one at a time for this order" without
  knowing how SQL Server does it.

### Application

- **`AdminOrders/TakeHandlingHandler.cs`** (new): the use case, with its command and result. It holds the order of the
  steps and the transaction.
- **`AdminOrders/StuckOrderSummary.cs`**: `HandledBy`.
- **`AdminOrders/IAdminOrderQueries.cs`**: `FindStuckAsync`, one order as the list shows it. The take asks the same read
  as the list, so the two can't disagree about who has the order.
- **`Common/Results/ApplicationErrorCodes.cs`**: `OrderAlreadyHandled`, `OrderNotStuck`.
- **`DependencyInjection.cs`**: the handler.

### Infrastructure

- **`Persistence/Queries/AdminOrderQueries.cs`**: `StuckRowsAsync` turns judged orders into rows, for the list and for
  one order. `NewestAdminStepsAsync` reads the newest entries for the orders of the page only. The private method that
  judges orders is now `JudgeAsync` and takes the orders to judge.
- **`Persistence/Repositories/OrderRepository.cs`**: `LockAsync`, the only place that knows about `UPDLOCK`.

### API

- **`Controllers/OrdersController.cs`**: the route. The Admin's id comes from the token, never from the request.
- **`Contracts/Orders/TakeHandlingRequest.cs`, `TakeHandlingResponse.cs`** (new), **`StuckOrderPageResponse.cs`**: the
  wire shapes. The two new fields of a row are flat, like `agentId` and `agentName`.
- **`openapi/admin-api.json`**: regenerated; only additions. The other three contracts did not change.

### Docs

- **`specs/014-admin-operations/design.md`**: two lines marked "Added by T4b", for the two things the design left open.
- **`docs/fulfillment/fulfillment-business-rules.md`**: the "Handling" section.
- **This walkthrough.**

### Tests

- **`Domain.Tests/StuckOrders/StuckOrderDomainServiceTests.cs`**: `StuckSince` for every problem and at the edges of the
  two unbroken changes; `IsHandledAt` to the tick; who may take an order.
- **`Admin.API.Tests/HandlingTests.cs`** (new): everything an Admin can see, over HTTP on SQL Server.
- **`Admin.API.Tests/HandlingRaceTests.cs`** (new): two takes at once, two take-overs at once, and an action during a
  take.
- **`Admin.API.Tests/DeletedOrderTests.cs`**: a deleted order can't be taken; a deleted Admin is still named.
- **`Admin.API.Tests/StuckOrderListTests.cs`**: the row's exact fields, with the two new ones the design adds.
- **`Admin.API.Tests/Infrastructure/AdminAccess.cs`**: the access check, now also for a POST.
- **`Infrastructure.Tests/Persistence/OrderPersistenceTests.cs`**: an order can be locked only inside a transaction.
- **`Shared/BlockedConnections.cs`** (new), **`Delivery.API.Tests/ClaimAndPollRaceTests.cs`**, both `.csproj` files: the
  wait for "SQL Server says somebody is blocked", moved out of the Delivery tests so that both projects use one copy.
- **`Application.Tests/TestDoubles/FakeOrderRepository.cs`**: `LockAsync`, so that it still implements the interface.

## 4. Tricky concepts and decisions

**No table.** The obvious design is a `Handlings` table with the order, the Admin and the time of the last step. Then
all six existing actions, and every later one, must also update that row. ADR-0003 already names that risk for the
Record: "a new Admin action can forget its entry". A second thing to remember would double it. But look at what the
table would hold: who, which order, when. The Record has exactly that for every Admin action, saved in the action's own
transaction. So the Admin who is Handling an order is *worked out*, as the Stuck Orders themselves are. There is no
migration, no handler changed, and T5a and T5b get Handling without writing a line for it. T4a had done the same with
the last Release.

**What that costs.** The Record now has a second meaning: *every Admin entry that names an order is a step on it*. A
later action that names an order and must not count would need a decision. That sentence is in the business rules for
this reason.

**An old name must not come back.** "Less than 15 minutes ago" is not enough:

```text
19:11  no agent for 5 minutes; Nadia takes the order
19:12  an agent claims it: no longer stuck, so Handling has ended
19:13  the agent releases it
19:18  no agent for 5 minutes: stuck again, and Nadia's step is only 7 minutes old
```

So a step counts only if it was made since the order became stuck. `BeganAt` looks like that moment, and it is wrong in
two cases. A drop-off that is late since 19:52 fails at 19:54. The problem is now `DeliveryFailed`, which began at
19:54, but the order was never fine in between, so the Admin who took it at 19:53 still has it. The same happens when a
slow kitchen finishes and the agent, who claimed long ago, isn't there. `StuckSince` is the start of the whole unbroken
stretch. Every other change of problem has a gap, because each limit is greater than zero and the host refuses to start
otherwise.

**The step that makes an order stuck.** An agent claimed at 19:02 and an Admin marks the food ready at 19:20. The agent
should have been there by 19:17, so the order is `AgentNotArrived` from that click on. The click's entry in the Record
and the start of the problem have the same time. With `lastStepAt >= StuckSince` that Admin was Handling an order that
wasn't stuck when they acted, and a colleague had to take it over. The review found it. The comparison is now `>`:
Handling comes from acting on a *Stuck Order*.

**The race.** Two Admins press at the same moment. Each request reads "nobody", each writes an entry, both get `200`,
and the list shows only one of them. The usual tool in this code base is `RowVersion`, but there is no row whose version
could change. So a take first locks the order's own row:

```sql
SELECT [Id] AS [Value] FROM [Orders] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = @id AND [IsDeleted] = 0
```

Two update locks on one row exclude each other, so the second take waits until the first commits. Then it reads the
winner's entry and answers `409` with the name. The *order* row is the right one to lock because an order never changes
after checkout. Nobody writes that row, and adding an entry that points to it needs only a shared lock, which an update
lock lets through. Locking the fulfillment's row would work too, but then a restaurant pressing "ready" would wait for
an Admin's sign. `An_admins_action_is_not_held_up_by_a_take_in_progress` guards this.

**The clock is read inside the lock.** If a take read the time before it waited, its entry could be older than the
winner's. A take-over would then answer `200` and the list would still show the other name.

**A take-over names a person.** With `takeOver: true`, two Admins who both take over from Salma would both get `200`:
the second would take the order from the first, who has just been told they have it. With `takeOverFromId: <Salma>` the
second one's sentence is no longer true, so they are told the new name. It is the idea of `RowVersion` at the level of
the business: "I decided this while looking at *that*". It also helps when the screen is a minute old, not only in a
race.

**What an action already under way can do.** An action reads the clock before it saves. If it was under way while a take
committed, its entry carries the earlier time, and the name of the Admin who took the order stays. The other way round,
an action can commit while a take is between its read and its save: the take saw nobody, and its later entry has the
name. So "only by an explicit take-over" holds between takes, and not against an action in the same few milliseconds. To
close that gap, every action would have to wait for the lock, and then Handling would be one. The next step settles it.

**Status codes.** "Not stuck" and "someone else has it" are both `409`: the request is fine, the state is not. The name
is in `detail`. The next poll of the list has it as `handledByName`, with the id a take-over needs.

**Taking it again is a step.** An Admin who takes an order they already have gets `200`, a new entry, and 15 new
minutes. `HandlingTakenOver` is written only when somebody else really had it at that moment. If their 15 minutes had
passed, it is an ordinary `HandlingTaken`.

**Trade-offs not taken.** No route to stop Handling: nobody asked for one, and 15 minutes pass by themselves. No new
entry when an Admin gets the order by acting, because the action's own entry says it. The order's details don't show the
name; its Record entries are there.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin): specify when an Admin is Handling a Stuck Order` | Red: the rule is a stub |
| `feat(admin): say since when a Stuck Order is stuck and who counts` | The rule, in Domain |
| `test(admin): specify the Handling name an Admin's action puts on` | Red: both fields are always null |
| `feat(admin): show who is Handling each Stuck Order` | The name comes from the Record, and no action handler changed |
| `test(admin): a deleted Admin is still named as Handling an order` | Coverage only: see below |
| `test(admin): specify taking and taking over a Stuck Order` | Red: the route does not exist |
| `feat(admin): let an Admin take or take over a Stuck Order` | Take, refusal, take-over, entries, access |
| `refactor(test): share the wait for blocked connections` | Same tests, one helper |
| `test(admin): two Admins who take at once can't both get the order` | Red: both get `200` |
| `feat(admin): let one take of an order finish before the next` | The lock |
| `chore(contract): add Handling to the Admin contract` | Only additions |
| `refactor(admin)`, twice | Comments only |
| `test(persistence): an order can be locked only inside a transaction` | Coverage only: see below |
| `docs(phase-8)`, `docs(fulfillment)` | The design and the rule |
| `test(admin): the step that makes an order stuck puts no name on it` | Red: the list names the Admin who made it stuck |
| `fix(admin): do not count the step that made the order stuck` | `>` for `>=` |
| `docs(phase-8): say what Handling does not promise` | The design no longer promises more than the lock gives |
| `refactor(admin): let Domain say who may take an order` | Same behaviour, the rule in Domain |
| `docs(test): say what each Handling race test forces` | A comment that was not true |
| `docs(learning)` | This walkthrough |

**Mutations**, for tests that passed at once:

| Broken on purpose | Tests that fail |
|---|---|
| A step from before the order was stuck counts | `Only_a_step_made_while_the_order_was_stuck_counts` |
| Naming any Admin is enough to take over | `Someone_elses_order_is_taken_only_by_naming_who_has_it` |
| Handling lasts 15 minutes *and* the last moment | `Handling_ends_15_minutes_after_the_step` |
| The older problem carries over even if it had not begun | `An_agent_who_is_not_there_carries_on_from_a_slow_kitchen` (ready 30), `A_failed_delivery_carries_on_from_a_late_drop_off` (failed 66) |
| A gap before `AgentNotArrived` is ignored | `An_agent_who_is_not_there_carries_on_from_a_slow_kitchen` (claimed 26) |
| `StuckSince` is always `BeganAt` | `A_late_delivery_that_fails_keeps_the_admins_name` |
| A refused action still writes its entry | `A_refused_action_puts_no_name_on_the_order` |
| Deleted users are filtered out | `A_deleted_admin_is_still_named_as_handling_the_order` |
| The lock is on the fulfillment's row | `An_admins_action_is_not_held_up_by_a_take_in_progress` |
| `LockAsync` does not check for a transaction | `An_order_can_be_locked_only_inside_a_transaction` |

## 6. Self-check questions

1. Where is it stored that Nadia is Handling order 7? What would have to change if T5b added an Admin action that must
   not put a name on the order?
2. Why is `BeganAt` the wrong moment to compare a step with? Give the two cases, and one where it is right.
3. Two Admins press "take" together. Walk through what each request waits for, reads and answers. What if the lock were
   on `OrderFulfillments`?
4. Why does the request name the Admin it takes over from, and not just say "yes, take over"?
5. An Admin accepts an unanswered order that a colleague is Handling. Whose name does the list show, and why is that the
   right answer?
