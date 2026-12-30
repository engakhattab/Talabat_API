---
status: accepted
---

# A delivery agent's availability is stored as periods, apart from the user

The chart of orders against agents needs to know who could work at any past hour. Each availability state is stored as a
period with a start, a last-seen time and an end. An `Available` period with a gap of more than 15 minutes ends at its
last-seen time, because an agent who closes the app without going offline would otherwise count all night.

We rejected a `LastSeenAt` on `User`: it describes only now, so last week's chart couldn't be drawn, and every poll would
change the user's `RowVersion` and make claims fail with a conflict. We rejected the agent's location as the sign of life:
the Delivery app doesn't send one before Phase 15.

## Consequences

- Periods are written when a user is saved, unlike the Record (ADR-0003). The state change is all a period needs, many
  use cases cause one, and a missed one can't be recovered later.
- An agent whose phone stays locked for more than 15 minutes while `Available` isn't counted. `Busy` agents always are.
- The current state stays on `User`, which still decides who may claim. The periods are history and decide only what is
  counted, and whom an Admin can send.
