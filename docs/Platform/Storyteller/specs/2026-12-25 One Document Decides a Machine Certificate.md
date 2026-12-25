# One Document Decides a Machine Certificate

Linear: [424-437](https://linear.app/424fun/issue/424-437/arch-certificate-renewal-updates-machineaccessentity-only-and-never), a renewed machine certificate is refused with `401`. The change is section 1, "One document decides", of the design for enabling mTLS in production (424-461), so it also answers 424-439 (a failed revocation is swallowed by the delete) and 424-54 (the mTLS renewal regression). Written against `main` at `e7634ec03`. No code is changed by this document.

## Problem

What a machine's certificate may do is stored twice, and only one of the two copies is ever renewed:

1. **A renewed certificate is refused.** The renewal writes the new thumbprint, the previous one and its overlap to the machine document. mTLS reads the certificate record `mcert.{thumbprint}`, which the renewal never writes. So the certificate the renewal has just returned answers `401` on every call.
2. **The replaced certificate never ends.** Its `mcert.` record says nothing of the renewal, so it keeps working until its own `NotAfter`, past the overlap (`RenewalOverlapDays`). The machine is healthy until that day, and then it is locked out: the old certificate expired, the new one was never known. Nothing but a new machine helps.
3. **A failed revocation is swallowed.** The delete of a machine marks its `mcert.` records as revoked, best effort: a failure is logged as a warning, the machine document goes, and the certificate keeps authenticating for a machine that no longer exists (424-439).
4. **A revocation is late.** Records are cached for 5 minutes on each instance, so the certificate of a deleted machine works on the other instances for that long.
5. **A creation can leave a record behind.** The record is written before the machine document, so a creation that fails in between, with a failed cleanup, leaves a certificate record without a machine.

mTLS is not on in production yet (`Certificate` and `CertificateAndApiKey` are disabled by `main.bicep`), so no production machine has met this. It blocks switching them on.

## Current State

Paths are under `src/Platform/Storyteller`.

- `Backend.CosmosDb/src/Accessing/CosmosCertificateRenewalService.cs`: `RenewAsync` reads the machine document, checks the presented thumbprint and the window, issues a certificate and replaces the document with `IfMatchEtag`. On `412` it reads once more and answers `AlreadyRenewed` when the presented thumbprint became the previous one; for any other concurrent write (an API key reset of a `CertificateAndApiKey` machine) it rethrows the `CosmosException`, a `500`. It has no `IClientCertificateStore`. It writes no access audit record.
- `Backend.CosmosDb/src/Accessing/CosmosClientCertificateStore.cs`: the `mcert.{thumbprint}` records of `Entities/Access/MachineCertificateEntity.cs`, in the partition `{project}.access` next to the machines. `GetByMachineAccessIdAsync` queries the newest one and caches a hit for 5 minutes and a miss for 30 seconds. `GetByThumbprintAsync` has no caller in the product.
- `Access.Certificates/src/ClientCertificateValidator.cs`: `ValidateMachineCertificateAsync` pins the thumbprint of the record: the current one, or the previous one until `PreviousValidUntil`. The rule is right, its input is the stale copy.
- `Access.Certificates/src/CertificateMachineAccessService.cs`: `CreateCertificateAsync` and `ExtendWithCertificateAsync` issue a certificate and store its record; `RevokeCertificateAsync` marks the records.
- `Access.Certificates/src/PolicyAwareMachineAccessService.cs`: `DeleteMachineAccessAsync` clears the API key hash, then revokes in a `try`/`catch` that only logs, for every kind but `ClientCredentials` and `Federated`.
- `Backend.CosmosDb/src/Accessing/CosmosAccessService.cs`: `CreateMachineAccessAsync` stores the machine document and its record in one batch, with the thumbprint, the lifetime and `NotAfter`, but not `NotBefore` and the serial number, although `MachineAccessEntity` has both. `DeleteMachineAccessAsync` deletes the document and writes its record in one batch. `GetMachineAccessesAsync` leaves `mcert.` documents out of the list.
- `Access.Certificates/src/EntryPoint.cs:57`: registers `InMemoryClientCertificateStore` when no other store is registered; the Cosmos DB registration always is.
- `Access.Certificates/testint/CertificateRenewalTests.cs`: its machines are written by hand, with an `mcert.` record written by hand next to them, and no test presents the renewed certificate to the validator. That is why the suite is green.
- `docs/Platform/Storyteller/access-audit.md`: a machine that renews its own certificate over mTLS is listed under "Not recorded".

## Proposed Changes

### 1. The machine document decides

- `IClientCertificateStore` keeps one member, `GetByMachineAccessIdAsync`. `GetByThumbprintAsync`, `StoreAsync` and `RevokeAsync` go: there is no second copy to write or to revoke.
- `CosmosClientCertificateStore` point-reads the machine document and maps it to a `CertificateRecord`. It answers `null` when there is no document, no `CertificateThumbprint`, a kind that issues no certificate, or a machine that uses a shared certificate.
- **No cache.** A point read of a small document is about 1 RU and a few milliseconds in the region. Without a cache a renewal, a delete and a scope change count on the next request on every instance, and the renewed certificate is never refused by an instance that remembers the old one.
- `CertificateRecord.SerialNumber`, `NotBefore` and `NotAfter` become nullable: machine documents of today have no serial number and no `NotBefore`. The validator does not use them; the certificate's own window is checked from the certificate.
- `ClientCertificateValidator` keeps its rules. They now read the values the renewal writes, so the previous certificate ends at `PreviousValidUntil`.

### 2. Issuing only issues

- `CertificateMachineAccessService` no longer takes the store or a logger. `CreateCertificateAsync` and `ExtendWithCertificateAsync` return the issued certificate on the `MachineAccess`; `RevokeCertificateAsync` goes.
- `MachineAccess` gets `CertificateNotBefore` and `CertificateSerialNumber`, both left out of JSON (Newtonsoft and `System.Text.Json`), so the API's answers, its OpenAPI document and the SDKs stay as they are. `CosmosAccessService.CreateMachineAccessAsync` writes them to the machine document in its existing batch.
- Nothing about the certificate is stored before that batch, so a creation that fails leaves no certificate that signs in.

### 3. The delete is the revocation

`PolicyAwareMachineAccessService.DeleteMachineAccessAsync(MachineAccess, …)` goes by the kind the machine was created with:

| Kind | Before the document is deleted |
|---|---|
| `ApiKey`, `CertificateAndApiKey` | the API key hash is cleared; a failure reaches the caller and the machine stays listed |
| `Certificate` | nothing: it has nothing outside its document |
| `ClientCredentials`, `Federated` | as today |

The document's delete then ends the certificate at once, on every instance. The `try`/`catch` that swallowed a failed revocation goes with the revocation. The reset's message for a `Certificate` machine ends in "… and deleting the machine revokes its certificate." (it said "requests the revocation").

### 4. The renewal is recorded and survives a concurrent write

- `ICertificateRenewalService.RenewAsync` takes the `AccessCaller`; the API passes `request.GetAccessCaller()`, which is the machine itself.
- The replace of the document (with `IfMatchEtag`) and an access audit record are one transactional batch, as for every other change of a machine. New action `MachineCertificateRenewed` at the end of `AccessAuditAction`, target the machine, old and new value `{CertificateThumbprint, NotAfter}`, detail until when the previous certificate works. Never the PKCS#12 or its password.
- On `412` the document is read again, at most three attempts in all:
  - gone: `NotFound`;
  - the presented thumbprint is the previous one: `AlreadyRenewed` (another instance won);
  - the presented thumbprint is still the current one (another field was written, for example an API key reset): the batch is tried again on the new version, with the certificate already issued;
  - anything else: `NotFound`, as for any certificate that is not the current one;
  - still changing after the third attempt: `ConflictException`, `409`.
- `404` in the batch (deleted between the read and the write) is `NotFound`; a renewal never brings a deleted machine back.

This reverses the documented choice not to record renewals. The thumbprint of a machine is part of its audited value already, so a trail in which it changes by itself cannot be followed; and with one document deciding, the renewal is the change of a credential like a reset.

### 5. Old records

`mcert.` records are neither written nor read. Those that exist expire by their `ttl`, 30 days after the certificate. The machine list keeps leaving them out (424-115), so the prefix stays as a constant of the store, and `MachineCertificateEntity` goes. No migration is needed:

- a certificate that was never renewed: its thumbprint is on the machine document since creation;
- a machine renewed before this change: the document has the new thumbprint, so the renewed certificate starts to work, and the old one ends with its overlap;
- a certificate of a deleted machine whose revocation failed: refused, there is no document.

### 6. `InMemoryClientCertificateStore` goes

Nothing would write to it. A host without a store fails when it resolves the validator, which is better than one that refuses every certificate. Only a test of the options uses `AddCertificateMachineAccess` without Cosmos DB, and it resolves the options alone.

### 7. Contract and clients

- The OpenAPI document and both SDKs are regenerated for the new action; the description of the audit's `action` parameter names it.
- The admin UI gives the action its label, and its mock and test the new text of the reset message.
- `docs/Platform/Storyteller/`: `authentication.md`, `access-audit.md` and `key-values.md`.

## Tests

- `CertificateRenewalTests` (Cosmos DB, through the real services): a machine is created by the access service with a lifetime inside the renewal window, its certificate is validated, renewed, and then the new and the old one are validated, on the same and on a second instance (its own service provider), for `Certificate` and `CertificateAndApiKey`; scopes, annotation and kind are kept. The first of these must fail on `e7634ec03`.
- The replaced certificate is refused once `PreviousValidUntil` has passed while the renewed one works.
- One winner of concurrent renewals, with one record; a renewal during an API key reset keeps both changes; a machine deleted during its renewal stays deleted.
- The audit record: written by the machine, without a secret.
- A deleted machine's certificate is refused at once, on a second instance too; a failed hash cleanup reaches the caller and keeps the machine listed.
- An `mcert.` document left from before neither authenticates nor is listed as a machine.
- The store: each `null` case, no document of another project or organization, and a document without a serial number.

## Alternatives

- **Write the `mcert.` record in the batch of the renewal** (the first proposal of the issue, and CodeRabbit's plan, which adds an uncached read of both documents). Smaller, but it keeps two copies that every later change must keep equal, needs the cache of the other instances solved separately (a renewed certificate would be refused for up to 5 minutes elsewhere), and leaves the swallowed revocation. CodeRabbit's points on keeping secrets out of the record, on the race of two renewals and on a test through the validator are taken over.
- **Keep the cache with a shorter time.** Any time leaves a window in which the certificate just returned is refused. The read it saves is one of several per request.

## Out of Scope

- The other changes of the mTLS design: the platform's checks of forwarded certificates, the infrastructure and the rollout (424-438, 424-461).
- Shared certificates (`scr.`): they have one document already.
- Removing the old `mcert.` documents: their `ttl` does it.
