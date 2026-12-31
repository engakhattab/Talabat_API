# P8-T5a: Send an agent

Issue: [#120](https://github.com/engakhattab/Talabat_API/issues/120). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), section "Acting for others".
Builds on [P8-T1](P8-T1-technical-walkthrough.md) (last seen) and [P8-T4b](P8-T4b-technical-walkthrough.md) (Handling).

## 1. Domain and business intent

Until now a **Delivery Agent** always chose a delivery (a **Claim**). When nobody claims one, or the agent who did never
arrives, an **Admin** could only release it and hope. Now the Admin can **Send** an agent:

- `GET /api/agents` lists the approved agents; `?free=true` is the choice for sending.
- `POST /api/orders/{id}/send-agent` gives the delivery to a chosen agent, who isn't asked and can still **Release** it.
- With `releaseAgentId`, the same request releases the agent who holds the delivery. "Release Hassan, send Dalia" is one
  step: if Dalia can't take it, Hassan keeps it.

`CONTEXT.md` has two new terms, **Send** and **Free**.

| Rule | Where it is enforced |
|---|---|
| Only a Free agent can be sent: `Available`, and seen at most 15 minutes ago (BR-DEL-021) | `DeliveryAssignmentDomainService.SendAgent`, `AvailabilityPeriod.IsFreeAt` |
| The first agent keeps the delivery when the second can't take it (BR-DEL-022) | the order of the steps in `SendAgent`, and one `SaveChanges` |
| An Admin never removes an agent they did not know about (BR-DEL-022) | `SendAgentHandler`, with `Delivery.AssignAgent` |
| The chosen agent becomes Busy first: the send is refused | `RowVersion` of the agent, and the index on active deliveries |
| Every send and release is in the **Record** (ADR-0003) | `SendAgentHandler` |
| The Admin is then **Handling** a **Stuck Order** (T4b) | nothing new: it is read from the Record |

## 2. Layer-by-layer flow

```text
POST /api/orders/36/send-agent   { "agentId": <Dalia>, "releaseAgentId": <Hassan> }
  OrdersController → SendAgentHandler
      delivery of the order                       none        → 404 DeliveryNotFound
      Dalia                                       unknown     → 404 UserNotFound
      Hassan, only if they hold the delivery now
      Dalia's open availability period
      DeliveryAssignmentDomainService.SendAgent
          the delivery is not over                over        → 409 DeliveryTerminalStateException
          Dalia is Available                      no          → 409 AgentNotAvailableException
          Dalia is Free                           no          → 409 AgentNotSeenRecently
          release Hassan                          picked up   → 409 InvalidDeliveryStatusTransitionException
          assign Dalia                            still held  → 409 DeliveryAlreadyAssignedException
      Record: DeliveryReleased (Hassan), AgentSent (Dalia)
      one SaveChanges                             a row changed since → 409 ConcurrencyConflict
          TalabatDbContext also ends and starts both agents' availability periods (T1)

GET /api/agents?free=true
  AgentsController → BrowseAgentsHandler → AdminAgentQueries
      FreeAgents       the open Available periods; the domain says which agents are Free
      two statements   the total, then the page: last seen first, not seen since their state changed last

The agent's side: GET /api/agent/deliveries/active and POST .../release work as after a claim. Nothing changed there.
```

## 3. File-by-file breakdown

### Domain

- **`DomainServices/DeliveryManagement/DeliveryAssignmentDomainService.cs`**: `SendAgent`. It touches a delivery and up
  to two users, so it belongs to no single aggregate; that is what this service is for. It is built from
  `ReleaseDelivery` and `Assign`. Only the check for `Available` is written again, because here it must come before the
  release.
- **`Aggregates/Users/AvailabilityPeriod.cs`**: only its comment, which still said that a period decides what is counted
  and nothing else.
- **`Exceptions/AgentNotSeenRecentlyException.cs`** (new): the one refusal that did not exist yet.
- **`Aggregates/RecordEntries/RecordAction.cs`**: `AgentSent`, at the end, because the numbers are stored.
- **`Interfaces/IUserRepository.cs`**: reads an agent's open availability period. "ReadOnly" is in the name because no
  use case may change a period (ADR-0004).

### Application

- **`DeliveryAgents/SendAgent/`** (new): `SendAgentCommand`, `SendAgentHandler`, `SentAgent`. The handler loads, asks
  the domain, writes the Record and saves. It sits beside `AssignDelivery` and `ProgressRelease`, the two it combines.
- **`AdminAgents/`** (new): `IAdminAgentQueries`, `BrowseAgentsHandler`, `AdminAgentSummary`. The read side has an
  interface here and its SQL in Infrastructure, like the lists of orders and of the Record.
- **`Common/Results/ApplicationErrorCodes.cs`, `DomainExceptionMapper.cs`**: `AgentNotSeenRecently` is a `409`.
- **`DependencyInjection.cs`**: the two handlers.

### Infrastructure

- **`Persistence/Queries/FreeAgents.cs`** (new): who is Free. The code was in `AdminOverviewQueries`; now the count and
  the list both ask here.
- **`Persistence/Queries/AdminAgentQueries.cs`** (new): the list, ordered and paged in SQL.
- **`Persistence/Queries/AdminOverviewQueries.cs`**: uses `FreeAgents`.
- **`Persistence/Repositories/UserRepository.cs`**: the open period.
- **`DependencyInjection.cs`**: the query service. No migration.

### API

- **`Controllers/AgentsController.cs`**, **`Contracts/Agents/AgentResponses.cs`** (new): the list.
- **`Controllers/OrdersController.cs`**, **`Contracts/Orders/SendAgentRequest.cs`**, **`SendAgentResponse.cs`**: the
  action. The Admin's id comes from the token.
- **`openapi/admin-api.json`**: regenerated; only additions. The other three contracts did not change.

### Docs

- **`docs/delivery/delivery-business-rules.md`**: BR-DEL-021 and BR-DEL-022. BR-DEL-017 still said that releases are not
  kept; since T2 they are.
- **`specs/014-admin-operations/design.md`**: two points marked "Added by T5a". **`CONTEXT.md`**: Send, Free.
- **This walkthrough.**

### Tests

- **`Domain.Tests/DeliveryManagement/DeliverySendAgentTests.cs`** (new): the 15 minutes to the tick, which refusal comes
  first, and that a refused replacement changes no object.
- **`Admin.API.Tests/AgentListTests.cs`** (new): who is offered and in what order. Each test has its own database, so it
  can compare whole lists.
- **`Admin.API.Tests/SendAgentTests.cs`** (new): every answer of the route, the Record, Stuck Orders and Handling.
- **`Admin.API.Tests/SendAgentRaceTests.cs`** (new): something changes between the read and the write.
- **`Admin.API.Tests/RecordAtomicityTests.cs`**: a send and a replacement whose entry can't be saved don't happen. The
  compared state now has both agents.
- **`Admin.API.Tests/DeletedOrderTests.cs`**: a deleted agent can't be replaced, as they can't be released.
- **`Admin.API.Tests/Infrastructure/AgentArrangements.cs`** (new): an agent whose app has just asked something. It
  replaces private copies in `OverviewTests` and `RecordTests`. `KitchenStartsPreparingAsync` and `StuckRowAsync`, which
  `HandlingTests` had too, moved to `OrderArrangements` and `OrderPages`.
- **`Delivery.API.Tests/SentAgentTests.cs`** (new): the sent agent finds the delivery in their app and can release it.
- **`Application.Tests/TestDoubles/FakeUserRepository.cs`**: the new method, so that it still implements the interface.

## 4. Tricky concepts and decisions

**Check first, then change.** `SendAgent` could release Hassan and then call `Assign`, which refuses a Dalia who is
offline. The database would still be right, because nothing is saved after an exception. But the objects in memory
would say that Hassan is available, and any later `SaveChanges` in the same request would write it. So both checks of
the chosen agent come before the release. It also answers a strange request well: "release Hassan, send Hassan" is
refused, because Hassan is Busy. With the release first, Hassan would be freed and sent again.

**A delivery that is over comes before both agents.** A cancelled, delivered or failed delivery keeps the id of its
agent, and that agent is `Available` again. The Admin's screen may still show "Hassan has it". Without the first check,
"release Hassan, send Dalia" found Hassan as the holder, and the release refused because Hassan wasn't Busy:
`409 AgentNotAvailableException`. Nothing was damaged, but an Admin reads that as "Dalia isn't available" and tries the
next agent, for an order that ended. The review of this ticket found it. The status code was right; the reason was not,
and an app shows the reason.

**One `SaveChanges` is the transaction.** The delivery, two users and two entries are written by one call, and one call
is one transaction. `ExecuteInTransactionAsync` is needed when a use case saves twice, such as accepting an order, whose
entry needs an id that only the first save creates.

**The race in the ticket.** The Admin reads Dalia as Free. Before the save, Dalia claims another order:

```text
Admin's request                         Dalia's app
reads Dalia, version 7, Available
                                        claims order 40: Dalia is Busy, version 8
UPDATE users ... WHERE version = 7
0 rows → 409, everything rolled back
```

The whole transaction is rolled back, so Hassan is still Busy and still has the delivery. This race has a second guard,
a unique index that allows an agent one active delivery. That is why breaking the version check did not make the test
fail. Another test, in which Dalia goes offline instead, depends on the version alone.

**Two facts, two rows.** Whether Dalia is `Available` is in the user row, and when Dalia was last seen is in the
availability period. A poll must never make a claim fail (T1), so being seen does not change the user row. The handler
reads the user first and the period second. If the state changes after the first read, either the period that is read is
no longer an `Available` one and refuses the agent, or the version has changed and the save is refused. If only the
last-seen time changes, it can only be later, which is no reason to refuse.

**Freed is not Free.** Hassan is `Available` again after the replacement, but isn't offered to any Admin: the new period
has no last-seen time. An Admin's action is not the agent being seen. If Hassan's app is open it asks within 20 seconds,
and Hassan is in the list again. If the phone is dead, which may be the reason for the replacement, Hassan stays out.

**`lastSeenAt` belongs to the present state.** It is the time in the *open* period, so it is null just after a change of
state. The latest time over all periods would look friendlier, but it could show "seen 2 minutes ago" beside an agent
who is refused as not seen. The field shows exactly what the rule uses.

**Naming the agent to release.** A flag such as `replace: true` would mean "whoever has it". Suppose the screen says
that Hassan has the delivery, but Hassan gave it back and Omar has claimed it since. Omar would lose it, and the Admin
would not even know. With a name the request says what the Admin saw. There are three cases, and the handler needs one
`if` for them:

| The Admin named | Who holds it now | Answer |
|---|---|---|
| Hassan | Hassan | released, and Dalia is sent |
| Hassan | nobody, Hassan gave it back | Dalia is sent; no release by the Admin in the Record |
| nobody, or Hassan | Omar | `409`; `Assign` refuses a delivery that is held |

A take-over in T4b uses the same idea.

**One rule stays in the handler.** The domain refuses to release someone who doesn't hold the delivery, and to assign a
delivery that is held. That only the *named* holder is released is the handler's `if`: it compares what the Admin saw
with what was read, and loads no agent who needs no release. The domain can't notice a mistake there, so two tests do
(the mutation "whoever holds the delivery is released").

**Two entries, not one.** A single `AgentReplaced` entry would need two people, and an entry has one. More important,
Stuck Orders reads the last Release of an order from the `DeliveryReleased` entries (T4a). A new action for the same
fact would have to be added there, and the next one too. Both entries have the same time, so their ids give the order:
the release comes before the send.

**Handling came for free, with one surprise.** T4b said that every Admin entry about an order is a step on it, so a send
puts the Admin's name on a Stuck Order without new code. But most sends *end* the problem: food that had no agent has
one now, so the order leaves the list and there is nothing left to be Handling. The name can be seen only when the order
is stuck for another reason, such as a slow kitchen. If the second agent doesn't arrive either, the order comes back 15
minutes after the send, without the old name.

**The list and the send can disagree, and that is right.** The list is a picture of one moment. Only the send decides,
and it asks the same domain method again. The count in Tonight's counts and the length of the list can't disagree,
because both come from `FreeAgents`.

**A contract that says required.** `agentId` is a plain `int`, which JSON would quietly fill with 0. `[JsonRequired]`
makes a body without it a `400`, and the generator then marks it as required. `releaseAgentId` has the default `null`,
which is what makes the generator call it optional. The older requests have no such default, so the contract lists their
optional fields as required but nullable, for example `takeOverFromId`. Sending null there works; it is only less exact.

**One schema for all.** The contract has one `VehicleType` schema, shared by every response. When the new row could not
be null, the generator dropped null from the shared schema, and so also from the applications' response. The column can
be null, so the row now says so.

**Trade-offs not taken.** No note on a send. The design ("Notes") makes one optional for every action without a rule of
its own, but the ticket doesn't list it, and accepting, starting, marking ready and releasing have none yet either. It is
better added to all of them at once, and an optional field breaks nobody. No "Khaled is free in 5 minutes" and no
distances from board 41: those need Phases 15 and 17. No message to the agent: their app polls, and the active delivery
appears by itself.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(domain): an Admin sends only an agent who can take the order` | Red: `SendAgent` does not exist |
| `feat(domain): send an agent, or swap one for another, in one step` | The rule, in Domain |
| `test(admin): the list of agents, which is also the choice for sending` | Red: the route is `404` |
| `feat(admin): list the agents, and offer only those who can be sent` | The list, and one place that says who is Free |
| `test(admin): an Admin sends an agent to a delivery nobody has claimed` | Red: the route does not exist |
| `feat(admin): send an agent to a delivery nobody has claimed` | The send, its refusals, its entry |
| `test(admin): release one agent and send another in one step` | Red: `releaseAgentId` is ignored |
| `feat(admin): swap the agent on a delivery in one transaction` | The replacement |
| `test(admin): prove the send's races, atomicity and the agent's view` | Coverage only: see below |
| `fix(admin): keep vehicleType nullable on an agent's row` | The shared schema is as it was |
| `chore(contract): add the agents and send-agent to the Admin contract` | Only additions |
| `test(admin): pin what the review of the send found untested` | Coverage only: see below |
| `docs(delivery)` | The rules, the terms and the two points of the design |
| `docs(learning)` | This walkthrough |
| `test(admin): a send to a delivery that is over says so` | Red: the refusal blames an agent |
| `fix(domain): refuse a send to a finished delivery before looking at the agents` | The delivery is asked first |
| `refactor(tests): share the arrangements the send copied` | The same tests, fewer copies |
| `docs(admin): correct what the comments say about periods and the Record` | No behaviour |
| `docs(learning): add the review findings` | This walkthrough again |

Two commits don't follow the rule "red first" to the letter:

- `feat(admin): send an agent to a delivery nobody has claimed` also corrects a clock time in a test of the red commit
  before it: 15:00 is still inside the 15 minutes for an agent seen at minute 1, so the test had to say 16:00.
- `fix(admin): keep vehicleType nullable on an agent's row` has no red test of its own. The generated contract showed the
  mistake, and the parity test against the committed contract holds it since.

**Mutations**, for tests that passed at once:

| Broken on purpose | Tests that fail |
|---|---|
| The release is saved on its own, before the send | The replacement's atomicity case; the race in which the chosen agent claims another order; the busy, not seen, offline and suspended replacements; `An_agent_cannot_replace_themselves` |
| `UnitOfWork` lets the last write win | `When_someone_claims_the_delivery_first_...`, both cases of `When_the_agent_being_replaced_moves_first_...`, `When_the_chosen_agent_goes_offline_first_...` |
| Whoever holds the delivery is released, named or not | Both cases of `A_delivery_someone_holds_is_not_taken_without_naming_them` |
| The named agent is released though they no longer hold it | `A_delivery_the_named_holder_already_gave_back_is_simply_sent`; the named-someone-else case above |
| The holder is released before the chosen agent is checked | `An_agent_cannot_replace_themselves`; both cases of the Domain's `A_refused_replacement_changes_nothing` |
| The action is saved before its entry in the Record | The atomicity cases of the send and of the replacement |
| The agent who is sent isn't made `Busy` | The send and replacement tests; `SentAgentTests` on the Delivery host |
| The send is recorded before the release | `Replacing_an_agent_frees_them_and_assigns_the_other_in_one_step` |
| A delivery keeps the first agent's claim time | `Replacing_an_agent_who_has_not_arrived_...` |
| The check for a holder who can't be loaded is gone | `A_deleted_agent_cannot_be_replaced` |

With "last write wins", the race in which the chosen agent claims another order still passes: the unique index on an
agent's active delivery refuses it too. Going offline has no such index behind it, which is why it has its own test.

## 6. Self-check questions

1. Why does `SendAgent` check the second agent before it releases the first, although nothing is saved when it throws?
2. Dalia goes offline between the read and the save. Which row, and which column, makes the send fail? Why would the
   unique index on active deliveries not help here?
3. Hassan was replaced one minute ago and is `Available`. Why isn't Hassan in `GET /api/agents?free=true`, and what
   brings them back?
4. An Admin's screen is two minutes old and still shows Hassan on the order. Omar has claimed it since. What does
   "release Hassan, send Dalia" answer, and what would `replace: true` have done?
5. An Admin sends an agent to ready food that nobody claimed. Whose name does the list of Stuck Orders show afterwards?
6. An order was cancelled while the Admin's screen was open. Why does `SendAgent` ask about the delivery before it asks
   about either agent?
