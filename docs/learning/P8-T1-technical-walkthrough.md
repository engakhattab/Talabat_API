# P8-T1: Availability log and last seen

Issue: [#106](https://github.com/engakhattab/Talabat_API/issues/106) (part of
[#105](https://github.com/engakhattab/Talabat_API/issues/105)). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), section "Availability log". Decision:
[ADR-0004](../adr/0004-availability-as-periods.md).

## 1. Domain and business intent

The Admin will see a chart of orders against the agents who could deliver them (P8-T11a). For that we must know who could
work at 21:00 last Tuesday. Until now the database knew only each **Delivery Agent**'s **Availability** *now*. The past
was overwritten, and can't be worked out later. So this ticket comes first in Phase 8: every day without it is lost.

An **availability period** is one stretch of time an agent spent in one state (`Offline`, `Available`, `Busy`,
`Suspended`). It has a start, a last-seen time and an end. The rules:

| Rule | Where it is enforced |
|---|---|
| Every change of state ends one period and starts the next, in the same transaction | `TalabatDbContext.SaveChanges` |
| An agent has at most one open period | Unique index on the agent, only for rows without an end |
| Any request of an approved agent sets the last-seen time, at most once a minute | `AgentLastSeenFilter`, `AgentLastSeenRecorder` |
| `Available` and away for more than 15 minutes: the old period ends when the agent was last seen, and a new one starts now | `AvailabilityPeriod.WasLeftBefore` |
| Counted time: all of `Busy`; `Available` up to last seen; everything else nothing | `AvailabilityPeriod.GetCountedTime` |
| Deactivating an `Available` agent takes them `Offline` | `User.Deactivate` |
| An agent from before this change gets a first period | The migration |

Why "last seen" at all? An agent can close the app without going offline. Their state stays `Available`, and without a
last-seen time they would count all night. `Busy` has no such rule: an agent on the road has a locked screen, and the
delivery itself shows they are working.

**One rule the design left open.** After an Admin frees an agent, the new `Available` period has no last-seen time,
because an Admin's action is not the agent being seen. If that agent opens the app the next morning, from when do the 15
minutes run? This ticket decided: from the period's start, and the old period then ends at its start. Otherwise the
morning's request would mark the whole night as worked. The design now says so.

No API contract changes. The Delivery app needs no change either: its normal polling is the signal.

## 2. Layer-by-layer flow

**Writing a state change** (a claim, going online, an Admin's release, an approval, a suspension, a deactivation):

```text
any use case ─► User.GoOnline() / MarkBusy() / Deactivate() ...        Domain decides the state
             ─► UnitOfWork ─► TalabatDbContext.SaveChangesAsync        Infrastructure
                  1. which tracked agents have a written state?        none ⇒ a normal save
                  2. open a transaction, unless the use case has one
                  3. base.SaveChanges: UPDATE AspNetUsers              checks RowVersion, locks the user row
                  4. AvailabilityLog.ChangeState: end the open period, start the next
                  5. commit, and only then accept the tracked changes
```

**Seeing an agent** (any request to the Delivery API):

```text
GET /api/agent/deliveries/pending
  authorization ─► AgentLastSeenFilter
                     └─ AgentLastSeenRecorder.RecordAsync(agentId)
                          read the open period (no tracking)
                          WasLeftBefore(now)?     ⇒ StartAgain: lock the user row, end the old period, start a new one
                          IsDueForSighting(now)?  ⇒ UPDATE LastSeenAt of that one period
                          otherwise               ⇒ nothing is written
                 ─► the action itself
                 ─► not a GET? record once more: the action may have started a new period
```

**Reading** comes later. P8-T4a uses the last-seen time to say who is free, and P8-T11a sums `GetCountedTime` for each
hour. The rule lives in the domain, so both will use the same one.

## 3. File-by-file breakdown

### Domain

- **`Aggregates/Users/AvailabilityPeriod.cs`** (new): the period and its three questions: was the agent away too long, is
  a sighting worth writing, how much of an hour counts. They are business rules with many combinations, so they are plain
  methods without a database. EF Core uses the private constructor, as for every other persisted type.
  It isn't part of the `User` aggregate: loading thousands of old periods to claim an order
  makes no sense, and no rule of `User` needs them. Nothing outside the persistence layer creates or changes a period.
- **`Aggregates/Users/User.cs`**: `Deactivate` takes an `Available` agent `Offline`. This is an invariant of the
  aggregate (a closed account can't be available for work), so it lives there and not in the service that calls it. A
  suspension stays, because activating the account again must not lift it. A `Busy` agent keeps their delivery; refusing
  to deactivate them comes in P8-T6.

### Application

- **`Abstractions/IAgentLastSeenRecorder.cs`** (new): the port the Delivery host calls. The host may not know EF Core, so
  it depends on this interface and Infrastructure implements it.

### Infrastructure

- **`Persistence/TalabatDbContext.cs`**: both `SaveChanges` methods write the periods. ADR-0004 explains why here and
  not in the use cases: at least eight of them change a state, and one that forgot would leave a gap nobody can repair.
  An interceptor would do the same work, but a host could forget to register it. The context also takes the clock now,
  as an optional parameter, because `dotnet ef` builds the context without a host.
- **`Persistence/AvailabilityLog.cs`** (new): the two SQL statements. See section 4 for why they are SQL.
- **`Persistence/AgentLastSeenRecorder.cs`** (new): reads the open period, asks the domain what to do, and does it.
- **`Persistence/Configurations/AvailabilityPeriodConfiguration.cs`** (new): the table, a check on the state's values,
  the foreign key without cascade (history must not vanish with a user) and the filtered unique index.
- **`Persistence/Migrations/20261230165613_AddAvailabilityPeriods.cs`** (new, with its designer file and the model
  snapshot): creates the table and opens one period per approved agent in their current state. Those periods start at the
  migration, because nobody knows since when the state holds.
- **`DependencyInjection.cs`**: registers the recorder.

### API (Talabat.Delivery.API)

- **`Filters/AgentLastSeenFilter.cs`** (new) and **`Program.cs`**: one global filter, so a new endpoint can't forget it.
  It runs first of all action filters, so a request refused for a bad body still counts as being seen.

### Tests

- **`tests/Talabat.Domain.Tests/AvailabilityPeriodTests.cs`** (new): counted time, 14 cases, with expected minutes
  worked out by hand.
- **`tests/Talabat.Delivery.API.Tests`**: `AvailabilityLogTests` (state changes through the API), `AgentLastSeenTests`
  (last seen and the 15 minutes) and `ClaimAndPollRaceTests` (a claim and a poll at the same time), all new and all on
  SQL Server.
  - `Infrastructure/SaveGate.cs` stops a save at a chosen moment, so a race happens in the same order every time.
  - `Infrastructure/LostSightings.cs` collects the filter's warnings. Section 4 explains why the tests need it.
  - `Infrastructure/AvailabilityArrangements.cs` holds the shared arrangements, and `CustomWebApplicationFactory.cs` and
    the project file wire in the clock, the gate and the warnings.
- **`tests/Shared/TestClock.cs`** (new): a clock a test can set, so no test waits 15 minutes.
- **`tests/Shared/StoredPeriod.cs`** (new): reads the stored periods for the Admin and the Delivery tests.
- **`tests/Talabat.Admin.API.Tests`**: `AgentAvailabilityTests` (new: approve, suspend, reactivate, reject) and one test
  in `AgentReleaseTests` (an Admin's release starts a period in which nobody was seen).
- **`tests/Talabat.Application.Tests/Domain/Users/UserAccountStateTests.cs`**: what `Deactivate` does in each state.
- **`tests/Talabat.Infrastructure.Tests`**: `AvailabilityPeriodPersistenceTests` (new: the unique index, and two agents
  who don't wait for each other), `AvailabilityPeriodsMigrationTests` (new: the migration on a database that already has
  agents) and three tests in `UserCapabilityServiceTests` (deactivation is saved whole or not at all).

### Documents

- **`ROADMAP.md`** and **`specs/014-admin-operations/design.md`**: the ticket tables show the approved breakdown with its
  issues (T4, T5 and T11 are split in two), and the design has the rule from section 1.
- **`CONTEXT.md`**: the new term **Availability Period**.

## 4. Tricky concepts and decisions

**A poll must never make a claim fail.** `User` has a `RowVersion`: a claim reads the user, and its UPDATE succeeds only
if the version is still the same. That protects an agent from claiming two orders. If a poll wrote `LastSeenAt` on the
user row, SQL Server would raise the version, and a claim that had already read the user would fail with
`409 ConcurrencyConflict`. The app polls every 10 to 20 seconds, so this would really happen. So last-seen is stored on the
period, and no poll writes the user row.

**Locks must be taken in one order.** A claim locks the user row and then the period. If a poll locked the period first and
then asked for the user row, each would wait for the other: a *deadlock*, and SQL Server kills one of them. `StartAgain`
therefore locks the user row first, with `UPDLOCK`. That takes the lock without changing the row, so the version stays.

**Why SQL and not tracked entities?** The period must be written *after* the user row, because that write checks the
version and takes the lock. EF Core chooses the order of its own writes, and we can't rely on it. Raw SQL inside the save
gives us the order. `FormattableString` keeps the values as parameters, so there is no SQL injection.

**Why the index hint?** On a small table SQL Server prefers to read every row, also the rows another agent's claim has
locked. Two agents who claim at the same moment would then wait for each other. The hint keeps each statement on one
agent's rows. The cost: the name is written in the SQL as well as in the mapping, because an interpolated value becomes a
parameter and a hint can't be one. Renaming only one of them breaks every save of an agent, so the tests fail at once.

**The guard in `StartAgain`.** Two polls can arrive together after a long absence. Both read the same old period, and both
want to start a new one. The statement ends the period only if it is still the one that was read, with the same last-seen
time, and inserts only if it ended something. The second poll does nothing. An ordinary sighting has the same guard. The
first version didn't, and the review found it: two polls together moved the time twice within a minute. The
once-a-minute test sent one poll after another, so it couldn't see that.

**A failed sighting never fails the request.** The log is for figures. An agent must not lose a claim because a statistic
couldn't be written. The filter logs a warning and goes on. This had a price in the tests: when I removed the
`UPDLOCK`, every race test still passed. The deadlock happened, but SQL Server killed the poll and the filter hid it. The
tests now also check that no sighting was lost, and then they catch it. A test that can't fail proves nothing.

**The filter records twice.** Before the action, because the request may be about to end the current period, and the agent
was there in it. After the action, because it may have started a new one: without that, "go online" would leave a period in
which nobody was seen. A GET never changes a state, so it records once.

**`AcceptAllChanges` comes last.** Normally EF Core marks everything as saved right after its own SQL. If the period then
failed, the transaction would roll back while the context believed the user was saved. So the context saves with
`acceptAllChangesOnSuccess: false` and accepts after the commit.

**Trade-offs not taken.** Domain events with an outbox would also fit, but they arrive in Phase 11. Middleware instead of a
filter would run its second half after the response has started, so the agent's next request could overtake it. A lock
hint `XLOCK` was in the first version; 15 seconds of concurrent reads and writes gave no deadlock with it and none
without it, so it is gone.

**Known limits.** Two hosts' clocks can differ. A sighting can then be a moment before its period's start or after its end,
and the counted time is wrong by that difference. For a chart per hour that is fine. An `Available`
agent whose phone stays locked for more than 15 minutes isn't counted (accepted in the design). Soft-deleting a user doesn't change their state; no route does that today.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(availability): specify the log of a Delivery Agent's states` | Red: there is no table |
| `feat(availability): keep every state of a Delivery Agent as a period` | Each change ends one period and starts one |
| `test(availability): specify when an agent was last seen` | Red: 14 of 15 cases; the 15th guards the user row |
| `feat(delivery): note when an agent was last seen from their normal requests` | Last seen, once a minute, 15 minutes |
| `test(delivery): prove that a poll never makes a claim fail` | The races; green at once, so proved with mutations. It also removes `XLOCK` from the SQL |
| `test(availability): specify how much of a period counts` | Red: the method is a stub |
| `feat(availability): count the time an agent could work` | The counting rule |
| `test(users): specify what deactivating an available agent does` | Red: the agent stays Available |
| `fix(users): take an available agent offline when they are deactivated` | State and period change together |
| `test(persistence): specify the first period of today's agents` | Red: the migration only creates the table |
| `feat(persistence): open a period for every approved agent in the migration` | Existing agents are in the log |
| `docs(roadmap): show the approved Phase 8 tickets and their issues` | Documents only |
| `refactor(tests): read stored availability periods in one place` | Review: one reader instead of three |
| `test(delivery): two polls together move the last-seen time once` | Red: the time moves twice |
| `fix(delivery): move the last-seen time once for polls that arrive together` | The guard, and the other review findings |

**Mutations.** Tests that pass at once may prove nothing, so each protection against a race or a half-saved change was
broken on purpose in a copy of the repository:

| Broken on purpose | Tests that fail |
|---|---|
| No lock on the user row in `StartAgain` | `A_poll_that_meets_a_claim_being_saved_waits_and_does_not_make_it_fail`, `Polls_that_arrive_together_after_an_absence_start_one_period` |
| No index hint | `One_agents_change_does_not_wait_for_anothers` |
| A sighting writes the user row | `A_poll_between_reading_and_writing_a_claim_does_not_make_it_fail` (both cases), `Being_seen_never_writes_the_user_row` |
| `StartAgain` doesn't check the period it ends | `A_poll_that_meets_a_claim_being_saved_waits_and_does_not_make_it_fail`, `Polls_that_arrive_together_after_an_absence_start_one_period` |
| No transaction in `DeactivateUserAsync` | `DeactivateUserAsync_WhenTheLastWriteFails_KeepsTheAgentActiveAndAvailable` |

## 6. Self-check questions

1. Why is `LastSeenAt` on the period and not on `User`? Give two reasons.
2. An agent goes online at 18:00, is last seen at 18:40, and closes the app without going offline. They open it again at
   09:00. Which periods exist, and how many minutes count?
3. Why does `StartAgain` lock a row of `AspNetUsers` that it never changes?
4. What would go wrong if the use cases wrote the periods themselves?
5. The filter swallows its own errors. Why is that right for the agent, and what did it hide from the tests?
