# Phase 4 · T1 technical walkthrough: whole-document contract parity

> Ticket: Phase 4 · T1 ([engakhattab/Talabat_API#46](https://github.com/engakhattab/Talabat_API/issues/46)) ·
> Parent spec: [engakhattab/Talabat_API#49](https://github.com/engakhattab/Talabat_API/issues/49) ·
> Design: [`specs/012-delivery-test-readiness/design.md`](../../specs/012-delivery-test-readiness/design.md),
> "Contract parity" and "Seam 3".
>
> File name: `T1-technical-walkthrough.md` already belongs to Phase 2's T1 (checkout), so this one carries the
> phase prefix `P4-`.

## 1. Domain and business intent

No domain rule changes. This ticket is about the **contract** between the backend and its SPA clients.

- Each API host (Customer, Delivery, Admin) commits its OpenAPI document under `src/Talabat/<host>/openapi/*.json`.
  The frontend byte-copies those files (`npm run api:copy`) and generates its TypeScript client from them. If a
  committed file drifts from what the host really serves, the SPA is compiled against an API that does not exist.
- A **parity test** in each API test project compares the committed file with the runtime document
  (`GET /openapi/v1.json` through the test factory). Before this ticket the three tests compared only the raw text of
  `paths`, and the Customer and Delivery tests *passed* when the committed file was missing.
- Design 012 asks for (decision "Contract parity"):
  1. one semantic comparison used by all three hosts, over the **whole** document (at least `paths` and `components`);
  2. whitespace and object property order ignored, array order kept;
  3. a missing committed file fails, naming the file and how to regenerate it;
  4. no contract content changes expected (if drift showed up, regenerate in its own commit and note the frontend
     follow-up). None did: all three contracts already matched.
- Phase 4 gate: "contracts reproducible from a clean DB" = these parity tests green in CI on a fresh SQL Server.

## 2. Layer-by-layer flow

Nothing in API → Application → Domain → Infrastructure changes. The flow under test is:

```
test → WebApplicationFactory<host> → GET /openapi/v1.json (Microsoft.AspNetCore.OpenApi, runtime)
     → OpenApiContract.AssertMatchesCommitted(runtimeJson, "<host folder>", "<file>.json")
         → find repo root (walks up to src/Talabat/Talabat.slnx)
         → file missing?  → Assert.Fail("... '<file>' is missing ... regenerate with dotnet build ...")
         → drop top-level `servers` from both documents
         → FindDifferences(committed, runtime) → list of JSON paths
         → any? → Assert.Fail(list + regeneration hint)
```

## 3. File-by-file breakdown

### `tests/Shared/OpenApiContract.cs` (new)

The single comparison rule, as an `internal static class` in namespace `Talabat.Tests.Shared`.

- **Why a linked source file and not a shared test project?** Each API test project compiles it with
  `<Compile Include="../Shared/OpenApiContract.cs" Link="Shared/OpenApiContract.cs" />`. A new class library would
  add a project to the solution, a reference from three test projects, and an assembly the architecture tests would
  need to reason about, just to share ~200 lines of test code. A linked file gives one source of truth with no new
  dependency edges. Being `internal`, each test assembly gets its own private copy of the type, so there is no
  type-identity problem.
- `AssertMatchesCommitted(runtimeJson, hostProjectFolder, fileName)` builds the committed path from the repository
  root. The root is found by walking up from `AppContext.BaseDirectory` until `src/Talabat/Talabat.slnx` exists,
  instead of the old fixed `"..", "..", "..", "..", ".."`, which silently pointed elsewhere if the output layout changed.
- `AssertMatchesFile(runtimeJson, committedPath, hostProjectFolder)` is the testable core (takes any path):
  - **missing file → fail** with the file name, the expected path, and the regeneration command;
  - otherwise parse both, remove the request-dependent root members, run `FindDifferences`, and fail listing up to
    20 differences.
  - On failure it also writes the runtime document to `bin/<config>/net10.0/openapi-runtime/<file>` so you can diff
    it, labelled "do not commit" (see §4 on `servers`).
- `FindDifferences(expected, actual)` is a pure recursive comparison of two `JsonElement`s:
  - **object**: properties matched by name with a dictionary, so order does not matter; missing on either side is
    reported as "missing from the runtime document" / "missing from the committed contract";
  - **array**: same length and item-by-item, so order matters (`enum`, `required`, `tags`, `parameters` are ordered
    in OpenAPI and in the generated client);
  - **string**: ordinal equality; **number**: decimal value (so `1.0` and `1` are equal); **true/false/null**: the
    kind is the value; a **kind change** (`50` vs `"50"`) is a difference.
  - Each difference carries a JSON path such as `$.components.schemas.OrderSummaryDto.properties.restaurantName` or
    `$.paths['/api/agent/deliveries'].get` (bracket form when a name is not a plain identifier).
- `RegenerateHint(...)` tells the reader to run
  `dotnet build src/Talabat/<host> -c Release -p:OpenApiGenerateDocumentsOnBuild=true -p:OpenApiDocumentsDirectory=<temp>`,
  copy the generated `<assembly name>.json` over the contract, commit it on its own, then `npm run api:copy` in the
  frontend.

### `tests/Talabat.Customer.API.Tests/OpenApiContractComparisonTests.cs` (new)

The helper's own rules, tested once (they are shared, so testing them in three projects would only triplicate):
whitespace/property order ignored; changed value, missing-on-either-side, array order, array length and JSON kind
reported with their path; top-level `servers` ignored but a nested `servers` still compared; missing file fails with
the file name, `dotnet build src/Talabat/<host>`, `-p:OpenApiGenerateDocumentsOnBuild=true` and `npm run api:copy`;
a drifted file fails listing the path; a matching file passes.

### `tests/Talabat.Customer.API.Tests/OpenApiDocumentQualityTests.cs`, `tests/Talabat.Delivery.API.Tests/OpenApiDocumentQualityTests.cs` (modified)

`CommittedOpenApi_MatchesRuntimeDocument` shrinks to: fetch `/openapi/v1.json`, call
`OpenApiContract.AssertMatchesCommitted(...)`. The early `return` on a missing file is gone.

### `tests/Talabat.Admin.API.Tests/DeliveryAgentApplicationsTests.cs` (modified)

`Runtime_openapi_matches_committed_document` is renamed `CommittedOpenApi_MatchesRuntimeDocument` (same name in all
three hosts, as the issue lists them) and uses the helper. Before, a missing file threw `FileNotFoundException`
(a failure, but without a useful message).

### `tests/Talabat.{Customer,Delivery,Admin}.API.Tests/*.csproj` (modified)

One `<Compile Include=... Link=...>` item each, linking the shared helper.

### Contracts

`customer-api.json`, `delivery-api.json`, `admin-api.json`: **unchanged**. The stricter tests found no drift, so there
is no contract commit and no frontend follow-up.

## 4. Tricky concepts and decisions

- **Semantic vs textual comparison.** `GetRawText()` equality compared bytes: a reordered property or a different
  indentation failed, while a change outside `paths` passed. Comparing parsed JSON trees is the right level: it fails
  on meaning, not formatting. Property order in a JSON object carries no meaning (RFC 8259); array order does.
- **The `servers` exemption.** Switching to the whole document made all three tests fail on exactly one member: the
  runtime document has `servers: [{ "url": "http://localhost/" }]`, built by ASP.NET Core from the **incoming
  request's** scheme and host. It describes where the document was served from, not the API, and it changes per
  machine. The committed contracts come from **build-time** generation (no request, so no `servers`). Only the
  *top-level* `servers` is exempt; a path- or operation-level `servers` would be deliberate API content and is still
  compared (a test pins this).
- **Why not tell people to save `/openapi/v1.json`?** That copy includes the `servers` entry. The frontend byte-copies
  the contract, and its generated client can take `servers[0]` as its base URL, so committing it would leak
  `http://localhost/` into the SPA. Building each host with `-p:OpenApiGenerateDocumentsOnBuild=true` was checked to
  reproduce all three committed contracts **byte for byte**, so that is the command in the message.
- **Coverage-only rule (CLAUDE.md).** The helper is test code, so it had a real red → green (stub throwing
  `NotImplementedException`, then the implementation). The *parity tests* passed at once against the real contracts,
  so their ability to catch regressions was proven with temporary mutations, each reverted with `git checkout --`:

  | Mutation | Failing test | Failure line |
  |---|---|---|
  | M1 `customer-api.json`: remove `restaurantName` (property + `required` entry) from `OrderSummaryDto` | Customer `OpenApiDocumentQualityTests.CommittedOpenApi_MatchesRuntimeDocument` | `$.components.schemas.OrderSummaryDto.properties.restaurantName: missing from the committed contract` (plus the shifted `required[2..6]`). The old paths-only test could **not** catch this. |
  | M2 `delivery-api.json`: `DeliveryStatus` enum `"Failed"` → `"Failure"` | Delivery `OpenApiDocumentQualityTests.CommittedOpenApi_MatchesRuntimeDocument` | `$.components.schemas.DeliveryStatus.enum[7]: committed "Failure", runtime "Failed"` |
  | M3 `admin-api.json`: `VehicleType.type` `"integer"` → `"string"` | Admin `DeliveryAgentApplicationsTests.CommittedOpenApi_MatchesRuntimeDocument` | `$.components.schemas.VehicleType.type: committed "string", runtime "integer"` |
  | M4 delete all three committed files | all three `CommittedOpenApi_MatchesRuntimeDocument` | `The committed OpenAPI contract '<file>' is missing (expected at ...)` + the regeneration hint. Before: Customer/Delivery passed, Admin threw `FileNotFoundException`. |

- **Capped report.** At most 20 differences are listed: a renamed schema can cascade into hundreds of paths, and the
  first ones are enough to locate it.
- **Trade-offs not taken.** `JsonElement.DeepEquals` (built in) gives a yes/no with no path, which makes a red CI run
  hard to read. A regenerate-and-diff CI step is out of scope by design (the parity tests already run in CI on a fresh
  SQL Server). Snapshot libraries would add a dependency for something ~100 lines do.

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(openapi): parity tests compare the whole contract and fail when it is missing` | Red: helper with `FindDifferences` stub; 9 comparison tests and the 3 parity tests fail. |
| `test(openapi): implement the semantic contract comparison` | Green for the comparison; parity tests now fail only on `$.servers`. |
| `test(openapi): the request-dependent servers list is not part of the contract` | Red: top-level `servers` must be ignored. |
| `test(openapi): exempt the top-level servers list from contract parity` | Green: all three parity tests pass; no contract drift. |
| `test(openapi): the missing-contract message gives the build-time regeneration command` | Red: the hint must name the build-time generator. |
| `test(openapi): point the parity failure at build-time regeneration` | Green, plus the M1–M4 mutation evidence. |
| `docs(learning): Phase 4 T1 technical walkthrough` | This document. |

## 6. Self-check questions

1. Why does the comparison ignore object property order but not array order? Give one OpenAPI array whose order
   matters to the generated client.
2. The runtime document has a `servers` entry and the committed file does not. Why is ignoring it correct, and why is
   only the *top-level* one ignored?
3. M1 removes `restaurantName` from `OrderSummaryDto`. Why did the old parity test stay green, and which part of the
   new difference message points you at the cause?
4. Why is the helper a linked source file rather than a new shared test project?
5. A contract really changed. What are the exact steps, in order, from the backend repo to the regenerated frontend
   client?
