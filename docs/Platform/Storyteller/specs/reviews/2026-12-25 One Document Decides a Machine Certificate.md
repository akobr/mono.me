# One Document Decides a Machine Certificate

Linear: [424-437](https://linear.app/424fun/issue/424-437/arch-certificate-renewal-updates-machineaccessentity-only-and-never).

## Overview

This review covers the whole of [the spec](../2026-12-25%20One%20Document%20Decides%20a%20Machine%20Certificate.md), delivered in one pull request. A machine's certificate had two documents: the machine document, which a renewal wrote, and an `mcert.` record, which the sign-in read. A renewed certificate was therefore refused with `401`, and the old one worked on past its overlap. Now the machine document is the only one: create, renewal and delete write it, and the sign-in reads it on every request, without a cache. A renewal is recorded in the access audit.

## What Was Done

### 1. The machine document decides

As planned. `IClientCertificateStore` has one member, `GetByMachineAccessIdAsync`. `CosmosClientCertificateStore` point-reads the machine document, and `AccessMappings.ToCertificateRecord` maps it, with `null` for a machine without a thumbprint, for a kind that issues no certificate and for a machine on a shared certificate. `CertificateRecord.SerialNumber`, `NotBefore` and `NotAfter` are nullable. `ClientCertificateValidator` keeps its rules; only the text of one log message changed.

### 2. Issuing only issues

As planned. `CertificateMachineAccessService` takes the authority and the options, and stores nothing. `MachineAccess.CertificateNotBefore` and `CertificateSerialNumber` carry the two values to `CosmosAccessService.CreateMachineAccessAsync` and are left out of JSON by both serializers; the exported OpenAPI document does not contain them.

### 3. The delete is the revocation

As planned. `PolicyAwareMachineAccessService.DeleteMachineAccessAsync(MachineAccess, …)` goes by the kind of the machine: nothing to remove for `Certificate`, the API key's hash for `ApiKey` and `CertificateAndApiKey`. A failed cleanup of the hash reaches the caller, and the machine stays listed. The reset's message for a `Certificate` machine now ends in "deleting the machine revokes its certificate.", also in the admin UI's mock.

### 4. The renewal is recorded and survives a concurrent write

As planned, in `CosmosCertificateRenewalService`: the replace with `IfMatchEtag` and the record `MachineCertificateRenewed` are one batch, at most three attempts, one issued certificate across them. The audited value is `{CertificateThumbprint, CertificateNotAfter}` (the spec said `NotAfter`; this is the name the API gives it on the machine). `CertificatesHttp` passes the caller and now declares `409`, which a renewal answers when the machine changed during all three attempts.

**Beyond the spec**, from the review of the branch:

- **A renewal waits for the end of the overlap.** A machine document has room for one previous certificate. A certificate that lives less than about 37 days (the window of 30 and the overlap of 7) is in its window again during the overlap, so a daily renewal would have replaced the previous certificate before its overlap ended (after a day when it lives 31 days or less) and refused the instances that still held it. The old code hid this, because a renewed certificate never signed in. The second renewal now answers `NotInRenewalWindow` and names when the overlap ends.
- **The overlap takes at most a third of the new certificate's life**, so a certificate that lives shorter than the overlap can still renew. Half would have met a renewal that runs every half life exactly at the end of the overlap, and its next run is the expiry. With the default settings, only lifetimes under 21 days have a shorter overlap.
- **The read after the third failed attempt decides**, so a renewal that lost to another one answers `AlreadyRenewed` and not `409`.

### 5. Old records

As planned: nothing reads or writes `mcert.` records, the machine list leaves them out by `CosmosClientCertificateStore.RetiredRecordIdPrefix`, and their `ttl` removes them. There is no migration.

One case the spec does not name: the old delete revoked the `mcert.` record first, so a `Certificate` machine whose delete then failed and was never repeated is still listed, and its certificate signs in again. Production cannot have one, because it accepts no client certificates and `main.bicep` never enabled the two kinds. Elsewhere, repeating the delete of such a machine ends it. For the same reason nothing handles a certificate of a week or less that the old code renewed shortly before the upgrade: its stored overlap has no such limit, so it may have to be replaced by a new machine.

### 6. `InMemoryClientCertificateStore` is gone

As planned, with its registration in `AddCertificateMachineAccess`.

### 7. Contract and clients

- Both SDKs are regenerated from the new `open.api.v0.10.78.json`: the new action and the `409`.
- **Beyond the spec:** the document also has `GET v1/health/build`, which came to the API with 424-395 without a regeneration of the SDKs. Both SDKs therefore get its client, `IHealthApiClient` is registered with the others in `ServicesCollectionExtensions`, and `getHealthMock` is exported from the TypeScript SDK's mocks.
- The admin UI names the action "Machine certificate renewed".
- The documentation: `authentication.md`, `access-audit.md`, `key-values.md`, and on the public site the list of the audit's content (`admin-ui.md`) and the eighth client (`csharp-sdk.md`).

**For clients:** the audit's `action` is an enum in both SDKs. A client built with an older SDK that parses enums strictly cannot read a page of the audit with the new action.

## Checks

- The regression test, `RenewedCertificateTests.Renew_BothCertificatesSignIn_WithWhatTheMachineHas` (created, renewed and validated through the real services), fails on `e7634ec03` for both certificate kinds and passes now.
- Run in full before the changes of the branch's review: `Backend.CosmosDb/test` 1049 passed and 6 skipped (they need the classic emulator), `Access.Certificates/testint` 109, `DbCreator/testint` 36, `Api.Functions/test` 4642 passed and 1 skipped in Release and 4643 passed in Debug, `Backend.Core/test` 1697, `Access.Certificates/test` 134, `Mcp/test` 809, `DbCreator/test` 221, `Cli/test` 2741; the TypeScript SDK 514 passed and 1 skipped; of the admin UI, the access and audit tests (211), the type check and the lint.
- Run again after them: the renewal tests of both Cosmos DB suites, with the machine reset tests.
- Not run: the classic Cosmos DB emulator, the admin UI's full and end-to-end suites, and a request with a client certificate through Azure (424-461).

## Review of the branch

Four reviewers (security, concurrency and the audit, contracts and tests, documentation), then one verifier for each that tried to refute the findings; two more read the fixes. Fixed: the overlap that a second renewal ended early, the limit of the overlap (first half, then a third of the new life), the `409` after a lost last attempt, the audit's field names and the `401` of a replaced certificate in the docs, the C# SDK's public page, a comment of the shared certificate store, and the superseded OpenAPI document of the TypeScript SDK, which its README says to remove.

CodeRabbit's coding plan was read as a second opinion: it kept both documents and wrote the `mcert.` record in the renewal's batch. The spec's Alternatives say why not, and what was taken from it.

## After 424-439

[#281](https://github.com/akobr/mono.me/pull/281) was merged to `main` first (2026-12-26). It made a failed revocation fail the delete, which this change replaces: there is no revocation left. The branch was then rebased onto `main`, with the resolution in the commit "let the machine document alone decide its certificate".

- `PolicyAwareMachineAccessService.cs` and `access-audit.md` are this branch's versions. One rule of 424-439 is kept, because it does not depend on the revocation: the delete refuses a machine of an unknown kind ("Unknown credential kind: …") instead of treating it as one with an API key.
- `PolicyAwareRevocationTests` and `MachineRevocationTests` are removed, because they test `IClientCertificateStore.RevokeAsync`, which no longer exists. Their test of the unknown kind moved to `PolicyAwareDeleteTests`.
- `MachineDeleteTests` and `AnotherInstance` stay; only the comments on the certificate cache went.
- Run on the rebased tree: `Access.Certificates/test` 135 passed, `Access.Certificates/testint` 115, and the renewal, certificate store, isolation and audit tests of `Backend.CosmosDb/test` 151.
