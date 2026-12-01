# Phase 2 of the Business or Private Person at Sign-up

Linear: [424-357](https://linear.app/424fun/issue/424-357/ask-in-the-onboarding-wizard-whether-a-person-signs-up-as-a-business).

## Overview

This review covers phase 2 of [the spec](../2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md), the SDKs (section 9). Both SDKs come from one new export, `open.api.v0.10.65.json`. Against `v0.10.64`, the only changes are those of this phase, plus descriptions. The TypeScript SDK names the two new errors.

## What Was Done

### 9. Regeneration

- **The export:** `info.version` 0.10.65.44797. The file is added to `Sdk.NSwag/`, where the older snapshots stay, and replaces `open.api.v0.10.64.json` in `sdk.typescript/`. Against `v0.10.64`:
  - `AgreementVersions` is renamed `AgreementAcceptanceRequest`, and `SignedUpAs` and `AgeConfirmed` are added;
  - `AccountCreate` gets `SignedUpAs` and `AgeConfirmed`;
  - `AgreementAcceptance` gets a required `SignedUpAs` and an optional `AgeConfirmed`, and its `DataProcessingVersion` is no longer required;
  - `Account` gets `SignedUpAs`, and `CurrentAgreements` gets `PrivacyPolicyUrl`;
  - descriptions name the new codes;
  - no route or status changes.
- **NSwag 14.6.3:** the diff of `ApiSdk.g.cs` is +62/−38, with the header unchanged:
  - `AcceptAgreementsAsync(AgreementAcceptanceRequest body, …)` and `JoinExhibitionAsync(AgreementAcceptanceRequest body = null, …)`;
  - the new members;
  - descriptions.

  The hand-written partials need nothing.
- **Orval:**
  - `generated/model/agreementAcceptanceRequest.ts` replaces `agreementVersions.ts`, and the changed models and access functions follow;
  - a second run gives no diff.
- **Helpers:** `signUpIncompleteCode` with `isSignUpIncomplete` (`400`), and `businessToConsumerRefusedCode` with `isBusinessToConsumerRefused` (`409`), in `src/lib/errors.ts`. They are exported from the package root and tested in `fetcher.test.ts` and `conditional.test.ts`.
- **`msw.test.ts`:** joins as a business and as a private person, and an acceptance as a business.
- **READMEs:** both name the new file. The TypeScript README's section "Agreements" is rewritten.

## Review

The independent reviewer found both copies of the snapshot identical, and their agreement schemas matching the API's models. No findings for this phase.

## Validation

- `OpenApiExportTests`: 29/29. NSwag: succeeded.
- `sdk.typescript/src`: typecheck and lint passed; 514 tests passed and 1 skipped; build passed.
- Tests: `Sdk.NSwag/test` 595/595, `Cli/test` 2584/2584, `Mcp/test` 809/809.

## Left for later

- The snapshot's name follows the git height: after a rebase, export it again and regenerate.
