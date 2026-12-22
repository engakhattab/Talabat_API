# Phase 6 — Restaurant Owner capability and API (design)

Status: Accepted (owner, 2026-12-22) · Milestone M3 Restaurant Owner · Roadmap Phase 6 · Date 2026-12-22

Source decisions: Phase 6 grilling Q1–Q25 (2026-12-22); spec issue [#68](https://github.com/engakhattab/Talabat_API/issues/68). Blueprint:
`docs/restaurant-owner-and-admin-api-implementation-plan.md` Phases 1–4 and 6; its order-lifecycle parts are superseded
by `specs/011-order-lifecycle/design.md`, and `ROADMAP.md` wins wherever they differ. Domain language: `CONTEXT.md`
(this phase adds **Listed**, **Opening Hours**, **Paused**, **Open**, **Unavailable** and **Removed**).

## Problem Statement

Restaurants cannot run their own business on the platform.

- Every order waits for an Admin: since Phase 2 the Admin accepts, rejects, starts preparing, marks ready and cancels
  orders on the restaurant's behalf. That was the interim acceptor (lifecycle design D11) until the Restaurant Owner
  exists.
- Nothing links a person to a restaurant. `Restaurant` has no owner, and although the `RestaurantOwner` user type and
  role exist, no code path can grant it.
- The restaurant has no way to say "we are slammed, stop sending orders" short of disappearing from the platform, and
  no way to change its opening hours, its description, its prices or its menu.
- There is no API a Restaurant Owner app could call: no restaurant-side reads of incoming orders, no owner audience,
  scope or client in Identity.
- The host plumbing (scope handler, error mapping, exception handler) is now copied in three hosts; a fourth host would
  make a fourth copy.

## Solution

A Restaurant Owner signs in through Identity with a new owner SPA client and calls a new, separate Owner API host. The
owner sees the restaurants they own, a live board of the orders each restaurant is working on, and a paged history.
From the board they accept, reject, start preparing, mark ready or cancel an order — through the same use cases the
Admin already uses, acting as the restaurant. They can pause and resume taking new orders, edit the opening hours and
description, and maintain their products: add, edit, mark unavailable or available, and remove.

Ownership is a property of the restaurant (at most one owner per restaurant; an owner may own many). Every owner read
and command is scoped to the caller's restaurants: anything else does not exist for them (404). The capability is
re-read from the database on every request, so a revoked owner loses access at once (403).

Customers see the effect without any contract change: a paused restaurant shows as not open and refuses checkout,
removed products vanish from the menu, and price changes apply at the next checkout.

Admin onboarding of restaurants and ownership assignment come in Phase 8; until then the E2E provisioner creates a test
Restaurant Owner of Cairo Grill.

## User Stories

### Signing in and access

1. As a Restaurant Owner, I want to sign in to the owner app with my platform account, so that I can run my restaurants
   without asking an Admin.
2. As a Restaurant Owner, I want my sign-in to give me a token for the Owner API only, so that a leaked owner token
   cannot be used against the Customer, Delivery or Admin APIs.
3. As a Restaurant Owner app, I want the ID token to carry the user's role, so that I can tell an owner from a
   non-owner right after sign-in.
4. As the platform, I want a Customer, Delivery Agent or Admin token to be refused by the Owner API before any owner
   logic runs, so that no other role can reach owner routes.
5. As the platform, I want an owner whose capability was revoked to be refused (403) on the next request even if their
   token is still valid, so that revocation takes effect immediately.
6. As a person who is both a Customer and a Restaurant Owner, I want to use both apps with the same account, so that I
   do not need two identities.
7. As a Restaurant Owner who owns no restaurant yet, I want to see an empty list rather than an error, so that the app
   can tell me to contact the platform.

### My restaurants

8. As a Restaurant Owner, I want to list the restaurants I own, so that I can choose which one to work on.
9. As a Restaurant Owner, I want to see for each restaurant whether it is listed, paused and open right now, and its
   opening hours, so that I understand what customers currently see.
10. As a Restaurant Owner, I want to open one of my restaurants' details, so that I can review its profile and settings.
11. As a Restaurant Owner, I want another owner's restaurant to be not found (404) for me, so that I cannot discover or
    act on restaurants that are not mine.
12. As a Restaurant Owner of an unlisted restaurant, I want to still see and manage it, so that I can prepare it while
    the platform keeps it hidden.

### Orders board and history

13. As a Restaurant Owner, I want an active board of the orders my restaurant is working on (awaiting my decision,
    accepted, preparing, ready for pickup), oldest first, so that I handle orders in the order they arrived.
14. As a Restaurant Owner, I want each board entry to show the order id, the time placed, the items, the total and the
    fulfillment status, so that the kitchen knows what to cook.
15. As a Restaurant Owner, I want to see the customer's first name only, so that I can call out the order without
    seeing the customer's address or phone.
16. As a Restaurant Owner, I want to see the delivery status and the Delivery Agent's first name once an agent has
    claimed the delivery, so that I know who to hand the food to.
17. As a Restaurant Owner, I want a paged history of my restaurant's finished orders (handed over, rejected, cancelled),
    newest first, so that I can look back at past orders.
18. As a Restaurant Owner, I want history entries to show who cancelled and the reason code (and the note), so that I
    understand why an order ended.
19. As a Restaurant Owner, I want to open one order's details, so that I can see every line, price and status.
20. As a Restaurant Owner, I want another restaurant's order to be not found (404) for me, so that order ids cannot be
    enumerated.
21. As a Restaurant Owner app, I want to refresh the board by polling, so that new orders appear without a page reload
    (there is no push yet).
22. As a Restaurant Owner app, I want paging to follow the platform's rules (page ≥ 1, page size 1–50, real totals), so
    that history paging behaves like everywhere else.

### Acting on orders

23. As a Restaurant Owner, I want to accept an order awaiting my decision, so that it is prepared and offered to
    Delivery Agents.
24. As a Restaurant Owner, I want to reject an order awaiting my decision with a rejection reason code (and a note,
    required for `Other`), so that the customer learns why.
25. As a Restaurant Owner, I want to start preparing an accepted order, so that the customer sees progress.
26. As a Restaurant Owner, I want to mark an order ready for pickup, so that the Delivery Agent can collect it.
27. As a Restaurant Owner, I want to cancel an order I accepted but have not handed over, with a restaurant cancellation
    reason code, so that a kitchen problem ends the order properly; its delivery is cancelled and any claimed Delivery
    Agent becomes available again.
28. As a Restaurant Owner, I want an action that the order's current state does not allow to be refused with a clear
    conflict, so that I never put an order in an impossible state.
29. As a Restaurant Owner, I want a reason code from another action's list (e.g. `KitchenIssue` to reject) to be refused,
    so that reasons stay meaningful.
30. As a Restaurant Owner, I want my action to lose cleanly (409, re-read) when an Admin or the customer changed the
    order at the same moment, so that two people never overwrite each other.
31. As the platform, I want every owner action recorded with the restaurant as the actor (and Admin actions still
    recorded as Admin), so that history tells who did what.
32. As a Restaurant Owner, I want to be unable to cancel an order after the hand-over, so that problems after pickup go
    through delivery failure as designed.

### Open, closed and paused

33. As a Restaurant Owner, I want to pause my restaurant, so that no new orders arrive while I catch up.
34. As a Restaurant Owner, I want to resume my restaurant, so that orders arrive again.
35. As a Restaurant Owner, I want pausing to leave in-flight orders untouched, so that I still finish what I accepted.
36. As a Restaurant Owner, I want pausing or resuming twice to be harmless, so that a double tap does not show an error.
37. As a Restaurant Owner, I want to edit my opening hours (one daily range, which may cross midnight), so that
    customers see when I take orders.
38. As a Restaurant Owner, I want an opening-hours range whose start equals its end to be refused, so that I cannot
    accidentally close for the whole day.
39. As a Restaurant Owner, I want to be unable to change whether my restaurant is listed, so that the platform's
    decision stays with the Admin.
40. As a Customer, I want a paused restaurant to still appear in the list but show as not open, so that I know it
    exists but is not taking orders now.
41. As a Customer, I want checkout from a paused restaurant to be refused as closed, so that I am not charged for an
    order nobody will cook.

### Catalog

42. As a Restaurant Owner, I want to edit my restaurant's description, so that customers read an up-to-date profile.
43. As a Restaurant Owner, I want my restaurant's name and pickup address to stay under the Admin's control, so that
    the restaurant's identity and the delivery logistics are not changed by accident.
44. As a Restaurant Owner, I want to see my full catalog including unavailable products, so that I can manage it.
45. As a Restaurant Owner, I want to add a product with a name, description and price, so that customers can order it.
46. As a Restaurant Owner, I want a product name already used by another product of my restaurant to be refused, so
    that my menu has no duplicates.
47. As a Restaurant Owner, I want to edit a product's name, description and price, so that my menu stays correct.
48. As a Restaurant Owner, I want to mark a product unavailable and available again, so that customers see it but cannot
    order it while it is out.
49. As a Restaurant Owner, I want to remove a product for good, so that it disappears from my catalog and the menu.
50. As a Restaurant Owner, I want to reuse a removed product's name for a new product, so that removing does not block
    a name forever.
51. As a Restaurant Owner, I want an action on a removed product to be not found, so that a removed product cannot come
    back by accident.
52. As a Customer, I want removed products to vanish from the menu, so that I only see what I can order.
53. As a Customer, I want a removed or unavailable product already in my cart to be reported at checkout as unavailable,
    so that I can fix my cart.
54. As a Customer, I want my cart to show and checkout to charge the current price, so that I pay what the restaurant
    asks today.
55. As a Restaurant Owner, I want two simultaneous saves on my restaurant to end with one of them refused (409), so that
    a stale write is noticed instead of silently mixed in.
56. As a Restaurant Owner, I want invalid input (missing name, non-positive price, over-long text) refused with a
    validation error, so that bad data never reaches the menu.

### Platform, contract and fixtures

57. As the frontend developer, I want the Owner API's OpenAPI contract committed and parity-tested against the running
    host, so that Phase 7 can generate its client from a trustworthy file.
58. As the frontend developer, I want the Customer, Delivery and Admin contracts to stay byte-identical, so that no
    existing app breaks.
59. As the owner of this project, I want one command to give me a test Restaurant Owner who owns Cairo Grill, so that
    the Phase 7 E2E suite can sign in as a real owner.
60. As the owner of this project, I want the test owner's password to come only from an environment variable, so that
    no credential is committed.
61. As the owner of this project, I want `prepare` to leave Cairo Grill listed and not paused, so that every E2E run
    starts from a restaurant that takes orders.
62. As a maintainer, I want the shared host plumbing in one library, so that an error-mapping fix lands once for all
    four hosts.
63. As a maintainer, I want the shared library to depend on the Application layer only, so that the architecture rules
    still hold.
64. As a maintainer, I want a manual PKCE sign-in against the running Owner host recorded as gate evidence, so that the
    real browser flow is proven before Phase 7 starts.

## Implementation Decisions

### Hosts and shared plumbing

- **`Talabat.Api.Shared`** (T1): a new class library holding the plumbing now duplicated in the Customer, Delivery and
  Admin hosts — scope requirement and handler, the `UseCaseResult` → ProblemDetails mapping, the global domain-exception
  handler, and the generic part of the persisted-capability authorization handler. It references only
  `Talabat.Application` plus the ASP.NET Core framework, never `Talabat.Infrastructure`. Host-specific policy-name
  constants stay in each host. The move is behaviour-preserving: all three contracts stay identical.
- **New host `Talabat.RestaurantOwner.API`** (owner decision Q2, blueprint D1), separate from the Admin host because
  the trust levels differ. Its own JWT audience `talabat.owner.api`, scope `owner.api`, CORS origin
  `http://localhost:4500`, launch profile and `.claude/launch.json` entry.
- **Access policy**: authenticated + `owner.api` scope + `RestaurantOwner` role + a persisted-capability check that
  re-reads the user's capability from the database asynchronously (the Admin host's handler pattern, not the blueprint's
  action filter D12). A revoked capability fails authorization → **403** (Q12). The caller's identity comes only from
  the token `sub` via `ICurrentUser`; no route takes a user id.
