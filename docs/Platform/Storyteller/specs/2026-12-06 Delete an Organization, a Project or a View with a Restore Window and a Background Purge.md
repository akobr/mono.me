# Delete an Organization, a Project or a View with a Restore Window and a Background Purge

Linear: [424-390](https://linear.app/424fun/issue/424-390/delete-an-organization-a-project-or-a-view-api-routes-with-a-restore).

Line numbers refer to the tree this plan was written against (`63ed4d860`). No application code is changed by this document. Paths are under `src/Platform/Storyteller/` unless they start with `src/` or `docs/`. The coding plan CodeRabbit attached to the issue was read as a second opinion; the ideas taken from it are named where they are used. The draft was reviewed before implementation through three lenses (security, concurrency, feasibility); the changes that review asked for are in this version.

## Problem

No route of the API deletes an organization, a project or a view. Members, machines, annotations and key/value pairs can be removed; their containers cannot. So:

- a customer cannot leave the platform, and nobody can clean up a test organization (the load test of 424-244 had to leave `loadtest` behind);
- a view created by mistake stays forever;
- decision D6 of the shared-container spec (`docs/Platform/Storyteller/specs/2026-11-09 Shared Organization Container.md` line 214) promised a background job that deletes an organization's items "when it comes", and 424-243 (the offboarding path) waits for it.

A target lives in many places: its access point, every member's account, invitations, machines and their registrations at the sign-in providers, the items of eleven partitions in `organizations`, the key-encryption keys in Key Vault or a Managed HSM, and export and import archives in Blob storage. Removing it has to be ordered (access first, the access point last), resumable, isolated from every other tenant with the same names, and paced so that the free tier's 1000 RU/s stays usable for everyone else. A deletion must also be undoable for a while, as annotations and key/value pairs already are.

## Current State

### Access points, accounts and the access audit

- An organization is only its access point `apt.{org}` in `core`, partition `access`; a project is `apt.{org}.{project}` (`Backend.CosmosDb/src/Entities/Access/AccessPointEntity.cs`). The entity holds `Key`, `AccessMap`, `MachineAuthentication`, `KeyValues` (the key/value policy, including the recorded Standard and HSM keys and a BYOK key URI), `Description` and `Settings`. It has no deletion stamp, no creation time and no instance id.
- Accounts (`AccountEntity`, id = the identity's id, no prefix), invitations (`inv.{id}`, kept forever) and core access-audit records (`aca.*`, with `ttl`) share the single logical partition `access` with the access points.
- Six writers read a whole `AccessPointEntity` and replace it with `entity with { … }` and its ETag: `CosmosAccessService.UpdateAccessPointAsync` (L226), `UpdateMembershipAsync` (L877), `CosmosMachineAuthenticationPolicyStore.SetAsync`, `CosmosKeyValuePolicyStore.SetAsync` (L63), `CosmosProjectSettingsService.WriteAsync` (L146) and DbCreator's `Data.MergeMembershipAsync`. A new field survives them only as a property of the entity; none of them refuses a deleted point today.
- Role checks read only the account: `CosmosAccessService.GetAccountRoleAsync` (L104) returns `account.AccessMap[key]` for the exact key. An organization role grants nothing on its projects (`docs/Platform/Storyteller/access.md` line 7).
- `GetAccessPointsAsync` (L116) and `GetProjectsAsync` (L174) list points from the account's map; `GetProjectsAsync` never reads organization points.
- Changes and their audit record are written in one transactional batch of partition `access` (`UpdateMembershipAsync`, `CreateAccessPointsAsync` L969); `AccessAuditRecords` (`Backend.CosmosDb/src/Accessing/AccessAuditRecords.cs`) builds the records (`ForAccessPoint` into core, `ForProject` into `{project}.access` or `{project}.federation`). `AccessAuditAction` (`Abstractions.Annotations/src/Model/AccessAudit.cs` L10-30) takes new values at its end; `AccessAuditTargetKind` has `Account`, `Machine`, `Issuer`, `Certificate`.
- `CosmosAccessAuditLog.QueryAsync` (L32-77) reads records by `c.Organization` (and `c.Project`) only, so a new organization or project with a purged name would read the old trail.
- `CreateAccessPointsAsync` refuses a taken name with `409 AccessPointExists`.

### Machines and their credentials

- Machines live in `organizations`, partition `{project}.access` (id = machine id), with machine certificates `mcert.*`, shared certificates `scr.*` and access-audit records `aca.*`. Federated issuers live in `{project}.federation` with their own `aca.*` records; the issue's list of partitions misses `.federation`.
- `CosmosAccessService.DeleteMachineAccessAsync` (L677-734) is idempotent: it removes the credential first through `PolicyAwareMachineAccessService` (Entra ID app, Keycloak client or WorkOS application for `ClientCredentials`; the API key hash and the certificate otherwise), then deletes the document with a `MachineDeleted` record. For `ClientCredentials` without a configured provider it throws `FeatureNotConfiguredException(MachineAccessNotConfigured)`.
- Caches per instance: machine authentication policy 60 s (`machauth:{org}.{project}`), federated issuers 60 s, client and shared certificates 5 min (misses 30 s), key/value policy 60 s.

### The request gate

- `Api.Functions/src/Security/HttpRequestDataExtensions.cs`: every data route calls `CheckAccessToProjectAsync` (L356), `CheckAccessToProjectMetadataAsync` (L370), `CheckAccessToAnnotationAsync` (L385) or `CheckAccessToAnnotationsAsync` (L401), which go through the private `CheckAccessAsync` (L559): a machine is read uncached from `{project}.access` (missing → `SecurityTokenException`, a bare 401) and checked against its credential policy and scopes; a user goes to `CheckUserAccessAsync` (L609) and its role on the exact key. Debug builds (DEV_AUTH) skip only the role check.
- The `Check*` methods receive no view.
- Members, invitations, grant and revoke, the caller's lists, the exhibition, the federated token exchange and certificate renewal check access in their services, not in the gate.
- `ActorRestrictionMiddleware` refuses every non-GET call of a `ReadOnly` actor with `403 ActorReadOnly` before the handler (`Api.Functions/src/Security/ActorRestrictionMiddleware.cs` L12, L57); nothing refuses an actor as such.
- `EnsureRecentSignIn` (L267) throws `StepUpRequiredException`; the convention is to refuse what a new sign-in cannot fix first (`docs/Platform/Storyteller/access.md` line 191).
- `ErrorResponseMapping.TryMap` (L183) maps `NotFoundException` → 404, `ConflictException` → 409, `InvalidInputException` → 400, `AccessDeniedException` → 403; `NotFoundException` is sealed and carries no details.
- Routes: `Api.Functions/src/Definitions.cs`; operation tables `Api.Functions/src/OpenApi/OperationAccess.cs`; every HTTP function must be classified in `Api.Functions/test/TenantIsolation/TenantRoutes.cs`. The host runs the first function by name whose route matches (`test/RouteDispatchTests`): `GET v1/{o}/{p}/views/{view}/deletion-preview` collides with `GET v1/{o}/{p}/{view}/configuration/{key}` and `…/{view}/key-values/{key}`, and `POST …/views/{view}/restore|purge` with `POST v1/{o}/{p}/{view}/key-values/restore|purge`.

### Views

- `IViewService` (`Backend.Core/src/Annotating/IViewService.cs`): `GetViewsAsync(org, project, discover)`, `CreateViewAsync`, `UpdateViewAsync` (PUT registers a missing view). `CosmosViewService` keeps registered views as `view.{name}` in `{project}.meta` and discovers implicit ones with `SELECT DISTINCT VALUE c.ViewName` over the project's partitions. `default` always exists. No write path checks a view; data items just carry `ViewName`.

### The data of a project in `organizations`

| Partition | Items | View field |
| -- | -- | -- |
| `{p}.rst.{r}`, `{p}.sbt.{s}` | annotations, configurations and versions, annotation audit | `ViewName` |
| `{p}.template` | templates, versions, state | `ViewName` |
| `{p}.schema` | schemas, versions, state | `ViewName` |
| `{p}.meta` | `view.{name}`, data-set seed records `seed.{view}.{set}` | none / `View` |
| `{p}.kv.{view}` | key/value catalog `kv.*` and versions `kvv.*` | `ViewName` |
| `{p}.audit` | key/value audit `kva.*` | `View` (nullable) |
| `{p}.usage` | usage counters `kvu.{day}` | none |
| `{p}.transfer` | export and import jobs `{view}.exp.{id}` / `{view}.imp.{id}` | `ViewName` |
| `{p}.access` | machines, `mcert.*`, `scr.*`, `aca.*` | none |
| `{p}.federation` | federated issuers, `aca.*` | none |

- Organization-wide queries must filter `c.Organization = @organization` (`OrganizationContainer.WithOrganization`; enforced in tests by `Backend.CosmosDb/test/OrganizationQueryGuard.cs`). A transactional batch covers one logical partition, at most 100 operations and 2 MB; a `DeleteItem` of a missing id fails the whole batch with 404 (`CosmosAnnotationService.Deletion.cs` L447). The closest delete loop is `CosmosKeyValueService.PermanentlyDeleteAsync` (L941-982). No RU pacer exists.
- Ids start with the view name, and a view named `aca`, `kv`, `seed` or `view` collides with type prefixes, so items are selected by properties, never by id prefix (`CosmosAccessAuditLog` L123 makes the same point).
- Background writers that can touch a target: `KeyValueUsageFlushService` (every 60 s, creates `kvu.*`), `KeyValueUsageSnapshotTimer` (daily, over `CosmosOrganizationCatalog.ListAsync`), `KeyValueProtectionTimer` (hourly, over `CosmosKeyValuePolicyStore.ListAsync`; creates a missing Standard key), the view-transfer worker.

### Jobs, archives and keys

- The view transfers are the job pattern (`Backend.Core/src/Transferring`, `Backend.CosmosDb/src/Transferring/CosmosViewTransferStore.cs`, `Api.Functions/src/Transfers/ViewTransferFunctions.cs`): a job item with an ETag claim and a `ttl`, a queue, a poison handler and an hourly timer. Nothing lists jobs, nothing resumes a stuck job, and with `functionMaximumInstanceCount = 10` a per-message RU budget is not a deployment's budget.
- Archives are `{organization}/{project}/{view}/{exports|imports}/{id}.zip` in container `configuration-transfers` (`ViewTransferNames.GetArchiveName`). `IViewArchiveStorage` deletes by name or by age; no prefix delete; `Backend.AzureStorage` has no tests.
- `KeyVaultKeyProvider.GetKeyName` (`KeyValues.Azure.KeyVault/src/KeyVaultKeyProvider.cs` L86-90) is `kek-` + 32 hex of SHA-256 of `{org}/{project}`, for both the Standard and the HSM level (same prefix; production points both vault names at the one Premium vault). The vault has purge protection and 90 days of soft delete (`src/Platform/Deployment/modules/keyvault.bicep`). Nothing deletes a key. A re-created project of a purged name would answer `409 ObjectIsDeletedButRecoverable` from Key Vault (surfacing as 500) on its first secret for 90 days. `_ensuredKeys` caches ensured keys per process without eviction.

### Clients

- sform: `Cli/src/Commands/AccessPoints/*` (`account points`), no view command; typed confirmation in `KeyValueDeleteCommand.cs` L34-45; polling in `Services/TransferPolling.cs`; exit codes by status in `Output/KeyValueConsoleExtensions.cs` L292-302 (401/403 → 44, other 4xx → 2).
- Admin UI: the switchers, the Overview, `/orgs` and the context guard read `Account.AccessMap` (`app/stores/session.ts`, `app/router/guards/context.ts`); `[org]` has no settings page; `ConfirmDialog.vue` has the typed confirmation the automation page object relies on; `useLeaveProject.ts` is the template for leaving a target and forgetting its queries; `useDeletionToast.ts` offers Undo.
- The .NET configuration provider (`ReadFailures.IsTransientStatus`) and the TypeScript SDK (`isTransientError`) classify by status, so every 404 is already definitive.
- The MCP server treats any 404 as "missing" in 13 places and reads only typed `ApiException<ErrorResponse>` bodies (`Mcp/src/Tools/ApiErrors.cs`).
- DbCreator provisions through `DataSetProvisioner` (`DbCreator/src/DataSets/DataSetProvisioner.cs` L41-143) and seeds base access through `Data.SeedAccountAccessAsync` (`Backend.CosmosDb/src/Data.cs` L18); neither knows about deletion.

## Proposed Changes

### Phase 1: The lifecycle, its storage and the purge (backend)

#### 1. Models (`Abstractions.Annotations`)

New file `Abstractions.Annotations/src/Model/Deletion.cs` (namespace `_42.Platform.Storyteller`), next to `AnnotationDeletion.cs` and `AccessAudit.cs`: `View` lives in `Abstractions.Annotations`, and `Abstractions.Access` already references it, so the types cannot live in `Abstractions.Access` without a reference cycle.

```csharp
public enum DeletionTargetKind { Organization = 0, Project, View }

// Pending: restorable until PurgeAfter. Purging: the purge has started (no restore). Purged: everything is removed.
// Restored: undone. Failed: the last attempt failed; the job resumes from its checkpoint at NextAttemptAt.
public enum DeletionStatus { Pending = 0, Purging, Purged, Restored, Failed }

public enum DeletionStage { Machines = 0, Credentials, Data, Keys, Archives, Invitations, Accounts, Sweep, Finalize, Done }

// The stamp on a deleted target (AccessPoint.Deletion, View.Deletion) and the Details of a 404 …Deleted.
public record class DeletionNotice
{
    public required DeletionTargetKind Kind { get; init; }
    public required string Organization { get; init; }
    public string? Project { get; init; }
    public string? View { get; init; }
    public required string DeletionId { get; init; }          // Guid v7 "N"
    public required DateTimeOffset DeletedAt { get; init; }
    public required AuditActor DeletedBy { get; init; }
    public required DateTimeOffset PurgeAfter { get; init; }
}

public record class DeletionProgress
{
    public required DeletionStage Stage { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }                  // no secrets, at most 500 characters
    public DateTimeOffset? NextAttemptAt { get; init; }
}

// What a purge removed (real counts, not the preview's).
public record class DeletionReport
{
    public int Projects { get; init; }
    public int Machines { get; init; }
    public int Credentials { get; init; }                    // mcert.*, scr.* and federated issuers
    public IReadOnlyDictionary<string, int> Items { get; init; } // per partition kind: rst, sbt, template, schema, meta, kv, audit, usage, transfer, access, federation, other
    public int Keys { get; init; }
    public int Archives { get; init; }
    public int Invitations { get; init; }
    public int Accounts { get; init; }
    public double RequestCharge { get; init; }
}

public record class AccessPointDeletion
{
    public required string DeletionId { get; init; }
    public required string Key { get; init; }
    public required DeletionTargetKind Kind { get; init; }    // Organization or Project
    public required DateTimeOffset DeletedAt { get; init; }
    public required AuditActor DeletedBy { get; init; }
    public required DateTimeOffset PurgeAfter { get; init; }
    public required DeletionStatus Status { get; init; }
    public IReadOnlyList<string>? Projects { get; init; }    // an organization: every project key it removes
    public DateTimeOffset? PurgeRequestedAt { get; init; }
    public AuditActor? PurgeRequestedBy { get; init; }
    public DateTimeOffset? RestoredAt { get; init; }
    public AuditActor? RestoredBy { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DeletionProgress? Progress { get; init; }
    public DeletionReport? Report { get; init; }
    public bool CanRestore { get; init; }                    // for the caller: Pending, before PurgeAfter, and the caller may restore
}

public record class ViewDeletion { /* the same members, with Organization, Project and View instead of Key and Kind,
                                      and WasRegistered (the view had a registration when it was deleted) */ }

public record class DeletionPreview
{
    public required DeletionTargetKind Kind { get; init; }
    public required string Key { get; init; }                // org, org.project or org.project.view
    public IReadOnlyList<string> Projects { get; init; }     // an organization: all its projects, members or not
    public int Views { get; init; }
    public int Annotations { get; init; }
    public int Configurations { get; init; }
    public int KeyValues { get; init; }                      // public pairs
    public int Secrets { get; init; }                        // Standard, Hsm, Byok and Hyok pairs
    public int Machines { get; init; }
    public int Members { get; init; }
    public int Invitations { get; init; }                    // pending
    public required DateTimeOffset CountedAt { get; init; }  // cached up to 3 minutes (decision 6 of the issue)
}

public record class DeletionList { public required IReadOnlyList<AccessPointDeletion> Items { get; init; } }
```

- `AccessPoint` and `View` get `DeletionNotice? Deletion` (null on active targets; set only where a caller asks for deleted ones).
- `AccessAuditAction` gets, at its end: `AccessPointDeleted, AccessPointRestored, AccessPointPurged, ViewDeleted, ViewRestored, ViewPurged`. `AccessAuditTargetKind` gets `View` at its end, with `AccessAuditTarget.View(name)`. A `…Purged` record carries the report as JSON in `NewValue`; `Detail` says `"purged after the restore window"` or `"purged at once"`.
- `ErrorCodes` (`Backend.Core/src/ErrorCodes.cs`): `ConfirmationRequired`, `OrganizationDeleted`, `ProjectDeleted`, `ViewDeleted`, `DeletionInProgress`, `ExhibitionInUse`, `DefaultViewProtected` and `TargetNotDeleted` (409: purge of a target that is not deleted; **not in the issue**, added because a purge of an active target needs its own answer).
- New exception `Backend.Core/src/TargetDeletedException.cs`: `TargetDeletedException(DeletionNotice notice, bool asConflict = false) : StorytellerException`, `ErrorCode` = `OrganizationDeleted` / `ProjectDeleted` / `ViewDeleted` by `notice.Kind`, message `"The project 'acme.web' was deleted on {DeletedAt:u}; it is restorable until {PurgeAfter:u}."`. `ErrorResponseMapping` maps it to 404 (409 with `asConflict`) and puts the notice into `Details` (for a machine without `DeletedBy`).
- **Who learns of a deletion.** The notice (and the `…Deleted` code) goes only to a caller who already passed the role or ownership check of the target, as every existing check answers today. Every path decides the role first and the deletion second. Everyone else gets today's answer, without `Details`: `403` from a role check, `409 AccessPointExists` when a stranger creates an organization of a deleted (or stub) name, `InvitationNotPending` when an invitee accepts an invitation to a deleted target.

#### 2. Settings (`Backend.Core/src/Deleting/DeletionOptions.cs`)

| Setting | App setting | Default | Range | Meaning |
| -- | -- | -- | -- | -- |
| `Deletion:RetentionDays` | `Deletion__RetentionDays` | 14 | 0–365 | The restore window: `PurgeAfter = DeletedAt + RetentionDays`. 0 is not special. |
| `Deletion:MaxRequestUnitsPerSecond` | `Deletion__MaxRequestUnitsPerSecond` | 200 | 1–10000 | The purge's RU budget for the whole deployment. |

Bound in `AddCosmosDbAnnotations` (`Backend.CosmosDb/src/EntryPoint.cs`, next to `AccessAuditOptions` L140-145) with `.Validate(…)` and `.ValidateOnStart()`, so a value out of range stops the API (and DbCreator) at start. Fixed values (constants in `DeletionTiming`, documented, not settings): the settling time of 2 minutes (no purge starts earlier than 2 minutes after its delete, so the 60-second caches of the target settle), the slice of one worker run (4 minutes), the job lease (5 minutes, only to detect a run that crashed), the receipt time to live (14 days) and the name release (6 minutes, §8: longer than the longest cache keyed by a target's name, the 5 minutes of client and shared certificates).

#### 3. The tombstones (`core`, partition `access`)

- `AccessPointEntity` gets:
  - `AccessPointDeletionEntity? Deletion` `{ DeletionId, DeletedAt, DeletedBy, PurgeAfter, PurgedAt? }`;
  - on a project point, `Dictionary<string, ViewDeletionEntity>? DeletedViews` keyed by view name, `{ DeletionId, DeletedAt, DeletedBy, PurgeAfter, WasRegistered }`. A view tombstone lives on its project's point, so one point read tells the gate everything about a project and its views, and the view's delete, its job and its audit record fit one batch of partition `access` (CodeRabbit proposed a separate view tombstone in `core/access` for the same reason);
  - `DateTimeOffset? CreatedAt` and `string? Instance` (12 hex characters), set when a point is created (§9, §10); absent on points created before this change;
  - `[JsonProperty("ttl")] int? TimeToLiveInSeconds`, set only on the stub of §8.
  All six whole-document writers keep these fields because they copy the entity with `with`; each of them now refuses (after its role decision, before its write) when the point **or its organization's point** carries a `Deletion`.
- An organization's deletion stamps only `apt.{org}`. Its projects inherit it: every reader checks the organization first, then the project, then the view ("ancestor first"). One batch deletes and restores an organization of any size, and restoring it leaves alone the projects deleted on their own before (their own stamps stay with their own windows).
- **"Deleted" has one definition for every reader and writer outside the request gate too**: `IDeletionStateReader.GetStateAsync(org, project).Find(view) is not null` (§5), or, for a list over many points, the stamps of the points and of their organization points read in the same query. A project of a deleted organization is deleted for the key/value maintenance, the usage snapshot, the policy stores, DbCreator, the invitations and the federated exchange alike.

#### 4. The deletion jobs (`core`, partition `access`)

New `Backend.CosmosDb/src/Entities/Access/DeletionEntity.cs`, id `del.{DeletionId}`: `Kind`, `Organization`, `Project?`, `View?`, `Key` (the access point key, the project key for a view), `TargetCreatedAt?` and `TargetInstance?` (the identity of the deleted point, for a view its project's, so a receipt is never shown to the owners of a later target of the same name), `DeletedAt`, `DeletedBy`, `PurgeAfter`, `Status`, `Stage`, `Cursor?` (the stage's position, e.g. the index of the next project), `Projects?` (an organization: the project keys found at the delete and again when the purge starts), `WasRegistered?`, `PurgeRequestedAt/By?`, `RestoredAt/By?`, `StartedAt?`, `CompletedAt?`, `Attempts`, `LastError?`, `NextAttemptAt`, `LeaseUntil?`, `SupersededBy?`, `Report`, and `ttl` only once the job is terminal (`Purged`, `Restored`: 14 days, a receipt). Add the type to `CoreTypes` of `EntityOrganizationTests`. Queries select jobs with `STARTSWITH(c.id, 'del.') AND IS_DEFINED(c.DeletionId) AND IS_DEFINED(c.Status)`.

Every state change is one transactional batch of partition `access`:

| Change | Batch |
| -- | -- |
| Delete | replace the point with its stamp (IfMatch) + create the job (`Pending`, `NextAttemptAt = max(PurgeAfter, DeletedAt + 2 min)`) + create the `…Deleted` record |
| Restore | replace the point without the stamp (IfMatch) + replace the job as `Restored` with its `ttl` (IfMatch) + create the `…Restored` record |
| Purge request ("Delete now") | replace the job with `PurgeRequestedAt/By` and `NextAttemptAt = max(now, DeletedAt + 2 min)` (IfMatch); the point's `PurgeAfter` is not changed |
| Claim | replace the job as `Purging` with `LeaseUntil = now + 5 min` (IfMatch) |
| Finalize | replace the point with its stub, or remove the view tombstone (IfMatch) + replace the job as `Purged` with its report and `ttl` + create the `…Purged` record |

- The ETag on the job makes a restore and a claim exclusive: whichever writes first wins, the other answers `409 DeletionInProgress` or stops. The service reads the status of each operation of a failed batch: a `412` on the job means the race was lost; a `412` on the access point (a membership change, a policy save, another view's delete) means both documents are read again and the attempt repeated, at most three times, as `UpdateAccessPointAsync` does. `CosmosKeyValuePolicyStore.SetAsync` likewise retries a `412` whose policy `Version` did not change instead of answering `PolicyVersionMismatch`.
- The role is decided again in every attempt, on the point maps read for that attempt (the point's `AccessMap` is the authority for changes, as in `UpdateMembershipAsync`): Owner of the organization, Owner of the project or of its organization, Administrator of the view's project. When the organization's Owner acts on a project, the organization's point joins the batch as an ETag-guarded no-op replace, as `CreateAccessPointsAsync` does. The API's check of §13 stays as the early `403`.
- A repeated delete returns the existing deletion and records nothing; a repeated restore of an active target returns it and records nothing.

#### 5. The service (`Backend.Core/src/Deleting/`)

```csharp
public interface IDeletionService
{
    Task<DeletionPreview> PreviewAccessPointAsync(string key, CancellationToken ct = default);
    Task<AccessPointDeletion> DeleteAccessPointAsync(string key, AccessCaller caller, CancellationToken ct = default);
    Task<AccessPointDeletion?> GetAccessPointDeletionAsync(string accessPointKey, string? deletionId, string actorId, CancellationToken ct = default);
    Task<IReadOnlyList<AccessPointDeletion>> GetDeletionsAsync(string accountId, CancellationToken ct = default);
    Task<AccessPoint> RestoreAccessPointAsync(string key, AccessCaller caller, CancellationToken ct = default);
    Task<AccessPointDeletion> RequestAccessPointPurgeAsync(string key, AccessCaller caller, CancellationToken ct = default);

    Task<DeletionPreview> PreviewViewAsync(string organization, string project, string view, CancellationToken ct = default);
    Task<ViewDeletion> DeleteViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken ct = default);
    Task<ViewDeletion?> GetViewDeletionAsync(string organization, string project, string view, string? deletionId, CancellationToken ct = default);
    Task<View> RestoreViewAsync(string organization, string project, string view, AccessCaller caller, CancellationToken ct = default);
    Task<ViewDeletion> RequestViewPurgeAsync(string organization, string project, string view, AccessCaller caller, CancellationToken ct = default);
}

// The gate's read: the stamps of an organization, a project and its views.
public interface IDeletionStateReader
{
    Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken ct = default);
    Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken ct = default);
}

public sealed record class DeletionState(DeletionNotice? Organization, DeletionNotice? Project, IReadOnlyDictionary<string, DeletionNotice> Views)
{
    public static DeletionState None { get; }
    public DeletionNotice? Find(string? view = null);       // the organization's, else the project's, else the view's
    public void EnsureActive(string? view = null, bool asConflict = false); // throws TargetDeletedException
}

// The worker the timer runs (§7).
public interface IDeletionWorker { Task<int> RunAsync(TimeSpan slice, CancellationToken ct = default); }

// Targets the deployment protects (the exhibition): delete and purge answer 409 ExhibitionInUse, and the worker fails such a job.
public interface IDeletionProtection { bool IsProtected(string accessPointKey, out string reason); }
```

The service's rules (the API checks roles, actors, confirmation and step-up before calling it, §12):

- Ancestor first: a project of a deleted organization answers `404 OrganizationDeleted` for every lifecycle call; a view of a deleted project `404 ProjectDeleted`. A target that does not exist answers `404 NotFound`.
- Delete: a view must exist (registered, or found in the data with `SELECT TOP 1` over `ViewName`); `default` answers `409 DefaultViewProtected`; a protected target `409 ExhibitionInUse`. An organization's deletion lists every project key of the organization in `Projects` (decision 3 of the issue).
- Restore: allowed while the job is `Pending`, that is before the purge has claimed it; otherwise `409 DeletionInProgress` (`Purging`, `Failed`), `404` after the purge. A `Pending` job past `PurgeAfter` that the worker has not claimed yet (it runs every minute, or the protection of §7 holds it back) is still restorable: nothing has been removed. `CanRestore` is shown while the job is `Pending` and before `PurgeAfter`.
- Purge request: `409 TargetNotDeleted` on an active target; repeated requests and a `Purging` job return the deletion as it is.
- `GetDeletionsAsync`: the jobs in `Pending`, `Purging` or `Failed` of the organizations the caller owns and of the projects the caller owns or whose organization the caller owns, newest first, with `CanRestore`.
- `GetAccessPointDeletionAsync` (ancestor first): for a project of a deleted organization the organization's job; otherwise the latest job of the key, or the job with `deletionId`. Readable by the members of the target (any role in the account map) and the Owner of its organization **only while the job's `TargetCreatedAt`/`TargetInstance` match the current point** (or the point is the same deleted one), and at any time by `DeletedBy` and `PurgeRequestedBy`. Otherwise `null` (the API answers 404). Callers who may not delete or restore the target get only the notice's fields (no `Projects`, `Report` or `Progress`). This is the minimal metadata the deep link of a deleted target needs (CodeRabbit's "receipt" idea); receipts reserve no name.
- `GetViewDeletionAsync` follows the same identity rule with the project's instance.
- Preview counts are cached for 3 minutes in each instance's memory (`IMemoryCache`), keyed by the target and its point's `Instance`/`CreatedAt`; the name release of §8 is longer, so a cached preview never reaches the owner of a later target of the same name.

`IDeletionStateReader` reads `apt.{org}` and `apt.{org}.{project}` with one `ReadMany` call. With `allowCached` (the machine path and background writers) the result is cached per instance for 60 s (`del:{org}.{project}`); users always read fresh, so a deletion is gone for people at once. `DeletionState` also carries the points' `CreatedAt` and `Instance`, which §6 uses to drop buffered writes of an earlier target of the same name.

#### 6. Leaving deleted targets out and refusing writes into them

Every item below applies "deleted" as defined in §3 (the point, or its organization's point, or the view's tombstone) and the rule of §1 on who learns of it (role first).

- `CosmosAccessService`: `GetAccessPointsAsync` and `GetProjectsAsync` leave out points with a `Deletion` and the projects of a deleted organization. `GetAccessPointAsync` still returns a deleted point (with `Deletion`) for internal callers. `GetMembersAsync`, `UpdateAccessPointAsync`, `UpdateMembershipAsync` (grant, revoke, member role, remove, join) and `CreateMachineAccessAsync`/`ResetMachineAccessAsync` refuse a deleted target or ancestor with `TargetDeletedException` after their role decision.
- `CreateAccessPointsAsync`: the existing ownership check of an existing organization comes first. A caller who owns a deleted organization gets `404 OrganizationDeleted` for a new project in it and `409 OrganizationDeleted` for a new organization of its name; anyone else gets today's refusal (`409 AccessPointExists`, no `Details`). A deleted project's name answers its Owners and the organization's Owners `409 ProjectDeleted`, others `409 AccessPointExists`. A stub of §8 answers `409 AccessPointExists` ("The name is not free yet."). New points get `CreatedAt` and, for projects, `Instance`.
- Invitations: `GetPendingInvitationsAsync` leaves out invitations to deleted targets; `GetInvitationsAsync`, `CreateInvitationAsync`, `ResendInvitationAsync` and `RevokeInvitationAsync` refuse them with `TargetDeletedException` after their Administrator check; `AcceptInvitationAsync` and `DeclineInvitationAsync` answer `409 InvitationNotPending` without `Details` (the invitee is not a member).
- Views (`CosmosViewService`): `GetViewsAsync(org, project, discover, includeDeleted = false)` leaves out deleted views (registered or discovered) unless `includeDeleted`, which adds them with `Deletion` (also a deleted implicit view, `IsRegistered = WasRegistered`). `CreateViewAsync` and `UpdateViewAsync` answer `409 ViewDeleted` for a deleted view. `IViewService.GetViewsAsync` gets the new optional parameter (the test fakes follow).
- The other whole-document writers of §3 refuse deleted points. `CosmosOrganizationCatalog.ListAsync` and `CosmosKeyValuePolicyStore.ListAsync` leave out deleted points and every project of a deleted organization (the organization points are read in the same partition), so the usage snapshot and the protection timer skip them. `CosmosKeyValueMaintenanceService` checks `GetStateAsync` again right before `EnsureKeyAsync`, `RotateAsync`, a rewrap and its policy save, so a run that started before a delete never creates a key or writes into a deleted target.
- Buffered writes: every buffered usage increment (`KeyValueUsageFlushService`) and every binding-read bucket (`CosmosKeyValueAuditLog`, keyed by organization, project and view) carries the time it was first recorded. At the flush, an entry is dropped when its target is deleted (the view's tombstone included), when the project's point is missing, or when the point's `CreatedAt` is newer than the entry's time (an earlier target of the same name). A flush that keeps failing therefore cannot write into a purged or re-created target.
- `ViewTransferService.ProcessAsync` fails a job whose organization, project or view is deleted ("The view was deleted.").
- `FederatedTokenExchangeService` and the certificate renewal refuse a machine of a deleted target (a 401, as other machine refusals).
- DbCreator: `DataSetProvisioner.ProvisionAsync` refuses a deleted organization, project or view with `DataSetException` before any write, also in a dry run (exit 2), and catches `ConflictException`/`TargetDeletedException` of `CreateViewAsync` and `CreateAccessPointAsync`. `Data.SeedAccountAccessAsync` and `Data.MergeMembershipAsync` skip a deleted point, or a project of a deleted organization, with a warning instead of adding the membership again or creating a missing project point.

#### 7. The worker

`DeletionWorker : IDeletionWorker` (`Backend.CosmosDb/src/Deleting/`) runs from a timer every minute (§13). Timer functions run as one instance per deployment, so one worker purges at a time and `Deletion:MaxRequestUnitsPerSecond` is the deployment's budget. This deviates from the issue's note to reuse the transfer queue: a queue would run up to ten purges at once (one per instance) and need a lease for the budget, which CodeRabbit proposed; "Delete now" waits for the next minute instead.

One run:

1. Finds due jobs: `Pending` or `Failed` with `NextAttemptAt <= now`, and `Purging` with `LeaseUntil < now` (a crashed run), organizations first, then by `NextAttemptAt`. A job of a project or view whose organization has a `Purging` or due job waits for it.
2. Before claiming, checks the job against its target:
   - the target's stamp carries the job's `DeletionId`: the job goes on;
   - the point exists without a stamp, or with another `DeletionId`: the job is stale (it was restored, and maybe deleted again) and becomes `Restored`;
   - the point is missing or a stub of §8, or its organization's point is: an ancestor's purge removed it, and the job becomes `Purged` with `SupersededBy` = the ancestor's `DeletionId`;
   - `IDeletionProtection` protects the target: the job is **not** claimed; it stays `Pending` (nothing started, so it stays restorable) with `LastError` "The exhibition uses this target." and `NextAttemptAt` one day later.
   Then it claims the job (§4).
3. Runs the stages from the job's `Stage` and `Cursor`, saving the job (stage, cursor, report, `LeaseUntil`) after every batch or every 10 seconds. A save that loses its ETag stops the run (another run took over). When the slice of 4 minutes ends, the checkpoint is saved with `LeaseUntil = now`, so the next minute's run resumes the job at once; the 5-minute lease only tells a crashed run.
4. On an exception: `Failed`, `Attempts + 1`, `LastError`, `NextAttemptAt = now + 1, 5, 15, 60 minutes, then every 6 hours`. `Attempts` counts failures in a row: a run that saved progress resets it. Re-claiming a `Purging` job whose lease expired counts as a failed attempt ("The previous run did not finish.") with the same backoff, so a crash that repeats does not loop every few minutes. On cancellation: the checkpoint is saved with `LeaseUntil = now + 1 min`.

The stages, in the issue's order (access first, the access point last):

| Stage | Project | Organization | View |
| -- | -- | -- | -- |
| `Machines` | `DeleteMachineAccessAsync(org, project, id, System)` for every machine of `{p}.access` (provider registration first; a `ClientCredentials` machine whose provider is not configured fails the job: the registration is never left behind silently) | every project, then the next | — |
| `Credentials` | every item of `{p}.access` and `{p}.federation` that is not an access-audit record (`mcert.*`, `scr.*`, issuers) | every project | — |
| `Data` | every item with `c.Organization = @organization AND STARTSWITH(c.PartitionKey, '{p}.')`, except access-audit records | every item with `c.Organization = @organization`, except access-audit records | items with `STARTSWITH(c.PartitionKey, '{p}.') AND c.ViewName = @view`, the whole `{p}.kv.{view}`, in `{p}.meta` `view.{view}` and the seed records with `c.View = @view`, and in `{p}.audit` the events with `c.View = @view` |
| `Keys` | the project's key-encryption keys (§9) | every project | — |
| `Archives` | blobs under `{org}/{project}/` | under `{org}/` | under `{org}/{project}/{view}/` |
| `Invitations` | `inv.*` with `AccessPointKey = key` (pending WorkOS invitations are revoked first, best effort) | the organization's and every project's | — |
| `Accounts` | every account whose `AccessMap` holds the key loses it (ETag replace) | the organization's key and every `{org}.*` key | — |
| `Sweep` | `Data` again (a late usage or audit write) | `Data` again | `Data` again |
| `Finalize` | first (with its own cursor) the open view jobs of the project become `Purged` with `SupersededBy`; then §4: the stub, the receipt, `AccessPointPurged` | first the open jobs of its projects and views become `Purged` with `SupersededBy`, then the project points are deleted (batches of at most 100), then the organization's stub, receipt and record | §4: the view tombstone removed, the receipt, `ViewPurged` |

An ancestor's job becomes `Purged` only once no job of its descendants is left open. Every delete of the `Finalize` stage tolerates 404 item by item, as the `Data` stage does.

Details:

- An access-audit record is recognised by its shape, `STARTSWITH(c.id, 'aca.') AND IS_DEFINED(c.AccessPointKey) AND IS_DEFINED(c.Action)`, so a view named `aca` is still removed and the evidence stays until `AccessAudit:RetentionDays` (decision 4 of the issue).
- Partition values of a sibling project whose name starts with `{p}.` (a legacy dotted name) are skipped.
- The `Data` stage queries pages of `id, PartitionKey` (at most 500), groups them by partition and deletes them in batches of at most 100 by the full hierarchical key. A batch that answers 404 (an item expired by its `ttl` or removed meanwhile) is repeated item by item, ignoring 404. Counts come from the deletes, not from the queries. The stage repeats until a query returns nothing.
- Accounts are found by scanning the accounts of partition `access` (`IS_DEFINED(c.UserName) AND IS_DEFINED(c.AccessMap)`, paged and paced) rather than only the points' maps: a stale account entry would otherwise give its old role on a re-created target of the same name.
- `RequestUnitPacer` (`Backend.Core/src/Deleting/RequestUnitPacer.cs`): every query page and batch reports its `RequestCharge`; the pacer waits `charge / MaxRequestUnitsPerSecond` seconds on the injected `TimeProvider`. A batch answering 429 waits its `RetryAfter` (1 s without one) and is repeated up to 10 times before the job fails; the SDK's own retries apply to queries and point operations.
- The worker logs progress, throttles, failures and the final counts, never values.

#### 8. Releasing the name

The project's finalize batch replaces the point with a stub: the same id and key, the `Deletion` stamp with `PurgedAt`, an empty `AccessMap`, no policies, settings or description, and `ttl = 360`. Every reader treats it as deleted; `CreateAccessPointsAsync` answers `409 AccessPointExists`. When Cosmos DB expires it, the name is free. The six minutes let every per-instance cache keyed by the old target's name expire before a new target of the same name can exist: key/value policy, machine policy, federated issuers and deletion state (60 s), client and shared certificates (5 min). An organization's stub works the same; its project points are deleted outright.

A dedicated Managed HSM is bound to an organization by its name (`KeyValues:Protection:OrganizationManagedHsms`, `KeyVaultKeyProvider.cs` L92-95). When the purged organization has such a binding, its stub keeps no `ttl`: the name stays reserved, the report says that an operator must remove the binding, and the worker's run gives the stub its `ttl` once the binding is gone (a cheap query of stubs without `ttl` at the start of each run). Otherwise a new organization of the same name would use the previous customer's HSM. The runbook documents the step and that the API's identity needs the HSM's local Crypto Officer role to delete keys there.

#### 9. Key-encryption keys and the instance of a project

- `AccessPointEntity.Instance` is set for every new project. `KeyValueScope` (`Backend.Core/src/KeyValues/Protection/KeyValueIdentity.cs` L4) becomes `KeyValueScope(string Organization, string Project, string? Instance)` with **no default**, so every place that builds a scope fails to compile until it passes the instance (null only for a point without one). `KeyVaultKeyProvider.GetKeyName` hashes `{org}/{project}/{instance}` when it is set and `{org}/{project}` otherwise, so the format stays `kek-` + 32 hex.
- One mechanism provides the instance: `IKeyValuePolicyStore` gets `Task<KeyValueScope> GetScopeAsync(string organization, string project)` (from the same cached read of the access point as the policy), and `ListAsync` returns the scope with each policy. `KeyValueIdentity.Scope` goes away; `EnvelopeValueProtector.EncryptAsync` builds the scope through `GetScopeAsync`, and so do the maintenance service (`CosmosKeyValueMaintenanceService.cs` L89, L162, L209: the hourly check, `RecordStandardKeyAsync`, rotation and rewrap) and the policy service (`CosmosKeyValuePolicyService.cs` L58, L181: enabling Standard and HSM). A test proves that wrap, ensure, record, rotate and rewrap resolve the same key name for a project with an instance.
- Existing projects keep their keys; envelopes keep decrypting through their stored versioned key id. A re-created project of a purged name gets a new instance and a new key name, so the soft-deleted key of its predecessor (purge protection, 90 days) no longer blocks it (CodeRabbit's design choice 4).
- New `IKeyEncryptionKeyEraser` (`Backend.Core/src/KeyValues/Protection/`): `Task<int> DeleteProjectKeysAsync(KeyValueScope scope, KeyValuePolicy? policy, CancellationToken ct)`. `KeyVaultKeyProvider` implements it for its level: the candidates are the recorded `policy.Standard.KeyId` and `policy.Hsm.Key.KeyId` and the derived names (with and without the instance) on its client (the organization's Managed HSM when one is configured). It deduplicates by vault and name, calls `StartDeleteKeyAsync` (404 and 409 count as already deleted), evicts `_ensuredKeys` and returns how many it deleted. A BYOK key (`policy.Byok.KeyUri`) is never touched: the policy is only forgotten with the point. Fakes and the BYOK provider delete nothing.
- `KeyVaultKeyProvider` maps Key Vault's `409 ObjectIsDeletedButRecoverable` on create to `409 Conflict` with a clear message instead of a 500.

#### 10. The access audit after a purge

`CosmosAccessAuditLog.QueryAsync` reads only records with `c.Time >= @since`, where `since` is the `CreatedAt` of the organization's point (and of the project's point for a project query) when it is set. A new organization or project of a purged name therefore never reads its predecessor's trail; the operator still can, in Cosmos DB, until the records expire (decision 4 of the issue).

#### 11. Archives (`Backend.AzureStorage`)

`IViewArchiveStorage.DeleteByPrefixAsync(string prefix, CancellationToken ct)` lists blobs by prefix (which must end with `/`, so `acme/web/` never matches `acme/web-2/`) and deletes them (`DeleteIfExistsAsync`), returning the count. `InMemoryArchiveStorage` and the test doubles implement it.

#### 12. Tests of Phase 1

- `Backend.Core/test`: `DeletionOptions` validation; `DeletionState` (ancestor first); `RequestUnitPacer` with `FakeTimeProvider`; the backoff schedule; the stage order per kind.
- `Backend.CosmosDb/test` (emulator, `OrganizationQueryGuard` active), new `Deleting/` folder:
  - delete, restore and purge request of a project, an organization and a view: the tombstone, the job and the audit record are written in one batch (`InterceptedRepositoryProvider` records the batch); idempotent repeats record nothing; restore after a claim answers `DeletionInProgress`; the organization cascade and a restore that leaves an earlier project deletion alone;
  - a purge of a project removes every partition of the project, keeps every item of a sibling project, of a same-named project in another organization and every access-audit record, and leaves the stub, the receipt and the `AccessPointPurged` record; the name is refused while the stub lives;
  - a purge of a view removes only that view's items from the shared partitions and its key/value partition, and keeps a same-named view of a sibling project;
  - every account and invitation of the target is cleaned up, an account outside the points' maps included;
  - an interrupted purge (a batch failed with 429, and a crash between a machine delete and its save) resumes without skipping or double counting;
  - the stale-job rules of §7 (restored, superseded by an ancestor's purge) and the protection that leaves a job `Pending`;
  - lists, invitations, the view service and the writers of §6 leave out or refuse deleted targets, the projects of a deleted organization included; a run of the key/value maintenance after an organization delete touches none of its projects; buffered usage and binding reads of a deleted or re-created target are dropped;
  - a purged and re-created organization and project: the receipts and the access audit of the predecessor are not readable by the new owners;
  - a non-member creating a deleted name, granting on a deleted key or accepting an invitation to a deleted target gets no `…Deleted` code and no `Details`;
  - request charges and the pacing of 429s run under the trait `Emulator=Classic`.
- `Access.Certificates/testint`: after a project purge the `mcert.*` items are gone and the certificate is refused.
- `KeyValues.Azure.KeyVault/testint` (Lowkey Vault): the Standard key (and the HSM one where the emulator allows) is deleted, a BYOK key is untouched, a new instance gets a new key name, and write, rotate and the hourly check use the instance's name.
- New `Backend.AzureStorage/testint` (Azurite through `Testcontainers.Azurite`, in `42.mono.slnx`): `DeleteByPrefixAsync` removes the target's archives and keeps `acme/web-2/` and other organizations.
- `DbCreator/test` and `DbCreator/testint`: a seed into a deleted organization, project or view is refused before any write, also as a dry run.
- Provider tests (`Access.AzureAd/test`, `Access.Keycloak/test`, `Access.AuthKit/test`): a purge's machine stage deletes each client-credentials registration (the provider clients mocked); where these suites already prove the delete, a purge-level test with a recording `IIdentityProviderMachineAccessService` in `Backend.CosmosDb/test` covers the purge.

### Phase 2: The API

#### 13. Functions

Access points (`Api.Functions/src/V1/DeletionHttp.cs`, tag `Access`):

| Method | Route | Function | Result |
| -- | -- | -- | -- |
| GET | `v1/access/points/{key}/deletion-preview` | `GetAccessPointDeletionPreview` | 200 `DeletionPreview` |
| DELETE | `v1/access/points/{key}?confirm={key}` | `DeleteAccessPoint` | 202 `AccessPointDeletion` |
| GET | `v1/access/points/{key}/deletion[?id=]` | `GetAccessPointDeletion` | 200 `AccessPointDeletion`, 404 |
| GET | `v1/access/deletions` | `GetDeletions` | 200 `DeletionList` |
| POST | `v1/access/points/{key}/restore?confirm={key}` | `RestoreAccessPoint` | 200 `AccessPoint` |
| POST | `v1/access/points/{key}/purge?confirm={key}` | `PurgeAccessPoint` | 202 `AccessPointDeletion` |

Views (`Api.Functions/src/V1/ViewDeletionHttp.cs`, tag `Annotations` as the other view routes):

| Method | Route | Function | Result |
| -- | -- | -- | -- |
| GET | `v1/{organization}/{project}/views?includeDeleted=true` | `GetViews` (changed) | the deleted views too, with `Deletion` (Administrator) |
| GET | `v1/{organization}/{project}/views/{view}/deletion-preview` | `GetViewDeletionPreview` | 200 `DeletionPreview` |
| DELETE | `v1/{organization}/{project}/views/{view}?confirm={view}` | `DeleteView` | 202 `ViewDeletion` |
| GET | `v1/{organization}/{project}/views/{view}/deletion[?id=]` | `GetViewDeletion` | 200 `ViewDeletion`, 404 (**not in the issue**: `sform story views delete --wait` needs it) |
| POST | `…/views/{view}/restore?confirm={view}` | `RestoreView` | 200 `View` |
| POST | `…/views/{view}/purge?confirm={view}` | `PurgeView` | 202 `ViewDeletion` |

Timer (`Api.Functions/src/Timers/DeletionTimer.cs`): `[Function(nameof(DeletionTimer))] Run([TimerTrigger("0 * * * * *")] TimerInfo timer, CancellationToken ct)` → `IDeletionWorker.RunAsync(TimeSpan.FromMinutes(4), ct)`.

The order of the checks in every delete, restore and purge (what a new sign-in cannot fix first):

1. `EnsureUser` → `403 AccessDenied` for machines;
2. `EnsureNoActor` (new) → `403 ActorRestricted` for a person through any actor, whatever its restrictions. `ActorRestrictionMiddleware` answers these functions with `ActorRestricted` instead of `ActorReadOnly` (a new `ActorRefusedOperations` list), so the code is the same for every actor;
3. the role: an organization needs its Owner; a project its Owner or the Owner of its organization (decision 2 of the issue); a view an Administrator of its project → `403 AccessDenied`. The access point routes use one new helper, `CheckUserMayManageDeletionAsync(access, key)`, which reads the account once, honours `UserRoleChecks.AreSkipped` and does **not** apply the deleted-target gate (otherwise nobody could restore a deleted organization); they call no other `Check*` helper. The view routes use the normal `CheckUserAccessToProjectAsync(…, Administrator)`, whose gate answers `404 OrganizationDeleted`/`ProjectDeleted` for a view of a deleted ancestor;
4. `default` → `409 DefaultViewProtected`; the exhibition (`ExhibitionOptions`) → `409 ExhibitionInUse` (delete and purge);
5. `confirm` must equal the target's name (the normalized key, or the view name as routed) → `400 ConfirmationRequired`; restore takes it too (the issue's general rule; the route table showed it only for delete and purge);
6. `EnsureRecentSignIn` → `401 StepUpRequired`;
7. the service (§5).

The reads (preview, deletion, deletions, `includeDeleted`) are for users only (machines `403`), open to actors, and need neither confirmation nor step-up. The preview needs the role of step 3. `GetAccessPointDeletion` is service-gated (`TenantGate.Service`): the handler passes `accessPointKey` and the caller's `actorId`, and the service applies the rule of §5. `GetDeletions` is a caller-level list (`TenantGate.Caller`).

#### 14. The gate

- `CheckAccessAsync` and `CheckUserAccessAsync` call `IDeletionStateReader.GetStateAsync(org, project, allowCached: isMachine)` **after** the role or machine check, so a caller without access to the target never learns it was deleted. A deleted organization or project answers `TargetDeletedException` (404 `OrganizationDeleted`/`ProjectDeleted`) to users and `SecurityTokenException` (401) to machines. It runs in every build; DEV_AUTH skips only the role. The state is kept in the request's items.
- New `EnsureViewActiveAsync(this HttpRequestData, IAccessService, string organization, string project, string view)` uses the state of the request (read again only when no `Check*` ran) and throws `404 ViewDeleted` (for machines too, without `DeletedBy`: a deleted view does not invalidate the project's machines). Every handler calls it for **every view it names**, right after its `Check*`: the `{view}` route value, the second view of the configuration diff (`{viewTo}`, `Definitions.cs` L167), a view given in the query (the key/value audit's `?view=`, `KeyValueUsageHttp.cs` L61) or in the body (a copy or compare between views). The view lifecycle routes call it for no view; the access point lifecycle routes call nothing of the gate.
- The service-gated routes of §6 refuse in their services; `GET v1/access/account` leaves deleted targets out of `AccessMap` (`GetDeletedKeysAsync`); the exhibition treats a deleted exhibition as not offered.
- `GetViews`, `CreateView` and `UpdateView` follow §6 (`409 ViewDeleted` for the writes).
- The gate fails closed: `IDeletionStateReader` resolves with `GetRequiredService` through `request.FunctionContext.InstanceServices`. The test helpers (`FunctionTestDoubles.CreateServiceCollection`, the tenant world) register `DeletionStateReader.None`, which answers `DeletionState.None`, and a wiring test proves that the API's container resolves the Cosmos reader.

#### 15. Routing, OpenAPI, errors

- The `{view}` parameter of the old routes that collide with the new view routes gets the constraint `(?!views$)` (`views` is a reserved view name, `Backend.Core/src/NameRules.cs` L17-21), so `v1/o/p/views/configuration/deletion-preview` reaches the preview; `RouteDispatchTests` decides which routes need it.
- OpenAPI: the new operations in `OperationAccess.UserOnly` and (mutations) `StepUp`, and in `OpenApiExportTests.UserOnlyOperations`; 400/404/409 with `ErrorResponse` where they can occur; `confirm` required. `ForbiddenResponseDocumentFilter` documents `ActorRestricted` (not `ActorReadOnly`) for the functions of `ActorRefusedOperations`, and its test follows. No document-wide 404 filter: the clients that need the message of a `404 …Deleted` read the JSON body (§17).
- `ErrorResponseMapping` maps `TargetDeletedException` (§1) with `Details` = the notice.

#### 16. Tests of Phase 2 (`Api.Functions/test`, Release and Debug)

- A role matrix per new function: allowed for the Owner of the project and the Owner of the organization; `403` for an Administrator (points), Contributor, Reader, every machine kind and the MCP actor (`ActorRestricted`, also with `ReadOnly` through the middleware); `401 StepUpRequired` for a stale sign-in; `400 ConfirmationRequired` for a missing or wrong `confirm`; `409` for the exhibition and `default`.
- `TenantRoutes` classifies the new functions; `TenantIsolationHttpTests` learns that the delegated user is refused on lifecycle routes (a flag on the row) and gets `confirm` through `Query`.
- New `DeletedTargetGateTests`: builds a request for every HTTP function of the inventory (as `TenantRoutesTests` enumerates them) against a deleted organization, a deleted project and a deleted view, and expects `404 OrganizationDeleted`/`ProjectDeleted`/`ViewDeleted` for users and `401` for machines (`404 ViewDeleted` for a deleted view), with no data service reached; every view-valued input of a function (`{view}`, `{viewTo}`, a query or body view) is set to the deleted view in turn. The access point lifecycle routes and the caller-level routes are listed as exceptions; the members route answers `404`. Writes into a deleted view never reach a data service; `CreateView` and `UpdateView` answer `409 ViewDeleted`.
- An Owner restores and purges a deleted organization; a project of a deleted organization answers `404 OrganizationDeleted` to its lifecycle routes; a non-member gets `403` and no `Details` on every lifecycle route.
- Tenant isolation: deleting in organization A never reaches B, also with the same project name.
- `ActorRestrictionMiddlewareTests`, `RouteTableTests`, `RouteDispatchTests`, `FunctionTransactionNamesTests`, `OpenApiExportTests`, the options validation (`Deletion:RetentionDays` out of range stops the start) and the timer's wiring.

### Phase 3: SDKs, conformance, the configuration provider and MCP

#### 17. Clients of the API

- Export the OpenAPI document (`STORYTELLER_OPENAPI_EXPORT`), regenerate the C# SDK with NSwag 14.6.3 and the TypeScript SDK with Orval (`npm run generate`), keep one copy in `sdk.typescript/`, re-check the hand-written twins (`ApiSdk.Conditional.cs`, `ApiSdk.Annotations.cs`, `ApiSdk.ProjectSettings.cs`). The TypeScript SDK exports `organizationDeletedCode`, `projectDeletedCode`, `viewDeletedCode` and `isDeletedTarget(error)` next to `stepUpRequiredCode`.
- Conformance: `errors.json` gets `404 OrganizationDeleted`, `404 ProjectDeleted` and `404 ViewDeleted` (definitive, codes kept); `suite.json` → `1.2.0`. The .NET provider and `Hosting`'s readers word the three codes ("The project of {key} is deleted") in `DocumentReader.Describe` and `CatalogReader`; classification stays by status.
- MCP: no delete, restore or purge tool. `ApiErrors.Read` also reads the JSON body of a plain `ApiException` when it carries one of the three codes, and the 13 places that treat a 404 as "missing" let those codes through to `ApiErrors.ToResult`, so a tool call into a deleted target answers with the API's message. `list_views` says that deleted views are left out. Tests: a tool into a deleted project returns `Storyteller API answered 404 ProjectDeleted: …`; no tool name deletes, restores or purges an organization, project or view.

### Phase 4: sform

#### 18. Commands

- `sform account points delete <key>` (for owners): prints the preview (for an organization the full list of its projects, decision 3), then asks to **type the key** (`EnsureInteractive` first; `-y|--yes` skips the question; redirected input without `-y` exits 43 before any delete), sends `?confirm=<key>`, prints the deletion with the date the purge starts and the restore hint. `--purge-now` sends the purge request after the delete; `--wait` polls `GET …/deletion?id=` until `Purged` or `Failed` (`--timeout <minutes>`, default 60; `DeletionPolling` generalised from `TransferPolling`). When the deleted project, or a project of the deleted organization, is sform's default (`access.organizationName/projectName`), it clears the default and prints a note (a default from an environment variable gets a note only).
- `sform account points deleted`: the restorable deletions (`GET v1/access/deletions`), with the purge date and a restore hint.
- `sform account points restore <key>` and `sform account points purge <key>` (with `-y`, `--wait`, `--timeout`; purge asks to type the key).
- `sform story views` (a help-only group): `list` (`--include-deleted`), `create <view> [-d|--description]`, `delete <view>` (the same preview, typed confirmation, `-y`, `--purge-now`, `--wait`, `--timeout`; `default` refused locally with exit 2), `restore <view>`. When the deleted view is the stored default view of the stored project, the view resets to `default` with a note.
- Each command's help states the role, the recent sign-in, the window and what is removed. `WriteApiError`, `PlainOutputExtensions.WriteApiErrorLine` and `Program` print a hint for `…Deleted` ("Restore it with 'sform account points restore acme.web' until …"), `DeletionInProgress`, `ExhibitionInUse`, `DefaultViewProtected`, `ConfirmationRequired` and `TargetNotDeleted`; the exit codes stay by status (44 for 401/403, 2 for other 4xx). Commands that turn a 404 into "not found" let the three codes through (`ReadError`-based check).
- Tests (`Cli/test`): parsing, the typed key, `-y`, refusal without a terminal, `--wait` polling, the default cleared, messages and exit codes; `RoleNoteTests`, `RedirectedInputTests`, `ApiRefusalExitCodeTests`, `CommandConstructionTests`.

### Phase 5: The admin UI

#### 19. Screens and behaviour

- `components/deletion/DeletionDialog.vue`: the preview counts, for an organization the list of every project as a warning, a field where you type the name (VeeValidate with a Zod schema; the label "Type {name} to confirm" and the placeholder stay as in `ConfirmDialog`, so the automation page object keeps working), and the submit. `stepUp.ensureRecentSignIn()` runs before the dialog opens; a `401 StepUpRequired` still opens "Confirm it's you"; writes are not replayed.
- **Project → Settings**: a *Danger zone* section at the end (`#danger-zone`), for an Owner of the project or of the organization: *Delete project*. After the delete: the account is refreshed (`getAccount`, with a local fallback that drops the key), the browser's settings of the project are forgotten (`project-settings` store `forget`, `removeLegacyProjectSettings`, catalog snapshots), the page leaves without the unsaved-changes prompt for the organization's overview, then the project's queries are removed (`forgetProject`), and a toast offers *Undo* (restore with `confirm`) while the deletion is `Pending`.
- **Organization → Settings** (new `pages/[org]/settings.vue`, Owners; others see the lock without a request): *Delete organization* in the same dialog, and *Recently deleted* (`GET v1/access/deletions` for the organization): the deleted projects and the organization itself with *Restore*, *Delete now* (typed confirmation) and the date the purge starts. The sidebar entry is labelled so that no two links are named "Settings".
- **Project → Views**: a row action *Delete view* for Administrators (not for `default`), *Show deleted* (`includeDeleted`) with *Restore* and *Delete now*. Every other view list (switcher, modeling header, `useOtherViews`, compare, `view-copy.ts`) gets the default list, which leaves deleted views out. After a view delete the views queries are invalidated and a remembered context in that view falls back to `default`.
- **A deep link into a deleted target**: `ContextAccess` gets `'deleted'`. The context guard asks `GET v1/access/points/{key}/deletion` (silent; for a project of a deleted organization the API answers with the organization's deletion) when a key is missing from the account, and the query cache's `onError` reacts to `404 OrganizationDeleted|ProjectDeleted|ViewDeleted`. The layout shows "Deleted on … by …, restorable until …" instead of "No access" or a generic error, with *Restore* and *Delete now* (typed confirmation) for those who may (`CanRestore`, or the full deletion with `Projects` that only managers get). This is also where the Owner of a deleted organization restores it or deletes it at once, because its own pages are gone; `/orgs` lists the organizations the caller deleted and may still restore.
- `utils/access-audit.ts` gets labels for the six new actions and the label and icon of the target kind `View` (its `Record<…>` maps fail `vue-tsc` otherwise).
- The MSW mock API covers every new route and state (a gate that answers `404 …Deleted` for tombstoned targets, the step-up and actor refusals, the exhibition), `syncAccount` and `GET access/projects` skip deleted points, the mock database key moves to `:4`, and the showcase seeds a deleted project and a deleted view (outside `fabrikam/invoicing-suite/default`).
- Tests: Vitest for the composables, the dialog's Zod form, the invalidation and the deleted-target page; Playwright on the mock (`settings.spec.ts`, `views.spec.ts`, new `deletion.spec.ts`): delete, Undo, restore, Delete now and the refusals, on desktop and mobile, with axe and visual snapshots of the Danger zone, the dialogs, organization Settings and the deleted-target page (baselines from `npm run test:visual:docker -- --update`).

### Phase 6: The automation tests and their cases

#### 20. Cases and tests

- Testiny `2SC` (CLI): new cases in `docs/Platform/Cli.AutomationTests/test-cases.md` (section Account and Access Points: delete a disposable project with the typed key, `-y` and `--purge-now --wait`, restore, `deleted`, refusals for a Contributor and without a terminal; a new Views section: list, create, delete, restore, `--include-deleted`, `default` refused), each with its test, `[Covers]` for every new command, option, argument and value (`CommandCoverageTests`, `CatalogueTests`), a disposable organization helper, and disposable projects and organizations purged at the end of their tests.
- Testiny `2SP` (admin UI): new cases in `docs/Platform/UI.Admin.AutomationTests/test-cases.md` (Organizations and Projects): delete a project from its Danger zone and undo, delete and restore from Recently deleted, Delete now, delete an organization, delete and restore a view, the Danger zone hidden for an Administrator, the deleted-target page. `[DisposableProject]` for project deletion, `[UserRole]` for the refusals, a disposable organization for organization deletion; `Narration/case-steps.json` refreshed from Testiny.
- The cases are created in Testiny through its MCP server, as for the earlier catalogues; existing cases are not edited.
- A recent sign-in: the delete, restore and purge cases sign in fresh (`[FreshSignIn]` in the CLI suite; the admin UI tests confirm "Confirm it's you" where the mock or the target asks). A cleanup that deletes a disposable target and fails with `StepUpRequired` is logged and left to the maintenance test (`AutomationDataTests`), which now deletes and purges old disposable projects and organizations with a fresh sign-in.

### Phase 7: Documentation, deployment and CI

#### 21. Documentation

- `access.md`: a *Deletion* section (lifecycle, window, who may, cascade, purge order, routes, statuses, caches) and the error codes; line 7 gets the organization Owner's exception. `access-audit.md`: the six actions, where the records are and that the purge keeps them, the `CreatedAt` bound.
- `annotation-lifecycle.md#containers`, `key-values.md` (the purge of key/value data, key deletion, BYOK untouched, the instance in the key name), `export-import.md` (jobs and archives of deleted targets), `mcp.md`, `configuration-provider.md`, `conformance.md`, `authentication.md` (step-up and actor lists), `data-sets.md`.
- `docs/42for.net/cli/sform.md`, `docs/42for.net/platform/admin-ui.md`, `src/Platform/ui.admin/README.md`, the automation test docs and the case counts (also in the root `CLAUDE.md`).
- The Deployment docs: the purge settings in `cookbook-azure-production.md` §8.3 and a runbook section (operating the purge: stuck and failed jobs, monitoring, the name release); `keyvault.bicep`'s comment.
- D6 of the shared-container spec is amended in place with a pointer to this spec (the issue asks for it).

#### 22. Deployment and CI

- `src/Platform/Deployment`: optional parameters `deletionRetentionDays` and `deletionMaxRequestUnitsPerSecond` passed to `Deletion__*` app settings (as `stepUpMaxAgeSeconds`); `parameters/prod.bicepparam` leaves them `null`.
- New workflow `Platform.Storyteller-backend.yml` (per `docs/github/naming-convention.md`): `Backend.Core/test`, `Access.AzureAd/test`, `Access.Keycloak/test`, `Access.AuthKit/test`, `KeyValues.Azure.KeyVault/testint` (Lowkey Vault) and `Backend.AzureStorage/testint` (Azurite) on pull requests that touch `src/Platform/Storyteller/**`; listed in `docs/github/workflows.md` and the root `CLAUDE.md`.

### Decisions

- **D1. The tombstone is a stamp on the access point; a view's on its project's point; an organization stamps only itself.** One point read answers the gate for a project and its views, every change fits one batch with its audit record, and an organization of any size is deleted and restored atomically.
- **D2. Jobs live next to the tombstones in `core/access`.** The ETag on the job makes restore and claim exclusive; a terminal job stays 14 days as a receipt for `--wait` and the deep-link page, and reserves nothing.
- **D3. One timer drives the purge.** One worker per deployment keeps the RU budget global without a lease; "Delete now" waits up to a minute.
- **D4. Users see a deletion at once; machines within 60 s.** Users' reads are fresh; the machine path caches the state as the machine policy is cached.
- **D5. Every path decides the role before the deletion**, so a non-member gets today's `403` or `409 AccessPointExists` and never learns that a target was deleted; members get `404 …Deleted` with the notice.
- **D6. Account maps keep their entries until the purge**, so members are told that a target is deleted rather than refused; the account read leaves deleted targets out, so lists and switchers forget them at once.
- **D7. The name is released six minutes after the purge** (a stub with a `ttl`), after every per-instance cache keyed by the old target's name expired; an organization bound to a dedicated Managed HSM keeps its name until an operator removes the binding.
- **D8. A new project gets an instance id that goes into its key names**, so a purged name can be used again despite purge protection; existing projects keep their key names. Every scope is built through the policy store, so no path can miss the instance.
- **D9. Access-audit records, deletion receipts and previews are bound to the point's creation and instance**, so a same-named successor never reads the old trail or the old deletion.
- **D10. Every actor is refused on delete, restore and purge with `ActorRestricted`**, also a `ReadOnly` one (the middleware gives the same code); reads stay open to actors.
- **D11. `confirm` is required on restore too.** The issue's general rule wins over its route table; clients know the name.
- **D12. A view purge also removes the view's key/value audit events**, its transfer jobs and archives and its seed records; the project's usage counters stay.
- **D13. A `ClientCredentials` machine whose provider is not configured fails the purge** rather than leaving its registration behind; the job retries with backoff until the operator configures the provider.
- **D14. A deleted view does not refuse the project's machines**: they get `404 ViewDeleted` for that view only.
- **D15. Exports of a deleted target are not open during the window.** The organization-wide export of 424-393 will add its own exception.
- **D16. The gate fails closed**: a host without the deletion reader does not start serving requests that skip the check.
- **D17. A job that has not started stays restorable**, even past `PurgeAfter`: the worker only claims it when it can run (the protection of the exhibition leaves it `Pending`), and restore needs `Pending`, not the window.

### Out of scope

- The per-organization point-in-time recovery (424-243), the organization-wide export (424-393), plans and limits (424-334), account deletion (424-394).
- A document-wide 404 in OpenAPI for every route.
- Reusing a project's instance id after a restore of a backup.

### Phases and commits

1. `docs(platform): plan the deletion of organizations, projects and views (424-390)` — this spec.
2. Phase 1: `feat(platform): delete, restore and purge organizations, projects and views in the backend (424-390)`, `test(platform): …` as needed; review `docs(platform): review phase 1 of the deletion of organizations, projects and views (424-390)`.
3. Phase 2: `feat(platform): add the deletion routes and the deleted-target gate to the API (424-390)`; review.
4. Phase 3: `chore(platform): regenerate the SDKs from OpenAPI 0.10.<n> (424-390)`, `feat(platform): treat deleted targets in the configuration provider, the conformance suite and MCP (424-390)`; review.
5. Phase 4: `feat(platform): delete, restore and purge with sform and add sform story views (424-390)`; review.
6. Phase 5: `feat(platform): delete projects, organizations and views in the admin UI (424-390)`; review.
7. Phase 6: `test(platform): automate the deletion cases of sform and the admin UI (424-390)`; review.
8. Phase 7: `docs(platform): document the deletion of organizations, projects and views (424-390)`, `ci(platform): run the backend suites of Storyteller on pull requests (424-390)`; review.
