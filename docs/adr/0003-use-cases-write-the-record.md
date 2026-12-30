---
status: accepted
---

# Each use case writes its own entry in the Record

The Record says who did what, to whom and why. The use case that performs an action adds the entry itself, in the same
transaction, so an action and its entry are saved together or not at all. We rejected a database interceptor because it
sees changed columns, not who acted, on whose behalf or for what reason, and it can't tell a release from any other
cleared column. We rejected domain events because no dispatcher or outbox exists before Phase 11, and an entry that
arrives later can be lost.

## Consequences

A new Admin action can forget its entry, and nothing in the structure stops it. Each action therefore has a test that its
entry exists. When events arrive in Phase 11 the Record stays as it is: it is a business fact, not a notification.
