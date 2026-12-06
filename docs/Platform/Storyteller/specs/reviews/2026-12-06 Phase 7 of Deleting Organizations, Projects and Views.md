# Phase 7 of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

Phase 7 (§21, §22) of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md): the documentation, the purge settings in the deployment templates and the CI workflow of the backend suites. Phase 6 (§20, the automation cases) shipped with Phases 4 and 5 (see their reviews). Commits `df4746f35` (deployment), `9aeb14d63` (CI) and `cc143422b` (docs). The three Bicep entry points and their parameter files build with `az bicep build` and `build-params`; the workflow parses; the 87 relative links the docs added resolve.

## What Was Done

### 21. Documentation

- `docs/Platform/Storyteller/access.md`: line 7 names the organization Owner's exception; views (`includeDeleted`, `409 ViewDeleted`); a new **Deletion** section (who may and the order of the checks, the routes, the lifecycle with its statuses, what a deleted target answers, the purge and its stages, the name and the Managed HSM hold, receipts, storage, the settings); roles, actors, the exhibition's `409 ExhibitionInUse` and every new error code.
- `access-audit.md` (the six actions, view records, records kept by the purge, the `CreatedAt` bound), `annotation-lifecycle.md` (#containers: the gate and the purge by query and batches, pacing, D6), `key-values.md` (the instance in the key name, the `409` of a soft-deleted name, deleting the keys of a purged project, BYOK untouched), `export-import.md`, `authentication.md` (step-up, `ActorRestricted`, revocation timing), `data-sets.md`.
- D6 of the shared-container spec has a note that 424-390 delivered it, with links to the spec and `access.md#deletion`.
- `docs/42for.net/platform/admin-ui.md`: the step-up actions, the Danger zone, organization settings and a section on deleting projects, organizations and views. (`docs/42for.net/cli/sform.md`, `mcp.md`, `conformance.md` and `configuration-provider.md` were updated in their phases.)
- Deployment: `cookbook-azure-production.md` §8.3 (the two settings), the runbook's **Operating the purge** (logs, open and failed jobs, stuck jobs and the exhibition hold, the name release, removing a Managed HSM binding, keys), `decisions.md`.
- A check pass compared every statement with the code and corrected thirteen of them (for example, a stranger never gets `409 AccessPointExists` for a deleted name but `403`; a `404`/`409` on a key delete is not counted; a federated token exchange of a deleted project answers `400 invalid_request` like a missing project).
- **Deviations**: the Managed HSM role that deletes keys is documented as **Managed HSM Crypto User** (Microsoft's role table gives `keys/delete` to it; Crypto Officer recovers and purges), where §8 said Crypto Officer; `Recently deleted` on organization settings lists the organization's deleted projects, and a deleted organization is restored from Organizations or its deep link (its own pages are gone). The CLI's doc of starter commands (`documentation/cli.md`) was left as it is.

### 22. Deployment and CI

- `src/Platform/Deployment`: optional `deletionRetentionDays` (0–365) and `deletionMaxRequestUnitsPerSecond` (1–10000) in `main.bicep`, written by `modules/functions.bicep` as `Deletion__RetentionDays` and `Deletion__MaxRequestUnitsPerSecond` only when set; `parameters/prod.bicepparam` leaves them `null`; `modules/keyvault.bicep` says that the API deletes the keys of purged projects (soft delete and purge protection keep them 90 days). A parameter file with retention 400 is refused (BCP327).
- `.github/workflows/Platform.Storyteller-backend.yml`: on pull requests and pushes to `main` that touch `src/Platform/Storyteller/**` or the root build files, by hand and callable; a matrix of the unit suites `Backend.Core`, `Access.AzureAd`, `Access.Keycloak`, `Access.AuthKit`, and one of the container suites `KeyValues.Azure.KeyVault/testint` (Lowkey Vault) and `Backend.AzureStorage/testint` (Azurite). Listed in `docs/github/workflows.md`, the naming convention and the root `CLAUDE.md`.
- Still in no workflow (not asked by §22): `KeyValues.Azure.KeyVault/test`, `Access.Federation/test`, `Access.Certificates/test`, `Sdk.NSwag/test` and the `Binding.*` tests.
