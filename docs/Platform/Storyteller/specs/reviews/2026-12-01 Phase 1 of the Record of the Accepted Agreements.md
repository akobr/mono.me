# Phase 1 of the Record of the Accepted Agreements

Linear: [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and).

## Overview

This review covers phase 1 of [the spec](../2026-11-30%20Record%20the%20Accepted%20Versions%20of%20the%20CLA%20and%20the%20DPA.md), the record in the backend (sections 1 to 6). An account now keeps, in `Account.Agreements`, every pair of versions of the Customer License Agreement and the Data Processing Agreement it accepted, with the time and the way (`Organization`, `Exhibition` or `SignIn`). `CreateAccountAsync` stores the acceptance it is given in the same write as the account, and the new `AcceptAgreementsAsync` records the acceptance of an existing account and a notice for every organization the account owns. Accounts stored before keep reading, every writer keeps the record, and a concurrent create of the same account now answers `AccountExists` on both of its paths.

## What Was Done

### 1. `AgreementAcceptance` (Abstractions.Access)

- `Model/AgreementAcceptance.cs`: `CustomerLicenseVersion`, `DataProcessingVersion`, `AcceptedAt` and `Path`, each C# `required` and `[JsonProperty(Required = Required.Always)]`, so the OpenAPI document lists them as required.
- `Model/AgreementAcceptancePaths.cs`: the constants `Organization`, `Exhibition` and `SignIn`. The path is a string, as planned.
- `Account.Agreements`: `IReadOnlyList<AgreementAcceptance>`, default `[]`, not required, oldest first.

### 2. The stored record (Backend.CosmosDb)

- `AccountEntity.Agreements`: `List<AgreementAcceptanceEntity>?`, not required; `AgreementAcceptanceEntity` has four nullable members.
- `AccessMappings.ToAccount` maps the list, `null` as `[]`. **Deviation:** it leaves out an entry that lacks any of the four members, not only one without both versions. `AgreementAcceptance` requires all four, and the idempotency check of § 4 runs on the mapped account, so what a client sees and what the check counts are the same entries.
- `AccessMappings.ToEntity(Account)` is removed; a search of the repository found no caller.

### 3. Creating an account with its acceptance

- Backend.Core `Accessing/Model/AgreementAcceptanceCreate.cs` (the versions, the path and the two optional `DateOnly` dates) and `AccountCreate.Agreement` (default `null`).
- `CosmosAccessService` takes a trailing `TimeProvider? timeProvider = null`. `CreateAccountAsync` stores `Agreements = [entry]` with `AcceptedAt` from the clock, in the single write or in the batch of the access points as before: the batch keeps its five operations.

### 4. `AcceptAgreementsAsync`

- `IAccessService.AcceptAgreementsAsync(accountId, acceptance, caller)` with a default body that throws `NotSupportedException`, so the test doubles compile unchanged.
- `CosmosAccessService`: reads the account with its ETag (`NotFoundException` when missing); returns it without a write when one entry already has both versions; writes the notices; then replaces the account with `IfMatch`, and after a `412` starts again once before `ConflictException(Conflict)`.
- **Deviation:** the replace is a one-operation transactional batch, as `UpdateAccessPointAsync` does, rather than `ReplaceItemAsync`, so the test interceptors see it and can fail it.
- `caller` is kept in the signature but not read: the spec stores no actor and no audit record.

### 5. Notices to the Owners

- `Entities/Access/AgreementNoticeEntity.cs` in container `core`, partition `access`. `IdOf` builds `agn.{organization}.{hex SHA-256 of accountId, "\n", cla, "\n", dpa}`, so two pairs of versions that concatenate the same stay apart and any account id makes a valid Cosmos id.
- One notice per key of the access map without a dot whose role is `Owner`, created with `CreateItemAsync`; a `409` keeps the first notice. The dates are stored as `yyyy-MM-dd`.
- **Deviation:** every member except the two dates is `required` (the spec named only `Organization`); nothing but the tests reads notices.
- `EntityOrganizationTests.CoreTypes` and `InterceptedBatch.IdOf` know the new type; the comment of `CoreTypes` says that a notice names its organization only as data.

### 6. Tests

- `Backend.CosmosDb/test/AccountAgreementsTests.cs` (17, emulator): creation with and without an organization (time and path, the batch unchanged), no member written without an acceptance, an old document read with `[]` and its role checks, the record kept by grants, role changes, removals, a second project, a second organization and the exhibition join, the first acceptance and an appended one, idempotency (ETag unchanged, no notice), one notice per owned organization and none for an Administrator or a project's Owner, the first notice kept after a failed replace, the retry after a concurrent change (`ReplaceInterceptor`), a conflict after two, and a missing account.
- `AccountAgreementsSerializationTests.cs` (8, no database): old documents through both serializers, nulls not written, a Newtonsoft write read by System.Text.Json, entries of another version, the notice id, and (added after the review) DbCreator's Newtonsoft read-then-write keeping the record whole.

### Concurrent creates (found by the review)

The single write of `CreateAccountAsync` had no catch: a double submit of `{}` answered `500`. A `409` of Cosmos now becomes `ConflictException(AccountExists)`. In the batch path, an access point that already exists while a new account is created makes the service read the account again, and an account that exists by then is `AccountExists`, not `AccessPointExists`. `CosmosAccessServiceTests.CreateAccount_ConcurrentCreateOfTheSameCaller_ThrowsAccountExists` covers the three cases (no organization, the same project, another organization); the first two fail without the fix.

## Review

Three reviewers read phases 1 and 2 (storage, the HTTP contract, completeness against the spec). For this phase:

1. **Should fix, fixed:** a concurrent create without an organization answered `500` (above).
2. **Nit, documented:** an API or a `2sInitDb` older than this change drops `Agreements` when it rewrites an account. The runbook now says to roll forward (`runbook-azure-production.md`, "Roll forward, not back"). An immutable document per acceptance, from which the record could be rebuilt, is left for later.
3. **Nit, fixed:** no test covered DbCreator's Newtonsoft round trip of an account; one was added.

## Validation

- `dotnet build` of Backend.CosmosDb, Backend.Core/test, Api.Functions/test, DbCreator/test, DbCreator/testint, Access.Certificates/testint, Access.Federation/test and Backend.CosmosDb/test: 0 errors.
- `dotnet test --project src/Platform/Storyteller/Backend.Core/test`: 1693/1693.
- With `STORYTELLER_TESTS_USE_CONTAINER=true` (vNext), by class: `AccountAgreementsTests` 17/17, `CosmosAccessServiceTests` 59/59, `AccessAuditCoreRecordTests` with `CosmosInvitationServiceTests` 54/54, `AccessIsolationTests` with `CosmosAccessAuditLogTests` 55/55, the serialization and entity tests 50/50; after the fix `CosmosAccessServiceTests` with `AccountAgreementsTests` 79/79; `AccountAgreementsSerializationTests` 8/8.
- `DbCreator/test` 220/220, `Access.Federation/test` 530/530.

## Left for later

- An immutable document per acceptance, against the loss on a rollback.
- `AccessMappings.ToEntity(AccessPoint)` is unused too; it stays, outside this change.
