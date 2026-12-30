# Phase 8 design: technical walkthrough

Documentation only, so this walkthrough has sections 1 and 3.

## 1. Domain and business intent

Phase 8 gives the *Admin* what a control room needs: which orders need a person, what happened to each one, and the means
to act. The decisions are in [`specs/014-admin-operations/design.md`](../../specs/014-admin-operations/design.md). These
teach the most.

**A Stuck Order is a question, not a state.** It is worked out from times that are already stored, each time someone
asks. Storing "stuck" would need a job to switch it on and off, and it could disagree with the order. The *Customer Order
Status* is derived for the same reason.

**A state and its history are different things.** `User` knows whether an agent is `Available` now. It can't say who was
available last Tuesday at 22:00. That needs a row per period, and it can't be rebuilt later from anything else, which is
why it is the first ticket ([ADR-0004](../adr/0004-availability-as-periods.md)).

**A sign of life must not block work.** The agent's app polls every few seconds. If each poll wrote to the user row, its
`RowVersion` would change, and a *Claim* at that moment would fail with a conflict. So "last seen" lives in its own row.

**Who acted is part of the business.** The *Record* is written by the use case, in the same transaction. A database
interceptor sees that a column was cleared, but not that Nadia released Hassan, or why
([ADR-0003](../adr/0003-use-cases-write-the-record.md)). The availability periods do use the save step: they need only
the changed state, not a person or a reason.

**Handling is a sign, not a lock.** `RowVersion` already keeps the data safe when two Admins act. *Handling* solves
another problem: two people phoning the same customer. A lock would leave an order blocked when an Admin goes home.

**A failed delivery stays failed.** A *Resolution* records how it was settled. Reopening the delivery would break two
rules, that an *Order* is immutable and that it has one delivery.

**One rule changes:** BR-DEL-018 let only the assigned agent fail a delivery. An Admin can do it for them now, because an
agent with a dead phone would stay `Busy` forever. The rule's text changes in ticket T5, with its tests.

## 3. File-by-file breakdown

| File | What and why |
|---|---|
| `specs/014-admin-operations/design.md` (new) | The accepted decisions, routes, tests, tickets and gate. Specs hold what one phase builds |
| `docs/adr/0003-use-cases-write-the-record.md` (new) | Why no interceptor and no events. It would puzzle a later reader and is costly to undo |
| `docs/adr/0004-availability-as-periods.md` (new) | Why periods, and why not on `User`. History stored in the wrong shape can't be repaired |
| `CONTEXT.md` | Seven new terms, and *Listed*: the owner now makes the *First Opening*, and from then on only an Admin decides |
| `ROADMAP.md` | The Phase 8 plan replaces the list of additions; Phases 9, 11 and 12 gain one item each; one row in the phase log |
| `CLAUDE.md` | Phase 8 is current, and where its design is |
