# P6-T2: Restaurant ownership and the test Restaurant Owner

Issue: [#71](https://github.com/engakhattab/Talabat_API/issues/71) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections "Domain",
"Persistence" and "E2E provisioner"; user stories 59–61; Seams 4 and 5.

## 1. Domain and business intent

- **Restaurant Owner** (see [`CONTEXT.md`](../../CONTEXT.md)) is a fourth capability of the unified `User`, next to
  Customer, *Delivery Agent* and Admin. Like the others it is a flag on `UserType` **and** an ASP.NET Core Identity
  role (`RestaurantOwner`). The flag is what the persisted-capability check (T3) re-reads from the database; the role
  is what goes into the token. The two must never disagree (blueprint D8).
- **Restaurant ownership** (spec Q3): a restaurant has **at most one** owner; one owner may own **many** restaurants.
  That is a nullable `OwnerId` on `Restaurant` pointing at `AspNetUsers.Id`, not a join table.
- **Rules fulfilled in this ticket**
  - `GrantRestaurantOwner` is idempotent, and is applied only through `IUserCapabilityService.GrantRestaurantOwnerAsync`
    (role sync + security stamp).
  - `AssignOwner` sets the owner; assigning the same owner again is a no-op; a non-positive id is refused.
  - `Restaurant` gains a `RowVersion` (the 409 rule for catalog/settings writes uses it from T5 on).
  - Migration `AddRestaurantOwnership` is additive, no backfill: the seeded restaurants stay unowned.
  - `prepare` gives the project a marker-owned test Restaurant Owner of restaurant 1 "Cairo Grill" and leaves Cairo
    Grill listed (story 61). The password comes only from `E2E_OWNER_PASSWORD` (story 60).
- **Not in this ticket**: the Owner API host and its policy (T3), Paused (T4, so "not paused" is trivially true today),
  revocation and Admin-facing grant endpoints (Phase 8).

## 2. Layer-by-layer flow

There is no HTTP route yet; the only caller is the E2E provisioner (`--e2e-provision prepare`).

```text
Talabat.Identity  --e2e-provision prepare
   └─ E2EProvisioner (Infrastructure, dev only)          one DB transaction for the whole run
        └─ E2EStaffFixtures.EnsureRestaurantOwnerAsync
             ├─ EnsureUserAsync (marker check, create or restore, password from E2E_OWNER_PASSWORD)
             ├─ IUserCapabilityService.GrantRestaurantOwnerAsync      (Application port)
             │     └─ UserCapabilityService (Infrastructure)          savepoint inside the outer transaction
             │           ├─ User.GrantRestaurantOwner()               (Domain: flag)
             │           ├─ SynchronizeCapabilityRolesAsync           (Identity: role)
             │           └─ UserManager.UpdateSecurityStampAsync      (old cookies/refresh tokens invalid)
             └─ Restaurant.AssignOwner(owner.Id) + Activate()          (Domain), SaveChanges
```

The JSON gains `restaurantOwner: { id, email, restaurantId }`.

## 3. File-by-file breakdown

### Domain

- **`Talabat.Domain/Aggregates/Users/User.cs`**: `GrantRestaurantOwner()` ORs the `RestaurantOwner` flag into
  `UserType`. A bitwise OR is idempotent by nature and keeps every other capability. It lives on the aggregate because
  the flag is the aggregate's state; it does *not* touch roles, because roles are Identity (Infrastructure) data. That
  is why the doc comment says "apply it only through `IUserCapabilityService`".
- **`Talabat.Domain/Aggregates/Catalog/Restaurant.cs`**: `OwnerId` (`int?`), `RowVersion` (`byte[]`) and
  `AssignOwner(int)`. The guard (`Guard.Positive`) runs before any change, so a bad id leaves the old owner in place.
  The domain knows only an id, never a `User` navigation: aggregates reference each other by id.

### Application

- **`Talabat.Application/Abstractions/IUserCapabilityService.cs`**: new `GrantRestaurantOwnerAsync(userId)`. The port
  lives in Application so a future use case (Phase 8's Admin grant) can call it without knowing about Identity.

### Infrastructure

- **`Identity/UserCapabilityService.cs`**
  - `GrantRestaurantOwnerAsync`: load the user (unknown, inactive or deleted → `UserNotFound`). If the flag **and** the
    role are already there, commit and return: nothing changed, so the security stamp is left alone and live sessions
    survive. Otherwise grant the flag, save, synchronise roles from the flags, refresh the stamp, commit. A flag whose
    role drifted away is therefore repaired too.
  - **Bug fix**: the savepoint name was `sp_uc_` + 32 hex digits = 38 characters, but SQL Server allows 32. The
    savepoint branch (used when a caller already holds a transaction) had never run before; the provisioner is its first
    caller. It now keeps 30 characters.
- **`Persistence/Configurations/RestaurantConfiguration.cs`**: `RowVersion` as `IsRowVersion()` (SQL `rowversion`,
  database-generated, concurrency token), `OwnerId` with `HasOne<User>().WithMany().HasForeignKey(...)`
  `Restrict`, and index `IX_Restaurants_OwnerId` (T3's "my restaurants" query filters on it). Restrict, because deleting
  a user must not silently delete restaurants; users are soft-deleted anyway.
- **`Persistence/Migrations/20261221231457_AddRestaurantOwnership(.Designer).cs`** + model snapshot: generated with
  `--startup-project src/Talabat/Talabat.API`. Adds the nullable column, the `rowversion` column, the index and the
  foreign key. EF also emitted `UpdateData(... OwnerId = null)` for the two seeded rows; it is a no-op (the new
  column is already null) and was left as generated.
- **`Development/E2E/E2EProvisioningOptions.cs`**: `RestaurantOwnerEmail`.
- **`Development/E2E/E2EStaffFixtures.cs`**: `EnsureRestaurantOwnerAsync` and `FindRestaurantOwnerAsync`. They reuse the
  existing `EnsureUserAsync` marker rules: the email must contain the fixture marker, an existing account must have the
  fixture display name (`Talabat E2E Restaurant Owner [<marker>]`), otherwise `owner_fixture_not_owned`, and a real
  person's account is never taken over. The user is saved **before** the grant, because the capability service reads it
  through a query, and the soft-delete filter would hide a restored-but-unsaved user.
- **`Development/E2E/E2EProvisioner.cs`**: calls the owner fixture after the staff fixtures (`prepare` and `restore`
  ensure it; `make-negative-product-unavailable` only reads it) and adds `RestaurantOwner` to the result.
- **`Development/E2E/E2EProvisioningContracts.cs`**: `E2ERestaurantOwnerResult(Id, Email, RestaurantId)`, null-ignored
  in JSON like `admin` and `deliveryAgent`.

### Identity host

- **`Talabat.Identity/appsettings.json`**: `E2E:Provisioning:RestaurantOwnerEmail = e2e.owner@talabat.test`. No
  password anywhere in configuration files.

### Tests

- **`tests/Talabat.Domain.Tests/UserCapabilityTests.cs`** (+3) and **`Catalog/RestaurantOwnershipTests.cs`** (new):
  Seam 4.
- **`tests/Talabat.Infrastructure.Tests/Identity/UserCapabilityServiceTests.cs`** (+5): on SQL Server, read back with a
  fresh provider so the assertions see the database, not the change tracker.
- **`tests/Talabat.Infrastructure.Tests/Persistence/RestaurantOwnershipMigrationTests.cs`** (new): upgrade from the last
  migration with an order present, fresh database vs model, foreign key.
- **`tests/Talabat.Infrastructure.Tests/Development/E2E/E2ERestaurantOwnerFixtureTests.cs`** (new): Seam 5.
- **`tests/Talabat.Infrastructure.Tests/Development/E2E/E2ETestHost.cs`**: optional `OwnerEmail` on `E2ETestAccounts`
  and `withOwnerPassword` on `CreateProvider`. Existing test classes pass no owner email, so their behaviour is
  unchanged.
- **`tests/Talabat.Application.Tests/TestDoubles/FakeUserCapabilityService.cs`**: implements the new port member.

### Docs

- **`CLAUDE.md`**: provisioner section (test owner, `E2E_OWNER_PASSWORD`, JSON shape), solution table.

## 4. Tricky concepts and decisions

- **Flag and role in one transaction.** `GrantRestaurantOwnerAsync` saves the flag, then the role (Identity's
  `UserStore` saves on its own), then the stamp, all inside one transaction or savepoint. If the role step fails the
  whole thing rolls back, so the database never holds a flag without its role.
- **Why refresh the security stamp?** Cookies and refresh tokens carry the stamp; Identity re-validates it. Changing it
  forces the user to get a fresh token that carries the new `RestaurantOwner` role. An idempotent re-grant does not
  change it, so running `prepare` twice does not sign the test owner out (the "re-run" test pins this).
- **Savepoints.** The provisioner holds one transaction for the whole run. `UserCapabilityService` notices the
  existing transaction and creates a savepoint instead of a new transaction, so its own failure can roll back only its
  part. The 32-character limit is a SQL Server rule (identifiers in `SAVE TRANSACTION`).
- **Assigning a different owner replaces the owner.** The spec says "at most one owner" and "same owner = no-op"; it
  does not ask for a refusal when another owner exists. `AssignOwner` therefore replaces, which also lets the
  provisioner re-take Cairo Grill if someone else was assigned in a dev database. If Phase 8's Admin grant needs a
  refusal, that is a new rule with its own test.
- **RowVersion now, rules later.** Adding the column now keeps all schema for ownership in one migration. Every save of
  a restaurant already sends `WHERE RowVersion = @old`; the "product change bumps the restaurant version" rule and the
  409 mapping come with T5.
- **No backfill.** Existing rows get `OwnerId = NULL` and a fresh `rowversion`; the local `talabat` database does not
  need to be dropped.
- **Contracts.** No HTTP surface changed: Customer, Delivery and Admin OpenAPI parity tests stay green unchanged.

## 5. Commit trail

1. `test(ownership): ...` (red): 25 named cases with throw-only stubs so they compile; 22 failed, 3 already held
   (new restaurant unowned, Production/Staging refusal).
2. `feat(ownership): ...` (green): domain, capability service (+ savepoint fix), EF mapping, migration, provisioner,
   appsettings, `CLAUDE.md`.
3. `docs(learning): ...`: this walkthrough.

## 6. Self-check questions

1. Why does `User.GrantRestaurantOwner()` not add the Identity role itself, and what would break if a caller used it
   directly?
2. A second `prepare` run finds the owner flag and role in place. Why must it not refresh the security stamp?
3. Why does `EnsureRestaurantOwnerAsync` call `SaveChangesAsync` before `GrantRestaurantOwnerAsync`?
4. What does the `rowversion` column do on every `UPDATE Restaurants` today, before T5 adds any 409 mapping?
5. Why is the foreign key `Restrict` and not `Cascade`?
