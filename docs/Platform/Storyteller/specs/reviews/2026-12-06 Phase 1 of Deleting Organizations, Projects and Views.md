# Phase 1 of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

Phase 1 (§1 to §12) of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md): the models, settings and error codes, the tombstones and the deletion jobs in `core/access`, the Cosmos DB deletion service and state reader, the refusals and filters of deleted targets in the existing services, DbCreator and the buffered writers, the purge worker, the name release, the deletion of key-encryption keys and the instance of a project in its key names, and the archive delete by prefix. Commits `3407dfe85` (the phase) and the review fixes after it. The suites pass: `Backend.Core/test` 1776, `Api.Functions/test` 4296 (Debug; Release 4295 with the one test that skips itself in Release), `Backend.CosmosDb/test` all 1073 in six chunks on the classic emulator and the `Deleting` namespace (83) again after the fixes, `DbCreator/test` 228, `DbCreator/testint` 41 (one bulk test fails on the classic emulator with or without this phase and passes on vNext), `Access.Certificates/testint` 105, `KeyValues.Azure.KeyVault/test` 12 and `/testint` 21, the new `Backend.AzureStorage/testint` 10, `Access.Federation/test` 532, `Access.AzureAd/test` 141, `Access.Keycloak/test` 138, `Access.AuthKit/test` 242, `Mcp/test` 809, `Cli/test` 2578.

## What Was Done

### 1. Models

- `Abstractions.Annotations/src/Model/Deletion.cs` holds every type of §1 (in `Abstractions.Annotations`, as the spec's review asked, so `View` can use `DeletionNotice`). `DeletionReport` got `Notes` (**deviation**: the report needs a place for the operator note of a Managed HSM binding, §8).
- `AccessPoint.Deletion`, `View.Deletion`; six new `AccessAuditAction`s and `AccessAuditTargetKind.View` with `AccessAuditTarget.View(name)`; the eight error codes.
- `TargetDeletedException` (with `WithoutActor()` for machines) maps to 404, or 409 with `AsConflict`. **Deviation**: `Details` is an API record, `DeletedTargetDetails`, with the notice's fields, because `DeletionNotice.DeletedBy` is required and the machine variant leaves it out.

### 2. Settings

- `DeletionOptions` (`Deletion:RetentionDays` 14 in 0–365, `Deletion:MaxRequestUnitsPerSecond` 200 in 1–10000) registered by `AddDeletionOptions` with `ValidateOnStart`, which `AddCosmosDbAnnotations` calls; `DeletionTiming` holds the fixed times (settle 2 min, slice 4 min, lease 5 min, receipt 14 days, name release 6 min) and a few more (checkpoint 10 s, state cache 60 s, preview cache 3 min, protection retry one day).

### 3. and 4. Tombstones and jobs

- `AccessPointEntity`: `Deletion`, `DeletedViews`, `CreatedAt`, `Instance` and `ttl`; `DeletionEntity` (`del.{id}`) with every field of §4, in `CoreTypes` of `EntityOrganizationTests`.
- Every change is one batch of partition `access`; a failed batch is classified per operation (`412`/`404` on the job: the race was lost; on a point: read again and retry, three attempts). The role is decided again in every attempt on the point maps, and the organization's point joins the batch when its Owner acts on a project.
- `DeletedAccessPoints` and `CosmosDeletionStateReader` give one definition of "deleted" (own stamp, organization's stamp, stub) to every reader and writer.

### 5. The service

- `CosmosDeletionService` (four partial files): delete, restore, purge request, the reads and the previews.
- **Deviations**: a non-owner creating a project in a deleted organization keeps today's `403 AccessDenied` (the spec's "409 AccessPointExists" mislabelled today's answer; the same answer for deleted and active organizations keeps D5), and "409 OrganizationDeleted for a new organization of its name" cannot be told apart from a new project in it, so an Owner always gets `404 OrganizationDeleted`. `GetViewDeletionAsync` takes no caller (the view routes check the project's Administrator first). `IDeletionProtection` applies to organizations and projects only (the exhibition has no view).
- Previews count active annotations, configurations, public pairs and secrets, machines, views (registered, discovered and `default`), distinct members and pending invitations, with organization-scoped queries; they are cached for 3 minutes by target and identity.

### 6. Refusals and filters

- `CosmosAccessService` lists leave out deleted targets; `GetMembersAsync`, `UpdateAccessPointAsync`, `UpdateMembershipAsync`, machine create and reset refuse after their role decision. The three whole-document writers refuse deleted points, and `CosmosKeyValuePolicyStore.SetAsync` retries a `412` that is not a version change.
- Invitations, views (`includeDeleted`, `409 ViewDeleted`), the organization catalog, the policy list, the key/value maintenance (fresh re-checks before every key and policy write), the buffered usage and binding reads (dropped by the time of their first record), the transfer worker, the federated exchange and the certificate renewal (a new `CertificateRenewalOutcome.Refused` answers 401) follow §6.
- DbCreator refuses deleted targets before any write, also as a dry run, and its base seeding skips them; the points it creates get `CreatedAt` and `Instance`.

### 7. The worker

- `DeletionWorker` (five partial files), registered in `AddCosmosDbAnnotations`, and `Api.Functions/src/Timers/DeletionTimer.cs` (every minute, a 4-minute slice). `ExhibitionDeletionProtection` protects the exhibition's organization and project.
- The stages of §7 per kind, with the shape filter of access-audit records, the dotted-sibling filter (`DottedSiblings`, now shared by the previews, the view lookup and discovery), pages of at most 500, batches of at most 100, the item-by-item fallback for 404, 429 retries with `RetryAfter` and the pacer.
- **Deviations**: a view job also waits for its project's job; a protected job that already started becomes `Failed`; superseding descendants re-queries the open jobs (idempotent) instead of a cursor; a machine delete is paced at an estimated 20 RU (the access service reports no charge); job saves are single-operation batches; a lost ETag stops the whole run. A crashed run is told from a clean stop by `NextAttemptAt` against `LeaseUntil`.

### 8. The name release

- The stub keeps the identity (`CreatedAt`, `Instance`) and lives 6 minutes; an organization with a Managed HSM binding keeps its stub without a `ttl` until the binding is gone, with a note in the report.

### 9. Keys

- `KeyValueScope(Organization, Project, Instance)` has no default; `IKeyValuePolicyStore.GetScopeAsync` and `ListAsync` provide the instance, and every scope is built through them. `GetKeyName` hashes the instance when set.
- `KeyVaultKeyProvider` implements `IKeyEncryptionKeyEraser` (recorded and derived names, deduplicated, never BYOK, `_ensuredKeys` evicted) and maps a `409` on create to `ConflictException`. Lowkey Vault answers that `409` for a soft-deleted name, which the tests confirm.

### 10. The access audit

- `CosmosAccessAuditLog` reads records from the organization's (and the project's) `CreatedAt` on. A new point's `CreatedAt` is the time of its own `AccessPointCreated` record.