- No restaurant ids or permissions in the token (blueprint D6). Ownership is resolved server-side per request.

### Identity

- New API scope `owner.api`, API resource `talabat.owner.api`, and SPA client `talabat-owner-spa`: authorization code +
  PKCE, no secret, redirect `http://localhost:4500/signin-callback`, post-logout `http://localhost:4500/signout-callback`,
  CORS origin `http://localhost:4500`, allowed scopes `openid`, `profile`, `roles`, `owner.api` and `offline_access`,
  the same token lifetimes and sliding refresh as the Delivery client, and user claims always included in the ID token
  so the `role` claim is present (the Phase 5 B3 lesson, issue #65).
- The profile service emits only `sub` and `role` for owners (no restaurant claim).

### Domain

- **User**: a `GrantRestaurantOwner` capability transition (idempotent). Capability changes go only through
  `IUserCapabilityService` (new `GrantRestaurantOwnerAsync`), which keeps the role in sync and refreshes the security
  stamp (blueprint D8). Revocation and Admin-facing grant endpoints are Phase 8.
- **Restaurant ownership**: `Restaurant` gains a nullable owner (a user id; at most one owner per restaurant, one owner
  may own many — Q3) and an `AssignOwner` transition. Assigning the same owner again is a no-op.
- **Restaurant concurrency**: `Restaurant` gains a `RowVersion`. Every catalog or settings write on a restaurant —
  including a change to one of its products — changes that version, so two simultaneous saves on the same restaurant
  end with one `409 ConcurrencyConflict`. No client-supplied version token in v1 (Q10).
- **Open, closed, paused** (Q5, Q13): `IsActive` keeps its meaning **Listed** (Admin only). New **Paused** state with
  `Pause` and `Resume` transitions, both idempotent, no reason code, no expiry. A restaurant is **Open** only when
  listed, within its Opening Hours and not paused. Pausing never touches existing order fulfillments.
- **Opening Hours** (Q15): an `UpdateOpeningHours` transition over the existing single daily `TimeRange` (Cairo time;
  may cross midnight; start equal to end refused). No per-weekday schedule, no "24 hours".
- **Profile**: an `UpdateDescription` transition. Name and pickup address stay Admin-only (Q6).
- **Products** (Q6, Q14): `AddProduct` (existing) plus edit of name, description and price, the existing
  available/unavailable transitions, and a new `RemoveProduct` that marks the product **Removed** permanently. A removed
  product is excluded from the catalog, from `FindProduct`-style lookups used by cart and checkout, and from the
  duplicate-name rule; any transition on it fails as product-not-found. Duplicate names are compared case-insensitively
  among non-removed products, on add and on rename.
- **Checkout** (Q13): the checkout domain service treats a paused restaurant exactly like one outside its opening hours
  (`RestaurantClosed` → 422). An unlisted restaurant keeps failing with `RestaurantInactive`. A cart line whose product
  was removed is reported in `unavailableItems` like a missing product. Carts keep no price snapshot: checkout charges
  the current price, with no price-changed outcome (Q19).

### Application

- **Owner reads through a read-side query service** `IRestaurantOwnerQueries` (Q21, blueprint D9): Application
  contract, EF `AsNoTracking` projections in Infrastructure; never returns aggregates, never writes, pages in SQL with
  real totals via `PageRequest`. Reads:
  - **My restaurants**: id, name, listed, paused, open now, opening hours. Empty list when the owner owns none.
  - **Restaurant details**: the above plus description and pickup address (read-only).
  - **Catalog**: the restaurant's non-removed products with id, name, description, price, available, image URL.
  - **Active board** (Q8): orders of one owned restaurant whose fulfillment is `AwaitingRestaurant`, `Accepted`,
    `Preparing` or `ReadyForPickup`, oldest first, not paged. Each entry: order id, placed at, Acceptance Deadline
    (T8, #86: the stored `OrderFulfillment.AcceptanceDeadline` in UTC, never recalculated; always returned, although it
    matters only while the order is `AwaitingRestaurant`; nothing acts on it before Phase 11), item lines, total,
    fulfillment status, customer first name, delivery status (none before acceptance) and Delivery Agent first name
    (none before a claim).
  - **History**: the same restaurant's orders whose fulfillment is `HandedOver`, `Rejected` or `Cancelled`, newest
    first, paged; adds cancelled-by, reason code and note;
    no Acceptance Deadline.
  - **Order details**: one order of any owned restaurant, with the same fields as a history entry.
  - **First names** (Q20): the first word of the user's full name, computed in the projection. No address, phone,
    email or full name of the customer or the agent is ever returned to an owner (Q7).
- **Ownership is a scoped read, never a policy** (blueprint D5): every restaurant-scoped use case loads the restaurant
  only if it is owned by the caller; every order-scoped one resolves the order's restaurant and checks it is owned by
  the caller. A miss is **404** with the existing not-found codes, identical for "does not exist" and "not yours".
- **Fulfillment commands** (Q11): owner use cases wrap the existing accept, reject, start-preparing, mark-ready and
  cancel handlers with the actor `FulfillmentActor.Restaurant(restaurantId)` after the ownership check. No lifecycle
  rule is rewritten: the transition table, reason-code lists (lifecycle design D13), cancellation matrix (D7, restaurant
  cancel after acceptance allowed until the Hand-over; the delivery is cancelled and the agent freed in one
  transaction) and RowVersion conflicts behave exactly as for the Admin. The recorded actor is the restaurant.
- **Catalog and settings commands**: pause, resume, update opening hours, update description, add product, update
  product, mark available, mark unavailable, remove product — each an ownership-scoped load of the restaurant, one
  domain transition, one save.
- **Validation** stays three-tier (blueprint D14): DTO attributes (400), handler preconditions, domain guards mapped by
  `DomainExceptionMapper`. No new validation package.

### API contract (Owner host)

- Restaurant-scoped routes under `/api/owner/restaurants`:
  - `GET /api/owner/restaurants` — my restaurants
  - `GET /api/owner/restaurants/{restaurantId}` — details
  - `GET .../{restaurantId}/orders/active` — active board
  - `GET .../{restaurantId}/orders/history?page&pageSize` — history
  - `POST .../{restaurantId}/pause`, `POST .../{restaurantId}/resume`
  - `PUT .../{restaurantId}/opening-hours`, `PUT .../{restaurantId}/description`
  - `GET .../{restaurantId}/products`, `POST .../{restaurantId}/products`
  - `PUT .../{restaurantId}/products/{productId}`, `POST .../products/{productId}/mark-available`,
    `POST .../products/{productId}/mark-unavailable`, `DELETE .../products/{productId}` (removes; soft)
- Order-scoped routes, mirroring the Admin host's `/api/orders/{orderId}/*`:
  - `GET /api/owner/orders/{orderId}`
  - `POST /api/owner/orders/{orderId}/accept|reject|start-preparing|mark-ready|cancel` (reject and cancel take a reason
    code and an optional note, required for `Other`)
- Errors are ProblemDetails with a root `errorCode`, using the existing categories (400, 403, 404, 409, 422). Enums are
  described as string enums.
- The contract is committed as the Owner host's `owner-api.json` and parity-tested (whole-document semantic comparison,
  missing file fails), like the other three hosts. It is **not** copied to the frontend in this phase (Q23); Phase 7's
  first frontend ticket copies it and generates `api-owner`. The Customer, Delivery and Admin contracts do not change.

