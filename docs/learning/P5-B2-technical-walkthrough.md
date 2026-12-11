# P5-B2: A failed delivery shows its reason in the agent's history

Issue: [#63](https://github.com/engakhattab/Talabat_API/issues/63). This is a small backend fix found while building
the Delivery Agent app's history screen (frontend T7,
[engakhattab/talabat-frontend#48](https://github.com/engakhattab/talabat-frontend/pull/48)).

## 1. Domain and business intent

- **Terms:**
  - *Delivery*: the agent's job for one order.
  - *Delivery Failure*: the agent could not hand over the food after pickup.
  - *Reason Code*: a `FulfillmentReasonCode`.
  - *Order Fulfillment*: the restaurant's side of the order.
- **Rules involved:**
  - **BR-DEL-018**: an agent may report a Delivery Failure only after pickup, and must give a reason code from the
    agent's list (customer unreachable, wrong address, customer refused, other). The domain stores it on the delivery
    as `Delivery.FailureReasonCode`.
  - **Design Q20** (backend): a delivery that was cancelled together with its order shows the order's cancellation
    reason. That reason lives on the order's fulfillment, not on the delivery.
  - **Frontend design D19 and user story 53**: a failed record in the agent's history shows its reason.
- **The gap:** the history handler implemented Q20 but never covered D19. Every Failed record came back with
  `reasonCode: null`, even though the reason was stored.
- **Authority:** the backend decides the reason, and the app only renders `reasonCode` when it is not null. So the fix
  belongs here, not in the UI.

## 2. Flow through the app

1. The Delivery Agent app's `/history` page calls `GET /api/agent/deliveries/history`.
2. The controller sends `GetDeliveryHistoryQuery(agentId)` to `GetDeliveryHistoryHandler`.
3. The handler loads every delivery assigned to that agent.
4. It looks up the fulfillments of the cancelled ones and maps each delivery to a `DeliveryHistoryDto`.
5. The DTO maps one-to-one to `DeliveryHistoryResponse`, which carries `reasonCode` as a nullable string enum.

After this change, step 4 chooses the reason by status:

- **Failed:** the delivery's own `FailureReasonCode`.
- **Any other status:** the fulfillment-based value as before. That is still null unless the order was cancelled with
  a reason.

## 3. File-by-file breakdown

- **`src/Talabat/Talabat.Application/DeliveryAgents/GetDeliveryHistory/GetDeliveryHistoryHandler.cs`** (modified)
  - **Change:** for a `Failed` delivery, the DTO's `ReasonCode` is `d.FailureReasonCode`.
  - **Why here:** this is a read-side projection in the Application layer, where the handler already chooses which
    source answers "why".
  - **No domain change:** the domain already stores the value.
  - **No contract change:** `reasonCode` is already `FulfillmentReasonCode?`, the same type as `FailureReasonCode`.
    So the OpenAPI documents and the generated frontend client do not change.
- **`tests/Talabat.Application.Tests/Domain/DeliveryAgents/GetDeliveryHistoryHandlerTests.cs`** (modified)
  - **New test:** `History_shows_the_reason_the_agent_reported_for_a_failed_delivery`.
  - **Setup:** it drives a real delivery through the domain service, with assign, arrive, pick up, then
    `FailDelivery(..., WrongAddress, ...)`.
  - **Assertion:** the history record is `Failed` with `WrongAddress`.
  - **Existing test:** the Q20 cancelled-order test is unchanged and still passes.
- **`docs/learning/P5-B2-technical-walkthrough.md`** (new): this walkthrough.

## 4. Tricky concepts and decisions

- **Two sources, one field.** A Cancelled delivery's reason belongs to the order: an admin or the restaurant cancelled
  it. A Failed delivery's reason belongs to the delivery: the agent reported it. The DTO has a single `reasonCode`,
  and the record's status picks which source answers.
- **No contract change.** Both sources share the `FulfillmentReasonCode` enum, so the fix is a projection change only.
  The parity tests (`CommittedOpenApi_MatchesRuntimeDocument`) stay green with no document regeneration.
- **Not taken:** reading the reason from the fulfillment for Failed records too. A delivery failure does not cancel
  the fulfillment through a reason on its side, so that lookup would still return null.

## 5. Commit trail

- `test(delivery): a failed delivery shows the reason the agent reported`: the red test, seen failing with
  "expected WrongAddress, actual null".
- `fix(delivery): show a failed delivery's reason in the agent's history`: the green handler change.
- `docs(learning): add the P5-B2 walkthrough`: this document.

## 6. Self-check questions

1. Why does a Cancelled record read its reason from the fulfillment, while a Failed record reads it from the delivery?
2. Why does this fix need no OpenAPI regeneration and no frontend client change?
3. Which business rule lets an agent report a failure only after pickup, and where is it enforced?
4. Which test would catch a regression that shows a reason on a Delivered record?
