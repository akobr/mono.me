# Phase 2 of the Record of the Accepted Agreements

Linear: [424-279](https://linear.app/424fun/issue/424-279/record-which-versions-of-the-cla-and-dpa-each-account-accepted-api-and).

## Overview

This review covers phase 2 of [the spec](../2026-11-30%20Record%20the%20Accepted%20Versions%20of%20the%20CLA%20and%20the%20DPA.md), the API (sections 7 to 15) and the server's documentation of section 20. The section `Legal` names the current versions and links of both agreements, all four or none. `GET v1/access/agreements` returns them, `POST v1/access/account/agreements` records the acceptance of an existing account, and creating an account, or a join of the exhibition that creates one, needs the current versions or answers `409 AgreementVersionsOutdated`. Local settings and Bicep set version `0.1`; a partial set of the Bicep parameters fails the deployment.

## What Was Done

### 7. Settings

- `Api.Functions/src/Agreements/AgreementsOptions.cs` (section `Legal`, the six settings, `IsConfigured`, `IsValid`, the parsed dates, an ordinal `Matches`) and `AgreementsEntryPoint.AddAgreements` with `ValidateOnStart`, called from `Program.cs` next to `AddExhibition`. The message names the six settings, never a value.
- The rules of the spec, plus: a version is matched with `\z`, so a trailing line break is refused; no value may have white space around it; "http on localhost" means the host `localhost` exactly.

### 8. Models

`V1/Models/AgreementVersions.cs`, `CurrentAgreements.cs` and `AgreementDocument.cs`, with `Required.Always` on the required members; `AccountCreate` has the two versions.

### 9. The check and its error

`ErrorCodes.AgreementVersionsOutdated` (409). `Agreements/AgreementVersionsCheck.Accept` throws the spec's message, which names the current versions, or returns the `AgreementAcceptanceCreate` with the configured dates; the three routes share it.

### 10. `GET v1/access/agreements`

`V1/AgreementsHttp.GetAgreements`: user-only, no service call, `404` without a body when nothing is configured, `Cache-Control: no-store` (also on the `404`, so a cached `404` can't hide a version configured later), options read per request through `IOptionsMonitor`.

### 11. `POST v1/access/account/agreements`

`AgreementsHttp.AcceptAgreements` in the spec's order: `EnsureUser`; any delegated actor `403 ActorRestricted` ("Only the person accepts the agreements, not a client that acts for them."); `404` with `ErrorCode NotFound` when nothing is configured; the body (`400` when missing); the check; `AcceptAgreementsAsync(GetIdentityUniqueId(), … SignIn …)`; `200 Account`. After the review the body is documented as required (`Required = true`), so both SDKs take it as a required parameter, and the `400` says "The body is missing, or it is not the versions of the agreements."

### 12. `POST v1/access/account`

The existing order stays: an existing account still gets its bodyless `400` first, then the body checks. The check runs before the names are read, and the acceptance goes with `Path = Organization`. The `409` is documented with an `ErrorResponse` (`AgreementVersionsOutdated`, and `AccountExists` of a concurrent create).

### 13. `POST v1/access/exhibition/join`

An optional `AgreementVersions` body (malformed: `400`), read after the exhibition check, so a deployment without an exhibition still answers `404` first. The versions count only when the join creates the account; the check runs before `CreateAccountAsync`, outside its catch. **Deviation:** `ExhibitionHttp` takes `IOptions<JsonOptions>?` to read the body, with the MVC defaults as fallback. The `409` description names both codes, and the join's retry still retries `Conflict` only.

### 14. Tables and tests

- `Definitions` (routes, operation ids; `ResponseAccount` mentions the agreements), `OperationAccess.UserOnly`, `OpenApiExportTests` (`UserOnlyOperations`, the new `Document_AgreementOperations_ArePublished`, the exhibition's body and `400`, the request-body table), `OpenApiDocumentTests` (the members of `AccountCreate`), `TenantRoutes` (both new functions `TenantGate.Caller`), three rows in `RouteDispatchTests`. `ReadOnlyOperations` is untouched: a ReadOnly actor is refused every POST.
- `AgreementsOptionsTests` (77), `AgreementsHttpTests` (28), and new cases in `MembersHttpTests` and `ExhibitionHttpTests` with exact call sequences, in both builds.

### 15. Deployment and local settings

- `local.settings.json`: version `0.1` and the two 42for.software URLs.
- `main.bicep`: six `legal*` parameters (default `''`) and, after the review, `legalCustomerLicenseVersionChecked`, which calls `fail()` when one to three of the four are set or a date is set without them, so a mistake never turns the agreements off silently. `modules/functions.bicep` writes `Legal__*` as one all-or-none fragment plus the two optional dates. `prod.bicepparam` sets `0.1` and the two URLs.

### 20. Documentation (server)

- `docs/Platform/Storyteller/access.md`: a section "Agreements" (settings, the record and its paths, the check, the routes, the question of the admin UI, the notices, the limits), the routes of "Accounts", the join's body in "Exhibition", and the error rows (with an `AccountExists` row that was missing).
- `docs/Platform/development.md`, the Deployment README (parameters, later runs), the cookbook (8.3), the runbook ("Publishing a new version of an agreement", the first rollout in the order admin UI then API, and "Roll forward, not back"), and the Storyteller line of `CLAUDE.md`.
- After the review, `docs/Platform/Storyteller/authentication.md`: the `403 ActorRestricted` of an acceptance through an actor, the `409 AgreementVersionsOutdated`, and the versions a Keycloak registration sends.

## Review

1. **Should fix, fixed:** a partial set of the `legal*` parameters left the agreements off without an error (the `fail()` check above).
2. **Should fix, a merge gate:** with this phase alone, local runs refuse the current admin UI and `sform` (no versions sent). Phase 4 makes them send the versions; nothing was merged or deployed in between.
3. **Nits, fixed:** the acceptance's body documented as optional, its `400` text, and `authentication.md` (above).

## Validation

- `dotnet test --project src/Platform/Storyteller/Api.Functions/test`: Debug 4425/4425, Release 4424 passed and 1 skipped (the Debug-only start guard); after the body fix the affected classes 57/57.
- `dotnet test` of `Backend.Core/test` 1693/1693, `Mcp/test` 809/809, `Cli/test` 2578/2578.
- `az bicep build` of `main.bicep` and `domains.bicep`, `az bicep build-params` of both parameter files with dummy `PLATFORM_OWNER_*` values: exit 0, no warnings. `fail()` runs only at deployment, so the failing case was not run.

## Left for later

- Format checks of the Bicep parameters (Bicep has no regex); the API's start check refuses a bad version, URL or date.
