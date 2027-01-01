# P8-T5b: End a delivery for an agent, and Resolution

Issue: [#122](https://github.com/engakhattab/Talabat_API/issues/122). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), section "Acting for others".
Builds on [P8-T4b](P8-T4b-technical-walkthrough.md) (Handling) and [P8-T5a](P8-T5a-technical-walkthrough.md) (sending an
agent).

## 1. Domain and business intent

Until now only the assigned **Delivery Agent** could end a delivery after pickup. If the agent's phone died on the road,
the order stayed "on the way" and the agent stayed `Busy` for ever. And when a delivery did fail, nothing could say what
was done about it, so the order would have stayed in the list of **Stuck Orders** for ever too. Now an **Admin** can:

- report the failure for the agent: `POST /api/orders/{id}/fail-delivery`, with a **Reason Code** and a note;
- mark the order delivered for the agent: `POST /api/orders/{id}/deliver`, with a note;
- record the **Resolution** of a **Delivery Failure**: `POST /api/orders/{id}/resolution`.

`CONTEXT.md` already had Delivery Failure and Resolution.

| Rule | Where it is enforced |
|---|---|
| A delivery fails only after pickup; now an Admin may report it too (BR-DEL-018, revised) | `Delivery.FailAssigned`, unchanged |
| An Admin may mark it delivered from `PickedUp` on (BR-DEL-008 revised, BR-DEL-023) | `Delivery.MarkDeliveredForAgent` |
| The agent becomes `Available` (BR-DEL-023) | `DeliveryAssignmentDomainService` |
| Both need a note (spec 014 "Notes") | `RecordEntry.NormalizeNote` |
| A delivery that is over says so (BR-DEL-009) | `DeliveryAssignmentDomainService.EnsureAssignedBusyAgent` |
| One Resolution per failure, never edited; the delivery stays `Failed` (BR-DEL-024) | `Delivery.Resolve`, and its `RowVersion` |
| A failure with a Resolution is not a Stuck Order (BR-DEL-024) | `StuckOrderDomainService` |
| Every one of these actions is in the **Record** (ADR-0003) | the two handlers |

## 2. Layer-by-layer flow

```text
POST /api/orders/36/fail-delivery   { "reasonCode": "CustomerUnreachable", "note": "Phone died" }
POST /api/orders/36/deliver         { "note": "The customer has the food" }
  OrdersController → EndDeliveryForAgentHandler      (Failed or Delivered, one command each)
      the note                                       missing      → 400 NoteRequired
      delivery of the order                          none         → 404 DeliveryNotFound
                                                     over         → 409 DeliveryTerminalStateException
      its agent                                      never claimed → 409 DeliveryNotAssignedException
                                                     deleted      → 404 UserNotFound
      DeliveryAssignmentDomainService.FailDelivery or CompleteDeliveryForAgent
          the food was picked up                     no           → 409 InvalidDeliveryStatusTransitionException
          the delivery ends, the agent is Available
      Record: DeliveryFailed or OrderDelivered
      one SaveChanges                                a row changed since → 409 ConcurrencyConflict
          TalabatDbContext also ends the agent's Busy period and starts an Available one (T1)

POST /api/orders/36/resolution      { "outcome": "CustomerReordered" }
  OrdersController → ResolveDeliveryHandler
      delivery of the order                          none         → 404 DeliveryNotFound
      Delivery.Resolve                               not failed   → 409 DeliveryNotFailed
                                                     has one      → 409 DeliveryAlreadyResolved
                                                     Other, no note → 400 NoteRequired
      Record: ResolutionRecorded
      one SaveChanges                                a row changed since → 409 ConcurrencyConflict

Reading it back
  GET /api/orders/36        status, reasonCode, reasonNote, resolution { outcome, note, resolvedAt }, recordEntries
  GET /api/orders/stuck     the failure is listed until it has a Resolution
  the customer's app        Delivered, or DeliveryFailed with the reason code; never a note or the Resolution
  the agent's app           no active delivery; the ended one is in the history
```

The last two needed no code. The customer's status is worked out from the delivery, and the agent's app reads the same
delivery row, whoever changed it.

## 3. File-by-file breakdown

### Domain

- **`Aggregates/DeliveryManagement/Delivery.cs`**: `MarkDeliveredForAgent`, a second way to `Delivered`. It is
  `internal`, like `FailAssigned`, because whoever calls it must also free the agent, and only the domain service does
  both. `Resolve` is `public`: it concerns one aggregate and no agent, so a handler may call it directly.
- **`Aggregates/DeliveryManagement/ResolutionOutcome.cs`** (new): the four outcomes. It sits beside `DeliveryStatus`,
  not with the reason codes, because it answers another question: not why it failed, but how it was settled.
- **`DomainServices/DeliveryManagement/DeliveryAssignmentDomainService.cs`**: `CompleteDeliveryForAgent`. Ending a
  delivery touches a delivery and a user, which is what this service is for. Its shared check now asks about the
  delivery first.
- **`DomainServices/StuckOrders/`**: `StuckOrderFacts.ResolvedAt`, and one condition in `StuckOrderDomainService`.
- **`Aggregates/RecordEntries/RecordAction.cs`**: three actions at the end, 16 to 18, because the numbers are stored.
  **`RecordEntry.cs`**: the first two join the actions that need a note.
- **`Common/Guard.cs`**: `OptionalNote` (trim, blank is none, not too long). `RecordEntry` and
  **`RestaurantOperations/FulfillmentReasons.cs`** each had this rule written out. `Resolve` would have been the third
  copy, so now all three ask Guard.
- **`Exceptions/DeliveryNotFailedException.cs`, `DeliveryAlreadyResolvedException.cs`** (new): two refusals that did not
  exist yet.

### Application

- **`DeliveryAgents/EndDeliveryForAgent/`** (new): one handler for both endings. Everything except one call is the same:
  the note, the loading, the entry, the save. The command has two cases, so that only a failure has a reason code.
- **`AdminOrders/ResolveDeliveryHandler.cs`** (new): beside the other things that only an Admin does with an order.
- **`AdminOrders/AdminOrderDetails.cs`**: the Resolution on one order.
- **`Common/Results/ApplicationErrorCodes.cs`, `DomainExceptionMapper.cs`**: both new refusals are a `409`.
- **`DependencyInjection.cs`**: the two handlers. **`GetDeliveryHistoryHandler.cs`**: only a comment, which said that
  the agent reported the reason.

### Infrastructure

- **`Persistence/Configurations/DeliveryConfiguration.cs`** and the migration **`AddDeliveryResolution`**: three
  nullable columns on `Deliveries`, and two check constraints: the outcome is a known one, and a Resolution is whole and
  belongs to a failure, or there is none. Old rows need no change.
- **`Persistence/Queries/AdminOrderQueries.cs`**: reads the Resolution for an order's details, and leaves settled
  failures out of the search for Stuck Orders.

### API

- **`Controllers/OrdersController.cs`** and six small records in **`Contracts/Orders/`**: the three routes. The Admin's
  id comes from the token. The controller's comment now says that an Admin also acts for an agent.
- **`Contracts/Orders/OrderDetailsResponse.cs`**: `resolution`, null until there is one.
- **`Program.cs`**: the two new notes are "required and not null" in the contract, as the suspension's note was already.
- **`openapi/admin-api.json`**: regenerated; only additions. The other three contracts did not change.

### Docs

- **`docs/delivery/delivery-business-rules.md`**: BR-DEL-008 and 018 revised, BR-DEL-009 made exact; BR-DEL-023 and 024
  are new.
- **`docs/fulfillment/fulfillment-business-rules.md`**: when a failure leaves the Stuck Orders, and who may report one.
- **`specs/014-admin-operations/design.md`**: three points marked "Added by T5b", and a note on Handling.
- **This walkthrough.**

### Tests

- **`Domain.Tests/DeliveryManagement/DeliveryDeliverForAgentTests.cs`** (new): from which states an Admin may deliver,
  and that the agent's own completion is as strict as it was.
- **`Domain.Tests/DeliveryManagement/DeliveryResolutionTests.cs`** (new): every status, every outcome, and that nothing
  replaces the first Resolution.
- **`Domain.Tests/StuckOrders/StuckOrderDomainServiceTests.cs`**: a settled failure has no problem.
- **`Admin.API.Tests/EndDeliveryForAgentTests.cs`** and **`ResolutionTests.cs`** (new): what the three routes accept and
  refuse, with the customer's status, the agent, the Record and the Stuck Orders after each. The races and the deleted
  agent have their own classes.
- **`Admin.API.Tests/EndDeliveryRaceTests.cs`** (new): something changes between the read and the write.
- **`Admin.API.Tests/RecordAtomicityTests.cs`**: an action whose entry can't be saved doesn't happen.
- **`Admin.API.Tests/DeletedOrderTests.cs`**: a deleted agent's delivery can't be ended, as it can't be released. One
  that is already over says that instead.
- **`Admin.API.Tests/OrderDetailsTests.cs`**: compares a whole order, so it now expects `resolution: null`.
- **`Admin.API.Tests/Infrastructure/OrderArrangements.cs`**: `OrderWithAgentAsync`, an order whose agent has got as far
  as the test needs. The restaurant takes its own steps, so no Admin is in the Record before the test starts.
- **`Admin.API.Tests/Infrastructure/Answers.cs`** (new): how a test checks an answer, a refusal or a lost race. T5a's
  tests had these checks and this ticket had copied them. `AdminAsync` moved to `RecordArrangements` for the same
  reason, so `HandlingTests`, `HandlingRaceTests`, `SendAgentTests` and `SendAgentRaceTests` changed too; no assertion
  did.
- **`Infrastructure.Tests/Persistence/ConstraintPersistenceTests.cs`**: the database refuses half a Resolution.
- **`Delivery.API.Tests/EndedForAgentTests.cs`** (new): what the agent's app finds after an Admin ended the delivery.
- **`Infrastructure.Tests/Persistence/DeliveryOperationalMigrationTests.cs`**: see "An old test and a new column" below.
- **`DeliveryFailTests`, `FailEndpointTests`, `GetDeliveryHistoryHandlerTests`**: only comments that stated the old
  rule.

## 4. Tricky concepts and decisions

**A rule about what, and a rule about who.** BR-DEL-018 held two rules in one sentence. *What*: a delivery fails only
after pickup, with a code for a failure. *Who*: the assigned agent. Only the second changed, so `FailDelivery` in the
domain has no new line. The Admin's handler looks up the agent who holds the delivery and passes that agent to the same
method. The audit of who pressed the button is in the Record, not in the delivery.

**No existing test said that an Admin can't.** The ticket expected tests of the old rule to be replaced. There were
none: the tests covered what an agent can do, and that is still true, so they stay. Only the headers that stated the old
wording changed, in the red commit that names the rule.

**Delivered from `PickedUp`.** An agent reports "picked up", "out for delivery", "delivered". If the phone dies after
the first, the delivery is `PickedUp` while the customer is eating. There were three ways to handle it:

| Choice | Problem |
|---|---|
| Refuse until it is `OutForDelivery` | Nobody can ever report that step, so the Admin could only record a false failure |
| Set the missing step's time to now | The time is invented, and later figures would use it |
| Allow it and leave the time empty | None; `outForDeliveryAt` was already nullable |

It is a separate method, and not a flag on `MarkDelivered`, so the agent's own rule is still one line that can be read
alone. A test holds that the agent's completion still needs `OutForDelivery`.

**Ask about the delivery before the agent.** A delivery that is over keeps its agent's id, and that agent is `Available`
again. The shared check of completing, failing, releasing and cancelling first asked whether the agent was `Busy`, so it
answered `AgentNotAvailableException`. Before this ticket only a cancelled order could end a delivery without its agent.
Now an Admin can end one on the road, while the agent's app still shows the buttons. The app knows
`DeliveryTerminalStateException` and loads the truth; on the other code it kept the form open to try again. The status
stays `409`. T5a's review found the same mistake in `SendAgent`.

The review of this ticket found it once more, one layer up. The Admin's handler loaded the agent before the domain could
ask about the delivery, so for an agent deleted since, an Admin with an old screen got `404 UserNotFound`. The handler
now asks `IsTerminal()` as soon as it has the delivery. The domain service still asks too, because the agent's own
routes don't go through this handler.

There is a worse version of it. The agent may already carry another order, and so be `Busy` again. Then the first
question says yes, and only the check on the delivery stops the Admin from freeing an agent who is on the road.
`An_agent_who_carries_another_order_by_now_keeps_it` holds that.

**The note is checked before anything is read.** A request without a note is wrong whatever the order is, so an unknown
order gets the same `400`. The rule itself is in `RecordEntry`, in the list of actions that need a note. Had the handler
checked it, the next handler could forget it. `RecordEntry.ByAdmin` asks the same rule again when the entry is made.

**One `SaveChanges`, and who loses a race.** The delivery, the agent, their availability periods and the entry are one
transaction. Suppose the agent's phone comes back just then:

```text
Admin's request                              Agent's app
reads the delivery, version 9, OutForDelivery
                                             "delivered": version 10, the agent is Available
UPDATE Deliveries ... WHERE version = 9
0 rows → 409, everything rolled back
```

The agent's own word stands, and the Record has no entry for something that didn't happen. The Admin's screen loads
again and shows the order as delivered.

**Freed is not Free.** The agent is `Available` in a new period without a last-seen time, so they aren't counted or
offered until their app asks something (T1, T5a). That needed no code here: the context writes the period whenever the
state changes, and an Admin's action never sets last-seen.

**Why a Resolution is three columns and not a table.** There is at most one per delivery, it never changes, and it is
read with the delivery. Columns on the same row also give the race for free: two Admins who record one at the same
moment change the same row, and its version lets one through. A table would need a unique index for that. A table is
right as soon as a failure may have several.

**The delivery stays `Failed`.** A Resolution says what was done about the failure, not that it didn't happen. A status
such as `Resolved` would change what the customer sees and every figure that counts failures. So the one fact "has a
Resolution" takes the order off the list, and nothing else moves.

**Decide in C#, narrow in SQL.** `StuckOrderDomainService` decides that a settled failure is not stuck. The query also
leaves settled failures out, and that is only for speed: every failure is settled one day, so without it each look at
the list would load all the failures there have ever been. Because both give the same answer, no test fails when the
line in the query is removed (tried). The comment there says why it must stay.

**Handling, without new code.** Every Admin entry about an order is a step on it (T4b). So failing a delivery that was
already late keeps the order in the list with that Admin's name. Failing one that was on time *makes* it a Stuck Order,
and a step counts only if it came after the order became stuck, so the order appears with no name, although that Admin
knows all about it. This is T4b's rule, applied and not changed here. Anyone may take it. A Resolution ends the problem,
so there is nothing left to handle: `409 OrderNotStuck`.

**The entry doesn't hold the outcome.** The Record has a column for reason codes, and a `ResolutionOutcome` is not one.
`FulfillmentReasonCode` is also in the Customer, Delivery and Owner contracts, so adding the outcomes there would have
changed three apps that never see one. The outcome is on the order's details, next to the entry that says who recorded
it.

**An outcome of 99, and half a Resolution.** The JSON reader accepts a number for an enum, also one that doesn't exist,
so `Resolve` checks it. The database holds the same rules, for whatever doesn't go through `Resolve`, such as a script:
a known outcome, and a whole Resolution of a failed delivery or none. The second one matters to the code as well. An
order's details read `ResolvedAt` of every Resolution that has an outcome, and a row with only one of the two would
break that page.

**An old test and a new column.** `Migration_BackfillsExistingDelivery...` goes back to an old migration, and then read
the row with the current `Delivery` class. That class now has columns which the old schema lacks, so the read failed.
The test now reads with SQL the six values it compares, as it already wrote the row with SQL. The expected values are
the same. Any test of an old schema should avoid the current model, because the model moves on.

**Trade-offs not taken.** No way to undo an ending or to edit a Resolution: both are decided by the design, and the
Record should show what people did, including mistakes. No message to the agent or the customer: their apps poll. No
refund or second trip: there are no payments, and an order has one delivery.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin): an Admin fails a delivery for an agent who can't` | Red: the route does not exist. Names BR-DEL-018 |
| `feat(admin): fail a delivery on behalf of its agent` | The failure, its refusals, its entry |
| `test(admin): an Admin marks a delivery delivered for its agent` | Red: neither the method nor the route exists |
| `feat(admin): mark a delivery delivered on behalf of its agent` | The second ending, with the same handler |
| `test(delivery): a delivery that is over says so to whoever acts on it` | Red: the refusal blames the agent |
| `fix(domain): say a delivery is over before saying anything about its agent` | The delivery is asked first |
| `test(domain): one Resolution settles a failed delivery` | Red: `Resolve` does not exist |
| `feat(domain): settle a delivery failure with a Resolution` | The rule, and its columns |
| `test(admin): an Admin records how a delivery failure was settled` | Red: the route does not exist |
| `feat(admin): record a Resolution and show it on the order` | The route, the details, the Stuck Orders |
| `test(admin): prove the races, atomicity and deleted agent of ending a delivery` | Coverage only: see below |
| `chore(contract): add ending a delivery and the Resolution to the Admin contract` | Only additions |
| `test(admin): an order's details have no resolution until there is one` | The whole response is compared again |
| `style(admin): keep the lines of ending a delivery within 120 columns` | No behaviour |
| `test(infrastructure): read the backfilled delivery with SQL in the old schema` | The same six values |
| `style(admin): remove a trailing space` | No behaviour |
| `docs(delivery)` | The rules and the three points of the design |
| `docs(learning)` | This walkthrough |
| `test(admin): a delivery that is over says so, also when its agent was deleted` | Red: `404 UserNotFound` |
| `fix(admin): ask whether the delivery is over before looking for its agent` | The delivery is asked first here too |
| `refactor(domain): keep the rule for a note in one place` | The same tests, one copy |
| `docs(admin): say that an Admin also acts for a Delivery Agent` | No behaviour |
| `refactor(tests): share how the Admin tests check an answer` | The same tests, fewer copies |
| `test(infrastructure): the database refuses half a Resolution` | Red: a delivered delivery with one is stored |
| `fix(infrastructure): store a whole Resolution of a failure or none` | The constraint, in the same migration |
| `test(delivery): setting out with a delivery that is over says so too` | Coverage only: see below |
| `docs(learning): add the review findings` | This walkthrough and the rules again |