### Persistence

- Three additive migrations, one per ticket that changes the schema, generated with the Customer API as the startup
  project (Q22, blueprint D15): `AddRestaurantOwnership` (owner column with a foreign key to the users table and an
  index, plus the restaurant row version), `AddRestaurantPause`, `AddProductRemoval`. No backfill; existing seeded rows
  stay valid (unowned, not paused, not removed). The local `talabat` database is not dropped.
- The restaurant list for customers keeps filtering on Listed only; paused restaurants stay in it.

### E2E provisioner

- `prepare` also creates or repairs a marker-owned test Restaurant Owner (email from configuration
  `E2E:Provisioning:RestaurantOwnerEmail`, password only from the `E2E_OWNER_PASSWORD` environment variable; without it
  the owner exists but cannot sign in), grants the capability through `IUserCapabilityService`, makes them the owner of
  restaurant 1 "Cairo Grill", and leaves Cairo Grill listed and not paused (Q16). Idempotent; the JSON output gains the
  owner's id and email and the owned restaurant id, never a password.
- `advance-order` keeps acting as the Admin. A fixture that restores catalog edits is decided in the Phase 7 grilling.

## Testing Decisions

- Good tests drive public entry points and assert on observable results (HTTP status, response JSON, ProblemDetails
  `errorCode`, persisted state read back through the API or the database), never on internal helper calls. Test-first:
  each ticket names its cases, commits them failing, then makes them pass. Tests are never weakened, skipped or deleted.
