# Talabat

A food-delivery platform where customers order from restaurants and delivery agents bring the food. This glossary fixes
the language shared by the backend, the frontends and the design documents.

## Roles

**Customer**:
A person who browses restaurants, places orders and tracks them.
_Avoid_: Client, buyer, account

**Delivery Agent**:
An approved person who claims deliveries and carries orders from the restaurant to the customer.
_Avoid_: Courier, driver, rider

**Restaurant Owner**:
The person who operates the incoming orders and catalog of the restaurants they own; a restaurant has at most one, and
it is the only restaurant-side role (no staff accounts).
_Avoid_: Merchant, vendor, restaurant staff

**Admin**:
Platform operations staff who approve delivery agents, onboard restaurants, and may act on behalf of a restaurant or a
delivery agent.
_Avoid_: Operator, support, superuser

## Ordering

**Order**:
The immutable record of a purchase: items, prices, total and delivery address at the moment of checkout.
_Avoid_: Purchase, transaction, basket

**Cart**:
The customer's in-progress selection from a single restaurant before checkout.
_Avoid_: Basket, bag

**Checkout**:
Turning the customer's cart into an order and placing it with the restaurant.
_Avoid_: Purchase, submit

## Catalog

**Listed**:
Whether the platform shows a restaurant to customers at all. It starts with the restaurant's First Opening; from then on
only an Admin decides it.
_Avoid_: Active, enabled, published

**Readiness**:
How far a new restaurant is from its First Opening, in four parts: owner, opening hours, menu and photos.
_Avoid_: Completeness, setup status, onboarding progress

**First Opening**:
The one time a Restaurant Owner makes their ready restaurant Listed.
_Avoid_: Launch, activation, go-live

**Opening Hours**:
The restaurant's regular daily window for taking orders.
_Avoid_: Schedule, working hours, shifts

**Paused**:
A listed restaurant whose owner has temporarily stopped taking new orders.
_Avoid_: Busy, offline, closed (which is the customer-facing result)

**Open**:
A restaurant that can take an order right now: listed, within its opening hours and not paused.
_Avoid_: Active, available

**Unavailable**:
A product still shown on the menu that cannot be ordered for now.
_Avoid_: Out of stock, sold out, disabled

**Removed**:
A product the restaurant has taken off its catalog for good; it is no longer shown or orderable.
_Avoid_: Deleted, archived

## Restaurant Operations

**Order Fulfillment**:
The restaurant's handling of one order, from awaiting the restaurant's decision through acceptance, preparation and
readiness to hand-over, rejection or cancellation.
_Avoid_: Kitchen order, order status, restaurant order

**Acceptance**:
The restaurant agreeing to prepare an order; it is what makes the order available to delivery agents.
_Avoid_: Confirmation

**Rejection**:
The restaurant declining an order before accepting it.
_Avoid_: Decline, refusal

**Cancellation**:
Ending an order that was not rejected and has not been handed over, by the customer, the restaurant, an Admin or the
system.
_Avoid_: Void, abort

**Acceptance Deadline**:
The moment after which an order still awaiting the restaurant is cancelled by the system.
_Avoid_: Timeout window, SLA

**Hand-over**:
The moment the restaurant gives the ready food to the delivery agent; it happens together with the pickup.
_Avoid_: Dispatch, release (which means something else)

## Delivery

**Delivery Agent Application**:
A person's request to become a delivery agent; it is pending until an Admin approves or rejects it.
_Avoid_: Signup, onboarding, registration request

**Availability**:
Whether a delivery agent can take work right now: offline, available, busy with a delivery, or suspended by an Admin.
_Avoid_: Online status, presence, shift

**Free**:
A delivery agent who is available and was last seen at most 15 minutes ago, so an Admin can send them.
_Avoid_: Online, idle, on shift

**Availability Period**:
One stretch of time a delivery agent spent in one availability state; it also holds when the agent was last seen, meaning
the last request their app made in it.
_Avoid_: Session, shift, online time

**Delivery**:
The delivery agent's handling of one accepted order, from waiting for an agent through pickup to drop-off or failure.
_Avoid_: Shipment, trip, job

**Claim**:
A delivery agent taking a waiting delivery for themselves.
_Avoid_: Assign (when the agent does it), accept

**Send**:
An Admin giving a waiting delivery to a delivery agent they chose. The agent isn't asked, and can still release it.
_Avoid_: Assign, dispatch, claim (which is the delivery agent's)

**Release**:
A delivery agent (or an Admin on their behalf) giving a claimed delivery back to the queue before pickup.
_Avoid_: Cancel, unassign, drop

**Pickup**:
The delivery agent collecting the ready food at the restaurant.
_Avoid_: Collection

**Delivery Failure**:
A delivery that cannot be completed after pickup.
_Avoid_: Failed order, cancellation

**Resolution**:
An Admin's record of how a delivery failure was settled; the delivery stays failed.
_Avoid_: Refund, re-delivery, closing

## Platform operations

**Stuck Order**:
An order that has waited too long at one step, or whose delivery failed without a resolution, so it needs a person.
_Avoid_: Late order, problem order, delayed order

**Handling**:
The visible sign that one Admin is looking after a stuck order; it does not stop another Admin from acting.
_Avoid_: Lock, claim (which is the delivery agent's), assignment

**Record**:
The permanent list of who did what, and why: every Admin action, and every claim and release of a delivery.
_Avoid_: Audit log, history, activity feed

## Shared

**Business Day**:
The day an order belongs to in receipts and figures; it runs from 05:00 to 05:00 Cairo time, so one evening is never split.
_Avoid_: Calendar day, shift

**Customer Order Status**:
The single progress status customers see, computed from the order fulfillment and the delivery and never stored.
_Avoid_: Order state, tracking status

**Reason Code**:
The fixed code that explains a rejection, cancellation or delivery failure; each action has its own list.
_Avoid_: Reason text, cause
