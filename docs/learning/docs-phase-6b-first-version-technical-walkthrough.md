# Phase 6b first version: technical walkthrough

Docs-only change to the roadmap. Short format (sections 1 and 3).

## 1. Domain and business intent

**What was decided.** The first version of the Otlob design shows only what the APIs can send after B1 and B2. The boards
(60 to 68) and the spec live in the frontend repository, in
[`specs/008-otlob-first-version/design.md`](https://github.com/engakhattab/talabat-frontend/blob/master/specs/008-otlob-first-version/design.md).

**What changes for the backend.** Each addition is stored already, so none needs a migration:

- **B1** also sends the restaurant's photo and description with the menu, and lets a customer app tell a *Paused*
  restaurant from one that is outside its *Opening Hours*. Today both are only "not *Open*". The app needs the
  difference, because only one of them has a time to promise.
- **B2** also sorts the queue: orders whose *Order Fulfillment* is ready come first, then the oldest. The backend does it,
  because each agent must see the same order, and a client that sorts one page can't know about the next.

**What must not be added.** The queue still carries no customer name, address or phone. An agent sees them only after a
*Claim*.

## 3. File-by-file breakdown

- **`ROADMAP.md`** (modified): the board numbers and issue links for each Phase 6b ticket, the wider B1 and B2, a
  coverage row for the new boards, and the phase log. It lives here because this file decides what happens next for both
  repositories.
- **`docs/learning/docs-phase-6b-first-version-technical-walkthrough.md`** (new): this file.