- **Seam 1 — Owner API over HTTP** (new `Talabat.RestaurantOwner.API.Tests`, test host with a test authentication
  handler on SQL Server — prior art: the Admin API test factory and test auth handler, and the Admin order acceptance,
  rejection, preparation and cancellation tests). Covers:
  - access matrix: no token 401; wrong scope or role 403; capability revoked in the database 403; non-owner role 403;
  - ownership: another owner's restaurant, order, or product 404 on every route (prior art: Customer API ownership
    tests and the Delivery ownership tests);
  - my restaurants (including empty), details, catalog, active board (states, order, fields, first names, delivery
    status and agent first name), history (paging, totals, reason codes), order details;
  - the five commands with their transition, reason-code and 409 rules, restaurant cancel after acceptance freeing the
    agent and cancelling the delivery, cancel after Hand-over refused;
  - pause/resume (idempotent), opening hours (start = end refused), description;
  - product add / edit / availability / remove, duplicate names, removed-name reuse, removed product 404;
  - restaurant RowVersion conflict → 409;
  - contract parity against the committed `owner-api.json` (prior art: the existing OpenAPI contract comparison tests).
- **Seam 2 — Owner API with real signed tokens** (prior art: the Customer API real-token pipeline tests): correct
  audience, scope and role pass; wrong audience or scope fails; the persisted capability is re-read.
