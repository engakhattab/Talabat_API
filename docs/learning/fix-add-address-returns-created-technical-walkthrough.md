# Fix: adding a default address returns the address that was added

Issue: [#85](https://github.com/engakhattab/Talabat_API/issues/85). A hotfix on `main`, outside the Phase 6 tickets.

## 1. Domain and business intent

- **Terms:**
  - *Customer*: a `User` with the customer capability. Its saved addresses are part of the `User` aggregate.
  - *Default address*: the one address checkout suggests first.
  - *Order*: keeps a snapshot of the delivery address, so an order placed for the wrong address stays wrong.
- **Rules involved** (none of them changes):
  - **BR-CUS-002**: a customer can have several addresses.
  - **BR-CUS-003**: only one address can be the default.
  - **BR-CUS-004**: an exact duplicate is rejected.
  - **BR-CUS-005**: checkout needs a delivery address.
- **The bug:** a customer added an address at checkout with "Make this my default address" ticked.
  `POST /api/me/addresses` answered with an *older* address. The Customer app selects the address it gets back, so the
  order went to the older home.

## 2. Layer-by-layer flow

1. **API**: `AddressController.AddAddress` takes the customer id from the token, builds an `AddCustomerAddressCommand`
   and calls the handler.
2. **Application**: `AddCustomerAddressHandler` loads the user with its addresses. For a new default it first clears
   the old default and saves. Then it calls `user.AddAddress(...)` and keeps the `UserAddress` that comes back.
3. **Domain**: `User.AddAddress` checks the duplicate rule, adds the address and returns it.
4. **Infrastructure**: `SaveChangesAsync` inserts the row. EF Core writes the generated id into the *same*
   `UserAddress` object the handler holds.
5. **Back up**: after the save, the handler maps that object to `CreatedAddress`. The controller copies it into
   `AddressResponse` and returns 201.

Before the fix, step 5 returned the whole profile and the controller took `Addresses.LastOrDefault()`. This is what
happened with address 11 saved and address 12 just added:

| New address is | List after `CustomerMapper.ToProfile` (default first, then id) | Last one | Correct? |
|---|---|---|---|
| not default | 11 (default), 12 | 12 | yes, by luck |
| default | 12 (default), 11 | 11 | **no** |

## 3. File-by-file breakdown

**Production**

- **`src/Talabat/Talabat.Domain/Aggregates/Users/User.cs`** (modified): `AddAddress` returns the `UserAddress` it adds
  instead of `void`. The aggregate root creates the entity, so only it knows for certain which one is new. Callers
  still cannot change it, because the mutating methods of `UserAddress` are `internal`.
- **`.../Customers/AddAddress/AddCustomerAddressResult.cs`** (new): the result of this use case, with `CreatedAddress`
  and the customer's `Addresses` afterwards. It lives beside the command and handler because only this use case has a
  "created" address. Adding that field to the shared `CustomerProfile` would leave it meaningless for the profile read.
- **`.../Customers/AddAddress/AddCustomerAddressHandler.cs`** (modified): returns the new result.
- **`.../Customers/Mapping/CustomerMapper.cs`** (modified): the mapping of one address is now `ToAddressDetails`, used
  by both `ToProfile` and the handler, so the two cannot drift apart. The sort order is unchanged.
- **`src/Talabat/Talabat.API/Controllers/AddressController.cs`** (modified): copies `CreatedAddress` into the response.
  The branch that returned an empty 201 when the list had no address is gone, because a success always has one.

**Tests**

- **`tests/Talabat.Customer.API.Tests/AddressEndpointTests.cs`** (modified): real HTTP requests on SQL Server for a new
  default address, a new non-default address, and a first address (default or not). Each checks the fields, then checks
  the id against `GET /api/me/profile`. The ids come from the database, so this is where they are proved.
- **`tests/Talabat.Application.Tests/Customers/AddAddress/AddCustomerAddressHandlerTests.cs`** (modified):
  `Handle_NamesTheAddressItCreated` checks the use case's own answer. The fake unit of work gives addresses no ids, so
  this test checks fields only.

**Documents**

- **`specs/001-application-use-cases/contracts/application-use-cases.md`** (modified): the success response of Add
  Customer Address is now `AddCustomerAddressResult`.
- **`docs/learning/fix-add-address-returns-created-technical-walkthrough.md`** (new): this walkthrough.

## 4. Tricky concepts and decisions

- **List order is presentation.** "Default first" is a good order for a screen. It was never a promise about which
  address is newest. The controller depended on a detail that the mapper was free to choose.
- **Why not pick the highest id, or change the sort?** Both still infer the answer. The highest id could belong to
  another request running at the same time, and a new sort would change what every profile reader sees.
- **Why not search for matching fields?** It would work today because duplicates are rejected, but it would tie the
  answer to another rule and repeat its comparison.
- **Map after the save.** The database generates the id, so before `SaveChangesAsync` it is 0. EF Core updates the
  tracked object in place, which is why holding the reference is enough and no second query is needed.
- **Why the result still has `Addresses`.** The existing test for "one default remains" reads them from the use case
  result. Keeping them leaves that test untouched.
- **No contract change.** `AddressResponse` has the same fields and the same 201 status. Only the values were wrong, so
  `customer-api.json` and the Customer app stay as they are.
- **Not changed: two saves for a new default.** The old default is cleared in one save and the new address is added in
  another, without a shared transaction. If anything after the first save fails, including a rejected duplicate or an
  invalid address, the customer is left with no default address. This existed before the fix and is outside this issue.

## 5. Commit trail

1. `test(customer-api): adding a default address must return the new address`: red. It failed because the response had
   the id of the older address.
2. `test(application): the add-address use case must name the address it created`: red. It did not compile, because the
   result had no `CreatedAddress`.
3. `fix(customer-api): return the address that was just added`: green for both.
4. `test(customer-api): cover non-default and first addresses`: passed at once, so two temporary mutations prove the
   tests. Taking the first address of the list broke the non-default HTTP test. Returning id 0 broke all the new HTTP tests.
5. `docs(learning): ...`: this document.

## 6. Self-check questions

1. Why did the bug appear only when "make default" was ticked?
2. Why can the handler read the new id from an object it received *before* the save?
3. Why does `User.AddAddress` return the address, instead of the handler searching for it afterwards?
4. Why is the id proved in the HTTP tests and not in the handler test?
5. Why did the committed OpenAPI contract not need regeneration?
