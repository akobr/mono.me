# Select Only Machine Documents in the Machine List

## Overview

This review covers the whole of [the spec](../2026-12-06%20Select%20Only%20Machine%20Documents%20in%20the%20Machine%20List.md) (Linear [424-115](https://linear.app/424fun/issue/424-115/certificate-records-may-show-up-as-extra-rows-in-the-machine-list)), delivered in one phase. The issue was reproduced against the emulator: with the original `SELECT * FROM ma`, the machine list of a project with four machines returned twelve rows. The prefix exclusion that 424-263 added had already removed those rows, but it still listed any document of a kind it did not know. The list now selects the documents that have an `ObjectId`, which every machine document has and no other document of the partition does. New tests cover the issue's scenario through the real services, a document of an unknown kind, the partial machine of a failed creation, and the refusal of the other documents' ids on every route of one machine. The docs describe the new query. A defect found on the way (a renewed machine certificate is refused) is left for a follow-up.

## What Was Done

### 1. Select machine documents by `ObjectId`

`Backend.CosmosDb/src/Accessing/CosmosAccessService.cs`, `GetMachineAccessesAsync`:

```csharp
var query = new QueryDefinition($"SELECT * FROM ma WHERE IS_DEFINED(ma.{nameof(MachineAccessEntity.ObjectId)})");
```

The comment above it names the three other kinds of document in the partition and says why the list selects by `ObjectId` instead of leaving out prefixes. The parameters `@audit`, `@certificate` and `@shared` are gone.

- `CosmosSharedCertificateStore.IdPrefix` is `private` again. 424-263 had made it `internal` only for the exclusion, and nothing outside the store uses it now. Not in the spec.
- `FindMachinesUsingIssuerAsync`, the point reads, reset, delete, renewal and the patches are unchanged, as planned.

### 2. Tests of the point endpoints with the ids of other documents

In `Api.Functions/test`:

- New `AccessPartitionDocumentIds` (public static, `TheoryData<string> All`): an `mcert.` id with an upper-case SHA-1 thumbprint, an `scr.` id, and an `aca.` id in the shape of `AccessAuditEntity.NewId` (21 digits of time, a GUID without dashes). The three tests below share it, instead of the inline rows the spec named for `MachineAccessRulesTests`.
- `MachineAccessRulesTests.MachineIds_RefuseTheIdsOfTheOtherDocumentsOfThePartition`: `MachineIds.IsValid` is `false` for each.
- `MachineHttpTests.IdOfAnotherDocumentOfThePartition_GetResetAndDelete_AreBadRequestWithoutAnyCall`: `GetMachine`, `PutMachine` and `DeleteMachine` with a Contributor's request answer `BadRequestObjectResult` with `InvalidMachineId`. `RecordingAccess` records no call and no caller. The role lookups of Release builds go to `Roles`, not `Calls`.
- `FederationHttpTests.PutRules_InvalidMachineId_IsBadRequest` is a theory: `../other` and the three ids. It also checks that no machine was read (`get:`) and no rules were written (`rules:`).
- `MachineIds` is unchanged.

### 3. Tests of the list with every kind of document in the partition

- New `Backend.CosmosDb/test/CosmosMachineListTests` (a project of its own per test, `list-…`):
  - `GetMachineAccesses_LeavesOutADocumentOfAKindItDoesNotKnow`: a machine, and a raw document with the id `zzz.{guid}`, the partition key, a `Label` and an `AccessKey`, but no `ObjectId`. The list is the machine.
  - `GetMachineAccesses_ListsThePartialMachineOfAFailedCreation`: only the hash store's partial machine. It is listed with its `ObjectId`, `AccessKey` `***` and its scopes.
- New `Access.Certificates/testint/MachineListTests.GetMachineAccesses_WithCertificatesAndRecordsInThePartition_ListsOnlyTheMachines`, in `testorg` with a project of its own per run (`list-` and 8 hex digits): a policy that enables `ApiKey`, `Certificate` and `CertificateAndApiKey`; an `ApiKey` machine, a `Certificate` machine, a `CertificateAndApiKey` machine with its own certificate, a `CertificateAndApiKey` machine on a shared certificate, and a shared certificate issued through `SharedCertificateService`. The test checks that a raw `SELECT VALUE c.id` over the partition finds exactly the two `mcert.` ids of the two certificates, the `scr.` id of the shared certificate and five `aca.` records. It then checks that the list is exactly the four machines, each with its kind and `UsesSharedCertificate`, each with an `ObjectId` and scopes. The `scr.` prefix is a constant of the test, because the store's prefix is private (section 1).
- The existing `GetMachineAccesses_ListsNoRecordAndNoCertificateDocument` is unchanged.

#### Runs before and after

All runs on the Testcontainers emulators (`STORYTELLER_TESTS_USE_CONTAINER=true`).

| Query | `CosmosMachineListTests` (vNext) | `MachineListTests` (vNext) |
| --- | --- | --- |
| `SELECT * FROM ma` (the query the issue describes, a local revert, not committed) | not run | **failed**: 8 extra rows, the two `mcert.` records (listed as `Certificate` and `CertificateAndApiKey`, the kinds the records keep), the `scr.` certificate and the five `aca.` records (each listed as `ApiKey`, the default of the enum) |
| prefix exclusion (424-263, before this change) | **failed** `LeavesOutADocumentOfAKindItDoesNotKnow`: the list was the machine and `zzz.…`; the partial machine passed | passed |
| `IS_DEFINED(ma.ObjectId)` (this change) | passed | passed |

After the change:

- `Backend.CosmosDb/test` on vNext, every class that lists machines: `CosmosMachineListTests`, `AccessAuditOrganizationRecordTests`, `CosmosMachineAccessScopesTests`, `AccessIsolationTests` and `OrganizationQueryGuardTests`: 41 of 41 passed.
- `Access.Certificates/testint` on vNext, the whole suite: 102 of 102 passed.
- `Backend.CosmosDb/test` on the classic emulator (the query engine of the service): `CosmosMachineListTests`, `AccessAuditOrganizationRecordTests` and `CosmosMachineAccessScopesTests`: 20 of 20 passed.
- `Api.Functions/test`, `MachineHttpTests`, `MachineAccessRulesTests` and `FederationHttpTests`: 403 of 403 passed in Debug (`DEV_AUTH`) and in Release (the role checks of users on).

The full `Backend.CosmosDb/test` suite was not run locally; the pull request's `Platform.Storyteller.CosmosDb` workflow runs it.

#### The renewal remark, checked

The spec's remark that a renewal writes no certificate record was checked with a throwaway test (not committed). It created a `Certificate` machine with a 20-day lifetime (inside the 30-day renewal window), renewed it through `ICertificateRenewalService` and validated both certificates with `IClientCertificateValidator`. After the successful renewal the partition held one `mcert.` record, the old one. The validator refused the new certificate (`Certificate thumbprint mismatch for machine …`) and accepted the old one. So on Cosmos a renewed machine certificate does not authenticate, and the old certificate keeps working until it expires. This is outside this change; it is reported on the issue as a follow-up.

### 4. Docs

- `docs/Platform/Storyteller/authentication.md`, "Limits shared by every kind": the list reads every machine document of `{project}.access`. A new paragraph names the other documents of the partition, the `IS_DEFINED(ma.ObjectId)` selection, why a later kind stays out, and that the partial machine of a failed creation stays listed (with a link to `access-audit.md`). The `MachineIds` paragraph adds that the ids of the other documents match none of its forms, so get, reset, delete and the federation rules answer `400` for them before any read.
- `docs/Platform/Storyteller/access-audit.md`: the paragraph on the lists says the machine list selects the machine documents, the ones with an `ObjectId`, with a link to the section above.

### 5. Independent review

Three reviewers looked at the branch, each through one lens: the query and its data assumptions, the tests, and the docs and claims. A skeptic then checked each finding. The query and test reviews found nothing. Three findings about the docs held, all small:

- **The order of the checks.** The first version of the `MachineIds` sentence in `authentication.md` and the comment of `AccessPartitionDocumentIds` said the routes answer `400` "before they read anything". The handlers check the caller's role on the project first (`CheckUserAccessToProjectAsync`, a read of the role), and only then the id. Both now say the id check runs after the role check and before the machine is read. The message of the commit "refuse the ids of the other documents of the machines' partition" says "before any call of the access service". Read it as "before any read, reset or delete of the machine", which is what the tests check (`RecordingAccess.Calls`; the role lookups go to `Roles`).
- **The CLI command.** The rewritten list paragraph had kept "`sform machine` does the same". There is no top-level `machine` command: the list is `sform account machine`, and that sentence now says so. The same short form appears elsewhere in `authentication.md` (the examples near lines 1214-1218). It was there before this change and is left as it is. The spec also names `sform account machine list`, which does not exist either. The list is `sform account machine` with no subcommand.
- **The spec's table of writers.** Three corrections to the spec, which stays as written:
  - The spec dates `ObjectId` to the first commit of the platform (`0cda68b52`, 2024-01-29). That commit's `MachineAccess` had no `ObjectId`. It came in `15aec5dd8` (2024-03-24) as a rename of `AuthId`. `MachineAccessEntity` itself was added on 2024-04-10 (`db871cd14`), and its first version already has a `required` `ObjectId`.
  - The federation rules are written with a `ReplaceItem` under the ETag, not a patch.
  - The table leaves out the reset's patch of `AccessKey`.

  The conclusion still holds. Patches and replaces need a document that exists, so they cannot create a machine document without an `ObjectId`. The container `organizations` holds no data migrated from an older layout (`CoreDbStructureBuilder`: "the data of the layout before the shared container is not migrated"), so every machine document in it was written by a `MachineAccessEntity` with an `ObjectId`. If machine documents were ever copied in from an older layout, any without an `ObjectId` would drop out of the list.

### Not done

- The renewal defect above.
- A partition of its own for certificate records, paging of the list, and any change of the CLI or the admin UI, as planned.

## After 424-437 and the reviews of the pull request (2026-12-27)

The branch was rebased onto `main`, 502 commits later. The sections above describe it before that.

### What 424-437 changed

[#283](https://github.com/akobr/mono.me/pull/283) made the machine document the only one that decides a machine's certificate. Nothing writes or reads `mcert.` records any more, `MachineCertificateEntity` is gone, and records of older deployments stay until their `ttl` removes them. It fixed the renewal defect of section 3 too, so nothing is left to follow up there.

- **The query** is this branch's. `main` still left out the three prefixes, so a document of an unknown kind was still listed. The retired records have no `ObjectId`, so the selection leaves them out as well. `CosmosClientCertificateStore.RetiredRecordIdPrefix`, which only the exclusion used, is removed; the comment of the class says what is left of the records.
- **`MachineListTests`** no longer expects `mcert.` records, because no service writes them. The partition holds one `scr.` and five `aca.` documents next to the four machines. `AccessAuditOrganizationRecordTests.GetMachineAccesses_ListsNoRecordAndNoCertificateDocument` of `main` covers a retired record.
- **`authentication.md` and `access-audit.md`** say that only older deployments have `mcert.` records.

### The reviews

CodeRabbit had no actionable comment. The review of the Grok bot had three important points and four nits, each checked against the rebased code:

- **Nothing enforces that only machines have an `ObjectId`: taken, in another form.** `EntityOrganizationTests.OnlyAMachine_SerializesAnObjectId` fails when a stored entity other than `MachineAccessEntity` serializes an `ObjectId`. The proposal was a list of the known entity types, which would miss a new one; this test goes through every stored type of the assembly. It failed with an `ObjectId` added to `SharedCertificateEntity` (not committed). The proposed comments on the entities are left out, because the test's message says why.
- **A machine document without an `ObjectId` drops out of the list and cannot be deleted: not taken.** The client does leave out null values, but no provider returns a machine without an `ObjectId`: Storyteller's own kinds use the machine id, Entra ID and Keycloak throw without one, and WorkOS needs the application's id for the secret before the machine is returned. Such a document could not be deleted before this change either: get, reset and delete read the machine with System.Text.Json, which refuses a document without the `required` `ObjectId` (checked with a throwaway test).
- **The renewal defect needs its own issue: out of date.** 424-437 fixed it.
- **A longer project id in `MachineListTests`: not taken.** The fixture deletes the database at the start of each run, and the test creates one project.
- **`scr.` as a constant of `SharedCertificateEntity`: not taken.** The literal in the test pins the stored id: a changed prefix would lose the certificates already stored, and the test would fail.
- **The interpolated query** asked for no change.
- **A comment on the `AccessKey` of the unknown document: taken.**

### Runs on the rebased tree

- `EntityOrganizationTests`: 31 of 31 passed.
- `Api.Functions/test`, `MachineHttpTests`, `MachineAccessRulesTests` and `FederationHttpTests`: 420 of 420 passed in Debug and in Release.
- The Cosmos DB suites were built but not run locally, because Docker did not answer. The pull request's `Platform.Storyteller.CosmosDb` workflow runs them.
