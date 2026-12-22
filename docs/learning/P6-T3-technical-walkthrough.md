# P6-T3: The Owner host, the owner client, and "my restaurants"

Issue: [#72](https://github.com/engakhattab/Talabat_API/issues/72) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections "Hosts and
shared plumbing", "Identity", "Application" (my restaurants, details) and "API contract"; user stories 1–12 and 57;
Seams 1, 2 and 5.

## 1. Domain and business intent

- **Restaurant Owner** (see [`CONTEXT.md`](../../CONTEXT.md)): since T2 a capability of the unified `User` (flag
  `UserType.RestaurantOwner` + Identity role `RestaurantOwner`), and a restaurant has at most one owner (`OwnerId`).
  Until this ticket no owner could sign in to an app or call an API. This ticket is the **tracer bullet**: the thinnest
  path through every layer (Identity → token → new host → policy → Application → EF → JSON), so T4–T7 only add routes.
- **Listed** is the Admin's decision (`Restaurant.IsActive`). **Paused** is the owner's (arrives in T6, so always
  `false` today). **Open** = listed, within the **Opening Hours** and not paused, right now in Cairo time.
- **Rules fulfilled**
  - A separate host with its own audience, scope, client and CORS origin (spec "Hosts", blueprint D1): a leaked owner
    token cannot be used against the Customer, Delivery or Admin APIs (story 2), and vice versa.
  - Access = authenticated + `owner.api` scope + `RestaurantOwner` role + the capability re-read from the database
    (spec "Access policy", Q12): a revoked owner gets **403** on the next request even with a valid token (story 5).
  - The caller's identity comes only from the token `sub`; no route takes a user id.
  - No restaurant ids or permissions in the token (blueprint D6): the owner API resource emits only `role`.
  - The ID token carries the role (story 3, the Phase 5 B3 lesson from issue #65).
  - Ownership is a **scoped read, never a policy** (blueprint D5): another owner's restaurant and a missing one give
    the same **404** `RestaurantNotFound` (story 11).
  - Owner reads go through a read-side query service `IRestaurantOwnerQueries`: `AsNoTracking` projections, never
    aggregates, never writes (spec "Application", Q21, blueprint D9).
  - The contract is committed as `owner-api.json` and parity-tested; it is **not** copied to the frontend yet (Q23).
- **Not in this ticket**: order reads (T4), order commands (T5), pause and opening hours (T6), catalog editing (T7).

## 2. Layer-by-layer flow

```text
Owner SPA (4500) ── code + PKCE ──► Talabat.Identity  client talabat-owner-spa
                                     scopes: openid profile roles owner.api offline_access
                                     access token: aud talabat.owner.api, scope owner.api, role RestaurantOwner, sub
                                     ID token: role (AlwaysIncludeUserClaimsInIdToken)

GET /api/owner/restaurants  (Bearer)
  Talabat.RestaurantOwner.API
    JwtBearer               audience talabat.owner.api, issuer, lifetime, signature      → 401 if any fails
    RestaurantOwnerAccess   RequireRole(RestaurantOwner)                                  → 403
                            ScopeHandler(owner.api)              (Talabat.Api.Shared)     → 403
                            PersistedCapabilityHandler(RestaurantOwner) (Api.Shared)
                              └─ ICurrentUserCapabilityResolver (Application port)
                                   └─ EF: active, not deleted, flag set (Infrastructure)  → 403
    RestaurantsController   ownerId = ICurrentUser.UserId (token sub)
      └─ GetMyRestaurantsHandler (Application)        → UseCaseResult
           └─ IRestaurantOwnerQueries (Application port)
                └─ RestaurantOwnerQueries (Infrastructure)
                     SELECT ... FROM Restaurants WHERE OwnerId = @owner ORDER BY Name, Id   (AsNoTracking)
                     isOpen = IsActive && TimeRange(start, end).Contains(Cairo now)
    ToActionResult (Api.Shared) → 200 JSON array, or ProblemDetails with errorCode (404 RestaurantNotFound)
```

The details route is the same pipeline with `WHERE Id = @id AND OwnerId = @owner`; a miss is `null`, which the handler
turns into the not-found result.

## 3. File-by-file breakdown

### Identity

- **`Talabat.Identity/IdentityServerConfig.cs`**: scope `owner.api`; resource `talabat.owner.api` with that scope and
  only the `role` user claim; client `talabat-owner-spa` (code + PKCE, no secret, 4500 redirect/post-logout/CORS,
  scopes `openid profile roles owner.api offline_access`, 900 s access tokens, sliding refresh 15 days, claims updated
  on refresh, `AlwaysIncludeUserClaimsInIdToken = true`). Config lives in Identity because Identity is the only issuer.
- **`Talabat.Identity/Program.cs`**: the Identity app's own CORS policy gains `http://localhost:4500`, like 4400 for
  Admin. (Duende's endpoints use the client's `AllowedCorsOrigins`; the app policy covers the rest.)
- `TalabatProfileService` is unchanged: it already emits `sub` + roles, and adds `customer_id` / `delivery_agent_id`
  only for those capabilities, so an owner gets `sub` and `role` only, as the spec asks.

### Application

- **`RestaurantOwners/Queries/IRestaurantOwnerQueries.cs`**: the read-side port. It takes the owner id on every call,
  so a scoped read is the only kind there is. Defined in Application (what is needed), implemented in Infrastructure
  (how): dependency inversion, as for repositories.
- **`RestaurantOwners/Queries/OwnedRestaurantModels.cs`**: read models (`OwnedRestaurantSummary`,
  `OwnedRestaurantDetails`, opening hours, pickup address). Plain records, not aggregates: a read must not be able to
  call a domain transition or be saved by accident.
- **`RestaurantOwners/GetMyRestaurants/*`, `RestaurantOwners/GetMyRestaurant/*`**: handler + query record, the
  project's usual shape (controllers pass ids from `ICurrentUser`, handlers return `UseCaseResult`). The details handler
  owns the "not found" decision and uses the existing `RestaurantNotFound` code, so the HTTP mapping is the shared one.
- **`DependencyInjection.cs`**: registers both handlers.

### Infrastructure

- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: EF projections with `AsNoTracking`, filtered on `OwnerId` in
  SQL (index `IX_Restaurants_OwnerId` from T2), ordered by name then id. Only scalar columns are selected; "open now" is
  computed in memory with the domain `TimeRange`, so a range across midnight behaves exactly as at checkout.
- **`Time/RestaurantLocalTimeProvider.cs`**: the Cairo conversion moved into `internal static ToRestaurantLocalTime`,
  which the existing `GetLocalTime` now calls. The read side needs Cairo time but has no `Restaurant` aggregate to pass;
  the public port is unchanged, so no fake in the Application tests had to change.
- **`DependencyInjection.cs`**: `IRestaurantOwnerQueries → RestaurantOwnerQueries` (scoped, like the `DbContext`).

### New host: `src/Talabat/Talabat.RestaurantOwner.API`

- **`Talabat.RestaurantOwner.API.csproj`**: Web SDK, references `Talabat.Api.Shared` and Infrastructure (the
  composition root needs `AddInfrastructure`), same packages as the Admin host.
- **`Program.cs`**: controllers with string enums; OpenAPI 3.0 with the `oauth2` scheme and `owner.api` on every
  authorized operation; `AddApplication`, `AddInfrastructure`, `AddUnifiedUserIdentityCore` (Development validates every
  registration, and the capability resolver's stack needs Identity); the `RestaurantOwnerAccess` policy built from the
  shared `ScopeRequirement` and `PersistedCapabilityRequirement(UserType.RestaurantOwner)`; JWT with audience
  `talabat.owner.api`, `MapInboundClaims = false`, role claim `role`; CORS `http://localhost:4500`; the shared
  `DomainExceptionHandler`.
- **`Auth/AuthorizationPolicies.cs`**: the policy name. Names stay in each host (T1 decision).
- **`Auth/CurrentUser.cs`**: `ICurrentUser` from the token `sub` only. It does not re-read the database: the policy
  already did, before any controller ran. The Customer/Delivery Agent members read as absent: this host never uses them.
- **`Controllers/RestaurantsController.cs`**: the two GETs. It maps read models to response records, so the HTTP
  contract can evolve apart from the Application models.
- **`Contracts/Restaurants/OwnedRestaurantResponses.cs`**: response records. `TimeOnly` is described as
  `string`/`format: time` and sent as `"HH:mm:ss"`.
- **`Extensions/NumericSchemaTypeOpenApiVisitor.cs`**: gives int/float schemas their `type`. Same visitor as the
  Customer and Delivery hosts (see section 4).
- **`openapi/owner-api.json`**: the committed contract.
- **`Properties/launchSettings.json`**, **`appsettings*.json`**: https `7410` / http `5410` (free; the other hosts use
  7056, 7225, 7310 and 7237), connection string and authority like Admin.

### Tests

- **`tests/Talabat.RestaurantOwner.API.Tests`** (new project, in the solution, so CI runs it):
  - `Infrastructure/OwnerWebApplicationFactory.cs`: own SQL Server database, test auth handler, **fixed clock** (10:00
    UTC = 12:00 Cairo in December) so "open now" is deterministic; helpers that create users with given capabilities
    and restaurants with an owner.
  - `Infrastructure/TestAuthHandler.cs`: the Admin test handler (headers → claims).
  - `OwnerAccessTests.cs`: the access matrix and CORS.
  - `MyRestaurantsTests.cs`: empty list, only own, order, fields, open/closed/unlisted, details, identical 404s.
  - `RealTokenPipelineTests.cs`: HMAC-signed JWTs through the host's real `AddJwtBearer` (only the key source swapped).
  - `HostStartupTests.cs`: the host builds in Development from its own `Program.cs`.
  - `OwnerContractTests.cs`: whole-document parity, `owner.api` security on both routes, numeric types.
- **`tests/Talabat.Identity.Tests/OwnerClientTests.cs`**: scope, resource, client settings, and a real code + PKCE
  flow (authorize → login page → callback → token) whose ID token carries `RestaurantOwner`.
- **`tests/Talabat.ArchitectureTests`**: host discovery must find the Owner host; the Owner host must not reference
  `TalabatDbContext` (new rule, like Customer and Delivery). The shared-plumbing rules cover the new host automatically.

### Repo files

- **`src/Talabat/Talabat.slnx`**: the host and its test project.
- **`.claude/launch.json`**: `owner-api` on https 7410.
- **`CLAUDE.md`**: solution table, test list, hosts and SPA clients.

## 4. Tricky concepts and decisions

- **Why 403 and not 404 for a revoked owner.** Authorization runs before the controller. A token is a snapshot; the
  persisted-capability handler compares it with the database and fails the policy, which ASP.NET Core answers with 403.
  Ownership is different: it is data, checked inside the use case, and a miss is 404 so ids cannot be probed.
- **Same 404 for foreign and missing.** One SQL predicate (`Id = @id AND OwnerId = @owner`) cannot tell the two apart,
  so the code cannot leak the difference even by accident. The test compares status, title, detail and `errorCode`.
- **Why the role is required as well as the capability.** The role is cheap (in the token, no database); the capability
  is authoritative. Both must hold. A Customer with a forged `owner.api` scope still fails on the role, and an owner
  whose flag was removed fails on the capability.
- **ID token claims.** In the code flow Duende leaves identity-resource claims (like `role`) out of the ID token, on the
  assumption that the client fetches them from the userinfo endpoint, unless `AlwaysIncludeUserClaimsInIdToken` is set. The Delivery app learned this
  in issue #65; the owner client starts with it. The test runs the real flow because a config check alone would not
  prove the profile service returns the role for an owner.
- **"Open now" on the read side.** The read side may not load aggregates, so it cannot call `Restaurant.IsOpenAt`. It
  uses the same value object (`TimeRange.Contains`) on the projected start and end, and the same Cairo conversion as
  browse and checkout. When T6 adds Paused, both `isPaused` and the `isOpen` rule change here.
- **The fixed clock.** With the real clock, an "is open" assertion would pass or fail depending on the time of day the
  suite runs. Replacing `IClock` in the test host makes the test a specification.
- **The numeric visitor is a third copy.** `Talabat.Api.Shared` may not take package references (an architecture rule
  from T1), and the visitor needs `Microsoft.OpenApi`. Without it, ids came out with only a regex `pattern` and no
  `type: integer`, and Phase 7's generated client would type them as strings. A test proved it first (red), then the
  visitor fixed it. Consolidating it (for example a second shared library for OpenAPI helpers) is a follow-up.
- **Windows path case.** A first attempt put the visitor in `OpenApi/`, which on Windows is the same folder as the
  contract's `openapi/`. It now lives in `Extensions/`.
- **Tests that passed against the red stub need proof.** The architecture tests could not fail on an empty host, so we
  broke the code on purpose and reverted:

  | Mutation | Tests that failed |
  |---|---|
  | M1: Owner `CurrentUser` takes a `TalabatDbContext` | `Owner_API_Types_ShouldNotReference_TalabatDbContext_Directly` |
  | M2: Owner host drops its `Talabat.Api.Shared` reference | `Every_API_host_references_ApiShared` |
  | M3: Owner host loses the Web SDK | host discovery (`No_host_references_another_host` and the other host rules) |

- **Left alone on purpose.** The Customer and Delivery `CurrentUser` classes (spec "Out of Scope"); the frontend copy of
  the contract (Q23); Swagger UI's OAuth redirect for the owner host (the client has only the 4500 redirect, like Admin).

## 5. Commit trail

1. `test(owner-api): name the Owner host, owner client and my-restaurants cases before building them` (red): a
   throw-only stub host so the tests compile; 33 Owner API and 7 Identity cases failed; the architecture additions
   passed and got mutation proof later.
2. `feat(owner-api): add the Owner host and owner client, and let an owner list their restaurants` (green): Identity,
   Application, Infrastructure, host, `CLAUDE.md`, launch entry; plus the numeric-type test (red first) and its visitor.
3. `chore(contract): commit the Owner API OpenAPI contract`: generated, committed on its own.
4. `docs(learning): add the P6-T3 walkthrough`: this document.

## 6. Self-check questions

1. An owner's flag is removed while their token is still valid. Which component refuses the next request, with which
   status, and why not 404?
2. Why does `GetOwnedRestaurantAsync` filter on `OwnerId` in SQL instead of loading the restaurant and comparing ids in
   the handler?
3. What would the owner app see in the ID token without `AlwaysIncludeUserClaimsInIdToken`, and why does the test run
   the whole PKCE flow instead of only reading the client config?
4. Why does the test host replace `IClock`, and what would go wrong without it?
5. Why could the numeric-schema visitor not move into `Talabat.Api.Shared`?
