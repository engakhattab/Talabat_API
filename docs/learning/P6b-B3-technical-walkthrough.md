# P6b-B3 walkthrough: the Otlob look for the sign-in pages

> Branch: `feature/phase-6b-b3-identity-pages` → `main` · Issue
> [engakhattab/Talabat_API#94](https://github.com/engakhattab/Talabat_API/issues/94) · Phase 6b (Otlob design in the
> existing apps), backend ticket B3 · Board 68, decision D29 of the frontend spec
> `specs/008-otlob-first-version/design.md`, `talabat-web/DESIGN.md` §8.4.

## 1. Domain and business intent

The sign-in service (`Talabat.Identity`) is where every role proves who they are: a **Customer**, a **Delivery Agent**,
a **Restaurant Owner** and an **Admin** all sign in on the same page. The Customer and Delivery apps send people here
in the middle of what they were doing, so the page has to look like the app they came from, or they won't trust it
with a password (user story 59). People see the name **Otlob**; client ids, namespaces and code keep "Talabat".

Decision **D29** says B3 *restyles the real pages and changes no behaviour*: the same routes (`/auth/login`,
`/auth/register`, `/auth/logout`, `/auth/error`), the same field names (`Input.Email`, `Input.Password`, …), the same
ids the Playwright suites type into (`#Input_Email`, `#Input_Password`), the same redirects. What changes is the look
and the words:

| User story / test | Rule | What the page does now |
|---|---|---|
| 60 / test 13 | A wrong sign-in is one sentence that doesn't say which of the two is wrong | "Email or password is wrong. Check both and try again.", the same for an unknown email and a wrong password, and no field is marked wrong |
| 61 / test 14 | Each register mistake is explained once, next to its field, in plain words | Every rule has its own sentence; the error sits under its field and is linked with `aria-describedby` |
| 62 | An applicant knows a person reads the application | The agent version says "Deliver with Otlob" and "We read every application before you start." |
| test 15 | The error page shows no technical detail | "We couldn't sign you in. Something went wrong on our side." The protocol's code goes to the log |
| 63 | Works with a keyboard, a screen reader and at 200% zoom | Labels linked to fields, a visible focus ring, 42px targets, `rem` sizes, no horizontal scroll |

Why "doesn't say which of the two is wrong"? If the page said "no account with this email", anyone could test emails
one by one and learn who has an account (account enumeration). One sentence for both cases gives nothing away.

## 2. Layer-by-layer flow

