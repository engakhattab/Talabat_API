# Talabat Platform — Master Roadmap

**Single source of truth for what happens next.** Strategy: **Order Lifecycle Spine First** (Strategy B) — the
cross-role order lifecycle is designed and built in the backend before any further role application, then each role's
backend and frontend are completed on top of that stable contract.

Covers both repositories: backend `engakhattab/Talabat_API` (this repo) and frontend
`engakhattab/talabat-frontend` (`D:\link-dev\talabat-frontend`). Detailed blueprints are linked per phase; where they
disagree with this file, this file wins. Domain language: [`CONTEXT.md`](CONTEXT.md).

**Design:** the UI has one source of truth, approved by the owner on 2026-12-23 (frontend ADR-0003). The [Otlob design
report](https://github.com/engakhattab/talabat-frontend/blob/master/docs/design/otlob-design-report-2026-12.md) and its
boards say how a screen looks. The frontend
[`DESIGN.md`](https://github.com/engakhattab/talabat-frontend/blob/master/talabat-web/DESIGN.md) holds the exact values
and rules for code. This file says when each part is built: see [Design coverage](#design-coverage).

## Current position

| | |
|---|---|
| **Current milestone** | M4 — Admin |
| **Current phase** | **Phase 8 — Admin operations** (backend) |
| **Completed** | Phase 0, Phase 1, Phase 2, Phase 3 (M1 complete), Phase 4, Phase 5 (M2 complete), Phase 6, Phase 6b, Phase 7 (M3 complete) |
| **Next** | Phase 9 — Admin app (frontend) |

## Working rules (apply to every phase)

1. **Status in every update**: current milestone and phase, completed phases, next phase.
2. **Test-first**: every feature, bug fix or domain transition starts with its named test cases written and committed
   failing (unit, integration, state-machine, API, E2E as relevant). Production code is written only to make them
   pass. Tests are never weakened, skipped or deleted to pass a gate.
3. **Retiring a test**: a test may be rewritten or removed only because an accepted design revises the business rule it
   encodes. The commit names the rule ID, and the replacement test lands in the same red commit.
4. **Backend before frontend**: domain → use cases → API contract (committed OpenAPI, parity-tested) → only then copy the
   contract and regenerate the frontend client → screens. Contract changes are committed separately from feature code.
5. **Git**: zero AI attribution in commits or PRs; merge only with CI green.
   - Single-task phase: one task branch off `main`/`master`, PR via `gh`.
   - Multi-task phase: an integration branch `feature/phase-<n>-<slug>` off `main`; each task gets its own branch and PR
     into it; one final PR into `main` when the phase gate passes, so `main` never holds a half-built phase.
6. **Strictly sequential**: one phase in flight at a time. A phase starts only after the previous phase's gate passes:
   every acceptance criterion, test suite and contract check green, and the owner has accepted any design decisions.

## Milestones and phases

| Phase | Milestone | Side | Objective | Prerequisites | Key deliverables | Completion gate | Status |
|---|---|---|---|---|---|---|---|
| **0** | M0 Foundation | BE + FE | Trustworthy baseline | — | Local DB + migrations, green CI both repos, tooling (Node 24, JDK 21, `gh`), audit (`PROJECT_STATUS_REPORT.md`) | Backend 640/640 + vuln scan green; frontend CI all stages green; full stack runs locally | ✅ Complete |
| **1** | M1 Lifecycle Spine | Design | Freeze the cross-role order state model | 0 | Design document (Q1–Q21 answered), ADR-0001/0002, `CONTEXT.md` glossary | Document + ADRs *Accepted*; PR merged | ✅ Complete |
| **2** | M1 | BE | Implement the spine | 1 | See [Phase 2 plan](#phase-2-plan) | Design §4 test catalogue written first and green (incl. §4.1 retirements); backend E2E 35–36 pass; Customer, Delivery and Admin contracts committed and parity-tested | ✅ Complete |
| **3** | M1 | FE (+ 2 BE tickets) | Customer order tracking ([Phase 3 design](../talabat-frontend/specs/006-customer-order-tracking/design.md), accepted) | 2 | See [Phase 3 plan](#phase-3-plan): backend prerequisites first (catalog photos + `restaurantName` snapshot in the Customer contract; Identity register layout fix); frontend constitution 2.0.0 + learning walkthroughs; copy contract + regenerate client (separate commit); **design system** (`talabat-web/DESIGN.md`, direction A) and shell; session restore on public pages; restaurants/menu with photos; status timeline on order list/details (polling); customer cancel while `Placed`; reason-code display; cart/checkout polish | Customer unit tests + `api:verify` + prod build green; live journey (driven with `advance-order`) shows every status; RTL smoke screenshots of every touched screen | ✅ Complete |
| **4** | M2 Delivery Agent | BE | Delivery app test & contract readiness ([readiness plan](docs/delivery-backend-readiness-plan.md) Phase 5, revised) | 3 | Fixtures for the Delivery app: orders at `ReadyForPickup` (and before it), restore operation; Delivery/Admin contracts reproducible | Idempotent on SQL Server; contracts reproducible from a clean DB | ✅ Complete |
| **5** | M2 | FE | Delivery Agent app | 4 | [Delivery frontend roadmap](../talabat-frontend/docs/talabat-delivery-frontend-roadmap.md) Phases 1–9 on port 4300; frontend constitution Scope Guard amended at phase start; builds on `talabat-web/DESIGN.md` from day one | Agent E2E: online → claim → arrive → pickup blocked until ready (`fulfillmentStatus` shown) → deliver; release; fail after pickup | ✅ Complete |
| **6** | M3 Restaurant Owner | BE | Owner capability and API | 5 | [Owner/Admin plan](docs/restaurant-owner-and-admin-api-implementation-plan.md) Phases 1–4, 6: `Talabat.Api.Shared`, `Restaurant.OwnerUserId`, RestaurantOwner capability/scope/client, Owner API wrapping the Phase 2 fulfillment use cases (incl. restaurant cancel after acceptance), catalog editing, open/closed | Ownership tests (foreign resources → 404); owner real-token tests; contract committed | ✅ Complete |
| **6b** | M3 | FE (+ 3 BE tickets) | Otlob design in the Customer and Delivery apps | 6 | See [Phase 6b plan](#phase-6b-plan): first-version boards for the Customer and Delivery apps; additive fields in the Customer and Delivery contracts; `Talabat.Identity` pages; shared colours, fonts, order ring and primitives; then every existing Customer and Delivery screen. Phases 0–6 are not reopened | All unit suites, `api:verify` and both production builds green; live Customer and Delivery E2E green; every screen checked at 320/768/1280px (Delivery at phone widths) and 200% zoom | ✅ Complete |
| **7** | M3 | FE | Restaurant Owner app | 6b | See [Phase 7 plan](#phase-7-plan): new Angular app + `api-owner` client; **day-one screens only** (boards 30–34, 38, 39, 45), which today's Owner API fully supports; **reason-code picker** for reject/cancel (lists reviewed 2026-12-28: no change); frontend constitution amended (Scope Guard); builds on the Otlob `talabat-web/DESIGN.md` from day one | Owner E2E: receive → accept → preparing → ready; reject and cancel with reason codes | ✅ Complete |
| **8** | M4 Admin | BE | Admin operations | 7 | Owner/Admin plan Phase 7: read models, restaurant onboarding/ownership, order and delivery oversight, failed-delivery resolution, audit log (incl. who-did-what and release history); **`--bootstrap-admin <email>` operator CLI** replacing the manual-SQL procedure in `docs/admin-first-user-bootstrap.md`; retire Identity dev-only approval routes. For the Otlob boards: orders that need a person, new-restaurant readiness, file upload, figures, and a log of when agents are online. See [Phase 8 plan](#phase-8-plan) | Admin authz matrix + workflow and race tests; Admin, Owner and Delivery contracts committed; figures checked by hand; real Admin PKCE sign-in | ⏳ |
| **9** | M4 | FE | Admin app | 8 | New Angular app (port 4400) + `api-admin` client; builds on the Otlob `talabat-web/DESIGN.md` from day one; boards 40–44, charts included, without their maps (Phase 15) and ratings (Phase 16). **Not drawn yet, so drawn first:** all orders, people, the record, adding a restaurant, and the agents already working (suspend, reactivate). In the Owner app: the daily receipt, opening day and dish photos (board 37). In the Delivery app: an applicant's papers, the reason for a rejection, and applying again (not drawn yet either) | Admin E2E: approve agent, onboard restaurant, act on behalf, resolve failure | ⏳ |
| **9b** | M4 | FE + Identity | Arabic, night mode and the final visual check (all apps) | 9 | Arabic and RTL in all apps and the Identity pages, Delivery and Owner first (frontend Scope Guard amended at its start; Readex Pro Arabic subset loaded then; copy reviewed by a native writer); night mode; the sky and greeting that follow the hour; micro-interactions; one audit of every app against the boards. The restyling that used to be here moved to Phase 6b | Every app screen follows `DESIGN.md` in both languages and both modes at 320/768/1280px and 200% zoom | ⏳ |
| **10** | M5 Production | BE + FE | Hardening | 9b | Identity production signing key, config-driven URLs/CORS, JSON login lockout; rate limiting; checkout idempotency; async capability lookup; structured logging + OpenTelemetry; health checks on all hosts | Security tests; `Production` start with no localhost config | ⏳ |
| **11** | M5 | BE + FE | Events and notifications | 10 | Domain events + transactional outbox; **acceptance-deadline job** (`System`, `AcceptanceTimeout`) and **dispatch-timeout job** for accepted orders no agent claims; a restaurant pause that ends by itself; a job that sets silent agents `Offline`; in-app notifications; **SignalR (required)**, Owner app first, with polling kept as the fallback (frontend ADR-0004) | Outbox delivery tests; all four timed jobs tested | ⏳ |
| **12** | M5 | Ops | Deployment | 11 | Dockerfiles + compose for 4 hosts and SPAs; staging environment; CI image builds; uploaded files moved from a folder to cloud storage | Staging over HTTPS serves all apps | ⏳ |
| **13** | M6 Release | BE + FE | Integrated release | 12 | Cross-role E2E in CI; release runbook; a trademark check of the name "Otlob" before any public launch | Customer → Owner → Delivery Agent → Customer journey green on staging | ⏳ |
| **14** | M7 Enhancements | BE + FE | Money at the door | 13 | Delivery fee; card payments (sandbox); "Which note will you use?" and the change; agent pay and tips; the shift page (cash to hand in, change float); an "at the door" step and the "nobody answers" guide; cancelling after the restaurant accepts, once it is decided who pays | Its design document | ⏳ |
| **15** | M7 | BE + FE | Places and maps | 14 | Coordinates for restaurants and addresses; map pin, flat, landmark and voice note on an address; restaurants near you and delivery areas; the customer's live map; the agent's map of jobs with distances; the admin maps | Its design document | ⏳ |
| **16** | M7 | BE + FE | Choosing food | 15 | Search; restaurant categories and menu sections; dish options and notes for the cook; ratings; favourites and "your usual"; "same dinner, another kitchen"; turning dishes off by ingredient ("Out of kofta?") | Its design document | ⏳ |
| **17** | M7 | BE + FE | Honest times | 16 | A cooking time chosen when accepting; the arrival range (live ETA); the rush dial ("busy, +10 minutes"); later delivery slots with a discount; smart dispatch | Its design document | ⏳ |
| **18** | M7 | BE + FE | Staying in touch | 17 | Push notifications and the lock screen; "tell me when it opens"; messages and calls between customer and agent; support; reminders from the control room to owners and agents; sign-in with a phone code | Its design document | ⏳ |
| **19** | M7 | BE + FE | Lamma | 18 | One tray for several people, and who owes what | Its design document | ⏳ |

Phases 14–19 replace the old "14+" row and keep everything it listed. Each one starts with its own design document and a
frontend Scope Guard amendment. Their order can change then, with one limit: arrival times (17) need the distances from
15.

## Phase 2 plan


Integration branch `feature/phase-2-order-lifecycle` off `main`. Work is cut into **vertical slices** (tracer bullets):
each ticket goes through domain → persistence → application → API and leaves something working and testable. Each ticket
is a GitHub issue, built with `/implement` (test-first via `/tdd`, then `/code-review`) on its own task branch, with a PR
into the integration branch. Tickets are worked blockers-first; one `/implement` session per ticket.

| Ticket | Slice | Blocked by | Tests (design §4) |
|---|---|---|---|
| T0 | CI also runs on PRs into `feature/**` | — | CI runs on T1's PR |
| T1 | Checkout creates the order fulfillment (no delivery); customer sees `Placed` — `OrderFulfillment` core, `AddOrderFulfillment` migration (no backfill; drop/recreate local `talabat`), status mapper, Customer API `status` | T0 | 1, 9, 10, 15, 27–29, 32 (status fields) + §4.1 checkout retirements |
| T2 | Admin accepts → delivery created → `Accepted`; agents see only accepted orders | T1 | 2, 16, 17 (accept twice), 30, 33 (queue), 34 (accept) + §4.1 delivery-creation retirement |
| T3 | Preparing, ready, pickup gate, hand-over, `fulfillmentStatus` for agents → `OnTheWay` / `Delivered` | T2 | 4–6, 18, 19, 26, 33 (gate, `fulfillmentStatus`), 34 (prepare, ready) + §4.1 pickup re-arrangements |
| T4 | Release by the agent and by an Admin on their behalf; `/cancel` removed | T2 | 12, 13, 20, 33 (`/release`, `/cancel` gone), 34 (release) + §4.1 agent-cancel retirements |
| T5 | Reject and customer cancel, with reason codes | T1 | 3, 11, 17 (reject after accept), 21, 32 (cancel endpoint, `cancelledBy`/`reasonCode`), 34 (reject) |
| T6 | Restaurant and Admin cancel after acceptance (delivery cancelled, agent freed) | T2, T5 | 7, 22–24, 34 (cancel) |
| T7 | Fail only after pickup → `DeliveryFailed` | T3 | 14, 33 (fail before pickup → 409) + §4.1 fail retirements |
| T8 | Provisioner: test Admin, test agent, `advance-order` | T3 | 31 |
| T9 | Backend E2E, full mapper/terminal-state coverage, business-rule docs (BR-FUL-001…009, BR-DEL revisions), `CLAUDE.md` gotchas | T3–T8 | 8, 25 (all combinations), 35, 36 |


## Phase 3 plan

Design: frontend [`specs/006-customer-order-tracking/design.md`](../talabat-frontend/specs/006-customer-order-tracking/design.md)
(accepted 2026-12-03). Two backend tickets come first (backend before frontend: every Phase 3 contract change is in B1,
so the frontend copies the contract and regenerates its client once); each is its own branch off `main` and its own PR
into `main`. Frontend tickets T1–T8 each get a branch and a PR into the integration branch
`feature/phase-3-customer-tracking` off `master`; one final PR into `master` after the gate. Every PR merges with a merge
commit (never squash) so the red commits stay visible. Every ticket ships a learning walkthrough.

Work order (strictly sequential): **B1 → B2 → T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → Gate.**

| Ticket | Repo | Issue | Slice | Blocked by | Tests (design §4) |
|---|---|---|---|---|---|
| B1 | BE | [#42](https://github.com/engakhattab/Talabat_API/issues/42) | Catalog photos (CC0, served by the Customer API, `IMAGE-CREDITS.md`; `MenuProductDto.imageUrl`) and `restaurantName` (snapshot on `Order` + migration; live on the cart); one contract regeneration | — | 1–13 |
| B2 | BE | [#43](https://github.com/engakhattab/Talabat_API/issues/43) | Identity register page layout fix with the existing style | — (ordered after B1) | 14, 15 |
| T1 | FE | [frontend #6](https://github.com/engakhattab/talabat-frontend/issues/6) | Frontend constitution 2.0.0, frontend ADR-0001 (direction A replaces FoodDash), learning-walkthrough rule, stale references (docs only) | — | — |
| T2 | FE | [frontend #7](https://github.com/engakhattab/talabat-frontend/issues/7) | Copy the Customer contract + regenerate the client (own commit) | B1, T1 | 16, 17 |
| T3 | FE | [frontend #8](https://github.com/engakhattab/talabat-frontend/issues/8) | `talabat-web/DESIGN.md` (direction A), tokens and fonts, shell (mobile menu; cart button never covers actions) | T2 | 18–23 |
| T4 | FE | [frontend #9](https://github.com/engakhattab/talabat-frontend/issues/9) | Session restore on public pages — starts with a silent sign-in spike; on failure the owner picks the fallback (design D12, R1) | T3 | 24–27 |
| T5 | FE | [frontend #10](https://github.com/engakhattab/talabat-frontend/issues/10) | Restaurants and menu with photos | T3 | 28–31 |
| T6 | FE | [frontend #11](https://github.com/engakhattab/talabat-frontend/issues/11) | Order details page, status stepper/cards/chip, restaurant name, polling | T3 | 32–52 |
| T7 | FE | [frontend #12](https://github.com/engakhattab/talabat-frontend/issues/12) | Customer cancel while `Placed`, reason codes, 409 handling | T6 | 53–63 |
| T8 | FE | [frontend #13](https://github.com/engakhattab/talabat-frontend/issues/13) | Cart/checkout polish | T3 | 64–69 |
| Gate | — | — | Unit tests + `api:verify` + prod build; live journey with `advance-order` showing every status; RTL smoke screenshots; signed-in refresh on a public page | T4–T8 | 70–75 |

## Phase 4 plan

Design: [`specs/012-delivery-test-readiness/design.md`](specs/012-delivery-test-readiness/design.md) (spec issue
[#49](https://github.com/engakhattab/Talabat_API/issues/49)). Each ticket is its own branch and PR into the integration
branch `feature/phase-4-delivery-readiness` off `main`; one final PR into `main` after the gate. Merge commits only
(never squash), CI green. Every ticket ships a learning walkthrough. No frontend work unless a ticket changes a contract
(then `npm run api:copy` is a noted follow-up).

Work order (strictly sequential): **T1 → T2 → T3 → Gate.**

| Ticket | Issue | Slice | Blocked by |
|---|---|---|---|
| T1 | [#46](https://github.com/engakhattab/Talabat_API/issues/46) | Semantic whole-document contract parity for Customer, Delivery and Admin; missing committed file fails (coverage-only, proven by mutations) | — |
| T2 | [#50](https://github.com/engakhattab/Talabat_API/issues/50) | `prepare-delivery`: fixture Customer, `notReady` + `readyForPickup` orders via the real use cases, pristine no-op, versioned JSON; interim `delivery_fixtures_dirty` | — (ordered after T1) |
| T3 | [#51](https://github.com/engakhattab/Talabat_API/issues/51) | `restore-delivery` (Admin cancel / delivery failure, agent reset) and self-heal in `prepare-delivery` | T2 |
| Gate | — | Provisioner idempotency sequence and parity tests green in CI on SQL Server; ROADMAP updated | T1–T3 |

## Phase 5 plan

Design: frontend [`specs/007-delivery-agent-app/design.md`](../talabat-frontend/specs/007-delivery-agent-app/design.md)
(spec [frontend #26](https://github.com/engakhattab/talabat-frontend/issues/26), accepted 2026-12-10). It supersedes the
delivery frontend roadmap where they differ. The preflight and one backend ticket come first. B1 is its own branch off
`main` and its own PR into `main`. The frontend tickets each get a branch and a PR into the integration branch
`feature/phase-5-delivery-agent-app` off `master`; one final PR goes into `master` after the gate. Merge commits only
(never squash), CI green. Every ticket ships a learning walkthrough named `P5-<ticket>-technical-walkthrough.md`.

Work order (strictly sequential): **Preflight → B1 → T0 → T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → Gate.**

| Ticket | Repo | Issue | Slice | Blocked by | Tests (design catalogue) |
|---|---|---|---|---|---|
| Preflight | FE | [frontend #28](https://github.com/engakhattab/talabat-frontend/issues/28) | Real-token PKCE smoke test against `/api/agent/*` (owner signs in; evidence note) | — | P1–P3 |
| B1 | BE | [#59](https://github.com/engakhattab/Talabat_API/issues/59) | Delivery and Admin contracts describe `DeliveryAgentStatus`, `AgentApprovalStatus`, `VehicleType` as string enums (wire unchanged) | Preflight | 1–5 |
| T0 | FE | [frontend #29](https://github.com/engakhattab/talabat-frontend/issues/29) | Constitution 2.1.0 (Scope Guard), frontend ADR-0002, glossary pointers (docs only) | B1 | — |
| T1 | FE | [frontend #30](https://github.com/engakhattab/talabat-frontend/issues/30) | App-neutral config, auth prefix, HTTP errors and shared styles; no Customer behaviour change | T0 | 6–12 |
| T2 | FE | [frontend #31](https://github.com/engakhattab/talabat-frontend/issues/31) | Copy the Delivery and Admin contracts; generate and verify `api-delivery` (own commit) | T1 | 13–16 |
| T3 | FE | [frontend #32](https://github.com/engakhattab/talabat-frontend/issues/32) | Delivery app on port 4300, shell, `DESIGN.md` §8.1 operations skin | T2 | 17–22 |
| T4 | FE | [frontend #33](https://github.com/engakhattab/talabat-frontend/issues/33) | Agent sign-in, access guard, Delivery Agent Application status | T3 | 23–32 |
| T5 | FE | [frontend #34](https://github.com/engakhattab/talabat-frontend/issues/34) | Availability, queue and claim | T4 | 33–45 |
| T6 | FE | [frontend #35](https://github.com/engakhattab/talabat-frontend/issues/35) | Active delivery lifecycle (pickup gated on the kitchen), release, failure | T5 | 46–61 |
| T7 | FE | [frontend #36](https://github.com/engakhattab/talabat-frontend/issues/36) | Delivery history | T6 | 62–66 |
| T8 | FE | [frontend #37](https://github.com/engakhattab/talabat-frontend/issues/37) | Delivery Playwright suite (happy path, release, failure after pickup, network audit) and `frontend-ci.yml` | T7 | 67–71 |
| Gate | — | — | Unit tests, `api:verify` for both clients, both prod builds; E2E 67–70 green; 320px / 200% / RTL screenshots; Customer E2E not regressed | T8 | G1–G4 |

## Phase 6 plan

Design: [`specs/013-restaurant-owner-api/design.md`](specs/013-restaurant-owner-api/design.md) (spec issue
[#68](https://github.com/engakhattab/Talabat_API/issues/68), accepted 2026-12-22). The tickets are sub-issues of #68
with native blocking edges. Each ticket is its own branch and PR into the integration branch
`feature/phase-6-restaurant-owner` off `main`; one final PR into `main` after the gate, merged by the owner. Merge
commits only, CI green. One session per ticket, using the `tdd` skill. Every ticket ships
`docs/learning/P6-<ticket>-technical-walkthrough.md`. No frontend work: Phase 7 copies the Owner contract.

Work order (strictly sequential): **T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → Gate.**

| Ticket | Issue | Slice | Blocked by |
|---|---|---|---|
| T1 | [#70](https://github.com/engakhattab/Talabat_API/issues/70) | `Talabat.Api.Shared`: shared host plumbing out of the Customer, Delivery and Admin hosts, no behaviour change | — |
| T2 | [#71](https://github.com/engakhattab/Talabat_API/issues/71) | Restaurant ownership, `GrantRestaurantOwner`, restaurant `RowVersion`, `AddRestaurantOwnership`; `prepare` creates the test owner of Cairo Grill | — (ordered after T1) |
| T3 | [#72](https://github.com/engakhattab/Talabat_API/issues/72) | Owner host tracer bullet: Identity client/scope/resource, access policy, my restaurants + details, real-token tests, `owner-api.json` | T1, T2 |
| T4 | [#73](https://github.com/engakhattab/Talabat_API/issues/73) | Active board, history, order details (first names only) | T3 |
| T5 | [#74](https://github.com/engakhattab/Talabat_API/issues/74) | Accept, reject, start preparing, mark ready, cancel as the restaurant | T3 |
| T6 | [#75](https://github.com/engakhattab/Talabat_API/issues/75) | Paused and Opening Hours, `AddRestaurantPause`; Customer browse/checkout honour Paused | T3 |
| T7 | [#76](https://github.com/engakhattab/Talabat_API/issues/76) | Catalog editing: description, products, Removed, `AddProductRemoval`; menu and checkout | T3, T6 |
| T8 | [#86](https://github.com/engakhattab/Talabat_API/issues/86) | Acceptance Deadline on the active board (read from the fulfillment; needed by the Phase 7 countdown) | T7 |
| Gate | [#77](https://github.com/engakhattab/Talabat_API/issues/77) | Manual PKCE sign-in evidence (owner); CI green; `CLAUDE.md` and ROADMAP updated; gate PR into `main` | T4–T8 |

## Phase 6b plan

The apps move to the approved Otlob design before the Owner app starts, so Phase 7 builds on one finished foundation.
**Phases 0–6 are not reopened:** the order states already match the order ring one to one, and sign-in, stores, polling
and error handling stay as they are. Only the look and the layout of the screens change.

**Rule for the whole phase:** a screen shows only what the APIs can send. Anything on a board that needs a new
capability is left out here and has a later phase in [Design coverage](#design-coverage).

**T0 comes first and goes straight into `master`,** because every later branch and session needs the new reference. It
changes documents only.

**Then the boards:** the older Customer and Delivery boards mix today's features with later ones (search, maps, agent
pay). Boards 60–68 show the first version only, as boards 30–34 already do for the Owner app. **Every ticket below follows
them.** The decisions behind them are in the frontend's
[`specs/008-otlob-first-version/design.md`](https://github.com/engakhattab/talabat-frontend/blob/master/specs/008-otlob-first-version/design.md)
(spec [FE #65](https://github.com/engakhattab/talabat-frontend/issues/65)).

B1–B3 are branches off `main` with their own PRs into `main`. T1–T7 go into the integration branch
`feature/phase-6b-otlob-design` off `master` (frontend), with one final PR into `master` after the gate. Merge commits
only, CI green, and a learning walkthrough for every ticket.

Work order (strictly sequential): **T0 → Boards → B1 → B2 → B3 → T1 → T2 → T3 → T4 → T5 → T6 → T7 → Gate.**

| Ticket | Issue | Repo | Slice | Blocked by |
|---|---|---|---|---|
| T0 | — | FE | Docs only: the design report and boards in the repository; constitution v3.0.0 and ADR-0003 (Otlob replaces direction A); `talabat-web/DESIGN.md` rewritten as the rules for code; `CLAUDE.md` and `AGENTS.md`. Old specs and guides stay as history with a note at the top | — |
| B1 | [#92](https://github.com/engakhattab/Talabat_API/issues/92) | BE | Customer contract, additive: the time of each order stage, the agent's first name once assigned, and the product id on order lines; opening hours and "closed for now" in the restaurant list and menu; "open now", photo and description in the menu. Everything is stored already, so no migration | T0, boards |
| B2 | [#93](https://github.com/engakhattab/Talabat_API/issues/93) | BE | Delivery contract, additive: order total and number of dishes in the queue and on the active delivery; the customer's first name on the active delivery only. The queue is sorted: ready food first, then the oldest. No migration | — (ordered after B1) |
| B3 | [#94](https://github.com/engakhattab/Talabat_API/issues/94) | BE | `Talabat.Identity` login, register, logout and error pages in the Otlob look (board 68); no behaviour change | — (ordered after B2) |
| T1 | [FE #66](https://github.com/engakhattab/talabat-frontend/issues/66) | FE | Copy the Customer and Delivery contracts and regenerate both clients (own commit) | B1, B2 |
| T2 | [FE #67](https://github.com/engakhattab/talabat-frontend/issues/67) | FE | Foundation: colours, fonts (Baloo Bhaijaan 2, Readex Pro), the shared primitives, a domain-free order ring in `shared-ui`, both app shells, and the name Otlob wherever users see "Talabat" | T1 |
| T3 | [FE #68](https://github.com/engakhattab/talabat-frontend/issues/68) | FE | Customer (boards 60, 65): restaurants and menu, open kitchens first, closed kitchens that can be read, the guest's landing and remembered dish, the tray button; includes [frontend #59](https://github.com/engakhattab/talabat-frontend/issues/59) | T2 |
| T4 | [FE #69](https://github.com/engakhattab/talabat-frontend/issues/69) | FE | Customer (boards 61, 65): cart and checkout on one page, with the first address asked there | T3 |
| T5 | [FE #70](https://github.com/engakhattab/talabat-frontend/issues/70) | FE | Customer (boards 62–65): orders, tracking with the ring and stage times, ended orders, the receipt, and "Order again" | T4 |
| T6 | [FE #71](https://github.com/engakhattab/talabat-frontend/issues/71) | FE | Customer (board 63): "You", with profile and addresses; onboarding only for an account without a customer profile. There is no welcome screen | T5 |
| T7 | [FE #72](https://github.com/engakhattab/talabat-frontend/issues/72) | FE | Delivery (boards 66, 67): queue, active delivery, history and application status | T6 |
| Gate | [FE #73](https://github.com/engakhattab/talabat-frontend/issues/73) | — | All suites, `api:verify`, both production builds, live E2E of both apps, screenshots at every width | T7, B3 |

**Names:** "Otlob" is only for what users see. Repositories, namespaces, packages and Identity client ids keep
"Talabat".

**Problems in today's screens that these tickets also fix** (found by using the apps in December; none has its own
ticket):

- B3: sign-up errors show internal field names ("The ConfirmPassword field is required.") and appear twice.
- T3: a guest's chosen dish disappears during sign-in. After adding a dish, nothing shows its quantity.
- T3, T4: prices use two formats, "95.00 EGP" and "EGP 95.00". The cart button covers other buttons.
- T5: "Ready for pickup" sounds as if the customer must go and collect the food.
- T3: a closed kitchen says only "Unavailable" in the list, and its menu says nothing. A customer can fill a cart there
  and learns it at checkout.
- T7: one accidental tap on "Delivered" closes an order that is still in the bag. The address has no map link. "The
  kitchen isn't ready" is shown as an error. Food that is ready isn't first in the queue. A person who isn't an agent
  finds only "Sign out".

**Before the gate:** the shared test agent has held delivery 2 since 2026-12-11, which blocks the live Delivery E2E
suite.

## Phase 7 plan

Design: the frontend's
[`specs/009-restaurant-owner-app/design.md`](https://github.com/engakhattab/talabat-frontend/blob/master/specs/009-restaurant-owner-app/design.md)
(accepted 2026-12-28). Spec: [FE #85](https://github.com/engakhattab/talabat-frontend/issues/85). Frontend only: the Owner contract doesn't change.
T0 is a branch off `master` with its own PR. T1–T6 go into the integration branch `feature/phase-7-owner-app`, with one
final PR into `master` after the gate. Merge commits only, CI green, one session per ticket, and a learning walkthrough
for each.

Work order (strictly sequential): **T0 → T1 → T2 → T3 → T4 → T5 → T6 → Gate.**

| Ticket | Issue | Slice | Blocked by |
|---|---|---|---|
| T0 | — (frontend PR [#84](https://github.com/engakhattab/talabat-frontend/pull/84)) | Docs only: design, boards 38 and 39, constitution v3.1.0, ADR-0004, `DESIGN.md`, this file | — |
| T1 | [FE #86](https://github.com/engakhattab/talabat-frontend/issues/86) | Shared parts: one poll scheduler for all apps, the ring's red state, a switch, a fixed-width number; the Owner contract and client (own commit) | T0 |
| T2 | [FE #87](https://github.com/engakhattab/talabat-frontend/issues/87) | The app: shell, sign-in, access, choosing a kitchen, layouts by width, CI | T1 |
| T3 | [FE #88](https://github.com/engakhattab/talabat-frontend/issues/88) | The order board: accept, start cooking, ready; polling; lost connection | T2 |
| T4 | [FE #89](https://github.com/engakhattab/talabat-frontend/issues/89) | Reject, cancel, "which dish ran out", the order bar and the sounds | T3 |
| T5 | [FE #90](https://github.com/engakhattab/talabat-frontend/issues/90) | The menu | T4 |
| T6 | [FE #91](https://github.com/engakhattab/talabat-frontend/issues/91) | Hours, pause and past orders | T5 |
| Gate | [FE #92](https://github.com/engakhattab/talabat-frontend/issues/92) | Live Owner E2E, screenshots at every width and in RTL, final PR | T6 |

**Rule from now on, for every phase:** a screen or state without an approved picture is drawn and approved before any code.

## Phase 8 plan

Design: [`specs/014-admin-operations/design.md`](specs/014-admin-operations/design.md) (accepted 2026-12-30), with
[ADR-0003](docs/adr/0003-use-cases-write-the-record.md) and [ADR-0004](docs/adr/0004-availability-as-periods.md). It
answers what the Otlob boards need from the backend: orders that need a person, new-restaurant readiness, file upload,
figures, and a log of when agents are online. Backend only: Phase 9 copies the contracts.

Each ticket is its own branch and PR into `feature/phase-8-admin-operations` off `main`, with one final PR into `main`
after the gate, merged by the owner. Merge commits only, CI green. One session per ticket, using the `tdd` skill. Every
ticket ships `docs/learning/P8-<ticket>-technical-walkthrough.md`. The spec is issue
[#105](https://github.com/engakhattab/Talabat_API/issues/105), with one issue per ticket below.

Work order (strictly sequential): **T1 → T2 → T3 → T4a → T4b → T5a → T5b → T6 → T7 → T8 → T9 → T10 → T11a → T11b → T12 → Gate.**

| Ticket | Issue | Slice |
|---|---|---|
| T1 | [#106](https://github.com/engakhattab/Talabat_API/issues/106) | Availability log and last seen |
| T2 | [#107](https://github.com/engakhattab/Talabat_API/issues/107) | The Record, `--bootstrap-admin`, Identity's development approval routes removed |
| T3 | [#111](https://github.com/engakhattab/Talabat_API/issues/111) | Orders list, and one order with both timelines |
| T4a | [#114](https://github.com/engakhattab/Talabat_API/issues/114) | Stuck Orders and Tonight's counts |
| T4b | [#116](https://github.com/engakhattab/Talabat_API/issues/116) | Handling |
| T5a | [#120](https://github.com/engakhattab/Talabat_API/issues/120) | Send an agent |
| T5b | [#122](https://github.com/engakhattab/Talabat_API/issues/122) | Fail or deliver for an agent, and Resolution |
| T6 | [#126](https://github.com/engakhattab/Talabat_API/issues/126) | People, roles and the search box |
| T7 | [#131](https://github.com/engakhattab/Talabat_API/issues/131) | Restaurants: list, add, edit, owner, listing; the count of restaurants not yet opened |
| T8 | [#133](https://github.com/engakhattab/Talabat_API/issues/133) | File storage and photos (the owner approves the image package and its licence first) |
| T9 | [#135](https://github.com/engakhattab/Talabat_API/issues/135) | Readiness and First Opening |
| T10 | [#136](https://github.com/engakhattab/Talabat_API/issues/136) | Applicants' papers, rejection reason, applying again |
| T11a | [#139](https://github.com/engakhattab/Talabat_API/issues/139) | Admin figures, also on the restaurant list |
| T11b | [#141](https://github.com/engakhattab/Talabat_API/issues/141) | The owner's daily receipt |
| T12 | [#143](https://github.com/engakhattab/Talabat_API/issues/143) | `prepare-admin` and `restore-admin` |
| Gate | [#144](https://github.com/engakhattab/Talabat_API/issues/144) | Access and race tests; contracts; figures checked by hand; Admin PKCE sign-in evidence; the other apps still pass |

## Design coverage

Every Otlob board and the phase that builds it. When a phase starts, check its rows; when a board changes, change its
row.

| Boards | First built in | What comes later |
|---|---|---|
| 00, 01 Cover, one order on four screens | The sum of 6b, 7 and 9 | — |
| 60–65 Customer, first version | 6b (T3–T6) | Everything in rows 10–18 |
| 66, 67 Agent, first version | 6b (T7) | Everything in rows 20 and 21 |
| 68 Sign-in pages | 6b (B3) | Phone code: 18 |
| 10 Arriving | 6b: the first address, on board 61 | Map pin, flat, landmark, voice note, "use my location": 15. Phone code: 18 |
| 11 Choosing | 6b: market and kitchen, on board 60 | Delivery fee: 14. "Near you": 15. Search, categories, dish page with options, ratings, hearts: 16. Minutes: 17 |
| 12 Ordering and waiting | 6b: tray, cooking, on the way without the map, on boards 61 and 62 | Which note, fee: 14. Live map: 15. Agent's rating: 16. Arrival range: 17. Message and call: 18. Lamma: 19 |
| 13 After dinner | 6b: delivered, orders, order again, kitchen said no, account, on boards 63 and 64 | Language and night mode: 9b. Tips, notes I carry: 14. "How was the food?", your usual, another kitchen, favourites: 16. Alerts, support: 18 |
| 14 Moods and night | 9b | Slots and the rush discount: 17. "Tell me when it opens": 18 |
| 15 Arabic | 9b | — |
| 16, 17 Desktop | 6b, on board 65 | As 11 and 12 |
| 18 One dinner in five pictures | 6b, on boards 62 and 63 | As 12 |
| 20 The agent's evening | 6b: queue, bag number, cash total at the door, on board 66 | Pay, note and change: 14. Map and distance: 15. "Food ready at": 17. Turn-by-turn: not built |
| 21 The agent's hard moments | 6b: address, call and "I can't deliver this", on boards 66 and 67 | Arabic: 9b. Nobody answers, shift: 14. Landmark, voice note: 15. Message, control room: 18 |
| 30–34, 38, 39, 45 Owner, day one | 7 | — |
| 35 Owner, later kitchen | — | Agent's distance: 15. Notes per dish: 16. Cooking time, waiting times: 17 |
| 36 Owner, later menu | — | Dish photos: 8 and 9. Dishes by ingredient, menu sections, who a new price touches: 16 |
| 37 Owner, closing and rush | 8 and 9: daily receipt, opening day | A pause that ends by itself: 11. "Loved it": 16. Rush dial: 17 |
| 40 Admin, tonight | 8 and 9: the list and the counts | Map: 15. "Call for more": 18 |
| 41 Admin, one order | 8 and 9 | Map and distances: 15. Later arrival time: 17 |
| 42 Admin, kitchens | 8 and 9 | "Loved": 16. "Busy": 17. "Remind the owner": 18 |
| 43 Admin, agents | 8 and 9 | Areas: 15. Working days, a personal message and expiry dates: not planned |
| 44 Admin, patterns | 8 and 9 | "All areas" filter: 15 |
| 50, 52–54, 56 Mark, colours, parts, patterns, motion | 6b (T2) | Night colours: 9b |
| 51 Order ring | 6b (T2) | The red "problem" segment: 7 (late), reused in 9 (stuck). New-restaurant ring: 9. Night versions: 9b |
| 55 Out in the street | — | Lock screen: 18. The rest is print, not software |

**Edge cases listed in the report:** two admins on one order: 8. Paying without cash, and finishing at the door with a
weak signal: 14. Voice-note limits: 15. Dishes from two restaurants: today's question is restyled in 6b, search by dish
is 16. A long Lamma order: 19.

**Decided not to build:**

- Turn-by-turn navigation inside the Delivery app. A button opens Google Maps instead.
- Voice search. Phone keyboards already have it.

## Dependency flow (strictly sequential)

```text
0 baseline ─► 1 design ─► 2 spine BE ─► 3 customer tracking FE
  ─► 4 agent BE ─► 5 agent FE ─► 6 owner BE ─► 6b Otlob design ─► 7 owner FE ─► 8 admin BE ─► 9 admin FE
  ─► 9b Arabic + night mode ─► 10 hardening ─► 11 events ─► 12 deployment ─► 13 release
  ─► 14 money ─► 15 maps ─► 16 choosing food ─► 17 times ─► 18 in touch ─► 19 Lamma
```

Within every phase that touches both repos: backend domain + use cases + contract **verified first**, then contract
copy + client regeneration (own commit), then frontend screens.

## Phase log

| Date | Event |
|---|---|
| 2026-10-13 | Audit + baseline remediation merged (backend PR #2–#4, frontend PR #1–#2) |
| 2026-10-14 | Frontend CI fixed (frontend PR #3) — **Phase 0 complete**; Phase 1 design opened for review |
| 2026-10-14 | Phase 1 design grilled (two rounds, Q1–Q21) and **accepted**; roadmap made strictly sequential |
| 2026-10-14 | PR #5 merged — **Phase 1 complete**; agent skills committed (PR #6); Phase 2 re-cut into vertical slices T0–T9 and started |
| 2026-12-02 | T0–T9 merged into `feature/phase-2-order-lifecycle` (PRs #19–#36), all ten issues (#9–#18) closed, CI green on the branch tip; Phase 2 gate PR into `main` merged — **Phase 2 complete**; Phase 3 is current |
| 2026-12-03 | Phase 3 grilled and its design accepted (frontend PR #4); agent skills set up in the frontend (frontend PR #5); Phase 3 cut into B1, B2, T1–T8 (backend #42–#43, frontend #6–#13); integration branch `feature/phase-3-customer-tracking` created; Phase 9b (UI/UX polish) added |
| 2026-12-09 | B1 and B2 merged (backend PRs #45, #47); T1–T8 merged into `feature/phase-3-customer-tracking` (frontend PRs #14, #16–#21); gate findings G1–G5 fixed (frontend PRs #22, #23); gate evidence for checks 70–75 merged (frontend PR #24); Phase 3 PR into `master` merged (frontend PR #25, `88368dd`) — **Phase 3 complete, M1 complete**; Phase 4 is current |
| 2026-12-10 | Phase 4 grilled and specified (spec #49, `specs/012-delivery-test-readiness/design.md`); T1 semantic contract parity (#46, PR #52), T2 `prepare-delivery` (#50, PR #53), T3 `restore-delivery` + self-heal (#51, PR #54) and CLAUDE.md notes (PR #55) merged into `feature/phase-4-delivery-readiness`; gate PR into `main` merged (PR #56, `80ee5e9`) — **Phase 4 complete**; Phase 5 is current (real-token PKCE smoke test is its preflight) |
| 2026-12-10 | Phase 5 grilled (Q1–Q26) and specified (frontend spec #26, `specs/007-delivery-agent-app/design.md`, frontend PR #27); glossary terms *Delivery Agent Application* and *Availability* added (PR #58); Phase 5 cut into Preflight, B1, T0–T8 (frontend #28–#37, backend #59); integration branch `feature/phase-5-delivery-agent-app` created |
| 2026-12-11 | Backend B1 (#59, PR #62), B2 failed-delivery reason in history (#63, PR #64) and B3 agent role in the Delivery SPA ID token (#65, PR #66) merged into `main`; frontend T0–T9 merged into `feature/phase-5-delivery-agent-app` (PRs #39, #41–#43, #45–#49, #53; preflight #38; CLAUDE.md #40, #44, #50); two-axis gate review findings fixed in T9; live Delivery E2E 5/5 passed; Phase 5 PR into `master` merged (frontend PR #51, `02e609b`) — **Phase 5 complete, M2 complete**; Phase 6 is current |
| 2026-12-22 | Phase 6 grilled (Q1–Q25) and specified (spec #68, `specs/013-restaurant-owner-api/design.md`); glossary terms *Listed*, *Opening Hours*, *Paused*, *Open*, *Unavailable* and *Removed* added; tickets T1–T7 + gate (#70–#77), one session per ticket |
| 2026-12-23 | T1–T7 (#70–#76, PRs #78–#84) and T8 Acceptance Deadline (#86, PR #88) merged into `feature/phase-6-restaurant-owner`; Customer address fix (#85, PR #87) merged into `main`; scripted PKCE sign-in evidence recorded, not typed by hand by the owner ([`docs/gate/phase-6/pkce-smoke.md`](docs/gate/phase-6/pkce-smoke.md), #77) — **Phase 6 complete** with the gate PR into `main`; Phase 7 is current |
| 2026-12-23 | The owner approved the Otlob design as the visual reference for all four apps. **Phase 6b added** before Phase 7, which had not started; Phases 8, 9, 9b and 11 extended; "14+" split into Phases 14–19; every board mapped to a phase in [Design coverage](#design-coverage); Phase 6b is current |
| 2026-12-23 | T0 merged (backend PR #91, frontend PR #63). Phase 6b grilled (Q1–Q26): boards 60–68 drawn for the first version, decisions in frontend `specs/008-otlob-first-version/design.md`; B1, B2, T3 and T6 adjusted. Spec [FE #65](https://github.com/engakhattab/talabat-frontend/issues/65); tickets [#92](https://github.com/engakhattab/Talabat_API/issues/92) to [#94](https://github.com/engakhattab/Talabat_API/issues/94) and [FE #66](https://github.com/engakhattab/talabat-frontend/issues/66) to [FE #73](https://github.com/engakhattab/talabat-frontend/issues/73) |
| 2026-12-24 | Backend B1–B3 merged into `main` (PRs #96–#98); T1–T7 and the gate merged into `feature/phase-6b-otlob-design` (frontend PRs [#75](https://github.com/engakhattab/talabat-frontend/pull/75)–[#82](https://github.com/engakhattab/talabat-frontend/pull/82)); a two-axis review of the whole phase fixed in the gate; all suites, `api:verify` and both production builds green; live E2E Customer 4/4 and Delivery 5/5. **Phase 6b complete** with the final PR into `master` ([frontend PR #83](https://github.com/engakhattab/talabat-frontend/pull/83)); Phase 7 is current |
| 2026-12-28 | Phase 7 grilled (Q1–Q20) and its design accepted (frontend `specs/009-restaurant-owner-app/design.md`); boards 38 and 39 drawn and approved; SignalR becomes required in Phase 11, Owner app first. T0 merged (frontend PR [#84](https://github.com/engakhattab/talabat-frontend/pull/84), backend PR #100); spec [FE #85](https://github.com/engakhattab/talabat-frontend/issues/85), tickets [FE #86](https://github.com/engakhattab/talabat-frontend/issues/86) to [FE #92](https://github.com/engakhattab/talabat-frontend/issues/92) |
| 2026-12-28 | Owner board 45 drawn and approved: the states before a kitchen is open, and page not found. T2 had built them without a board; the app now follows it (frontend PR [#95](https://github.com/engakhattab/talabat-frontend/pull/95)) |
| 2026-12-29 | T1–T6 (frontend PRs [#93](https://github.com/engakhattab/talabat-frontend/pull/93), [#94](https://github.com/engakhattab/talabat-frontend/pull/94) and [#98](https://github.com/engakhattab/talabat-frontend/pull/98) to [#101](https://github.com/engakhattab/talabat-frontend/pull/101)) and the gate ([#102](https://github.com/engakhattab/talabat-frontend/pull/102)) merged into `feature/phase-7-owner-app`; a two-axis review of the whole phase fixed in the gate; all suites, `api:verify` and the three production builds green; live E2E Customer 4/4, Delivery 5/5 and Owner 8/8. **Phase 7 complete** with the final PR into `master` ([frontend PR #103](https://github.com/engakhattab/talabat-frontend/pull/103)), which the owner merges after hearing every tone on a real tablet; Phase 8 is current |
| 2026-12-30 | Phase 8 grilled (Q1–Q34) and its design accepted (`specs/014-admin-operations/design.md`, ADR-0003, ADR-0004); glossary terms *Readiness*, *First Opening*, *Resolution*, *Stuck Order*, *Handling*, *Record* and *Business Day* added, *Listed* changed; Phases 9, 11 and 12 extended |

## Superseded / reference documents

| Document | Role now |
|---|---|
| `PROJECT_STATUS_REPORT.md` | Audit evidence and history; its §17 roadmap is superseded by this file |
| `PROJECT_IMPLEMENTATION_ROADMAP.md` | Historical (2026-07); superseded |
| `docs/delivery-backend-readiness-plan.md` | Blueprint for Phase 4 (its Phases 1–4 are done) |
| `docs/restaurant-owner-and-admin-api-implementation-plan.md` | Blueprint for Phases 6 and 8 (lifecycle parts superseded by `specs/011-order-lifecycle/design.md`; its §16 puts off analytics, but the figures in the [Phase 8 plan](#phase-8-plan) are in scope; for Phase 8 superseded where it differs by `specs/014-admin-operations/design.md`) |
| `docs/admin-first-user-bootstrap.md` | How to make the first Admin with `--bootstrap-admin` (P8-T2) |
| Frontend `docs/talabat-delivery-frontend-roadmap.md` | Blueprint for Phase 5; superseded where it differs by frontend `specs/007-delivery-agent-app/design.md` |
| Frontend `docs/design/otlob-design-report-2026-12.md` | What every screen looks like; part of the UI's source of truth (frontend ADR-0003) |
| Frontend `talabat-web/DESIGN.md` | Values and rules for UI code; the other part of the source of truth |
