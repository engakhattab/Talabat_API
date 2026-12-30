# P8-T2: The Record and the first Admin

Issue: [#107](https://github.com/engakhattab/Talabat_API/issues/107) (part of
[#105](https://github.com/engakhattab/Talabat_API/issues/105)). Spec:
[`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md), sections "The Record", "The first
Admin" and "Notes (Q29)". Decision: [ADR-0003](../adr/0003-use-cases-write-the-record.md).

## 1. Domain and business intent

An **Admin** can act on any order and any **Delivery Agent**. Until now nothing said which Admin did it, or when. A
**Release** was worse: it erases the claim from the delivery, so afterwards nothing said the agent ever had the order.

The **Record** is the answer. It is a list of entries: who did what, when, to which order, delivery, restaurant or person,
and why. Entries are only ever added.

| Rule | Where it is enforced |
|---|---|
| An Admin's action leaves one entry with that Admin's id | The use case or the capability service that does the action |
| Every claim and every Release leaves an entry, whoever releases | `AssignDeliveryAgentHandler`, `ReleaseDeliveryHandler` |
| A **Restaurant Owner**'s own step is not recorded | `AdminRecording` |
| The action and its entry are saved together or not at all | One transaction (ADR-0003) |
| Suspending an agent needs a note; a note holds at most 500 characters (Q29) | `RecordEntry.NormalizeNote` |
| The first Admin is made on the server, by the operator, only while no Admin is active | `BootstrapFirstAdminAsync` |
| Applications are approved and rejected through the Admin API only (Q15) | The Identity routes are gone |

Three kinds of **actor** exist: `Admin`, `DeliveryAgent` and `Operator`. The operator is the person at the server's
command line. They have no account, so their entries have no actor id.

## 2. Layer-by-layer flow

**An Admin accepts an order:**

```text
POST /api/orders/{orderId}/accept
  Admin.API      OrdersController: adminId = ICurrentUser.UserId (the token's "sub")
  Application    AcceptOrderHandler, inside ExecuteInTransactionAsync
                   fulfillment.Accept, new Delivery, save            ← the delivery gets its id here
                   records.AddIfAdminAsync(...)                      ← RecordEntry.ByAdmin
                   save, commit
  Infrastructure RecordEntryRepository adds to the same DbContext, so the same transaction holds everything
```

The other order actions are the same with one save: the entry is added before `SaveChanges`.

**An application or agent action** goes `DeliveryAgentApplicationsController` → `IUserCapabilityService` →
`UserCapabilityService`, which already owned a transaction for the user and the role. The entry is added inside it.

**The first Admin:**

```text
dotnet Talabat.Identity.dll --bootstrap-admin <email>
  Program.cs              BootstrapAdminCommand.Parse, before the host is built
  BootstrapAdminCommand   seed the roles, call the service, print the result, return 0 / 1 (2 is a bad command)
  UserCapabilityService   one transaction: no active Admin? find the account, GrantAdmin, role, security stamp,
                          RecordEntry.ByOperator, commit
```

**Reading:**

```text
GET /api/record?personId=&orderId=&restaurantId=&action=&from=&to=&page=&pageSize=
  RecordController → BrowseRecordHandler (refuses an unknown action, makes the dates UTC)
                   → IRecordQueries → RecordQueries (AsNoTracking, filtered, ordered and paged in SQL, with names)
```

## 3. File-by-file breakdown

### Domain

- **`Aggregates/RecordEntries/RecordEntry.cs`** (new): an entry. It has private setters, no method that changes it, and
  three factories, one per kind of actor, so an Admin entry without an Admin id can't be written. The note rule lives here
  because it is true whoever writes the entry. It is its own aggregate: an entry is about an order or a person but is
  part of neither.
- **`RecordActor.cs`**, **`RecordAction.cs`** (new): the enums. The numbers are stored, so they are written out and must
  not change. They are sent as strings in JSON.
- **`RecordSubject.cs`** (new): what an entry is about. A record type keeps four optional ids from being four loose
  parameters that are easy to swap.
- **`Interfaces/IRecordEntryRepository.cs`** (new): only `AddAsync`. The interface has no way to change or delete.
- **`Exceptions/NoteRequiredException.cs`** (new): a broken business rule, so a domain exception.
- **`Aggregates/Users/User.cs`**: `GrantAdmin()`, so the capability is no longer set by writing the property.

### Application

- **`Fulfillment/AdminRecording.cs`** (new): "record this only if the actor is an Admin", written once for five handlers.
- **`Fulfillment/FulfillmentActor.cs`**: `Admin` now carries the Admin's id. The compiler then finds every place that
  acts as an Admin.
- **`AcceptOrderHandler`, `RejectOrderHandler`, `StartPreparingHandler`, `MarkReadyHandler`,
  `CancelFulfillmentHandler`**: each writes its own entry with the same `now` as the action. Reject and cancel copy the
  stored reason and note. Cancel also names the delivery and the agent who lost it, read before the cancel clears it.
- **`DeliveryAgents/AssignDelivery/AssignDeliveryAgentHandler.cs`**: records the claim.
- **`DeliveryAgents/ProgressRelease/ReleaseDeliveryCommand.cs` / `ReleaseDeliveryHandler.cs`**: the Admin's Release
  carries the Admin's id; both kinds of Release are recorded and name the released agent.
- **`Abstractions/IUserCapabilityService.cs`**: the four agent actions take the Admin's id (suspend also the note), and
  `BootstrapFirstAdminAsync` is new.
- **`Common/Results/ApplicationErrorCodes.cs` / `DomainExceptionMapper.cs`**: `NoteRequired` (400) and
  `ActiveAdminExists` (409).
- **`RecordEntries/`** (new: `IRecordQueries`, `RecordFilter`, `RecordEntryDto`, `BrowseRecordHandler`): the read side.
  Reads use their own query interface, like the Owner's reads, so no aggregate is loaded to show a list.
- **`DependencyInjection.cs`**: registers the handler.

### Infrastructure

- **`Identity/UserCapabilityService.cs`**: writes the four agent entries and makes the first Admin. It takes the
  repository and the clock.
- **`Persistence/Configurations/RecordEntryConfiguration.cs`** (new): the table, its foreign keys without cascade
  (history must not vanish with a row), a check that only the operator has no actor id, and no check on `Action`, because
  later tickets add actions.
- **`Persistence/Migrations/20261230201255_AddRecordEntries.cs`** (new, with its designer file) and
  **`TalabatDbContextModelSnapshot.cs`**: create the one table.
- **`Persistence/TalabatDbContext.cs`**: the `DbSet`.
- **`Persistence/Repositories/RecordEntryRepository.cs`**, **`Persistence/Queries/RecordQueries.cs`** (new): write and
  read. The names are sub-queries that ignore the soft-delete filter.
- **`DependencyInjection.cs`**: registers both.
- **`Development/E2E/E2EOrderAdvancer.cs`**: acts as the test Admin, so it needs their id and fails with
  `admin_fixture_missing` without one. **`E2EDeliveryFixtures.cs`** passes the same id. **`E2EStaffFixtures.cs`** uses
  `GrantAdmin()`.

### API

- **`Talabat.Api.Shared/Auth/TokenCurrentUser.cs`** (moved from the Owner host) with **`RestaurantOwner.API/Program.cs`**:
  the Admin host needs the same "who is calling", and shared plumbing is never copied into a host.
- **`Admin.API/Program.cs`**: registers it.
- **`Controllers/OrdersController.cs`, `DeliveryAgentApplicationsController.cs`**: the Admin's id comes from the token,
  never from the request.
- **`Controllers/RecordController.cs`**, **`Contracts/RecordEntries/RecordResponses.cs`** (new): `GET /api/record`.
- **`Contracts/DeliveryAgentApplications/SuspendDeliveryAgentRequest.cs`** (new): the note.
- **`openapi/admin-api.json`**: regenerated.

### Identity

- **`BootstrapAdminCommand.cs`** (new) and **`Program.cs`**: the command. It lives in the Identity host because that host
  owns accounts.
- **`Controllers/AccountController.cs`**: the development-only approve and reject routes are removed, and with them
  `IHostEnvironment`.

### Tests

- **`tests/Shared`**: `SaveGate.cs` (moved from the Delivery tests, to hold a save during a race), `StoredEntry.cs` (reads
  stored entries for hosts that have no Record route), `TestAdmin.cs` (a real account for tests that act as an Admin,
  because the Record has a foreign key to it).
- **`Talabat.Admin.API.Tests`**: `RecordTests` (each action's entry, refusals, the race, the note, the list, access),
  `RecordFilterTests` (every filter and the names), `RecordAtomicityTests` (all ten Admin actions when the entry can't be
  saved; its own class, because it adds a constraint to its database), `Infrastructure/RecordArrangements.cs`,
  `AdminWebApplicationFactory.cs` and the project file (clock and gate). `DeliveryAgentApplicationsTests` and
  `AgentAvailabilityTests` now send a note to suspend; the former also covers the two cases the Identity tests had.
- **`Talabat.Delivery.API.Tests`**: `RecordOfClaimsTests` (new). `AvailabilityArrangements`, `PendingQueueTests`,
  `CancelledUnderAgentTests`, `RealTokenPipelineTests` and the project file create real Admins.
- **`Talabat.Identity.Tests`**: `BootstrapAdminCommandTests` (new), `RemovedApprovalRouteTests` (new) in place of
  `AgentApprovalEndpointTests` (deleted: Q15 removes the rule it tested), `MultiRoleJourneyTests` and the project file.
- **`Talabat.RestaurantOwner.API.Tests`**: `OwnerOrderCommandsTests` (an owner's accept leaves no entry) and the project
  file.
- **`Talabat.Application.Tests`**: `FakeRecordEntryRepository` (new), `FakeUserCapabilityService`, `TestData`, and the
  handler tests (`AssignDeliveryHandlerTests`, `ReleaseDeliveryHandlerTests`, `AcceptOrderHandlerTests`,
  `CancelFulfillmentHandlerTests`, `RejectOrderHandlerTests`) pass the new argument. Accept now saves twice.
- **`Talabat.Infrastructure.Tests`**: the two E2E tooling tests, the lifecycle test, the capability service tests
  (`CapabilityRoleDriftTests`, `UserCapabilityServiceTests`), the two fulfillment persistence tests, their service and
  data helpers and the project file: new arguments and real Admins. One new test: `advance-order` without a test Admin.
- **`Talabat.ArchitectureTests`**: `TokenCurrentUser` is shared plumbing that no host may copy.

### Documents

- **`docs/admin-first-user-bootstrap.md`**: the command instead of the manual database edit.
- **`PROJECT_STATUS_REPORT.md`**, **`ROADMAP.md`**: the rows about the bootstrap and the Identity routes.

## 4. Tricky concepts and decisions

**Why do the use cases write the entry, and not the database context?** ADR-0004 wrote availability periods in
`SaveChanges`, because a state change means the same whoever causes it. The Record is different (ADR-0003). It needs to
know *who* acted and *why*, and a changed column doesn't say that.

**One transaction, or the Record lies.** An entry saved after the action can be lost; an entry saved before it can
describe something that never happened. The atomicity tests make the insert really fail, with a constraint that no row
passes, and then check that the order, delivery, agent, role and security stamp are unchanged.

**Accept saves twice.** The entry names the new delivery, and SQL Server gives the delivery its id only when it is
inserted. So accept saves, adds the entry and saves again, inside one transaction.

**Two Admins at once.** Both read the order as waiting. The `RowVersion` lets one save win; the other gets 409 and its
transaction, entry included, is rolled back. The test holds the first save with `SaveGate`, so the race always happens.

**The note is checked twice, on purpose.** The service checks it before loading the user, so "a note is required" is the
answer also for an unknown or busy agent. The factory checks it again, so no other path can skip the rule.

**An empty request body.** ASP.NET Core answers a missing body with 415 before any of our code runs.
`EmptyBodyBehavior.Allow` lets it through as `null`, and the domain answers 400 `NoteRequired`.

**Dates.** The query binder turns an offset into UTC but leaves a time without an offset "unspecified". The handler marks
it as UTC. `from` is included and `to` is not, so two neighbouring ranges never show an entry twice.

**The command prints only the exception's type** when something unexpected fails, because a database error message can
carry data or connection details.

**Known limits.** Two bootstrap runs at the same moment for two different accounts could both succeed: each sees no Admin.
A lock could stop it, but one operator runs this once. Actions done before this change have no entries. An Admin made
earlier by hand has no `AdminGranted` entry.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `refactor(auth): share the token-only current user …` | No behaviour change |
| `test(support): give the Admin tests a clock and a save gate` | Test tools only |
| `test(record): specify the entry an accept leaves …` | Red |
| `feat(record): write an entry when an Admin accepts an order, and list the Record` | The first whole slice |
| `test(record): specify the entries of the Admin's other order actions` | Red |
| `feat(record): write an entry for the Admin's other order actions` | Reject, kitchen steps, cancel, Release |
| `test(record): specify the entries of claims and releases` | Red |
| `feat(record): write an entry for every claim and release` | The agent's side |
| `test(record): an owner's own accept is not recorded` | Coverage, proved by a mutation |
| `test(identity): the identity host answers no delivery agent applications` | Red: the routes answer 200 |
| `feat(identity): remove the development-only approve and reject routes` | Q15 |
| `test(record): specify the entries of application and agent actions, …` | Red |
| `feat(record): record application and agent actions, and require a note to suspend` | Q29 |
| `test(record): specify the filters of the Record and the names it shows` | Red |
| `feat(record): filter the Record and name the people and restaurant in it` | The read side |
| `test(identity): specify the command that makes the first Admin` | Red: a stub |
| `feat(identity): make the first Admin from the command line` | The command |
| `chore(contract): regenerate the Admin API contract …` | The contract |
| `docs(admin): describe the first-Admin command …` | The runbook |
| `docs(learning): …` | This walkthrough |

The Admin API's contract parity test fails from the first `feat(record)` commit until the `chore(contract)` commit, where the contract
is regenerated once.

**Mutations.** For tests that passed at once, the code was broken on purpose, the test seen to fail, and the change
reverted:

| Broken on purpose | Tests that fail |
|---|---|
| `AdminRecording` records a Restaurant Owner's step too | `An_owners_accept_is_not_recorded` |
| Approve keeps the old security stamp | `Approving_changes_the_applicants_security_stamp` |
| Approve answers an unknown user with a conflict | `Approving_an_unknown_user_is_not_found` |
| A refused reject still writes an entry | `A_reject_without_the_note_its_reason_needs_leaves_no_entry` |

## 6. Self-check questions

1. Why is a Restaurant Owner's accept not recorded, while a Delivery Agent's claim is?
2. What would happen if `AcceptOrderHandler` added the entry outside `ExecuteInTransactionAsync`?
3. An Admin suspends a busy agent without a note. Which answer comes back, and why that one?
4. Why has `RecordEntries` no check constraint on `Action`, but one on `Actor`?
5. The only Admin account is deactivated. What does `--bootstrap-admin` do, and why is that wanted?