- **Seam 3 — Customer API over HTTP** (existing tests: catalog and checkout endpoint tests): a paused restaurant is
  listed with `isOpen: false` and its checkout returns 422 `RestaurantClosed`; removed products are absent from the
  menu and reported in checkout's `unavailableItems`; Customer contract parity still green.
- **Seam 4 — Domain unit tests** (prior art: the `Delivery` and `OrderFulfillment` domain tests): `AssignOwner`,
  `GrantRestaurantOwner`, pause/resume, opening hours, description, product edit, remove and name uniqueness, and the
  checkout domain service's paused and removed cases.
- **Seam 5 — Identity and provisioner**: Identity configuration tests for the owner client, scope and resource, and the
  ID token carrying `role` (prior art: the Identity server configuration tests); provisioner tests on SQL Server for
  the test owner fixture — created, repaired, idempotent, no password without the environment variable, Cairo Grill
  owned, listed and not paused, no credentials in the output (prior art: the existing E2E provisioning tests).
- **T1** adds no seam: the existing Customer, Delivery and Admin host tests and contract parity are its proof, plus an
  architecture test that the shared library references only the Application layer and no host references another host.
- The query service has no separate seam; it is covered through Seam 1 on SQL Server.

## Out of Scope

- Admin endpoints to onboard restaurants, assign or change ownership, and grant or revoke the Restaurant Owner
  capability (Phase 8).
