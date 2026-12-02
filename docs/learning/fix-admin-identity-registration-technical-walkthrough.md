# Fix walkthrough: the Admin API host did not register Identity

> Branch: `fix/admin-identity-registration` → `main` · Found while verifying
> [engakhattab/Talabat_API#40](https://github.com/engakhattab/Talabat_API/pull/40) (Admin launch settings), between
> Phase 2 and Phase 3.

## 1. Domain and business intent

No business rule changes. The Admin API is how an **Admin** acts on a restaurant's behalf (accept, reject, start
preparing, mark ready, cancel, release a **Delivery Agent**) until the Restaurant Owner app exists (design D11). Its
authorization re-reads the caller's persisted capabilities, and the dev-only `advance-order` tool runs through the same
infrastructure. All of these depend on `UserManager<User>`, ASP.NET Core Identity's service for reading and changing
users. The Admin host never registered it, so the host could not start in Development. Phase 3 drives its live
customer journey through these Admin steps and `advance-order`, so the host has to work.

## 2. Layer-by-layer flow

```text
Program.cs (host composition root)
  ├─ AddApplication()            → handlers, e.g. CreateCustomerProfileHandler
  ├─ AddInfrastructure(config)   → UserCapabilityService, E2EProvisioner, E2EOrderAdvancer …   (need UserManager<User>)
  └─ AddUnifiedUserIdentityCore() → UserManager<User>, RoleManager, EF stores               ← was missing
```

`AddInfrastructure` registers services that *consume* Identity but deliberately does not register Identity itself:
each host decides how Identity is set up. The Identity host uses full ASP.NET Core Identity with cookies and Duende;
the API hosts need only the core user store, via `AddUnifiedUserIdentityCore()`. The Customer and Delivery hosts call
it. The Admin host did not.

**Why Development crashed but the host "seemed fine" before:** in the `Development` environment,
`WebApplication.CreateBuilder` turns on `ValidateOnBuild`, so the container tries to construct every registration at
startup and fails fast on a missing dependency. Other environments skip that check, so a missing dependency only fails
when a request first needs it.

## 3. File-by-file breakdown

| File | Change | Why it lives there |
|---|---|---|
| `tests/Talabat.Admin.API.Tests/HostStartupTests.cs` (new) | Builds the host from `Program.cs` only (a bare `WebApplicationFactory<Program>`, no overrides) in Development, and asserts it starts and resolves `UserManager<User>` and `IE2EOrderAdvancer`. | The bug is in the composition root, so the test must use the composition root alone. It is the API test project because it owns `Program`. |
| `src/Talabat/Talabat.Admin.API/Program.cs` | `builder.Services.AddUnifiedUserIdentityCore();` after `AddInfrastructure`, plus its `using`. | Service registration belongs in the host; same line and position as the Customer and Delivery hosts. |
| `tests/Talabat.Admin.API.Tests/Infrastructure/AdminWebApplicationFactory.cs` | Removed its own `AddIdentityCore<User>()…`. | That line is why 42 Admin tests never saw the bug: the test host had a registration the real host lacked. Now the tests exercise the real registration. |
| `.claude/launch.json` (`admin-api`) | `--environment Development` → `--no-launch-profile -e ASPNETCORE_ENVIRONMENT=Development`. | See section 4: the old flag silently ran the host in Production. |
| `CLAUDE.md` | One gotcha about `dotnet run --environment`. | So the next agent or developer does not repeat it. |

## 4. Tricky concepts and decisions

- **A test fixture can hide a production bug.** `WebApplicationFactory` lets tests replace services, which is useful
  (test database, fake authentication). But adding a service the host *should* register itself makes the tests pass
  against a host that does not exist in production. Rule of thumb: override, never supply what is missing.
- **`dotnet run --environment` is not `--environment` for ASP.NET Core.** For the app,
  `--environment Development` is a host argument. For the .NET 10 `dotnet run` command, `-e/--environment`
  takes `NAME="VALUE"` and sets an environment variable. `Development` alone set nothing useful, so the host fell back
  to Production. Always check the "Hosting environment" log line.
- **Why `--no-launch-profile` in the launch entry?** The committed Admin launch profile arrives in #40. Making the
  entry explicit means it runs in Development whichever PR merges first, and the `--urls` keeps port 7310.
- **Why not call `AddUnifiedUserIdentityCore()` inside `AddInfrastructure`?** That would hide the decision from the
  Identity host, which configures full Identity differently. Moving it would be a broader refactor across four hosts,
  out of scope for a bug fix.

## 5. Commit trail

| Commit | What it proves |
|---|---|
| `test(admin-api): host starts in Development from its own registrations (red)` | Reproduces the real crash: the same `AggregateException` about `UserManager<User>` |
| `fix(admin-api): register ASP.NET Core Identity so the host starts in Development (green)` | One registration fixes it; the factory duplicate is removed; the launch entry runs in Development |
| `docs(learning): Admin Identity fix walkthrough; dotnet run --environment gotcha` | This document and the `CLAUDE.md` note |

## 6. Self-check questions

1. Why did all 42 existing Admin API tests pass while the real host could not start?
2. Which environment turns on `ValidateOnBuild` by default, and what would the missing registration have done in
   Production instead?
3. What does `dotnet run --environment Development` do in .NET 10, and how do you check which environment a host is in?
4. Why does `AddInfrastructure` not register Identity itself?
