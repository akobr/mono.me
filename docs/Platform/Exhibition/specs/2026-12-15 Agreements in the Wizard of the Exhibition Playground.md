# Agreements in the Wizard of the Exhibition Playground

Issue: [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform), pull request 236, after its rebase onto `main` of 2026-12-15. It adds to the spec [Exhibition Playground with Demo Applications and Scenarios](2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md), section 5.4 (the wizard).

## Problem

While the playground was built, `main` got the agreements of an account (424-279, 424-357). A deployment that asks for them refuses a request that would create an account unless it says how the person signs up, confirms the age and names the current versions.

The wizard of the playground joins the exhibition with an empty request. For a visitor without an account, the join creates the account, so production would answer `400 SignUpIncomplete`. A new visitor could not join. A visitor who has an account still can.

The check that guards the shared wording fails for the same reason: `test/unit/wizard/admin-wording.test.ts` looks for the two agreement links in the admin UI's `app/utils/onboarding.ts`, and `main` moved them. The links now come from the API.

## Current State

**The API** (`src/Platform/Storyteller/Api.Functions/src`):

- `GET v1/access/agreements` (`V1/AgreementsHttp.cs`) answers `CurrentAgreements` to a signed-in user, also before the account exists: `CustomerLicense` and `DataProcessing` (each `Version`, `Url`, optional `EffectiveFrom`) and an optional `PrivacyPolicyUrl`. `404` means that the deployment asks for none.
- `POST v1/access/exhibition/join` (`V1/ExhibitionHttp.cs`) takes an optional `AgreementAcceptanceRequest` (`CustomerLicenseVersion`, `DataProcessingVersion`, `SignedUpAs`, `AgeConfirmed`). It counts only when the join creates the account (`EnsureAccountAsync`). Then `Agreements/AgreementSignUpCheck.cs` asks for `SignedUpAs` `Business` or `Consumer` and `AgeConfirmed: true`, else `400` with the code `SignUpIncomplete`; then for the current versions of that capacity (both for a business, the CLA for a private person), else `409` with the code `AgreementVersionsOutdated`. For an account that exists, the join records nothing.
- Production sets the agreements (`legal*` in `src/Platform/Deployment/parameters/prod.bicepparam`), and so does `local.settings.json`.

**The TypeScript SDK** has `getAgreements()`, `joinExhibition(agreementAcceptanceRequest?)`, `isSignUpIncomplete` and `isAgreementVersionsOutdated`.

**The admin UI** (`src/Platform/ui.admin/src/app`) is the model:

- `utils/agreements.ts`: the names of the documents, the line that follows the answer (`signUpLineSegments`), and what a sign-up sends (`signUpRequestOf`).
- `utils/onboarding.ts`: the question "How do you sign up?" with its two answers, the age, and the two field errors (`onboardingTexts.organization.signUp`, `SignUpAnswer`, `isSignUpComplete`, `signUpErrors`).
- `components/onboarding/OnboardingSignUp.vue`: a radio group and a checkbox.
- `composables/useOnboardingEnd.ts`: a missing answer sends nothing; `AgreementVersionsOutdated` loads the agreements again and says that they changed; `SignUpIncomplete` shows the API's message and loads the agreements when the page knew of none.
- `stores/session.ts`: `loadAgreements(force)`; a forced load that fails keeps what it has.

**The playground's SPA** (`src/Platform/Exhibition/ui/src`):

- `app/stores/session.ts`: `loadMembership()` reads the account and the exhibition; `join()` calls `joinExhibition()` without a body.
- `app/components/wizard/WizardExhibition.vue`: the offer with the two facts, the **Join the exhibition** button, and below it one fixed line with two fixed links (`agreementLinks` of `app/utils/wizard.ts`).
- `app/mock/modules/sdk.ts`: the mock join creates the account, whatever it is sent.

## Proposed Changes

### 1. The session reads the agreements, only when the join would create the account

`app/stores/session.ts`:

- `agreements` (`CurrentAgreements | null`), `agreementsState` (`unknown`, `loading`, `ready`, `none` for the `404`, `error`) and `agreementsError`.
- `loadAgreements(force = false)`: `GET v1/access/agreements` for a signed-in person, once. A forced load keeps the agreements it has until the answer comes and when it fails, with the failure in `agreementsError`. An answer for a person who left is dropped, as for the account.
- `loadMembership()` reads the agreements after the account, and only when the account is missing. A member and a person with an account cause no request.
- `asksAgreements`: the account is missing and the deployment has agreements. Only then the step asks.
- `forget()` clears the three.