Three commits don't follow the rule "red first" to the letter:

- `feat(admin): fail a delivery on behalf of its agent` also corrects three tests of the red commit before it. They sent
  their body as JSON inside a JSON string, which the new route refused as unreadable.
- `test(admin): an order's details have no resolution...` and `test(infrastructure)...` came after the code that made
  them fail. Both were found by running the whole test project, and neither changes a rule.

**Mutations**, for tests that passed at once:

| Broken on purpose | Tests that fail |
|---|---|
| `UnitOfWork` lets the last write win | All three of `EndDeliveryRaceTests` |
| The action is saved before its entry, in both handlers | The `fail-delivery`, `deliver` and `resolution` cases of `RecordAtomicityTests` |
| The handler doesn't check that the agent was found | Both cases of `A_deleted_agents_delivery_cannot_be_ended` |
| The shared check asks about the agent before the delivery | Both cases of `EndedForAgentTests` |
| Nothing asks whether the delivery is over | Both cases of `An_agent_who_carries_another_order_by_now_keeps_it` |
| The agent's own completion is allowed from `PickedUp` | `The_agents_own_completion_still_needs_them_out_for_delivery` |
| Setting out doesn't ask whether the delivery is over | Both cases of `EndedForAgentTests` |

## 6. Self-check questions

1. BR-DEL-018 changed, but `Delivery.FailAssigned` did not. Which half of the rule is in that method, and where is the
   other half now?
2. An agent delivered order 36 and has claimed order 40. An Admin with an old screen marks order 36 as failed. Which
   check refuses it, and what would happen to order 40's agent without that check?
3. Two Admins record a Resolution in the same second. Both read the delivery without one. Why can't both be saved, and
   what does the second one get?
4. Why does a failure that an Admin reports in time appear in the Stuck Orders without that Admin's name, while one
   reported after 45 minutes has it?
5. If you remove the condition on `ResolvedAt` from `AdminOrderQueries`, no test fails. Why is it there, and why is it
   not the place where the rule lives?
