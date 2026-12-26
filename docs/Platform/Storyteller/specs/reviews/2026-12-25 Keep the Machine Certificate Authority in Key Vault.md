# Keep the Machine Certificate Authority in Key Vault

Linear: [424-438](https://linear.app/424fun/issue/424-438/arch-machine-ca-runs-with-an-unencrypted-pkcs12-private-key-in-cosmos).

## Overview

This review covers all of [the spec](../2026-12-25%20Keep%20the%20Machine%20Certificate%20Authority%20in%20Key%20Vault.md). With `MachineAuth:Authority:Kind` `KeyVault`, the API signs machine certificates with a key that never leaves Azure Key Vault. Outside development it doesn't start with a readable authority while the certificate kinds are on. Two instances that create the authority at once end with one, an authority of another kind is never trusted, and the anonymous endpoint only reads. The documentation is [The machine certificate authority](../../authentication.md#the-machine-certificate-authority). Production keeps `Cosmos` with both certificate kinds off until the pull request of 424-461 that changes its settings.

## What Was Done

All paths are under `src/Platform/Storyteller` unless they say otherwise.

### 1. One place picks the authority

- `CertificateAuthorityEntryPoint.AddCertificateAuthority(configuration, environment)` in `Access.Certificates.Azure.KeyVault/src/EntryPoint.cs` replaces `AddKeyVaultCertificateAuthority`, and `Api.Functions/src/Program.cs` calls it.
- The Key Vault client comes from `KeyVaultClients.CreateKeyClient`. The package `Microsoft.Extensions.Azure` isn't needed in this project any more.
- Stricter than the spec: the vault address must be `https`, and an empty key name stops the start too.

### 2. A readable key is refused outside development

- `CertificateAuthorityOptionsValidator` has both rules of the spec, and joins the validation of `MachineAuthenticationOptions` at the start.
- A third rule came from the code review: outside development the start also refuses the kind `KeyVault` with `KeyValues:Protection:Emulator`, because an emulator lets anybody use its keys.
- `MachineAuthenticationPolicies.AllowsCertificates(options)` in `Backend.Core` answers whether a certificate kind is on. The endpoint uses it too.

### 3. One authority, also when two instances start at once

- `KeyVaultCertificateAuthorityProvider` stores its certificate as `cau.kv.1` by a conditional create and reads it back. The loser uses the winner's key and disables its own key version, which it recognizes by the identifier of the key. A failure disables nothing and logs the key version that may be unused.
- `CertificateAuthorityRequests` is new and not in the spec: the subject and the extensions of the authority's own certificate, which both providers had as a copy.

### 4. Trust only what belongs to the kind

- `ICertificateAuthorityStore.GetActiveRecordAsync` and `GetAllCertificatesAsync` take the kind, and `CertificateAuthorityRecord.BelongsTo(kind)` has the rule.
- `CosmosCertificateAuthorityStore` reads the partition with one query and filters in code. This also fixed a comparison of `NotAfter`, which .NET gives in local time, with the time in UTC.
- `ConfigurationCertificateAuthorityStore`, the store in memory, was rewritten to follow the same rules: records by version, a conditional create, reads by kind.

### 5. The caches

- `CertificateAuthorityProvider` in `Access.Certificates/src` is the base of both providers: the caches, 30 seconds for "no authority", one creation at a time, and a read past the cache before it creates.
- `CachedAsync<T>` (`src/Libraries/Utils/Async`) has the constructor with a time to live by value. Its entries carry a generation, so an `Invalidate()` also covers a load that is still running.

### 6. The public endpoint only reads

- `AccessHttp.GetCertificateAuthority` calls `FindActiveAsync()`, and answers `404` with an `ErrorResponse` as the spec says.
- The OpenAPI document is `0.10.79`, and both SDKs are generated from it. They also take over `GetBuild` (`GET v1/health/build`), which 424-395 left for the next generation. So the C# SDK has an eighth typed client, `IHealthApiClient`, and the TypeScript SDK's mocks have `getHealthMock`. The public page of the C# SDK (`docs/42for.net`) still says seven, because it describes the published package; it follows with the next release.

### 7. The signature generator

- `KeyVaultSignatureGenerator` encodes the three identifiers once with `AsnWriter` and returns a copy per call.

### 8. Tests

- New: `Access.Certificates.Azure.KeyVault/test` (unit, over `FakeVault` and `ScriptedStore`) and `/testint` (Lowkey Vault and the Cosmos DB emulator), both in `42.mono.slnx`. The old tests of the signature generator in `Access.Certificates/test`, which never called it, are gone.
- New: `Api.Functions/test/CertificateAuthorityHttpTests.cs`, and the `404` in `OpenApiExportTests`.
- `CertificateAuthorityEntryPointTests` checks the settings with `IStartupValidator`, as the host does when it starts, so a missing `ValidateOnStart` fails them too.
- `Platform.Storyteller.CosmosDb.yml` runs the integration suite in both jobs, and in the vNext job the unit tests of the new project and of `Access.Certificates`, which no workflow ran before. A change of `src/Libraries/Utils/Async` starts it too.
- The two cases that download the certificate have `[CertificateKinds]`. They also need a deployment that has issued a certificate before: until now their own request created the authority. It is a one-time step on a new target, and the documents of both suites say how to do it. The tests don't issue one themselves, because case 158 of the admin UI acts as any member, and its project allows only API keys.
- `CachedAsync`, `CertificateAuthorityProvider` and the local provider take an optional clock, so a test covers that an instance looks again after 30 seconds and then trusts the authority of another instance.

### 9. Documentation

- `authentication.md` has the new section, and `development.md` names the new integration suite among those that delete the local database.
- The README of `src/Platform/Deployment` said that `MachineAuth__DisabledCredentialKinds__*` had no effect yet. It has, and since this change an API with the settings of production doesn't start without it. The README and the cookbook say so now.

### 10. The code reviews of the pull request

Three points of the reviews of [#282](https://github.com/akobr/mono.me/pull/282) by CodeRabbit and Grok changed the code: the rule for the emulator (section 2), the test of the 30 seconds (section 8), and `CosmosCertificateAuthorityStore`, which now disposes the expired certificates that it leaves out.

These points were checked against the code and not taken:

- **A deactivated `cau.kv.1` makes each new certificate create a key version and fail.** Nothing in the code sets `IsActive` to `false`, so it takes a manual edit of the database, and it fails closed. A rotation of the authority has to solve it.
- **`LoadFromRecord` could compare the vault of the key with the configured one.** A key that is restored from a backup into another vault keeps its name and versions, and the authority goes on working there. The check would break that.
- **A signature blocks a thread.** `X509SignatureGenerator` has no asynchronous variant, and it runs only when a certificate is issued.
- **The caches are invalidated also after a failed read.** That is intended, because a creation can fail after the authority was stored.
- **The OpenAPI document leaves out `required` for most members.** That is so in the whole document since before this change, and a fix changes most models of both SDKs. It needs a change of its own.

## For Operators

- **A deployment outside development that leaves the certificate kinds on doesn't start with this version** until it has a vault, or turns the kinds off with `MachineAuth:DisabledCredentialKinds`. No kind is off by default.
- Before certificates are enabled in production, look for `cau.1` in the partition `certificates` of the container `core`, and delete it. That step belongs to the rollout of 424-461.
