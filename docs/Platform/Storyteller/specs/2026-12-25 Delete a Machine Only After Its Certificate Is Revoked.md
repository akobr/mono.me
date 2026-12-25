# Delete a Machine Only After Its Certificate Is Revoked

Linear: [424-439](https://linear.app/424fun/issue/424-439/arch-policyawaremachineaccessservice-swallows-certificate-revocation), which blocks [424-461](https://linear.app/424fun/issue/424-461/enable-mtls-and-machine-certificates-in-production) (certificates in production).

Line numbers refer to the tree this plan was written against (`e7634ec03`). No code is changed by this document. The coding plan of CodeRabbit on the issue was read as a second opinion; "Differences from the coding plan of CodeRabbit" says what is not taken from it.

## Problem

Deleting a machine that has its own certificate can leave that certificate valid.

- `PolicyAwareMachineAccessService` revokes the certificate in a `try` with `catch (Exception)`, logs a warning and goes on.
- `CosmosAccessService` then deletes the machine document and records `MachineDeleted`. The caller gets `200`.
- After that the revocation cannot be repeated through the API: the machine is not listed any more, and a second delete finds no document and answers `404`.

The comment says that the machine "may not have had one". That case raises no exception: a revocation of a machine without certificate records succeeds. So the `catch` hides only real failures, such as throttling, a `503` or a timeout of Cosmos DB.

### How far the certificate still gets

The issue says that the certificate of the deleted machine goes on authenticating API calls with all its scopes. Reading the code of today, it gets half as far:

- **Authentication accepts it.** `ClientCertificateValidator` reads only the certificate record, which is not revoked, so `MachineAuthenticationMiddleware` signs the machine in until the certificate's `NotAfter` (365 days by default, up to 3,650).
- **The access check then refuses it.** Every project operation open to machines goes through `CheckAccessAsync` (`Api.Functions/src/Security/HttpRequestDataExtensions.cs:559-604`), which reads the machine document and throws a `SecurityTokenException` (`401`) when there is none. The renewal of a certificate also reads the machine and answers `404`.

So the hole is one check deep instead of open. It is still worth closing: a credential that must be dead passes the check that exists to refuse it, and the next endpoint or refactoring that trusts the authenticated identity would open it.

## Current State

All paths are in `src/Platform/Storyteller`.

- **The router**, `Access.Certificates/src/PolicyAwareMachineAccessService.cs`:
  - `DeleteMachineAccessAsync(MachineAccess, …)` (131-140) sends `ClientCredentials` and `Federated` to their services, and every other kind to the overload with an id.
  - `DeleteMachineAccessAsync(string, …)` (99-114) deletes the API key, then revokes the certificate and swallows what goes wrong. It does both for every machine, so also an `ApiKey` machine runs the query of the certificate records.
- **The access service**, `Backend.CosmosDb/src/Accessing/CosmosAccessService.cs`:
  - `DeleteMachineAccessAsync` (780-837) awaits the router, ignores its boolean, and deletes the document in one batch with the audit record. An exception of the router ends the delete before the batch.
  - `CreateMachineAccessAsync` (642-663) calls the same router method to clean up after a failed batch, and swallows every exception of that cleanup without a log line. The warning of the router is the only trace of a failed revocation there.
- **The certificate store**, `Backend.CosmosDb/src/Accessing/CosmosClientCertificateStore.cs`, `RevokeAsync` (113-140) marks every `mcert.` record of the machine as revoked. It writes nothing when there is none, and skips the ones already revoked, so it can be repeated.
- **The API key store**, `CosmosMergedApiKeyHashStore.DeleteAsync`, can be repeated too: without a hash it writes nothing and returns `true`.
- **A shared certificate.** A `CertificateAndApiKey` machine with `UsesSharedCertificate` has no certificate record of its own.
- **Tests.** No test covers a failed revocation, and none validates the certificate of a deleted machine.
- **Documentation.** `docs/Platform/Storyteller/access-audit.md` describes the revocation as best effort, with a manual cleanup after the warning.

## Proposed Changes

### 1. The delete follows the stored kind and reports a failed revocation

`PolicyAwareMachineAccessService.DeleteMachineAccessAsync(MachineAccess, …)`:

| Stored kind | What is removed |
|---|---|
| `ApiKey` | the API key |
| `Certificate` | its certificate is revoked |
| `CertificateAndApiKey` | the API key, then its certificate is revoked |
| `CertificateAndApiKey` on a shared certificate | the API key; the shared certificate belongs to the project and stays |
| `ClientCredentials`, `Federated` | as today |
| anything else | an `InvalidOperationException`, as in the creation: a machine whose credential is unknown is not deleted |

- **A failed revocation reaches the caller.** The document is then not deleted and nothing is recorded, because `CosmosAccessService` awaits this step first. No change is needed there.
- **It is still logged where it happens**, with the text that the documentation names (`Failed to revoke certificate for {ObjectId}`), and thrown again. The cleanup of a failed creation swallows the exception, so without this line a certificate record left behind there would leave no trace.
- **The order stays: the key first, then the certificate.** The reset of a machine relies on it (`authentication.md`: "A delete removes the API key first and the document after it"). A machine whose delete stopped between the two cannot sign in, because its kind needs both.
- **The overload with an id** keeps removing both, since it does not know the kind, and now throws too.
- **An `ApiKey` machine no longer runs the revocation.** The kind is stored since the commit that added certificates (`3a6f9829c`), so a machine that signs in with a certificate never reads as `ApiKey`. One document does without being one: the partial machine that a failed creation of a `CertificateAndApiKey` machine can leave. Deleting it does not revoke a certificate record that the cleanup left as well, which today it does. Nobody ever received that certificate, and the documentation already says to check its records by hand.

What the caller sees:

| Event | Today | After |
|---|---|---|
| The revocation fails | `200`, the machine is gone, the certificate is valid | `500`, the machine is still listed; the delete can be repeated |
| The delete is repeated | `404` | `200`, one `MachineDeleted` record |
| An `ApiKey` machine while the certificate records cannot be read | deleted, with a warning | deleted, they are not read |

`500` is what a failed batch of the same delete answers today, so the API, the OpenAPI document and the SDKs do not change.

### 2. Tests

| Where | What |
|---|---|
| `Access.Certificates/test/PolicyAwareRevocationTests.cs` (new) | the table of section 1 per kind, with mocked stores: which store is called, a failure of the revocation is thrown and logged, the retry after the key is gone still revokes, the overload with an id, an unknown kind |
| `Access.Certificates/testint/MachineRevocationTests.cs` (new, Cosmos DB emulator) | a revocation that fails once: the delete throws, the machine is listed and nothing is recorded; the retry deletes it, records it once, and the certificate is refused. A machine without a certificate of its own is deleted while the revocation fails |
| `Access.Certificates/testint/MachineDeleteTests.cs` (new, Cosmos DB emulator) | behaviour only: the certificate works before the delete and is refused after it, on a second service provider too; a failed removal of the key keeps the machine listed; deleting a machine on a shared certificate leaves that certificate working for another machine |

The three are new files so that they do not collide with 424-437, see below.

### 3. Documentation

`docs/Platform/Storyteller/access-audit.md`, the paragraphs on a machine's creation and delete: a failed revocation fails the delete; the machine stays listed, possibly without its API key; repeat the delete. The manual cleanup stays for two cases: a certificate record that a failed creation left behind, and machines that were deleted before this change.

## Relation to 424-437

[424-437](https://linear.app/424fun/issue/424-437) (a renewed certificate is refused) is being implemented at the same time, by the design of 424-461: the machine document alone decides whether a certificate is valid, and the certificate records go away. There is then nothing left to revoke, so that change also closes this issue and replaces the code of section 1.

This plan is still worth its size:

- It is one method on today's design and does not wait for the redesign.
- It is kept to that method, two paragraphs and new files, so the later merge is a matter of taking the other version.
- `MachineDeleteTests` uses neither the certificate store nor its records, so it holds on both designs. The other two test files go away together with `RevokeAsync`.

Whichever is merged second takes over the other. If 424-437 is merged first, only `MachineDeleteTests` is left of this one.

## Considered

- **Revoking in the batch that deletes the machine** (the second direction of the issue). It would make the two one step. But a failure between them is harmless once the revocation comes first and is required: the credential is dead, the machine is listed, and the delete can be repeated. The access service would have to know the certificate records, their cache and the limit of 100 operations per batch, for code that 424-437 removes.
- **Checking in the validator that the machine exists.** One more read per call on today's design, and exactly what 424-437 does by reading only the machine.
- **`503` with an error code of its own** for a failed revocation. The neighbouring batch of the same delete answers `500`; one of them alone would not help a client.
- **`RevokeAsync` ignoring a record that disappears between its query and its write.** The window is milliseconds and needs a certificate record that expired 30 days ago or a manual cleanup at the same moment. The delete then fails once and the retry works. Not worth a change in a file that 424-437 rewrites.

## Differences from the coding plan of CodeRabbit

Taken: the route by the stored kind, the order of the two halves, the overload with an id, and the failure and retry test. Not taken:

- **Tests of several certificate records and of the store's cache.** The creation writes one record and a renewal adds none (that is 424-437), and `CosmosClientCertificateStoreTests` already covers the revocation of two.
- **Extending `CertificateLifecycleTests`.** The tests go to new files, because 424-437 changes the existing ones.

## Out of Scope

- The renewal, the validator and the certificate store (424-437).
- The certificate authority (424-438).
- Certificate records without a machine that earlier deletes left behind. Production has none, because it cannot create a machine with a certificate (`MachineAuth:DisabledCredentialKinds`). Elsewhere `access-audit.md` says how to revoke them, and 424-437 makes them meaningless.
