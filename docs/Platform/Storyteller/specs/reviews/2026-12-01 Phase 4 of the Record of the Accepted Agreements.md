# Phase 4 of the Record of the Accepted Agreements

Linear: [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and).

## Overview

This review covers phase 4 of [the spec](../2026-11-30%20Record%20the%20Accepted%20Versions%20of%20the%20CLA%20and%20the%20DPA.md), the clients (sections 17 to 19) and their documentation of section 20. The onboarding wizard links the agreements the API names and sends their versions; an account that hasn't accepted the current versions is asked once, in a dialog over the shell that can't be dismissed; the Account page lists every acceptance; the mock API models all of it; the UI automation accepts the dialog of its pool users at sign-in; and `sform account register` names the agreements and sends their versions. The visual baselines don't change.

## What Was Done

### 17. The admin UI

- **Texts:** `app/utils/agreements.ts` (labels, the texts of the dialog and the card, the path labels, `versionsOf`, `hasAccepted`: both current versions in one acceptance, and the "applies from" line only while the date is ahead). `agreementLinks` left `utils/onboarding.ts`.
- **Session store:** `agreements`, `agreementsStatus` (`unknown`, `loading`, `ready`, `none` after a 404, `error`), `agreementsError`, `loadAgreements(force)` (once per session, one pending promise) and `agreementsDue`; sign-out clears them. A forced reload keeps what it has until the answer comes and, after the review, keeps it when the reload fails (its error in `agreementsError`), so an open question neither closes nor flickers; a `404` of a reload means the deployment dropped them.
- **Auth guard:** `Promise.all([loadAccount(), loadAgreements()])`, the account first, so the dialog renders with the shell. A failed load asks nothing for the rest of the session.
- **`components/shell/AgreementsDialog.vue`**, mounted in `DefaultLayout`: a `UModal` with `:dismissible="false"` and `:close="false"`, open while `agreementsDue`; "Accept the agreements" or "Our agreements changed", taken when it opens (after the review, so an acceptance doesn't change the title while it closes); both documents with their links and versions; "Accept and continue" sends the versions shown and puts the returned account in the session; `AgreementVersionsOutdated` reloads and says so, a failed reload shows its error; "Sign out". The no-op `autofocus` on the button is gone: the modal focuses its first link.
- **Wizard:** the agreement line keeps its text, takes its links from the session, is hidden when the deployment has none, and on `error` shows a warning with Retry and holds both ways to end. `useOnboardingEnd` sends the versions with `createAccount` and with every `joinExhibition` (the API ignores them for an existing account). An outdated `409` reloads, keeps the form, sets the state back to idle and shows "The agreements changed since you opened this page. Review them, then try again."; it never reaches `OrganizationForm`, and `joinOnly` makes no extra read of the account for it.
- **Account page:** the card "Agreements", newest first, with both versions, the time and the way; "You haven't accepted the agreements yet." when the deployment has some and the account none; no card when neither has any.
- **Mock:** `db.agreements` (0.1 and 0.1, the two URLs), every seeded account accepted them, `agreement-handlers.ts` (`GET /access/agreements`, `POST /access/account/agreements` in the API's order), the check in `POST /access/account` and in the join that creates an account (which now reads its body), `Agreements: []` for an account of an invitation, the hooks `setAgreements` and `forgetAgreements` (also in `test/e2e/support.ts`, the C# `MockApi` and the README), the storage key `2s-admin:mock-db:4`.
- **Tests:** unit tests of the store, the guard, the dialog (12), the wizard, the card, the mock handlers and the utils, with the exact request lists updated; e2e: the versions in every request of the wizard, and `agreements.spec.ts` (new versions asked once over the shell, axe, Escape, accept, both acceptances on the Account page; an account that accepted nothing, and Sign out).

Decisions beyond the spec: the wizard also calls `loadAgreements()` (a no-op after the guard) and `useOnboardingEnd` refuses to end while the agreements are unknown; the wizard's two new texts live in `onboardingTexts.organization` with the rest of its wording; the mock's agreements are a function that returns a fresh object, as a shared one was changed by tests; the README got a section "Agreements" with the rollout note (the admin UI with or before the API).

### 18. UI automation

- `AuthKitSignIn` waits for the user menu **or** the dialog (an open modal hides the shell from the accessibility tree), accepts the dialog when it is open, then waits for the user menu. `Pages/AgreementsDialog.cs` accepts and, after the review, waits up to `Target:ApiWriteTimeoutMs` and fails with the dialog's alert when the acceptance does not pass.
- ACC-MYI-02 (`MyInvitations_InvitedNewUser_JoinsProject`) accepts the dialog after the invitation: an invited account has accepted nothing.
- `MockApi.SetAgreementsAsync` and `ForgetAgreementsAsync`. The `OnboardingPage` constants stay; no new `[TestCase]`.
- `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`: the pool users accept once per version at sign-in, and a troubleshooting row.

### 19. `sform account register`

- After the terminal check, `GetAgreementsAsync()` (a `404`: none), then "By creating the account, you accept the Customer License Agreement 0.1 (url) and the Data Processing Agreement 0.1 (url)." before the prompts, and the versions in `AccountCreate`.
- On `409 AgreementVersionsOutdated`: "The agreements changed while you were registering, so no account was created.", the reloaded versions and links, "Review them, then run the command again.", exit `2`. After the review, a deployment that dropped its agreements meanwhile only says "Run the command again." Any other `409` goes to `Program`, as before; no output contains "account register".
- Tests: `AccountRegisterCommandTests` (6), `AccountDefaultProjectWritersTests` and `RedirectedInputTests` (no call before the terminal check). `LogoutTests` (SGN-OUT-04) and its step text in `docs/Platform/Cli.AutomationTests/test-cases.md` know the line.

### 20. Documentation (clients)

`docs/42for.net/platform/admin-ui.md` (the wizard's line, the dialog, the card), `docs/42for.net/cli/sform.md` (registration, and exit code `2`), the admin UI README and the two automation docs above.

## Review

Three reviewers read phases 3 and 4 (the admin UI, the SDKs and `sform`, completeness against the spec). Their findings, all fixed:

1. **Should fix:** `AgreementsDialog.AcceptAsync` of the automation waited only the default 10 s and ignored the dialog's alert.
2. **Nit:** the dialog's title turned to "Our agreements changed" while it closed after a first acceptance (seen in a browser).
3. **Nit:** `autofocus` on "Accept and continue" did nothing.
4. **Nit:** a failed reload after an outdated `409` closed the dialog without a word.
5. **Nit:** `sform` asked to review agreements that a deployment had dropped meanwhile.
6. **Nit:** `admin-ui.md` said the wizard shows the new versions; it shows its links, which open them.

## Validation

- `src/Platform/ui.admin/src`: `npm run lint` (exit 0, two older warnings), `npm run typecheck`, `NODE_OPTIONS=--no-experimental-webstorage npm test` 149 files, 3121 tests passed; `npm run build`.
- `npm run test:e2e` (desktop and mobile), whole suite twice: 545 and 546 passed, with 2 and 1 failures in `annotations.spec.ts`, `deleted.spec.ts` and `views.spec.ts`, a different one each run, each passing when run again; after the last fixes `agreements.spec.ts` and `onboarding.spec.ts` 24/24.
- Visual screenshots in Docker (`node test/e2e/run-in-container.mjs`, compare only): 88/88, baselines unchanged.
- `test/unit/mock/showcase-set.test.ts`: 403 passed; DbCreator's showcase set is unchanged (it has no account).
- UI automation against the mock (the e2e build): `SignInTests` 13/13, `MyInvitationTests` 3/3; the whole suite 238 passed and 4 failed. The 4 fail on `main` (`c84ffe881`) too, with the same errors: three date-format tests ("Unsupported RegularExpression flags" from `DateFormatSelect.ExpectFormatAsync`) and `Schemas_VersionsAndDelete_ShowHistoryThenNone`.
- `dotnet test --project src/Platform/Cli/test`: 2584/2584. `Cli.AutomationTests` without a target: coverage 9/9, self tests 81/81; in full runs `ProjectSettingsTerminalSelfTests.StoryTree_InATerminal_…` sometimes fails on a locked file and passes alone (not about registration, not checked on `main`).
- Not run: the UI automation and SGN-OUT-04 against a deployed target.

## Left for later

- New Testiny cases for the dialog and the wizard's outdated versions (the mock hooks are ready).
- The checklist of the legal README on `chore/legal-docs` ("Before publishing (product)") can tick this record once it is deployed.
