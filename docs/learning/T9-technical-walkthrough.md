# T9 technical walkthrough: end-to-end lifecycle checks and business-rule docs

> Ticket: Phase 2 · T9 ([engakhattab/Talabat_API#18](https://github.com/engakhattab/Talabat_API/issues/18)) ·
> Design: [`specs/011-order-lifecycle/design.md`](../../specs/011-order-lifecycle/design.md) §4 tests 8, 25, 35, 36 and
> §5 · Branch: `feat/t9-e2e-and-business-rules` → `feature/phase-2-order-lifecycle`

T9 is the last Phase 2 ticket. It builds no new behaviour. Its job is to **prove** that what T1–T8 built holds
everywhere and end to end, and to write the business rules down so the next person does not have to reverse-engineer
them from the code. Read the [T8 walkthrough](T8-technical-walkthrough.md) first: T9 reuses its in-process host.

---

## 1. Domain and business intent

### The story

Each earlier ticket tested its own slice: T3 the pickup gate, T4 release, T6 cancel after acceptance, and so on. What
no slice could prove on its own is that the pieces fit together:

- A **Customer** places an order and, at every step through acceptance, preparation, pickup and delivery, sees the
  right **Customer Order Status**, on a real database, through the same use cases the hosts call (test 35).
- A **Delivery Agent** who **releases** a delivery hands it back to the queue, and a *second* agent can complete it
  (test 36).
- No **Order Fulfillment** in a terminal state can ever move again, whichever transition is tried (test 8).
- The status mapper has an answer for *every* fulfillment × delivery pair, not just the ones someone remembered to
  write down (test 25).

### Rules and decisions involved

| Source | What it says | Where T9 proves or records it |
|---|---|---|
| D2, BR-FUL-007 | `HandedOver`, `Rejected`, `Cancelled` are terminal | Test 8 + reflection guard |
| D9 | One derived status; impossible pairs throw | Test 25, full 7 × 9 grid |
| D3–D6, BR-DEL-017/019 | Accept creates the delivery, pickup gate, release | Tests 35 and 36 on SQL Server |
| §5 | Write BR-FUL-001…009, revise BR-DEL-001/016, add BR-DEL-017…020 | `docs/fulfillment/…`, `docs/delivery/…` |

---

## 2. Layer-by-layer flow

The E2E tests sit one layer **below** HTTP. A real request goes:

```text
HTTP → controller (auth, ICurrentUser → ids) → Application handler → Domain → Infrastructure (EF Core, SQL Server)
```

The tests enter at the handler:

```text
test step → new DI scope → Application handler → Domain → Infrastructure → SQL Server test database
                                                                    ↓
test asserts ← GetOrderDetailsHandler (new scope) ← CustomerOrderStatusMapper ← fresh rows from SQL Server
```

Why stop below HTTP? The controllers were already covered per host by the API tests (test 32–34, including auth and
status codes). What was missing was the *cross-role* journey on a real database, and that needs Customer, Admin and
two agents in one test. Doing it over HTTP would need three hosts and four tokens; doing it at the handler runs the
exact same business code in a few seconds.

Each step uses **its own DI scope**, which means its own `TalabatDbContext`, exactly like one HTTP request. That
matters: if all steps shared one context, the second read would return the tracked entity from memory and the test
could pass even if a save was missing. With a fresh scope, every assertion reads what SQL Server actually holds.

---

## 3. File-by-file breakdown

### `tests/Talabat.Domain.Tests/RestaurantOperations/OrderFulfillmentTests.cs` (modified)

- **`Every_transition_from_a_terminal_state_throws`** (test 8): a theory over 3 terminal states × 8 transitions =
  24 cases. Each case asserts a refusal (`InvalidOrderFulfillmentStatusTransitionException` or
  `OrderNoLongerCancellableException`, the two exceptions the design maps to `409`) **and** that status, reason code
  and `CancelledBy` are unchanged. Checking that nothing changed matters as much as the exception: a method that
  half-updates state and *then* throws would still corrupt the aggregate.
- **`Transitions` table**: every public transition, each called with arguments that would *succeed* from a state that
  allows it (correct restaurant id, a valid reason code). That way the only reason for a refusal is the state.
- **`Terminal_state_theory_covers_every_public_transition`**: reflection lists every public, `void`, declared method
  on `OrderFulfillment` and compares it with the table. If someone adds a new transition in Phase 6 and forgets the
  table, this test fails, so test 8 stays "every transition" instead of "every transition we had in 2026".

*Why the domain layer?* Terminal immutability is an aggregate invariant: it must hold no matter which use case calls
the aggregate, so it is tested on the aggregate itself.

### `tests/Talabat.Application.Tests/Ordering/Status/CustomerOrderStatusMapperTests.cs` (modified)

- The **reachable** theory keeps its 17 `[InlineData]` rows, the D9 table, as hand-written literals. They are the
  independent source of truth.
- The **impossible** theory used to list 9 hand-picked rows. It now uses `ImpossibleCombinations()`, which reads the
  reachable rows from the reachable theory's attributes and generates every *other* pair of
  `OrderFulfillmentStatus` × (`DeliveryStatus` or none): 7 × 9 − 17 = 46 cases, each of which must throw.
- **`Status_mapper_tests_enumerate_every_combination`** pins the arithmetic: 17 reachable rows, no duplicates,
  reachable + impossible = 63. Without it, deleting a reachable row would silently move that pair into the "must
  throw" set.

*Why read the attributes instead of a second list?* Two lists drift. With one list, adding a reachable state is a
single new row, and the generated theory adjusts itself.

### `tests/Talabat.Infrastructure.Tests/Development/E2E/E2ETestHost.cs` (new)

The service graph the T8 advancer test built inline (configuration, `AddApplication`, `AddInfrastructure`, ASP.NET Core
Identity, a fake `IHostEnvironment`) moved here, plus `PrepareAsync`. `E2ETestAccounts` lets each test class use its
own marker and emails, so databases never collide.

*Why extract it?* T9 needed the identical host. Copying fifty lines would mean two places to update when
`AddInfrastructure` gains a setting.

### `tests/Talabat.Infrastructure.Tests/Development/E2E/E2EOrderAdvancerTests.cs` (modified)

Now uses `E2ETestHost`. No assertion changed, so test 31 means exactly what it meant before.

### `tests/Talabat.Infrastructure.Tests/EndToEnd/OrderLifecycleEndToEndTests.cs` (new)

- **Test 35** walks: `Placed` (no delivery; the agent's pending queue does not contain the order) → accept →
  `Accepted`, no agent → agent claims → `Accepted`, agent assigned → start preparing → `Preparing` → agent arrives →
  pickup **refused** with `FulfillmentNotReady` (status unchanged) → mark ready → `ReadyForPickup` → pickup →
  `OnTheWay` → out for delivery → `OnTheWay` → delivered → `Delivered`, agent `Available`.
- **Test 36** walks: accept → agent A claims and arrives → agent B cannot see it → A releases → customer sees
  `Accepted` with *no* agent, A is `Available`, the **same delivery id** is back in B's queue as `PendingAssignment` →
  A can no longer act on it → B claims (B `Busy`) → ready, arrive, pickup, out for delivery, deliver → `Delivered`,
  both agents `Available`, the delivery row records B.
- `Step<T>` runs one use case in a fresh scope; `Succeeded` turns a failed `UseCaseResult` into an assertion message
  that names the error.
- The second agent is created with `User.Register` + `UserManager.CreateAsync` and the same domain calls the
  provisioner uses (submit, approve, go online), so no database row is written by hand.

*Why the Infrastructure test project?* It already owns the SQL Server fixture (Testcontainers, falling back to
LocalDB) and the in-process host. The folder `EndToEnd/` keeps these journeys separate from single-component
persistence tests.

### `docs/fulfillment/fulfillment-business-rules.md` (new)

BR-FUL-001…009 in the same Given/When/Then style as the delivery rules, each naming its implementation and its tests.
It is a new folder because fulfillment is its own bounded context (Restaurant Operations, ADR-0001), not part of
Delivery.

### `docs/delivery/delivery-business-rules.md` (modified)

- **BR-DEL-001** revised: the delivery is created on acceptance, not at checkout.
- **BR-DEL-016** revised: atomic with acceptance (`AcceptOrderHandler`), not with checkout. The old text is kept under
  "Revised" and "Earlier history", because rule IDs are cited in old commits and walkthroughs.
- **BR-DEL-015** gains a note: deliveries are now cancelled only by an order cancel, never by the agent.
- **BR-DEL-017…020** added: release, fail only after pickup, the pickup gate, `fulfillmentStatus` for agents.

### `CLAUDE.md` (modified)

The gotcha "Agent cancel terminates the delivery" was now false and would mislead the next agent. It is replaced
by the Phase 2 facts: no delivery at checkout, release/fail instead of cancel, the pickup gate, the mapper grid, and
where the E2E tests live. The layout table gains `OrderFulfillment` and the Admin order routes. The status section now
says all Phase 2 tickets are on the integration branch and that the phase completes only when its gate PR merges.

### `docs/learning/T9-technical-walkthrough.md` (new)

This document.

---

## 4. Tricky concepts and decisions

### Test-first when the behaviour already exists

The project rule is: write the test, see it fail, then write the code. T9's tests describe behaviour T1–T8 already
built, so they passed on their first run. A test that has never failed has not proven it can detect anything, so each
one was **proven to bite by a deliberate mutation**, which was then reverted:

| Mutation (temporary) | Result |
|---|---|
| Restaurant/Admin cancel allowed from `HandedOver` | Test 8 red (2 cases) |
| A cancelled fulfillment maps with *any* delivery | Test 25 red (7 cases) |
| The mapper always reports an assigned agent | Tests 35 and 36 red |

This is mutation testing done by hand: the same principle that tools like Stryker automate.

### Why the E2E tests do not go through HTTP

See section 2. The trade-off: these tests would not catch a controller that passes the wrong id to a handler. That is
covered by the per-host API tests (32–34), which use real routes, auth policies and status codes. The two kinds of
test together cover the journey (here) and the edges (there).

### Reflection in a test

Reflection usually signals a test coupled to implementation. Here it reads the **public** surface of the aggregate,
which is exactly what test 8 promises to cover, so it guards the test's own completeness and does not reach into
internals.

### The Phase 2 gate

The roadmap gate is: design §4 catalogue green, E2E 35–36 green, the three contracts committed and parity-tested, the
full suite and vulnerability scan green. T9 changes no contract, so the parity tests are unchanged. Once this PR merges
with green CI, the integration branch is ready for its single PR into `main`.

---

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(lifecycle): terminal states, full status-mapper grid and backend E2E 35-36` | Tests 8, 25 (full grid), 35, 36 and the shared host; the body records the mutation evidence |
| `docs: business rules BR-FUL-001…009 and BR-DEL revisions; CLAUDE.md lifecycle gotchas` | Design §5 written down; the agent guide is accurate again |
| `docs(learning): T9 technical walkthrough` | This document |

There is no `green` commit: T9 needed no production code.

---

## 6. Self-check questions

1. Test 36 asserts the released delivery comes back with the **same id**. Which design decision requires that, and
   which database constraint would break if release created a new row instead?
2. Why does every E2E step open its own DI scope? Describe a bug the test would miss if all steps shared one
   `TalabatDbContext`.
3. If Phase 6 adds `OrderFulfillment.Pause()`, which test fails first, and what must you add to make it pass?
4. Remove the `(Cancelled, Cancelled)` row from the reachable theory. Which tests fail, and why is that the
   behaviour you want?
5. Why does BR-DEL-016 keep its old wording under "Revised" instead of being rewritten silently?
