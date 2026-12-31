# A Key of Its Own for the HSM Level (424-597)

## Overview

This review covers the code of [2026-12-31 A Key of Its Own for the HSM Level.md](<../2026-12-31 A Key of Its Own for the HSM Level.md>). In a vault that serves both secret levels, the HSM level took the software key of the Standard level when that one came first, because both named their key the same. The HSM level now has key names of its own, refuses a key that is not in hardware, and the hourly maintenance moves the secrets of a project that used the level before. The steps in production (the setting, the deployment, the proof) are the owner's and are not done yet. Nothing here ran against Azure.

## What Was Done

### 1. The setting in production

`modules/functions.bicep` sets `KeyValues__Protection__Hsm__KeyNamePrefix` to `hsm-`, in a commit of its own. `main.bicep` and `prod.bicepparam` compile, and the compiled template has the setting.

### 2. The default prefix

`KeyValueOptions`: the HSM level's `KeyNamePrefix` is `hsm-` by default.

### 3. The startup check

`KeyValueProtectionEntryPoint.EnsureKeysOfTheirOwn` refuses to start when the Standard level and the HSM level, or one of the Managed HSM entries, share a host and a prefix. It compares both without case and runs in emulator mode too.

### 4. The type check

As planned, in `KeyVaultKeyProvider`: `EnsureExpectedType` for a key that is created, read or rotated, and `EnsureExpectedVersionAsync` for a version that a wrap used and nobody has checked yet. The refusal is `KeyValueErrors.KeyNotHardwareProtected()` (`501 ProtectionNotConfigured`). An unwrap doesn't check.

A rotation keeps the type of the key's newest version. So a key that was accepted and then got a software version is rotated first and refused afterwards: the vault has one more software version, but nothing is recorded or locked with it.

### 5. Moving the projects that used HSM before

- `IKeyEncryptionProvider.GetKeyId` and the extension `IsFormerKey` (`KeyEncryptionProviderExtensions`).
- `CosmosKeyValueMaintenanceService`: `CheckKeysAsync` goes through the levels one by one (`CheckLevelAsync`), then the customer's key (`CheckCustomerKeyAsync`). `RewrapAsync` stays open while pairs changed under it.
- `CosmosKeyValuePolicyService.EnableAsync` leaves a former key recorded.

Four things go beyond the plan. The first three come from the review of the code (section 9):

- **A customer's vault that can't be reached** no longer ends the check of the project. The Azure SDK answers a vault name that doesn't resolve with an `AggregateException`, which the BYOK provider doesn't translate. Every failure is now recorded as `Health = Unavailable`.
- **A timeout during a re-wrap** no longer ends the run for the projects after it, and one version that fails doesn't stop the others. The error in the policy names no resource of the deployment when it comes from the vault; the log has the exception.
- **Settings that an Administrator saves during a check** are kept. On a version conflict the maintenance wrote its older copy of the customer's key and of the HSM settings back.
- **A warning** says when a former key waits for the open re-wrap of another level.

### 6. The purge

`DeleteProjectKeysAsync` of the HSM level also deletes the names with the former prefix `kek-`, with and without the instance.

### 7. Tests

| Suite | Result |
| --- | --- |
| `KeyValues.Azure.KeyVault/test` (`FakeKeyVault` keeps the type of every key version) | 36 passed, 38 after section 10 |
| `KeyValues.Azure.KeyVault/testint` (Lowkey Vault) | 21 passed |
| `Backend.Core/test` | 2132 passed |
| `Api.Functions/test` | 9689 passed |
| `Backend.CosmosDb/test` | 1278 passed, 8 skipped (they need the classic emulator), in two halves on fresh vNext emulators. After section 10, which adds one test, the 366 tests of the key/value, audit and deletion classes ran again and passed |
| `DbCreator/test` | 236 passed |
| `Cli/test`, and the self tests and coverage checks of the CLI suite | 3012 and 151 passed |
| Checks and narration of the admin UI suite | 308 passed |
| Admin UI: lint, type check, Vitest | clean, 3805 passed |

