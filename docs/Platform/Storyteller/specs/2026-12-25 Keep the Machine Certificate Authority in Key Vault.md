# Keep the Machine Certificate Authority in Key Vault

Linear: [424-438](https://linear.app/424fun/issue/424-438/arch-machine-ca-runs-with-an-unencrypted-pkcs12-private-key-in-cosmos). It blocks [424-461](https://linear.app/424fun/issue/424-461/enable-mtls-and-machine-certificates-in-production) (mTLS and machine certificates in production), whose spec *Enable mTLS and Machine Certificates in Production* (a document on that issue) splits the work into pull requests. This plan is the second of them: its sections 2 (the authority in Key Vault) and 3 (the public endpoint only reads). Written against `main` at `e7634ec03`.

## Problem

1. **The private key of the certificate authority is readable in Cosmos DB.** The API always runs the local authority, which stores its RSA-4096 key as a PKCS#12 without a password. Whoever reads the container `core` or a backup can issue a certificate for any machine of any organization.
2. **The Key Vault authority exists, but it isn't wired up, and two instances that start at once create two authorities.** Each stores its certificate under the version of its own key, so the ids never collide and both are active and trusted.
3. **Anybody can make the API create the authority.** `GET v1/access/certificate-authority` is anonymous and creates one on its first call, also while the deployment turns both certificate kinds off. Production may hold a `cau.1` with a plaintext key because of it.
4. **An old local authority stays trusted after a move to Key Vault**, because the trust list takes every authority that hasn't expired. The key that leaked keeps its power.
5. **The signature generator creates a 2048-bit RSA key per signature** only to read a constant.

## Current State

All paths are under `src/Platform/Storyteller`.

- `Api.Functions/src/Program.cs:171-173` registers `AddCertificateMachineAccess`, and `//services.AddKeyVaultCertificateAuthority(context.Configuration);` is commented out. `MachineAuth:Authority:Kind` (`Cosmos`, `Configuration`, `KeyVault`) changes nothing by itself: the Key Vault provider only compares it for a log line.
- `Access.Certificates/src/LocalCertificateAuthorityProvider.cs:103` exports the authority with `caCert.Export(X509ContentType.Pkcs12)` and stores it as `cau.1` in the partition `certificates` of `core`.
- `Access.Certificates.Azure.KeyVault/src/KeyVaultCertificateAuthorityProvider.cs:124-165` creates a version of the key `storyteller-machine-ca`, signs the certificate and stores it as `cau.<key version>`. The check for a lost race (line 169) reads the newest record, which can be either.
- `Access.Certificates.Azure.KeyVault/src/EntryPoint.cs` creates its client with the default credential, outside the rules of `KeyValues.Azure.KeyVault/src/KeyVaultClients.cs` (the user-assigned identity of production, the emulator elsewhere). Without a vault address it registers no client, and the first use fails.
- `Backend.CosmosDb/src/Accessing/CosmosCertificateAuthorityStore.cs`: `GetActiveRecordAsync` and `GetAllCertificatesAsync` return records of any kind.
- `Access.Certificates/src/ClientCertificateValidator.cs:46` trusts `ICertificateAuthorityProvider.GetTrustedAsync()`, a list kept for `RefreshInterval` (1 hour), also when it is **empty**. After the first certificate, other instances refuse it for up to an hour.
- `Api.Functions/src/V1/AccessHttp.cs:602-619` calls `GetActiveAsync()`, which creates the authority. The OpenAPI document declares `200` and `500`.
- `Access.Certificates.Azure.KeyVault/src/KeyVaultSignatureGenerator.cs:36-41` runs `RSA.Create(2048)` in `GetSignatureAlgorithmIdentifier`.
- Tests: the unit tests of the signature generator never call it (they compare two local generators), and the Key Vault provider has none.
- Production (`src/Platform/Deployment/modules/functions.bicep:201`, `main.bicep:171-172`) sets `Kind` to `Cosmos` and turns both certificate kinds off.

## Proposed Changes

### 1. One place picks the authority

`Access.Certificates.Azure.KeyVault/src/EntryPoint.cs` gets `AddCertificateAuthority(IConfiguration, IHostEnvironment)`, and `Program.cs` calls it in place of the commented line. It replaces `AddKeyVaultCertificateAuthority`.

| `MachineAuth:Authority:Kind` | Authority |
|---|---|
| `Cosmos` (default), `Configuration` | the local one, as `AddCertificateMachineAccess` registers it |
| `KeyVault` | the key `MachineAuth:Authority:KeyVault:KeyName` in the vault `AzureKeyVaults:{MachineAuth:Authority:KeyVault:VaultName}` |

- The client comes from `KeyVaultClients.CreateKeyClient`: the managed identity (`AZURE_CLIENT_ID`) in production, and with `KeyValues:Protection:Emulator` Lowkey Vault, which production refuses. The project references `KeyValues.Azure.KeyVault` for it.
- `KeyVault` without a valid vault address stops the start, in every environment and whatever kinds are on. It names a vault that isn't there, and the first certificate must not be the one that finds out.
- An unknown kind stops the start too.

### 2. A readable key is refused outside development

A new `CertificateAuthorityOptionsValidator` (registered by `AddCertificateAuthority`, which knows the environment) joins the checks of `MachineAuthenticationOptions` at the start. Outside `Development`, while `Certificate` or `CertificateAndApiKey` is on, the start fails when:

- the kind isn't `KeyVault`: every other kind keeps the authority's private key readable outside a vault;
- `MachineAuth:IsCertificateHeaderFromClientAllowed` is `false`: machines would get certificates that can never sign in.

Both messages name the other way out, which is to turn the kinds off with `MachineAuth:DisabledCredentialKinds`. That matters because no kind is turned off by default: a deployment that never used certificates has to say so, or set up the vault. **This stops the start of such deployments with this version**, so the docs and the pull request say it.

Production today (`Cosmos`, both kinds off) starts as before.

### 3. One authority, also when two instances start at once

`KeyVaultCertificateAuthorityProvider`:

1. Read the active authority of the kind `KeyVault`. When there is one, use it.
2. Create a key version, and sign the certificate with it.
3. Store the certificate with the version `kv.1`, so with the id `cau.kv.1`, by a conditional create.
4. Read the authority back. When it names another key, another instance was faster: use its key, and disable the own key version (best effort, with a log line).

The id is fixed per generation, so there is one winner. It isn't `cau.1`, which the local authority uses.

- **The own key is recognized by its identifier, not by the conflict.** The Cosmos DB SDK repeats a create whose answer got lost, and the repeated one gets `409` for the instance's own record. Disabling the key on every conflict would then disable the authority's key.
- **A failure after step 2 disables nothing**, for the same reason: a create that timed out may have been stored. It leaves an unused key version and a warning that names it, and the next certificate tries again.
- Within one instance, creation runs one at a time.

*Considered:* a claim in Cosmos DB before the key is created (the direction in 424-438, and the CodeRabbit plan). It saves an unused key version, but a crash after the claim blocks every certificate until an operator clears it, or needs an expiry, which brings the race back. An unused, disabled key version costs nothing and nothing trusts it.

### 4. Trust only what belongs to the kind

`ICertificateAuthorityStore` gets the kind as a parameter of both reads: `GetActiveRecordAsync(CertificateAuthorityKind)` and `GetAllCertificatesAsync(CertificateAuthorityKind)`.

- `KeyVault`: only records with a `KeyVaultKeyIdentifier`.
- `Cosmos` and `Configuration`: only records with a PKCS#12. `GetActivePkcs12Async` follows the same rule.

So an old `cau.1`, or one that an instance of the previous version writes during a deployment, is never trusted and never picked as the active authority.

The partition holds a handful of records, so the store reads them and filters in code. No query depends on whether a missing value is stored as `null`.

### 5. The caches

Both providers share a base class, `CertificateAuthorityProvider` in `Access.Certificates`, with the caches, the lock and the rule for `IsAutoBootstrapEnabled`. A provider only loads and creates.

- `FindActiveAsync()` is new in `ICertificateAuthorityProvider`. It returns `null` when there is no authority, and never creates one. `GetActiveAsync()` may create one, and only issuing a certificate calls it.
- "No authority" and an empty trust list are kept for 30 seconds instead of `RefreshInterval`. The instance that creates the authority drops both at once.
- Before it creates an authority, a provider reads the store again, past the cache. An error of that read stops it.
- `CachedAsync<T>` (`src/Libraries/Utils/Async`) gets a constructor whose time to live depends on the value. `Invalidate()` also covers a load that is still running: today such a load can put the old value back after the invalidation.

### 6. The public endpoint only reads

`GET v1/access/certificate-authority` stays anonymous, since the certificate is public, and never creates anything. It answers `404` with an `ErrorResponse` (`ErrorCode` `NotFound`):

- while the deployment turns both certificate kinds off, without reading the store;
- while no certificate has been issued yet.

`sform account ca` and the admin UI already show the message of an `ErrorResponse`, so they need no change. The OpenAPI document declares the `404`, and both SDKs are generated again.

### 7. The signature generator

`GetSignatureAlgorithmIdentifier` returns a copy of constant bytes (RSA PKCS#1 with SHA-256, SHA-384 or SHA-512), written once with `AsnWriter`. Another hash is an `ArgumentException`, as in `SignData`.

`SignData` stays synchronous. `X509SignatureGenerator` has no asynchronous variant, and it runs only when a certificate is issued, never when one is checked.

### 8. Tests

| Where | What |
|---|---|
| `Access.Certificates.Azure.KeyVault/test` (new, unit) | the wiring by kind; the checks at the start; the provider over a fake vault: one key version, a lost race, a repeated create of the own record, a failed store, a local authority next to it; the identifier equals .NET's for the three hashes; an authority and a leaf signed through the generator build a chain |
| `Access.Certificates.Azure.KeyVault/testint` (new, Lowkey Vault and the Cosmos DB emulator) | two service providers create at the same time: one record, one trusted authority, the loser's key version disabled; a local `cau.1` next to it isn't trusted; a certificate issued by one passes the validator of the other |
| `Access.Certificates/test` | `FindActiveAsync` creates nothing; the empty trust list is dropped after the creation; `CachedAsync` |
| `Access.Certificates/testint` | the store's reads by kind |
| `Api.Functions/test` | the endpoint: `404` without creating, `404` with both kinds off and no read, `200`; the `404` in the OpenAPI document |

The two cases of the automation suites that download the certificate (`ACC-TLS-01` of the CLI, `SET-MAC-02` of the admin UI) get `[CertificateKinds]`, because a deployment without these kinds now answers `404`.

`Platform.Storyteller.CosmosDb.yml` runs the new suites.

### 9. Documentation

`docs/Platform/Storyteller/authentication.md` gets a section on the certificate authority: the kinds, the settings, the checks at the start, creation, trust, the endpoint, and what an operator does before certificates are enabled (look for `cau.1` in the database and delete it). `docs/github/workflows.md` and `CLAUDE.md` follow the workflow.

## Out of Scope

- The settings of production: `Kind` = `KeyVault`, the front end and the header (section 5 of the spec of 424-461, its fourth pull request). Until then production keeps both kinds off, and with this change nothing creates an authority there.
- Deleting a `cau.1` that production may hold. That is a step of the operator in the rollout of 424-461.
- One document per machine certificate (424-437, 424-439), and what the validator accepts (section 4 of that spec).
- Rotation of the authority and an HSM-protected key. The ids (`kv.2`) are ready for a second generation.
