# A Key of Its Own for the HSM Level

Linear: [424-597](https://linear.app/424fun/issue/424-597)

Line numbers refer to the tree this plan was written against (`main` at `5ba4cf6b7`; the files named here are the same at `64b641826`, where the branch starts). Paths are in `src/Platform/Storyteller` unless noted. No code is changed by this document.

The owner did step A of the rollout before the implementation: **no project uses the HSM level yet**. So nothing has to be moved in production and nobody has to be told, and the setting of section 1 is delivered in the same pull request as the code. CodeRabbit's coding plan of the issue was read as a second opinion; what came from it, and what was left out, is at the end of the decisions.

## Problem

The `HSM` level promises that a project's secrets are locked with an RSA-HSM key. In production it usually locks them with the software key of the `Standard` level.

Both levels ask the vault for a key of the same name, and production uses one vault for both. Whichever level comes first creates the key, and the other one takes it:

| What happens first in a project | The key in the vault | Result |
| --- | --- | --- |
| A Standard secret, or the hourly check that makes sure of the Standard key (the usual order) | `RSA`, a software key | The HSM level locks its secrets with the software key |
| An Administrator allows HSM | `RSA-HSM` | Both levels use the hardware key |

Nothing reports it. The policy, `sform` and the admin UI show the level `HSM` and the backend `Key Vault Premium` in both cases. The only trace is that both levels have the same key id and version: in **Settings → Secrets**, and in the policy that the API and `sform story kv policy` answer.

What it means:

- **The values are not exposed.** They stay encrypted, with a key that never leaves the vault, exactly as the Standard level does it. What is missing is what the HSM level adds: a private key that lives in a hardware module. Microsoft rates software keys in a vault FIPS 140-2 Level 1, and new HSM keys in a Premium vault FIPS 140-3 Level 3 ([About keys](https://learn.microsoft.com/en-us/azure/key-vault/keys/about-keys)).
- **The promise is broken.** HSM is offered in production (`disabledSecretLevels = []`), and the plans sell it as an add-on (`docs/Platform/Storyteller/plans.md:92`).
- **The two levels are not separate.** **Rotate now** on the HSM key also rotates the Standard key, and the other way round.

## Current State

**How the two levels meet**

- `KeyValues.Azure.KeyVault/src/KeyVaultKeyProvider.cs`: one provider per level. The name is `{KeyNamePrefix}{hash of the project}` for both (`GetKeyName`, `:89`; used at `:108`, `:140`, `:179`, `:189`).
- `Backend.Core/src/KeyValues/KeyValueOptions.cs:72`: the default `KeyNamePrefix` is `kek-`. The default of the HSM level (`:58`) changes only the vault name and the cache time, so its prefix is `kek-` too.
- `src/Platform/Deployment/modules/functions.bicep:235-236`: `AzureKeyVaults__default` and `AzureKeyVaults__premium` are the same vault.

The first design ([Native Key-Value Storage](2026-10-11%20Native%20Key-Value%20Storage.md), section 12) had a separate Premium vault for the HSM keys, where equal names do no harm. The production environment ([2026-11-09](../../Deployment/specs/2026-11-09%20Azure%20Production%20Environment%20of%20the%202S%20Platform.md)) put both kinds of keys into one Premium vault, and the names stayed equal.

**Why the provider accepts the wrong key**

- `CreateIfMissingAsync` (`:336`) returns whatever key has the name (`:340-341`). It asks for hardware (`new CreateRsaKeyOptions(name, HardwareProtected)`, `:348`) only when there is no key yet.
- `GetKeyInfoAsync` (`:175`) and `RotateAsync` (`:184`) don't look at the key type either.

**Why no test noticed**

- The Cosmos DB suite has a fake key per level (`kek-standard`, `kek-hsm` in `Backend.CosmosDb/test/FakeKeyEncryptionProvider.cs`).
- Lowkey Vault has no HSM keys, so in emulator mode both levels make software keys on purpose (`HardwareProtected`, `:62`).
- `KeyVaultInstanceKeyTests.Write_WrapsWithTheKeyOfTheProjectsInstance_AtBothLevels` compares each level's key with `GetKeyName` of its own prefix, never the two keys with each other.
- The CLI automation test of HSM (Testiny case 449) allows HSM first in a new project, the order that gives a hardware key, and never looks at the key. It only runs where the target lists the feature `Hsm`.
- The smoke test of the HSM level against real Azure is still open (`specs/reviews/2026-10-13 Phase 1b of Native Key-Value Storage.md:105`).

**What helps the repair**

- An envelope stores the full id of the key version that locked it, and `UnwrapAsync` (`:149`) uses that id. So a secret stays readable when the level gets another key, as long as the vault is the same.
- A re-wrap (`CosmosKeyValueMaintenanceService.RewrapAsync`, `Backend.CosmosDb/src/KeyValues/Maintenance/CosmosKeyValueMaintenanceService.cs:251`) finds every stored version of a level whose key id doesn't end with the current key version (`:272`). It covers the history, the deleted pairs and every view, so it also moves secrets from another key.
- The prefix is a setting per level: `KeyValues:Protection:Hsm:KeyNamePrefix`.

**What would go wrong with a new prefix alone**

- `CheckKeysAsync` (`:92`) reads a key that the policy already knows with `GetKeyInfoAsync` (`:135-137`). The key of the new name doesn't exist yet in a project that used HSM before, so the vault answers `404`. The check of that project then fails every hour, and with it the check of its Standard and BYOK keys and a waiting re-wrap. It heals itself with the project's next HSM write or a **Rotate now**, because both create the key.
- `DeleteProjectKeysAsync` (`:200`) deletes the recorded key and the names of the current prefix (`:232-235`). In a vault of its own, or in a Managed HSM, the former `kek-` key would stay after the purge of the project.
- A project that turned HSM off and allows it again gets the new key recorded without a re-wrap (`CosmosKeyValuePolicyService.EnableAsync`, `:464-479`). Its older versions, which keep the level for up to 365 days, would stay on the software key, and nothing would notice it.
- A re-wrap skips a pair that somebody changes at the same moment (`RewrapOneAsync` returns `false`) and still completes. The former content is then in the history with its former envelope. After a normal rotation that is harmless, here it leaves a secret on the software key.

**Reproduction.** A small test ran the provider of `main` with the production settings (`Emulator = false`, one vault) against a fake Key Vault that remembers the key type of each create:

| Case | Result |
| --- | --- |
| Standard first, then HSM | One key, `RSA`. `HardwareProtected` is `true`, and the HSM envelope names the software key |
| HSM first, then Standard | One key, `RSA-HSM`, used by both |
| Rotate HSM | The Standard key has a new version |
| Prefix `hsm-` for HSM, a project that used HSM before | `GetKeyInfoAsync` answers `404`; after `RotateAsync` there are two keys, `RSA` and `RSA-HSM`, and the old envelope still opens |
| Prefix `hsm-`, the HSM level in a vault of its own, purge | One key deleted, the former `kek-` key left |

It did not run against Azure. Which types the production keys have is the first step of the rollout.

**Prototype.** Sections 2 to 6 were tried in a scratch copy of `main`, against the fake vault and a stub of the policy store. The first version of this plan failed 5 of the 51 tests written for it. The corrections are part of the sections below, and with them all 51 pass, as do the 2,028 unit tests of `Backend.Core`. The Cosmos DB suites were only compiled. Not tried: step 5 of section 5 (the skipped pairs), Lowkey Vault, Cosmos DB and Azure.

## Decisions

1. **The HSM level gets its own names: prefix `hsm-`.** The name still follows from the project alone, so the provider needs no state to find it.
2. **The provider checks the type and fails closed.** A key that isn't `RSA-HSM` is refused for the HSM level. The new prefix removes the known cause, the check covers the unknown ones (a key an operator made, another configuration mistake).
3. **Projects that used HSM before move by themselves**, through the existing re-wrap. A failing HSM key must not stop the checks of the project's other keys.
4. **The setting goes to production first, on its own.** It needs no build, stops new wrong keys at once, and makes a rollback safe: a rollback to an older build without the setting would move the secrets back to the software key. Other deployments with one vault get the same advice (section 8).
5. **Standard is left alone.** In a project where HSM came first, the Standard level keeps the hardware key it has. That is stronger than promised and costs about one HSM key a month.

Considered and rejected:

- **A second vault for the HSM keys.** Solves production, but needs a new vault, roles and a change of decision 8, and leaves the trap for everybody who hosts the platform with one vault.
- **A new RSA-HSM version of the same key.** Standard would use it too, and Microsoft's documentation doesn't say that the versions of one key may have different types.
- **The type check alone.** HSM could then not be allowed in any project that has a Standard key, which is nearly every project.

From CodeRabbit's plan:

- **Taken: a wrap checks the version it used.** A wrap names the key without a version, so the vault picks the newest one, which can be newer than the one that was checked (section 4).
- **Not taken: finding the envelopes to re-wrap by the whole key id.** The version is a random GUID in Key Vault and Managed HSM, unique across keys, and the host in a stored id can be written differently from the configured one (another case, a port of the emulator), which would re-wrap everything again at each run.
- **Not taken: an `_etag` predicate in the patch filter.** The patch already has `IfMatchEtag`; the test of section 7 with a pair that changes meanwhile proves it.

## Proposed Changes

### 1. The setting in production

`src/Platform/Deployment/modules/functions.bicep`, next to the two vault names:

```bicep
  // Both vault names of the API point at the one Premium vault, so the HSM level needs key names of its own: with the
  // prefix of the Standard level it would take that level's software key. Never remove it, also not for a rollback.
  AzureKeyVaults__default: keyVaultUri
  AzureKeyVaults__premium: keyVaultUri
  KeyValues__Protection__Hsm__KeyNamePrefix: 'hsm-'
```

A commit of its own, the first after this plan. It is merged together with the code, because no project uses the level yet; the order in production stays: `main.bicep` runs from the merged `main` before the deployment of the API is approved (Rollout, B before C).

### 2. The default prefix

`Backend.Core/src/KeyValues/KeyValueOptions.cs:58`: the default of the HSM level gets `KeyNamePrefix = "hsm-"`. A deployment that has two vaults and wants to keep its key names sets `kek-` itself.

### 3. The startup check

`KeyValues.Azure.KeyVault/src/KeyValueProtectionEntryPoint.cs`: `AddKeyVaultKeyProtection` throws `InvalidOperationException` when the Standard level and the HSM level (its vault or one of `OrganizationManagedHsms`) have the same host and the same prefix, both compared without case, as Key Vault compares names. The message names the two settings. It runs in emulator mode too, so a mistake shows on a developer's machine.

### 4. The type check

`KeyVaultKeyProvider`:

- `EnsureExpectedType(KeyVaultKey key)`: nothing to check unless `HardwareProtected`; otherwise the type must be `KeyType.RsaHsm`. If it isn't, the provider logs an error with the vault, the key name and the type, and throws.
- It runs on the key that `CreateIfMissingAsync` found or created, in `GetKeyInfoAsync` and in `RotateAsync`.
- `WrapAsync` goes through `EnsureKeyAsync`, which asks the vault once per process and key and keeps the answer. So a wrong key is refused before the first secret. A failed check also drops the key from `_ensuredKeys`, so the next write of that instance asks the vault again.
- A wrap names no version, so the vault uses the newest one. When the result names another version than the one that was checked (a rotation, or a version that an operator added), `WrapAsync` reads that version once, checks its type before it returns the wrapped key, and keeps it as the checked one. So a software version that is added later is refused at once on every instance, and an ordinary wrap costs no extra call. The Standard level and the emulator skip this.
- `UnwrapAsync` doesn't check: the secrets that were locked with the software key must stay readable, also for the re-wrap.
- The exception is `KeyValueErrors.KeyNotHardwareProtected()`, a `FeatureNotConfiguredException` with the existing code `ProtectionNotConfigured` (`501`): "The protection level 'Hsm' is not set up correctly in this deployment: its key is not protected by hardware." No new error code, so no change of the API document or the SDKs.
- The log entry of a created key also gets its type and `KeyProperties.HsmPlatform` (`2` is the FIPS 140-3 Level 3 platform), so the operator can prove a key from the logs.

### 5. Moving the projects that used HSM before

`IKeyEncryptionProvider` gets one member with a default, so the BYOK provider doesn't change:

```csharp
// The versionless id of the key the provider uses for the scope now; null when the platform doesn't choose the key (Byok)
// or has no vault of the level for the organization. It never throws.
string? GetKeyId(KeyValueScope scope) => null;
```

`KeyVaultKeyProvider` returns the id that `ToInfo` records, and finds its client with `TryGetClient`, never `GetClient`: the check asks before anything else, also in projects that don't allow HSM.

A recorded key is a **former key** when `GetKeyId` answers another id in the same vault (`IsFormerKey`, both compared without case). Its replacement counts as a new version, whatever the version is called. Another vault, for example after an organization got its own Managed HSM, is a different move: the envelopes there can't be opened with the new client. It behaves as today.

For a former key, `CosmosKeyValueMaintenanceService.CheckKeysAsync`:

1. runs at once, without waiting for the 20 hours since the last check;
2. also covers a project that doesn't allow HSM any more, because older versions of its secrets keep the level until they expire;
3. leaves the level alone while the deployment has turned it off, or while another re-wrap is open. It then neither reads nor creates the key, also in a check that is due: the key of the new name may not exist yet, and a `404` would keep the open re-wrap from ever running. This is decided on the policy as the run has updated it so far, because the Standard key may just have started a re-wrap of its own;
4. otherwise checks that the target isn't deleted, creates the key (`EnsureKeyAsync`), reads it fresh (`GetKeyInfoAsync`), records it and starts the re-wrap of the level. The same hourly run then moves the envelopes;
5. completes only when nothing was skipped: `RewrapAsync` counts the pairs that changed meanwhile (`412`) and leaves the re-wrap open while there are any (`Remaining` is their number, `CompletedAt` stays empty), so the next hourly run finds them. A pair that is gone (`404`) doesn't count.

**One level must not stop the others.** Today an exception for one key ends the whole check of the project. The levels become independent (`CheckLevelAsync`): a failed call to the level's provider, whatever its exception (the SDK also throws `AuthenticationFailedException`, `AggregateException` after its retries, and `TaskCanceledException` when a call times out), is logged as an error (`The key/value maintenance of {Organization}.{Project} failed for the {Protection} key`), its recorded key stays, and the other level, the BYOK check and an open re-wrap go on. A cancelled run, `TargetDeletedException` and `NotFoundException` still end the run of the project: the check of the target runs outside the level's `try`. When only a former key, or a Standard key that the policy doesn't know yet (424-167), brings the check forward, the run touches that key alone, so one that keeps failing saves nothing, doesn't raise the policy's version and is tried again every hour.

**A project that allows HSM again.** `EnableAsync` makes sure of the key of the new name, but leaves a former key recorded. The next hourly check then replaces it together with the re-wrap. A project that allows HSM for the first time needs nothing: its first recorded key already has the new name.

### 6. The purge

`DeleteProjectKeysAsync` of the HSM level also tries the names of the former prefix `kek-`, with and without the instance, in its own vault or Managed HSM. In the shared vault the Standard level deletes the same names; the second delete finds nothing (`404` or `409`) and isn't counted, as today.

### 7. Tests

- **`KeyValues.Azure.KeyVault/test`** (no Docker): the fake Key Vault of the reproduction becomes `FakeKeyVault`, an `HttpMessageHandler` behind a real `KeyClient` that keeps the key type of every version. Tests:
  - Standard then HSM, and HSM then Standard, in one vault: two keys, `RSA` and `RSA-HSM`;
  - a rotation of one level leaves the other level's version alone;
  - a software key under the HSM name is refused on ensure, wrap, read and rotate with `ProtectionNotConfigured`, also when it is a version added after a successful wrap, and an envelope locked with it still opens;
  - a rotated hardware key is read once more, not at every wrap;
  - emulator mode doesn't check the type;
  - `GetKeyId` is the id that is recorded, and `null` without a vault for the organization;
  - the purge deletes the former names, in the shared vault and in a vault of its own, and never the customer's key;
  - the startup check: same vault and prefix refused, also through a Managed HSM entry and with another case; two vaults with one prefix accepted.
- **CI:** `.github/workflows/Platform.Storyteller-backend.yml` runs only `testint` of this project today. Its unit tests join the matrix of the first job.
- **`KeyValues.Azure.KeyVault/testint`** (Lowkey Vault): `Write_WrapsWithTheKeyOfTheProjectsInstance_AtBothLevels` also checks that the two keys differ; `KeyVaultKeyEraserTests` expects `hsm-` for the HSM level and a deleted former key.
- **`Backend.CosmosDb/test`** (emulator container): `FakeKeyEncryptionProvider` implements `GetKeyId` and gets a method that gives it another key id together with a version no other key of the fake has, as in Key Vault. The re-wrap compares only the version at the end of the id, so with the id alone it would find nothing to move. The tests build the services on a provider of their own, as `KeyValueAvailabilityTests` does, because the suite shares one HSM fake. `KeyValueMaintenanceTests`:
  - a project with a former HSM key: the next run records the new key and moves the current values, the history, a deleted pair and another view; the values still open and the `ttl` stays;
  - a second run changes nothing;
  - nothing happens while the level is turned off, or in a deleted project;
  - while another re-wrap is open, the HSM key is neither read nor created, also in a forced check, and the open re-wrap completes; the next run moves the HSM key;
  - a project that no longer allows HSM but has older HSM versions is moved, also when it allows HSM again before the check;
  - a pair that changes during the re-wrap leaves it open, and the next run moves its former version;
  - an HSM key that fails: a new version of the Standard key is still recorded, the policy version doesn't grow every hour, and the error is logged.
- **Admin UI automation tests:** on the mock, `src/Platform/UI.Admin.AutomationTests/src/Tests/Settings/SettingsKeysRecipientsTests.cs:217` (Testiny case 215) expects `hsm-{organization}-{project}`. Step 3 of the case names the mock's key, so the case changes too, and `Narration/case-steps.json` is read again with `CaseStepsSnapshotUpdate`. `scripts/Record-Tests.ps1` records the test again.
- **CLI automation tests:** case 449 stores a Standard secret before it allows HSM, the order that broke, and checks in `kv policy` that the two key ids differ. The Testiny case, its narration and `docs/Platform/Cli.AutomationTests/test-cases.md` change with it.

### 8. Documentation

- `docs/Platform/Storyteller/key-values.md`: the HSM level (its own name, the type check, why the prefix matters with one vault), rotation and the daily check (former keys, one level doesn't stop the others), the purge, the configuration example (`KeyNamePrefix` of both levels), local development (what the emulator can't show). An upgrade note for other deployments with one vault: set `KeyValues:Protection:Hsm:KeyNamePrefix` to `hsm-` before the upgrade and keep it, because a rollback without it moves the HSM secrets back to the software key.
- `docs/Platform/Deployment/cookbook-azure-production.md` (step 7: the `az functionapp config appsettings set` command, the settings table and the checks), `decisions.md` (decision 8 and the row about key names), the comment of `modules/keyvault.bicep`.
- `docs/Platform/Deployment/runbook-azure-production.md`: the smoke check of a Standard secret, the purge, the rollout below, and **Rolling back the API**: the setting stays with an older build too, and `main.bicep` is never run from a checkout without it.
- `docs/github/workflows.md`, `CLAUDE.md` and the header comment of `Platform.Storyteller-backend.yml` list the suites of that workflow: the unit tests of `KeyValues.Azure.KeyVault` join them.
- `src/Platform/ui.admin/src/app/mock/key-values.ts:289` and `key-value-handlers.ts:273`: the mock's HSM key gets an `hsm-` name.
- Once the rollout is proven: the HSM row of the public security page (424-274, pull request 276) and the printed security overview, which both tell the reader not to rely on HSM yet.

## Rollout

The steps that touch production are the owner's.

**A. Look first (reads only)**

1. Which projects use the level. In the Data Explorer of the database `42.Platform.2S`, container `organizations`:

   ```sql
   SELECT c.Organization, c.PartitionKey, COUNT(1) AS Versions
   FROM c WHERE c.Content.Protection = "Hsm" GROUP BY c.Organization, c.PartitionKey
   ```

   Container `core`, the projects that ever allowed it, and whether they are deleted:

   ```sql
   SELECT c.Key, c.KeyValues.Standard.KeyId AS StandardKey, c.KeyValues.Hsm.Key.KeyId AS HsmKey, c.Deletion
   FROM c WHERE IS_DEFINED(c.KeyValues.Hsm.Key.KeyId)
   ```

2. For each `HsmKey`, its type:

   ```powershell
   az keyvault key show --id <HsmKey> --query "{type:key.kty, platform:attributes.hsmPlatform}" -o table
   ```

   `RSA` confirms the problem in production, `RSA-HSM` means HSM came first in that project.

The queries and the command were checked against the code and the documentation, but not run.

**B. The setting (section 1)**

1. Merge, then `what-if` and `create` of `main.bicep` as in the runbook. Expect only `+ KeyValues__Protection__Hsm__KeyNamePrefix` in `prod-2s-api-fa/appsettings`. The Function App restarts.
2. For each project found in A that isn't deleted, an Administrator chooses **Rotate now** for HSM. That creates the hardware key and starts the re-wrap. Don't rotate the Standard key of the same project before the re-wrap is done: a project keeps one re-wrap at a time, and the second would replace the first (424-447). If there are many projects, continue with C soon instead: until then, the hourly check of these projects fails with a `404` in the log.

**C. The code (sections 2 to 8)**

1. Merge, approve the deployment of the API, wait for the next full run of the hourly timer.
2. Check the log for `The key/value maintenance of … failed` and for the error of the type check.

**D. Prove it**

1. In a test project: a Standard secret first, then allow HSM, then an HSM secret. **Settings → Secrets** shows two keys, `kek-…` and `hsm-…`, and `az keyvault key show` answers `RSA` and `RSA-HSM` with platform `2`.
2. No stored version of the level uses another key. The result must be empty, apart from deleted projects:

   ```sql
   SELECT c.Organization, c.PartitionKey, COUNT(1) AS Versions FROM c
   WHERE c.Content.Protection = "Hsm" AND NOT CONTAINS(c.Content.Encrypted.KeyId, "/keys/hsm-")
   GROUP BY c.Organization, c.PartitionKey
   ```

   - **Deleted projects and organizations** may be left: the maintenance doesn't touch them. In `core`, `SELECT c.Key FROM c WHERE c.PartitionKey = "access" AND IS_DEFINED(c.Deletion)` lists them. The purge removes their data (14 days by default), or the next hourly run moves them after a restore.
   - **Any other project** in the list: choose **Rotate now** for HSM there, wait for the hourly run and query again.
3. A regression run, not a proof: turn the feature `Hsm` on for the target of the CLI automation tests and run case 449.

**E. Tell the people concerned.** A re-wrap changes the key that locks a secret's data key, not the data key itself. The former wrapping stays in the backups of Cosmos DB for 7 days, and the software key stays in use for Standard. If A finds a customer's project, its Owner learns from us what happened and since when. Whoever needs "only ever protected by hardware" replaces the secret itself after D.

**Rolling back.** The API can go back to an older build at any time while the setting of B stays. An older build then keeps using the `hsm-` keys. Without the setting it would find the `kek-` key again, take it for a new version and move the secrets back to the software key.

**Turning the level off instead.** `Availability.SecretLevels.Hsm=false` stops the level within minutes, but it also refuses to read the HSM secrets that exist (`409 FeatureNotOffered`), and a resolved configuration that binds one fails as a whole. It is a useful first step only when A finds no project that uses the level **and** B has to wait. Turn the level on again right after B.1: while it is off, **Rotate now** is refused and nothing is moved. The commands are in the runbook, "Turning a machine kind or a secret level off".

## Not in this plan

- **The rotation interval of the HSM level has no effect.** An Administrator can set it (`HsmRotationInterval`), and it is stored and shown, but the provider always uses the deployment's `RotationInterval` (`KeyVaultKeyProvider.cs:331`, `:384`). It needs an issue of its own.
- **One re-wrap per project at a time** (424-447) and **the shared version of the policy** (424-170) stay as they are. The move of section 5 waits for an open re-wrap and saves the policy once more. A person who rotates the Standard key while the move runs still replaces its re-wrap; the query of D.2 finds what is left.
- **A project that moves to its own Managed HSM** can't open its former envelopes. That was so before.
