# Talabat Platform — Master Roadmap

**Single source of truth for what happens next.** Strategy: **Order Lifecycle Spine First** (Strategy B) — the
cross-role order lifecycle is designed and built in the backend before any further role application, then each role's
backend and frontend are completed on top of that stable contract.

Covers both repositories: backend `engakhattab/Talabat_API` (this repo) and frontend
`engakhattab/talabat-frontend` (`D:\link-dev\talabat-frontend`). Detailed blueprints are linked per phase; where they
disagree with this file, this file wins. Domain language: [`CONTEXT.md`](CONTEXT.md).

## Current position

| | |
|---|---|
| **Current milestone** | M3 — Restaurant Owner |
| **Current phase** | **Phase 7 — Restaurant Owner app** (frontend) |
| **Completed** | Phase 0, Phase 1, Phase 2, Phase 3 (M1 complete), Phase 4, Phase 5 (M2 complete), Phase 6 |
| **Next** | Phase 8 — Admin operations (backend) |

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
| **7** | M3 | FE | Restaurant Owner app | 6 | New Angular app + `api-owner` client; **reason-code picker** for reject/cancel; review and extend the reason-code lists (additive); frontend constitution amended; builds on `talabat-web/DESIGN.md` from day one | Owner E2E: receive → accept → preparing → ready; reject and cancel with reason codes | 🔄 Current |
| **8** | M4 Admin | BE | Admin operations | 7 | Owner/Admin plan Phase 7: read models, restaurant onboarding/ownership, order and delivery oversight, failed-delivery resolution, audit log (incl. who-did-what and release history); **`--bootstrap-admin <email>` operator CLI** replacing the manual-SQL procedure in `docs/admin-first-user-bootstrap.md`; retire Identity dev-only approval routes | Admin authz matrix + workflow tests; contract committed | ⏳ |
| **9** | M4 | FE | Admin app | 8 | New Angular app (port 4400) + `api-admin` client; builds on `talabat-web/DESIGN.md` from day one | Admin E2E: approve agent, onboard restaurant, act on behalf, resolve failure | ⏳ |
| **9b** | M4 | FE + Identity | UI/UX polish (all apps) | 9 | Unify and polish all apps on `talabat-web/DESIGN.md` (not a redesign: Phases 5, 7, 9 already build on it): customer profile/addresses and onboarding, empty/error states on screens Phase 3 did not touch, `Talabat.Identity` login/register restyled to direction A, micro-interactions; i18n / Arabic / RTL here or as its own phase (frontend Scope Guard amended at its start; Readex Pro Arabic subset loaded then) | Every app screen follows `DESIGN.md` at 320/768/1280px and 200% zoom; Identity pages match the apps | ⏳ |
| **10** | M5 Production | BE + FE | Hardening | 9b | Identity production signing key, config-driven URLs/CORS, JSON login lockout; rate limiting; checkout idempotency; async capability lookup; structured logging + OpenTelemetry; health checks on all hosts | Security tests; `Production` start with no localhost config | ⏳ |
| **11** | M5 | BE + FE | Events and notifications | 10 | Domain events + transactional outbox; **acceptance-deadline job** (`System`, `AcceptanceTimeout`) and **dispatch-timeout job** for accepted orders no agent claims; in-app notifications (SignalR optional) | Outbox delivery tests; both timeout jobs tested | ⏳ |
| **12** | M5 | Ops | Deployment | 11 | Dockerfiles + compose for 4 hosts and SPAs; staging environment; CI image builds | Staging over HTTPS serves all apps | ⏳ |
| **13** | M6 Release | BE + FE | Integrated release | 12 | Cross-role E2E in CI; release runbook | Customer → Owner → Delivery Agent → Customer journey green on staging | ⏳ |
| **14+** | M7 Enhancements | — | Differentiators | 13 | Payments sandbox + fees, preparation-time estimate / live ETA and map, ratings, search, smart dispatch — each with its own design document | Per feature | ⏳ |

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

## Dependency flow (strictly sequential)

```text
0 baseline ─► 1 design ─► 2 spine BE ─► 3 customer tracking FE
  ─► 4 agent BE ─► 5 agent FE ─► 6 owner BE ─► 7 owner FE ─► 8 admin BE ─► 9 admin FE
  ─► 9b UI/UX polish ─► 10 hardening ─► 11 events ─► 12 deployment ─► 13 release ─► 14+ enhancements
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

## Superseded / reference documents

| Document | Role now |
|---|---|
| `PROJECT_STATUS_REPORT.md` | Audit evidence and history; its §17 roadmap is superseded by this file |
| `PROJECT_IMPLEMENTATION_ROADMAP.md` | Historical (2026-07); superseded |
| `docs/delivery-backend-readiness-plan.md` | Blueprint for Phase 4 (its Phases 1–4 are done) |
| `docs/restaurant-owner-and-admin-api-implementation-plan.md` | Blueprint for Phases 6 and 8 (lifecycle parts superseded by `specs/011-order-lifecycle/design.md`) |
| `docs/admin-first-user-bootstrap.md` | Current manual procedure; replaced by the Phase 8 CLI |
| Frontend `docs/talabat-delivery-frontend-roadmap.md` | Blueprint for Phase 5; superseded where it differs by frontend `specs/007-delivery-agent-app/design.md` |
