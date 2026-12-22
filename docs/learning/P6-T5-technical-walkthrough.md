# P6-T5: The owner accepts, rejects, prepares, marks ready and cancels orders

Issue: [#74](https://github.com/engakhattab/Talabat_API/issues/74) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections
"Fulfillment commands" (Q11) and "API contract"; user stories 23–32. Lifecycle rules:
[`specs/011-order-lifecycle/design.md`](../../specs/011-order-lifecycle/design.md) D2, D7, D11, D12, D13.

## 1. Domain and business intent

- **Restaurant Owner** (see [`CONTEXT.md`](../../CONTEXT.md)): since T3 they sign in, since T4 they see their
  restaurants' active board, history and order details. This ticket lets them **act** on those orders.
- **Order Fulfillment** is the kitchen side of an order. Its transitions already existed since Phase 2:
  `AwaitingRestaurant → Accepted → Preparing → ReadyForPickup → HandedOver`, plus `Rejected` (only from
  `AwaitingRestaurant`) and `Cancelled`. Until now only an **Admin** could drive them, acting on the restaurant's
  behalf — the interim acceptor of lifecycle design D11.
- **Nothing about the lifecycle changes.** The spec (Q11) is explicit: the owner use cases *wrap* the existing
  handlers with the actor `FulfillmentActor.Restaurant(restaurantId)`. So every rule is the Admin's rule:
  - **Reason codes (D13)**, one list per action. Reject: `ItemsUnavailable`, `RestaurantBusy`, `RestaurantClosing`,
    `Other`. Restaurant cancel: `ItemsUnavailable`, `KitchenIssue`, `Other`. A code from another list → 400; `Other`
    without a note → 400; a note over 500 characters → 400.
  - **Cancellation matrix (D7)**: the restaurant may cancel only **after acceptance and before the Hand-over**.
    Before acceptance it *rejects* instead (cancel → 409 invalid transition). After the Hand-over problems go through
    the Delivery Agent's delivery failure (cancel → 409 `OrderNoLongerCancellable`).
  - A restaurant cancel after acceptance **cancels the Delivery** and returns a claimed **Delivery Agent** to
    Available, in one transaction (D12).
  - **Recorded actor**: an owner's cancel records `CancelledBy = Restaurant`; an Admin's still records `Admin` (Q18).
- **Ownership** (spec "every command is scoped to the caller's restaurants"): an order of a restaurant the caller does
  not own does not exist for them — the same `404 OrderNotFound` as a missing order.
- **Not in this ticket**: pause/resume and opening hours (T6), catalog editing (T7), owner release of an agent (out of
  scope for Phase 6).

## 2. Layer-by-layer flow

```text
POST /api/owner/orders/{orderId}/accept | reject | start-preparing | mark-ready | cancel
  Talabat.RestaurantOwner.API
    RestaurantOwnerAccess policy (T3): token + owner.api + RestaurantOwner role + capability re-read → 401 / 403
    OrdersController   ownerId = ICurrentUser.UserId (token sub); body {reasonCode, note} for reject/cancel
      └─ Owner<Action>Handler (Application, RestaurantOwners/OrderCommands)
           └─ OwnedOrderScope.RunAsRestaurantAsync(ownerId, orderId, …)
                ├─ IRestaurantOwnerQueries.GetOwnedOrderRestaurantIdAsync   (one SQL query, AsNoTracking)
                │     OrderFulfillments WHERE OrderId = @order
                │       AND EXISTS (Restaurants WHERE Id = fulfillment.RestaurantId AND OwnerId = @owner)
                │     → null  ⇒ 404 OrderNotFound (handler never runs)
                └─ restaurantId ⇒ EXISTING fulfillment handler with FulfillmentActor.Restaurant(restaurantId)
                     AcceptOrderHandler | RejectOrderHandler | StartPreparingHandler | MarkReadyHandler
                     | CancelFulfillmentHandler
                       loads the aggregate(s), calls the domain transition (OrderFulfillment, Delivery, User),
                       saves (in one transaction where several aggregates change)
                       domain exception → DomainExceptionMapper → 400 / 409; RowVersion loss → 409 ConcurrencyConflict
    UseCaseResult → <Action>Response (same names and shapes as the Admin host) → 200 JSON, or ProblemDetails
```

## 3. File-by-file breakdown

### Application

- **`RestaurantOwners/OrderCommands/OwnedOrderScope.cs`** (new): the one piece of new behaviour. It asks the read port
  for "the restaurant of this order, if the caller owns it" and either runs the given command as that restaurant or
  returns `OrderNotFound`. It lives in Application because it is use-case orchestration (an access precondition plus
  delegation), not a business invariant of any aggregate. Putting it in one class means the ownership rule is written
  once for all five commands instead of being copied five times.
- **`RestaurantOwners/OrderCommands/OwnerOrderCommands.cs`** (new): the five command records. Each carries `OwnerId`
  (always the token's subject — a route value is never trusted as an identity) and `OrderId`; reject and cancel add
  the reason code and note.
- **`RestaurantOwners/OrderCommands/Owner{Accept,Reject,StartPreparing,MarkReady,Cancel}…Handler.cs`** (new): thin
  handlers in the project's plain-handler style (no MediatR). Each translates its owner command into the existing
  fulfillment command with `FulfillmentActor.Restaurant(restaurantId)` and returns the existing result type
  (`AcceptedOrder`, `RejectedOrder`, …). They contain no lifecycle logic at all — that is the point.
- **`RestaurantOwners/Queries/IRestaurantOwnerQueries.cs`**: one new method, `GetOwnedOrderRestaurantIdAsync`. It
  belongs to the owner read port T4 created, which already scopes every read to the owner.
- **`DependencyInjection.cs`**: registers `OwnedOrderScope` and the five handlers (scoped, like every handler).

### Infrastructure

- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: implements the new method as a single `AsNoTracking` query over
  `OrderFulfillments` with an `EXISTS` on `Restaurants` (`Id` and `OwnerId` in one predicate). The fulfillment is used
  because it carries the order's restaurant and is what every command loads next. The global soft-delete filters stay
  on, so a deleted order or restaurant is simply not found.

### API (Talabat.RestaurantOwner.API)

- **`Controllers/OrdersController.cs`**: five `POST` actions next to T4's `GET /{orderId}`. They copy the Admin
  controller's attributes (status codes 200/400/401/403/404/409) and response mapping; the only differences are the
  owner id from the token and the owner handlers.
- **`Contracts/Orders/OrderCommandContracts.cs`** (new): `RejectOrderRequest`, `CancelOrderRequest` and the five
  responses, with the **same names and shapes** as `Talabat.Admin.API.Contracts.Orders`. They are duplicated rather
  than shared because each host owns its contract (the Admin and Owner documents evolve separately, and a host project
  must not reference another host). Reason codes are the domain enum, documented as string enums.
- **`openapi/owner-api.json`**: regenerated (own commit). Additions only; the other three contracts are unchanged.

### Tests (Talabat.RestaurantOwner.API.Tests, SQL Server)

- **`OwnerOrderCommandsTests.cs`** (new): 41 cases through the real host, database and use cases. Orders are arranged
  with T4's `OrderArrangements` (real domain transitions), so each test starts from a state production could reach.
  - each command's happy path and response shape (accept creates a `PendingAssignment` delivery);
  - reason codes: other actions' codes refused for reject (3) and cancel (4); missing code, `Other` without a note,
    note over 500;
  - transitions: accept twice, reject after acceptance, start-preparing / mark-ready while awaiting → 409;
  - cancel: claimed order (delivery cancelled, agent Available), preparing and ready orders, before acceptance → 409,
    after the Hand-over → 409 `OrderNoLongerCancellable` with delivery and agent untouched;
  - race: accept loses a write conflict → 409 `ConcurrencyConflict`, order unchanged;
  - recorded actor: owner cancel and Admin cancel of the same restaurant, read back through the owner's history;
  - ownership: every command on another owner's order → 404, fulfillment RowVersion unchanged; on a missing order →
    404;
  - access: per command, no token 401, wrong scope 403, capability revoked in the database 403.

## 4. Tricky concepts and decisions

- **Why the ownership check comes before the handler, and why it gives 404.** The domain already guards the
  restaurant: `OrderFulfillment` throws `OrderFulfillmentRestaurantMismatchException` when the acting restaurant is
  not the order's, which maps to **403**. Relying on it would tell a caller "this order exists, it is just not
  yours" — order ids could be enumerated. So `OwnedOrderScope` decides first, with a predicate that cannot tell
  "missing" from "foreign", and the domain guard stays as defence in depth (it can no longer be reached from the owner
  host). The restaurant id passed to the handler is *derived from the order* after the check, never taken from the
  client.
- **No time-of-check / time-of-use gap.** The ownership query and the handler's load are separate reads, but an
  order's restaurant never changes, and ownership changes are not part of the order's transaction. Re-checking inside
  the handler's transaction would add nothing.
- **Why reuse, not rewrite.** Every lifecycle rule lives once, in the domain and the Phase 2 handlers. Because the
  owner goes through the same handlers, the reason lists, the D7 matrix, the one-transaction cancel and the RowVersion
  behaviour cannot drift between the Admin and the owner. The tests check the owner reaches them; the rules
  themselves are proven by the Domain, Application and Admin tests.
- **Concurrency (user story 30).** `OrderFulfillment` and `Delivery` carry a RowVersion; when the owner's save loses to
  an Admin's or the customer's, the unit of work raises `ConcurrencyConflictException`, which the global
  `DomainExceptionHandler` maps to 409 `ConcurrencyConflict`. The test uses the Admin suite's technique: a stray
  delivery already holding the order makes the acceptance's insert fail the same way a lost RowVersion race does,
  deterministically and without threads.
- **Validation tiers.** The request DTOs have no attributes, exactly like the Admin's: the reason-code list and the
  note rules are the domain's (`FulfillmentReasons`), so the error codes (`ReasonCodeNotAllowedException`,
  `ReasonNoteRequiredException`, `ReasonNoteTooLongException`, `ReasonCodeRequiredException`) are identical on both
  hosts. Adding a `[MaxLength(500)]` attribute would have produced a different 400 body for the same mistake.
- **`CancelledBy` comes from the domain.** `CancelFulfillmentHandler` calls `CancelByRestaurant` for a restaurant actor
  and `CancelByAdmin` for an Admin, and the domain writes the actor. The owner host never writes "Restaurant" itself;
  the history test proves the two paths record different actors for orders of the same restaurant.
- **Proving the ownership tests bite.** Every case failed at the red commit only because the routes were missing, so
  after green the ownership predicate was mutated by hand (`restaurant.OwnerId == ownerId` removed from
  `GetOwnedOrderRestaurantIdAsync`): all five `Command_on_another_owners_order_returns_404_and_changes_nothing` cases
  failed (the foreign command succeeded), the other 36 passed. The mutation was reverted, never committed.
- **Five handlers or one class?** One class with five methods would be shorter, but the project's convention is one
  handler per use case, registered and injected individually. The shared logic lives in `OwnedOrderScope`, so each
  handler is a few lines.

## 5. Commit trail

1. `test(owner): specify the owner's accept, reject, prepare, ready and cancel commands` (red): 41 cases, all failing
   because the routes did not exist (404s and missing ProblemDetails, not exceptions in the arrangements).
2. `feat(owner): let the owner accept, reject, prepare, mark ready and cancel orders` (green): Application,
   Infrastructure, host; the 41 cases pass. Contract parity was red at this commit by design.
3. `chore(contract): regenerate the Owner API contract with the order commands`: generated on its own; parity green.
4. `docs(learning): add the P6-T5 walkthrough`: this document.

## 6. Self-check questions

1. The domain already refuses another restaurant's order. Why add `OwnedOrderScope`, and why 404 rather than the
   domain's 403?
2. Where does the restaurant id passed to `FulfillmentActor.Restaurant` come from, and why not from the request?
3. An owner cancels an order whose delivery an agent has claimed. Which aggregates change, and what guarantees they
   change together?
4. Why does cancelling an order that is still awaiting the restaurant return 409, and what should the owner do instead?
5. Why do the owner's request DTOs carry no `[MaxLength]` attribute even though the note is limited to 500 characters?
