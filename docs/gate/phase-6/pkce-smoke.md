# Phase 6 gate evidence: PKCE sign-in as the fixture Restaurant Owner

Issue [#77](https://github.com/engakhattab/Talabat_API/issues/77). Design:
[`specs/013-restaurant-owner-api/design.md`](../../../specs/013-restaurant-owner-api/design.md), user story 64. Run on
2026-12-23 against local hosts built from `feature/phase-6-restaurant-owner` at `8c9b15a`: Identity `:7237` and the
Owner API `:7410`.

**How it was run.** The sign-in was automated: a coding agent ran a Playwright script, as in the Phase 5 preflight. It
was not typed by hand by the project owner, which is what #77 and the spec ("manual") describe. The flow is the real
one: the real Identity login page in Chromium, a real code exchange, real tokens. Only the typing was scripted.

## Setup

1. A throwaway SQL Server database, created with every migration and dropped afterwards. The local `talabat` database
   and its test passwords were not touched.
2. `--e2e-provision prepare --output json` with `E2E_OWNER_PASSWORD` set created the fixtures: owner
   `e2e.owner@talabat.test` (id 4) of restaurant 1 "Cairo Grill", and Customer `e2e.customer@talabat.test` (id 1).
3. The passwords were random values generated for this run, kept outside the repository.
4. For each sign-in the script opened `/connect/authorize` with an `S256` code challenge, submitted the login page,
   read the code from the redirect to the app's callback, checked `state`, and exchanged the code and verifier at
   `/connect/token`. It printed claims and responses only, never a token or password.

## Results

| # | Check | Result | Evidence |
|---|---|---|---|
| 1 | The fixture owner signs in through PKCE (`talabat-owner-spa`) | ✅ | token `200`, `Bearer`, `expires_in` 900; access token `aud` `talabat.owner.api`, `role` `RestaurantOwner`, scopes `openid profile roles owner.api`; the ID token carries the role too |
| 2 | `GET /api/owner/restaurants` with the owner's token | ✅ | `200`, exactly one restaurant: `{"id":1,"name":"Cairo Grill","isListed":true,"isPaused":false,"isOpen":true,"openingHours":{"opensAt":"10:00:00","closesAt":"23:00:00"}}` |
| 3 | `GET /api/owner/restaurants/2` (Nile Pizza, not theirs) | ✅ | `404`, `errorCode` `RestaurantNotFound` |
| 4 | Customer token from the Customer app (`talabat-customer-spa`) on the same route as check 2 | ✅ | `401`, `invalid_token`: the audience is `talabat.customer.api` |
| 5 | The Customer signs in through the **owner** app, same route | ✅ | `403`: audience and `owner.api` scope are right, but the role is `Customer` |
| 6 | No token, same route | ✅ | `401` |

## Other gate checks

| Check | Result |
|---|---|
| CI on the integration branch tip `8c9b15a` | ✅ [run 51324767784](https://github.com/engakhattab/Talabat_API/actions/runs/51324767784): Release build, full test suite on SQL Server, vulnerability gate |
| Ownership (foreign → 404) and owner real-token tests | ✅ in that run (`Talabat.RestaurantOwner.API.Tests`, including `RealTokenPipelineTests`) |
| `owner-api.json` committed and parity-tested | ✅ in that run (`OwnerContractTests`) |
| Customer, Delivery and Admin contracts | ✅ no difference between `main` and `8c9b15a` |

## Note for a manual repeat

The **Authorize** button in the Owner host's Swagger does not work: `talabat-owner-spa` registers only
`http://localhost:4500/signin-callback`, so Identity answers the Swagger redirect with its error page. This is known and
was left out of scope in T3 (the Admin host is the same). A manual sign-in needs a PKCE client that uses the 4500
callback, which the Phase 7 app will be.
