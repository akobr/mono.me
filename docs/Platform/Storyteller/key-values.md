# Key/Value Pairs

Storyteller stores named values that configurations and applications share: endpoints, switches, connection strings, API keys. Every pair belongs to one organization, project and view, like configurations, schemas and templates. Public pairs are plaintext; secrets are envelope-encrypted with keys that live in Azure Key Vault. One catalog lists both kinds, and a configuration binds any of them with `@key`.

The spec is [Native Key-Value Storage](specs/2026-10-11%20Native%20Key-Value%20Storage.md). Phase 1a (storage, the Standard level, lifecycle, import and export, binding) is reviewed in [Phase 1a of Native Key-Value Storage](specs/reviews/2026-10-12%20Phase%201a%20of%20Native%20Key-Value%20Storage.md), Phase 1b (the project policy, the HSM, BYOK and client-side levels, references, rotation, secret delivery, audit and usage) in [Phase 1b of Native Key-Value Storage](specs/reviews/2026-10-13%20Phase%201b%20of%20Native%20Key-Value%20Storage.md), Phase 2 (the API, the SDKs) in [Phase 2 of Native Key-Value Storage](specs/reviews/2026-10-13%20Phase%202%20of%20Native%20Key-Value%20Storage.md), Phase 3 (the CLI) in [Phase 3 of Native Key-Value Storage](specs/reviews/2026-10-13%20Phase%203%20of%20Native%20Key-Value%20Storage.md), and Phase 4 (the admin UI) in [Phase 4 of Native Key-Value Storage](../ui.admin/specs/reviews/2026-10-13%20Phase%204%20of%20Native%20Key-Value%20Storage.md).

## Identity

A pair is identified by **organization + project + view + key**. Views are isolated: the same key in two views is two pairs with their own values and histories.

### Keys

A key is a binding path: segments of letters, digits and `_` that start with a letter or `_`, joined by `.`, at most 128 characters (`^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$`). `db.password` and `api_v2.host` are keys; `db-password` and `1st.key` are not, because the binding language could not address them. Every key can therefore be written as `@db.password` in a configuration.

Keys keep their casing but are unique case-insensitively. `DB.Password` and `db.password` are the same pair, shown with the casing of its first write. A key that breaks the rule is refused with `400 InvalidKey`.

### Values

A value is a string of at most 24,576 bytes in UTF-8 (`400 ValueTooLarge` otherwise; `400 ValueRequired` when it is missing). The empty string is allowed. An optional content type of up to 255 characters (`400 InvalidContentType` otherwise), such as `text/plain` or `application/json`, tells clients how to render the value; it is not validated.

Two content types mark a **reference**: `application/vnd.2s.secret-reference` and the Azure App Configuration format `application/vnd.microsoft.appconfig.keyvaultref+json;charset=utf-8`. A reference is a public pair whose value points to a secret in the customer's own vault. The platform never resolves it; the consuming application does, with its own identity.

### Protection levels

| Level | Where the value is | Who reads it | Server-side features |
| --- | --- | --- | --- |
| `Public` | Plaintext in Cosmos DB | Every reader of the project | All |
| `Standard` | Envelope-encrypted in Cosmos DB; the data key is wrapped by a software key of the project in a Standard vault | Callers with secret rights | All |
| `Hsm` | As Standard, with an RSA-HSM key of the project in Key Vault Premium, or in the organization's own Managed HSM | Callers with secret rights | All, plus key rotation on the platform's side |
| `Byok` | As Standard, with the customer's own key in the customer's vault and tenant | Callers with secret rights, while the customer allows it | All, plus the customer's revocation and the customer's own audit log |
| `Hyok` | A JWE document the client encrypted for the project's recipients; the platform cannot read it | Holders of a recipient's private key | Storage, versions, listing, binding of the document. No preview, diff or server-side level change |

