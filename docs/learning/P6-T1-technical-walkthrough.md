# P6-T1: Shared host plumbing (`Talabat.Api.Shared`)

Issue: [#70](https://github.com/engakhattab/Talabat_API/issues/70). Spec:
[`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), "Hosts and shared
plumbing", user stories 62 and 63.

## 1. Domain and business intent

- **No business rule changes.** This is a *prefactor*: a refactoring done first so that the next change is easy. Phase 6
  adds a host for the *Restaurant Owner* (T3). It would have needed a fourth copy of code that three hosts already had.
- **What is shared.** How a host decides who may enter, and how it reports a failure. Both must be the same for a
  Customer, a *Delivery Agent*, an Admin and a *Restaurant Owner*.
- **What stays in each host.** The policy names, the scope and role each policy asks for, and `ICurrentUser`. These say
  what makes a host different.
- **The copies had already drifted.** Admin's mapping gave 403, 422 and 500 the title "Bad Request" and the 400 link.
  Copy and paste causes exactly this: one copy is improved and the others are forgotten.

## 2. Layer-by-layer flow

```text
Customer.API   Delivery.API   Admin.API   (Owner.API in T3)
      \             |            /
       └──► Talabat.Api.Shared ◄─┘        web-only code: authorization, ProblemDetails
                    |
                    ▼
          Talabat.Application             port: ICurrentUserCapabilityResolver
                    ▲
                    |
          Talabat.Infrastructure          EF Core query behind the port
```

An Admin request now travels like this:

1. The JWT is validated. The `AdminAccess` policy checks the user is signed in and has the `Admin` role.
2. `ScopeHandler` (shared) looks for `admin.api` in the `scope` claims.
3. `PersistedCapabilityHandler` (shared) takes the user id from the token and calls
   `ICurrentUserCapabilityResolver.GetActiveUserTypeAsync`. Infrastructure reads the stored user. No Admin capability,
   or an inactive or deleted account, ends in 403.
4. The controller calls the use case. `ToActionResult` (shared) turns the `UseCaseResult` into a success response or a
   ProblemDetails.
5. An exception that escapes the use case reaches `DomainExceptionHandler` (shared), which uses the same mapping.

## 3. File-by-file breakdown

### New project: `src/Talabat/Talabat.Api.Shared`

- **`Talabat.Api.Shared.csproj`**: a class library with a `FrameworkReference` to ASP.NET Core and one project
  reference, Application. It is not a Web SDK project because it cannot run by itself.
- **`Auth/ScopeRequirement.cs`, `Auth/ScopeHandler.cs`**: moved unchanged from the Customer host.
- **`Extensions/UseCaseResultExtensions.cs`**: the Customer copy, the most complete one (it has `ToCreatedAtAction` and
  the right title and RFC link for every status).
- **`Middleware/DomainExceptionHandler.cs`**: moved from the Customer host. The Admin copy did not list
  `ArgumentOutOfRangeException`, but that type inherits from `ArgumentException`, so the behaviour is the same.
- **`Auth/PersistedCapabilityRequirement.cs`**: says *which* capability is needed. It refuses `UserType.None`.
- **`Auth/PersistedCapabilityHandler.cs`**: the Admin handler without the word "Admin". The capability comes from the
  requirement and the data comes from the port.

### Application and Infrastructure

- **`ICurrentUserCapabilityResolver.cs`** (Application, modified): new `GetActiveUserTypeAsync`. It is a port: Application
  says what it needs, not how to get it.
- **`CurrentUserCapabilityResolver.cs`** (Infrastructure, modified): the query that lived in the Admin handler. EF Core
  belongs here.

### Hosts

- **Deleted**: each host's `ScopeRequirement`, `ScopeHandler`, `UseCaseResultExtensions` and `DomainExceptionHandler`, and
  Admin's `AdminAccessRequirement` and `PersistedAdminAccessHandler`.
- **`Program.cs`** (three hosts): registers the shared types. Admin's policy now asks for
  `new PersistedCapabilityRequirement(UserType.Admin)`.
- **Controllers**: only a `using` line changes.
- **Host `.csproj` files and `Talabat.slnx`**: reference and list the new project.

### Tests

- **`HostArchitectureTests.cs`** (new): four rules. The shared library references only Application and the framework; no
  host references another host; every API host references the shared library; no host declares its own copy.
- **`PersistedAdminAccessTests.cs`** (new): pins the Admin check over HTTP.
- **`PersistedCapabilityRequirementTests.cs`** (new): `UserType.None` is refused.
- **`Talabat.Customer.API.Tests.csproj`** (modified): a global `using` for the new namespace. Two test files call
  `ToActionResult` directly, and this lets them stay unchanged.

### Documentation

- **`CLAUDE.md`**: the new project in the solution table.
- **`docs/authorization-strategy.md`**: the scope handler now lives in the shared library, not in each host.
- **This walkthrough.**

## 4. Tricky concepts and decisions

- **Why the database query did not move with the handler.** The Admin handler used `TalabatDbContext`. The shared library
  may not reference Infrastructure, so the query sits behind an interface in Application. This is *dependency inversion*:
  both sides depend on the interface.
- **Why a second resolver method.** The existing `GetUserTypeAsync` does not check `IsActive`. The Customer and Delivery
  `CurrentUser` rely on it. Adding the filter there would change their behaviour, and this ticket must not. Using it for
  Admin would have let a deactivated Admin in.
- **The zero-flag trap.** `UserType` is a flags enum, and `anything.HasFlag(UserType.None)` is `true`. A requirement for
  `None` would let every caller through. The constructor throws, so the mistake appears at startup.
- **Is the changed Admin title visible to a client?** No. Only 403, 422 and 500 differed. Admin acts as the order's own
  restaurant and on the delivery's own agent, so the ownership errors (403) cannot happen. The 422 errors come from cart
  and checkout, which Admin does not expose. Nothing maps to 500.
- **Why the architecture tests read `.csproj` files.** The compiler leaves an unused reference out of the assembly. An
  assembly check would miss a forbidden reference until someone used it.
- **Why hosts are discovered.** The tests find every project with the Web SDK, so the Owner host is covered as soon as it
  exists. Discovery also asserts the four known hosts, so it cannot pass by finding nothing.
- **Tests that pass at once need proof.** Moved code has no natural red test. So we broke the code on purpose, saw the
  tests fail, and reverted:

  | Mutation | Tests that failed |
  |---|---|
  | M1: Conflict → 400 in the shared mapping | 14 Admin, 4 Delivery, 3 Customer |
  | M2: any stored capability accepted | `Admin_role_in_the_token_without_the_stored_capability_is_forbidden` |
  | M3: `IsActive` filter dropped | `Deactivated_admin_is_forbidden` |
  | M4: deleted users visible | `Soft_deleted_admin_is_forbidden` |
  | M5: `None` guard removed | `Requirement_without_a_capability_is_refused_because_every_user_would_satisfy_it` |
  | M6: shared library references Infrastructure | `ApiShared_references_only_the_Application_project_and_the_AspNetCore_framework` |
  | M7: Admin host references the Customer host | `No_host_references_another_host` |

  M1 matters most: one edit broke tests in all three hosts, so all three really use the shared mapping.
- **Left alone on purpose.** The Customer and Delivery hosts also share a small OpenAPI visitor
  (`NumericSchemaTypeOpenApiVisitor`) and similar JWT setup. The ticket does not list them.

## 5. Commit trail

1. `test(admin): pin the persisted admin access check before moving it`: passes on the old code, so it records the
   behaviour to keep.
2. `test(architecture): require shared host plumbing and independent hosts`: red. Three of the four rules fail, and one
   lists the 12 copies.
3. `refactor(api): share the host plumbing through Talabat.Api.Shared`: green, with the mutation proof.
   One exception to test-first: the `UserType.None` guard was written before its test, so that test was never red first.
   Mutation M5 (remove the guard, see the test fail) is its only proof.
4. `docs(learning): add the P6-T1 walkthrough`: this document.

## 6. Self-check questions

1. Why may `Talabat.Api.Shared` not reference Infrastructure, and how does its handler still read the database?
2. A token says `role: Admin`, but the capability was removed a minute ago. Which component refuses the request, and with
   which status?
3. What would go wrong if Admin used the existing `GetUserTypeAsync`?
4. Why does `PersistedCapabilityRequirement` refuse `UserType.None`?
5. The Admin access tests passed the first time they ran. How do we know they can fail?
