# Delete a Machine Only After Its Certificate Is Revoked

## Overview

The review of [424-439](https://linear.app/424fun/issue/424-439/arch-policyawaremachineaccessservice-swallows-certificate-revocation), which executes the whole plan of [2026-12-25 Delete a Machine Only After Its Certificate Is Revoked.md](<../2026-12-25 Delete a Machine Only After Its Certificate Is Revoked.md>). A certificate that could not be revoked now fails the delete of its machine: the machine stays listed, nothing is recorded, and the repeated delete finishes. The delete removes what the stored kind of the machine has, instead of trying everything on every machine.

## What Was Done

### 1. The delete follows the stored kind and reports a failed revocation

`Access.Certificates/src/PolicyAwareMachineAccessService.cs`, the only production file that changed:

- `DeleteMachineAccessAsync(MachineAccess, …)` names every kind, as the table of the plan says. An unknown kind throws `InvalidOperationException`.
- `DeleteApiKeyAndCertificateAsync` (new, private) removes the key and then revokes the certificate. The overload with an id uses it too.
- `RevokeCertificateAsync` (new, private) logs `Failed to revoke certificate for {ObjectId}` and throws the same exception again.

The local kinds are now removed by the machine's `Id`, as their reset already is, instead of `ObjectId`. The two are equal for these kinds.

`CosmosAccessService`, the certificate store, the API, the OpenAPI document and the SDKs did not change.

### 2. What the change costs

The plan did not say this; the review of the diff found it. When the revocation of a **`Certificate`** machine fails, the machine now goes on working with all its scopes until the delete is repeated. Before, its document was gone, so the access check refused its calls although its certificate still authenticated. That is what a failed delete means, and the caller now gets a `500` instead of a `200`, but the repeated delete is urgent. `access-audit.md` says so. A `CertificateAndApiKey` machine loses its key first, so it cannot sign in after a failed delete.

### 3. Tests

| File | Tests | Against the old router |
|---|---|---|
| `Access.Certificates/test/PolicyAwareRevocationTests.cs` | 10 | 7 fail |
| `Access.Certificates/testint/MachineRevocationTests.cs` | 4 | 4 fail |
| `Access.Certificates/testint/MachineDeleteTests.cs` | 5 | all pass, as intended: they state behaviour that the old router had too, and that 424-437 has to keep |

`Access.Certificates/testint/AnotherInstance.cs` (new, not in the plan) builds the services of a second instance on the same database, with nothing cached. The tests replace a store through it, so they depend on no constructor that 424-437 may change.

Runs:

- `Access.Certificates/test`: 138 of 138.
- `Access.Certificates/testint` on the classic emulator: 110 of 110 in the last run. Two earlier runs were not clean. The first, right after the emulator's cold start, had 2 failures whose names were not kept. The second had 1: `MachineResetTests.Reset_OfAClientCredentialsMachine_ChangesOnlyTheMaskedKey` got a `408` of the emulator, in a reset, which this change does not touch. The reset, delete and revocation tests then passed alone, 46 of 46, and the whole suite after that.
- The suite was not run on the vNext emulator locally, because other work was using it. The workflow `Platform.Storyteller.CosmosDb` runs it on the pull request.

### 4. Documentation

`docs/Platform/Storyteller/access-audit.md`, the paragraphs on a machine's creation and delete. One statement there was wrong before this change and is corrected: a partial machine is listed with the `CredentialKind` `ApiKey`, not without one, because the stored kind is not nullable.

### 5. Corrections to the plan

The plan stays as it was written. Two of its statements are not exact:

- "Authentication accepts it" is true for a deleted `Certificate` machine only. The certificate of a deleted `CertificateAndApiKey` machine is already refused by `MachineAuthenticationMiddleware`, because that kind needs both credentials and its key was removed first.
- Two line references are off: `RevokeAsync` is at 111-137, and the batch of `CreateMachineAccessAsync` with its cleanup at 641-662.

### 6. Relation to 424-437

424-437 is implemented in parallel and removes the certificate records, so it replaces the code of section 1. On a conflict its version is taken whole, `PolicyAwareRevocationTests` and `MachineRevocationTests` are deleted, and `MachineDeleteTests` with `AnotherInstance` stay.
