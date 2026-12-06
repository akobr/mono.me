# Select Only Machine Documents in the Machine List

Linear: [424-115](https://linear.app/424fun/issue/424-115/certificate-records-may-show-up-as-extra-rows-in-the-machine-list).

Line numbers refer to the tree this plan was written against (`63ed4d860`).

## Problem

The issue (2026-10-28, found by reading the code during 424-82) says that `CosmosAccessService.GetMachineAccessesAsync` runs `SELECT * FROM ma` over the partition `{project}.access`, which also holds the machines' certificate records (`mcert.{THUMBPRINT}`) and the shared certificates (`scr.{thumbprint}`). The list reads its rows with the Cosmos SDK's serializer (Newtonsoft), which does not enforce C# `required`. So each of those documents would come back as a "machine" with an `Id` of `mcert.…` or `scr.…` and empty fields. It would show up in `GET v1/{org}/{project}/access/machines`, in `sform account machine list`, on the admin UI's Machines page and in the MCP tools that list machines.

Since then, 424-263 (`6fcca05e5`, 2026-11-15) put a third kind of document into the same partition, the access audit records (`aca.…`). The same change made the query exclude the three id prefixes. The rows the issue describes therefore no longer appear. What is left:

1. **The list is still defined by what it leaves out.** Every new kind of document in `{project}.access` has to be added to the exclusion. The defect of this issue came exactly from that: documents were added to the partition and the list was not touched. A document of a kind nobody added is listed as a machine with empty fields, and the clients offer Reset and Delete on it.
2. **No test lists the machines after the real flows wrote their documents.** `AccessAuditOrganizationRecordTests.GetMachineAccesses_ListsNoRecordAndNoCertificateDocument` (`Backend.CosmosDb/test`) writes a certificate record into the store by hand next to an API key machine. No test creates a `Certificate` or `CertificateAndApiKey` machine through `CertificateMachineAccessService`, issues a shared certificate through `SharedCertificateService` and then lists the project. The issue's verification was never done.
3. **No test checks that the point endpoints refuse the ids of those documents.** `MachineIds.IsValid` refuses `mcert.…`, `scr.…` and `aca.…` (none of them is a GUID, a WorkOS `client_…` id or a Keycloak client id). But `MachineHttpTests` has no test of an invalid id on `GET`, `PUT` or `DELETE …/access/machines/{id}`, and the `MachineIds` theory has no id of another document.
4. **The docs describe the old query.** `docs/Platform/Storyteller/authentication.md:2045` says the list "runs `SELECT *` on `{project}.access`". `access-audit.md:57` describes the exclusion.

## Current State

### The list query

- `Backend.CosmosDb/src/Accessing/CosmosAccessService.cs:453-477`, `GetMachineAccessesAsync`: `SELECT * FROM ma WHERE NOT STARTSWITH(ma.id, @audit) AND NOT STARTSWITH(ma.id, @certificate) AND NOT STARTSWITH(ma.id, @shared)`, with `AccessAuditEntity.IdPrefix` (`aca.`), `MachineCertificateEntity.IdPrefix` (`mcert.`) and `CosmosSharedCertificateStore.IdPrefix` (`scr.`, `internal`). It runs over `repository.QueryOptions($"{project}.access")`, reads `MachineAccessEntity` with the container's serializer and maps each row with `ToMachineAccess()`. It has no paging (a documented limit).
- `GetMachines` (`Api.Functions/src/V1/AccessHttp.cs:366-378`) returns that list. `sform account machine list` (`Cli/src/Commands/MachineAccess/MachineListCommand.cs`), the admin UI's Machines page and the MCP tools (`Mcp/src/Tools/MachineTools.cs:29`, `UnderstandingTools.cs:273`) show what the API returns. None of them filters.
- The admin UI mock keeps machines in a list of their own, so it never showed the defect.

### The documents of `{project}.access`

Every writer of the partition in the container `organizations`:

| Kind | Id | Written by | `ObjectId` |
| --- | --- | --- | --- |
| Machine (`MachineAccessEntity`) | the machine id | `CosmosAccessService.CreateMachineAccessAsync` (full upsert, `ObjectId` from the machine provider); `CosmosMergedApiKeyHashStore.StoreAsync` (a partial machine before the create, `ObjectId = machineAccessId`, `AccessKey = "***"`); `CosmosCertificateRenewalService` (replace of the read entity); patches of the hash store and of the federation rules | yes: `required` since the first version of the entity (`0cda68b52`, 2024-01-29) |
| Certificate record (`MachineCertificateEntity`) | `mcert.{THUMBPRINT}` | `CosmosClientCertificateStore.StoreAsync`, called by `CertificateMachineAccessService` when it creates a machine with its own certificate | no (`MachineAccessId`, `Thumbprint`, `SerialNumber`, …) |
| Shared certificate (`SharedCertificateEntity`) | `scr.{thumbprint}` | `CosmosSharedCertificateStore.StoreAsync` | no (`Label`, `Thumbprint`, `NotBefore`, `NotAfter`, `IsRevoked`) |
| Access audit record (`AccessAuditEntity`) | `aca.{yyyyMMddHHmmssfffffff}.{guid:N}` | `AccessAuditRecords.ForProject`, in the batch of every change of a machine or a shared certificate | no (`AccessPointKey`, `Time`, `Action`, `Actor`, `Target`, `OldValue` and `NewValue` as strings, …) |

- The "older document" of `CosmosMachineAccessScopesTests.cs:69-95` (a machine stored before the flat scopes) has an `ObjectId` too.
- `ContainerFactory.ApplySettings` (`Backend.CosmosDb/src/ContainerFactory.cs:174-194`) includes `/*` in the index and excludes only the audit stamp paths and `/Entries/*`, so `/ObjectId` is indexed.
- The other query over the partition, `FindMachinesUsingIssuerAsync` (`CosmosAccessService.cs:811-840`), selects `EXISTS(… IN ma.FederationRules WHERE r.Issuer = @issuer)`. Only a machine document has a `FederationRules` array (an audit record keeps rules as a JSON string), so it matches no other kind.
- The certificate stores select their own documents by prefix (`STARTSWITH(c.id, @prefix)`, `CosmosClientCertificateStore.cs:59,116`, `CosmosSharedCertificateStore.cs:56,191`).

### The point paths

- `GetMachine`, `PutMachine` (reset) and `DeleteMachine` (`AccessHttp.cs:391-410`, `508-547`, `562-584`) and `PutMachineFederationRules` (`FederationHttp.cs:270-290`) check the caller's project role and then `MachineIds.IsValid(id)` (`Api.Functions/src/Security/MachineIds.cs`) before any read of the machine.
- The federated token exchange refuses a `client_id` that is not a GUID (`Access.Federation/src/FederatedTokenExchangeService.cs:72-75`). The machine authentication reads machines by the id of a credential it has already validated. The MCP server reaches machines only through the API.
- `CosmosAccessService.GetMachineAccessAsync` deserializes a point read with System.Text.Json, which does enforce `required`. A point read of `mcert.…` would therefore throw rather than return a row. The API's id check is what keeps those ids away from it.

### Tests

- `Backend.CosmosDb/test/AccessAuditOrganizationRecordTests.cs:271-288`: an API key machine, a shared certificate and a certificate record written by hand; the list is the machine.
- `Access.Certificates/testint/SharedCertificateStoreTests.cs:106-107`: the list is empty after a shared certificate was issued and revoked.
- `Access.Certificates/testint/FederationPersistenceTests.cs:348-349`: a federated machine and its records; the list is the machine.
- `Api.Functions/test/MachineAccessRulesTests.cs:17-32`: the `MachineIds` theory. `FederationHttpTests.cs:894-900`: `../other` on the rules is `400`.

### Not in the issue: a renewal writes no certificate record

The issue counts renewals among the writers of `mcert.` records. Reading the code, they are not. `CosmosCertificateRenewalService.RenewCoreAsync` (`Backend.CosmosDb/src/Accessing/CosmosCertificateRenewalService.cs:62-170`) replaces the machine document with the new thumbprint and stores nothing in `IClientCertificateStore`. `ClientCertificateValidator.ValidateMachineCertificateAsync` (`Access.Certificates/src/ClientCertificateValidator.cs:108-150`) pins the presented certificate against the newest `mcert.` record of the machine. So a renewed certificate would be refused (thumbprint mismatch), and the old one keeps working until it expires. That is a separate defect and outside this plan. It is checked once against the emulator (section 3) and reported on the issue as a follow-up. For this plan it means that a renewal adds no document to the partition, so the tests need no renewal step.

## Proposed Changes

### 1. Select machine documents by `ObjectId`

`GetMachineAccessesAsync` selects the documents that have an `ObjectId`, instead of leaving out three id prefixes:

```csharp
// The partition {project}.access also holds the machines' certificate records (mcert.), the shared certificates (scr.)
// and the access audit records of both (aca.). Only a machine document has an ObjectId (every writer of one sets it),
// so the list selects by it instead of leaving the others out: a kind of document added to the partition later stays
// out of the list without a change here.
var query = new QueryDefinition($"SELECT * FROM ma WHERE IS_DEFINED(ma.{nameof(MachineAccessEntity.ObjectId)})");
```

- A positive filter, because the defect came from a list that had to know every other kind. The issue's third option, a `Type` field on machine documents, needs a backfill of every stored machine and adds nothing that `ObjectId` does not already give.
- `nameof` names the field as the hash store names the machine's fields in its patches (`/{nameof(MachineAccessEntity.HashedSecret)}`). Both serializers write the property under its own name.
- The prefix exclusions are removed rather than kept beside the new filter. None of the three kinds has an `ObjectId`, and the tests of section 3 put all three kinds into the partition.
- The partial machine of a failed creation (the hash store's document, `AccessKey` `***`) stays listed: it has an `ObjectId`, and `access-audit.md:49` tells operators to find it in the list and delete it.
- `FindMachinesUsingIssuerAsync`, the point reads, reset, delete, renewal and the patches stay as they are.

### 2. Tests of the point endpoints with the ids of other documents

- `Api.Functions/test/MachineAccessRulesTests.cs`: the `MachineIds` theory gets an `mcert.` id (an upper-case SHA-1 thumbprint), an `scr.` id and an `aca.` id in the shape `AccessAuditEntity.NewId` gives, each `false`.
- `Api.Functions/test/MachineHttpTests.cs`: a theory over those ids and `GetMachine`, `PutMachine` and `DeleteMachine`, with a Contributor's request (a machine caller is refused before the id check). Each answers `BadRequestObjectResult` with `InvalidMachineId`, and `RecordingAccess` records no call (no get, reset or delete).
- `Api.Functions/test/FederationHttpTests.cs`: `PutRules_InvalidMachineId_IsBadRequest` becomes a theory with the same ids next to `../other`.
- `MachineIds` does not change.

### 3. Tests of the list with every kind of document in the partition

- `Backend.CosmosDb/test`, a new class `CosmosMachineListTests` (a project of its own per test):
  - `GetMachineAccesses_LeavesOutADocumentOfAKindItDoesNotKnow`: a machine, then a document of another kind written as raw JSON (`id` with a prefix nobody uses, `PartitionKey`, `Organization`, a `Label`). The list is the machine. This test fails against the prefix exclusion of today: it is the regression test of section 1.
  - `GetMachineAccesses_ListsThePartialMachineOfAFailedCreation`: only the hash store's partial machine. It is listed, with `AccessKey` `***`, as `access-audit.md` says.
- `Access.Certificates/testint`, a new class `MachineListTests`, in `testorg` with a project of its own per run, and a policy that enables `ApiKey`, `Certificate` and `CertificateAndApiKey`:
  - creates an `ApiKey` machine, a `Certificate` machine (its own certificate: an `mcert.` record), a `CertificateAndApiKey` machine with its own certificate (another `mcert.` record) and a `CertificateAndApiKey` machine on a shared certificate (`UseSharedCertificate`), and issues a shared certificate through `SharedCertificateService.IssueAsync` (an `scr.` document);
  - checks that the partition holds what the issue is about: a raw `SELECT VALUE c.id` over the partition finds two `mcert.` ids, one `scr.` id and the `aca.` records of the five changes. So the test proves it ran the scenario;
  - lists the machines: exactly the four machine ids, each with its `CredentialKind`, and no id with the prefix of another kind.
- Before the change of section 1 is made, these tests run once against the original `SELECT * FROM ma` (a local revert, not committed) to reproduce the issue, and once against the prefix exclusion of today. The results go into the review.
- The same run checks the renewal remark above with a throwaway test (create a `Certificate` machine with a lifetime inside the renewal window, renew it, validate the new certificate). It is not committed; its result goes into the review and the follow-up.
- The existing `GetMachineAccesses_ListsNoRecordAndNoCertificateDocument` stays.
- The Cosmos DB suites run on the Testcontainers emulator (`STORYTELLER_TESTS_USE_CONTAINER=true`), vNext by default.

### 4. Docs

- `docs/Platform/Storyteller/authentication.md:2045` (Limits shared by every kind): the list reads the machine documents of `{project}.access` (those with an `ObjectId`), and leaves out the certificate records, the shared certificates and the audit records of the same partition. The limits (no page size, no continuation token, function memory) stay.
- `authentication.md:2047-2049` (the point reads and `MachineIds`): the id check also refuses the ids of the other documents of the partition (`mcert.`, `scr.`, `aca.`) with `400`, before any read.
- `docs/Platform/Storyteller/access-audit.md:57`: the machine list selects the machine documents, so it shows no record, no certificate record and no shared certificate.

### Out of scope

- A partition of its own for certificate records (`{project}.certs`). It needs a migration, and after section 1 the list no longer depends on it.
- Paging of the machine list.
- The renewal defect described above.
- The CLI and the admin UI: they show what the API returns.

### CodeRabbit's coding plan

The plan attached to the issue was written against the tree before 424-263, so it knows neither the prefix exclusion nor the `aca.` records. Taken from it: the positive filter `IS_DEFINED(ma.ObjectId)`, a project with a unique name under `testorg` for the integration test, the API tests with a user's request, `MachineIds` unchanged, and a run before and after the fix. Changed: its note that a new certificate is outside the renewal window is moot, because a renewal writes no record at all. Added: the test with a document of an unknown kind (the only test that tells the positive filter from the exclusion), the partial machine, the audit records in the integration test, and the federation rules endpoint.
