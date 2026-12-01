# Phase 3 of the Record of the Accepted Agreements

Linear: [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and).

## Overview

This review covers phase 3 of [the spec](../2026-11-30%20Record%20the%20Accepted%20Versions%20of%20the%20CLA%20and%20the%20DPA.md), the SDKs (section 16). Both come from one new export, `open.api.v0.10.64.json`, whose only changes against `v0.10.58` are those of the agreements. The TypeScript SDK also gets a named helper for the new error.

## What Was Done

### 16. Regeneration

- **Export:** `OpenApiExportTests` with `STORYTELLER_OPENAPI_EXPORT` at `c4f862ff6` wrote `info.version` 0.10.64.50424. The file is in `Sdk.NSwag/` (the older ones stay) and in `sdk.typescript/`, where `open.api.v0.10.58.json` is removed. The changes against `v0.10.58`: `GetAgreements` and `AcceptAgreements` (body required), the `409` of `CreateAccount`, the join's optional body and `400`, `Account.Agreements` and the new schemas, and descriptions.
- **NSwag 14.6.3** (`Sdk.NSwag/src/ApiSdk.g.cs`, the header unchanged): `GetAgreementsAsync`, `AcceptAgreementsAsync(AgreementVersions body, …)`, `JoinExhibitionAsync(AgreementVersions body = null, …)`, `ApiException<ErrorResponse>` for the `409` of `CreateAccountAsync`, and the new models. The hand-written partials need nothing: their operations are not in the diff. A `JoinExhibitionAsync()` without a body sends JSON `null`, which the API reads as no body.
- **Orval** (`npm run generate`): `getAgreements(options?)`, `acceptAgreements(agreementVersions, options?)`, `joinExhibition(agreementVersions?, options?)`, four new models, and the header line of every generated file. A second run gives the same output, so the CI's diff check passes.
- **The error helper:** `agreementVersionsOutdatedCode` and `isAgreementVersionsOutdated(error)` in `src/lib/errors.ts`, next to `isStepUpRequired`, exported from the package root, with tests (`fetcher.test.ts`, `conditional.test.ts`); `msw.test.ts` has rows for the two new operations and a join with the versions.
- Both READMEs name the new file. **Beyond the spec:** the TypeScript SDK's README has a short section "Agreements" (the routes, the join's body, `Account.Agreements`, the helper).
- The conformance suite needs nothing: its error vectors cover configuration reads only.

## Review

The reviewer of the SDKs and `sform` found nothing to fix in this phase.

## Validation

- `nswag openapi2csclient` with the README's command: succeeded.
- `sdk.typescript/src`: `npm ci`, `npm run generate`, `npm run typecheck`, `npm run lint`, `npm test` 510 passed and 1 skipped, `npm run build`.
- `dotnet build` of `Sdk.NSwag`, `Cli`, `Mcp`: 0 errors. `dotnet test` of `Sdk.NSwag/test` 595/595, `Cli/test` 2578/2578, `Mcp/test` 809/809.

## Left for later

- The snapshot's name follows the git height: after a rebase, export it again and regenerate.
- The SDK's `package-lock.json` still names version 0.9.7, as before this change (`npm run generate` never updates it).