Everything except `Public` is a secret. The level is chosen when a key is created and is required then, so a secret never becomes public because a client left the field out. An update without a level keeps the level. The [project policy](#project-policy) decides which levels a project allows; a level it does not allow answers `409 ProtectionNotAllowed`. Before the project, the deployment may [turn a level off](#levels-a-deployment-turns-off), and the [plan of the organization](#levels-and-the-plan) may not include it.

A write that turns a public pair into a secret or a secret into a public pair needs secret rights, because the old versions keep their old level until they expire.

### Changing the level of a key

`ProtectAsync` (`POST …/key-values/protect` in Phase 2) moves keys between the server-side levels `Standard`, `Hsm` and `Byok`: the current value is decrypted and written again under the target level as a **new version**. Older versions keep their level until they expire, so the history shows both. It takes a list of keys or a prefix, and each key gets its own outcome. `Public` and `Hyok` cannot be reached or left this way (`NotAllowed`, `ReprotectNotPossible`): they need a new value from the client through a normal write.

### Levels a deployment turns off

A deployment can turn `Hsm`, `Byok` and `Hyok` off for every project, whatever the policies say. `Public` and `Standard` belong to every deployment. A level is off when one of these says so:

- **The app settings.** `KeyValues:DisabledProtections` lists the levels; it is empty by default, and any other name stops the start. It holds from the first request on, and a change needs a restart.
- **The platform, while the API runs.** The section `Availability` of the API's own configuration turns more levels off within one poll and without a restart, for example when a vault has a problem. It never turns on what the app settings turned off. See [What the platform turns off](own-configuration.md#what-the-platform-turns-off).

The stored values and their keys are kept, and everything works again when the level is on again. Until then nothing encrypts or decrypts a value of the level:

| Refused with `409 FeatureNotOffered` | Still works |
| --- | --- |
| Create or change a pair of the level | List the pairs, read their metadata and their versions without the values |
| Reveal a value, also of an old version, or compare two | Delete, restore and delete permanently |
| An export with secrets that has such a value | An export without the values of secrets |
| An import with a value of the level (`400 ImportInvalid`, the item with this code) | An import of an item without a value |
| `protect` to the level | `protect` between the other levels. A key that would leave the level gets the outcome `Failed` with this code |
| A resolved configuration that binds such a value, for a caller who may read secrets: the whole read fails | Every other configuration, and the effective one with its bindings as text |
| Allow the level in a project, verify the customer's key, rotate the HSM key | Save a policy that allows the level already, or turn it off there |

- **It works at once**, also for a value in the memory of an instance: the check comes before [the cache](#envelope-encryption).
- **An application that polls** a resolved configuration gets the `409` and never a `304`, because the tag of the document names the levels that are off. One that uses the .NET provider keeps the document it applied and logs the failure.
- **The hourly maintenance** leaves the level alone. A re-wrap that is under way waits, and the re-wrap that a new key version of another level needs waits with it.

### Levels and the plan

While the deployment uses [plans](plans.md), the levels `Hsm`, `Byok` and `Hyok` are features of the organization's plan. Without the feature, everything new answers `409 FeatureNotInPlan`: allowing the level in a project that doesn't have it yet, a new secret of the level, a deleted one written again, and a change to the level. In an import, each such item has this code.

Existing secrets go on without an end: they can be read, changed, rotated, deleted and restored, and the policy that allows their level can still be saved.

For something new, the order of the checks is always the same: the deployment, the plan, then the policy of the project. Protecting several secrets at once checks the level before it looks at them, so the request is refused also when some of them have the level already.

## Project policy

`KeyValuePolicy` lives on the project's access point (the `core` container, next to the machine authentication policy). A change of what decides who gets secrets and how (the levels, the default level, the machines that get secrets, the HSM backend and rotation interval, the customer key and the recipients) is also recorded in the [access audit](access-audit.md) as `KeyValuePolicyChanged`, in the same transaction as the policy; key versions, health and rewraps are not. The key/value reads and writes use a copy that each API instance caches for a minute; the policy endpoints (`GET …/policy`, the recipients) and every change of the policy read the stored policy (`IKeyValuePolicyStore.GetCurrentAsync`) and refresh that copy, so an instance with an older copy never shows it nor rejects the current `Version` as stale. Without a stored policy the defaults apply: `Public` and `Standard` allowed, `Standard` the default secret level, and secrets for every machine whose scopes allow it. A policy is stored when an Administrator first changes it, or when the project's first Standard write records the Standard key in it.

| Member | Meaning |
| --- | --- |
| `AllowedProtections` | The levels a write may use; `Public` can never be removed. Disabling a level that keys of the project still carry (active or deleted) fails with `409 ProtectionInUse` and the counts per view |
| `DefaultSecretProtection` | A secret level the clients offer as default; it must be allowed |
| `SecretDeliveryKinds` | The setting "Only these machines get secrets": `Certificate`, `Federated`, both, or empty for every machine whose scopes allow it, the default (see [Only these machines get secrets](#only-these-machines-get-secrets)) |
| `SecretDeliveryOptions` | Read-only: for each of the two kinds, whether it can be chosen now, and why not |
| `RequireMtlsForSecretDelivery` | Computed, for older clients: `true` while `SecretDeliveryKinds` is not empty |
| `Standard`, `Hsm.Key` | Read-only: the project's key-encryption keys (`KeyId`, versionless), their `CurrentKeyVersion`, `NextRotationAt` and when the platform last read them (`CheckedAt`). `Standard` is recorded by the project's first Standard write (a create, an update, a protect or an import), an Administrator allowing the level again, a rotation, or the daily check; `Hsm.Key` when the level is enabled, by a rotation, or the daily check |
| `Hsm.Backend`, `Hsm.RotationInterval` | `KeyVaultPremium` or `ManagedHsm` (read-only), and how often the platform rotates the HSM key |
| `Byok` | The customer's key: `KeyUri` (versionless) and `TenantId`, plus the read-only `VerifiedAt`, `CurrentKeyVersion`, `Health`, `LastCheckedAt`, `LastError` |
| `Recipients` | The RSA public keys that client-encrypted values are made for |
| `Rewrap` | Read-only: the re-wrap in progress after a rotation |
| `Version` | Optimistic concurrency: an update with `ExpectedVersion` fails with `409 PolicyVersionMismatch` when it is stale |

Readers see the policy; Administrators change it (`IKeyValuePolicyService`: `UpdateAsync`, `VerifyByokAsync`, `RotateAsync`, the recipient methods). Every change by an Administrator is audited: `UpdateAsync` writes a `PolicyChange` event, a rotation `Rotate`, a verification of the customer key `ByokVerify`, and the recipient methods `RecipientAdded`, `RecipientChanged` and `RecipientRemoved`. The platform's own updates of the read-only members (the first Standard write and the daily check record the keys, a re-wrap its progress) write no `PolicyChange` event and stamp `Modified` with the `System` actor; a re-wrap writes its own `Rewrap` event, and a customer key that becomes unavailable a `ByokUnavailable` event. They raise `Version` too, so a client that holds the previous version gets `409 PolicyVersionMismatch` and reloads. Enabling a level has requirements:

- `Hsm`, `Byok` and `Hyok`: the deployment [offers the level](#levels-a-deployment-turns-off) (`409 FeatureNotOffered`), and the [plan of the organization](#levels-and-the-plan) includes it (`409 FeatureNotInPlan`).
- `Hsm`: an HSM provider is configured; the project's HSM key is created and recorded, and the backend is noted.
- `Byok`: the customer key is set and verified (`VerifiedAt`), otherwise `409 ByokNotConfigured`.
- `Hyok`: at least one enabled recipient.

### The HSM level

One RSA-HSM 2048 key per project, named `hsm-` plus the same 32 hex characters as the [Standard key](#the-standard-level-and-key-vault) (with the project's instance), in the Premium vault `AzureKeyVaults:{KeyValues:Protection:Hsm:VaultName}` (`premium` by default), or in the Managed HSM of the organization when `KeyValues:Protection:OrganizationManagedHsms:{organization}` names one (the binding is by the organization's name, so a purged organization keeps its name until an operator removes it: [Deletion](access.md#the-name)). Managed HSM pools are provisioned by hand (the pool, the security domain with a 3-of-5 quorum, the local roles `Managed HSM Crypto Officer` and `Managed HSM Crypto User` for the platform identity). RSA-2048 is the default because HSM RSA-3072 allows 500 operations per 10 seconds per vault, RSA-2048 2,000. Lowkey Vault has no HSM-protected keys, so emulator mode creates software keys for this level too.

**A key of its own.** The Standard and the HSM level of a project never share a key. A Premium vault holds software keys and HSM keys, so one vault can serve both levels (production does it), and then only the prefix of the name (`KeyNamePrefix`, `kek-` and `hsm-`) keeps the two keys apart. The API refuses to start with the same prefix (compared without case) for two levels in the same vault, also when a Managed HSM entry names that vault, and in emulator mode too.

**Only a hardware key.** Outside emulator mode the provider checks the type of the level's key when it creates, reads or rotates it, and after a wrap with a version that it hasn't checked yet. A key that is not `RSA-HSM` (one that somebody created by hand under the name, or a software version added to it) is refused: the call answers `501 ProtectionNotConfigured` ("… its key is not protected by hardware."), nothing is stored, and the API logs an error with the name, the version and the type of the key. What such a key locked before still opens, because an unwrap uses the version that the envelope names. The log line of a new key (`Created the Hsm key-encryption key …`) tells its type and its HSM platform; platform `2` is the one Microsoft lists as FIPS 140-3 Level 3 ([About keys](https://learn.microsoft.com/en-us/azure/key-vault/keys/about-keys)).

**Before 424-597** the HSM level used the prefix `kek-` as well. In a deployment with one vault for both levels, whichever level came first in a project created the key, and the other one took it, so HSM secrets could be locked with the project's software key. After the upgrade the API repairs this by itself: the next hourly check of a project whose policy records such a **former key** creates the `hsm-` key, records it and re-wraps every stored version ([below](#rotation-and-re-wrap)). The rules for the upgrade:

- With one vault for both levels, set `KeyValues:Protection:Hsm:KeyNamePrefix` to `hsm-` as a setting before the upgrade, and keep it. The value is the default of the new build, but an older build has the default `kek-`: without the setting, a rollback finds the software key again, takes it for a new version and moves the HSM secrets back to it.
- Upgrade soon after that. The old build doesn't know former keys: with the new prefix, its check of a project that used the level looks for a key that doesn't exist yet and fails (`404` in the log), until somebody writes an HSM secret there.
- A deployment that set the prefix `kek-` itself (or the same prefix for both levels) has to change it, or the new build doesn't start.
- A deployment whose HSM level has a vault of its own (a second Premium vault, or a Managed HSM) never mixed the keys up, but the new default renames its keys too: every project gets an `hsm-` key, and its versions are moved to it. To keep the present names, set the prefix `kek-` for the HSM level before the upgrade.
- Afterwards, look for versions that still name a `kek-` key ([the query of the runbook](../Deployment/runbook-azure-production.md#a-key-of-its-own-for-the-hsm-level), step 4). **Rotate now** for HSM moves what is left in a project.

A re-wrap changes the key that locks a secret's data key, not the data key or the ciphertext. The former wrapping stays in the backups of Cosmos DB until they expire, and the software key stays in use for the Standard level. Whoever needs a secret that only a hardware key ever protected writes a new secret after the move.

### The BYOK level

The customer's key stays in the customer's vault and tenant. The platform reaches it as a **multi-tenant Entra application** (`KeyValues:Protection:Byok:ClientId`) whose federated credential is the Functions' **user-assigned managed identity** (`ManagedIdentityClientId`): `ClientAssertionCredential` exchanges the managed identity's token for `api://AzureADTokenExchange` for a token of the customer's tenant, so no client secret exists. Setup, as the admin UI and the CLI show it (`GetByokSetup`):

1. The customer's administrator consents to the application (`https://login.microsoftonline.com/organizations/adminconsent?client_id=…`), which creates its service principal in their tenant.
2. The customer grants that service principal **Key Vault Crypto Service Encryption User** on the key, and lets the platform reach the vault: an approved private endpoint, or a firewall rule for the platform's static egress IP.
3. An Administrator sets `Byok.KeyUri` and `Byok.TenantId` in the policy; the key version in the URI is dropped.
4. `VerifyByokAsync` checks that the key is enabled, RSA of at least 2048 bits, allows `wrapKey` and `unwrapKey`, and that a wrap and unwrap round trip of 32 random bytes works. It records `VerifiedAt`, `CurrentKeyVersion` and `Health`; a failed check answers `424 CustomerKeyInvalid`.

When the customer disables or deletes the key, or removes the role, the vault answers 401, 403 or 404 and every BYOK read of an uncached version, write and binding of the project fails with `424 CustomerKeyUnavailable`. The daily check records `Health = Unavailable` with the error and writes a `ByokUnavailable` audit event once. An instance of the API that has decrypted a value keeps it in memory until nobody has read it there for `KeyValues:Protection:Byok:CacheDuration` (5 minutes), and each read starts these 5 minutes again. So after the customer revoked the key, a value that is read more often than that can still be delivered, for as long as the instance runs. A `CacheDuration` of `00:00:00` turns the cache off: every read then asks the customer's vault, and a revocation works at once. The operator can stop the cached values too, for the whole deployment: a level that is [turned off](#levels-a-deployment-turns-off) is refused before the cache is asked. A conditional resolved read that answers 304 from a dependency manifest decrypts nothing, so a poller can keep getting 304s for up to `ConditionalReads:ManifestLifetime` (5 minutes) more; it receives no plaintext it did not already hold ([conditional reads](inheritance.md#conditional-reads)). The customer rotates the key; the daily check notices the new version and starts a re-wrap, and the customer must keep the old version enabled until the re-wrap is complete. Wrap and unwrap operations on the customer's key are billed by Azure to the customer. The Byok settings cannot be removed or changed while the level is allowed (`409 ProtectionInUse`).

### The client-side level (HYOK)

Values are encrypted before they reach the platform, for the RSA public keys registered as the project's recipients, and only the holder of a recipient's private key reads them. The format is JWE General JSON Serialization (RFC 7516): `A256GCM` content encryption, one `RSA-OAEP-256` entry per recipient with the recipient id as `kid`, and the protected header with `cty` and `2s` = `{organization}/{project}/{view}/{lower-cased key}`. The server validates a document without decrypting it: the format, `enc`, the place, and that every `kid` is an enabled recipient (`400 InvalidClientEncryptedValue`, `400 UnknownRecipient`); the recipient ids are stored for display.

Recipients are RSA keys of at least 3072 bits, added as PEM or JWK, at most 20 per project, with an id of 1 to 64 letters, digits, `_` or `-` (generated when missing). The last enabled recipient cannot be disabled or removed while `Hyok` is allowed. Adding a recipient does not give it access to existing values, and removing one does not take access back: the values have to be encrypted again by a client that holds a recipient's private key.

The project `KeyValues.ClientEncryption` (no dependencies beyond the BCL) has `ClientSecretEncryptor.Encrypt(value, recipients, place)`, `ClientSecretDecryptor.Decrypt(jwe, recipientId, privateKey)`, `JweDocument.Parse` and `RsaPublicJwk` for the key formats. The C# SDK, the CLI and the TypeScript SDK build on it in the next phases.

### References

A reference is a public pair with the content type `application/vnd.2s.secret-reference` and a value `https://{vault}.vault.azure.net/secrets/{name}[/{version}]` or the shorthand `kv://{vault}/{name}[/{version}]`, or with Azure App Configuration's `application/vnd.microsoft.appconfig.keyvaultref+json;charset=utf-8` and its `{ "uri": … }` document. The shape is checked on write (`400 InvalidSecretReference`); a reference on a secret level is refused too, because the platform never resolves a reference. A binding inserts the value as the text it is, and the consuming application resolves it with its own identity.

## Rotation and re-wrap

The Standard and HSM keys carry a Key Vault rotation policy (`RotationInterval`, 365 days by default), and an Administrator rotates now with `RotateAsync` (`POST …/policy/rotate`), which also starts a **re-wrap**. New writes always wrap with the current key version. A re-wrap (`IKeyValueMaintenanceService.RewrapAsync`) finds every envelope of the level whose key id is not the current version, unwraps its data key with the old version and wraps it with the new one; the ciphertext does not change. The patch keeps the item's `ttl` (Cosmos counts it from the last write) and skips items that changed meanwhile. Such an item still has its former envelope (in the history, when a write moved it there), so the re-wrap stays open with their number in `Remaining`, and the next hourly run finds them; an item that is gone doesn't count. Progress is in `KeyValuePolicy.Rewrap`, which holds one re-wrap: while one is open, the daily check leaves a new key version of another level alone, and starts its re-wrap once the open one is done. Old key versions are never disabled; an unused HSM key version stops costing after 30 days.

`KeyValueProtectionTimer` (hourly) runs `IKeyValueMaintenanceService.RunAsync`: for every project with a stored policy, the daily key check (at most once per 20 hours) and then the pending re-wrap. A project gets a stored policy with its first Standard secret at the latest. The check makes sure of the free Standard key (a Standard key the policy does not know yet is recorded at the next run, however recently the other keys were checked), reads the current version of the HSM key once the level was enabled, records the customer key's health, and starts a re-wrap when a version changed. Timer triggers need `AzureWebJobsStorage`; the Functions host keeps serving HTTP when that storage is missing locally, and only the timers fail to listen.

**A former key.** When the provider names another key for a level than the policy records, in the same vault, the recorded key is a former one: the level got another `KeyNamePrefix`. The next hourly run then creates the key of the new name, records it and starts the re-wrap that moves every stored version, without waiting for the 20 hours. It does so also in a project that no longer allows the level, because older versions keep it until they expire. It waits while the deployment has turned the level off, while a re-wrap of another level is open, and in a deleted project. An Administrator who allows the level again in the meantime changes nothing: the former key stays recorded until the run replaces it together with the re-wrap. While it waits for another re-wrap, the API logs a warning that names the project and the other level; when it replaces the key, another warning names the project and both keys. **Rotate now** creates and records the new key at once, and the stored versions move with the next hourly run. A recorded key in another vault (an organization that got its own Managed HSM) is not a former key, and nothing moves by itself.

**So never change a `KeyNamePrefix` without a reason.** It holds for both levels and for the whole deployment: the next hourly run gives every project that uses the level a new key and re-wraps all its versions, and a prefix that is changed back moves them again. Each new HSM key costs money. The former keys stay in the vault, and the purge of a project deletes only those that it can still name: the recorded keys, the names of the present prefixes, and the former `kek-` names of the HSM level.

**One re-wrap at a time.** A rotation replaces an open re-wrap of the other level, whose versions then stay under their former key until that level's next rotation. So don't rotate the other key of a project before its re-wrap is complete (`KeyValuePolicy.Rewrap`, **Settings → Secrets**).

**One key doesn't stop the others.** A Standard or HSM key whose check fails (a missing right, a timeout, a software key under the HSM name) keeps its record, and the API logs `The key/value maintenance of {Organization}.{Project} failed for the {Protection} key` as an error; the check of the other keys and an open re-wrap go on. A customer's key whose check fails, for whatever reason, gets `Health = Unavailable` with the error, and doesn't stop the others either. A former key or a Standard key that the policy doesn't know yet is tried again at every hourly run, any other key at the next daily check.

**One version doesn't stop the others.** A version that can't be moved keeps the re-wrap open with `LastError`, and the next hourly run tries it again. The log has a warning for each such version. When the reason is not one that the platform knows (a missing right on the key, a timeout, a defect), it also has one error per run, `The re-wrap of the {Protection} secrets of {Organization}.{Project} is not complete: a stored version failed unexpectedly`, which [error reporting](error-reporting.md) sends on.

## Secret delivery

A secret value is delivered by a reveal, a secret version or diff, an export with secrets, or a resolved configuration with secret bindings. A secret is written by a set or delete of a secret, a change to or from a secret level, a restore or protect of secrets, or an import with secrets. `request.GetSecretRightsAsync` decides both once per request, as `CanReadSecrets` and `CanWriteSecrets`:

| Caller | Reads secrets (`CanReadSecrets`) when | Writes secrets (`CanWriteSecrets`) when |
| --- | --- | --- |
| User | The role is `ContributorWithSecrets` or higher on the project. No scope gives it. HTTPS with the bearer token | The same role |
| User through an [actor](access.md#actors) under `NoSecretReveal`: a Storyteller user token, such as the MCP server's | Never, whatever the role | The role, as for the user, but never under a [write consent](access.md#what-a-write-consent-allows) |
| User whose sign-in is not recent: older than `Auth:StepUp:MaxAge`, under the [step-up](authentication.md#recent-sign-in-step-up) | Never, until the user signs in again | Never, until the user signs in again |
| Machine | The scope `Secrets.Read`, unless the project limits its secrets to other kinds of machines (see [Only these machines get secrets](#only-these-machines-get-secrets)) | The scope `Secrets.Write`, with the same limit |

A machine's scope counts when it is stored on the machine and carried by its credentials, in every build (see [Scopes of machines](authentication.md#scopes-of-machines)). Debug builds (`DEV_AUTH`) skip the role check of users, so there every user has both rights; an actor's `NoSecretReveal` still takes the read right away there. Creating a machine with `Secrets.Write` adds `Secrets.Read`. Neither adds a `Configuration.*` scope, and a machine needs `Configuration.Read` or `Configuration.Write` to call the key/value routes at all (see [Who may do what](#who-may-do-what)). Only a user with `ContributorWithSecrets` gives a machine a `Secrets.*` scope.

Responses with a secret value are `Cache-Control: no-store`. The rights are also the request's ambient caller (`KeyValueCallerContext`), which the audit trail and the usage meters use for binding reads.

When an actor's `NoSecretReveal` takes the read right away, it is reported only when the role gives it, because only there does the actor make the difference. A resolved configuration leaves the secrets unbound, carries the header `X-2S-Secrets-Withheld: actor-restricted`, and gets a tag of its own, which the person's direct reads never share (see [The tags](inheritance.md#the-tags)). Explicit reads of secret values answer `403 ActorRestricted` (see [Restrictions of actors](authentication.md#restrictions-of-actors)). Writes are not affected: the user keeps the write right of the role. An actor that writes under a [write consent](access.md#what-a-write-consent-allows) is the exception: it never writes or deletes a secret pair (`403 WriteConsentNotEnough`), whatever the role. A user whose role gives no secret reads gets no header and `403 AccessDenied`, as on a direct call. The restriction holds in every build (see [Actors](access.md#actors)).

When the [step-up](authentication.md#recent-sign-in-step-up) takes both rights away, because the user's sign-in is older than `Auth:StepUp:MaxAge` (10 minutes by default, on by default under AuthKit), each is reported only when the role gives it. A resolved configuration leaves the secrets unbound, carries the header `X-2S-Secrets-Withheld: step-up-required`, and gets a tag of its own, so the first read after a new sign-in that sends the tag it had, or no condition, is a `200` with the secrets (`If-None-Match: *` matches any tag and still answers `304`, see [The tags](inheritance.md#the-tags)). Explicit reads of secret values (a reveal of a secret, a secret version or diff, an export with secrets) and writes of a secret (a set or delete of a secret, a change to or from a secret level, a protect, an import with secrets) answer `401 StepUpRequired`, with the window in `Details.MaxAge` and the `WWW-Authenticate` challenge; public reveals and public writes are answered. A restore or purge answers `200`, and each secret key it could not write gets the outcome `Forbidden` with `ErrorCode` `StepUpRequired` and the message of the step-up instead of `AccessDenied`, so the client knows that a new sign-in helps. A permanent delete and a purge remove every version, so a key counts as a secret there when any of its stored versions is one, also when its current version is public. An import checks the plan first (`401 StepUpRequired`, nothing written); an item that became a secret after the plan, which the import then refuses alone, gets `ErrorCode` `StepUpRequired` in the result, and the items written before it stay written. For reads the actor comes first: through an actor under `NoSecretReveal`, the answer stays `ActorRestricted`. The step-up holds in every build when `Auth:StepUp:Enabled` is set, and Debug builds leave it off otherwise. Machines are never affected.

A machine's own certificate is checked on every call against the machine access document in Cosmos (`CosmosClientCertificateStore`, partition `{project}.access`, not cached), so a certificate issued or renewed on one instance authenticates on every other one and survives a restart, and deleting the machine revokes it, on another instance as soon as its read sees the delete. A shared certificate has a document of its own, whose lookups are cached for up to 5 minutes, and stays valid for the other machines when one of them is deleted, until it is revoked itself. `TransportSecurityMiddleware` refuses plain HTTP outside Development (`400 HttpsRequired`, with `X-Forwarded-Proto` honoured behind the platform's proxy) and sends `Strict-Transport-Security`.

### Only these machines get secrets

By default, every machine with the scope `Secrets.Read` or `Secrets.Write` gets the secrets of its project. An Administrator can limit that with the setting **Only these machines get secrets** (`SecretDeliveryKinds` of the [project policy](#project-policy)). It has two boxes, and nothing is ticked at first:

- **Machines with a certificate** (`Certificate`): machines that prove who they are with a client certificate (mTLS), the credential kinds `Certificate` and `CertificateAndApiKey`. A project can use them only where the deployment offers these kinds; the hosted platform does not yet.
- **Federated machines** (`Federated`): machines that sign in with a short-lived token of the service they run in, such as GitHub Actions or Kubernetes, and hold no secret of their own (see [Machine access with workload identity federation](authentication.md#machine-access-with-workload-identity-federation)).

| Ticked | API key | Client credentials | Federated | Certificate, with or without an API key |
| --- | --- | --- | --- | --- |
| nothing (the default) | yes | yes | yes | yes |
| Machines with a certificate | no | no | no | yes |
| Federated machines | no | no | yes | no |
| both | no | no | yes | yes |

The table is the same for reads and for writes. A machine still needs its scope, `Secrets.Read` or `Secrets.Write`, and people are never affected.

- **What the API checks.** The request, never the kind that is stored on the machine: the validated client certificate of the call (`PresentingCertificateThumbprint`), or the validated token of a federated machine.
- **When a box can be ticked.** One of its kinds must be enabled in the project's [machine authentication policy](authentication.md#machine-authentication-policy) and offered by the deployment, otherwise the update answers `409 SecretDeliveryKindNotAvailable`. `SecretDeliveryOptions` of the policy says it for each box: `Available`, `NotEnabledInProject` or `NotOffered` (the deployment [turned its kinds off](authentication.md#machine-authentication-policy)). Unticking always works. A box that is ticked already is not checked again, so other changes of the policy still save.
- **When the last kind of a ticked box goes away**, because the project turns it off or the deployment stops offering it, the box stays ticked and the secrets stay closed. Turning off a kind never opens secrets to other machines. The clients warn about such a box; an Administrator unticks it, or enables a kind for it again.
- **What an AI assistant can't do.** Through an [actor](access.md#actors) under `NoSecretReveal`, nobody can give the secrets to more kinds of machines, whatever their role. `403 ActorRestricted` refuses an update of the policy that does (unticking the last box, ticking the second one, or moving from one to the other), and the enabling of a credential kind when that would give the secrets to machines the project already has. Limiting the secrets further is allowed.

**What a refused machine gets.** The API names the setting only for a right the machine has, because only there does the setting make the difference:

| Ticked | Header `X-2S-Secrets-Withheld` of a resolved configuration | Error of an explicit request |
| --- | --- | --- |
| Machines with a certificate, or both | `mtls-required` | `403 MtlsRequired` |
| Federated machines | `federation-required` | `403 FederationRequired` |

A resolved configuration of a machine with `Secrets.Read` leaves the secrets unbound and carries the header; a withheld secret inside an interpolation, a math expression or an argument of a function fails the read with `422` instead, without the header. Explicit reads (a reveal, a secret version or diff, an export with secrets) answer the error when `Secrets.Read` is withheld, and writes of a secret (a set or delete of a secret, a change to or from a secret level, a protect, an import with secrets) when `Secrets.Write` is withheld. A machine without the scope gets no header, and `403 AccessDenied` for an explicit request. A restore answers neither: each secret key it may not write gets the outcome `Forbidden` with `ErrorCode` `AccessDenied` in the result, whether the scope is missing or the setting leaves the machine out.

**Older clients and an older API.** `RequireMtlsForSecretDelivery` was the setting before there were two boxes. The policy still carries it, computed: `true` while a box is ticked. In an update that sends only this member, `false` unticks both boxes, and `true` ticks **Machines with a certificate** when nothing is ticked (`409` where that box can't be ticked) and changes nothing otherwise. A client that knows `SecretDeliveryKinds` sends both members, so an API from before the setting still closes the secrets; two members that contradict each other answer `400 InvalidSecretDelivery`, and so does an unknown kind, or one string with several kinds (`"Certificate, Federated"`). An older API ignores `SecretDeliveryKinds` and answers without it, and its `true` means machines with a certificate only, so a client compares the answer with what it asked for and says when the setting was not applied. In a project without a stored policy, `true` is what an older API assumes anyway, so it stores nothing (the answer has `Version` 0), and after its upgrade every machine would get the secrets: `sform` and the MCP server say so and fail.

A policy stored before the setting keeps its meaning: `true` is **Machines with a certificate**, `false` is nothing ticked. A project that never stored a policy has nothing ticked; before the setting, such a project gave its secrets only to machines with a certificate. A project's first Standard secret stores the policy too, so a project that got one before the setting, and whose policy nobody changed, has **Machines with a certificate** ticked although nobody chose it; an Administrator unticks it once.

## Audit trail

Every secret-related operation writes a `KeyValueAuditEvent` into the organization's partition `{project}.audit` of the container `organizations`, id `kva.{time}.{guid}`, with `ttl` = `KeyValues:AuditRetention` (400 days): the operation, time, view, key, version, level, actor (an [`AuditActor`](audit-stamps.md#the-actor)), channel, correlation id (the Functions invocation id, also sent to Key Vault as `x-ms-client-request-id`) and a detail, never a value. A call through an [actor](access.md#actors) records the person with `Via` and the client app with `ViaClient`, and its binding reads are counted apart from the person's direct reads and from those of other client apps. Operations: `Create`, `Update`, `Delete`, `Restore`, `PermanentDelete`, `Purge`, `Reprotect`, `Reveal`, `Export`, `Import`, `PolicyChange`, `Rotate`, `Rewrap`, `ByokVerify`, `ByokUnavailable`, `RecipientAdded`, `RecipientChanged`, `RecipientRemoved`, and `ProjectSettingsChange`, which is no secret operation: the trail is the project's only one, so a change of the [project settings](access.md#project-settings) (`IProjectSettingsService`) is recorded here too, without a view or key, with the user's actor and channel (`System` for DbCreator) and a `Detail` of the versions and the changed parts (`v7→v8: Types.sbt, DefaultTimeZone`; names only, never values). The `Detail` of a `PolicyChange` names what changed, the machines that get secrets as `machines=any`, `machines=Certificate`, `machines=Federated` or `machines=Certificate+Federated`. Public writes are not audited. Every direct read of a secret's value is a `Reveal`: the pair read with `reveal` (`Detail` empty), a secret version read with `reveal` (`version {n}`), and each secret version a diff compares (`diff {from}..{to}`, one event per distinct secret version, written only after both sides resolved, so a diff that fails writes nothing). Exports and resolved configurations deliver secret values under their own operations: an export writes one `Export` event for all its secrets, and binding reads are counted as `BindingRead` (below), so a list of everyone who received a secret needs `Reveal`, `Export` and `BindingRead` together. Binding reads of secrets are counted per actor, key and hour in memory and written as one `BindingRead` event with `Count` by the usage flush. A conditional resolved read that answers 304 from a dependency manifest looks nothing up and counts no binding read; each caller still resolves at least once per `ConditionalReads:ManifestLifetime` on an instance. `IKeyValueAuditLog.QueryAsync` pages through the events, newest first, filtered by view, key, operation and time.

## Usage meters

`IKeyValueUsageRecorder` counts operations in memory (`reads.api`, `reads.binding`, `reveals`, `writes`, `kms.standard`, `kms.hsm`, `kms.byok`; a 304 from a dependency manifest counts none of them). `reveals` counts every secret value delivered: each `Reveal` event, each secret of an export and each secret binding read. `KeyValueUsageFlushService` writes them every `KeyValues:Usage:FlushInterval` (60 seconds) and on shutdown into the day document `kvu.{yyyy-MM-dd}` of the project (container `organizations`, the organization's partition `{project}.usage`, `ttl` 400 days). A crashed instance loses at most one interval. `KeyValueUsageSnapshotTimer` (daily at 00:10 UTC) counts the stored keys per level (`keys.public`, `keys.reference`, `keys.standard`, `keys.hsm`, `keys.byok`, `keys.hyok`), `versions` and `storage.bytes` of every project and writes them as gauges of the previous day. It finds the organizations through their access points in `core` (`CosmosOrganizationCatalog`).

`IKeyValueUsageService.GetReportAsync(from, to)` (at most 400 days) sums the counters and averages the gauges over the range (key-months for a calendar month). With `KeyValues:Pricing` configured (priced item → unit price; `reads` prices `reads.binding` and `reads.api` together per 10,000), the report also carries `EstimatedCharges`. Invoicing is out of scope.

## Storage

Pairs live in the shared container `organizations`, in the partition `{project}.kv.{view}` of their organization. Everything a request does with one view stays in that partition: a point read for a key, one single-partition query for a listing, and atomic transactional batches for writes.

| Item | id | Content |
| --- | --- | --- |
| Catalog item | `kv.{lower-cased key}` | The current version: key, protection, value or envelope, the `Created` and `Modified` [audit stamps](audit-stamps.md), `Deleted` while deleted |
| Version | `kvv.{lower-cased key}.{version}` | A version that is no longer current, with its own `ttl` |

Versions are separate items on purpose. A read of the current value costs about 1 RU whatever the history is, a listing loads catalog items only, and a new version costs one create and one replace in one batch. Embedding the history in the catalog item would make every read and every listing pay for it, and could not expire versions one by one.

The version items of one key are queried by the id prefix `kvv.{key}.` and carry `NormalizedKey` (the lower-cased key) for queries over many keys at once, such as the next-version lookup of an import.

### Lifecycle

| Operation | Effect |
| --- | --- |
| Create | Version 1, or one more than the highest version still stored, so numbering continues after an expired deleted key |
| Update | The current version becomes a version item with the rest of its lifetime as `ttl`; the catalog item gets `Version + 1`. The same value, content type and level is not written again, except for a secret written by a caller who may not read secrets (`CanReadSecrets` false): its value is never compared, so the write always makes a new version |
| Delete | Soft. The current version is written to history, and the catalog item gets the `Deleted` stamp and a `ttl` of 90 days (`KeyValues:DeletedRetention`). The key is not found by reads and listings unless they ask for deleted keys |
| Restore | The catalog item loses its deleted state and `ttl`, and the history item of the current version is removed again. **No new version** |
| Write to a deleted key | Continues the numbering; the old versions are still there |
| Permanent delete, purge | Every version item, then the catalog item. Nothing is left, and a new create starts at version 1 |

Versions expire 365 days after they were written (`KeyValues:VersionRetention`). The current version of an active key never expires. A deleted key expires with its catalog item; its versions keep their own expiry, so a create within a year of them continues the numbering.

The expiry is done by Cosmos DB TTL. The container `organizations` has TTL enabled without a default (`DefaultTimeToLive = -1`), so only items with their own `ttl` expire. `ContainerFactory` sets it when it creates the container, and the plain `2sInitDb` run of `DbCreator` applies it again on every start (see the [container settings](annotation-lifecycle.md#containers)); `core` has no TTL. **Turning it on also starts the expiry of configuration, schema and template history older than 365 days**, as their `ttl` has always said.

**A deleted organization, project or view.** Its pairs are neither read nor written while it is [deleted](access.md#deletion): the routes answer `404 OrganizationDeleted`, `ProjectDeleted` or `ViewDeleted` (a machine of a deleted organization or project gets `401`). The purge removes the key/value data with the rest. A project's purge removes the pairs of every view (`{project}.kv.{view}`), the audit trail (`{project}.audit`) and the usage counters (`{project}.usage`). A view's purge removes its partition `{project}.kv.{view}` and its events of the audit trail (those whose `View` is the view); the project's usage counters stay. Buffered usage increments and binding reads of a deleted target are dropped at the flush, and so are those of an earlier project of the same name (recorded before the access point's `CreatedAt`). The usage snapshot, the hourly maintenance and the policy list skip deleted targets, and the maintenance checks the target again right before it creates, rotates or re-wraps a key. The keys go in the purge's `Keys` stage ([Deleting the keys of a purged project](#deleting-the-keys-of-a-purged-project)).

### Concurrency

Every write replaces the catalog item with the ETag it read, and retries a conflict up to 8 times with a short random pause. A caller can also pass `ExpectedVersion`: `null` means no check, `0` means the key must not exist or must be deleted, and any other value must equal the current version (`412 KeyValueVersionMismatch` otherwise, without a retry). A key that is contended beyond the retries answers `409 KeyValueBusy`.

## Envelope encryption

A `Standard` (later also `Hsm` and `Byok`) version is encrypted on the server:

1. A random 256-bit data key and a random 96-bit nonce are generated for the version.
2. The UTF-8 value is encrypted with AES-256-GCM (128-bit tag). The associated data is `2s.kv.v1|{organization}|{project}|{view}|{lower-cased key}|{version}|{level}`, so a ciphertext copied to another key, view, project or version fails to decrypt (`KeyValueIntegrityException`, 500).
3. The data key is wrapped with RSA-OAEP-256 by the key-encryption key (KEK) of the level, and the data key is zeroed.
4. The catalog or version item stores the envelope: the versioned KEK id, the algorithm, and the base64url wrapped key, nonce and ciphertext-plus-tag.

Plaintext never reaches Cosmos DB or the logs. Decrypted values are cached in process memory per version, until nobody has read them for `KeyValues:Protection:Standard:CacheDuration` (10 minutes; `Hsm` and `Byok` 5 minutes), and up to `CacheSizeLimit` bytes (64 MiB). A version is immutable and a new version has a new cache key, so the cache can never serve a stale value.

### The Standard level and Key Vault

The Standard KEK is one RSA-2048 software key per project, named `kek-` plus 32 hex characters of SHA-256 of `{organization}/{project}/{instance}`, in the Standard vault `AzureKeyVaults:{KeyValues:Protection:Standard:VaultName}` (`default` by default). It is created on the first Standard write of the project, with the operations `wrapKey` and `unwrapKey` and a yearly rotation policy. That write also records the key in the project's policy (`IKeyValueMaintenanceService.RecordStandardKeyAsync`: `Standard` with `KeyId`, `CurrentKeyVersion`, `NextRotationAt` and `CheckedAt`, read fresh from the vault), so **Settings → Secrets** shows it with **Rotate now** at once. Writers that race on the first record re-read the policy and stop when it knows the key; a record that fails is logged and never fails the write, and the next Standard write tries again. The first Standard write of a project therefore waits for one more vault read and one policy save; later writes skip both. A project whose Standard secrets were written before the platform recorded the key on the first write gets it with its next Standard write, or from the next hourly maintenance run once its policy is stored; restoring a deleted Standard key records nothing, because it writes no new value. Wrapping uses the latest key version and records it in the envelope; unwrapping uses the recorded version, so a rotation never breaks an old envelope.

**The instance in the key name.** A project created since the [deletion](access.md#deletion) of projects exists (424-390) has an `Instance` on its access point, 12 hex characters, and its key names hash it. A project created before has none and keeps its key names, hashed from `{organization}/{project}` alone; envelopes always name the versioned key they were wrapped with. So a project created again under the name of a purged one gets other key names: the vault keeps a deleted key recoverable for 90 days (purge protection), and a key of the old name could not be created again in that time. Every path builds the scope of a key (`KeyValueScope`: organization, project, instance) through the policy store (`IKeyValuePolicyStore.GetScopeAsync`, and `ListAsync` for the maintenance), so the writes, the record of the key, the rotation, the re-wrap and the hourly check name the same key. When the vault still refuses to create a key because a deleted key of that name is recoverable (a project without an instance, or a key an operator deleted), the write answers `409 Conflict` ("a deleted key of that name is still recoverable in the vault"), not `500`; an operator can recover the key, or the name is free once the vault's retention has passed.

The Storyteller identity needs the roles **Key Vault Crypto Officer** (create keys, set rotation policies, and delete the keys of a purged project) and **Key Vault Crypto Service Encryption User** (wrap, unwrap) on that vault. A deployment without the vault still works for public pairs; a Standard write then answers `501 ProtectionNotConfigured`.

Key Vault allows 4,000 operations per 10 seconds per vault for software RSA-2048 keys. `MaxConcurrentKeyOperations` (8) caps the parallel operations of one instance, the SDK retries `429` with `Retry-After`, and a vault that keeps throttling or failing answers `503 KeyEncryptionUnavailable` with `Retry-After`. A resolved configuration with a secret binding fails the same way rather than leaving the secret silently unbound.

### Deleting the keys of a purged project

The purge of a deleted organization or project ([Deletion](access.md#the-purge)) deletes the project's key-encryption keys in its `Keys` stage, after its data and so after every envelope the keys wrapped. Each provider (`IKeyEncryptionKeyEraser`, implemented by `KeyVaultKeyProvider` for the Standard and the HSM level) deletes:

- the keys the project's policy recorded (`Standard.KeyId`, `Hsm.Key.KeyId`), in the vault of the provider that holds them;
- the names derived from the project, with and without its instance, in the vault of the level, or in the organization's Managed HSM when it has one. The HSM level also deletes the names of its former prefix `kek-` there; in a vault shared with the Standard level these are the Standard keys of the project, which the purge deletes anyway.

Each vault and name once; a key that is gone (`404`) or being deleted (`409`) is skipped without a failure (the report's `Keys` counts only the deletes the purge made), and the instance's cache of ensured keys forgets every name. The vault's soft delete keeps a deleted key recoverable for 90 days, and purge protection keeps anyone from purging it sooner: the purge never purges a key. **A customer's key (BYOK) is never deleted**: the policy that names it goes with the access point, and the key stays in the customer's vault. Client-encrypted values (HYOK) have no key on the platform; their recipients go with the policy. A view's purge deletes no key: the keys belong to the project.

The identity needs the right to delete keys: **Key Vault Crypto Officer** on the vault (the API's identity has it, see above), and in a Managed HSM the local role **Managed HSM Crypto User**, which allows the delete (the local **Managed HSM Crypto Officer** recovers and purges deleted keys, and deletes none). A vault that refuses the delete fails the purge's attempt, and the purge tries again later ([runbook](../Deployment/runbook-azure-production.md#operating-the-purge)).

### Configuration

```jsonc
{
  "KeyValues": {
    "VersionRetention": "365.00:00:00",
    "DeletedRetention": "90.00:00:00",
    "AuditRetention": "400.00:00:00",
    "MaxRecipients": 20,
    "DisabledProtections": [],           // Hsm, Byok, Hyok: the levels this deployment doesn't offer
    "Protection": {
      "Emulator": false,                 // Lowkey Vault for local work, never in production
      "MaxConcurrentKeyOperations": 8,
      "CacheSizeLimit": 67108864,
      "Standard": {
        "VaultName": "default",          // a key of AzureKeyVaults
        "KeyNamePrefix": "kek-",         // never the prefix of the HSM level in the same vault: the API doesn't start; a change moves every project to a new key
        "KeySize": 2048,
        "RotationInterval": "365.00:00:00",
        "CacheDuration": "00:10:00"      // since the last read of a value; 00:00:00 turns the cache off
      },
      "Hsm": {
        "VaultName": "premium",          // a Key Vault Premium vault in AzureKeyVaults, also the one of "default"
        "KeyNamePrefix": "hsm-",         // a change moves every project to a new key, which costs money
        "KeySize": 2048,
        "RotationInterval": "365.00:00:00",
        "CacheDuration": "00:05:00"
      },
      "OrganizationManagedHsms": {       // organizations with a dedicated Managed HSM
        "acme": "https://acme.managedhsm.azure.net/"
      },
      "Byok": {
        "ClientId": "<multi-tenant app id>",
        "ManagedIdentityClientId": "<user-assigned identity client id>",
        "CacheDuration": "00:05:00",     // 00:00:00: a revocation by the customer works at once
        "RequiredRole": "Key Vault Crypto Service Encryption User"
      }
    },
    "Usage": { "FlushInterval": "00:01:00", "Retention": "400.00:00:00" },
    "Pricing": { "keys.standard": 0.10, "keys.hsm": 0.40, "reads": 0.05 }   // optional, for the estimates
  },
  "AzureKeyVaults": {
    "default": "https://<standard vault>.vault.azure.net/",
    "premium": "https://<premium vault>.vault.azure.net/"
  }
}
```

`AddCosmosDbAnnotations` registers the service, the envelope protector, the policy store and service, the maintenance service, the audit log, the usage recorder, store and service, and the Cosmos certificate store. `AddKeyVaultKeyProtection(configuration, environment)` (project `KeyValues.Azure.KeyVault`) registers the Standard provider when its vault is configured, the HSM provider when the Premium vault or a Managed HSM is configured, and the BYOK provider when `Byok:ClientId` is set (or in emulator mode). Production uses the managed identity, then `EnvironmentCredential`: the user-assigned identity whose client id is `AZURE_CLIENT_ID` (the Functions' identity; `modules/functions.bicep` sets it), or the system-assigned one without it, which an app that runs only as a user-assigned identity does not have. Other environments use `DefaultAzureCredential`. The API registers `KeyValueUsageFlushService` as a hosted service and the two timer functions.

### Local development

Microsoft ships no Key Vault emulator. The Aspire host runs [Lowkey Vault](https://github.com/nagyesta/lowkey-vault) (`nagyesta/lowkey-vault`) and passes its address to the API as `AzureKeyVaults__default` with `KeyValues__Protection__Emulator=true`. In emulator mode the clients use a dummy token, skip the challenge resource check, accept the self-signed certificate and connect `localhost` over IPv4 first (one shared `EmulatorHttpHandler`: Lowkey Vault is published on `127.0.0.1` only, and an IPv6 attempt would cost every new connection about 2 s on Windows), and create their keys with the `encrypt` and `decrypt` operations too, because Lowkey Vault checks `decrypt` on an unwrap; the HSM level creates software keys and doesn't check their type, and the BYOK level treats Lowkey Vault as the customer's vault with the same dummy credential. So nothing local shows whether an HSM key lives in hardware: the unit tests check it on a fake vault (`KeyValues.Azure.KeyVault/test/FakeKeyVault.cs`), and a deployment shows it with `az keyvault key show` ([runbook](../Deployment/runbook-azure-production.md#a-key-of-its-own-for-the-hsm-level)). Unwraps always name the key version, because Lowkey Vault has no versionless unwrap route. Emulator mode fails the startup in the Production environment.

The integration tests of `KeyValues.Azure.KeyVault/testint` start Lowkey Vault with Testcontainers, or use a running instance named by `LOWKEY_VAULT_URL`.

## Service

`IKeyValueService` (`Backend.Core/src/KeyValues/`) is implemented by `CosmosKeyValueService`. Every call takes the organization, project and view, and the writes take a `KeyValueCaller`: the actor (an [`AuditActor`](audit-stamps.md#the-actor)), `CanReadSecrets`, `CanWriteSecrets`, the channel and the correlation id. The two rights are separate: a machine gets `CanReadSecrets` from `Secrets.Read` and `CanWriteSecrets` from `Secrets.Write`, and a user gets both from `ContributorWithSecrets` (see [Secret delivery](#secret-delivery)). The API decides the rights; the service enforces them, because only the service knows whether a key is a secret. The service also checks the project policy, validates references and client-encrypted values, writes the audit events and counts the usage.

| Method | Behaviour |
| --- | --- |
| `ListAsync` | One page of catalog items as `KeyValueSummary` (key, level, content type, version, `Modified`, deleted state, expiry), filtered by key prefix, levels and state (`Active`, `Deleted`, `All`), ordered by key, with a continuation token. Values of public pairs only with `IncludeValues`; values of secrets never |
| `GetAsync` | The current version. A secret's value only with `Reveal` and `CanReadSecrets` (`403` otherwise); a deleted key only with `IncludeDeleted` |
| `SetAsync` | Create or update, see the lifecycle |
| `DeleteAsync` | Soft, or permanent with `Permanent`. False when the key does not exist |
| `RestoreAsync`, `PurgeAsync`, `ProtectAsync` | Bulk, by a list of at most 100 keys or by a prefix of at most 1,000 keys. Each key gets its own outcome: `Done`, `Unchanged`, `NotFound`, `Forbidden`, `NotAllowed` or `Failed`. Protect changes the level between the server-side levels and writes a new version; public and client-encrypted pairs need a new value from the client |
| `GetVersionsAsync` | Every stored version with its level, `Modified` (who wrote it and when), expiry and `IsCurrent` |
| `GetVersionAsync`, `GetVersionChangesAsync` | One version, and the text diff of two versions (version 0 is the empty text). Secrets need `CanReadSecrets`; a secret version returned with its value, and each secret version of a diff, writes a `Reveal` event |
| `ExportAsync`, `ImportAsync` | The document format below |
| `LookupAsync` | For the binding sources: the current value, or null when missing, deleted, or a secret without secrets included |
| `LookupWithMarkerAsync` | `LookupAsync` with the storage marker of the pair for the dependency manifest: the `_etag` of its catalog item in any state, or `absent` without one |

Error codes of this area: `InvalidKey`, `ValueRequired`, `ValueTooLarge`, `InvalidContentType`, `ProtectionRequired`, `FeatureNotOffered` (409, the deployment [turned the level off](#levels-a-deployment-turns-off)), `FeatureNotInPlan` (409, the [plan](#levels-and-the-plan) doesn't include the level), `ProtectionNotAllowed` (409), `ProtectionInUse` (409), `ProtectionNotConfigured` (501), `KeyValueNotFound`, `KeyValueBusy` (409), `KeyValueVersionMismatch` (412), `PolicyVersionMismatch` (409), `KeyEncryptionUnavailable` (503 with `Retry-After`), `CustomerKeyUnavailable` (424), `CustomerKeyInvalid`, `ByokNotConfigured` (409), `MtlsRequired` and `FederationRequired` (403), `InvalidSecretDelivery` (400), `SecretDeliveryKindNotAvailable` (409), `ActorRestricted` (403), `StepUpRequired` (401 with `Details.MaxAge` and `WWW-Authenticate`; the outcome of a secret key in a restore or purge), `HttpsRequired` (400), `ImportInvalid` (400 with the failing items in `Details`), `SecretValueMissing`, `NotSupportedForProtection`, `ReprotectNotPossible`, `InvalidClientEncryptedValue`, `UnknownRecipient`, `RecipientExists`, `RecipientNotFound`, `RecipientInvalid`, `InvalidSecretReference`, `BodyTooLarge` (413 for a body larger than its route reads: 512 KiB for a write, 28 MiB for an import, 64 KiB for a bulk request or a new recipient, 8 KiB for the other bodies), and `AccessDenied` for missing secret rights.

## API

Every endpoint is under `v1/{organization}/{project}` and needs a bearer token (or a machine credential); the roles and scopes are in the table at the end. Bodies and responses are JSON with PascalCase names; the model types are the ones of the [service](#service). Values never travel in a URL: export and import are `POST`s, and the collection actions are `POST` only, so a key named `restore` or `export` is still reached with `GET`, `PUT` and `DELETE`.

### Pairs of a view

Base `K` = `v1/{organization}/{project}/{view}/key-values`.

`{view}` of the list (`GET K`) is never `usage`, a reserved view name: the Functions host runs the first function, in the order of the function names, whose route matches, so without that constraint the list would take the project's usage report `v1/{organization}/{project}/usage/key-values`. A view named `usage` from before the name was reserved keeps its other key/value routes, but `GET` of its list is the usage report.

| Method | Route | Query | Body → response | Errors |
| --- | --- | --- | --- | --- |
| `GET` | `K` | `keyPrefix`, `protection` (repeatable or comma-separated), `state` (`Active`, `Deleted`, `All`), `includeValues`, `continuationToken` | → `KeyValuesResponse`, ordered by key, up to 1,000 per page | 400 |
| `GET` | `K/{key}` | `reveal`, `includeDeleted` | → `KeyValue`; a secret's value only with `reveal=true` and secret rights | 403, 404, 409, 424, 503 |
| `PUT` | `K/{key}` | | `KeyValueWrite` → `KeyValue` without a secret value | 400, 403, 409, 412, 413, 424, 501, 503 |
| `DELETE` | `K/{key}` | `permanent` (Administrator), `expectedVersion` | → `204` | 403, 404, 409, 412 |
| `POST` | `K/restore` | | `KeyValueBulkRequest` → `KeyValueBulkResult` | 400, 403, 413 |
| `POST` | `K/purge` | | `KeyValueBulkRequest` → `KeyValueBulkResult` (Administrator) | 400, 403, 413 |
| `POST` | `K/protect` | | `KeyValueBulkRequest` with `Protection` → `KeyValueBulkResult` | 400, 403, 409, 413, 424, 501, 503 |
| `GET` | `K/{key}/versions` | | → `KeyValueVersion[]`, oldest first | 404 |
| `GET` | `K/{key}/versions/{version}` | `reveal` | → `KeyValue` | 403, 404, 409, 424, 503 |
| `GET` | `K/{key}/versions/{version}/diff`, `…/diff/{versionFrom}` | `format=unified` | → `DiffResult`, or `text/plain`; version 0 is the empty text | 400, 403, 404, 409, 424 |
| `POST` | `K/export` | | `KeyValueExportRequest` (`KeyPrefix`, `Protections`, `IncludeSecrets`; an empty body or `null` exports the whole view, secrets without their values) → `KeyValueDocument` | 400, 403, 409, 413, 424, 503 |
| `POST` | `K/import` | `mode` (`Merge`, `Replace`), `dryRun`, `keyPrefix` | `KeyValueDocument` → `KeyValueImportResult` | 400, 403, 409, 413, 424, 501, 503 |

### Policy, recipients, audit and usage of a project

Base `P` = `v1/{organization}/{project}/key-values`.

| Method | Route | Body → response | Who |
| --- | --- | --- | --- |
| `GET` | `P/policy` | → `KeyValuePolicy` | Reader, machines with `Configuration.Read` |
| `PUT` | `P/policy` | `KeyValuePolicyUpdate` (`AllowedProtections`, `DefaultSecretProtection`, `SecretDeliveryKinds`, `RequireMtlsForSecretDelivery`, `HsmRotationInterval`, `Byok.KeyUri`, `Byok.TenantId`, `ExpectedVersion`) → `KeyValuePolicy` | Administrator |
| `GET` | `P/policy/byok/setup` | → `ByokSetupInfo` (`ClientId`, `ConsentUrl`, `RequiredRole`) | Administrator |
| `POST` | `P/policy/byok/verify` | → `KeyValuePolicy` | Administrator |
| `POST` | `P/policy/rotate` | `{ "Protection": "Standard" \| "Hsm" }` → `KeyValuePolicy` | Administrator |
| `GET` | `P/recipients` | → `ClientEncryptionRecipient[]` | Reader, machines with `Configuration.Read` |
| `POST` | `P/recipients` | `{ "Id"?, "Name", "PublicKey" }` (PEM or JWK) → `ClientEncryptionRecipient` | Administrator |
| `PATCH` | `P/recipients/{id}` | `{ "Name"?, "IsEnabled"? }` → `ClientEncryptionRecipient` | Administrator |
| `DELETE` | `P/recipients/{id}` | → `204` | Administrator |
| `GET` | `P/audit` | query `view`, `key`, `operation`, `from`, `to`, `continuationToken` → `KeyValueAuditResponse`, newest first | Administrator |
| `GET` | `v1/{organization}/{project}/usage/key-values` | query `from`, `to` (`yyyy-MM-dd`, the last 30 days by default, at most 400) → `KeyValueUsageReport` | Administrator |

The Administrator operations are for users only; a machine gets `403 AccessDenied` whatever its scopes ("Only a user with the Administrator role may call this operation; machines cannot.").

### Who may do what

| Operation | User, project role | Machine, all of these scopes |
| --- | --- | --- |
| List, get without reveal, versions, a public version or diff, policy, recipients | `Reader` | `Configuration.Read` |
| Export without secrets | `Reader` | `Configuration.Read` and `Configuration.Transfer` |
| Reveal, a secret version or diff | `ContributorWithSecrets` with a recent sign-in, and not through an actor under `NoSecretReveal` | `Configuration.Read` and `Secrets.Read`, for the machines that get secrets |
| Export with secrets | `ContributorWithSecrets` with a recent sign-in, and not through an actor under `NoSecretReveal` | `Configuration.Read`, `Configuration.Transfer` and `Secrets.Read`, for the machines that get secrets |
| Set or delete a public pair | `Contributor` | `Configuration.Write` |
| Restore public pairs (`K/restore`) | `Contributor` | `Configuration.Write` and `KeyValue.Manage` |
| Import of public items | `Contributor` | `Configuration.Write` and `Configuration.Transfer` |
| Set or delete a secret; a change to or from a secret level | `ContributorWithSecrets` with a recent sign-in | `Configuration.Write` and `Secrets.Write`, for the machines that get secrets |
| Restore secrets (`K/restore`) | `ContributorWithSecrets` with a recent sign-in; without it, a secret key is reported as `Forbidden` with `StepUpRequired` | `Configuration.Write`, `KeyValue.Manage` and `Secrets.Write`, for the machines that get secrets; for others, and without `Secrets.Write`, a secret key is reported as `Forbidden` |
| Protect (`K/protect`) | `ContributorWithSecrets` with a recent sign-in | `Configuration.Write`, `KeyValue.Manage` and `Secrets.Write`, for the machines that get secrets |
| Import with secrets | `ContributorWithSecrets` with a recent sign-in | `Configuration.Write`, `Configuration.Transfer` and `Secrets.Write`, for the machines that get secrets |
| Permanent delete, purge, policy changes, BYOK setup and verify, rotation, recipients, audit, usage | `Administrator`; adding or changing a recipient, and purging secrets, with a recent sign-in | never |

A machine needs every scope of its row, each stored on the machine and carried by its credentials, in every build (see [Scopes of machines](authentication.md#scopes-of-machines)). Users need no scope, only the role. Reads need `Configuration.Read` and writes `Configuration.Write`; a bulk operation also needs its management scope: `Configuration.Transfer` for export and import, `KeyValue.Manage` for restore and protect. Only an Administrator gives a machine a management scope. A missing `Configuration.*` or management scope answers `403 AccessDenied` with a message that names it, for example "This operation needs the scope KeyValue.Manage, which the machine was not created with.". `Secrets.Read` and `Secrets.Write` are the secret rights of a machine, which the project can limit to some kinds of machines (see [Only these machines get secrets](#only-these-machines-get-secrets)): without them, a secret is refused as for a user without `ContributorWithSecrets`, with `403 AccessDenied`, and a restore reports such a key as `Forbidden`. The single-key writes stay runtime: a `PUT` with `Protection` and secret rights still changes the level of one key, a `PUT` to a deleted key re-creates it, and a `DELETE` soft-deletes one key, all without a management scope.

A machine restricted to an annotation gets `403 AnnotationRestricted` for every operation of this table that machines may call, because key/values belong to the whole view (the Administrator operations refuse every machine with `403 AccessDenied`); it receives the values that the configuration of its annotation binds, through the resolved configuration (see [Annotation restriction of machines](authentication.md#annotation-restriction-of-machines)). The restriction is checked before the scopes. A caller without the rights to a secret gets `403 AccessDenied`; a machine that has the scope but that the project's setting leaves out gets `403 MtlsRequired` or `403 FederationRequired`. A restore reports both alike: the secret key gets the outcome `Forbidden` with `ErrorCode` `AccessDenied`, and the other keys get their own outcomes. A user whose role gives secret reads, calling through an [actor](access.md#actors) under `NoSecretReveal`, gets `403 ActorRestricted` for the reads of secrets and keeps the writes. A user whose role gives the secret rights but whose sign-in is not recent gets `401 StepUpRequired` for the rows of `ContributorWithSecrets` and for the recipients' writes, and a restore or purge reports such a secret key as `Forbidden` with `StepUpRequired` ([Secret delivery](#secret-delivery)). Responses that carry a secret value are `Cache-Control: no-store`. A query parameter that does not parse is `400 InvalidQuery`.

A user who writes through an actor under a [write consent](access.md#what-a-write-consent-allows), such as an AI app that they allowed on the MCP server, may only set and delete public pairs, with the role of the table. Every other write of the table answers `403 WriteConsentNotEnough`: a set or delete of a secret, a change to a secret level, restore, protect, import, a permanent delete, purge and the changes of the policy, the recipients and the keys.

### Examples

```bash
API=https://api.example.com/api/v1/acme/billing
AUTH="Authorization: Bearer $TOKEN"

# a public pair, then a Standard secret
curl -X PUT "$API/default/key-values/db.host" -H "$AUTH" -H "Content-Type: application/json" \
  -d '{ "Protection": "Public", "Value": "sql.internal" }'
curl -X PUT "$API/default/key-values/db.password" -H "$AUTH" -H "Content-Type: application/json" \
  -d '{ "Protection": "Standard", "Value": "s3cret", "ExpectedVersion": 0 }'

# the listing never shows a secret value; a reveal does, with the rights
curl "$API/default/key-values?keyPrefix=db.&includeValues=true" -H "$AUTH"
curl "$API/default/key-values/db.password?reveal=true" -H "$AUTH"

# soft delete, restore by prefix, history and a unified diff
curl -X DELETE "$API/default/key-values/db.password?expectedVersion=1" -H "$AUTH"
curl -X POST "$API/default/key-values/restore" -H "$AUTH" -H "Content-Type: application/json" -d '{ "KeyPrefix": "db." }'
curl "$API/default/key-values/db.password/versions" -H "$AUTH"
curl "$API/default/key-values/db.password/versions/2/diff?format=unified" -H "$AUTH"

# export with secrets (ContributorWithSecrets), import as a dry run
curl -X POST "$API/default/key-values/export" -H "$AUTH" -H "Content-Type: application/json" -d '{ "IncludeSecrets": true }' > kv.json
curl -X POST "$API/rollout/key-values/import?mode=Merge&dryRun=true" -H "$AUTH" -H "Content-Type: application/json" -d @kv.json

# the policy: allow HSM, move the secrets there, rotate
curl -X PUT "$API/key-values/policy" -H "$AUTH" -H "Content-Type: application/json" \
  -d '{ "AllowedProtections": ["Public", "Standard", "Hsm"], "DefaultSecretProtection": "Hsm" }'
curl -X POST "$API/default/key-values/protect" -H "$AUTH" -H "Content-Type: application/json" \
  -d '{ "KeyPrefix": "", "Protection": "Hsm" }'
curl -X POST "$API/key-values/policy/rotate" -H "$AUTH" -H "Content-Type: application/json" -d '{ "Protection": "Hsm" }'

# the audit trail of the last day, and the usage of September
curl "$API/key-values/audit?from=$(date -u -d yesterday +%Y-%m-%dT%H:%M:%SZ)" -H "$AUTH"
curl "$API/usage/key-values?from=2026-09-01&to=2026-09-30" -H "$AUTH"
```

### SDKs

The C# SDK (`Sdk.NSwag`, generated by NSwag) has `IKeyValuesApiClient` with one method per operation, registered by `AddStorytellerSdk`, and `KeyValueClientEncryption` (`ClientSideEncryption/`) to encrypt a value for the recipients of a project and to decrypt one with a recipient's private key, on top of `KeyValues.ClientEncryption`. The TypeScript SDK (`@42for.net/2splatform.sdk`) has the generated `key-values` functions, Vue Query composables, Zod schemas and MSW handlers, the helpers of `lib/key-values.ts` (key validation, `.env` and flat JSON conversion, format detection, secret references) in the root entry, and the subpath `./hyok` with `encryptForRecipients` and `decryptClientSecret` on WebCrypto; see [its README](../../../src/Platform/Storyteller/sdk.typescript/README.md).

## CLI

`sform story kv` (also `sform story key-values`) works in the context of the signed-in user: the organization, project and view of `sform` (`-p <organization>.<project>` and `-v <view>` override them). The project commands (`policy`, `recipients`, `audit`, `usage`) ignore the view. The API decides the rights, so a Reader lists and reads public pairs, a `ContributorWithSecrets` reveals and writes secrets, and an Administrator changes the policy. A machine sign-in needs the scopes of [Who may do what](#who-may-do-what) instead of a role: `Configuration.Read` to list and read, `Configuration.Write` to write, `Secrets.Read` and `Secrets.Write` for secrets, and on top `Configuration.Transfer` for `export` and `import` and `KeyValue.Manage` for `restore` and `protect`; a refusal prints the message and the error code of the API, and a `403 MtlsRequired` or `403 FederationRequired` says which machines get the secrets of the project. A `401 StepUpRequired` (a user whose sign-in is older than the window) prints that the command needs a recent sign-in, with the window and the way to sign in again, and ends with exit code `44`; `restore` and `purge` print the step-up text of each key it refused (see [Recent sign-in](authentication.md#the-clients)).

```text
sform story kv [--prefix <prefix>] [--protection <level>]... [--values] [--deleted|--all] [-k <token>]
sform story kv get <key> [--reveal] [--version <n>] [--deleted] [--value-only] [-e <file>] [--private-key <pem> [--kid <id>]]
sform story kv set <key> [<value>] [--protection <level>|--secret] [--stdin] [-i <file>] [--content-type <type>] [--reference] [--expected-version <n>]
sform story kv delete|remove <key> [--permanent [-y]] [--expected-version <n>]
sform story kv restore <key>... | --prefix <prefix>
sform story kv purge <key>... | --prefix <prefix> [-y]
sform story kv protect <key>... | --prefix <prefix> --protection standard|hsm|byok
sform story kv versions <key>
sform story kv diff <key> [to] [from]
sform story kv export [-o <file>] [--format json|flat|env] [--prefix <prefix>] [--protection <level>]... [--include-secrets]
sform story kv import <file> [--format json|flat|env] [--secret <glob>]... [--protection <level>] [--mode merge|replace] [--prefix <prefix>] [--dry-run] [-y]
sform story kv reencrypt <key>... | --prefix <prefix> --private-key <pem> --kid <id>
sform story kv policy
sform story kv policy set [--allow <level>]... [--default <level>] [--secrets-for certificate|federated|any]... [--require-mtls true|false] [--byok-key <uri>] [--byok-tenant <id>] [--hsm-rotation-days <n>] [--expected-version <n>]
sform story kv policy byok-setup | byok-verify | rotate --protection standard|hsm
sform story kv recipients
sform story kv recipients add --name <name> --public-key <pem|jwk file> [--id <kid>] | enable <id> | disable <id> | remove <id> [-y]
sform story kv audit [--key <key>] [--operation <op>] [--from <time>] [--to <time>] [-k <token>] [-v <view>]
sform story kv usage [--from <yyyy-MM-dd>] [--to <yyyy-MM-dd>]
```

**Listing and reading.** The listing shows the key, the level, the version, the author and the time; `--values` adds the values of public pairs and masks secrets as `••••••`; `--deleted` or `--all` adds when a deleted key expires. `get` prints the pair as JSON; `--reveal` asks for a secret's value, `--value-only` prints the value alone for scripts (as it is, in UTF-8, with a line end after it: no margin and no wrapping), and `--version` shows one stored version. A client-encrypted (`hyok`) value is a JWE document; with `--private-key <pem>` (a file or the PEM text) the CLI decrypts it locally, and `--kid` names the recipient when the document has several.

**Writing.** `set` creates or updates a pair as a new version. The level comes from `--protection`, or `--secret` for the project's default secret level; without either a new key is public and an existing key keeps its level. A secret without a value source is asked for with hidden input; `--stdin` and `-i <file>` are the other sources, and a secret given as an argument prints a warning, because it stays in the shell history. `--reference` stores a public reference to a secret in your own Key Vault (`kv://<vault>/<name>` or the vault URI). A `hyok` value is encrypted on your machine for the enabled recipients of the project before it is sent; the platform never sees it.

**Lifecycle.** `delete` soft-deletes and prints the restore command; `--permanent` removes the key with every version and asks you to type the key unless `-y` is given. `restore`, `purge` and `protect` take keys or `--prefix` (an empty prefix means every key) and print the outcome per key; when a key was not done, the exit code is `45` (`WARNING_PARTIAL_RESULT`). `purge` asks for a confirmation, the view name for a prefix. `protect` moves keys between the server-side levels; public and client-encrypted pairs need a new value through `set`.

**Files.** `export` and `import` speak three formats: `json` is the `2s.key-values.v1` document with the levels, `flat` is one JSON object of `key: "value"`, and `env` is `.env` lines (`KEY=VALUE`, `#` comments, an optional `export`, quoted values with `\n`, `\"` and `\\` escapes; `db.password` becomes `DB__PASSWORD`). The format is guessed from the file name and the content when `--format` is missing; `export` has no content to look at, so the name decides: `env` for `.env`, `*.env` and `.env.*`, `json` for another `*.json`, `env` for any other name, and `json` for the standard output. Without `-o` the export writes the document to the standard output as it is, in UTF-8 with LF line ends, and the note to the standard error, so `sform story kv export --format env > .env` gets the lines alone, however long a value is. `flat` and `env` carry no levels: keys matching a `--secret` glob (`*` and `?`) get `--protection` (`standard`, `hsm` or `byok`; `public` and `hyok` end with exit 2), or the project's default secret level, and the other keys are public; secrets exported without `--include-secrets` have no value and are left out of `flat` and `env` with a note. These files hold the pairs of a view, one key each (`db.password`); they are not the formats of a configuration, whose `flat` keys are the `IConfiguration` keys of a document (`db:password`) and whose `env` has its own name and quoting rules, see [Configuration Formats](configuration-formats.md) and `sform story config <key> --format`. An import shows the plan first (a dry run on the server), asks for a confirmation unless `-y` is given, and a `replace` that deletes keys asks you to type the view name. An item that is not valid, such as a new secret without its value (`SecretValueMissing`), fails the plan with `400 ImportInvalid`: nothing is written and the exit code is `2`. The exit code is `45` when the write of an item failed. The list of `sform story kv --help` gives `export` and `import` one line each; `sform story kv export --help` and `sform story kv import --help` sum up the formats, the secrets and the rights of this section and of [Who may do what](#who-may-do-what) after the options.

**Recipients and re-encryption.** `recipients add` registers an RSA public key of at least 3072 bits (PEM or JWK). A new recipient cannot read the existing `hyok` values: `reencrypt` decrypts them with the private key of a current recipient (`--private-key`, `--kid`) and writes them again for everybody enabled, one new version per key. `recipients disable` keeps a recipient out of new values; `remove` takes it away (the values it could already read stay readable with its private key).

**Policy and keys.** `policy` prints the project's policy; `policy set` changes the given members only (`--allow` lists every allowed level and replaces the stored list; `public` is always allowed, and `sform` always sends it, so `--allow byok` asks for public and byok; a level still in use, such as `standard` with standard keys, has to stay listed, or the API answers `409 ProtectionInUse`). `--secrets-for` sets [which machines get secrets](#only-these-machines-get-secrets): `certificate`, `federated` or both (repeat the option or separate them by commas), and `any`, always alone, for every machine whose scopes allow it. It replaces the stored choice, and the command fails and says so when an older API did not apply or store it. The older `--require-mtls true|false` stays for scripts; both options together are refused. `policy byok-setup` prints the consent link and the role a customer grants on their key, `policy byok-verify` checks the key set with `--byok-key` and `--byok-tenant`, and `policy rotate --protection standard|hsm` rotates a platform key and starts the re-wrap, whose progress `policy` shows under `Rewrap`.

```bash
sform story kv set db.host sql.internal                         # public, new key
sform story kv set db.password --secret                         # asks for the value with hidden input
cat token.txt | sform story kv set api.token --protection hsm --stdin
sform story kv set db.password kv://my-vault/db-password --reference
sform story kv --prefix db. --values
sform story kv get db.password --reveal --value-only
sform story kv versions db.password && sform story kv diff db.password
sform story kv delete db.password && sform story kv restore db.password
sform story kv export -o prod.env --include-secrets             # .env with the secrets, needs the rights
sform story kv import staging.env --secret "*password*" --secret "*.token" --dry-run
sform story kv import kv.json --mode replace --prefix db.       # asks for the view name because keys get deleted
sform story kv policy set --allow public --allow standard --allow hsm --default hsm
sform story kv protect --prefix "" --protection hsm             # every secret to HSM, new versions
sform story kv recipients add --name api --public-key api.pem && sform story kv set db.password --protection hyok
sform story kv reencrypt --prefix "" --private-key worker.pem --kid worker
sform story kv audit --operation reveal --from 2026-10-01
sform story kv usage --from 2026-09-01 --to 2026-09-30
```

## Admin UI

The admin UI (`src/Platform/ui.admin`) has a **Values store** section in every view. The project's **Settings** end with a **Secrets** section, and **Monitor** in the project section of the sidebar has the **Usage** and **Audit** tabs.

- **Values store** lists the pairs with the key, a level badge (an icon and a text, so colour is never the only signal; references carry a link icon), the first line of a public value or `••••••••`, the version, the author and the time. The toolbar searches keys and public values, filters by level and switches between the active, the deleted and all the keys (in **All**, a deleted row carries a **Deleted** badge and its expiry); **New key**, **Import** and **Export** sit in the header. A row opens the detail beside the list; its menu copies the key or the binding (`@key`), reveals a secret, deletes the key (restorable for 90 days) or, for Administrators, deletes it for good after typing the key. Selected rows get Delete and Change protection, or Restore and Purge in the deleted state (a selection of active and deleted keys has no bulk action); every bulk call reports the outcome per key and keeps the failed keys selected. When the customer key is unavailable, a banner across the section says so and links to the Secrets section of Settings. The switcher in the top bar keeps Values store when it changes the view or the project; the open key closes, the selection is cleared, and an export asks again for the secret values.
- **The detail** shows the metadata and the binding to copy (`@key`, `@public(key)` or `@secret(key)`). A public value is edited in place (JSON in the code editor when the content type is JSON); a server-side secret shows a masked field with **Reveal** (the value is fetched on request, never cached, and masked again after 60 seconds or when the panel closes) and **Set new value**, where the level can change too; a HYOK value shows its recipients, and **Set new value** encrypts in the browser for the enabled recipients, so the plaintext never leaves. Saves send the expected version: a concurrent change offers Reload or Overwrite, a level the policy does not allow points to the Secrets section of Settings, and a missing customer key is explained. The **Versions** tab loads only when it opens and shows the level of every version, with View and Compare (a secret only after an explicit reveal); HYOK shows the timeline alone.
- **Import** takes a file or pasted text (a key/value document, `.env` or JSON, detected), shows the rows with a level each, marks keys matching a glob as a secret level, runs the server's dry run as **Check**, imports after a confirmation (Replace with deletes asks for the view name), and offers **Retry failed** and **Undo deletes** afterwards. HYOK rows are encrypted in the browser first. **Export** downloads the document, `.env` or flat JSON through a Blob URL; secret values only on request, with a warning.
- **Secrets**, the last section of the project's **Settings** (every reader sees it, Administrators change it): the allowed levels as toggles with their requirement and cost hint (disabling a level in use shows the counts per view with links to all the keys of the level in that view, active and deleted), the default secret level, the group **Only these machines get secrets** with its two boxes (a box that can't be ticked is disabled with the reason, a ticked box without an enabled kind shows a warning, and saving asks first when more kinds of machines would get the secrets, or when machines would lose them), the Standard and HSM keys with their versions, the next rotation, **Rotate now** and the re-wrap progress (the Standard key shows up with the project's first Standard secret: a key/value write refreshes the cached policy while it has no Standard key; the HSM key when the level is allowed; until then the card says when the key comes), the BYOK wizard (consent link, the role and the `az` command, the key URI and tenant, Verify and the health) and the recipients (add a PEM or JWK, enable, disable, remove, with the re-encryption warnings). A deployment can leave out the levels, the boxes, the HSM key, the BYOK wizard and the recipients that it doesn't offer and the project doesn't use ([what the admin UI shows](own-configuration.md#what-the-admin-ui-shows)).
- **Monitor** (Administrators) has two tabs. **Usage**, the default, shows the totals of a date range per meter, the estimated charges when the deployment has prices, and a daily chart of reads and keys. **Audit** (`?tab=audit`) lists the secret events newest first with filters (view, key, operation, time) and paging; the correlation id is copyable to match the vault logs.

The capabilities follow the roles the API enforces: `edit` (Contributor) for public writes, `secrets` (ContributorWithSecrets) for secret writes, reveals, protection changes and secret export, and `manageAccess` (Administrator) for permanent deletes, purges, the policy, the audit trail and usage.

A secret operation with a sign-in older than the [step-up](authentication.md#recent-sign-in-step-up) window opens one **Confirm it's you** dialog, also for the keys of a bulk result with `StepUpRequired`. Confirming signs in again and returns to the page; a reveal that failed is repeated once, and a write is not, so repeat it. Before **Set new value** or a new secret in **New key**, the UI checks the sign-in before the value is typed (a minute early), so a value typed right after that check is not lost to the redirect; a sign-in that runs out while the value is being typed still meets the step-up on save, and the redirect keeps no draft. The **Resolved** tab estimates from the browser clock whether secret values were hidden, when the role gives them but the sign-in is too old. In the mock mode (`npm run dev:mock`), `acme/billing` has seeded pairs of every level, a recipient with a real public key, an audit trail and usage; `northwind/portal` shows the Reader experience.

## Import and export

The API speaks one format; clients convert `.env` and flat JSON to it.

```json
{
  "Format": "2s.key-values.v1",
  "Items": [
    { "Key": "db.host", "Protection": "Public", "Value": "sql.internal", "ContentType": "text/plain" },
    { "Key": "db.password", "Protection": "Standard", "Value": "…" },
    { "Key": "api.token", "Protection": "Standard" }
  ]
}
```

An export lists the active keys, filtered by prefix and levels, ordered by key. Secret values are included only with `IncludeSecrets`, which needs `CanReadSecrets`; otherwise a secret item has no `Value`. Such an item imports as "leave the existing secret alone", and fails with `SecretValueMissing` for a key that does not exist.

An import of up to 1,000 items first validates everything (keys, sizes, duplicates, whether the [deployment offers](#levels-a-deployment-turns-off) the level, the [plan](#levels-and-the-plan) includes it and the project allows it, and with `Replace` the prefix) and plans every item against the current state, deleted keys included. Any error returns `400 ImportInvalid` with the failing items, and nothing is written. The plan gives each item `Create`, `Update`, `Unchanged` or, in `Replace` mode, `Delete` for the active keys under the prefix that the document does not list. `DryRun` returns the plan. The writes go in atomic batches of 50 keys; a batch that another writer disturbed falls back to single writes. An import is idempotent: a second run of the same document changes nothing, and a run after a partial failure writes the rest. A caller who may write secrets but not read them (a person through an actor under `NoSecretReveal`) gets `Update` for every secret with a value, because the plan never compares a secret for such a caller. The keys a `Replace` deleted come back with one restore by prefix.

DbCreator seeds the `key-values.json` of a [data set](data-sets.md#key-valuesjson) with this import, as the `System` caller: a dry run plans the pairs, and only the missing ones are written, so a seed never changes an existing pair or restores a deleted one.

A caller without the right to write secrets (`CanWriteSecrets`) can import public items only: a secret value in the document, a level change to or from a secret, or a `Replace` that would delete a secret answers `403`.

A machine needs `Configuration.Read` and `Configuration.Transfer` for an export, and `Secrets.Read` for its secret values; `Configuration.Write` and `Configuration.Transfer` for an import, and `Secrets.Write` for its secret items. Without the `Configuration.*` scope or `Configuration.Transfer`, the export and the import answer `403 AccessDenied` before the body is read (see [Who may do what](#who-may-do-what)).

## Binding

The native store is the **default binding source** of resolved configurations, and also the sources `public` and `secret`. See [binding.md](binding.md) for the language.

```json
{
  "host": "@db.host",
  "password": "@db.password",
  "onlyPublic": "@public(db.host)",
  "onlySecret": "@(db.password, secret)",
  "url": "@[https://@api.host/v1]"
}
```

- A configuration sees the pairs of its own organization, project and view. Keys are matched case-insensitively.
- A public pair always binds. A secret binds only when the caller may read secrets (`ContributorWithSecrets`; a machine `Secrets.Read`, when the project [gives its secrets to it](#only-these-machines-get-secrets)); otherwise it declines.
- `public` declines secrets, and `secret` declines public pairs.
- A missing or deleted key declines too. When a key declines at the top level, the string stays as stored, like any unresolved binding; inside an interpolation, a math expression or an argument of a function the read fails with a binding error (`422`).
- Each key is looked up once per resolved read, and a changed pair takes effect on the next read. No value is cached across reads. A resolve records the `_etag` of every pair it reads, or `absent`, and a conditional read (`If-None-Match`) of the tag revalidates those versions in one ReadMany instead of looking the keys up: a changed, deleted, restored or re-protected pair makes it resolve again ([conditional reads](inheritance.md#conditional-reads)).
- A vault that keeps throttling fails the read with `503`; a secret is never silently left unbound.
- A secret of a level that the deployment [turned off](#levels-a-deployment-turns-off) fails the read with `409 FeatureNotOffered`, for the same reason. For a caller who may not read secrets it declines, like every secret.

A vault entry of `AzureKeyVaults` named `default`, `public` or `secret` is still a vault, but no longer a raw binding source. Give such a vault another name to read it by its native secret names, for example `@(db.password, shared)`.

## Request charges

Measured on the Cosmos DB emulator with the default indexing policy and small values (the Phase 1a review has the numbers): a point read of a key is about 1 RU, a create about 6-7 RU, an update or a soft delete (history plus catalog item in one batch) about 15-20 RU, and a listing page a few RU plus the loaded rows. The value paths are indexed like everything else; excluding them is left for when a measurement shows a difference (spec D7).
