# Phase 1 of the Business or Private Person at Sign-up

Linear: [424-357](https://linear.app/424fun/issue/424-357/ask-in-the-onboarding-wizard-whether-a-person-signs-up-as-a-business).

## Overview

This review covers phase 1 of [the spec](../2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md), the server (sections 1 to 8), on top of the record of 424-279.

- Every acceptance records the capacity in which it was accepted (`SignedUpAs`: `Business` or `Consumer`) and, at a sign-up, `AgeConfirmed`. A private person's acceptance has no DPA version, and `Account.SignedUpAs` is the capacity of the latest acceptance.
- Creating an account needs the answer and the age (`400 SignUpIncomplete`), then the current versions of that capacity.
- The acceptance of an existing account keeps the account's capacity, switches a private person to business, and never goes back (`409 BusinessToConsumerRefused`).
- `Legal:PrivacyPolicyUrl` names the privacy policy for private persons.

## What Was Done

### 1. The answer and the age on the record

- `Abstractions.Access/src/Model/AgreementSignUps.cs` holds the string constants `Business` and `Consumer`.
- `AgreementAcceptance`: `DataProcessingVersion` is `string?` and no longer required. `SignedUpAs` is required, and `AgeConfirmed` is `bool?`.
- `Account.SignedUpAs` is computed by `ToAccount` from the last mapped entry.
- The entity has the two new members. `AgreementAcceptancePaths.SwitchToBusiness` is added.
- `ToAgreements` reads an old entry (without `SignedUpAs`, with a DPA version) as `Business`. It leaves out an entry that is neither a business with a DPA version nor a `Consumer`.

### 2. The service

- `CreateAccountAsync` stores the new members.
- `AcceptAgreementsAsync` checks the refusal to go back to a private person before the idempotency check, on the account it replaces (with its ETag), so a retry after a `412` re-reads and refuses. **Deviation:** checking idempotency first would let a `Consumer` request on an account that is now a business succeed silently, when it matches an old `Consumer` entry.
- Idempotency compares the CLA, the DPA (both `null` for a private person) and `SignedUpAs`.
- Notices keep `SignedUpAs`, and their DPA version is optional. `AgreementNoticeEntity.IdOf` hashes `""` for a private person; a business notice's hash is unchanged, which a test checks.
- After the review, both methods refuse with an `ArgumentException`, before any write, an acceptance whose capacity and DPA version don't fit: a business without a DPA version, or a private person with one. The API never builds either. `AccountAgreementsGuardTests` checks this without a database.

### 3. Settings

- `Legal:PrivacyPolicyUrl` is optional, checked like the other URLs, and allowed only with the four. `CurrentAgreements.PrivacyPolicyUrl` is `null` when it is blank.
- `local.settings.json` and `prod.bicepparam` set `https://42for.software/legal/privacy-policy`.
- Bicep has `legalPrivacyPolicyUrl`, written as `Legal__PrivacyPolicyUrl` only with the four; the `fail()` check of `main.bicep` refuses it without them.

### 4. The checks

`Api.Functions/src/Agreements/AgreementSignUpCheck.cs`, renamed from `AgreementVersionsCheck`:

- `SignUp(options, request, path)` checks the answer and the age first (`400 SignUpIncomplete`, the spec's message), then the versions of that capacity (`409 AgreementVersionsOutdated`). A private person gets no DPA version and no DPA date.
- `Accept(options, account, request)` implements section 6.
- **Deviation:** for a private person, the outdated versions message names only the Customer License Agreement.

### 5. The models and routes

- `V1/Models/AgreementAcceptanceRequest.cs`, renamed from `AgreementVersions`, has four optional members. `AccountCreate` gets `SignedUpAs` and `AgeConfirmed`.
- `ErrorCodes.SignUpIncomplete` (400) and `ErrorCodes.BusinessToConsumerRefused` (409) are new.
- The existing orders stay:
  - an existing account still gets its bodyless `400` first;
  - the join checks only when it creates the account;
  - the check stays outside the catch of `EnsureAccountAsync`.
- The OpenAPI descriptions name the new codes. The `400` of `PostAccount` stays without a body.
- **Deviation:** the body messages say "acceptance of the agreements" rather than "versions of the agreements".

### 6. `POST v1/access/account/agreements`

The order is:

1. the existing refusals: an actor, a deployment without agreements, a missing or broken body;
2. the account, `404` when it doesn't exist;
3. the capacity: the body's, else the account's, else `Business`;
4. a `Consumer` request for an account that is not a private person: `409 BusinessToConsumerRefused`;
5. the versions of that capacity;
6. the path: `SwitchToBusiness` when a private person accepts as a business, `SignIn` otherwise.

`AgeConfirmed` is not read here.

**Deviation:** an unknown `SignedUpAs`, such as `"business"`, is `400 SignUpIncomplete` with its own message. A capacity stored by a newer API is kept as written, and treated as `Business` everywhere but the `Consumer` checks.

### 7. Tests

- Cosmos DB:
  - creation of a private person;
  - an old entry read as `Business`, and `Account.SignedUpAs`;
  - idempotency by capacity;
  - the switch, with a new notice;
  - the refusal to go back, also after a concurrent switch;
  - serialization of the new members.
- API, in Debug and Release:
  - `SignUpIncomplete` for a missing or unknown answer and a missing or false age, on both creating routes and before the versions;
  - a private person with the CLA only;
  - the capacity rules of the accept route;
  - `PrivacyPolicyUrl`;
  - the OpenAPI tables.

### 8. Documentation

- `access.md` (section Agreements and the error table), `authentication.md`, the Deployment README, the cookbook (8.3), the runbook, and the Storyteller line of `CLAUDE.md`.
- **Beyond the spec:**
  - `development.md`: a privacy URL without the four stops the API at its start.
  - The runbook's notes for this release: publish the privacy page first, and ship the clients with the API (older clients get `400 SignUpIncomplete`). It also warns that a rollback drops `SignedUpAs` and a private person's entries.

## Review

An independent reviewer read the whole change. For the server it found no defect in the rules and orders. Its findings for this phase:

1. **Nit, fixed:** the service stored any combination of capacity and DPA version. It now refuses one that doesn't fit (section 2).
2. **Nit, fixed:** two docs said the dialog sends "the account's `SignedUpAs`"; they now say its capacity, `Business` without an acceptance.

## Validation

- `dotnet test --project src/Platform/Storyteller/Api.Functions/test`: Debug 4487/4487; Release 4486 passed and 1 skipped (the existing Debug-only test).
- `Backend.Core/test` 1693/1693, `DbCreator/test` 220/220.
- Cosmos DB with `STORYTELLER_TESTS_USE_CONTAINER=true` (vNext):
  - `AccountAgreementsTests` with `AccountAgreementsSerializationTests`: 38/38;
  - `CosmosAccessServiceTests`, `EntityOrganizationTests` and `AccessAuditCoreRecordTests`: 121/121.
- After the review:
  - `AccountAgreementsGuardTests` with `AccountAgreementsSerializationTests` (no database): 18/18.
  - The Cosmos classes were not run again. The guard throws before any database call, and the tests' acceptances fit their capacity.
- `az bicep build` of both entry points and `build-params` of both parameter files: passed.