The change lives entirely in the **host** (the Identity project's Razor Pages). No Application, Domain or
Infrastructure code changes; the pages still call the same services.

```text
Browser ─GET/POST /auth/register─► Razor Page RegisterModel (Talabat.Identity/Pages/Account)
                                     │ 1. model binding fills Input; data annotations validate it
                                     │ 2. page checks: age, vehicle, email already taken, password rules
                                     │    (UserManager<User> from SignInManager — read only)
                                     │ 3. IUserCapabilityService.RegisterCustomerAsync / RegisterDeliveryAgentApplicantAsync
                                     │    (Infrastructure, unchanged: creates the user + role in one transaction)
                                     │ 4. SignInManager.PasswordSignInAsync → redirect to ReturnUrl (unchanged)
                                     ▼
                                   Register.cshtml → _Layout.cshtml (floor + wordmark + sheet)
                                     └─ _Field.cshtml per input (label, input, error)  ── /css/otlob.css, /fonts, /img
```

The register page now looks at three things *before* calling the capability service: does the email use only the
characters Identity accepts in a user name, does the password pass the configured rules, and, only when the rest of
the form is ready to send, is the email already taken? These used to be found only inside the service, which returns
one joined message ("Username 'x' is already taken.; Passwords must have…") that the page couldn't place next to a
field. The service still checks all of them (it must: two people can race for one email), so the early checks only
decide *where* the message goes; they don't replace the rule. After a failed registration the page asks once more
whether the email is taken now, so a lost race is still explained on the email field.

Sign-in, sign-out and error keep their flow exactly; only the page model's messages and the markup change.

## 3. File-by-file breakdown

### Tests

| File | Change | Why |
|---|---|---|
| `tests/Talabat.Identity.Tests/IdentityPagesTests.cs` (new) | Catalogue tests 12 to 15, and three review tests: a refused email character, a taken email in an unfinished form, a lost race for one email over HTTP against the real host (`WebApplicationFactory<Program>` + a LocalDB/Testcontainers database), like `RegisterPageTests`. | The seam agreed in the spec ("backend hosts over HTTP"): the test sees what a browser sees, HTML and status codes, never the page model's internals. |
| `tests/Talabat.Identity.Tests/RegisterPageTests.cs` | Four assertions rewritten (see §4, "Rewriting old tests"). A `StylesheetAsync` helper reads the CSS file the page links. The input rule must use `var(--tal-edge)` and `padding-inline: 1rem`, and `:root` must give `--tal-edge` the DESIGN.md value. | The old assertions encoded direction A (inline `8px`/`#ccc` CSS, a `validation-summary-errors` box), which D29 replaces. |
| `tests/Talabat.Identity.Tests/RacingCapabilityService.cs` (new) | A `DispatchProxy` over the real `UserCapabilityService` that, just before `RegisterCustomerAsync`, registers the same email in a scope of its own. | It recreates a race between two people deterministically, through the real service and database, without touching production code. |

How the tests read a page: `VisibleText` drops `<head>`, `<style>`, `<script>` and `<svg>`, strips tags, decodes
entities (`&#x2019;` → `’`) and collapses white space, so "appears once" means once *for a reader*, not once in the
markup. `AssertErrorOnceNextTo` checks the three things that make an error "next to its field" for a screen reader too:
`aria-invalid="true"` on the field, `aria-describedby` pointing at `<id>-error`, and that message appearing exactly once.

### Production

| File | Change | Why it lives there |
|---|---|---|
| `Pages/Shared/_Layout.cshtml` | `lang`/`dir`, title "… · Otlob", one `<link>` to `/css/otlob.css` (with `asp-append-version` so a changed file isn't served stale), the floor header with the wordmark, and a `<main>` sheet. | Every page shares the frame; the layout is the one place for it. |
| `wwwroot/css/otlob.css` (new) | The Otlob values copied from DESIGN.md §2–§5 (Customer skin), the floor tile, sheet, inputs, button, note, checkbox, vehicle choice, focus ring, and the wide-screen layout. | §8.4: no build step shares tokens between the repositories, so the Identity project keeps one copy, with a header comment naming DESIGN.md. |
| `wwwroot/fonts/readex-pro-latin-wght-normal.woff2`, `readex-pro-OFL.txt` (new) | Readex Pro, variable weight, Latin subset, copied from the frontend's `@fontsource-variable/readex-pro`, with its licence. | §3: fonts are self-hosted; nothing loads from Google. |
| `wwwroot/fonts/baloo-bhaijaan-2-latin-800-normal.woff2`, `baloo-bhaijaan-2-OFL.txt` (new) | Baloo Bhaijaan 2, weight 800 only, Latin subset (19,848 bytes), from `@fontsource/baloo-bhaijaan-2` 5.3.1, with its licence. The owner approved the download; it was fetched with `npm pack` into a temporary folder (no install, no scripts) and only these two files were copied. | §3: the headline font, self-hosted. Its `@font-face` uses the same `unicode-range` as Readex Pro's Latin rule. |
| `wwwroot/img/floor-tile.svg` (new) | One 66px Cairo cement-floor tile at 26% on hibiscus, generated from `tileG()` in the board's `lib.js`. | A repeated background image is the cheapest way to draw the pattern on any screen size. |
| `Pages/Shared/_Field.cshtml` (new) | One labelled input; with an error it adds `aria-invalid`, `aria-describedby`, a warning icon and the message below. | Seven inputs share the same markup rule (§5.3 Input); a partial keeps it in one place. |
| `Pages/Shared/_WarnIcon.cshtml` (new) | The warning triangle, hidden from screen readers (the words carry the meaning). | Used by the field and by the form note. |
| `Pages/FieldView.cs` (new) | `FieldView` (what `_Field` draws, with `Wide`/`Narrow` for the phone and age pair) and `FieldErrors.For` (the first message recorded for a key). | Keeps the id convention (`Input.Email` → `Input_Email`) in one place so the ids stay what tests and Playwright use. |
| `Pages/Account/FormMessage.cs` (new) | A title and a sentence for a mistake about the whole form. | Login and register both need it; a record states it better than a string in `ModelState[""]`. |
| `Pages/Account/Login.cshtml` + `.cs` | New words; `FormError` = `WrongEmailOrPassword` or `LockedOut`; plain `[Required]`/`[EmailAddress]` messages. | The page model decides the words; the view only shows them. |
| `Pages/Account/Register.cshtml` + `.cs` | Plain message on every rule; errors keyed `Input.X`; `CheckEmailCharacters`, `CheckPasswordRulesAsync`, `CheckEmailIsFreeAsync` (only for an otherwise valid form, and again after a refusal), `ReplaceBindingError`; the vehicle becomes a radio group; a failure left over is one sentence above the form and only its *code* is logged. | See §4. |
| `Pages/Account/Logout.cshtml` | "Sign out of Otlob?" with one button; after it, "You're signed out" with a check. | Board 68, "Signing out" and "Signed out". |
| `Pages/Account/Error.cshtml` + `.cs` | Plain words only; the error context is logged instead of shown. | Test 15. |

## 4. Tricky concepts and decisions

- **Why the errors appeared twice, and in code names.** `asp-validation-summary="All"` printed every error at the
  top *and* `asp-validation-for` printed it under the field. The messages were the framework defaults, built from the
  property name: `ConfirmPassword` had no `[Required]`, but with nullable reference types on, MVC adds an *implicit*
  `[Required]` to a non-nullable `string`, whose default text is "The ConfirmPassword field is required.". The fix is to
  give every rule its own `ErrorMessage` (MVC adds the implicit one only when no `[Required]` exists) and to drop the
  summary. A third bug hid here: the age error was added under the key `"Age"`, but the field's key is `"Input.Age"`,
  so it could only ever show in the summary.
- **Model binding errors are a different kind.** Typing `abc` in Age fails *before* validation, with "The value 'abc'
  is not valid for Age.". `ReplaceBindingError` swaps it for the field's own sentence. Changing `MvcOptions`'
  `ModelBindingMessageProvider` would have done it globally, but the same options serve the JSON `AccountController`,
  whose ProblemDetails would have changed too; D29 says behaviour stays.
- **Raw `<input>` instead of `asp-for`.** The `_Field` partial writes `id`, `name`, `type` and `value` itself, so it
  controls `aria-invalid`/`aria-describedby` exactly. Razor drops an attribute whose value is `null`, which is how the
  ARIA attributes appear only with an error. The ids follow the tag helper convention, so nothing downstream notices.
  Password fields never echo a value.
- **`novalidate` on the forms.** Without it, the browser's own bubbles ("Please include an '@'…") would win over the
  server's sentence and differ by browser and language. The server is the one source of truth for the words.
- **A taken email: asked late, and asked twice.** The page asks `UserManager` only when every other rule passes. Before
  B3 the only way to learn that an email had an account was an otherwise valid form with a strong password; asking on
  any half-filled form would turn the page into a free "does this email have an account?" service (D29: no behaviour
  change). If the capability service then refuses the account, the page asks again: someone may have taken the email
  between the two checks, and UserManager reports that as a duplicate user name, which is still the email field's
  mistake. If both requests pass UserManager's check too, the database's unique index refuses the second insert; the
  service rethrows that exception, exactly as it did on `main`, and B3 doesn't change the service.
- **Which characters an email may hold.** The email is also the Identity user name, and Identity allows only
  `UserOptions.AllowedUserNameCharacters` there (letters a to z, digits and `- . _ @ +` by default). An address such as
  `o'brien@example.com` passes `[EmailAddress]` but not that rule. `CheckEmailCharacters` reads the configured set (the
  options stay as they are) and says which character is refused and which are allowed, naming thin ones in words:
  "Your email can't contain an apostrophe ( ' ). Use only letters a to z, numbers and - . _ @ +".
- **One password sentence from the real rules.** `PasswordRule(PasswordOptions)` builds "Use at least 6 characters,
  with a capital letter, a small letter, a number and a symbol." from the same options Identity enforces, so the words
  can't drift from the rule. Identity's own list ("…at least one non alphanumeric character") is accurate but jargon.
- **What is logged.** On a leftover registration failure the page logs only the error *code* and category: the
  message can contain the email. The error page logs the protocol error, description, client id and request id, which
  is what a developer needs and what a person must not see.
- **The vehicle choice is a radio group.** The board draws three buttons. Three `<input type="radio" name="Input.VehicleType">`
  inside a `<fieldset role="radiogroup">` with a `<legend>` post the same name and values (1, 2, 3) as the old
  `<select>`, work with the arrow keys and are announced as one question. The radios are visually hidden (no
  `display:none`, which would remove them from the keyboard) and their labels are styled; the focus ring moves to the
  label with `:focus-visible + label`.
- **Logical properties.** `inline-size`, `margin-block-start`, `inset-inline-end`, `border-start-start-radius`… The
  page is ready for Arabic (Phase 9b) by flipping `dir`, with no second stylesheet. The test forbids `left`/`right`.
- **Wide screens.** Under 48rem the floor fills the top and the sheet's round corners overlap it by 26px, as on the
  board's phones. From 48rem (768px) the whole page sits on the tiles and the sheet is a card, `max-inline-size: 30rem`,
  in the middle, with the wordmark in hibiscus inside it.
- **Sizes and tokens from DESIGN.md, not guesses.** The screen title is 34px on a phone and 42px on a wide screen
  (§3), in `rem` so browser zoom and text size settings scale it. Colours go through the copied tokens (`--tal-edge`
  for the input border, `--tal-saffron` for the dish in the wordmark via a CSS class, because an SVG `fill` attribute
  is the wrong place for a token); tokens nobody uses are not copied. On board 68 the phone column is wider than Age,
  so the phone grows 3:1 from an 11rem basis and Age from 5rem: "0100 555 0142" shows whole at 320px.
- **Why the font check ignores comments.** Until the Baloo file arrived, its `@font-face` rule sat inside a CSS
  comment. A test that searched the raw text for `url(` would have counted it. The tests read the stylesheet with its
  comments removed, so only a rule the browser actually applies counts, and the font test also fetches the file and
  checks its `wOF2` signature. With Baloo loaded, the wordmark's ring lines up with "tlob" as on the board: the ring's
  position is set in `em` against Baloo's own metrics (ascent 1.08em), which the fallback font didn't share.
- **What differs from the board, and why.**
  - The main button is 54px (DESIGN.md §5.3), not the board's 58px: DESIGN.md wins on values.
  - The halo behind the wordmark on the floor is a radial gradient, copied from the board. DESIGN.md §7 allows
    gradients only for the sky and night fades; the board wins on layout, and the halo keeps the white wordmark
    readable over the busy tiles.
  - At 320px the three vehicle choices wrap to two rows instead of squeezing "Motorcycle"; from about 360px they sit
    in one row as on the board.
- **Rewriting old tests (CLAUDE.md rule).** Four assertions in `RegisterPageTests` encoded direction A: the inline
  `.form-control { width: 100%; padding: 8px; border: 1px solid #ccc }` and `.btn-block { width: 100% }`, and the
  `validation-summary-errors` box after a duplicate email or a password mismatch. Decision D29 with DESIGN.md §5.3, §6
  and §8.4, and catalogue test 14 (user story 61), revise those rules. The replacements landed in the same red commit:
  the input and button rules are read from the stylesheet with logical properties and Otlob values, and the two posts
  assert the error sits on its field (`aria-invalid="true"`). Each still proves what it proved before (uniform inputs,
  a full-width button, the error shown), against the new design.

## 5. Commit trail

1. `test(identity): add failing tests for the Otlob sign-in pages (B3)` — red: 17 of 36 page tests fail for the
   expected reasons (old words, summary box, no stylesheet). Five catalogue-12 guards pass on purpose: they pin the
   routes, fields, ids, labels and the sign-in redirect that D29 says must not change.
2. `feat(identity): give the sign-in pages the Otlob look (B3)` — green: 36 of 36 page tests, 108 of 108 Identity tests.
   The body records four temporary mutations proving the guards catch a regression (renamed checkbox id, Age as text,
   a missing vehicle, an ignored local ReturnUrl): each failed its guard, then was reverted.
3. `docs(learning): add the P6b-B3 walkthrough` — the first version of this file.
4. `test(identity): add failing tests for the register review points (B3)` — red: a refused email character, a taken
   email in an unfinished form, and a lost race (`RacingCapabilityService`) are all blamed on the server or leak
   whether an account exists.
5. `fix(identity): explain email mistakes on the email field and keep account checks private (B3)` — green for the
   three; the comment about the unique index corrected.
6. `fix(identity): name a refused email character in words (B3)` — "an apostrophe ( ' )" instead of a nearly
   invisible quoted character.
7. `style(identity): follow DESIGN.md sizes and tokens on the sign-in pages (B3)` — title sizes, `--tal-edge` with its
   test (which failed against the hard-coded colour first), unused tokens removed, the saffron dish, the wider phone
   field. Identity tests: 111 of 111.
8. `docs(learning): update the P6b-B3 walkthrough after review` — these sections.
9. `test(identity): require a self-hosted Baloo Bhaijaan 2 800 font (B3)` — red: the only Baloo rule was in a comment.
10. `feat(identity): self-host Baloo Bhaijaan 2 for the headlines (B3)` — the woff2 and its licence, the rule switched
    on. Identity tests: 112 of 112.
11. `docs(learning): add the Baloo font to the P6b-B3 walkthrough` — these lines.

## 6. Self-check questions

1. A user types a wrong password for an email that exists, and another types an email that doesn't exist. Why must
   both pages be identical, and which test would catch a difference?
2. Where did "The ConfirmPassword field is required." come from, given the property had no `[Required]` attribute?
3. The register page now checks for a taken email before calling `IUserCapabilityService`. Why does the service still
   need its own check, and what does a person see if only the service's check catches it?
4. Why do the field errors use `aria-describedby` and `aria-invalid` rather than only red text?
5. DESIGN.md says the button is 54px and the board draws 58px. Which wins, and where is that rule written?
6. Why does the register page ask whether an email is taken only when the rest of the form is valid, and why does it ask again after the capability service refuses the account?