- The former-key tests are a class of their own, `KeyValueFormerKeyTests`, not part of `KeyValueMaintenanceTests`: they need providers, a deletion state and an availability of their own.
- `FakeKeyEncryptionProvider` derives its key from the key id and the version of the envelope. Before, one key opened everything, so a test could not notice an envelope with a wrong key id.
- **The tests were checked with broken code.** Eleven changes were put into the code on purpose, among them the old prefix, an unwrap by the name of today, no type check after a rotation and a failing level that stops the others. Each one failed at least one test.
- **CI:** the unit tests of `KeyValues.Azure.KeyVault` joined the matrix of `Platform.Storyteller-backend.yml`.
- **CLI case 449** stores a standard secret before it allows `hsm` and compares the two key ids. It is built, but was not run: it needs a target that offers the level.
- **Admin UI case 215**: the test, the mock, step 3 of the Testiny case and `case-steps.json` say `hsm-`.

### 8. Documentation

`key-values.md`, the cookbook, `decisions.md`, the runbook (the section "A key of its own for the HSM level", the rollback rule, the purge and the check of phase 12), `docs/github/workflows.md` and `CLAUDE.md`. The public security page and the printed overview wait for the proof of the rollout, as planned.

### 9. The review of the code

A review by several agents looked at the provider, the maintenance, the tests and the documents, and tried to refute each finding. All confirmed findings are fixed: the three of section 5, five gaps in the tests, the snapshot of case 215, and these corrections of the documents:

- **Rotate now** records the new key at once, but the stored versions move with the next hourly run.
- A rotation replaces an open re-wrap of the other level (424-447), so the runbook says not to rotate the other key before the re-wrap is complete.
- A failed key check comes back the next day, and every hour only for a key that has to be created or replaced, or a re-wrap that can't finish.
- The vault's audit log is off in production at present, so the runbook names other ways to find out who made a key.
- Deployments whose HSM level has a vault of its own get new key names too. They keep the old ones by setting the prefix `kek-` before the upgrade.

### 10. After the Grok review

The review of pull request #310 found nothing that blocks it. Each finding was checked against the code, and what was right was fixed.

- **One error per run for a re-wrap that fails unexpectedly.** Section 5 made one failed version a warning instead of the end of the project's run. That also took the error away that reached Sentry before, which takes errors only. `RewrapAsync` now logs one error per run when a version failed with an exception that the platform doesn't know (a missing right, a timeout, a defect), however many versions failed. The warnings per version stay.
- **A replaced key is logged.** `CheckLevelAsync` logs a warning with the project and both keys. Before, only the provider's line of a created key showed it, without the project.
- **What a changed prefix does** is now said plainly in `key-values.md`: every project that uses the level gets a new key and a re-wrap.
- **The runbook** has the two new log lines, says that only errors reach Sentry, and puts the public security texts after the proof of the rollout.
- **New tests:** `VersionsThatAllFail_LogOneErrorPerRun` and `TheKeyThatTheProviderRecorded_IsNoFormerKey` (both levels, with and without an instance); `AVersionThatFails_…` and `AFormerKey_IsReplacedAtTheNextRun_…` also check the log. With the two log lines taken out, 6 of the 38 former-key tests fail.
- **Not changed:**
  - A former key is still any other name in the same vault, not only `kek-` at the HSM level. With that restriction a changed prefix would still create the keys at the next write, and the daily check of every other project would fail with `404`. Whether the name should come from the setting at all is 424-602.
  - No alert for a re-wrap that stays open for days: a re-wrap of a level that is turned off waits on purpose, and the deployment has no alerts on logs. One re-wrap per project is 424-447.
  - Vaults are still compared by host, as in the whole provider. The start is refused by mistake only for two emulators on one host whose prefixes somebody made equal, and the message says what to do.
  - `FormerHsmKeyNamePrefix` stays a constant: it names keys that exist. Taken from today's default, it would miss them once the default changes.
  - The extra reads of a key right after its rotation (at most 8 at once), and the hourly warning of a former key that waits: the runbook's query finds that project only by the warning.

## Known Limits

- **Not shown against Azure:** that the vault creates an `RSA-HSM` key on platform 2 under the new name, and that an `RSA-HSM` version can be added to a key whose newest version is a software one (the runbook's repair, marked as not tried). Step 3 of the runbook's section proves the first.
- **One re-wrap per project** (424-447): a former key waits for the re-wrap of another level, and a rotation of the other key can replace the move. The query of the runbook's step 4 finds what is left.
- **A re-wrap doesn't change the data key.** The former wrapping stays in the backups of Cosmos DB until they expire.
