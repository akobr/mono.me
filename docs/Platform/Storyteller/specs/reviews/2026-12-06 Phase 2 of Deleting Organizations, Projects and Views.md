# Phase 2 of Deleting Organizations, Projects and Views

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

## Overview

Phase 2 (§13 to §16) of [2026-12-06 Delete an Organization, a Project or a View with a Restore Window and a Background Purge](../2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md): the eleven deletion routes of the API, the order of their checks, the deleted-target gate in every route, the routing and OpenAPI changes, and their tests. Commit `2a1e0c919` and the review fixes after it. The tests of `Api.Functions` pass in Debug (8916) and Release (8915, and the one test that skips itself in Release) after the review fixes.

## What Was Done

### 13. Functions

- `Api.Functions/src/V1/DeletionHttp.cs` (tag `Access`): `GetAccessPointDeletionPreview`, `DeleteAccessPoint`, `GetAccessPointDeletion`, `GetDeletions`, `RestoreAccessPoint`, `PurgeAccessPoint`. `Api.Functions/src/V1/ViewDeletionHttp.cs` (tag `Annotations`): `GetViewDeletionPreview`, `DeleteView`, `GetViewDeletion`, `RestoreView`, `PurgeView`. `GetViews` takes `includeDeleted` (Administrator, as `discover`). The two DELETEs reuse the routes of the access point and of the view.
- `DeletionRequests.cs` holds the shared checks. Every delete, restore and purge checks in the spec's order: `EnsureUser`, `EnsureNoActor` (new; any actor gets `403 ActorRestricted`), the role (`CheckUserMayManageDeletionAsync` for access points, which reads the account once and applies no gate; `CheckUserAccessToProjectAsync(Administrator)` for views), `409 ExhibitionInUse` or `409 DefaultViewProtected`, `confirm` (compared exactly with the normalized key or the view name as routed; restore too), `EnsureRecentSignIn`, the service.
- `ActorRefusedOperations` lists the six mutations, for which `ActorRestrictionMiddleware` answers a `ReadOnly` actor with `ActorRestricted` instead of `ActorReadOnly`.
- **Deviations**: the 202 answers carry a `Location` header to `…/deletion?id=`; the early exhibition check builds `ExhibitionDeletionProtection` from `IOptions<ExhibitionOptions>` (the service still checks the registered `IDeletionProtection`); the preview of `default` is refused with 409 before the service too; the Owner of an organization who is not a member of a project is refused on its view routes, as on every other project route.

### 14. The gate

- `CheckAccessAsync` and `CheckUserAccessAsync` read `IDeletionStateReader.GetStateAsync` after the role or machine check (users fresh, machines from the 60-second cache) in every build; users get `404 OrganizationDeleted`/`ProjectDeleted` with the notice, machines a bare 401. Organization-only checks read the organization's stamp. The state is kept in the request's items (`FunctionContextItemKeys.DeletionState`). The reader resolves with `GetRequiredService`, so the gate fails closed.
- `EnsureViewActiveAsync(request, organization, project, view)` (**deviation**: no `IAccessService` parameter, it is not needed) is called by 89 handlers for 90 view inputs: every `{view}`, the configuration diff's `{viewTo}` and the key/value audit's `?view=`. No request body names a view.
- `GET v1/access/account`, and the accounts that `JoinExhibition` and `AcceptInvitation` return, leave deleted targets out (`DeletedTargetFilter`). A deleted exhibition project or organization is not offered, and a join that races a delete answers 404.
- **Deviation**: on the machine path the gate sits before the annotation restriction and the scopes, so a machine of a deleted target gets 401 whatever its scopes.

### 15. Routing, OpenAPI, errors

- `Constraints.View = ":regex(^(?!views$))"` on the `{view}` of the configuration, export, import, key/value and template routes (16 colliding pairs found by `RouteDispatchTests`).
- `OperationAccess.UserOnly` (11) and `StepUp` (6), `OpenApiExportTests.UserOnlyOperations`, `ErrorResponse` for every 400/403/404/409 of the new operations, `confirm` required, `ForbiddenResponseDocumentFilter` naming `ActorRestricted` for the six. `CreateView` and `UpdateView` document `409 ViewDeleted`. The description of the access audit lists the six new actions.

### 16. Tests

- `DeletionHttpTests` and `ViewDeletionHttpTests`: the role matrices (Owner of the project and of the organization allowed; Administrator for points, Contributor, Reader, every machine kind and every actor refused), stale sign-in, missing or wrong `confirm`, the exhibition, `default`, the order of the checks, the Owner restoring and purging a deleted organization, a project of a deleted organization, a non-member without `Details`.
- `TenantRoutes` classifies the eleven functions (the point routes are API-gated in the handler, `GetAccessPointDeletion` service-gated, `GetDeletions` caller-level); `TenantRoute` gained `View`, `ActorsRefused` and `OrganizationOwnersManageProjects` (an Owner of organization A legitimately manages a project of A named like B), and a new check proves that every service call names only the target in A.
- `DeletedTargetGateTests` walks every HTTP function for a user, the delegated user and the four machine kinds against a deleted organization, project and view (each view input in turn), asserts that 89 gated functions name a view, lists the exceptions with their reasons, and proves that a deletion in organization B is never read for callers of A. A mutation check (removing one view gate, the audit's query view and the machine check) made it fail 56 cases.
- `DeletedTargetAccessCheckTests` covers every check method, role first, the machine cache, fail closed and a wiring test that the API's registrations resolve the Cosmos reader. `DeletionTimerTests` proves that a purge setting out of range stops the start of a host with the API's registrations.

## Review

An adversarial review with three lenses (the gate, the lifecycle routes, the contract) and a skeptic per finding confirmed three defects; all are fixed with tests that fail without the fix:

1. **A dotted organization route value got past the gate.** A route such as `acme.app/x` matched the role of the key `acme.app.x` but read the stamps of a missing organization `acme.app`, so a member could read a deleted legacy dotted project. The user gate now reads the stamps of the access point the role check matched (the key split at its first dot), and `EnsureViewActiveAsync` uses the same pair.
2. **The machine gate checked the machine's own project, not the route's.** It now also gates the route's target, split the same way, so a deleted legacy dotted project refuses its machines.
3. **The person who deleted a target, or asked for its purge, kept reading `Projects`, `Progress` and `Report` after losing the right to manage it.** Only those who may manage the target get the details; the others read the notice.

Two claims were rejected after verification: the body of a `…Deleted` answer is written with the API's JSON options (string enums, no nulls), and the `(?!views$)` constraint is the one the spec asks for on the colliding routes only (`views` is a reserved view name, as `usage` is for the key/value list). After the fixes the tests of `Api.Functions` pass in Debug (8916) and Release (8915 and the one that skips itself).
