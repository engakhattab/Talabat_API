# B1 — Catalog photos and restaurant names in the Customer contract

Ticket: [#42](https://github.com/engakhattab/Talabat_API/issues/42) · Phase 3 (Customer order tracking), first ticket ·
Design: frontend `specs/006-customer-order-tracking/design.md` D6, D7, D8, §3, §4 B1 (tests 1–13).

## 1. Domain and business intent

Customers must see real food and know which restaurant each order and cart belongs to. B1 carries **every** Phase 3
contract change, so the frontend copies the contract and regenerates its client once (D8).

- **Catalog photos (D6).** Every seeded and provisioned *Restaurant* and *Product* has a photo. Only CC0 / Public Domain
  images are allowed (no UI attribution, safe in a public repo). They are committed and served by the Customer API, not
  hotlinked. The database stores a **relative** path (`/images/catalog/...`), and the API returns an **absolute** URL
  built from configuration. The frontend never builds image URLs.
- **Restaurant name, snapshot vs live (D7).** An *Order* is an immutable purchase record. It already snapshots item
  names, prices and the delivery address, so it now also snapshots `RestaurantName` at checkout. Renaming the restaurant
  later does not change old orders. A *Cart* is not a purchase record, so it shows the restaurant's **current** name
  (`null` for an empty cart).
- **No backfill.** Existing orders have no truthful name, so the new column has no default and the local `talabat`
  database is dropped and recreated (owner-approved for Phase 3, as in Phase 2).

## 2. Layer-by-layer flow

**Menu / restaurant list (read).** `GET /api/catalog/restaurants/{id}/menu` → `CatalogController` →
`GetRestaurantMenuHandler` (Application, unchanged: `MenuProduct` already carried `ImageUrl`) → repository → back in the
controller, `CatalogImageUrls.ToAbsolute(p.ImageUrl)` turns `/images/catalog/products/x.webp` into
`https://localhost:7056/images/catalog/products/x.webp`. The restaurant list does the same.
The image itself is served by `app.UseStaticFiles()` from `Talabat.API/wwwroot`.

**Checkout (write).** `POST /api/me/checkout` → `CheckoutHandler` loads the restaurant (it already did, to check opening
hours) and passes `restaurant.Name` to `Order.CreateFromCheckout`. The aggregate requires the name, trims it and caps it at
200. EF persists it to `Orders.RestaurantName` in the same transaction as the fulfillment (BR-FUL-001 unchanged).

**Orders (read).** `OrderMapper` copies `order.RestaurantName` into `OrderSummary` / `OrderDetails` → `OrderSummaryDto` /
`OrderDetailResponse`. No join to `Restaurants`: the snapshot is the source.

**Cart (read).** Every cart handler already loads the restaurant to price lines live. `CartMapper` now also copies
`restaurant.Name`. `CartDetails.Empty` returns `RestaurantName: null`.

## 3. File-by-file breakdown

### Images slice
| File | What and why |
|---|---|
| `Talabat.API/wwwroot/images/catalog/{restaurants,products}/*.webp` | Six CC0 photos from Wikimedia Commons, centre-cropped to 4:3, 800×600 WebP, all < 150 KB. They live in the **Customer host** because that host serves them. |
| `Talabat.API/IMAGE-CREDITS.md` | One row per file: path, use, source page, author, licence. It is a test input (test 5), so a missing credit is a red build. |
| `Talabat.API/Extensions/CatalogImageUrls.cs` | Host-side service that makes stored paths absolute from the required `PublicOrigin` setting; it throws at startup if the setting is missing or not http(s). URL composition is a **presentation** concern (it depends on where the host is deployed), so it is not in Domain/Application. |
| `Talabat.API/Program.cs` | Registers `CatalogImageUrls` (singleton) and `UseStaticFiles()`. |
| `Talabat.API/appsettings.json` | `"PublicOrigin": "https://localhost:7056"` (the https launch profile). Phase 10 makes URLs config-driven per environment. |
| `Talabat.API/Contracts/Catalog/MenuResponse.cs` | `MenuProductDto` gains `string? ImageUrl`; the Application model already had it and only the DTO dropped it. |
| `Talabat.API/Controllers/CatalogController.cs` | Maps both image fields through `CatalogImageUrls`. |
| `Talabat.Infrastructure/Persistence/Configurations/CatalogImages.cs` | The relative paths as constants, shared by the seed and the E2E provisioner so they cannot disagree. |
| `.../CatalogSeedData.cs` | `HasData` uses the constants. |
| `.../Migrations/*_SeedCatalogImages.cs` | `UpdateData` for the six seeded rows (EF's way of changing `HasData`). |
| `Talabat.Infrastructure/Development/E2E/E2EProvisioner.cs` | The provisioned restaurant and its two products get images, on create **and** on repair (it used to force `null`). |
| `.gitattributes` | `*.webp binary`, so line-ending conversion never touches the photos. |

### Restaurant-name slice
| File | What and why |
|---|---|
| `Talabat.Domain/Aggregates/Ordering/Order.cs` | `RestaurantName` (private setter) and `RestaurantNameMaxLength = 200`; `CreateFromCheckout(…, restaurantName, …)` enforces required/trimmed/≤200. This is an **aggregate invariant**: the order guarantees its own snapshot is valid. |
| `Talabat.Application/Ordering/Checkout/CheckoutHandler.cs` | Passes `restaurant.Name`. Choosing *which* name to snapshot is **use-case orchestration**. |
| `Talabat.Infrastructure/.../OrderConfiguration.cs` | `nvarchar(200) NOT NULL`, using the domain constant. |
| `.../Migrations/*_AddOrderRestaurantNameSnapshot.cs` | Adds the column; EF's generated `defaultValue: ""` was **removed** on purpose (see §4). |
| `Talabat.Application/Ordering/Models/OrderSummary.cs`, `OrderDetails.cs`, `Mapping/OrderMapper.cs` | Carry the snapshot. |
| `Talabat.Application/Basket/Models/CartDetails.cs`, `Mapping/CartMapper.cs` | Carry the live name; `null` when empty. |
| `Talabat.API/Contracts/Orders/OrderContracts.cs`, `Contracts/Cart/CartContracts.cs`, `Controllers/OrderController.cs`, `Controllers/CartController.cs` | Expose `restaurantName` on the DTOs. |
| `Talabat.API/openapi/customer-api.json` | Regenerated once (additions only). |

### Tests
| File | Tests |
|---|---|
| `tests/Talabat.Customer.API.Tests/CatalogEndpointTests.cs` | 1 `Menu_product_exposes_absolute_image_url_when_set`, 2 `…_is_null_when_product_has_no_image`, 3 `Restaurant_summary_image_url_is_absolute`, 6 `Catalog_image_is_served_as_static_file` |
| `tests/Talabat.Customer.API.Tests/Infrastructure/CustomWebApplicationFactory.cs` | Pins `PublicOrigin` to `https://customer.test` so the URL tests assert literal values; helpers for a fresh customer, a restaurant with a cart, and a rename. |
| `tests/Talabat.Infrastructure.Tests/Persistence/CatalogImageSeedTests.cs` + `CatalogImageFiles.cs` | 4 every seeded item's image exists on disk; 5 every file **and** every seeded path has a CC0/PD credit row. |
| `tests/Talabat.Infrastructure.Tests/Development/E2E/E2EProvisionerTests.cs` | 7 `Provisioned_e2e_catalog_has_images` |
| `tests/Talabat.Domain.Tests/Ordering/OrderTests.cs` | 8 required / trimmed, plus the 200-character limit (review follow-up). |
| `tests/Talabat.Application.Tests/Ordering/Checkout/CheckoutHandlerSuccessTests.cs` | 9 `Checkout_snapshots_the_restaurant_name_on_the_order` |
| `tests/Talabat.Customer.API.Tests/OrderEndpointTests.cs` | 10 snapshot survives a rename |
| `tests/Talabat.Customer.API.Tests/CartEndpointTests.cs` | 11 live name; empty cart → `null` |
| `tests/Talabat.Infrastructure.Tests/Persistence/OrderPersistenceTests.cs` | 12 round-trip; migration applies on an empty DB (`NOT NULL`, length 200) |
| `tests/Talabat.Infrastructure.Tests/Persistence/DeliveryOperationalMigrationTests.cs` | Re-arranged (see §4); assertions unchanged. |
| 16 other test files | Every `Order.CreateFromCheckout` call gains a `restaurantName:` argument (arrangement only). |

## 4. Tricky concepts and decisions

- **Snapshot vs live is a modelling decision, not a query trick.** A join to `Restaurants` would show a renamed
  restaurant's new name next to old item names. An inner join would also hide orders of deleted restaurants. Storing the
  name on the order keeps the record honest. The cart is the opposite case: it should show what is true *now*.
- **Why the migration has no default.** EF adds `defaultValue: ""` to make a NOT NULL column addable to a non-empty table.
  That would silently give old orders an empty name, which breaks the domain invariant. Without the default, the
  migration **fails loudly** on a database that has orders. That is the intended "drop and recreate".
- **Consequence for an old migration test.** `DeliveryOperationalMigrationTests` (Phase 1 delivery backfill) created an
  order with the *current* model on an *old* schema and migrated to head. Both now fail: the model has a column the old
  schema lacks, and a database with orders cannot pass the new migration. The test now inserts its order with SQL and
  migrates only to `AddDeliveryFailureReasonCode`, the last migration it needs. It still proves the same backfill.
- **Absolute URLs in the host, relative paths in the DB.** The same database can be served from localhost, staging or
  production. Only the host knows its public origin. `CatalogImageUrls` fails fast at startup when `PublicOrigin` is
  missing, because a wrong origin would otherwise show up as broken images.
- **Where the domain stops.** `Restaurant` itself does not enforce a 200-character name (EF does). The order snapshot
  does, as design §3 asks, using a constant that the EF mapping reuses, so the two cannot drift apart.
- **Red with compile-only stubs.** As in earlier tickets, the red commit added `Order.RestaurantName` (empty, ignored by
  EF) and the new parameter, so the tests compiled and failed at runtime instead of breaking the build.
- **Parity test blind spot.** `CommittedOpenApi_MatchesRuntimeDocument` compares only `paths`; schema additions sit
  behind `$ref`, so it stayed green before regeneration. The contract was regenerated anyway, as D8 requires. Comparing
  `components` too would close the gap (a possible follow-up).
- **Photo choice.** Commons metadata (`LicenseShortName = CC0`) was checked for each file, and every candidate was looked
  at. Rejected: a "margherita" that was not one, a platter with a soft-drink logo, and weak hearth/skewer shots.

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(catalog): … (red)` | Tests 1–7 fail: no `imageUrl`, no static files, null seed images, no credits. |
| `feat(catalog): … (green)` | Photos, credits, seed + migration, provisioner, absolute URLs, static files. |
| `test(ordering): … (red)` | Tests 8–12 fail at runtime behind compile-only stubs. |
| `feat(ordering): … (green)` | Snapshot on `Order`, migration without default, read models/DTOs, live cart name; migration test re-arranged (D7). |
| `chore(openapi): regenerate the Customer contract for B1` | The single regeneration (test 13). |
| `test(ordering): … 200 characters (red)` / `fix(ordering): … (green)` | Review follow-up: §3 max length in the domain. |
| `refactor(catalog): …` | Shared http(s) check; no behaviour change. |

Full suite: 922 tests green (Domain 157, Application 369, Infrastructure 87, Architecture 20, Admin 43, Customer 102,
Delivery 69, Identity 75) before the review follow-ups. After them, the Domain (158) and Customer API (102) suites were
re-run green.

## 6. Self-check questions

1. Why does `Order` snapshot the restaurant name while the cart reads it live? What would go wrong in each case if
   you swapped them?
2. EF generated `defaultValue: ""` for the new column. Why was it removed, and what must a developer do locally before
   running the migration?
3. Why is the absolute image URL built in the Customer API host and not in the Application layer or the database?
4. Test 5 checks both directions (files → credits and seeded paths → credits). Which mistake does each direction catch?
5. Why did `DeliveryOperationalMigrationTests` stop migrating to head, and why is that not weakening the test?
