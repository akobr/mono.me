# Rebase onto Main of Deleting Organizations, Projects and Views (424-390)

Date: 2026-12-27

## Overview

The branch of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md) was rebased onto `main` at `df7b49db5`, 482 commits after its old base. The 20 commits kept their content and order; the hashes in the seven reviews of the phases are those after the rebase, and the numbers in them (tests, cases, versions) are those of the day each review was written. A review of both sides together then found where features of `main` that are newer than the branch and the deletion did not fit, although nothing conflicted in the text. `649ad9c1c`, `104b9399a` and `d07f01683` fix that.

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

### 5. The second rebase, onto 424-241

On the same day the branch was rebased again, with its 30 commits, onto `main` at `e513cb0c6`: the nine commits of [2026-12-06 Exact Organization and Project in the Machine Access Check](../2026-12-06%20Exact%20Organization%20and%20Project%20in%20the%20Machine%20Access%20Check.md) (424-241). A route whose organization, project or view is no name now answers `400 InvalidName` before any credential is read, and a machine acts only in the project its credentials were issued for.

- **The access checks** take `main`'s order and values: the names, the project of the credentials, the machine, its policy; then the deleted-target gate; then the annotation restriction and the scopes. The gate reads the stamps of exactly the organization and project of the route.
- **The gate of legacy dotted projects is gone from the project routes.** Phase 2 split `{organization}.{project}` at its first dot, so that `acme.app/x` could not read a deleted legacy project `app.x` of `acme`. No such route gets past the names now, so `a80cdb1df` keeps only its other half (who reads the details of a deletion) and has a new subject. The routes that take the key of an access point (`{key}`) still name a legacy dotted project, and split it as the deletion service does.
- **A view with a dot in its name** cannot be deleted alone any more: its lifecycle routes answer `400 InvalidName`, like every route that names it. Only writes from before 424-241 created such views, `?discover=true` still lists them, and the admin UI still offers Delete for them, which fails with that `400`. They go with their project; `access.md` says so now.
- **The MCP server** reads two untyped bodies: `main`'s `400`, and our `404` and `409` of a deleted target. A `400` never counts as a deleted target.
- **OpenAPI and the SDKs.** `main` documents the `400` on every route of an organization and left the generation for later. It is new on 22 operations of the document, which stays `0.10.90`; both SDKs are generated from it (`1e81e372b`), and a fresh export and generation change nothing. The hand-written `GetProjectSettingsConditionalAsync` of the C# SDK throws the same `ApiException<ErrorResponse>` for it as the generated method.
- **The tests** (`a4975aca1`): the machines of the gate's tests carry the project they call; the names of B that are no names expect `400`; the lifecycle routes of a view are part of `main`'s test of dotted views.

Run after it: `Api.Functions/test` 9016 in Debug and Release (one skipped by design in Release; fewer than before, as the cases of dotted routes are gone), `Backend.Core/test` 1845, `DbCreator/test` 229, `Mcp/test` 861, `Cli/test` 2932, `Sdk.NSwag/test` 610, `Access.Federation/test` 538, the unit tests of the certificates (139 and 45) and of the three identity providers (141, 138, 242), the .NET provider, formats and hosting (788, 616, 610), the bindings (192, 239, 2429), the exhibition playground (1237), `Automation.Shared/test` 70, the self tests and checks of the three automation suites (150, 122, 53), the TypeScript SDK 524, and the admin UI's lint, typecheck and Vitest 3529. Docker still did not answer, so the suites on containers run in the pull request only.

### 6. The third rebase, onto 424-115

Later that day the branch was rebased with its 35 commits onto `main` at `159697a91`, which has 424-76, 424-132 and 424-115 (pull request 249). Git found no conflict; two places in the tests did not fit. The hashes in the reviews are those after this rebase.

- **The two id prefixes.** 424-115 removed `CosmosClientCertificateStore.RetiredRecordIdPrefix` (`mcert.`) and made `CosmosSharedCertificateStore.IdPrefix` (`scr.`) private. Only the first still had a use, in `DeletedTargetMachineTests`, which now names the prefix of the old records itself. The use of the second went with the query of the machine list, which `main` selects by `IS_DEFINED(ma.ObjectId)`; the purge and its preview already tell a machine by its `ObjectId` and `AccessKey`, and name no prefix.
- **The lost-race helper of 424-76** (`LostRace` in `Api.Functions/test`) builds its own request services. Without a reader of deletion states the deleted-target gate fails closed, so 14 tests got a `500` instead of the `409`; the helper registers `DeletedTargets.Ambient` now, like the other tests' requests. No product code changed.
- **OpenAPI and the SDKs**: a fresh export and generation change nothing.

Run after it: `Api.Functions/test` 9040 in Debug and Release (one skipped by design in Release), `Backend.Core/test` 1845, `DbCreator/test` 229, `Mcp/test` 900, `Cli/test` 2955, `Sdk.NSwag/test` 610, `Access.Federation/test` 538, the unit tests of the certificates (139 and 45) and of the three identity providers (141, 138, 242), the .NET provider, formats and hosting (788, 616, 610), the bindings (192, 239, 2429), the exhibition playground (1237), and the self tests and checks of the three automation suites (150, 129, 53). Three tests failed once while many suites ran at the same time and passed when their suite ran alone: two name queries (the time limit of a regular expression) and the Director's `GuardTests.TheOpenMode_OnADeployedHost_StopsTheService`. The suites on containers, `DeletedTargetMachineTests` among them, were only built here, as Docker did not answer; they run in the pull request.
