# docs: Phase 4 provisioner notes in CLAUDE.md — technical walkthrough

## What changed

`CLAUDE.md` now documents the two Delivery fixture operations added in Phase 4 (T2 #50, T3 #51):

- the solution-layout row for `Talabat.Identity` names `prepare-delivery` / `restore-delivery`;
- the E2E provisioner section shows both commands and explains what each one guarantees.

## Why

`CLAUDE.md` is what every new session reads first. Without these lines, a future session (for example the Phase 5
Delivery app work) would not know the fixtures exist, would check out orders by hand, or would try to delete rows to
reset state — exactly what the Phase 4 design rejected.

## How (file by file)

- `CLAUDE.md`
  - **Layout table:** one phrase added to the `Talabat.Identity` row.
  - **E2E section title:** now also says "Delivery fixtures".
  - **Commands block:** the two new `--e2e-provision` lines.
  - **Bullets:** `prepare-delivery` needs `prepare` first (`delivery_prerequisites_missing`), uses a password-less
    fixture Customer (`E2E:Provisioning:DeliveryFixtureCustomerEmail`), returns `orders.notReady` and
    `orders.readyForPickup`, and is idempotent (`healed`). `restore-delivery` ends open fixture orders through the real
    use cases (Admin cancel before the Hand-over, delivery failure after it), resets the test agent, deletes nothing.

## What to learn

Project instructions are part of the product for agent-driven work: a feature that agents cannot discover is a feature
they will reimplement. Keep them short and point to the spec (`specs/012-delivery-test-readiness/design.md`) for detail.
