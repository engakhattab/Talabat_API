# Phase 8 — Admin operations (design)

Status: Accepted (owner, 2026-12-30) · Milestone M4 Admin · Roadmap Phase 8 · Backend only

Source decisions: Phase 8 grilling Q1–Q34 (2026-12-29 and 2026-12-30). Blueprint:
`docs/restaurant-owner-and-admin-api-implementation-plan.md` Phase 7. `ROADMAP.md` and this file win where they differ
from it. ADRs: [0003](../../docs/adr/0003-use-cases-write-the-record.md),
[0004](../../docs/adr/0004-availability-as-periods.md). Domain language: `CONTEXT.md`; this phase adds **Readiness**,
**First Opening**, **Resolution**, **Stuck Order**, **Handling**, **Record** and **Business Day**, and changes
**Listed**. Screens: Otlob boards 40–44 (Admin) and 37 (Owner) in the frontend repository.

## Problem

An Admin can act on one order if they already know its number, and can answer agent applications. That is all.

- Nothing shows which orders need a person, so a forgotten order stays forgotten.
- Nothing says who did what. An Admin action carries no Admin id, and a release erases the claim and arrival times.
- A failed delivery can't be settled. An agent whose phone dies after pickup stays Busy forever.
- A restaurant can be added only by a seed or by SQL, and no API accepts a photo or a document.
- The Admin charts and the owner's receipt have no figures. Past agent availability isn't stored, so it can't be
  worked out later.
- The first Admin is created with hand-written SQL.

## Solution

The Admin API gains lists and details for orders, people, restaurants, agents and the Record, a list of Stuck Orders,
and the missing actions. The Owner API gains photos, Readiness, First Opening and the daily receipt. The Delivery API
gains an applicant's papers and applying again. There is still one Admin role with no finer permissions, reads go
through query services (blueprint D9), and apps poll (SignalR is Phase 11).

## Decisions

### Availability log (T1, Q14, Q16, Q18)

- Every change between `Offline`, `Available`, `Busy` and `Suspended` ends one period and starts the next, in the same
  transaction as the change. A period has the agent, the state, a start, a last-seen time (or none) and an end (or none).
  An agent has at most one open period, enforced by a unique index.
- Periods are written when the user is saved (ADR-0004), so no use case can forget one.
- Any request an approved agent makes to the Delivery API sets the last-seen time of the open period, at most once a
  minute. It never touches the user row: that row's version guards claims, and a poll must not make a claim fail.
- **15-minute rule, `Available` only.** When a request arrives more than 15 minutes after the last-seen time, the old
  period ends at that time and a new `Available` period starts now. A `Busy` period has no such rule: an agent on the
  road has a locked screen. While there is no last-seen time the 15 minutes run from the period's start, and the old
  period ends there. (Added by T1: an agent freed by an Admin at night would otherwise count until the morning.)
- **What counts as capacity:** all of a `Busy` period; an `Available` period from its start to its last-seen time, also
  while it is still open, never to "now". An `Available` period with no last-seen time counts for nothing. That is the
  case after an Admin frees an agent: an Admin's action is not the agent being seen.
- Deactivating an `Available` agent sets them `Offline` and ends the period in the same transaction.
- The migration opens one period per approved agent in their current state, starting at the migration.
- Accepted cost: an `Available` agent whose phone stays locked for more than 15 minutes isn't counted.
- The Delivery app needs no change. It polls the queue every 20 s and the active delivery every 10 s while on screen. It
  never sends a location, so location can't be the signal.

### The Record (T2, Q2, ADR-0003)

- One entry per Admin action, and per claim and release by anyone. It holds the time, who (an Admin, an agent, or the
  operator for the command below), the action, the order, delivery, restaurant and person it is about, and the reason
  code and note. Entries are only ever added.
- The use case writes the entry in its own transaction: no entry without the action, no action without the entry.
- The actor's id comes from the token. `FulfillmentActor.Admin` and the Admin release carry the Admin's id.
- Opening an applicant's paper writes an entry (Q23). Other viewing doesn't.
- The Record is a paged list, newest first, filtered by person, order, restaurant, action and dates. An order's details
  show its own entries, which is where the release history comes from.