### 11. Archives

- `IViewArchiveStorage.DeleteByPrefixAsync`, `ViewTransferNames.GetArchivePrefix`; the Azure implementation uses `GetBlobsAsync(new GetBlobsOptions { Prefix })` (Azure.Storage.Blobs 12.30).

### 12. Tests

- New `Backend.Core/test/Deleting`, `Backend.CosmosDb/test/Deleting` (service, reads, names, refusals, background writers, project, view and organization purges, rules, resume), `DbCreator/testint/DeletedTargetSeedTests`, `Access.Certificates/testint/DeletedTargetMachineTests`, `KeyValues.Azure.KeyVault/testint/KeyVaultKeyEraserTests` and `KeyVaultInstanceKeyTests`, and the new project `Backend.AzureStorage/testint` (Azurite pinned by digest).
- The provider suites already prove the delete of each client-credentials registration; the purge level is covered by a recording identity provider in `Backend.CosmosDb/test` and through the real router in `Access.Certificates/testint`.

## Review

An adversarial review with four lenses (isolation, purge, state machine, conformance) and a skeptic per finding confirmed seven defects; all are fixed with a test:

1. Previews, the view lookup and discovery counted the data of a legacy dotted sibling project (the purge skips it): they share the purge's sibling filter now.
2. The state cache key could be poisoned by a dotted organization route value: a dotted organization reads as missing and is not cached.
3. The stub's `409` told anyone that a project was purged recently, before the name was validated: the name check runs first.
4. The accounts stage paced once per page: it paces after every account it changes.
5. (with 1) the view lookup of the deletion.
6. The certificate renewal answered 404 for a machine of a deleted target: it answers 401.
7. A key/value maintenance run could create a key for a project purged during the run: a missing project point stops it.

Five claims were rejected after verification (the exhibition join is Phase 2; the report's request charge and the error text in `LastError` are as specified). The seeded key/value items of the new purge tests now carry `ProjectName`, as real items do, so the usage snapshot test does not depend on the order of the classes.
