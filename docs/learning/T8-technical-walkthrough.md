# T8 technical walkthrough: test Admin, test delivery agent and `advance-order`

> Ticket: Phase 2 · T8 ([engakhattab/Talabat_API#17](https://github.com/engakhattab/Talabat_API/issues/17)) ·
> Design: [`specs/011-order-lifecycle/design.md`](../../specs/011-order-lifecycle/design.md) D14 (Q12, Q19), test 31 ·
> Branch: `feat/t8-provisioner-advance-order` → `feature/phase-2-order-lifecycle`

This document explains what T8 built, where each piece lives, and why. It assumes you have read
[`CONTEXT.md`](../../CONTEXT.md) and the [T3 walkthrough](T3-technical-walkthrough.md) (the pickup gate and hand-over).

---

## 1. Domain and business intent

### The story

Phase 3 builds the Customer's order-tracking screens. To see every **Customer Order Status** live, someone must accept,
prepare and mark the order ready (the **Restaurant Owner**), then claim, pick up and deliver it (the **Delivery Agent**).
Neither of those apps exists yet. Design D14 answers this with a developer tool, not a shortcut:

> The dev-only E2E provisioner gains a test **Admin**, an approved, online test **Delivery Agent**, and
> `advance-order --order <id> --to <state>`, which runs the **same Phase 2 Application use cases** in-process as those
> test users, so no tokens are needed and no rule is bypassed.

The key phrase is *no rule is bypassed*. The tool could set `OrderFulfillment.Status = ReadyForPickup` in SQL in one
line. It does not, because then the developer would be testing a state the real system might never produce. Every step
goes through the handler the role API would call, so the pickup gate, ownership checks and agent availability still
apply.

### Rules and decisions involved

| Source | What it says | Where T8 honours it |
|---|---|---|
| D14 | Test Admin + approved, online test agent; `advance-order` through real use cases | `E2EStaffFixtures`, `E2EOrderAdvancer` |
| D11 | An Admin acts on behalf of the order's own restaurant | `FulfillmentActor.Admin` in the restaurant steps |
| D14 | Refused in Production | `E2EEnvironmentGuard` (shared with the existing provisioner) |
| Ticket AC | Credentials never committed | Passwords only from environment variables; JSON output has no password |

### A deliberate difference from the design text

D14 says credentials are "written only to the provisioner's output file". The existing provisioner already has a test
that forbids the word `password` in its JSON output, and the customer's password already comes from an environment
variable (`E2E_CUSTOMER_PASSWORD`). T8 follows that existing, tested convention: the Admin and agent passwords come
from `E2E_ADMIN_PASSWORD` / `E2E_AGENT_PASSWORD`, and the output carries only ids and emails. The intent (nothing secret
committed) is the same; nothing secret is printed either.

---

## 2. Layer-by-layer flow

There is no HTTP here. The entry point is the Identity host's command line.

```text
dotnet run --project Talabat.Identity -- --e2e-provision advance-order --order 7 --to Delivered --output json
  │
  ├─ Program.cs ─ E2EProvisioningCommand.Parse(args)      invalid args → exit 2, before the host is built
  ├─ host built (AddApplication + AddInfrastructure)       DI validation runs here in Development
  └─ e2eCommand.RunAsync(services)
       └─ IE2EOrderAdvancer.AdvanceAsync(7, Delivered)     (Infrastructure, dev only)
            ├─ E2EEnvironmentGuard                          Production / disabled → refused
            └─ loop:
                 load OrderFulfillment + Delivery (repositories)
                 stage = where the order is (0 Placed … 6 Delivered)
                 stage == target → return JSON
                 stage  > target → order_past_target
                 otherwise run ONE Application handler, then reload
                    0 AcceptOrderHandler        (Admin on restaurant's behalf)
                    1 StartPreparingHandler     (Admin)
                    2 MarkReadyHandler          (Admin)
                    3 AssignDeliveryAgentHandler → ArrivedAtRestaurantHandler → PickUpOrderHandler (test agent)
                    4 OutForDeliveryHandler     (test agent)
                    5 DeliverOrderHandler       (test agent)
```

Each handler goes through the Domain exactly as when the Admin API or Delivery API calls it, and commits its own unit
of work. The read side is unchanged: the result's `status` is computed by the same `CustomerOrderStatusMapper` the
Customer API uses, so what the tool prints is what the customer would see.

---

## 3. File-by-file breakdown

### Production

**`Talabat.Infrastructure/Development/E2E/E2EOrderAdvancer.cs`** (new)
The `advance-order` engine. It is a *driver*, not a use case: it holds no business rules, only "which handler comes
next". Why Infrastructure and not Application? It is a development tool that depends on Identity (`UserManager`) and
the host environment, like the existing `E2EProvisioner`; Application must stay free of such concerns, and must never
ship a "skip the restaurant" use case. Infrastructure already references Application, so calling the handlers is a
normal, allowed dependency direction.

The loop reloads the order after every step instead of planning all steps up front. That makes it **idempotent and
resumable**: if a step fails halfway (say, the agent is busy with another delivery), fixing the cause and re-running
the same command continues from where the order really is.

**`Talabat.Infrastructure/Development/E2E/E2EStaffFixtures.cs`** (new)
Creates or repairs the test Admin and test agent. It copies the customer fixture's safety rules: an account is only
taken over if its email contains the fixture marker and its full name is exactly the fixture's name, otherwise
`*_fixture_not_owned`. The agent goes through the real domain methods (`SubmitDeliveryAgentApplication`,
`ApproveDeliveryAgentApplication`, `Reactivate`, `GoOnline`). The Admin has no domain method: granting Admin is a manual
database step in [`docs/admin-first-user-bootstrap.md`](../admin-first-user-bootstrap.md), and Phase 8 adds the proper
`--bootstrap-admin` command. So the fixture performs that same documented step on its own marker-owned account
(sets the `UserType` bit via EF and adds the `Admin` role). Adding a public `GrantAdmin()` to the `User` aggregate just
for a test tool would have been the wrong trade: it would invite production code to call it.

**`Talabat.Infrastructure/Development/E2E/E2EEnvironmentGuard.cs`** (new)
The Production / Development-or-E2E / `Enabled` checks, moved out of `E2EProvisioner` so both the provisioner and the
advancer run the identical guard before touching the database.

**`E2EProvisioner.cs`** (modified)
Calls the shared guard; refuses `AdvanceOrder` as an operation (it belongs to the advancer); after `prepare`/`restore`
it ensures the staff fixtures, after `make-negative-product-unavailable` it only looks them up. Adds `Admin` and
`DeliveryAgent` to the result with a `with` expression so `BuildResult` stayed unchanged.

**`E2EProvisioningContracts.cs`** (modified)
New `AdvanceOrder` operation, `E2EStaffResult`, `E2EAdvanceTarget`, `IE2EOrderAdvancer`, `E2EOrderAdvanceResult`, and a
JSON serializer overload. The two new result fields are optional (`null` when not configured), so the JSON for
existing consumers (the frontend E2E suite) only grows.

**`E2EProvisioningOptions.cs`** (modified) - `AdminEmail`, `DeliveryAgentEmail`.

**`Talabat.Infrastructure/DependencyInjection.cs`** (modified) - registers `IE2EOrderAdvancer`.

**`Talabat.Identity/E2EProvisioningCommand.cs`** (modified)
Parses `advance-order --order <id> --to <state> --output json`. The old parser demanded exactly 4 arguments; it now
extracts flag values by name and checks the argument count per operation. The order id must be a positive whole
number; the target must be one of the six names (digits are refused so `--to 3` cannot sneak in as an enum number).
`RunAsync` became an instance method so it can read the order and target it parsed.

**`Talabat.Identity/Program.cs`** (modified) - `AddApplication()` so the handlers resolve in the Identity process.

**`Talabat.Identity/Talabat.Identity.csproj`** (modified) - `InternalsVisibleTo` for the parser tests.

**`Talabat.Identity/appsettings.json`** (modified) - the two fixture emails (not secrets).

### Tests

**`tests/Talabat.Infrastructure.Tests/Development/E2E/E2EOrderAdvancerTests.cs`** (new) - design test 31,
`Advance_order_command_drives_an_order_to_delivered_and_is_refused_in_production`, on real SQL Server. It prepares
twice (same Admin/agent ids: idempotent), checks the Admin capability + role and the agent's approval, status, role and
password, places a real order through `AddCartItemHandler` + `CheckoutHandler`, advances to `Accepted` (twice),
`ReadyForPickup`, `PickedUp` and `Delivered`, then checks going backwards, an unknown order, that the agent is free
again, and that Production is refused before any database access (the connection string points nowhere).

**`tests/Talabat.Identity.Tests/E2EProvisioningCommandTests.cs`** (new) - parsing: a valid command, seven invalid ones
(`Placed`, `Cancelled`, non-numeric and zero ids, missing `--order`/`--to`, `--order` on `prepare`), and that `prepare`
still parses.

### Docs

**`CLAUDE.md`** - how to run `prepare` and `advance-order`, which environment variables hold credentials.

---

## 4. Tricky concepts and decisions

- **Stage vs Customer Order Status.** `PickedUp` and `OutForDelivery` are both `OnTheWay` for the customer, so the
  advancer cannot use the customer status to know where it is. It computes its own 0–6 *stage* from the fulfillment
  status plus the delivery status, and only uses the customer mapper for the output.
- **Claiming is part of stage 3.** An agent may claim an accepted order earlier, but the advancer claims only when the
  order is ready. That keeps `--to Accepted` meaning "accepted, no agent yet", which is the most useful state for the
  customer screens.
- **Someone else's delivery.** If a real agent already claimed the order, the test agent's arrive/pickup calls are
  refused by the handler's ownership check and the tool reports `step_refused` with the handler's error code. The tool
  never acts as another user.
- **One active delivery per agent.** The test agent is a real agent: while it holds one order (say, parked at
  `PickedUp`), advancing a second order past `ReadyForPickup` is refused. Finish the first one, or leave it before
  `ReadyForPickup`.
- **No wrapping transaction.** Each step commits on its own, exactly like separate API calls. A failure leaves the order
  in a real, valid intermediate state, and re-running continues from there.
- **Why validation runs before the host is built.** Parsing errors exit with code 2 before any service starts, so a
  typo never touches the database.

---

## 5. Commit trail

| Commit | Proves |
|---|---|
| `test(e2e): advance-order drives an order to delivered and is refused in production (red)` | Test 31 and the parser tests exist and fail (no Admin fixture, `NotImplementedException`, unparsed command); compile-only stubs. |
| `feat(e2e): test Admin, test delivery agent and advance-order (green)` | Staff fixtures, the advancer, the shared guard, the parser and host wiring; all E2E and Identity tests green. |
| `docs: T8 usage in CLAUDE.md and learning walkthrough` | This document and the run instructions. |

---

## 6. Self-check questions

1. Why does `advance-order` call `AcceptOrderHandler` instead of setting the fulfillment status in SQL? Name one rule a
   direct write would skip.
2. Why can't the advancer use `CustomerOrderStatus` to decide its next step?
3. You run `--to Delivered`, it fails at pickup because the agent is busy. What state is the order in, and what happens
   when you re-run the command after freeing the agent?
4. Why does the Admin fixture set the `UserType` bit through EF rather than through a new `User.GrantAdmin()` method?
5. Which check runs before the database is contacted, and how does test 31 prove it?