- Restaurant staff accounts; multiple owners per restaurant.
- Image upload or editing image URLs; per-weekday schedules; "open 24 hours"; timed pause or pause reasons.
- A price snapshot on the cart or a price-changed checkout outcome.
- Push notifications or SignalR; the owner app polls (Phase 11 brings events).
- Changes to the reason-code lists (Phase 7 reviews them, additively).
- Owner release of a Delivery Agent (agents and Admins release).
- A catalog-restore E2E fixture (decided in the Phase 7 grilling).
- Copying the Owner contract to the frontend or any frontend change.
- Refactoring the Customer and Delivery hosts' existing `ICurrentUser` (only the shared plumbing moves).

## Further Notes

- Tickets, strictly sequential: **T1** `Talabat.Api.Shared` → **T2** ownership and capability (+ `AddRestaurantOwnership`,
  test owner fixture) → **T3** Owner host, Identity client/scope/resource, access handler, my restaurants, real-token
  tests, contract → **T4** order reads → **T5** fulfillment commands → **T6** pause/resume and opening hours
  (+ `AddRestaurantPause`, Customer browse/checkout) → **T7** catalog editing (+ `AddProductRemoval`, menu and checkout)
  → **T8** Acceptance Deadline on the active board (added 2026-12-22, #86) → **Gate**.
- Integration branch `feature/phase-6-restaurant-owner` off `main`; one task branch and PR per ticket into it; one gate
  PR into `main`, merged by the owner. Merge commits only, CI green. Each ticket runs in its own session, which must use
  the `tdd` skill, and ships `docs/learning/P6-<ticket>-technical-walkthrough.md`.
- Gate: ownership tests (foreign resources → 404) and owner real-token tests green in CI; owner contract committed and
  parity-tested; other contracts unchanged; manual PKCE sign-in with the fixture owner against the running Owner host
  recorded as evidence; `CLAUDE.md` and `ROADMAP.md` updated.
- No ADR: the hard-to-reverse choices (separate host, ownership on the restaurant) are recorded in the blueprint (D1,
  D2); the rest is recorded here.
