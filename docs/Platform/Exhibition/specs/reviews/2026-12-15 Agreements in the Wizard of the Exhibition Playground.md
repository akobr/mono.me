# Agreements in the Wizard of the Exhibition Playground

## Overview

This review covers [Agreements in the Wizard of the Exhibition Playground](../2026-12-15%20Agreements%20in%20the%20Wizard%20of%20the%20Exhibition%20Playground.md) (Linear [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform), pull request 236), delivered in one go on the branch `feat/424-361` after its rebase onto `main`. The whole spec is implemented in the SPA (`src/Platform/Exhibition/ui/src`): the session reads the agreements of a person without an account, the exhibition step asks how they sign up and for their age, the join sends the acceptance, and the mock, the tests and the documentation follow. No backend, template or workflow changed. Nothing is deployed.

| Commit | Content |
| --- | --- |
| `e55bfa053` | The spec |
| `38214cf59` | The session, the step, the mock, the unit tests and the Playwright specs |
| `8fa3763a7` | The SPA's README, `exhibition.md`, the runbook and `decisions.md` |

This review is the commit after them.

**Why now.** The rebase brought the agreements of `main` (424-279, 424-357) under the playground. Production asks for them, so the join of a visitor without an account would have answered `400 SignUpIncomplete`: a new visitor could not join. The one unit test that failed after the rebase, `admin-wording.test.ts`, failed for the same reason: the admin UI no longer has the two agreement links that the wizard repeated.

## What Was Done

### 1. The session reads the agreements, only when the join would create the account

`app/stores/session.ts`:

- **State:** `agreements` (`CurrentAgreements | null`), `agreementsState` (`unknown`, `loading`, `ready`, `none`, `error`) and `agreementsError`. `forget()` clears them, and an answer for a person who left is dropped, as for the account.
- **`loadAgreements(force = false)`** reads `GET v1/access/agreements` for a signed-in person, once. Those who ask at the same time share one read. A forced load of agreements that are `ready` keeps them until the answer comes and when it fails, with the failure in `agreementsError`. A `404` is `none`, also on a forced load.
- **`asksAgreements`** is true while the account is missing and the deployment has agreements.
- **Deviation: the read is in `loadAccount()`, not in `loadMembership()`.** The spec put it after the account in `loadMembership()`. `loadAccount()` calls it when the account answers `404`, so **Retry** of an account that did not load reads the agreements too. A member, a person with an account, and an account that failed to load cause no request.

### 2. The join sends the acceptance

`join(answer?)` of the store answers `joined`, `closed` or `agreementsChanged`:

- **While `asksAgreements`** and with a complete answer it sends `signUpRequestOf(agreements, answer.signedUpAs)`. Otherwise it sends no body, as before.
- **`AgreementVersionsOutdated`** loads the agreements again (forced) and answers `agreementsChanged`. Another `409` of the join stays a failure that is thrown.
- **`SignUpIncomplete`** sets the account to `missing`, whatever the session knew, loads the agreements when it knows of none, and throws the refusal for the step to show.
- **An incomplete answer is not completed by the store.** `join()` then sends no body and the API refuses. The step never gets there: it sends nothing until both are answered.

### 3. The exhibition step asks

- **`app/utils/agreements.ts`** (new): `SignedUpAs`, `SignUpAnswer`, `isSignUpComplete`, `signUpErrors`, `signUpLineSegments`, `versionsOf` and `signUpRequestOf`. Unlike the admin UI's, they take agreements that exist: the step calls them only while it asks.
- **`app/utils/wizard.ts`:** `wizardTexts.exhibition.signUp` and `.agreements` hold the wording. `agreementLinks`, `agreementStart` and `agreementAnd` are gone: the links come from the API.
- **`app/components/wizard/WizardSignUp.vue`** (new): the radio group and the checkbox of the admin UI's `OnboardingSignUp.vue`, with `focusFirstMissing()`.
- **`WizardExhibition.vue`,** in the offer and only while `asksAgreements`: the question between the two facts and the button; the field errors and the focus on the first missing answer; the line below the button, which follows the answer and is a polite live region; "The agreements did not load" with **Retry** and a button that waits; the sentence about agreements that changed. The step is `loading` while the agreements of a missing account are on their way.
- **Added: where the focus goes when the reload of changed agreements fails.** The button is disabled then, so the focus goes to **Retry**.
- **Added: Retry in place of "changed".** When the API refuses the versions and their reload fails, the step shows "The agreements did not load" instead of the sentence about a change: a second join would name the old versions again.
- **Generated:** `app/components.d.ts` has `WizardSignUp`, `UCheckbox` and `UFormField`, and `app/auto-imports.d.ts` the type `AgreementsState`.

An account that exists and has not accepted the current versions is still asked by the admin UI only, as the spec says.

### 4. The mock

`app/mock/state.ts` and `app/mock/modules/sdk.ts`:

- **`GET v1/access/agreements`:** `401` without a token, `mockAgreements(version)` (the version `0.1` of both, production's three addresses), `404` when the mock asks for none. It answers a member too, as the API does.
- **The join that creates the account** answers `400 SignUpIncomplete`, then `409 AgreementVersionsOutdated`, with the API's sentences (`AgreementSignUpCheck.cs`), one for a business and one for a private person. The account it creates carries `SignedUpAs` and one acceptance with the path `Exhibition`; a private person's has no `DataProcessingVersion`, whatever they sent. A join of an account that exists reads no body and records nothing.
- **`window.exhibitionMock.changeAgreements(version = '0.2')`** changes the version of both; `null` makes the mock ask for none. The version lives in the mock's session, so a fresh state starts with `0.1`.
- **Deviations from the API, both small.** `failNextJoin` still comes first: the next join answers its status before the acceptance is read, as the hook's contract says. A body that is not JSON counts as no body; the API answers `400` for one that is not an acceptance.

### 5. Tests

Unit tests: 1,340 in 60 files, all passing (1,270 before, one of them failing).

| File | What was added |
| --- | --- |
| `test/unit/utils/agreements.test.ts` (new, 10) | The line for each answer, with and without a privacy policy; what each capacity sends; the two field errors |
| `test/unit/stores/session.test.ts` (31 to 52) | The agreements are read only for a missing account; `404`, a failure and **Retry**; one read for many who ask; a forced load that fails; the body of the join for each capacity; no body for an account that exists, without agreements or with an incomplete answer; both refusals |
| `test/unit/wizard/wizard-page.test.ts` (34 to 46) | The question and its place; the line for each answer; both field errors and the focus; a join of each capacity; nobody asked who has an account, or without agreements; the wait for the agreements; **Retry**; agreements that changed, and their reload that failed; `SignUpIncomplete` |
| `test/unit/wizard/admin-wording.test.ts` (3 to 7) | The three links of the two facts; the names of the documents and the parts of the line against the admin UI's `utils/agreements.ts`; the question, its answers, the age, the two errors and the two sentences against its `utils/onboarding.ts` |
| `test/unit/wizard/wizard-texts.test.ts` | The new wording, and that it holds no address |
| `test/unit/mock/mock.test.ts` (18 to 30) | The mock's agreements, both refusals with their messages, what the account records, `changeAgreements` |
| `test/helpers.ts` | `agreements`, `refusal(status, code)`, `handlers.agreements(value = 404)`, and `handlers.join(value, sent)`, which collects what each join sent |

- **The existing tests of a missing account** now run in a deployment without agreements (`handlers.agreements()`, the `404`): their subject is the join, the target or the callback. The tests of the agreements are new ones beside them. The test of the offer's layout moved to a deployment with agreements.
- **Six mutations** were tried against the new unit tests and reverted: no focus on a missing answer, a join without a body, a private person who sends both versions, agreements read for everyone, a button that does not wait, a mock that checks no version. Each failed at least one test.

Playwright on the mock (`npm run test:e2e`, desktop and phone): 396 tests, 394 passed and 2 skipped by design (374 before). One full run, after the last change to the code.

- **`test/e2e/support.ts`:** `answerSignUp(page, as?)` and `joinAs(page, as?)`, the locators of the question, and the hook `changeAgreements`. Every spec that joins as a person without an account answers first (`wizard.spec.ts`, `scenarios.spec.ts`, `accessibility.spec.ts`).
- **`wizard.spec.ts`** (12 to 15 tests): the join as a business with the line before and after the answer and what the account recorded; a join that waits for both answers and then joins a private person; agreements that change under an open page; a deployment without agreements.
- **`accessibility.spec.ts`:** axe on the question with its two errors, answered as a business and as a private person, and with the sentence about a change, in both themes. The table's screen of the offer now has the question in it.
- **Not in Playwright:** a person who has an account and is no member. The mock has no such state, so only the unit tests cover that nobody asks them.

### 6. Documentation

- **`src/Platform/Exhibition/ui/README.md`:** the session's new members and `join(answer?)`, a paragraph about the agreements of a new account, the mock's agreements and `changeAgreements`, the tables of the tests, and the helpers.
- **`docs/Platform/Exhibition/exhibition.md`:** the session's call, the exhibition step, a new section "The agreements of a new account", and the mock's hook.
- **`docs/Platform/Deployment/runbook-exhibition.md`:** acceptance check 5 walks the wizard once with an account that is new to the platform.
- **`docs/Platform/Deployment/decisions.md`** (not named by the spec): the paragraph about the wizard as the second place of the shared wording named `agreementLinks`, which is gone.

### What was checked, and what was not

- **Checked:** `npm run lint`, `npm run typecheck`, `npm test` and `npm run build` in the SPA; the Playwright suite above; and the question, its errors and its focus by hand on `npm run dev:mock`.
- **Not checked: a real API.** The join was not sent to a running Storyteller API, local or deployed. What the API asks for was read from `AgreementSignUpCheck.cs`, `ExhibitionHttp.cs` and the TypeScript SDK, and the mock repeats it. The runbook's acceptance check 5 is the first real one.
- **Not checked:** a screen reader on the question.
