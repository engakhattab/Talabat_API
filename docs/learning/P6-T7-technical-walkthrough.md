# P6-T7: Catalog editing (description, products, Removed)

Issue: [#76](https://github.com/engakhattab/Talabat_API/issues/76) (part of [#68](https://github.com/engakhattab/Talabat_API/issues/68)).
Spec: [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md), sections "Domain"
(Restaurant concurrency, Profile, Products, Checkout), "Catalog and settings commands", "API contract" and
"Persistence"; decisions Q6, Q10, Q14, Q19; user stories 42–56.

## 1. Domain and business intent

A Restaurant Owner now maintains their own menu. Three glossary terms from [`CONTEXT.md`](../../CONTEXT.md) must not be
mixed up:

| Term | Who decides | Customer sees | Way back? |
|---|---|---|---|
| **Listed** (restaurant) | Admin | an unlisted restaurant is not in the list | yes |
| **Unavailable** (product) | owner | the product on the menu, not orderable | yes, mark available |
| **Removed** (product) | owner | nothing | **never** |

Rules fulfilled:

- **Profile (Q6)**: the owner edits the description only. Name and pickup address stay with the Admin.
- **Products (Q14)**: add; edit name, description and price together; unavailable/available; remove.
- **Removed is permanent and invisible**: out of the catalog, the menu, and cart and checkout lookups. Any action on a
  removed product is *product not found*, exactly as if it never existed.
- **Unique names**, ignoring case, among the products that are not removed, on add **and** on rename. Removing a product
  frees its name.
- **One version per restaurant (Q10)**: two simultaneous saves on one restaurant end with one `409 ConcurrencyConflict`,
  even when they touch different products. T6 left the test for this rule to T7.
- **No price snapshot (Q19)**: the cart shows, and checkout charges, today's price.

## 2. Layer-by-layer flow

```text
PUT    /api/owner/restaurants/{restaurantId}/description
GET    /api/owner/restaurants/{restaurantId}/products
POST   /api/owner/restaurants/{restaurantId}/products
PUT    /api/owner/restaurants/{restaurantId}/products/{productId}
POST   /api/owner/restaurants/{restaurantId}/products/{productId}/mark-available | /mark-unavailable
DELETE /api/owner/restaurants/{restaurantId}/products/{productId}

  Talabat.RestaurantOwner.API
    RestaurantOwnerAccess policy → 401 / 403
    DTO attributes (required, length, price ≥ 0.01) → 400 ValidationFailed, nothing loaded
    ProductsController / RestaurantsController   ownerId = token subject
      └─ AddProduct | UpdateProduct | SetProductAvailability | RemoveProduct | UpdateDescription handler (Application)
           └─ OwnedRestaurantScope.ChangeAsync(ownerId, restaurantId, transition)
                ├─ load the restaurant with ALL its products, tracked
                │     missing or not the caller's ⇒ 404 RestaurantNotFound, nothing saved
                ├─ transition(restaurant)
                │     ProductNotFoundException  → 404 ProductNotFound
                │     DuplicateProductException → 409 DuplicateProduct
                └─ SaveChanges
                     TalabatDbContext: a product changed? then write the restaurant row too
                     UPDATE Restaurants … WHERE RowVersion = <the one loaded>
                     0 rows ⇒ 409 ConcurrencyConflict
           └─ re-read the product or the details through IRestaurantOwnerQueries → 200 / 201; remove → 204

Customer side (no route and no contract change):
  GET  /api/catalog/restaurants/{id}/menu → restaurant.Products         (removed ones are not in it)
  POST /api/me/cart/items                 → GetProductSnapshotAsync     (removed → 404 ProductNotFound)
  GET  /api/me/cart                       → CartMapper → FindLastPrice  (the line stays readable)
  POST /api/me/checkout                   → restaurant.FindProduct      (removed → 422 unavailableItems)
```

## 3. File-by-file breakdown

### Domain

- **`Aggregates/Catalog/Product.cs`**: `IsRemoved`, `Edit(...)` and `Remove()`. The methods are `internal`: only the
  aggregate root, `Restaurant`, may change a product. `Edit` checks every value before it assigns the first, so a refused
  edit cannot leave half a change.
- **`Aggregates/Catalog/Restaurant.cs`**:
  - `Products` and `FindProduct` skip removed products. The menu, checkout and every transition read through these two,
    so the rule lives in one place and they all follow it. (This is the same payoff as `IsOpenAt` in T6.)
  - `GetRequiredProduct` is now built on `FindProduct`, which is what makes *every* transition refuse a removed product.
    An id below 1 used to throw an argument error (400); it is now simply not found.
  - `EnsureNameIsFree(name, except)`: the uniqueness rule, shared by add and rename. `except` lets a product keep or
    re-case its own name. It belongs to the root because one product cannot see its siblings.
  - `UpdateDescription`, `UpdateProduct`, `RemoveProduct`.
  - `FindLastPrice`: the one deliberate exception, see section 4.

### Application

- **`RestaurantOwners/RestaurantSettings/OwnedRestaurantScope.cs`**: T6's load → check → transition → save is now the
  generic `ChangeAsync<T>`. `UpdateAsync` (returns details) and `UpdateProductAsync` (returns the product) sit on top.
  The ownership check still exists exactly once.
- **`RestaurantOwners/RestaurantSettings/UpdateDescriptionHandler.cs`** (new) and its command record.
- **`RestaurantOwners/CatalogCommands/`** (new): `AddProductHandler`, `UpdateProductHandler`,
  `SetProductAvailabilityHandler`, `RemoveProductHandler` and their commands. Availability is one handler with a flag:
  the two routes differ only in the value they set.
- **`RestaurantOwners/GetOwnedProducts/`** (new): the read use case.
- **`RestaurantOwners/Queries/`**: `GetOwnedProductsAsync`, `GetOwnedProductAsync` and the `OwnedProduct` model.
- **`Basket/Mapping/CartMapper.cs`**: prices each line with `FindLastPrice` instead of the visible catalog.
- **`Common/Results/`**: the codes `DuplicateProduct` (before, the fallback would have leaked the class name
  `DuplicateProductException`) and `ValidationFailed`.
- **`DependencyInjection.cs`**: registrations.

### Infrastructure

- **`Persistence/Configurations/RestaurantConfiguration.cs`**: maps `IsRemoved` with a database default of 0, and filters
  the unique index `UX_Products_RestaurantId_Name` with `[IsRemoved] = 0`. Without the filter the domain would allow a
  reused name and SQL Server would refuse it.
- **`Persistence/Migrations/…_AddProductRemoval.cs`**: adds the column and recreates that index with the filter. No
  backfill: every existing product stays in the catalog. The scaffolder also wrote four `UpdateData` calls with **no
  columns** for the seed rows; they did nothing and were deleted. Always read a generated migration.
- **`Persistence/TalabatDbContext.cs`**: before each save, writes the restaurant row of every changed product. See
  section 4.
- **`Persistence/Repositories/RestaurantRepository.cs`**: `GetProductSnapshotAsync` (add to cart) skips removed products.
  It queries `Products` directly and never touches the aggregate, so it has to repeat the rule.
- **`Persistence/Queries/RestaurantOwnerQueries.cs`**: the catalog projection, ordered by name then id. It repeats the
  rule for the same reason.

### Owner host

- **`Controllers/ProductsController.cs`** (new) and `UpdateDescription` in **`RestaurantsController.cs`**.
- **`Contracts/Products/ProductContracts.cs`** (new), `UpdateDescriptionRequest` in
  **`Contracts/Restaurants/RestaurantSettingsRequests.cs`**: the lengths equal the column lengths.
- **`Extensions/ValidationProblems.cs`** (new) and one line in **`Program.cs`**: gives attribute failures an `errorCode`.
- **`openapi/owner-api.json`**: regenerated; additions only.

### Tests

- **`Talabat.Domain.Tests/Catalog/RestaurantCatalogEditingTests.cs`** (21 cases): the rules of section 1.
- **`Talabat.Application.Tests/.../GetCartHandlerTests.cs`** (1 case): the cart with a removed product.
- **`Talabat.RestaurantOwner.API.Tests/OwnerCatalogTests.cs`** (66 cases): every route, validation, ownership, access,
  row version and the real race.
- **`Talabat.RestaurantOwner.API.Tests/Infrastructure/SaveRendezvous.cs`** (and one line in the factory): makes two saves
  meet, see section 4.
- **`Talabat.Customer.API.Tests/CatalogEditingTests.cs`** (5 cases): menu, checkout, cart, add to cart, new price.
- **`Talabat.Infrastructure.Tests/Persistence/ProductRemovalPersistenceTests.cs`** (2 cases): the migration on an existing
  database, and a reused name in SQL Server.

## 4. Tricky concepts and decisions

- **A rowversion protects a row, not an aggregate.** SQL Server changes `Restaurants.RowVersion` only when *that row* is
  written. Editing a product writes `Products`, so two owners editing two products would both succeed, each having
  checked name uniqueness against a menu the other was changing. `TalabatDbContext` closes the gap: when a product
  changed, it marks the restaurant's `ModifiedAt` as modified. EF then sends `UPDATE Restaurants … WHERE RowVersion = …`,
  which bumps the version and fails for the second writer. It is in the context, not in an interceptor, because each
  host and test registers interceptors by hand and could forget one.
- **The price trap.** `CurrentPrice` is an *owned type*. Replacing it changes the `Money` entry in EF's change tracker,
  while the `Product` entry stays `Unchanged`. A check on the product's state alone misses a price-only edit. The
  `"price"` concurrency cases exist for this.
- **Testing a race without luck.** Two parallel requests usually finish one after the other, and the test would prove
  nothing. `SaveRendezvous` is an EF interceptor that, once armed, holds each save until two have arrived. By then both
  requests have loaded the same version, so exactly one must lose, every time. The loser then retries and succeeds.
- **The cart must survive a removal.** `CartMapper` used to throw `CurrentProductPriceMissing` (409) for a line whose
  product it could not price. With removal, that would answer 409 to `GET /api/me/cart`: checkout would tell the customer
  to fix a cart they could no longer open. The line now keeps the product's **last price**, just as an unavailable
  product's line does. The Customer contract has no "removed" flag on a line and must not change, so checkout is what
  reports it. `FindLastPrice` returns only a price, so it cannot be used to order.
- **Removed is not the audit soft delete.** `AuditableEntity.IsDeleted` can be restored and hides the row from every EF
  query. Removed is a domain state with no way back, and the row must stay readable for the cart's last price. Deleting
  the row is impossible anyway: past order items have a foreign key to it.
- **Two 404s.** A restaurant that is not yours is `RestaurantNotFound`; inside your own restaurant, a product that is
  missing, removed or someone else's is `ProductNotFound`. Within each, the bodies are identical, so nothing can be
  probed.
- **Validation tiers.** Attributes catch bad input before anything is loaded (400). The domain still guards required text.
  The smallest price is `0.01`: `0.001` is positive but the column has two decimals, so it would be stored as 0. The
  largest is what `decimal(18,2)` can hold, so a huge price is a 400 and not a 500. A third decimal is rounded by the
  column, and the response is re-read after the save, so the owner sees the stored price.
- **`imageUrl` is the stored path**, relative to the Customer API, which serves the files. The Owner host has no public
  image origin, and image editing is out of scope.
- **Left out on purpose.** The spec (Q16, user story 61) wants `prepare` to leave Cairo Grill listed *and not paused*. The
  owner fixture (`E2EStaffFixtures`, T2) lists it but never resumes it, because Paused did not exist yet. That belongs to
  the owner fixture, not to catalog editing, so it stays open for the Gate. A fixture that restores catalog edits is
  decided in the Phase 7 grilling.
- **Mutation checks.** Each was made by hand, run, and reverted; none was committed.

  | Mutation | Failing tests |
  |---|---|
  | drop `restaurant.OwnerId != ownerId` in `OwnedRestaurantScope` | 12: all 6 `Write_on_a_foreign_and_on_a_missing_restaurant…` and T6's 6 ownership cases |
  | do not touch the restaurant row in `TalabatDbContext` | 12: 5 `Every_catalog_write_changes_the_restaurants_row_version` (all but description) and all 7 `Two_simultaneous_saves…` |
  | ignore the owned price in `IsChanged` | 2: the `price` races |
  | drop `!product.IsRemoved` in `GetProductSnapshotAsync` | 1: `Removed_product_cannot_be_added_to_a_cart` |

  The ownership cases compare the stored catalog **and** RowVersion before and after, because T6 showed that a 404 can
  hide a write.

## 5. Commit trail

1. `test(owner): specify catalog editing and Removed products before building them` (red): 95 new cases, 94 fail. The one
   that passes pins the existing duplicate-name rule on add.
2. `feat(owner): let the owner edit the description and the product catalog` (green): everything but the contract file.
3. `chore(contract): regenerate the Owner API contract with the catalog routes`: parity green again.
4. `docs(learning): add the P6-T7 walkthrough`: this document, with the mutation record.

## 6. Self-check questions

1. Two owners edit two *different* products at the same moment. Which SQL statement makes one of them fail, and why would
   it not fail without `TouchRestaurantsOfChangedProducts`?
2. Why does a price-only edit leave the `Product` entry `Unchanged`?
3. Which three places had to learn about `IsRemoved` separately, and why could they not use `Restaurant.Products`?
4. Why does the unique index need a filter when the domain already checks names?
5. What would a customer see if `CartMapper` still priced lines from `Restaurant.Products`?
