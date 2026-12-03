# B2 — Identity register page layout fix: technical walkthrough

Ticket: [#43](https://github.com/engakhattab/Talabat_API/issues/43) · Phase 3 (Customer order tracking), milestone M1 ·
Design: frontend `specs/006-customer-order-tracking/design.md`, D9 and §4 "B2" (tests 14 and 15).

## 1. Domain and business intent

The Phase 3 live gate journey starts with a new **Customer** registering on `Talabat.Identity`, which is the only place
for login and register (no app-owned login/register UI). On that page the phone and age fields rendered with browser
defaults, and the submit button sat inline next to the last field. B2 fixes the layout with the **existing** Identity
style (D9).

Decisions honoured:

- **D9**: fix with the existing look; no "direction A" restyle (that is Phase 9b, once `DESIGN.md` is proven).
- **Issue AC "No other Identity page changes"**: the login page must look exactly as before.

No business rule, aggregate, use case or contract changes.

## 2. Layer-by-layer flow

Only the presentation layer of the Identity host is touched. `GET /auth/register` → Razor Page `RegisterModel`
(unchanged) picks the Customer or Delivery Agent variant → `Register.cshtml` renders inside `Pages/Shared/_Layout.cshtml`,
which carries all of Identity's CSS in one inline `<style>` (the host has no `wwwroot`). Application, Domain and
Infrastructure are not involved.

## 3. File-by-file breakdown

### `src/Talabat/Talabat.Identity/Pages/Shared/_Layout.cshtml` (modified)

- The input rule was `input[type="text"], input[type="password"], input[type="email"] { … }`. It selected by **type**,
  so `type="tel"` (phone), `type="number"` (age) and the `<select>` (vehicle type) fell outside it. We **appended**
  `.form-control` to the same selector list instead of writing a second rule: one source for the look, so the input
  style cannot drift, and the existing type selectors stay so the login page renders byte-for-byte the same CSS.
- New `.btn-block { display: block; width: 100%; }`. A `<button>` is inline-block by default, so it shared a row with
  the inline validation `<span>` before it and was only as wide as its text. `display: block` forces its own row;
  `width: 100%` fills the card. It is an opt-in class, not a change to the global `button` rule, so the login button
  keeps its current look.

Why it lives here: the layout is the single stylesheet of the Identity host; the page only opts in with classes.

### `src/Talabat/Talabat.Identity/Pages/Account/Register.cshtml` (modified)

- `class="form-control"` on every visible field: full name, email, password, confirm password, phone, age (Customer
  variant) and the vehicle-type `select` (Delivery Agent variant).
- `class="btn-block"` on the submit button.

### `tests/Talabat.Identity.Tests/RegisterPageTests.cs` (modified)

- **Test 14 `Register_page_renders_every_input_with_the_shared_input_style`**: for both variants (reached through a
  real `/connect/authorize` ReturnUrl for `talabat-customer-spa` and `talabat-delivery-spa`), every non-hidden
  `<input>` and every `<select>` inside the `<form>` must carry `form-control`, and the page's `<style>` must define
  `.form-control` with the Identity input look (`width: 100%`, `padding: 8px`, `border: 1px solid #ccc`,
  `box-sizing: border-box`). Enumerating the fields (not naming them) means a future field added without the class
  fails the test.
- **Test 15 `Register_page_submit_button_is_full_width_and_on_its_own_row`**: the submit button carries `btn-block`,
  and the style defines it as `display: block` and `width: 100%`.
- Helpers `FormFieldTags`, `HasClass` and `CssRule` are small regex readers of the rendered HTML; the test project has
  no HTML parser, and adding one for two tests was not worth a new dependency.

## 4. Tricky concepts and decisions

- **Seam: rendered HTML + CSS, not a browser.** The tests assert what the server sends (classes and rules). They cannot
  see the cascade or real pixel layout, so the 320/768/1280px check was done by hand in the browser (see the PR).
  A Playwright test in the .NET suite was rejected as new infrastructure for a two-line CSS fix.
- **Opt-in classes vs widening the global rules.** Changing `button { … }` or adding `input[type="tel"]` globally would
  also be correct for register, but the first would change the login page (against the AC), and the second keeps the
  "style by type" trap that caused the bug. Classes make each page state its intent.
- **Why the test checks the rule's declarations.** Checking only the class attribute would pass with a class that has no
  CSS behind it; checking the rule proves the class actually carries the look.
- **Names** follow Bootstrap's well-known `form-control` / `btn-block` so a later restyle (Phase 9b) finds them obvious.

## 5. Commit trail

1. `test(identity): every register input uses the shared input style (red)`: test 14 fails (`Input.FullName` has no
   `form-control`).
2. `fix(identity): style every register input with the shared input style (green)`.
3. `test(identity): register submit button is full width on its own row (red)`: test 15 fails (button has no class).
4. `fix(identity): make the register submit button full width (green)`.
5. `docs(learning): B2 technical walkthrough`.

No contract commit: OpenAPI is untouched.

## 6. Self-check questions

1. Why did the phone and age fields lose their style while email kept it?
2. Why append `.form-control` to the existing selector list instead of writing a separate rule?
3. What would break if we had put `width: 100%` on the global `button` rule?
4. What can tests 14 and 15 not catch, and how was that gap covered?
5. Why does test 14 enumerate the fields instead of naming the phone and age inputs?