### 2. The join sends the acceptance

`join(answer?)` of the store:

- While `asksAgreements`, it sends `signUpRequestOf(agreements, answer.signedUpAs)`: the versions of the capacity, `SignedUpAs` and `AgeConfirmed: true`. Otherwise it sends no body, as before.
- `AgreementVersionsOutdated`: it loads the agreements again (forced) and answers `agreementsChanged`. Nothing was created.
- `SignUpIncomplete`: the API says that the join would create the account, so the account is `missing`; it loads the agreements when it knows of none, and throws the failure for the step to show.
- Its answers are `joined`, `closed` and `agreementsChanged`; every other failure is thrown, as before.

### 3. The exhibition step asks

- New `app/utils/agreements.ts`: `SignedUpAs`, `SignUpAnswer`, `isSignUpComplete`, `signUpErrors`, `signUpLineSegments`, `versionsOf` and `signUpRequestOf`, as the admin UI has them. The wording stays in `app/utils/wizard.ts` (`wizardTexts.exhibition.signUp` and `.agreements`); `agreementLinks`, `agreementStart` and `agreementAnd` go.
- New `app/components/wizard/WizardSignUp.vue`: the radio group "How do you sign up?" (As a business, As a private person) and the checkbox "I am at least 18 years old.", with `focusFirstMissing()`.
- `WizardExhibition.vue`, in the offer and only while `asksAgreements`:
  - the question stands between the two facts and the button;
  - **Join the exhibition** with a missing answer shows the field errors, moves the focus to the first missing answer and sends nothing;
  - the line below the button follows the answer: the CLA alone without one, the CLA and the DPA for a business, the CLA and the sentence about the Privacy Policy for a private person, when the deployment names one. Its links are the API's. It is `aria-live="polite"`;
  - agreements that did not load show "The agreements did not load" with **Retry**, and the button waits;
  - `agreementsChanged` shows "The agreements changed since you opened this page. Review them, then try again."
- A person with an account sees no question and no line: the join accepts nothing for them. A deployment without agreements shows neither.
- The step is `loading` while the agreements of a missing account are on their way.

An account that exists and has not accepted the current versions is asked by the admin UI at its next sign-in there. The playground does not ask.

### 4. The mock

`app/mock/modules/sdk.ts` and `app/mock/state.ts`:

- `GET v1/access/agreements`: `401` without a token; the versions `0.1` with production's three addresses; `404` when the mock has none.
- The join that creates the account answers as the API: `400 SignUpIncomplete`, then `409 AgreementVersionsOutdated`, with the API's messages; the account it creates carries `SignedUpAs` and its acceptance with the path `Exhibition`.
- `window.exhibitionMock.changeAgreements(version = '0.2')` changes the current versions, and `null` makes the mock ask for none.

### 5. Tests

- `test/unit/utils/agreements.test.ts`: the line for each answer, with and without a privacy policy and without agreements; what each capacity sends; the field errors.
- `test/unit/stores/session.test.ts`: the agreements are read only for a missing account; `404` and a failure; the body of the join for a business and for a private person; no body for an account that exists or without agreements; `AgreementVersionsOutdated` and `SignUpIncomplete`.
- `test/unit/wizard/wizard-page.test.ts`: the question, both field errors and the focus, the line for each answer, a join of each capacity, no question for an account that exists or without agreements, Retry, and agreements that changed.
- `test/unit/wizard/admin-wording.test.ts`: the three links of the two facts stay in the admin UI's `onboarding.ts`; the names of the documents and the parts of the line are those of its `utils/agreements.ts`; the question, its answers, the age, the two errors and the sentence about changed agreements are those of its `onboarding.ts`.
- `test/unit/mock/mock.test.ts`: the mock's agreements, both refusals, and `changeAgreements`.
- `test/e2e`: a helper answers the question before a join; a join as a private person; agreements that change under an open page; the accessibility of the question and of its errors.

### 6. Documentation

`src/Platform/Exhibition/ui/README.md` and `docs/Platform/Exhibition/exhibition.md` (the exhibition step, the session, the mock's hook), and acceptance check 5 of `docs/Platform/Deployment/runbook-exhibition.md`.
