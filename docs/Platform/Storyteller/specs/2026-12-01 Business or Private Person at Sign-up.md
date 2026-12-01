# Business or Private Person at Sign-up

Linear: [424-357](https://linear.app/424fun/issue/424-357/ask-in-the-onboarding-wizard-whether-a-person-signs-up-as-a-business).

Line numbers refer to the tree this plan was written against (`375f0ccd0`, the branch of [424-279](2026-11-30%20Record%20the%20Accepted%20Versions%20of%20the%20CLA%20and%20the%20DPA.md), not merged yet). No application code is changed by this document.

## Problem

The legal drafts (decided on 30 November 2026, commit `05006ae9d`) open the platform to private persons:

- **CLA 1:** a consumer is a private person who uses the platform mainly outside their trade, business or profession. Everyone else, sole traders included, is a business customer.
- **CLA 2:** a person who signs up says whether they sign up as a business or as a private person. A business customer also accepts the Data Processing Agreement. Everyone must be at least 18.
- **CLA 16:** the rules for consumers, which win where they differ.

A private person doesn't accept the DPA: personal use falls under the household exemption of the GDPR, and the privacy policy covers them. Today the wizard asks nothing, and its line names both agreements for everyone. The record of 424-279 always holds both versions. We can't tell which rules apply to an account, nor prove it.

## Current State

All of it comes from 424-279, on this branch:

- **The record:**
  - `AgreementAcceptance` (`Abstractions.Access/src/Model/AgreementAcceptance.cs`) has four required members: both versions, `AcceptedAt` and `Path`.
  - `AgreementAcceptanceEntity` stores them, every member optional.
  - `AccessMappings.ToAgreements` (`Backend.CosmosDb/src/AccessMappings.cs:21`) leaves out an entry without all four.
  - `AgreementAcceptanceCreate` (Backend.Core) requires both versions.
- **The service:**
  - `CosmosAccessService.CreateAccountAsync` stores the acceptance it gets.
  - `AcceptAgreementsAsync` (line 124) writes nothing when an entry has the same two versions (`IsSameVersions`, line 1198). Otherwise it writes one notice per owned organization (`AgreementNoticeEntity`, both versions required), then the account.
- **The API:**
  - `AgreementVersionsCheck.Accept` (`Api.Functions/src/Agreements/AgreementVersionsCheck.cs`) refuses anything but both current versions with `409 AgreementVersionsOutdated`.
  - It is called by `AccessHttp.PostAccount` (line 147), `ExhibitionHttp.EnsureAccountAsync` (line 197) and `AgreementsHttp.AcceptAgreements` (line 117).
  - The body of the join and of the acceptance is `V1/Models/AgreementVersions`.
  - `GET v1/access/agreements` returns `CurrentAgreements { CustomerLicense, DataProcessing }`.
- **The admin UI:**
  - `utils/agreements.ts`: `versionsOf` (line 50) always sends both versions; `hasAccepted` (line 60) wants both in one entry.
  - The wizard's line (`pages/onboarding.vue:279-293`) names both agreements.
  - `AgreementsDialog.vue` lists both and sends both.
  - The Account card (`pages/account.vue:126`) lists the acceptances.
- **`sform account register`:** prints both agreements (`AccountRegisterCommand.cs:83`) and sends both versions.
- **Accounts that are never asked:** invited accounts, and the accounts DbCreator seeds. They accept in the sign-in dialog, which names both agreements.

## Proposed Changes

### Phase 1: The server

#### 1. The answer and the age on the record

- `AgreementSignUps` (Abstractions.Access): the constants `Business` and `Consumer`. Like the path, they are strings, so an older API still reads an account.
- `AgreementAcceptance` changes:
  - `DataProcessingVersion` becomes optional (`string?`, no `Required.Always`). It is `null` for a private person.
  - New `SignedUpAs` (`required string`, `Required.Always`): `Business` or `Consumer`, the capacity in which the agreements were accepted.
  - New `AgeConfirmed` (`bool?`): `true` on the acceptance of a sign-up, absent where the age wasn't asked.
- `Account.SignedUpAs` (`string?`) is the `SignedUpAs` of the latest acceptance, or `null` for an account that has none. It is computed by the mapping, not stored: the append-only list stays the only source.
- `AgreementAcceptanceEntity` gets `SignedUpAs` (`string?`) and `AgeConfirmed` (`bool?`).
- `ToAgreements` maps an entry as follows:
  - An entry without `SignedUpAs` that has a DPA version was written before this change, and reads as `Business`: it accepted the business terms.
  - An entry is complete with the CLA version, `AcceptedAt` and `Path`, and either a DPA version or `SignedUpAs = Consumer`.
- `AgreementAcceptanceCreate`:
  - `DataProcessingVersion` becomes `string?`.
  - New `required string SignedUpAs` and `bool? AgeConfirmed`.
- `AgreementAcceptancePaths` gets `SwitchToBusiness`: a private person who becomes a business customer (§ 6).

#### 2. The service

`CreateAccountAsync` stores the two new members.

`AcceptAgreementsAsync` changes in three places:

- **Idempotency:** nothing is written when an entry has the same CLA version, the same DPA version (both `null` for a private person) and the same `SignedUpAs`.
- **Never from business to private person:** with the account read with its ETag, a `Consumer` acceptance of an account whose latest acceptance is `Business` (or that has none) is refused with `ConflictException(…, ErrorCodes.BusinessToConsumerRefused)`. The check runs in the service, so a concurrent switch can't slip past the API's own check (§ 6).
- **Notices:** they keep the `SignedUpAs`. `AgreementNoticeEntity.DataProcessingVersion` becomes optional. The id hash takes an empty DPA version for a private person, so a later switch writes a new notice.

#### 3. Settings

`Legal:PrivacyPolicyUrl` is optional, an absolute `https` URL like the others, and allowed only together with the four. `CurrentAgreements` gets `PrivacyPolicyUrl` (`string?`), which the clients link for private persons. `local.settings.json` and Bicep (`legalPrivacyPolicyUrl`) set `https://42for.software/legal/privacy-policy`.

#### 4. The checks

`AgreementVersionsCheck` becomes `AgreementSignUpCheck`. A deployment that asks for no agreements checks nothing, as before.

- **`SignUp(options, request, path)`** is used where an account is created (`PostAccount`, the join that creates the account):
  - `SignedUpAs` must be `Business` or `Consumer`, and `AgeConfirmed` must be `true`. Otherwise the request is refused with `400`, `ErrorCode SignUpIncomplete`: "Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true)."
  - This check runs before the check of the versions. An older client that sends the versions without the answer gets the reason it can act on.
  - Then the versions: a business needs both current versions; a private person needs the current CLA, and a DPA version it sends is not recorded. Anything else is `409 AgreementVersionsOutdated`, as before.
- **`Accept(options, account, request)`** is used by `POST v1/access/account/agreements` (§ 6).

#### 5. The models and routes

- `AgreementVersions` becomes `AgreementAcceptanceRequest` (unreleased, so the name can still change): `CustomerLicenseVersion`, `DataProcessingVersion`, `SignedUpAs`, `AgeConfirmed`, all optional.
- `AccountCreate` gets `SignedUpAs` and `AgeConfirmed`.
- `ErrorCodes.SignUpIncomplete` (`400`) and `ErrorCodes.BusinessToConsumerRefused` (`409`).
- `PostAccount` and the join call `SignUp`. Their OpenAPI descriptions name the new codes. The `400` of `PostAccount` stays documented without a body: the existing account's bodyless `400` would break a typed body in NSwag. Clients read the code from the JSON body, as they do today.

#### 6. `POST v1/access/account/agreements`

The handler reads the account (`404` when it is missing), then decides what is accepted:

1. **The target capacity:** the body's `SignedUpAs`, else the account's own, else `Business`.
2. **Never back to a private person:** `Consumer` for an account that is `Business` (or has no acceptance) is `409 BusinessToConsumerRefused`: "A business account becomes a private person's only through the operator of the platform." Invited and seeded accounts are therefore business customers, as the issue wants: they act for a business customer.
3. **The versions of the target:** both for a business, the CLA for a private person; otherwise `409 AgreementVersionsOutdated`.
4. **The path:** `SwitchToBusiness` when a `Consumer` account becomes `Business`, `SignIn` otherwise. `AgeConfirmed` is not read here: the age was asked at the sign-up.

#### 7. Tests of the server

- **Backend.CosmosDb:**
  - creation of a private person (no DPA version, `SignedUpAs`, `AgeConfirmed`);
  - an old entry read as `Business`;
  - `Account.SignedUpAs`;
  - idempotency with the capacity;
  - the switch to business (a new notice);
  - the refusal of business to private, also under a concurrent switch;
  - serialization of the new members.
- **Api.Functions:**
  - `SignUpIncomplete` for a missing answer, an unknown value and a missing or false age, on both creating routes, before the versions;
  - a private person with only the CLA;
  - the accept route's capacity, the switch, the refusal and the `404`;
  - the options (`PrivacyPolicyUrl`);
  - the OpenAPI tables (the renamed schema, the new codes).

#### 8. Documentation of the server

- `docs/Platform/Storyteller/access.md`, the section "Agreements": the answer and the age, the consumer's record without the DPA, the computed `SignedUpAs`, the switch and its refusal, `Legal:PrivacyPolicyUrl`, the error rows.
- `authentication.md` (the Keycloak registration body).
- The Deployment README, the cookbook (8.3) and the runbook (the privacy URL).
- The Storyteller line of `CLAUDE.md`.

### Phase 2: The SDKs

#### 9. Regeneration

Export the document again, run NSwag 14.6.3 and `npm run generate`, and replace the snapshot. The TypeScript SDK's README section "Agreements" follows. Add `isSignUpIncomplete` and `isBusinessToConsumerRefused` next to `isAgreementVersionsOutdated`.

### Phase 3: The clients

#### 10. The wizard

The wording follows the issue and CLA 1, 2 and 16. It lives in `utils/onboarding.ts` and `utils/agreements.ts`.

- **The question.** In the organization step, above both ways to end, a required radio group:
  - "How do you sign up?"
  - **As a business**: a company, a sole trader, or for my employer.
  - **As a private person**: for myself, outside any business.
  - Help text: "Sole traders count as a business."
- **The age.** A required checkbox: "I am at least 18 years old."
- **Holding both ways to end.** Neither "Create and continue" nor "Continue with the exhibition only" sends anything until both are answered. Each shows a field error ("Choose how you sign up.", "Confirm that you are at least 18.") and moves the focus to the first one that is missing.
- **The line follows the answer:**
  - no answer yet: "By creating an organization or joining the exhibition, you agree to the Customer License Agreement.";
  - a business: "… the Customer License Agreement and the Data Processing Agreement.";
  - a private person: "… the Customer License Agreement. The Privacy Policy says how we handle your personal data.", with a link to the Privacy Policy when the API names one.
- **What is sent.** `useOnboardingEnd` sends `SignedUpAs` and `AgeConfirmed: true` with `createAccount` and `joinExhibition`. For a private person, it sends no DPA version.
- **Errors.** A `SignUpIncomplete` from the API shows its message in the step, without touching the form.
- **Deployments without agreements.** A deployment that asks for no agreements shows neither the question nor the age.

#### 11. The dialog, the session and the Account page

- `hasAccepted` and `versionsOf` take the account's capacity: a private person needs only the CLA.
- The dialog for a private person lists the CLA, and the Privacy Policy as a link only. It sends `SignedUpAs` of the account.
- The Account page:
  - The card "Agreements" says how the account signed up: "as a business" or "as a private person". It also says this for each acceptance.
  - A private person gets **Switch to business**. It opens a confirmation that names the DPA with its version and link. Its button, "Sign up as a business", sends `SignedUpAs: Business` with both versions. It handles `AgreementVersionsOutdated` as the dialog does.
  - A business account reads: "To change to a private person, ask the operator of the platform."
- The mock models all of this:
  - `PrivacyPolicyUrl`;
  - the seeded accounts as `Business`;
  - the checks and codes of §§ 4 and 6;
  - the storage key `…:5`.
- Tests:
  - unit tests of both answers, the missing answer and the missing age (wizard and `useOnboardingEnd`), the consumer dialog, the switch and its refusal;
  - e2e: a private person's sign-up, and the switch on the Account page;
  - visual: the baselines of the organization step change and are updated in Docker; no other screen changes.

#### 12. UI automation

- `OnboardingPage` gets the question and the age, and its line constants for both answers.
- The onboarding cases (ACC-SGN-06 to 13, all `[MockOnly]`) answer as a business, the case they had before.
- No new `[TestCase]`.

#### 13. `sform account register`

When the deployment asks for agreements, after the terminal check:

1. A select: "How do you sign up?", with "As a business (a company, a sole trader, or for my employer)" and "As a private person (for myself, outside any business)".
2. A confirmation: "Are you at least 18 years old?". A no ends with "You must be at least 18 to sign up." and exit `40` (aborted).
3. The line that follows the answer.
4. The versions that fit the answer, sent with `SignedUpAs` and `AgeConfirmed`.

The unit tests, the terminal script of SGN-OUT-04 (it answers as a business) and its step text follow. No new option.

#### 14. Documentation of the clients

`docs/42for.net/platform/admin-ui.md` (the question, the age, the line, the switch), `docs/42for.net/cli/sform.md`, the admin UI README, and the automation docs.

## Decisions

- **The capacity is on every acceptance, and the account's is the latest.** It changes only one way (to business) through the product, and the history keeps every step with its versions.
- **Old entries are business acceptances.** They accepted the DPA, and nobody was asked otherwise.
- **Invited and seeded accounts are business customers.** The dialog doesn't ask them: they act for a business customer (issue § 6).
- **A missing answer is `400 SignUpIncomplete`, outdated versions stay `409`.** The answer is input the client must collect. Outdated versions are a state that changed under the client.
- **The age is recorded where it was asked:** at the sign-up. The dialog and the switch don't ask it again.
- **The Privacy Policy is linked, not accepted.** It is information, so it has a URL but no version in the record.

## Phases and commits

1. `docs(platform): plan the business or private person at sign-up (424-357)`
2. `fix(platform): record whether an account signs up as a business or as a private person (424-357)`: phase 1.
3. `chore(platform): regenerate the SDKs for the business or private person (424-357)`: phase 2.
4. `fix(platform): ask whether a person signs up as a business or as a private person (424-357)`: phase 3, possibly split into the admin UI and sform.
5. `docs(platform): review the business or private person at sign-up (424-357)`: one review per phase.

## Out of scope

- Paid plans for consumers: VAT, the information before paying, the confirmation email and the withdrawal button (with the Stripe checkout).
- A route for an operator to change a business account into a private person's.
- Asking existing accounts whether they are businesses.
