# P5-B1: agent enums as strings, timestamps as UTC

Phase 5 ticket B1 ([#59](https://github.com/engakhattab/Talabat_API/issues/59)) is the only backend change of the
Delivery Agent app phase. It fixes two things a generated frontend client would otherwise get wrong:

- the OpenAPI type of three agent enums;
- the time zone of every timestamp on the wire.

## 1. Domain and business intent

Terms (see [`CONTEXT.md`](../../CONTEXT.md)): **Availability** (`DeliveryAgentStatus`: Offline, Available, Busy,
Suspended), **Delivery Agent Application** (`AgentApprovalStatus`: PendingApproval, Approved, Rejected), and the
agent's vehicle (`VehicleType`: Bike, Motorcycle, Car).

The decisions fulfilled, from the frontend design `specs/007-delivery-agent-app/design.md`:

- **D2.** The Delivery and Admin contracts must describe these enums as **string enums with their names**, because
  that is what the APIs actually send. Before this change, the documents said `"type": "integer"`. A client
  generated from them would type `status` as a number and never match `"Available"`.
- **Preflight finding F1** (`docs/gate/phase-5/preflight.md`). Timestamps left every API with no time zone, for
  example `createdAt: "2026-12-09T19:11:21.2442309"`. JavaScript reads such a string as **local** time, so a Cairo
  browser showed every delivery and order two hours off. The business rule did not change: all timestamps are UTC
  instants. Only their wire form was ambiguous.

No business rule changed. Nothing changed in the schema, the migrations or the request shapes.

## 2. Layer-by-layer flow

**Enums.** A controller returns a DTO, for example `DeliveryAgentStatusResponse(DeliveryAgentStatus Status)`. MVC
serialises it with the global `JsonStringEnumConverter` registered in `Program.cs`, so the wire always carried the
name. The OpenAPI generator (`Microsoft.AspNetCore.OpenApi`) builds schemas separately. It inspects the **type**, and
it only knows an enum is string-valued when the type itself carries `[JsonConverter(typeof(JsonStringEnumConverter))]`.
`DeliveryStatus` and `FulfillmentReasonCode` already had that attribute, and the three agent enums did not. Adding it
to the Domain enums fixes the document and leaves the wire unchanged. EF Core still stores the numeric values, because
the attribute only affects JSON.

**Timestamps.** The write path was already correct: the domain and the audit interceptor use `DateTime.UtcNow`. The
read path lost the information:

1. SQL Server `datetime2` stores no offset.
2. EF Core materialises the value as `DateTimeKind.Unspecified`.
3. The Application layer copies it into a DTO.
4. System.Text.Json writes an `Unspecified` value without `Z`.

The fix sits at the one place every read passes through, the EF Core model. A **pre-convention**
(`ConfigureConventions`) gives every `DateTime` and `DateTime?` property a value converter. On read, the converter
calls `DateTime.SpecifyKind(value, DateTimeKind.Utc)`. On write it passes the value through unchanged. Every API that
reads through `TalabatDbContext` (Customer, Delivery and Admin) now writes timestamps with a trailing `Z`.

## 3. File-by-file breakdown

| File | Change | Why it lives there |
|---|---|---|
| `src/Talabat/Talabat.Domain/Aggregates/Users/DeliveryAgentStatus.cs`, `AgentApprovalStatus.cs`, `VehicleType.cs` | `[JsonConverter(typeof(JsonStringEnumConverter))]` | Same precedent as `DeliveryStatus`. The attribute travels with the type, so every host and the schema generator see the same contract. |
| `src/Talabat/Talabat.Infrastructure/Persistence/Configurations/UtcDateTimeConverter.cs` | new `ValueConverter<DateTime, DateTime>` | Time zone handling for storage is a persistence concern, so the Domain and Application layers stay unaware of `datetime2`. |
| `src/Talabat/Talabat.Infrastructure/Persistence/TalabatDbContext.cs` | `ConfigureConventions` applies the converter to every `DateTime` | One model-wide rule, so no entity configuration can forget it, and new entities inherit it automatically. |
| `src/Talabat/Talabat.Delivery.API/openapi/delivery-api.json`, `src/Talabat/Talabat.Admin.API/openapi/admin-api.json` | regenerated | The committed contracts must equal the runtime documents (parity tests). The frontend copies them with `api:copy`. |
| `tests/Talabat.Delivery.API.Tests/AgentEnumContractTests.cs` | tests 1, 2, 4 | These test at the runtime-document seam, which is the document a client is generated from. Test 4 ties the live `/api/agent/status` value to the contract enum. |
| `tests/Talabat.Admin.API.Tests/AgentEnumContractTests.cs` | test 3 | The same check for the Admin document. |
| `tests/Talabat.Infrastructure.Tests/Persistence/AuditAndSoftDeleteTests.cs` | test 6 | It reads a stored user back on a **fresh** context. A tracked instance would still hold the original `UtcNow` value and hide the bug. It checks both a required and a nullable timestamp. |
| `tests/Talabat.Delivery.API.Tests/PendingQueueTests.cs` | test 7 | A pending delivery's `createdAt` ends in `Z` over HTTP. |
| `tests/Talabat.Customer.API.Tests/OrderEndpointTests.cs` | test 8 | An order's `placedAt` ends in `Z` over HTTP. |

## 4. Tricky concepts and decisions

- **Why not a schema transformer?** An `IOpenApiSchemaTransformer` could rewrite the three schemas inside each host.
  But that would make the document say something the type does not, and every new enum would need the same care.
  The attribute is the existing project convention, and it keeps the type, the wire and the document in agreement.
- **The trailing `null`.** Where an enum is used as a nullable property (`DeliveryAgentStatus?`, `VehicleType?`), the
  generator adds `null` to the component's `enum` list. The Customer contract already has this for
  `FulfillmentReasonCode` and `CancellationActor`, and the frontend generator handles it. The tests compare only the
  names.
- **Why the read side only?** Converting on write as well (`ToUniversalTime()`) would silently shift any value that
  was ever created as `Local`. No code does that today, but a converter that only relabels on read cannot corrupt
  stored data. Writes keep their exact value.
- **Why no migration?** A value converter whose provider type is the same CLR type does not change the column. The
  command `dotnet ef migrations has-pending-model-changes` reports "No changes have been made to the model since the
  last migration".
- **Contract stability.** OpenAPI already declared every timestamp as `string`, `format: date-time`, and RFC 3339
  date-times *should* carry an offset. So the `Z` brings the wire in line with the contract it always promised.
  `customer-api.json` was regenerated and is byte-identical.
- **Not done here.** `Microsoft.AspNetCore.OpenApi` stays on 10.0.9, because 10.0.16 renders nullable enum references
  differently ([#61](https://github.com/engakhattab/Talabat_API/pull/61)). That bump belongs in its own contract PR.

## 5. Commit trail

1. `test(delivery,admin)`: the red enum tests, seen failing with "has no enum".
2. `feat(domain)`: the attribute on the three enums. Tests 1–4 go green. Parity still fails, as expected.
3. `test(persistence,delivery,customer)`: the red UTC tests, seen failing (`Unspecified`, no `Z`).
4. `fix(persistence)`: the UTC convention. Tests 6–8 go green.
5. `chore(contracts)`: the regenerated Delivery and Admin documents. Parity (test 5) goes green.
6. `docs(learning)`: this walkthrough.

## 6. Self-check questions

1. Why did the wire already send `"Available"` while the document said `integer`? Which component reads which source?
2. Why does test 6 read on a new scope instead of reusing the context that saved the user?
3. What would go wrong if `UtcDateTimeConverter` also called `ToUniversalTime()` on write?
4. Why does a nullable enum add `null` to the component schema, and why is that safe for the generated client?
5. Which frontend step consumes this change, and what must it run?
