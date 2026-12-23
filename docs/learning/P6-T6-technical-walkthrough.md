# P6-T6: Paused and Opening Hours

Issue: [#75](https://github.com/engakhattab/Talabat_API/issues/75) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections
"Domain" (Open, closed, paused; Opening Hours; Checkout), "Catalog and settings commands", "API contract" and
"Persistence"; decisions Q5, Q13, Q15; user stories 33–41.

## 1. Domain and business intent

Four glossary terms from [`CONTEXT.md`](../../CONTEXT.md) meet in this ticket:

- **Listed** — the platform's decision that customers can find a restaurant. It is the existing `Restaurant.IsActive`
  and stays **Admin-only**: no owner route changes it.
- **Opening Hours** — one daily range in Cairo time, the existing `TimeRange` value object. It may cross midnight
  (18:00–02:00). A start equal to its end is refused: it would be ambiguous between "closed all day" and "24 hours", and
  the spec rules out both (Q15).
- **Paused** — new. The **owner's** switch to stop taking new orders while they catch up: no reason code, no expiry,
  and `Pause`/`Resume` are idempotent (pausing twice is not an error).
- **Open** — a restaurant can take an order right now when it is **Listed ∧ within its Opening Hours ∧ not Paused**.

Rules fulfilled:

- Pausing never touches existing **Order Fulfillments** (user story 35): orders already placed are still accepted,
  prepared and handed over. A pause only stops *new* orders.
- Customers (Q13): a paused restaurant **stays in the list** (the list filters on Listed only) but shows as not open,
  and **checkout refuses it as `RestaurantClosed` (422)** — exactly like a restaurant outside its hours. An unlisted
  restaurant keeps its own `RestaurantInactive` (422), even if it is also paused.
- The Customer OpenAPI contract does **not** change (Q23 — the SPA is untouched this phase).
- Ownership (blueprint D5): every command loads the restaurant only if the caller owns it; a foreign and a missing
  restaurant give the same `404 RestaurantNotFound`.

## 2. Layer-by-layer flow

```text
POST /api/owner/restaurants/{restaurantId}/pause | /resume
PUT  /api/owner/restaurants/{restaurantId}/opening-hours   { "opensAt": "18:00:00", "closesAt": "02:00:00" }
  Talabat.RestaurantOwner.API
    RestaurantOwnerAccess policy (T3): token + owner.api + RestaurantOwner role + capability re-read → 401 / 403
    RestaurantsController   ownerId = ICurrentUser.UserId (token sub)
      └─ PauseRestaurantHandler | ResumeRestaurantHandler | UpdateOpeningHoursHandler   (Application)
           (opening hours: a missing time → 400 InvalidOpeningHours, nothing loaded)
           └─ OwnedRestaurantScope.UpdateAsync(ownerId, restaurantId, transition)
                ├─ IRestaurantRepository.GetByIdWithProductsAsync  (tracked)
                │     null, or OwnerId ≠ caller  ⇒ 404 RestaurantNotFound, nothing saved
                ├─ transition(restaurant)   Restaurant.Pause() | Resume() | UpdateOpeningHours(opensAt, closesAt)
                │     InvalidOpeningHoursException → DomainExceptionMapper → 400 InvalidOpeningHours
                ├─ IUnitOfWork.SaveChangesAsync   one row, its RowVersion changes; lost race → 409 ConcurrencyConflict
                └─ IRestaurantOwnerQueries.GetOwnedRestaurantAsync   (read side, AsNoTracking)
                      projects IsActive, IsPaused, OpeningHours; isOpen = listed ∧ ¬paused ∧ hours.Contains(now)
    UseCaseResult<OwnedRestaurantDetails> → OwnedRestaurantDetailsResponse → 200 JSON, or ProblemDetails

Customer side (no code of its own changed):
  GET /api/catalog/restaurants → BrowseRestaurantsHandler → restaurant.IsOpenAt(localTime) → "isActive" (open now)
  POST /api/me/checkout → CheckoutHandler → CheckoutDomainService
      !IsActive → RestaurantInactive (422);  !IsOpenAt(localTime) → RestaurantClosed (422)
```

The customer side follows the new rule only because `Restaurant.IsOpenAt` now *is* the rule. That is the payoff of
keeping "is it open?" inside the aggregate: one change, every caller agrees.

## 3. File-by-file breakdown

### Domain

- **`Aggregates/Catalog/Restaurant.cs`** (modified):
  - `IsPaused` with a private setter, `Pause()` and `Resume()`. Both are plain assignments, which is what makes them
    idempotent: there is no "already paused" state to refuse, because pausing a paused restaurant has nothing to do.
  - `UpdateOpeningHours(TimeOnly opensAt, TimeOnly closesAt)`: refuses equal times with `InvalidOpeningHoursException`
    *before* building the new `TimeRange`, so the current range is kept. It takes two times rather than a `TimeRange`
    so that the aggregate, not the caller, owns the rule and its error.
  - `IsOpenAt(time)` now returns `IsActive && !IsPaused && OpeningHours.Contains(time)`. Before, it ignored the
    listing; no caller depended on that (the customer list only holds listed restaurants, and checkout checks Listed
    first), so it became the glossary's **Open** without breaking anything.
  - Why the aggregate: these are invariants of a single restaurant ("start ≠ end", "open means all three"), so they
    live on the aggregate root, not in a handler.
- **`Exceptions/InvalidOpeningHoursException.cs`** (new): a `DomainException`. `TimeRange` already refuses equal
  times, but with an `ArgumentException` whose parameter name (`end`) would surface as a meaningless error code. A named
  domain exception maps to a clear `InvalidOpeningHours`.

### Application

- **`RestaurantOwners/RestaurantSettings/OwnedRestaurantScope.cs`** (new): the shape every settings command shares
  (spec: "an ownership-scoped load of the restaurant, one domain transition, one save"). It is the restaurant-side twin
  of T5's `OwnedOrderScope`. It loads the aggregate **tracked** through the repository (it will be written) and checks
  `OwnerId` in memory, then re-reads the details through the read-side query service so the response has the same
  computed `isOpen` as `GET .../{id}`. T7's catalog commands (description, products) will reuse it.
- **`PauseRestaurantHandler.cs`, `ResumeRestaurantHandler.cs`, `UpdateOpeningHoursHandler.cs`** (new): one handler per
  use case, the project's convention, each a few lines over the scope. The opening-hours handler is the second
  validation tier: a missing `opensAt`/`closesAt` is a handler precondition (400 `InvalidOpeningHours`) and no database
  read happens.
- **`RestaurantSettingsCommands.cs`** (new): the three command records; `OwnerId` is always the token subject.
- **`Common/Results/ApplicationErrorCodes.cs`, `DomainExceptionMapper.cs`** (modified): `InvalidOpeningHours`, mapped to
  the **Validation** category (400). Without the explicit line the mapper's `DomainException` fallback would have made
  it a 409.
- **`DependencyInjection.cs`** (modified): registers the scope and the three handlers.

### Infrastructure

- **`Persistence/Configurations/RestaurantConfiguration.cs`** (modified): maps `IsPaused` as required.
- **`Persistence/Configurations/CatalogSeedData.cs`** (modified): the two seeded restaurants declare `IsPaused = false`.
  `HasData` with anonymous objects must name every required property, or EF refuses to build the model.
- **`Persistence/Migrations/…_AddRestaurantPause.cs`** (new, generated with the Customer API as startup project):
  `ADD IsPaused bit NOT NULL DEFAULT 0` and two `UpdateData` lines for the seed rows. Additive: existing rows become
  "not paused", nothing is backfilled, the local `talabat` database is not dropped. The "may lose data" warning EF
  prints refers only to `Down` dropping the column.
- **`Persistence/Queries/RestaurantOwnerQueries.cs`** (modified): My restaurants and Details project `IsPaused` (T3
  returned a hard-coded `false`) and pass it into `IsOpen`, which restates the aggregate's rule on projected columns.
  The read side never loads an aggregate (blueprint D9), so the rule is duplicated here on purpose, in one private
  method with a comment naming its source.

### Owner host

- **`Controllers/RestaurantsController.cs`** (modified): `Pause`, `Resume`, `UpdateOpeningHours`. Each answers **200
  with `OwnedRestaurantDetailsResponse`** — the restaurant as it now is — so a client updates its screen without a
  second GET.
- **`Contracts/Restaurants/RestaurantSettingsRequests.cs`** (new): `UpdateOpeningHoursRequest(TimeOnly? OpensAt,
  TimeOnly? ClosesAt)`. Nullable without attributes, like the other hosts' requests: the handler, not model binding,
  decides the 400 and its `errorCode`.
- **`openapi/owner-api.json`** (regenerated): the three operations and the request schema; additions only.

### Tests

- **`Talabat.Domain.Tests/Catalog/RestaurantPauseAndOpeningHoursTests.cs`** (new, Seam 4, 15 cases): not paused by
  default; pause/resume and their repeats; listing untouched; Open truth table (listed + hours + not paused, paused,
  resumed, unlisted, outside hours); new hours replace the range, may cross midnight (01:30 open, 02:00 closed),
  equal times refused with the old range kept; new hours never resume a pause.
- **`Talabat.Application.Tests/Ordering/Checkout/CheckoutHandlerFailureTests.cs`** (2 cases added): the checkout domain
  service, through its handler, refuses a paused restaurant within its hours as `RestaurantClosed` (Unavailable
  category), and an unlisted *and* paused one as `RestaurantInactive`.
- **`Talabat.RestaurantOwner.API.Tests/OwnerRestaurantSettingsTests.cs`** (new, Seam 1, 26 cases on SQL Server, clock
  fixed at 12:00 Cairo): pause, pause twice, resume, resume twice, my-restaurants and details after a pause, an
  unlisted restaurant stays unlisted and never opens; **in-flight orders**: an awaiting and an accepted order keep
  their states after a pause, stay on the board, and can still be accepted and started; opening hours crossing
  midnight (closed at noon), widened hours open the restaurant, equal times → 400 `InvalidOpeningHours` with the old
  hours kept, a missing time → 400, new hours keep a pause; foreign vs missing restaurant → identical 404, and an
  unowned seeded restaurant → 404, each with the target's stored state and RowVersion unchanged; 401 without a token; 403 once the capability is revoked.
- **`Talabat.Customer.API.Tests/PausedRestaurantTests.cs`** (new, Seam 3, 3 cases) and two factory helpers
  (`PauseRestaurant`, `UnlistRestaurant`) in `CustomWebApplicationFactory.cs`: a paused restaurant is still listed with
  `isActive` false (and was `true` just before, so the pause is the cause); checkout → 422 `RestaurantClosed`; unlisted
  and paused → 422 `RestaurantInactive`. The existing Customer contract parity test proves the contract is unchanged.

## 4. Tricky concepts and decisions

- **`isActive` in the Customer contract already means "open now".** The issue says "listed with `isOpen: false`", but
  the Customer `RestaurantSummaryDto` names that field `isActive` (a misleading name kept for contract stability, see
  `CLAUDE.md`). Renaming it would change the Customer contract, which this ticket must not do. So the test asserts
  `isActive == false`, and the class comment explains why.
- **Paused → `RestaurantClosed`, unlisted → `RestaurantInactive`.** The order of checks in `CheckoutDomainService` is
  Listed first, then Open. Folding Paused into `IsOpenAt` puts it on the second check, so no new error code reaches the
  SPA: the customer already knows how to show "closed". The unlisted-and-paused test pins the order.
- **Why changing `IsOpenAt` was safe.** Adding `IsActive` to it could, in principle, change a caller that asked about an
  unlisted restaurant. There are two callers: the customer list (listed restaurants only) and checkout (returns
  `RestaurantInactive` before it asks). The existing suites stay green, which confirms it.
- **Idempotency without a guard.** "Pause twice is fine" is not a special case in code; the transition is an assignment.
  Compare `OrderFulfillment`, whose transitions refuse a repeat because a repeat would mean a lost update in a
  lifecycle. A switch has no lifecycle.
- **Concurrency.** The restaurant's `RowVersion` (T2) is a SQL Server `rowversion`, so any write to the row changes it,
  pause included. Two owners' simultaneous saves on one restaurant end in one `409 ConcurrencyConflict` through the
  unit of work and the global handler. The spec lists the restaurant RowVersion test under Seam 1 without naming a
  ticket; it is not in #75's acceptance criteria, so it is left for T7, whose catalog edits are the likelier race.
- **Pausing never touches fulfillments — how do we know?** The scope loads and saves only the restaurant. The test
  goes further than "status unchanged": after the pause the owner still accepts the awaiting order and starts preparing
  the accepted one, because those use cases never ask whether the restaurant is open.
- **Response shape.** The spec does not fix the commands' response. Returning the details (200) instead of 204 costs one
  extra read and spares the Phase 7 SPA a round trip; it also makes the tests read the real computed `isOpen`.
- **Load with products.** The scope uses the existing `GetByIdWithProductsAsync` (the only tracked load) instead of
  adding a repository method. It loads the menu needlessly for a pause, but keeps the domain interface unchanged, and
  T7's product commands need the products anyway.
- **Proving the ownership tests bite — and what the first proof found.** At the red commit the three
  `Command_on_an_unowned_seeded_restaurant_is_not_found` cases already passed, only because the routes did not exist.
  After green the guard was mutated by hand (`|| restaurant.OwnerId != ownerId` removed from
  `OwnedRestaurantScope.UpdateAsync`). Only **two** cases failed. The reason is instructive: after saving, the scope
  re-reads the details through the owner query service, which itself filters on the owner, so the *response* was
  still a 404 while the foreign restaurant *had been written*. Resume on a restaurant that was not paused, and every
  command on the seeded restaurant (which the owner cannot read back), hid behind that. The lesson: when a response
  can be right for the wrong reason, assert on the state, not the status. The cases now put the target in the state
  the command would change (paused before a resume) and compare its stored `IsPaused`, hours and `RowVersion` before
  and after. Re-run of the mutation: all six ownership cases fail, the other 20 pass. Reverted, never committed.

## 5. Commit trail

1. `test(owner): specify Paused, Opening Hours and Open before building them` (red): 46 new cases across four test
   projects; 40 fail. The other 6 pass: three domain cases that state existing behaviour (not paused by default, open
   within its hours, closed outside them) and the three unowned-seeded 404 cases discussed above.
   `Restaurant` gets throwing stubs and the new exception so everything compiles and the cases fail at run time.
2. `feat(owner): let the owner pause, resume and edit opening hours` (green): domain, migration, query service,
   Application scope and handlers, host endpoints. Owner contract parity was red at this commit by design.
3. `chore(contract): regenerate the Owner API contract with pause, resume and opening hours`: generated on its own;
   parity green; Customer, Delivery and Admin contracts unchanged.
4. `test(owner): prove a refused settings command on a foreign restaurant writes nothing`: the six ownership cases
   compare the stored state before and after; the mutation above fails all six. No production change.
5. `docs(learning): add the P6-T6 walkthrough`: this document.

## 6. Self-check questions

1. Why does a paused restaurant give `RestaurantClosed` and not a new `RestaurantPaused` code, and which line of
   `CheckoutDomainService` decides between `RestaurantClosed` and `RestaurantInactive`?
2. The owner query service computes `isOpen` without loading a `Restaurant`. Where else does the same rule live, and
   why is the duplication accepted?
3. `Pause()` has no "already paused" check. Why is that the right design here but wrong for `OrderFulfillment.Accept`?
4. Why does `UpdateOpeningHours` throw its own `InvalidOpeningHoursException` instead of letting `TimeRange`'s
   `ArgumentException` through?
5. The Customer list shows `isActive: false` for a paused restaurant. Why is the field not renamed to `isOpen`?