### The first Admin (T2, Q15)

- `--bootstrap-admin <email>` in `Talabat.Identity`, allowed in Production. The account must already exist. It never
  reads, sets or prints a password. It refuses when an active Admin exists, goes through `IUserCapabilityService`, and
  writes to the Record as the operator. It replaces the manual SQL in `docs/admin-first-user-bootstrap.md`.
- The development-only approve and reject routes in `Talabat.Identity` are removed; the Admin API has had them since
  Phase 2.

### Orders (T3, Q23)

- A paged list with filters: customer status, restaurant, agent, dates, and "stuck" from T4a.
- One order: lines, total, customer, restaurant, agent, address, the two timelines (kitchen and delivery) with their
  times, the reason code and note, the Resolution, and its Record entries.
- Admins see full names, phones, emails and delivery addresses. A restaurant has no phone, so "call the kitchen" is the
  owner's number, and null when there is no owner or number.

### Stuck Orders and Handling (T4a, T4b, Q3, Q7, Q17)

Worked out on read and never stored. The limits are configuration. An order has at most one problem, because each needs
a different state.

| Problem | State | Stuck when |
|---|---|---|
| `KitchenNotAnswering` | Fulfillment `AwaitingRestaurant` | Its Acceptance Deadline has passed |
| `KitchenSlow` | Fulfillment `Accepted` or `Preparing` | 30 min since acceptance |
| `NoAgent` | `ReadyForPickup`, delivery `PendingAssignment` | 5 min since ready, or since the release if that is later |
| `AgentNotArrived` | `ReadyForPickup`, delivery `Assigned` | 15 min since the claim, but not before ready |
| `FoodNotPickedUp` | `ReadyForPickup`, delivery `ArrivedAtRestaurant` | 10 min since ready or arrival, whichever is later |
| `DropOffLate` | Delivery `PickedUp` or `OutForDelivery` | 45 min since pickup |
| `DeliveryFailed` | Delivery `Failed` | At once, until it has a Resolution |

- An agent who claimed early and is already at the kitchen is never `AgentNotArrived`.
- The list is oldest problem first, with the problem, when it began, and who is Handling it. A problem begins when the
  order becomes stuck, so `AgentNotArrived` never begins before the food is ready.
- Each row also says since when the order has waited at that step, so a screen can show the minutes (owner, 2026-12-31).
- **Handling is a sign, not a lock.** An Admin takes it, or gets it by acting on the order. It ends when the order is no
  longer stuck, or 15 minutes after that Admin's last step. Any Admin may still act.
- Taking an order that someone else is Handling needs an explicit take-over; without it the answer is
  `409 OrderAlreadyHandled` with the name. Two Admins who press at the same moment can't both believe they have it.
- A take-over says who it is from. If a third Admin has taken the order since, the answer is again `409` with the new
  name. (Added by T4b.)
- Handling isn't stored. An Admin's last step on an order is their newest entry about it in the Record, which every
  action already writes, so an action can't forget to put the name on. (Added by T4b.)
