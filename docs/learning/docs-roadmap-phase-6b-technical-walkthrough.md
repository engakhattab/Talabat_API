# Roadmap: Phase 6b and design coverage: technical walkthrough

Docs-only change. Short format (sections 1 and 3).

## 1. Domain and business intent

**Phase 6b comes before Phase 7.** The owner approved the Otlob design for all four apps. The Restaurant Owner app would
be the first to use it, while the Customer and Delivery apps would still look different. One order is seen by all of
them, so the existing apps move first. The number 6b follows the example of 9b, so no later phase is renumbered.

**Phases 0 to 6 are not reopened.** The new order ring has one segment for each stage that the *Customer Order Status*
and the *Order Fulfillment* already have. No domain rule changes.

**The backend part is small because the facts are already stored.** `OrderFulfillment` keeps the time of every stage,
`Restaurant` keeps its *Opening Hours*, and order lines keep the product id. B1 and B2 only add read fields to the
Customer and Delivery contracts. Additive fields break no client and need no migration.

**One thing can't wait for Phase 8's end: the history of *Availability*.** The database keeps only an agent's current
status. A chart of orders against online agents needs the past, and past hours can't be rebuilt later.

**"14+" became six named phases.** The old row was one line of ideas, so nobody could say when a map would come. The
*Design coverage* table now gives every design board a phase, and shows what each phase leaves out.

**Where the design lives.** The frontend repository holds it, in two parts: the design report (what a screen looks like)
and `DESIGN.md` (values and rules for code). This repository only links to them, so there is no second copy to forget.
The `Talabat.Identity` pages are the exception: they live here and must copy the colour values by hand.

## 3. File-by-file breakdown

- **`ROADMAP.md`** (modified): the current phase; rows 6b, 7, 8, 9, 9b, 11, 13 and 14 to 19; the Phase 6b plan; the
  Phase 8 additions; the Design coverage table; the dependency flow; the phase log; and the reference documents. It
  lives here because `ROADMAP.md` is the only file that decides what happens next, for both repositories.
- **`CLAUDE.md`** (modified): said that Phase 7 is current and that only the `customer` app exists. An agent reads this
  file first, so a stale line would start the wrong phase. It now also says where the UI design lives.
- **`docs/agents/skills-workflow.md`** (modified): the new phase numbers in the mapping table.
- **`docs/learning/docs-roadmap-phase-6b-technical-walkthrough.md`** (new): this file.
