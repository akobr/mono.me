# Rebase onto Main of Deleting Organizations, Projects and Views (424-390)

Date: 2026-12-27

## Overview

The branch of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md) was rebased onto `main` at `df7b49db5`, 482 commits after its old base. The 20 commits kept their content and order; the hashes in the seven reviews of the phases are those after the rebase, and the numbers in them (tests, cases, versions) are those of the day each review was written. A review of both sides together then found where features of `main` that are newer than the branch and the deletion did not fit, although nothing conflicted in the text. `f321da725`, `f478d9548` and `afccef7b1` fix that.

## What Was Done

### 1. The conflicts

- **OpenAPI and the SDKs.** The document is `0.10.90`, exported from the rebased API; both SDKs are generated from it, and a fresh export and generation change nothing. The conformance suite is `1.3.0`: the three vectors of deleted targets on top of `main`'s `1.2.0`.
- **The automation projects.** `main` split the suites (`UI.Admin.Automation`, `Cli.Automation`, `Automation.Shared`), so the page objects, `DisposableTargets` and the disposable organization moved there, next to `main`'s `OrganizationSteps`. The cleanup of a disposable project is registered before the project is created.
- **The catalogues.** 283 cases in `2SC`, 256 in `2SP`, with `case-steps.json`, `test-cases.md` and the guide's numbers to match; `CommandCoverageTests` counts the new commands.
- **The admin UI's mock** takes the storage key `2s-admin:mock-db:6`, above both sides' versions.
- **Docs, workflows, templates.** Both sides' sections, rows and parameters are kept.

### 2. What the features of main needed

- **The exhibition's protection reads the current settings.** Since 424-449 the API's own configuration names the exhibition's project while the API runs, and `ExhibitionDeletionProtection` read its options once, so the named project could be deleted. It now reads `IOptionsMonitor` on every question; `DeletionHttp` takes the registered `IDeletionProtection`.
  - With the pins alone (the organization and the owner, at every start until the first read), every project of the organization is protected, with a message of its own, and the purge looks again after 5 minutes instead of a day (`IDeletionProtection.GetRetryDelay`, `DeletionTiming.UndecidedProtectionRetry`).
  - Settings that fail the validation leave the last valid ones in force.
- **The acceptance of the agreements** answers the account without its deleted targets, as the other routes that return the caller's account do.
- **The inventory of the deleted-target gate** knows `main`'s new functions (agreements, health, the clients' configuration), each with its reason.
- **The recording selector.** `PlatformTest.CleanUpAsync` named the API helpers of the deletion, and `main`'s source graph follows every test into it, so a change of these helpers would have selected all 256 tests for a new recording. The cleanup is now a delegate that only a test with a disposable target sets; `SourceGraphTests` checks it.
- **The output models of the CLI suite** leave out the progress lines of `--wait`, which differ from run to run.
- **`Platform.Storyteller-backend.yml`** has a concurrency group per run on `main`, as its sibling got, so a quick merge does not cancel the tests of the one before.

### 3. What the docs say now

- **Kept after a purge:** the notices about the agreements (`agn.*`), with the access audit and the accounts. They are the platform's record of what it told an Owner.
- **The runbook** warns that a build from before 424-390 undoes deletions (it drops the stamps at every write of an access point), and that `42dotnet`, `42dotnet.main` and `42dotnet.deploy-check` must not be deleted. Nothing in the code refuses that; only the exhibition is protected.
- **The exhibition playground** can delete its view `stage`; the texts that said no view can be deleted, and those of the load test's cleanup about organizations, are corrected.
- **Machine certificates.** Since 424-437 a machine's certificate is on its own document, so the stage `Credentials` removes shared certificates, trusted issuers and the retired records `mcert.*`.

### 4. Tests

Run on the rebased branch: `Api.Functions/test` 9345 (Debug and Release, one skipped by design in Release), `Backend.Core/test` 1837, `DbCreator/test` 229, `Mcp/test` 857, `Cli/test` 2932, the unit tests of the certificates (139 and 45) and of the three identity providers (141, 138, 242), `Automation.Shared/test` 70, the self tests and coverage checks of `Cli.AutomationTests` 150, the target-free checks of `UI.Admin.AutomationTests` 129 and of the journeys 53, the TypeScript SDK 524, and the admin UI's lint, typecheck, Vitest 3529 and Playwright flows 634 (30 skipped as before).

Not run on this machine, because Docker did not answer: the Cosmos DB, Key Vault and Azurite suites and the visual screenshots. The workflows of the pull request run them. The automation cases need a deployed target and were not run.
