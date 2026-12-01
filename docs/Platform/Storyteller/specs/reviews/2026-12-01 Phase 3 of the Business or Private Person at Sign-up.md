# Phase 3 of the Business or Private Person at Sign-up

Linear: [424-357](https://linear.app/424fun/issue/424-357/ask-in-the-onboarding-wizard-whether-a-person-signs-up-as-a-business).

## Overview

This review covers phase 3 of [the spec](../2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md), the clients (sections 10 to 14).

- The wizard asks how the person signs up and that they are at least 18, and holds both ways to end until both are answered. Its line names the agreements of the answer, and it sends `SignedUpAs` and `AgeConfirmed`.
- The dialog asks a private person for the Customer License Agreement only.
- The Account page shows how the account signed up, and lets a private person switch to business.
- `sform account register` asks the same two questions.
- The visual baselines of the organization step are updated; no other screen changed.

## What Was Done

### 10. The wizard

- **The questions:** the new `components/onboarding/OnboardingSignUp.vue` sits in the organization step, inside the form, after its fields. It shows only when the deployment has agreements.
  - The required radio group "How do you sign up?" is a fieldset with a legend that names the group.
  - The required box "I am at least 18 years old."
  - The texts are the spec's.
- **Holding the ends:** `OrganizationForm.vue` gets a `fields` slot and a `check` prop.
  - Neither "Create and continue" nor "Continue with the exhibition only" sends anything until both are answered.
  - The errors "Choose how you sign up." and "Confirm that you are at least 18." show after a try, and the focus goes to the first one missing.
- **The line:** it follows the answer as the spec words it (`signUpLineSegments` in `utils/agreements.ts`), with the Privacy Policy linked for a private person. After the review, it is announced when it changes (`aria-live="polite"`).
- **What is sent:** `useOnboardingEnd(exhibition, signUp)` sends `SignedUpAs` and `AgeConfirmed: true` with `createAccount` and every `joinExhibition`, and a private person sends no DPA version.
- **Errors:** `SignUpIncomplete` shows its message in the step and never reaches the form.
- **Deviation:** a `SignUpIncomplete` also reloads the agreements, so a page that knew of none shows the question.

### 11. The dialog, the session and the Account page

- `capacityOf(account)` is `SignedUpAs ?? Business`, and `hasAccepted` and `versionsOf` take it into account.
- **The dialog:** for a private person it lists the CLA, plus the Privacy Policy as a link, and it sends the account's capacity. After the review, a `409 BusinessToConsumerRefused` reloads the account. The account became a business meanwhile, and the question then asks in that capacity rather than repeating the refused request.
- **The Account page:**
  - The card says "You signed up as a business." or "…as a private person.", and so does each acceptance.
  - A private person gets **Switch to business**. It reuses `ConfirmDialog` to name the CLA and the DPA with their versions and links, and sends `SignedUpAs: Business` with both versions. A toast confirms the switch: the button disappears, so the focus has nowhere to return.
  - A business account reads "To change to a private person, ask the operator of the platform."
- **The mock:**
  - `PrivacyPolicyUrl`, and every seeded acceptance is `Business` with `AgeConfirmed`;
  - the API's checks in its order, with `SwitchToBusiness` and `BusinessToConsumerRefused`;
  - `Account.SignedUpAs` kept as the latest capacity;
  - the storage key `2s-admin:mock-db:5`.
- **Tests:**
  - unit tests of both answers, the missing answer and the missing age, the line, the consumer dialog, the switch and its refusal, and the mock;
  - e2e: a private person's sign-up without a DPA version (errors, focus, axe), then the switch on the Account page;
  - the other onboarding flows answer as a business.
- **Visual:** only `onboarding-organization-{desktop,mobile}-{light,dark}.png` were updated, in Docker. A second comparison passed 88/88. The desktop image shows the question, the help, the age box and the CLA-only line.

### 12. UI automation

- `Pages/OnboardingPage.cs` gets the questions' constants and locators, the line constants for both answers (`AgreementsText` is now `AgreementsBusinessText`), and `AnswerAsync`.
- ACC-SGN-06, 10 and 11 answer as a business. No new `[TestCase]`.
- After the review, the age box is found by the start of its name: as a required field, its accessible name may end in the label's `*`.

### 13. `sform account register`

When the deployment asks for agreements, after the terminal check:

1. "How do you sign up?" (`Console.Select`, nothing preselected).
2. "Are you at least 18 years old?". A no prints "! You must be at least 18 to sign up." and ends with exit `40`, without a create.
3. The line of the answer. After the review, the Privacy Policy line puts its URL in parentheses, as the agreements' lines do, so a terminal's link doesn't take the period.
4. `SignedUpAs`, `AgeConfirmed` and the versions of the answer.

The outdated-versions path names the CLA alone for a private person. SGN-OUT-04 presses Down and Enter for "As a business" and answers `y`. It still works on a target without agreements.

**Deviation:** nothing is preselected, to match the wizard's required choice.

### 14. Documentation

`docs/42for.net/platform/admin-ui.md`, `docs/42for.net/cli/sform.md`, the admin UI README, `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, the SGN-OUT-04 steps in `docs/Platform/Cli.AutomationTests/test-cases.md`, and "The one-time question" in `access.md`.

## Review

An independent reviewer read the whole change. For the clients:

1. **Must fix, fixed:** the automation looked for the age box by its exact name, which the required `*` may change (section 12). The admin UI agent's mock runs had passed, so this may never have failed. The prefix match works either way.
2. **Nit, fixed:** the dialog could not recover when the account switched to business in another tab (section 11).
3. **Nit, fixed:** the wizard's line changed without being announced (section 10).
4. **Nit, fixed:** the sform privacy URL ended in a period (section 13).

It found no way for the wizard to send a request without the answer or the age, and no way for a private person to see or send the DPA outside the switch.

## Validation

- `src/Platform/ui.admin/src`:
  - lint, typecheck and build passed;
  - `NODE_OPTIONS=--no-experimental-webstorage npm test`: 149 files, 3183 tests passed (after the fixes).
- `npm run test:e2e`:
  - The whole suite: 548 passed, 27 skipped, 1 failed. The failure, `annotations.spec.ts:353` on desktop (the bulk bar), is unrelated and passed when rerun alone.
  - After the fixes, the onboarding, agreements and accessibility specs: 222/222.
- Visual in Docker: 4 baselines updated, then 88/88.
- UI automation against the mock (the e2e build, served by `vite preview`):
  - `SignInTests` 13/13 on desktop and 13/13 on mobile;
  - `MyInvitationTests` 3/3;
  - `dotnet build src/Platform/UI.Admin.AutomationTests/src`: 0 errors after the fixes.
- `dotnet test --project src/Platform/Cli/test`: 2593/2593. `Cli.AutomationTests` coverage 9/9 and self tests 81/81.
- Not run: the automation suites against a deployed target, and SGN-OUT-04 itself.

## Left for later

- The Testiny case of SGN-OUT-04 (250) needs the new steps; the Testiny connector isn't signed in here.
- A route for the operator to change a business account into a private person's.
