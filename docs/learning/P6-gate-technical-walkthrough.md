# Phase 6 · Gate technical walkthrough: PKCE evidence and Phase 6 close

> Ticket: [#77](https://github.com/engakhattab/Talabat_API/issues/77) · Design:
> [`specs/013-restaurant-owner-api/design.md`](../../specs/013-restaurant-owner-api/design.md) (user story 64, gate)

Documentation only, so this has sections 1 and 3 of the [walkthrough format](README.md).

## 1. Domain and business intent

Phase 6 gave the *Restaurant Owner* a capability, *Restaurant* ownership and their own API. The gate asks one question
the automated tests leave open: does a browser sign-in against the running hosts produce a token the Owner API accepts,
and does the API refuse everybody else?

`RealTokenPipelineTests` already use real signed tokens, but inside in-memory test hosts. The smoke test adds the real
login page, the redirect, the HTTPS endpoints, and the Owner host fetching Identity's signing keys over the network.

**Why a Customer is tested twice.** The two refusals come from two different layers:

- **401, authentication.** A token from the Customer app has the audience `talabat.customer.api`. JWT
  validation fails because the token was not issued for this API, so the caller stays unauthenticated. The policy then
  fails, and an unauthenticated caller is challenged with 401.
- **403, authorization.** When the Customer signs in through the *owner* app, Identity issues a valid token with the
  right audience and the `owner.api` scope, because a scope describes what the *app* may ask for, not who the user is.
  The policy then refuses it on the role. Testing only the first case would not show that the policy works.

**What PKCE adds.** A browser app cannot keep a secret. It sends a hash of a random verifier with the authorize
request and the verifier itself with the code exchange, so a stolen code is useless without the verifier.

## 3. File-by-file breakdown

- **`docs/gate/phase-6/pkce-smoke.md`** (new): the evidence. It follows the Phase 5 preflight note in the frontend
  repository, and says plainly that the sign-in was scripted. It lives in this repository because Phase 6 is
  backend only.
- **`ROADMAP.md`** (modified): Phase 6 complete, Phase 7 current, Phase 8 next, and a phase log line with every PR. It
  is part of the gate PR, as #77 asks, so `main` says "complete" only once the owner merges that PR.
- **`CLAUDE.md`** (modified): current status, the finished list of Owner API routes, and the migrations the local
  database needs before the Owner host can run on it.
- **`docs/learning/P6-gate-technical-walkthrough.md`** (new): this file.
