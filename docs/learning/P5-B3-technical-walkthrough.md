# P5-B3: The Delivery SPA's ID token carries the agent role

Issue: [#65](https://github.com/engakhattab/Talabat_API/issues/65). The frontend T8 live E2E
([engakhattab/talabat-frontend#37](https://github.com/engakhattab/talabat-frontend/issues/37)) found this.

## 1. Domain and business intent

- **Delivery Agent role.** A person becomes a *Delivery Agent* when an admin approves their *Delivery Agent
  Application*. Identity then grants the `DeliveryAgent` role.
- **What the app does with it.** The Delivery Agent app's access guard (frontend design D-access; catalogue 24–25) lets
  a person with that role into the agent screens (`/queue`, `/active`, `/history`). It sends anyone else to
  `/application`.
- **Who decides.** The backend decides the role. The app only reads it, to route the person.
- **The bug.** The role reached the access token but not the ID token. The app reads roles from the ID token, so every
  approved agent was sent to `/application`. There they saw "Approved", and "Continue" signed them in again into the
  same state: a loop.
- **Security is unchanged.** The Delivery API still authorises every agent endpoint from the access token's role. The
  ID token only drives routing in the SPA.

## 2. Flow through the app

1. The SPA starts Authorization Code + PKCE with the scopes `openid profile roles delivery.api offline_access`.
2. Identity issues an ID token and an access token.
3. `oidc-client-ts` (with `loadUserInfo: false`) builds the user profile from the ID token.
4. `deliveryAccessGuard` checks that profile for `DeliveryAgent`.

With `AlwaysIncludeUserClaimsInIdToken = true`, Duende puts the claims of the requested identity resources into the ID
token. That includes `role` from the `roles` resource, so step 4 sees the role.

## 3. File-by-file breakdown

- **`src/Talabat/Talabat.Identity/IdentityServerConfig.cs`** (modified): `talabat-delivery-spa` gains
  `AlwaysIncludeUserClaimsInIdToken = true`. It is client configuration, so it lives with the client definition. The
  Customer and Admin clients are untouched: the Customer app does not route on roles.
- **`tests/Talabat.Identity.Tests/IdentityServerConfigTests.cs`** (modified): new test
  `Delivery_client_puts_the_agent_role_in_the_id_token`. It checks that the client requests `roles` and includes user
  claims in the ID token. It sits beside the existing client-configuration tests.
- **`docs/learning/P5-B3-technical-walkthrough.md`** (new): this walkthrough.

## 4. Tricky concepts and decisions

- **Why the default left the role out.** OpenID Connect lets a provider return identity claims either in the ID token
  or from the userinfo endpoint. When an access token is also issued, Duende's default uses userinfo and keeps the ID
  token small. The SPA does not call userinfo.
- **Alternatives the owner rejected:**
  - *The SPA calls `/connect/userinfo`.* That sends the bearer token to the Identity origin too, which breaks the app's
    rule that the token goes only to the Delivery API under `/api/agent`.
  - *The SPA parses the access token.* The access token is meant for the API alone, and its format is not the
    client's to depend on.
- **What the unit test does not prove.** It pins the configuration, not Duende's behaviour. The live proof is the
  frontend T8 Playwright run: a real agent signs in and reaches `/queue`.
- **A role granted after sign-in** still needs a fresh sign-in to appear in the ID token. That is the existing
  "Approved → Continue" flow (catalogue 28).

## 5. Commit trail

- `test(identity): the Delivery SPA's ID token carries the agent role`: the red test, seen failing (`Assert.True`,
  actual `False`).
- `fix(identity): include user claims in the Delivery SPA's ID token`: the green one-line client change.
- `docs(learning): add the P5-B3 walkthrough`: this document.

## 6. Self-check questions

1. Why did the role reach the access token but not the ID token?
2. Why does putting the role in the ID token not weaken API authorisation?
3. Why was calling userinfo from the SPA rejected?
4. What proves the fix end to end, and why can't the unit test alone?