- An action that itself makes the order stuck puts no name on it, such as reporting a failure for an agent before the
  drop-off is late. (T4b's rule, noted here by T5b.)
- Tonight's counts: orders moving by stage, agents free and on the road, applicants waiting, and restaurants not yet
  opened (added by T7, which first stores that fact). "Free" uses the 15-minute rule.

### Acting for others (T5a, T5b, Q4–Q6, Q27, Q28)

- **Send an agent:** an Admin assigns an unclaimed delivery to an agent, who isn't asked and can still release it.
  "Release Hassan, send Dalia" is one transaction: if Dalia can't take it, Hassan keeps it.
- Only `Available` agents seen in the last 15 minutes are offered, most recently seen first. Anyone else is refused with
  `409 AgentNotSeenRecently`, or the existing `409` when they aren't `Available`.
- `GET /api/agents` lists every approved agent. `free=true` is the choice for sending, by the same rule as "free" in
  Tonight's counts. (Added by T5a.)
- A replacement names the agent it releases. If someone else holds the delivery by then, the answer is `409` and nobody
  is released; if nobody does, the chosen agent is sent. (Added by T5a.)
- **After pickup,** an Admin may mark a delivery failed or delivered on the agent's behalf. The agent becomes
  `Available`. This revises BR-DEL-018, where only the assigned agent could fail a delivery.
- An Admin may mark a delivery delivered from `PickedUp` too, since an agent whose phone died may never have reported
  setting out. That step then has no time. The agent's own completion still needs it first. (Added by T5b.)
- Delivering or failing a delivery that is over is refused with `409 DeliveryTerminalStateException`, also for the agent,
  whose app may not know yet that an Admin ended it. (Added by T5b.)
- **Resolution:** one per failed delivery, never edited: `CustomerReordered`, `CustomerNoLongerWantsIt`,
  `CustomerNotReached` or `Other` (note required). The delivery stays `Failed`. No refund, second trip or replacement
  order: there are no payments, an order is immutable and it has one delivery.
- The order's details show the Resolution; its entry in the Record says who recorded it and has the note, not the
  outcome. (Added by T5b.)

### People and search (T6, Q12, Q18, Q24)

- List and details; activate and deactivate; grant and revoke Admin; revoke Restaurant Owner. No delete: deactivating is
  enough and can be undone. Everything goes through `IUserCapabilityService`.
- Refused with `409`:
  - deactivating or revoking the last active Admin, or yourself. The check must hold when two Admins do it at once.
  - deactivating a Busy agent, or the owner of a listed restaurant.
  - revoking Restaurant Owner while the person owns any restaurant.
- A customer with open orders can be deactivated; the orders carry on.
- The search box is one endpoint with up to 5 orders (exact number), 5 people (name, phone or email) and 5 restaurants
  (name).

### Restaurants (T7, Q8, Q19, Q20)

- An Admin adds a restaurant with a name, pickup address, short description and, optionally, an owner. It starts
  unlisted and never opened. The Admin can edit the name and address, and never the hours, menu or photos.
- A new restaurant has no confirmed hours. The Owner contract keeps `openingHours` as it is; "hours have been set" is a
  separate stored fact, true after the owner's first save.
- **Owner:** the person signs up as a customer; the Admin finds them and assigns them, which also grants the role. An
  owner can be replaced at any time and open orders move with the restaurant. Removing the owner without a replacement is
  refused while the restaurant is listed.
- **Listing:** after the First Opening only an Admin lists and unlists. An Admin can't list a restaurant that has never
  opened. Unlisting stops new orders only (lifecycle design G7).
- The migration marks existing restaurants as already opened, with their hours set. The two seeded ones keep working
  without an owner.
- The list shows open state, orders in progress, and the figures from T11a.

### Files and photos (T8, Q10, Q21)

- An Application interface stores, reads and deletes files; Infrastructure implements it on a configured folder.
  Phase 12 moves it to cloud storage. Public photos and private papers are kept apart.
- Only the owner uploads the restaurant's photo and dish photos. JPEG, PNG or WebP up to 5 MB, decided by content, never
  by name or declared type. Each is re-encoded to WebP, at most 1600 px on the long side, which removes the GPS position.
- The Customer API serves photos, as it does today, and stored paths keep their meaning, so the Customer contract
  doesn't change. A replaced photo is deleted after the save.
- **Before T8 adds an image package, the owner approves it and its licence.** No package is chosen yet.

### Readiness and First Opening (T9, Q8, Q9)

- Four parts: an owner; hours set; at least 3 available dishes; a restaurant photo and at least 3 dishes with a photo.
  The Admin and Owner APIs return each part and its counts.
- The owner opens the restaurant once all four are complete; otherwise `409 RestaurantNotReady`. It becomes Listed.
- Checked only at the First Opening. Removing a dish later never closes a restaurant, and an owner can't undo an Admin's
  unlisting.

### Applicants' papers (T10, Q11, Q22)

- An applicant uploads, sees the state of, and replaces their own papers through the Delivery API while pending: driving
  licence, vehicle papers and photo; for a bicycle, only the photo. JPEG, PNG or PDF up to 10 MB, checked by content like
  photos, and stored as sent.
- Only the Admin API serves them, as a download that browsers don't cache or guess the type of.
- Admins see which papers are missing. Approving without them needs a note, because the upload screen arrives in Phase 9.
- Rejecting needs a reason, which the applicant reads through the Delivery API. It deletes the papers. The person may
  apply again.
- Not included: working days, areas, a personal message, and reading expiry dates (board 43).

### Notes (Q29)

A note is required for: rejecting an application, approving with papers missing, suspending an agent, deactivating a
person, unlisting a restaurant, marking a delivery failed or delivered for an agent, and the reason or outcome code
`Other`. It is optional for every other action. Reject and suspend take no body today, so those two Admin routes change;
no app uses them yet.

### Figures and the receipt (T11a, T11b, Q13, Q25, Q26)

- A Business Day runs 05:00 to 05:00 Cairo time, and an order belongs to the one it was placed in. Figures are calculated
  live over the last 7 or 30 complete Business Days.

| Figure | Rule |
|---|---|
| Orders each hour | Orders placed in that hour, averaged per day |
| Agents' capacity | Counted agent time in that hour ÷ 60 min × 2 orders (configurable), averaged per day over the same days |
| Ended early | Rejected, cancelled and failed orders, by reason code, of all orders placed |
| Waits on the counter | Average from ready to Hand-over, by restaurant |
| Answers in | Average from placed to accepted or rejected |
| Cooks in | Average from accepted to ready |
| Says no | Orders rejected or cancelled by the restaurant ÷ orders placed |

- Days before the availability log began have no capacity. The API says from when it is known, so a chart shows a gap and
  not a zero.
- Steps an Admin did for a restaurant don't count in that restaurant's figures; the Record tells which. Steps from before
  the Record count as the restaurant's.
- **Receipt** (Owner API, one restaurant, any Business Day up to today): orders cooked (handed over, also when the
  delivery later failed), food sold in EGP for those orders, orders refused, average counter time, orders each hour, the
  top 3 dishes, and the dishes without a photo. No advice about ingredients: a rejection doesn't store which dish ran
  out (Phase 16).

### Fixtures (T12, Q30)

- `--e2e-provision prepare-admin` and `restore-admin`, under the same guards as `prepare-delivery`. They run the real use
  cases with the clock set in the past, and create:
  - one order for each of the seven problems, with enough fixture agents to hold them;
  - at least one fixture agent who is `Available` and seen now, so "send an agent" has a valid target;
  - one restaurant ready to open and one barely started;
  - two applicants, one with papers and one without;
  - a fixed week of past orders and availability, so the charts have known numbers.
- "Seen now" lasts 15 minutes. Running `prepare-admin` again refreshes it and keeps the ids of untouched fixtures, so the
  E2E suite runs it right before it starts.
- Fixture people are owned by a marker. The JSON output has ids and emails, never passwords. `restore-admin` ends open
  fixture orders through the real use cases and deletes nothing.

## API contract

Existing Admin routes stay where they are, and new ones follow their style.

| Host | Routes |
|---|---|
| Admin | `GET /api/orders`, `GET /api/orders/{id}`, `GET /api/orders/stuck`, `POST /api/orders/{id}/handling`, `POST /api/orders/{id}/send-agent`, `POST /api/orders/{id}/fail-delivery`, `POST /api/orders/{id}/deliver`, `POST /api/orders/{id}/resolution` |
| Admin | `GET /api/overview`, `GET /api/search`, `GET /api/record`, `GET /api/figures` |
| Admin | `GET /api/people`, `GET /api/people/{id}`, `POST /api/people/{id}/activate`, `POST /api/people/{id}/deactivate`, `PUT` and `DELETE /api/people/{id}/admin`, `DELETE /api/people/{id}/restaurant-owner` |
| Admin | `GET /api/agents` (also the choice for sending), `GET /api/delivery-agent-applications/{userId}/papers/{kind}` |
| Admin | `GET` and `POST /api/restaurants`, `GET` and `PUT /api/restaurants/{id}`, `PUT` and `DELETE /api/restaurants/{id}/owner`, `POST /api/restaurants/{id}/list`, `POST /api/restaurants/{id}/unlist` |
| Owner | Under `/api/owner/restaurants/{id}`: `PUT photo`, `PUT products/{productId}/photo`, `GET readiness`, `POST open`, `GET receipt` |
| Delivery | Under `/api/agent/me/application`: `PUT papers/{kind}`, `POST` to apply again; the application also returns its papers and the rejection reason |

- Every Admin route uses `AdminAccess`. Errors are ProblemDetails with an `errorCode`, and lists use `PageRequest`.
- The Owner and Delivery changes only add. The Customer contract must stay identical.

## Testing

Test-first, through public entry points on SQL Server, as in Phase 6. Each ticket names its cases first. Time is driven by
`IClock`, never by waiting.

- **Access:** every new route gives 401 without a token and 403 for the wrong scope, role or a revoked capability; a
  foreign restaurant is 404 for an owner; an applicant reaches only their own papers.
- **Availability:** a poll never causes a claim conflict; the 15-minute rule applies to `Available` and not `Busy`; an
  open period counts to its last-seen time; a period opened by an Admin counts for nothing; deactivation closes one.
- **Stuck Orders:** each row of the table just before, at and after its limit; the early agent already at the kitchen;
  every fulfillment and delivery pair gives at most one problem.
- **Races:** two Admins take one order; the chosen agent becomes Busy first, and the first agent keeps the delivery; two
  Admins revoke each other.
- **The Record:** for each action, its entry; when the action or the entry fails, neither is saved.
- **Files:** a wrong type with a right name, an oversized file, GPS removed, a path that tries to leave the folder, and
  papers gone after a rejection.
- **Figures:** a small set worked out by hand, with an order at 04:59 and one at 05:00, an evening that crosses midnight,
  and an Admin's answer left out of a restaurant's average.

## Tickets

Strictly sequential. Integration branch `feature/phase-8-admin-operations` off `main`; one branch, PR and session per
ticket, using the `tdd` skill; a walkthrough `docs/learning/P8-<ticket>-technical-walkthrough.md` each; merge commits
only, CI green.

| Ticket | Slice | Needs |
|---|---|---|
| T1 | Availability log and last seen | — |
| T2 | The Record, `--bootstrap-admin`, Identity's development approval routes removed | T1 |
| T3 | Orders list, and one order with both timelines | T2 |
| T4a | Stuck Orders and Tonight's counts | T1, T3 |
| T4b | Handling | T4a |
| T5a | Send an agent | T1, T4b |
| T5b | Fail or deliver for an agent, and Resolution | T4b |
| T6 | People, roles and the search box | T2 |
| T7 | Restaurants: list, add, edit, owner, listing; the count of restaurants not yet opened | T6 |
| T8 | File storage and photos | T7 |
| T9 | Readiness and First Opening | T7, T8 |
| T10 | Applicants' papers, rejection reason, applying again | T2, T8 |
| T11a | Admin figures, also on the restaurant list | T1, T2, T7 |
| T11b | The owner's daily receipt | T8, T11a |
| T12 | `prepare-admin` and `restore-admin` | T1–T11b |
| Gate | Below, then one PR into `main`, merged by the owner | T12 |

## Gate

1. The access tests and workflow tests above are green in CI, with the three races.
2. The Admin, Owner and Delivery contracts are committed and parity-tested; the Customer contract is unchanged.
3. Figures match the numbers worked out by hand.
4. A real Admin sign-in with PKCE against the running Admin host is recorded as evidence.
5. `prepare-admin` and `restore-admin` are idempotent on SQL Server.
6. The Customer, Delivery and Owner apps still pass their own tests with the new contracts.
7. `CLAUDE.md`, `ROADMAP.md`, the business rules (BR-DEL-018 and the new rules) and the access matrix are updated.

## Out of scope

- Maps, distances and areas (Phase 15); ratings (16); "busy" and later arrival times (17); "call for more" and "remind
  the owner" (18); the "nobody answers" step (14).
- Any timed job. Silent agents going `Offline` and unanswered orders being cancelled are Phase 11.
- Finer Admin permissions, deleting people, restaurant staff, invitations, Admin editing of menus or hours.
- Frontend work. Phase 9 copies the contracts.

## Note

The "Current Phase Scope" of `.specify/memory/constitution.md` still describes an old phase and forbids Admin policies.
Phase 6 went ahead under `ROADMAP.md`, and Phase 8 does the same. The permanent principles of the constitution apply.
