# Phase 3 of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

Phase 3 (§17) of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md): both SDKs regenerated from the OpenAPI document `0.10.67`, the deletion helpers of the TypeScript SDK, the conformance vectors, the wording of the .NET provider and the hosting readers, and MCP. Commits `7d0f95d10` (the regeneration) and `ca191013b`. The suites pass: `Sdk.NSwag/test` 595, the TypeScript SDK 514 (and the smoke test that needs a live API skipped), `Configuration/test` 676 (2 Unix-only skipped), `Hosting/test` 570, `ConfigurationFormats/test` 616, `Mcp/test` 831, `Cli/test` 2578, `Aspire.Hosting/test` 164, `Configuration.KeyVault/test` 87, the coverage checks of `Cli.AutomationTests` 9, and the admin UI's unit tests 3040 with its typecheck and build.

## What Was Done

### 17. Clients of the API

- **The document.** `Sdk.NSwag/open.api.v0.10.67.json` (exported by `OpenApiExportTests`); `sdk.typescript` keeps only that copy.
- **C# SDK.** Regenerated with NSwag 14.6.3 (a regeneration of `0.10.58` first proved the committed file had no hand edits). `IAccessApiClient` gained the six access point operations and `IAnnotationsApiClient` the five view operations; `GetViewsAsync` takes `includeDeleted` before the cancellation token (a breaking change noted in the readme); `UpdateViewAsync` throws `ApiException<ErrorResponse>` for its new 409. The nine methods the hand-written twins copy are byte-identical, so the twins did not change. Every .NET client of the SDK builds unchanged.
- **TypeScript SDK.** Regenerated with Orval (`0.10.67`; a second generation is identical). `lib/errors.ts` exports `organizationDeletedCode`, `projectDeletedCode`, `viewDeletedCode` and the type guard `isDeletedTarget(error)` (404 or 409 with one of the codes), with tests; the readme documents the operations, the step-up list, the audit actions and deleted targets. No reader of `Details` was added; the readme shows the cast.
- **The admin UI** got labels for the six new audit actions and the `View` target kind in this phase, because its `Record` maps fail the typecheck with the regenerated SDK (**deviation**: §19 put this in Phase 5).
- **Conformance.** `errors.json` has the three vectors (`404 … is definitive and keeps its code`), `suite.json` is `1.2.0`, and `conformance.md` lists the version and the codes.
- **.NET wording.** `ReadFailures.DescribeDeletedTarget` names a deleted organization, project or view; `DocumentReader.Describe` and `CatalogReader.DescribeRead` use it before the generic 404 (**deviation**: one shared helper). Classification stays by status. `configuration-provider.md` and `hosting.md` say so.
- **MCP.** No delete, restore or purge tool. `ApiErrors.Read` also reads the JSON body of a plain `ApiException` (404 or 409) with one of the three codes, never its `Details`; the twelve "missing" checks use `ApiErrors.IsNotFound`, which leaves the deletion codes to `ApiErrors.ToResult`, and one catch-all of `UnderstandingTools` lets them through. `list_views` says that deleted views are left out. New `DeletedTargetTests` (a guarded write into a deleted project and view, `get_template`, `list_views`) and a catalog test that no tool deletes, restores or purges an organization, project or view. `mcp.md` and the user page say what is not offered.
