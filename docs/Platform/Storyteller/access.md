# Access Points, Views, Members and Invitations

Organizations and projects are **access points**. An organization has the key `{organization}` and a project the key `{organization}.{project}`. Each access point keeps a map of account IDs to roles, and each account keeps the same map from its side. Both documents live in the main partition (`access`) of the `core` container, so every membership change replaces them together in one transactional batch, guarded by their ETags, with its [access audit](access-audit.md) record. A concurrent change of either document makes the batch fail; the change is then evaluated once more on fresh data, and a second failure answers `409 Conflict`.

Every change of members, access points, machines, the policies of a project, trusted issuers, shared certificates and [write consents](#write-consents) is recorded in the [access audit](access-audit.md), in the same transaction as the change.

An organization role does not grant access to the organization's projects, with one exception: an `Owner` of the organization may delete, restore and purge its projects without a role in them (see [Deletion](#deletion)). Each project has its own members, and can have a [description](#projects) and [settings](#project-settings). An organization is [personal or commercial](#the-type-of-an-organization), which decides the [plans](plans.md) it can have.

## Names

New organizations, projects, and views follow one rule: 2 to 63 characters from `a-z`, `0-9`, and `-`, starting with a letter or a digit (`^[a-z0-9][a-z0-9-]{1,62}\z`). Names become route segments, the first level of the partition key of the shared container `organizations`, and parts of keys, where `.` separates the segments, so upper case and dots are not allowed. Some words are reserved because the API or the admin UI uses them in addresses. The organization `42` is reserved because the operator keeps the [plan of an organization](plans.md#the-plan-of-an-organization) under its name, in `usg.<organization>.storyteller`, and `usg.42.storyteller` is the platform itself:

| Kind | Reserved |
| --- | --- |
| Organization | `access`, `auth`, `login`, `callback`, `onboarding`, `invitations`, `account`, `orgs`, `unsupported`, `42` |
| Project and view | `access`, `views`, `members`, `invitations`, `machines`, `certificates`, `settings`, `key-values`, `audit`, `usage` |

A violation answers `400` with `ErrorCode` `InvalidName`. Existing documents are not migrated.

**Names in routes.** The organization, project and view of every route are names too, and the API checks them before it reads any credential or anything stored (`RouteNameMiddleware`, 424-241). The handlers use those values as they are, and the shared container accepts any organization, so a name that is not one would reach data that no access point covers: a machine of `acme/app` once passed the check of `acme.app/x` as `acme/app` and wrote into an organization `acme.app`. A route whose organization or project breaks the rule above (upper case, a dot, one character), or whose view is not one segment of a key (empty, longer than 128 characters, or holding a dot, a slash, a backslash, `?`, `#`, white space or a control character), answers `400` with `ErrorCode` `InvalidName`, to every caller and also without credentials; reserved words are not checked there. A view keeps this weaker rule in routes because views are implicit (a write creates one): a legacy view that breaks the rule above, such as `Prod`, stays reachable, but a dot, the separator of every key, never passes. The anonymous token endpoint of federated machines (`v1/{organization}/{project}/access/token`) answers its own `400 invalid_request` instead, as for every other refusal there ([authentication.md](authentication.md#the-token-endpoint)).

Creating a project still skips the check of an organization that exists already, but an organization or project that breaks the rule is not reachable through any route that names an organization and a project. The routes of an access point (`{key}`) still take the key of a legacy project with a dot (`acme.web.v2`), so its Owner can [delete](#deletion) it. Every database of the shared container layout was seeded after the rule (2026-10-10), so none holds one.

## Views

Views are implicit: the first write to a view creates it, and a write is never blocked because a view is not registered. The registry adds a description and a cheap list for clients.

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/{organization}/{project}/views` | Reader, machines `Annotation.Read` or `Configuration.Read`; Administrator with `?discover=true` or `?includeDeleted=true` | `View[]`, `default` first |
| POST | `v1/{organization}/{project}/views` | Administrator | `{ "Name", "Description" }` → `View`; `409 ViewExists` when registered, or for `default`; `409 ViewDeleted` for a deleted view |
| PUT | `v1/{organization}/{project}/views/{view}` | Administrator | `{ "Description" }` → `View`; registers the view when needed, including `default`; `409 ViewDeleted` for a deleted view |

Every machine of the project lists the views, also one restricted to an annotation; without either scope it gets `403 AccessDenied`, for example "This operation needs one of the scopes Annotation.Read or Configuration.Read, which the machine was not created with.". Administrator operations (POST, PUT and `?discover=true`) need a user; machine credentials get `403` ("Managing views needs a user with the Administrator role."). PUT keeps the name as given: a legacy name that breaks the name rules (for example `Prod`) returns `400 InvalidName` instead of registering a different id; the data of such a view stays reachable through the other routes, as long as its name is one segment of a key ([Names in routes](#names)). POST without a body (empty or `null`) returns `400`; PUT without one clears the description.

A `View` has `Name`, `Description`, `Created` (the [audit stamp](audit-stamps.md) of its registration, null for a view that is not registered), `IsDefault`, and `IsRegistered`. `default` is always listed, also when it is not registered. Registrations live in the organization container, partition `{project}.meta`, id `view.{name}`.

`?discover=true` also lists every view that holds documents of the project (annotations, configurations, templates, schemas, and their history) with `IsRegistered = false`. It is a cross-partition `SELECT DISTINCT VALUE c.ViewName` over the organization's partitions of the shared container `organizations` (filtered by `c.Organization`, with the organization as the key prefix), so it is meant for an administrator's occasional check, not for every page load. The partitions of a legacy project whose name starts with the project's name and a dot (`web.v2` next to `web`) start with the same prefix and are left out, as a deletion of the project leaves them out: every document names its project.

An Administrator deletes, restores and purges any view but `default` (see [Deletion](#deletion)). A legacy name such as `Prod` can be deleted too, as long as it is one segment of a key ([Names in routes](#names)); a view with a dot in its name, which only a write from before 424-241 created, is still listed by `?discover=true`, but every route that names it answers `400 InvalidName`, so it goes only with its project. A deleted view is left out of every list, registered or discovered, and refused at once. `?includeDeleted=true` (Administrator, users only) adds the deleted views with their `Deletion` (the notice of the [deletion](#deletion)); a deleted view that was never registered comes with `IsRegistered = false`. Registering or describing a deleted view (POST, PUT) answers `409 ViewDeleted`: restore it, or wait until it is purged. `views` is a reserved view name, so the routes of a view's deletion never meet another route. A legacy view `views` keeps its data routes: they refuse `deletion`, `deletion-preview`, `restore` and `purge` as their last segment instead, which no key, export id or type is. Only the read of one key/value pair and the bulk restore and purge of pairs are not served for it.

## Projects

A project can have a description, like a view. An organization has none.

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/access/points` | An account | `AccessPoint[]`: the organizations and projects where the caller is `Administrator` or `Owner` |
| GET | `v1/access/points/{key}` | Administrator | `AccessPoint` of the organization or project |
| POST | `v1/access/points` | Owner of the organization when it exists | `{ "Organization", "Project", "ProjectDescription", "OrganizationType" }` → `AccessPoint` of the new project |
| PUT | `v1/access/points/{key}` | Administrator, users only | `{ "Description" }` → `AccessPoint` of the project |
| PUT | `v1/access/points/{key}/type` | Owner of the organization with a business account, not through an actor | `{ "Type": "Commercial" }` → `AccessPoint` of the organization (see [The type of an organization](#the-type-of-an-organization)) |
| GET | `v1/access/points/{key}/features` | Any role on the organization or the project, users only | `OrganizationFeatures`: the type, the plan and [what the organization can use](plans.md#reading-the-features) |
| GET | `v1/access/projects` | An account, users only | `ProjectSummary[]`: the caller's projects, ordered by key |
| GET | `v1/access/exhibition` | A user, also without an account | `Exhibition`: the names and the description of the deployment's [exhibition](#exhibition) project; `404` when it is not offered |
| GET | `v1/access/points/{key}/audit` | Administrator, users only | `AccessAuditResponse`: the [access audit](access-audit.md#reading-the-trail) of the organization or project, newest first |

Every route needs the scope `User.Impersonation`. An `AccessPoint` has `Key`, `AccessMap` (the members and their roles), `MachineAuthentication` and `Description`, a project also its [`Settings`](#project-settings), and an organization its [`Type`](#the-type-of-an-organization). POST creates the project, and the organization when it does not exist yet; the caller becomes the `Owner` of what it creates. In an existing organization it needs `Owner` of the organization (`403`), and an existing project answers `409 AccessPointExists`. The access points, the owner's account and their access audit records are written in one transactional batch, so a failure leaves nothing half created; a project or organization created concurrently answers `409` (`AccessPointExists`, or `Conflict` after one retry).

An access point carries the members and the machine authentication policy, so reading one needs `Administrator`, and `GET v1/access/points` lists only the access points the caller administers. Every member reads the descriptions of their projects with `GET v1/access/projects` instead, as every member reads the descriptions of views. A `ProjectSummary` has `Key` (`{organization}.{project}`), `Role` (the caller's role), `Description` and `Settings` (the [project settings](#project-settings), the defaults at `Version` 0 when none were set), and nothing of the members or the policies. The list holds every project where the account has a role above `None`; organizations are not listed, and a key whose project does not exist is left out. Both lists leave out deleted organizations and projects and the projects of a deleted organization. Without an account, `GET v1/access/points` and `GET v1/access/projects` answer `404`. Deleting, restoring and purging an organization or a project, and the reads of its deletion, are in [Deletion](#deletion).

**The description.** It is trimmed, and a blank one is none: nothing is stored, and the project is returned without `Description`. The server has no length rule; the body limit of 8 KiB bounds it, and the admin UI takes 500 characters.

* `ProjectDescription` of `POST v1/access/points` and [`POST v1/access/account`](#accounts) describes the new project. An organization created with it gets none.
* PUT replaces the description of a project. A missing body (empty or `null`), `{}` or a blank `Description` clears it, as for views. The `Administrator` check comes first, so a key the caller does not administer answers `403`, also when the project does not exist. After it, an organization key answers `400` (`Access point key must be in organization.project format.`) and a body that is not a project update `400`. Debug builds (`DEV_AUTH`) skip the role check of users and answer `404` for a project that does not exist.
* PUT and `GET v1/access/projects` are for users: machine credentials get `403`.
* PUT changes only the description and keeps the members, the policies and the settings. It replaces the document guarded by its ETag, in a batch with its access audit record when the description changes; a concurrent change of the project (a member, a policy) makes it read the project again and retry once, and a second failure answers `409 Conflict`.

The description is stored on the project's access point document (`apt.{organization}.{project}` in the `access` partition of `core`). `GET v1/access/projects` reads only the keys, the descriptions and the settings of the caller's projects, in one query.

## The type of an organization

An organization is **personal** or **commercial**, and each [plan](plans.md) is for one of the two. A project has no type of its own: the one of its organization counts. An organization that was created before there were types is commercial.

**Creating one.** `OrganizationType` of `POST v1/access/points` and [`POST v1/access/account`](#accounts) names the type, `Personal` or `Commercial`. Leave it out, and the account decides:

| The account signed up as | Without a type | With `Personal` | With `Commercial` |
| --- | --- | --- | --- |
| A private person (`SignedUpAs` `Consumer`, see [Agreements](#agreements)) | personal | personal | `409 BusinessAccountRequired` |
| A business, or it accepted no agreement | commercial | personal | commercial |

Any other value answers `400 InvalidOrganizationType`; upper and lower case count. A project that is added to an existing organization needs no type. When the request names one, it must be the type the organization has, or the answer is `400 InvalidOrganizationType` too: adding a project never changes the type.

**One personal organization per account.** A second one answers `409 PersonalOrganizationExists`, and the message names the first. Only the account that created it counts: its other members and Owners can still have one of their own. The account is free for another one as soon as its organization is commercial or purged. A [deleted](#deletion) one still counts until it is purged, and the message says when that is. Two requests at the same time can't both succeed, because each replaces the account with its ETag in the batch that creates the organization.

**Making it commercial.** `PUT v1/access/points/{organization}/type` with `{ "Type": "Commercial" }`:

- It needs an Owner of the organization with a business account. A private person accepts the [agreements](#agreements) as a business first, or gets `409 BusinessAccountRequired`.
- Only the person does it. A client that acts for them, such as an AI assistant, gets `403 ActorRestricted`, whatever its restrictions. Under `ReadOnly`, the middleware answers `403 ActorReadOnly` before.
- A [deleted](#deletion) organization answers `404 OrganizationDeleted`: restore it first.
- It ends a personal plan. The organization has the free commercial plan until the operator assigns another one. Its add-ons go on, its secrets too, and the machines of a kind that isn't in the new plan work for [60 more days](plans.md#the-60-days).
- The type it has already changes nothing and answers `200`.
- `Personal` for a commercial organization answers `409 OrganizationTypeChangeRefused`: there is no way back in the API.

**The operator** changes the type both ways, with [`2sInitDb organization type`](data-sets.md#organization-type).

Every change is in the [access audit](access-audit.md) as `OrganizationTypeChanged`, and the record of a new organization names its type. The rules are in `OrganizationTypeRules` (`Backend.Core/src/Accessing/`), and the route in `Api.Functions/src/V1/OrganizationsHttp.cs`.

## Deletion

An organization, a project and a view can be deleted. A deleted target is gone from every list and refused at once, and stays restorable for a window; then a purge in the background removes everything of it, for good. The design and its decisions are in [the spec](specs/2026-12-06%20Delete%20an%20Organization,%20a%20Project%20or%20a%20View%20with%20a%20Restore%20Window%20and%20a%20Background%20Purge.md). `sform` deletes with `sform account points delete` and `sform story views delete`, the admin UI from the settings of a project or an organization and from the views of a project; the MCP server offers no tool for it.

### Who may

| Target | Delete, restore, purge, and the preview | Reads its deletion |
| --- | --- | --- |
| Organization | `Owner` of the organization | its members, and who deleted it or asked for its purge |
| Project | `Owner` of the project, or `Owner` of its organization, also without a role in the project | its members and the `Owner`s of its organization, and who deleted it or asked for its purge |
| View | `Administrator` of the project; `default` is never deleted | `Administrator` of the project |

The changes (delete, restore, purge) are for the person alone, and the API checks them in this order, what a new sign-in cannot fix first:

1. a user: machine credentials get `403 AccessDenied`;
2. no [actor](#actors): a token of any actor gets `403 ActorRestricted`, whatever its restrictions (`ReadOnly` too), so an assistant never deletes a target;
3. the role of the table: `403 AccessDenied`. The access point routes read the caller's account and nothing else, so they work for a deleted target; the view routes check the project as every project route does, so a view of a deleted project or organization answers `404 ProjectDeleted` or `OrganizationDeleted`;
4. the target: the organization and the project of the deployment's [exhibition](#exhibition) answer a delete and a purge with `409 ExhibitionInUse` (a restore is allowed), and the view `default` a delete, restore, purge and preview with `409 DefaultViewProtected`;
5. the typed name: `confirm` in the query must be the target's name, the access point key in lower case (`acme.web`) or the view's name as routed, exactly; otherwise `400 ConfirmationRequired`. Restore takes it too;
6. a [recent sign-in](authentication.md#recent-sign-in-step-up): `401 StepUpRequired`;
7. the service, which decides the role again on the access points it writes.

The reads (the preview, a deletion, the open deletions, the deleted views) are for users as well (machine credentials get `403`), also through an actor, and need no confirmation and no recent sign-in. The preview needs the role of the table.

### Routes

| Method | Route | Result |
| --- | --- | --- |
| GET | `v1/access/points/{key}/deletion-preview` | `DeletionPreview`: what the delete would remove. For an organization `Projects`, every project in it, members or not; the counts of `Views`, `Annotations`, `Configurations`, `KeyValues` (public pairs), `Secrets`, `Machines`, `Members` and pending `Invitations`, kept for up to 3 minutes (`CountedAt`) |
| DELETE | `v1/access/points/{key}?confirm={key}` | `202` with the `AccessPointDeletion` and a `Location` of its deletion; a repeated delete answers the same deletion |
| GET | `v1/access/points/{key}/deletion[?id=]` | `AccessPointDeletion`: the latest deletion of the key, or the one with `id`; for a project of a deleted organization, the organization's. `404` when there is none the caller may read (see [Receipts](#receipts)) |
| GET | `v1/access/deletions` | `DeletionList`: the open deletions (`Pending`, `Purging`, `Failed`) of the organizations the caller owns and of the projects the caller owns or whose organization the caller owns, newest first |
| POST | `v1/access/points/{key}/restore?confirm={key}` | `200` with the restored `AccessPoint`; an active target is answered as it is. An `Owner` of the organization without `Administrator` on the project gets only its `Key` and `Deletion` (an empty `AccessMap`), as `GET v1/access/points/{key}` needs that role |
| POST | `v1/access/points/{key}/purge?confirm={key}` | `202` with the `AccessPointDeletion`: "Delete now" |
| GET | `v1/{organization}/{project}/views?includeDeleted=true` | `View[]` with the deleted views and their `Deletion` |
| GET | `v1/{organization}/{project}/views/{view}/deletion-preview` | `DeletionPreview` of the view: its annotations, configurations, public pairs and secrets |
| DELETE | `v1/{organization}/{project}/views/{view}?confirm={view}` | `202` with the `ViewDeletion` and a `Location` of its deletion |
| GET | `v1/{organization}/{project}/views/{view}/deletion[?id=]` | `ViewDeletion`, or `404` |
| POST | `v1/{organization}/{project}/views/{view}/restore?confirm={view}` | `200` with the restored `View`; a view that had a registration is registered again |
| POST | `v1/{organization}/{project}/views/{view}/purge?confirm={view}` | `202` with the `ViewDeletion` |

The access point routes are in the tag `Access` of the OpenAPI document, the view routes in `Annotations`, next to the other routes of views. An `AccessPointDeletion` (a `ViewDeletion` names `Organization`, `Project` and `View` instead of `Key` and `Kind`, and has `WasRegistered`) has:

| Member | Content |
| --- | --- |
| `DeletionId`, `Key`, `Kind` | The deletion, and the organization or project it deleted |
| `DeletedAt`, `DeletedBy` | When and by whom (an [audit actor](audit-stamps.md#the-actor)) |
| `PurgeAfter` | The end of the restore window |
| `Status` | See [The lifecycle](#the-lifecycle) |
| `Projects` | An organization's: every project it removes |
| `PurgeRequestedAt`, `PurgeRequestedBy`, `RestoredAt`, `RestoredBy`, `StartedAt`, `CompletedAt` | What happened since |
| `Progress` | `Stage`, `Attempts` (failures in a row), `LastError` (at most 500 characters: the platform's own message, else the stage and the HTTP status, such as "Deleting the data failed (HTTP 429)."; no values, and nothing a service answered), `NextAttemptAt` |
| `Report` | What the purge removed: `Projects`, `Machines`, `Credentials`, `Items` per partition kind (`rst`, `sbt`, `template`, `schema`, `meta`, `kv`, `audit`, `usage`, `transfer`, `access`, `federation`, `other`), `Keys`, `Archives`, `Invitations`, `Accounts`, `RequestCharge` and `Notes` |
| `CanRestore` | Whether the caller may restore it now: `Pending`, before `PurgeAfter`, the caller may restore it, and no ancestor is deleted |

### The lifecycle

```mermaid
stateDiagram-v2
  [*] --> Pending: delete
  Pending --> Restored: restore
  Pending --> Purging: the purge claims the job (after PurgeAfter, or after Delete now)
  Purging --> Failed: an attempt fails
  Failed --> Purging: the next attempt, from the checkpoint
  Purging --> Purged: the last stage is done
  Restored --> [*]: 14 days later
  Purged --> [*]: 14 days later
```

| Status | Meaning | A restore |
| --- | --- | --- |
| `Pending` | Deleted; nothing is removed yet | Restores it, also past `PurgeAfter` until the purge claims the job |
| `Purging` | The purge runs, or waits for the next minute between its slices | `409 DeletionInProgress` |
| `Failed` | The last attempt failed; the purge goes on from its checkpoint at `Progress.NextAttemptAt` | `409 DeletionInProgress` |
| `Purged` | Everything is removed | `404` |
| `Restored` | The target is back | — |

- **The window.** `PurgeAfter` is `DeletedAt` plus `Deletion:RetentionDays`, fixed at the delete: a changed setting applies to later deletions only.
- **Delete now.** The purge request moves the start to the next run of the purge, but never earlier than two minutes after the delete. Until the purge claims the job, the target can still be restored; once it has started, nothing can be. A repeated request, and a request for a deletion that is no longer `Pending`, answer the deletion as it is; an active target answers `409 TargetNotDeleted`.
- **An organization** stamps only itself. Its projects are deleted with it ("ancestor first": every reader checks the organization, then the project, then the view), and its deletion lists every project in `Projects`, members or not. Restoring it brings back every project but those deleted on their own before, which keep their own deletions and windows. A project of a deleted organization answers `404 OrganizationDeleted` to its own delete, restore and purge (its `…/deletion` answers the organization's deletion): restore the organization first.
- **A view** must exist to be deleted: registered, or found in the project's data; otherwise `404`. Its restore registers it again when it had a registration.
- **Repeats.** A repeated delete answers the existing deletion and records nothing; a restore of an active target answers it and records nothing.
- **The access audit** records `AccessPointDeleted`, `AccessPointRestored` and `AccessPointPurged`, or `ViewDeleted`, `ViewRestored` and `ViewPurged` (see [Access audit](access-audit.md#what-is-recorded)).

### What a deleted target answers

The role is decided before the deletion, on every path, so only those who may reach the target learn that it is deleted. Anyone else gets today's answer, without details: `403` from a role check (also for a new project in a deleted organization), `409 InvitationNotPending` for an invitation.

- **Lists.** `GET v1/access/account` leaves deleted targets out of `AccessMap`, and so do the accounts that an invitation's acceptance, the exhibition's join and the acceptance of the [agreements](#agreements) return. The account keeps the entries until the purge, so its members are told that a target is deleted rather than refused. `GET v1/access/points` and `GET v1/access/projects` leave out deleted points and the projects of a deleted organization, `GET …/views` deleted views (unless `includeDeleted`), and `GET v1/access/invitations/mine` the invitations to deleted targets.
- **Every other route of the target** answers its members `404` with `ErrorCode` `OrganizationDeleted`, `ProjectDeleted` or `ViewDeleted`, ancestor first: "The project 'acme.web' was deleted on 2026-12-06 10:00:00Z; it is restorable until 2026-12-20 10:00:00Z.". `Details` hold the notice: `Kind`, `Organization`, `Project`, `View`, `DeletionId`, `DeletedAt`, `DeletedBy` and `PurgeAfter`. This covers the access point itself, its members, invitations, machines, policies, settings and audit, and every data route; the deleted-target gate of `Api.Functions` checks every view a request names (the route's `{view}`, the second view of a configuration diff, the `view` of the key/value audit's query).
- **Machines.** A machine of a deleted organization or project gets `401` without a body, as any credential that no longer counts, also for a certificate renewal; its federated token exchange answers `400 invalid_request`, as for a project that does not exist. A deleted view does not stop the project's machines: they get `404 ViewDeleted` for that view only, without `DeletedBy`.
- **Names.** Creating a project with the name of a deleted project answers an `Owner` of the organization `409 ProjectDeleted`; anyone else is refused with `403` before, as for any project of the organization. A new project in a deleted organization answers its `Owner`s `404 OrganizationDeleted`, everyone else `403`. Registering or describing a deleted view answers `409 ViewDeleted`. A purged name is free again six minutes after the purge (see [The name](#the-name)).
- **Invitations.** The routes of the access point's invitations answer `404 …Deleted` after their `Administrator` check; accepting or declining an invitation to a deleted target answers `409 InvitationNotPending`.
- **Background work.** An export or import job of a deleted organization, project or view fails before it reads or writes anything ("The project was deleted."). The key/value maintenance, the usage snapshot and the policy lists skip deleted targets, and buffered usage counters and binding reads of a deleted or re-created target are dropped. A machine whose project is deleted while the identity provider creates its registration is not stored: the create answers `404` and removes the registration. DbCreator refuses to seed a deleted target ([data sets](data-sets.md#the-owner-and-the-creation-of-the-target)).

**When it takes effect.** Users see a delete and a restore at once: the gate reads the stamps fresh for every user. Machines see them within 60 seconds: each instance keeps the state of a target for machines and background writers for 60 seconds, as it keeps the machine authentication policy; the instance that served the change forgets its copy at once.

### The purge

The timer function `DeletionTimer` runs every minute. Timer functions run as one instance per deployment, so one purge runs at a time and `Deletion:MaxRequestUnitsPerSecond` is the budget of the whole deployment. A run:

1. gives the stubs of purged organizations whose [Managed HSM binding](#the-name) is gone their time to live;
2. finds the due jobs: `Pending` or `Failed` with `NextAttemptAt` passed, and `Purging` whose lease has run out (a run that paused at the end of its slice, or crashed), organizations first. A job of a project or a view waits while a job of its organization (and a view's job while its project's) is running or due;
3. checks each job against its target before it claims it. A target without the job's stamp was restored (and maybe deleted again): the job becomes `Restored`. A target an ancestor's purge removed: the job becomes `Purged` with `SupersededBy`. A target the deployment protects (the exhibition): the job stays `Pending`, so it stays restorable, with `LastError` "The exhibition uses this target." and another look a day later (while the [exhibition's project](#deleting-it) is not known yet, "The project of the organization's exhibition is not known yet; try again in a few minutes." and another look 5 minutes later); a job of a protected target that has already started fails instead;
4. claims the job with its ETag (`Purging`, a lease of 5 minutes) and runs its stages from the stage and cursor it stored. It saves a checkpoint after every batch, or at least every 10 seconds; after 4 minutes it saves the checkpoint and leaves the rest to the next minute's run.

| Stage | Organization | Project | View |
| --- | --- | --- | --- |
| `Machines` | every project, one after another | every machine of the project through the access service: its registration at the identity provider first (Entra ID application, Keycloak client, WorkOS application), then the machine with a `MachineDeleted` record | — |
| `Credentials` | every project | what is left in `{project}.access` and `{project}.federation`: shared certificates (`scr.*`), trusted issuers, and the certificate records of older deployments (`mcert.*`), which nothing reads any more; a machine's own certificate went with the machine | — |
| `Data` | every item of the organization in `organizations` | every item of the project's partitions (`{project}.*`) that names the project | the view's items in every partition of the project, its key/value partition `{project}.kv.{view}`, its registration and seed records in `{project}.meta`, and its key/value audit events; the project's usage counters stay |
| `Keys` | every project | the project's key-encryption keys ([key-values.md](key-values.md#deleting-the-keys-of-a-purged-project)) | — |
| `Archives` | export and import archives under `{organization}/` | under `{organization}/{project}/` | under `{organization}/{project}/{view}/` |
| `Invitations` | the organization's and every project's, and the [write consents](#write-consents) of the projects | every invitation to the project; a pending WorkOS invitation is revoked first, best effort; and the write consents for the project with their waiting requests, which the report doesn't count | — |
| `Accounts` | every account loses the organization's key and every `{organization}.*` key | every account loses the project's key | — |
| `Sweep` | `Data` again, for what was written late (a usage flush, an audit event) | the same | the same |
| `Finalize` | the open jobs of its projects and views become `Purged` with `SupersededBy`, the project points are deleted, then the organization's stub, its receipt and the `AccessPointPurged` record | the open jobs of its views become `Purged`, then the stub, the receipt and the `AccessPointPurged` record | the view's tombstone goes, with the receipt and the `ViewPurged` record |

- **The access audit stays.** Every stage keeps the access audit records (`aca.*`, told by their shape, so a view named `aca` is still removed); they expire after `AccessAudit:RetentionDays` ([access audit](access-audit.md#where-the-records-are-and-why-the-change-and-its-record-are-atomic)). The accounts stay too: they only lose the target's keys. The accounts are scanned, not taken from the members of the point, so a stale entry never gives its role on a later target of the same name.
- **The notices about the agreements stay** (`agn.*`, [Notices to the Owners](#notices-to-the-owners)), as the acceptances on the accounts do: they are the platform's record of what it told an Owner, not data of the organization.
- **A machine of the kind `ClientCredentials`** whose provider is not configured fails the job: the registration at the identity provider is never left behind silently. The job is tried again until the provider is configured.
- **Batches.** The data is read in pages of at most 500 items (`id` and partition) and deleted in transactional batches of at most 100 items of one logical partition, by the full hierarchical key ([Containers](annotation-lifecycle.md#containers)). A batch that answers `404` (an item expired or removed meanwhile) is repeated item by item. The counts come from the deletes. A legacy project whose name starts with the project's name and a dot (`web.v2` or `web.kv` next to `web`) keeps its items, and the project keeps its own when that one is purged, also in the partitions whose names fit both (`web.kv.default`): every item names its project (`ProjectName`), and the few kinds without it (`{project}.meta`, `.access` and `.federation`) are told by their partition.
- **Pacing.** Every query page and batch reports its request charge, and the purge waits as long as that charge takes at `Deletion:MaxRequestUnitsPerSecond`. A batch that Cosmos DB throttles (`429`) waits its `RetryAfter` (1 second without one) and is repeated up to 10 times before the attempt fails.
- **Failures.** A failed attempt makes the job `Failed`, counts `Attempts` and keeps the reason as `LastError`, which the target's managers read: the platform's own message, else the stage and the HTTP status. What the service answered can name the deployment's resources and identities, so it stays in the log; the next attempt is 1, 5, 15 and 60 minutes later, then every 6 hours. A run that saves progress resets the count. A run that crashed leaves its lease; the next run takes the job over once the lease has run out and counts it as a failure ("The previous run did not finish."), so a crash that repeats does not loop every few minutes. The operation of the purge is in the [runbook](../Deployment/runbook-azure-production.md#operating-the-purge).
- **Logs.** The worker logs each run that worked on a job (the jobs, the request charge, the time), each start, pause, failure and end of a purge with its counts, and each throttle; never a value.

### The name

The purge of an organization or a project replaces its access point with a stub: the same key, the stamp with `PurgedAt`, no members, policies, settings or description, and a time to live of 6 minutes. Every reader treats the stub as deleted, and a create of the name answers `409 AccessPointExists` ("The name of the project 'acme.web' is not free yet."). When Cosmos DB expires the stub, the name is free: six minutes outlast every cache of an instance that is keyed by a target's name (the key/value policy, the machine authentication policy, the trusted issuers and the deletion state 60 seconds, shared certificates 5 minutes), so nothing of the old target serves a new one.

An organization bound to a dedicated Managed HSM by its name (`KeyValues:Protection:OrganizationManagedHsms:{organization}`) keeps its stub without a time to live: otherwise a new organization of the name would use the previous customer's HSM. The report's `Notes` and a warning in the log say so; once an operator has removed the binding, the next run of the purge gives the stub its 6 minutes ([runbook](../Deployment/runbook-azure-production.md#operating-the-purge)).

A target created under a purged name is a new target. Its access point has its own `CreatedAt`, and a new project its own `Instance` (12 hex characters), which goes into the names of its [key-encryption keys](key-values.md#the-standard-level-and-key-vault). Its [access audit](access-audit.md#reading-the-trail) starts at its `CreatedAt`, and the receipts of its predecessor are not shown to it.

### Receipts

`GET …/deletion` answers while the deletion's job exists: an open one, and a finished one (`Purged`, `Restored`) for 14 days. It is readable by the target's members and the `Owner`s of its organization while the access point is the one that was deleted (a later target of the same name never shows its predecessor's deletion), and at any time by whoever deleted the target or asked for its purge. Those who may restore or purge it by the access points (the `Owner`s of the organization, and of a project) read it until its purge ends: the purge removes the target from the accounts before its last stages, but the points keep their `Owner`s until the end, when the target's own point becomes a stub, so for them a `404` during `sform … --wait` means the purge is over. Only those who may restore or purge the target get `Projects`, `Progress` and `Report`; the others read the fields of the notice. A view's deletion follows the same rule with its project's identity, for the project's `Administrator`s. A receipt reserves no name. `sform … --wait` and the admin UI's page of a deleted target read it.

### Storage

- **The stamp** is the member `Deletion` of the access point (`DeletionId`, `DeletedAt`, `DeletedBy`, `PurgeAfter`, and `PurgedAt` on a stub). A view's tombstone is an entry of `DeletedViews` on its project's access point, keyed by the view's name, with `WasRegistered`. One read of the organization's and the project's points answers the gate for a project and all its views.
- **The job** is the item `del.{DeletionId}` in `core`, partition `access`, next to the points: the target and its identity (`TargetCreatedAt`, `TargetInstance`), `Status`, `Stage`, `Cursor`, `Attempts`, `LastError`, `NextAttemptAt`, `LeaseUntil`, `SupersededBy` and `Report`. It has a time to live only once it is finished: 14 days.
- **Every change of state is one transactional batch** of partition `access`: the delete writes the stamp, the job and the audit record; the restore removes the stamp, finishes the job and writes its record; the end of the purge writes the stub (or removes the view's tombstone), the receipt and the record. The ETag of the job makes a restore and the purge's claim exclusive: whichever writes first wins, and the other answers `409 DeletionInProgress` or stops. A concurrent change of the access point (a member, a policy, another view's delete) makes the change read both again and try again, three attempts in all; then `409 Conflict`.
- **New points** get `CreatedAt`, and new projects `Instance`. Points created before this feature have neither and keep working: their key names and their trail are those they had.

### Settings of the deletion

| Setting | App setting | Default | Range | Meaning |
| --- | --- | --- | --- | --- |
| `Deletion:RetentionDays` | `Deletion__RetentionDays` | `14` | 0–365 | The restore window. `0` is not special: the purge starts two minutes after the delete |
| `Deletion:MaxRequestUnitsPerSecond` | `Deletion__MaxRequestUnitsPerSecond` | `200` | 50–10000 | The request units per second the purge may spend, for the whole deployment, out of the free tier's 1,000. With less, the wait after one batch could outlast the lease of the job |

A value out of range stops the API and DbCreator at their start. Production sets them through the optional Bicep parameters `deletionRetentionDays` and `deletionMaxRequestUnitsPerSecond` ([Deployment README](../../../src/Platform/Deployment/README.md#parameters)). The fixed times are not settings: each is tied to a cache or a limit (`DeletionTiming`): two minutes between a delete and the earliest start of its purge (the 60-second caches settle), a slice of 4 minutes per run, a lease of 5 minutes, receipts for 14 days, the name released 6 minutes after the purge, and previews counted again after 3 minutes.

## Project settings

The settings of a project say how every client shows it: the names, colors and icons of its seven annotation types, the time zone that new annotations start in, and the date format. They belong to the project, so every member sees the same in every browser, and every client can read them from the API.

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/{organization}/{project}/settings` | Reader; machines `Annotation.Read` or `Configuration.Read`, also one restricted to an annotation | `ProjectSettings` with its `ETag`; `304` for a matching `If-None-Match` |
| PUT | `v1/{organization}/{project}/settings` | Administrator, users only | `ProjectSettings` → the stored `ProjectSettings` with its `ETag` |
| PATCH | `v1/{organization}/{project}/settings` | Administrator, users only | A JSON Merge Patch → the stored `ProjectSettings` with its `ETag` |

Every machine of the project reads them, also one restricted to an annotation, because they hold no annotation data; without either read scope it gets `403 AccessDenied` ("This operation needs one of the scopes Annotation.Read or Configuration.Read, which the machine was not created with."). `GET v1/access/projects` returns the settings of every project of the caller in its `ProjectSummary` items, so a client gets all of them in one request, and `GET v1/access/points/{key}` returns those of a project in its `AccessPoint` (see [Projects](#projects)). The operations are in the tag `Access` of the OpenAPI document (`GetProjectSettings`, `SetProjectSettings`, `PatchProjectSettings`).

**The document.**

| Member | Content |
| --- | --- |
| `Types` | The appearance of each type the project changed, keyed by its lower-case type code (`rst`, `unt`, `sbt`, `usg`, `cnt`, `exe`, `uxe`). A type left out has its built-in appearance. An appearance (`ProjectTypeAppearance`) has `Label` (the singular name, such as `Company`), `Plural` (only with a `Label`; clients derive it from the label when it is absent), `Color` and `Icon`, each optional. |
| `DefaultTimeZone` | The IANA time zone id that new annotations start in, such as `Europe/Prague`. Absent for `UTC`. |
| `DateFormat` | How clients show dates: `yyyy-mm-dd`, `dd.mm.yyyy`, `dd/mm/yyyy`, `mm/dd/yyyy` or `d mmm yyyy` (`mmm` is the English abbreviation of the month). Absent for `yyyy-mm-dd`. |
| `Version` | Raised by every change, `0` before the first. Read-only. |
| `Modified` | The [audit stamp](audit-stamps.md) of the last change, absent before the first. Read-only. |

```json
GET v1/acme/billing/settings

200 OK
ETag: "3"
Cache-Control: private, no-cache

{
  "Types": {
    "sbt": { "Label": "Company", "Plural": "Companies", "Color": "pink", "Icon": "i-lucide-building-2" },
    "rst": { "Label": "Solution", "Color": "green" }
  },
  "DefaultTimeZone": "Europe/Prague",
  "DateFormat": "dd.mm.yyyy",
  "Version": 3,
  "Modified": { "At": "2026-11-15T10:00:00+00:00", "By": { "Kind": "Account", "Id": "user-1", "Name": "Ada" } }
}
```

The allowed values are the **catalog of project settings**, `src/Platform/Storyteller/conformance/project-settings.json`: the type codes, the built-in appearance of each type, 18 colors (the admin UI's palette, such as `pink`), 65 icons (Lucide names, such as `i-lucide-building-2`), the five date formats, the defaults, the length limits and the time zone ids of the tz database. The API embeds it (`ProjectSettingsCatalog` in `Abstractions.Annotations`), the TypeScript SDK exports it as constants and types, and its vectors pin the rules below for every client (see [Conformance](conformance.md#project-settings)).

**Defaults.** A project whose settings were never set answers `{ "Types": {}, "Version": 0 }`, never `404`: every type built-in, the time zone `UTC` and the date format `yyyy-mm-dd`. `UTC` and `yyyy-mm-dd` given explicitly are stored as given. Once written, the settings are never removed: a write that clears everything stores empty settings with a higher `Version`, so a tag never repeats.

**The time zone is a default of the clients.** The API never applies it: an annotation created without a `TimeZone` is stored without one. Clients start new annotations in it.

**Rules.** Every write is checked against the catalog (`ProjectSettingsJson.Read` and `ProjectSettingsRules`), and nothing is dropped silently:

| Rule | Refuses |
| --- | --- |
| `type-code` | A key of `Types` that is not a type code, or two keys that differ only in case |
| `label`, `plural` | A `Label` or a `Plural` longer than 40 UTF-16 code units after trimming |
| `control-character` | A `Label` or a `Plural` that holds a control character after trimming: a C0 or C1 control (U+0000–U+001F, U+007F–U+009F), the line or paragraph separator (U+2028, U+2029) or a bidirectional control (U+061C, U+200E, U+200F, U+202A–U+202E, U+2066–U+2069); the message names the field and the character |
| `plural-without-label` | A `Plural` without a `Label` |
| `color`, `icon`, `time-zone`, `date-format` | A value that is not in the catalog, such as the Windows zone `Central Europe Standard Time` |
| `unknown-member` | A member the document does not have, such as `Theme` |
| `case-collision` | Two members that differ only in case |
| `type` | A value of the wrong JSON type: a body, `Types` or a type that is not an object, another member that is not a string or `null` |
| `format` | A `Format` that is not `2s.project-settings.v1` |

- Member names, type codes, colors, icons, date formats and time zones match in any ASCII case and are stored in the catalog's spelling: `europe/prague` is stored as `Europe/Prague`, `SBT` as `sbt`.
- Labels and plurals are trimmed of Unicode white space first, so a tab or a line break at either end is removed and only one inside is refused. A blank label, plural, time zone or date format means none, and so does `null`. An appearance without any value is removed.
- `Version` and `Modified` are ignored, and `Format` may be the marker `2s.project-settings.v1` (the file shape of data sets), so a read or a settings file can be sent back as it is.
- A problem has `Path` (a JSON path in the canonical spelling, such as `$.Types.sbt.Color`), `Rule` and `Message`.

**ETag and conditions.** The tag is strong: the `Version` in quotes, such as `"7"`, and `"0"` before the first write. A browser on another origin cannot read `ETag` (see [CORS for browser clients](authentication.md#cors-for-browser-clients)), so it builds `If-Match` from the `Version` of the body it read: `If-Match: "7"`.

- GET answers with the `ETag` and `Cache-Control: private, no-cache`. `If-None-Match` compares weakly (`W/"7"` and `*` match too), and a match answers `304` without a body. A header that is not a list of entity tags is ignored, and the read answers `200`.
- PUT and PATCH take an optional `If-Match`: `*` (any version, as the settings always exist) or a list of tags. The comparison is strong: a weak tag, or a tag that is not a version in its plain spelling (`"07"`), never matches. A mismatch answers `412` with `ErrorCode` `SettingsPreconditionFailed`, "The project settings changed meanwhile; they are at version 7." and `Details: { "Version": 7 }`.
- A malformed `If-Match` (not `*` or a list of tags, `*` together with tags, or an empty value) answers `400 InvalidPrecondition`, and so does an `If-None-Match` on a write ("The project settings always exist; a write takes If-Match.").
- Without `If-Match`, the last write wins.

**PUT** replaces the settings: a type left out goes back to its built-in appearance, a missing `DefaultTimeZone` or `DateFormat` to its default. A body that is empty, not JSON, or holds a member twice answers `400 InvalidSettings` with one problem at `$`. A body sent as `application/merge-patch+json` or `application/json-patch+json` answers `415 InvalidContentType`, because a partial body would reset every type it leaves out (send a merge patch with PATCH); so does a `Content-Type` with several media types or one that is no media type.

**PATCH** merges a JSON Merge Patch (RFC 7396) into the stored settings and checks the result as PUT does:

- A member left out keeps its value, and `null` removes it: a type goes back to its built-in appearance, `DefaultTimeZone` to `UTC`, `DateFormat` to `yyyy-mm-dd`, and `"Types": null` resets every type.
- `Types` merge type by type, and the members of a type one by one. Member names and type codes match in any case.
- The names of the patch are checked as PUT checks those of a body, at the root, under `Types` and in a type: two names that differ only in case (`DateFormat` and `dateFormat`, `sbt` and `SBT`) are refused by `case-collision` (by `type-code` under `Types`), so a later one never overrides an earlier one and a `null` never removes what the same patch sets. A name that is not a member or a type code is refused also with `null`, which RFC 7396 alone would apply as nothing.
- The body is `application/merge-patch+json` (as documented), `application/json`, or has no `Content-Type`. Another media type answers `415 InvalidContentType` with `Accept-Patch: application/merge-patch+json`. A body that is empty, not JSON, or not a JSON object answers `400 PatchInvalid`.

```json
PATCH v1/acme/billing/settings
Content-Type: application/merge-patch+json
If-Match: "3"

{ "Types": { "sbt": { "Color": "rose" }, "rst": null }, "DateFormat": null }
```

**Answers of a write.**

- `200` with the stored settings and their `ETag`, also for a write that changes nothing: then the `Version` stays, nothing is written and no audit event is recorded.
- `400 InvalidSettings` lists every problem in `Details`, and its `Message` names the first one and their count, for example "The project settings have 2 problems; the first is $.Types.sbt.Color: …".
- A machine is refused first, before any other check: `403 AccessDenied` with "Changing the project settings needs a user with the Administrator role.". Then the role decides (`Administrator`), so a project the caller does not administer answers `403`, also when it does not exist; Debug builds (`DEV_AUTH`) skip the role check and answer `404` for a project that does not exist.
- A body above 16 KiB answers `413 BodyTooLarge`, before any JSON is parsed.
- `409 Conflict` when the project changed concurrently twice in a row; repeat the request.

**Storage.** The settings are the member `Settings` of the project's access point (`apt.{organization}.{project}` in the `access` partition of `core`), next to its `Description`. A project without them reads the defaults; nothing is migrated. A write reads the document with its ETag, checks the condition against the stored `Version`, and replaces the document under that ETag with only `Settings` changed. A concurrent change of the project (a member, the description, a policy) makes it read again and retry once (a patch then merges into the fresh state), and a second failure answers `409 Conflict`. The other writers of the access point (the members, the description, the key/value policy and the machine authentication policy) replace it under its ETag too and keep the settings.

**Audit.** Every change appends a `ProjectSettingsChange` event to the project's audit trail, the one of the key/values (see [Audit trail](key-values.md#audit-trail)): the caller's actor and channel, no view or key, and a `Detail` with the versions and the names of the changed parts, never their values, such as `v7→v8: Types.sbt, DefaultTimeZone`. Administrators read the events with `GET v1/{organization}/{project}/key-values/audit?operation=ProjectSettingsChange`. The event is written after the change; a failed append is logged as a warning and does not fail the write.

## Roles

Scopes describe machines, roles describe people. A user is authorized by the role on the access point only: the token must act for a user (the scope `User.Impersonation`, else `401` with no body; the reason is only logged), and data scopes in a user token grant nothing. Debug builds (`DEV_AUTH`) skip these checks of users, so they start only in the `Development` environment and outside the hosting platforms ([authentication.md](authentication.md#how-authkit-tokens-are-checked)); the checks of machines and the [restrictions of actors](#actors) run in every build. A unit test of `Api.Functions` turns the role check on the access point back on in a Debug build with `UserRoleChecks.Enforce()`, for its own async flow only (also the role that the scopes of a machine need); `User.Impersonation` and the secret rights keep their Debug behaviour there. CI runs `Api.Functions/test` in Release, where every check of users is on, and in Debug (`Platform.Storyteller.Api.Functions.UnitTests`); its tenant isolation tests call every function of another organization as the users and machines of one, and of the organizations and projects made up of the names of their own (`acme.app`, `app.x`), which answer `400 InvalidName` ([annotation-lifecycle.md](annotation-lifecycle.md#containers)). A machine has no role: its scopes decide, as described below the table.

`None < Reader < Contributor < ContributorWithSecrets < Administrator < Owner`

| Operation | Needs |
| --- | --- |
| List members, set roles, remove members, manage invitations, read the [access audit](access-audit.md) | `Administrator` on the access point |
| Give, change, or remove the role `Owner` | `Owner` |
| Leave an access point (remove yourself) | any membership |
| Join the [exhibition](#exhibition) project as a `Reader` | any user, also without an account; users only: machine credentials get `403` |
| Read deleted annotations and the history of an annotation | `Reader` on the project; machines `Annotation.Read` |
| Delete, restore, and re-create annotations | `Contributor` on the project; machines `Annotation.Write` and `Annotation.Manage`. A machine re-creates a single key (`PUT` or `POST …/annotations/{key}`) with `Annotation.Write` alone; a `PATCH` never re-creates |
| Delete an annotation permanently (`DELETE …/annotations/deleted/{key}`) | `Administrator` on the project, users only: machine credentials get `403` |
| Export a view, import into a view, and read those jobs | `Administrator` on the project for users, without data scopes. Machines have no role and need `Configuration.Transfer` and the scopes of every included kind: to export, `Annotation.Read` for annotations and `Configuration.Read` for the other kinds; to import, the scopes of the direct writes: `Annotation.Write` and `Annotation.Manage` for annotations, `Configuration.Write` and `Schema.Write` for schemas, `Configuration.Write` and `Template.Write` for templates, `Configuration.Write` for configurations; a machine restricted to an annotation gets `403` `AnnotationRestricted` (see [export-import.md](export-import.md#access)) |
| Read key/value secrets, reveal them, export with secrets, resolve a configuration with secret bindings | `ContributorWithSecrets` on the project, and no scope gives it to a user; machines `Secrets.Read`, unless the project gives its secrets only to other kinds of machines (see [Only these machines get secrets](key-values.md#only-these-machines-get-secrets)). Never through an actor under `NoSecretReveal` (see [Actors](#actors)) |
| Write key/value secrets: set, delete, restore, protect, import with secrets | `ContributorWithSecrets` on the project; machines `Secrets.Write`, with the same limit. Never by a [write consent](#what-a-write-consent-allows). A restore answers no `403` for a secret: it reports the key as `Forbidden` |
| Change the key/value policy of a project (levels, the machines that get secrets, customer key, recipients, rotation) | `Administrator` on the project, users only: machine credentials get `403` |
| Set the [description of a project](#projects) | `Administrator` on the project, users only: machine credentials get `403` |
| Make a personal organization [commercial](#the-type-of-an-organization) | `Owner` of the organization with a business account, users only and never through an [actor](#actors) |
| Read the type, the plan and the [features of an organization](plans.md#reading-the-features) | any role on the organization or on one of its projects, asked by the key of that one; users only: machine credentials get `403` |
| Read the [settings of a project](#project-settings) | `Reader` on the project; machines `Annotation.Read` or `Configuration.Read`, also a machine restricted to an annotation |
| Change the settings of a project (`PUT` and `PATCH`) | `Administrator` on the project, users only: machine credentials get `403` before any other check |
| List the machines of a project and read one | `Contributor` on the project, whatever the scopes of the machines, users only: machine credentials get `403` |
| [Delete, restore and purge](#deletion) an organization, and read what its delete would remove | `Owner` of the organization, users only, never through an actor (`403 ActorRestricted`) |
| [Delete, restore and purge](#deletion) a project, and read what its delete would remove | `Owner` of the project or of its organization, users only, never through an actor |
| [Delete, restore and purge](#deletion) a view, and list the deleted views | `Administrator` on the project, users only; the changes never through an actor |

See [annotation-lifecycle.md](annotation-lifecycle.md#api) for the annotation routes.

**A recent sign-in.** Some operations also need the user's sign-in to be recent: at most `Auth:StepUp:MaxAge` old, 10 minutes by default, on by default under AuthKit (see [Recent sign-in](authentication.md#recent-sign-in-step-up)). They are a grant or revoke, a member's role change, the removal of another member, a new invitation, creating or resetting a machine, replacing its federation rules or a trusted issuer, a shared certificate, the recipients of client-encrypted values, every read or write of a secret value, allowing a [write consent](#write-consents), and the delete, restore and purge of an organization, a project or a view. A stale sign-in gets `401 StepUpRequired` there, and a resolved configuration without its secrets (`X-2S-Secrets-Withheld: step-up-required`); restore and purge report the secret keys as `Forbidden` with `StepUpRequired`. Leaving an access point needs no recent sign-in, and machines are never affected. The checks a new sign-in cannot fix come first, the role checks of the route and the actor's restriction included, so a user without the role still gets `403`; the role checks of grant, revoke, a role change, a removal and a new invitation (with its email, role and validity) run in the service, after the step-up.

The [MCP server](mcp.md) acts with the role of the signed-in person: its calls carry a Storyteller user token of that person, whose `act` names the server as the actor. The role decides as on a direct call, so an assistant never does more than the person may do, and the audit names the person, with the server's actor id in `Via` and the person's client app in `ViaClient` (see [Audit Stamps](audit-stamps.md#the-actor)). The restrictions of the actor and of the client app apply on top of the role (see [Actors](#actors)). The server offers a part of the API only (see [its limits](mcp.md#limits)).

The API reads schemas, templates, deleted annotations and what the comparison of views needs (the views, the configurations and their diffs) with `Reader`. The admin UI shows them to a Reader read-only on its **Modeling** page; its create, edit, delete and restore actions there need `Contributor`, as in the API, and **Delete permanently** `Administrator`. Its **Export & Import** tab is locked below `Administrator`, as the API requires (see [export-import.md](export-import.md#administration-ui)). Its **Machines** page and the detail of a machine show **No access** below `Contributor` without asking the API, so a Debug build, which skips the role check, shows a Reader no machine either.

Machines have no role; their [scopes](authentication.md#scopes-of-machines) decide. A machine is exactly one flat list of scopes, `MachineAccess.Scopes`, in two groups:

- **Runtime**: `Annotation.Read`, `Annotation.Write`, `Configuration.Read`, `Configuration.Write`, `Secrets.Read` and `Secrets.Write`, for the per-document reads and writes and for secret values.
- **Management**: `Configuration.Transfer`, `Schema.Write`, `Template.Write`, `Annotation.Manage` and `KeyValue.Manage`, for the bulk and structural operations: the export and import of a view or of key/values, schema and template writes (also by an import), the bulk create, soft delete and restore of annotations (also by an import), and the protect and bulk restore of key/values.

A read needs `X.Read`, a write `X.Write`, and a management operation its runtime scope and its management scope. Creating a machine with `Annotation.Write`, `Configuration.Write` or `Secrets.Write` adds the matching `X.Read`. A scope counts only when it is stored on the machine and carried by its credentials; otherwise the operation answers `403 AccessDenied` with a message that names the scope, in every build. A machine may call only the functions that are [open to machines](authentication.md#functions-open-to-machines); every other one refuses it with `403 AccessDenied`, whatever its credentials carry.

The creator of a machine can use its credentials, so a user gives a machine no more than the user may do. Creating a machine, resetting it, replacing its federation rules or deleting it needs `Contributor`, `ContributorWithSecrets` when the machine has a `Secrets.*` scope, and `Administrator` when it has a management scope: a delete stops whatever runs with the scopes. These are role checks of users, so Debug builds skip them. Through an actor under `NoSecretReveal` they are refused for a machine with a `Secrets.*` scope, except the delete, in every build (see [Actors](#actors)). Creating, resetting and replacing the federation rules also need a [recent sign-in](authentication.md#recent-sign-in-step-up), whatever the scopes; deleting does not.

A machine created with an `AnnotationKey` reaches only that annotation and its descendants, and gets `403` `AnnotationRestricted` for other annotations and for operations of the whole project (see [Annotation restriction of machines](authentication.md#annotation-restriction-of-machines)).

Every access point keeps at least one `Owner`. The last owner can't be demoted, removed, or leave (`409`, `LastOwner`).

## Actors

An actor is a service that calls the API for a person, such as the [MCP server](mcp.md). Only the deployment's configuration makes a service an actor (`Auth:TokenExchange:Actors`, see [Configuration of the exchange](authentication.md#configuration-of-the-exchange)); an actor has no project or role of its own. It exchanges the person's sign-in for a Storyteller user token (`POST v1/access/token`), whose `sub` is the person's account id and whose `act` names the actor, for example `mcp`. The API treats that token as the person:

- The person's role on the access point decides, as on a direct call. The token carries `User.Impersonation`, and Debug builds (`DEV_AUTH`) skip the role checks as for any user.
- The audit names the person and records the actor as `Via` and the client app the person signed in to the actor with as `ViaClient` (see [Audit stamps](audit-stamps.md#the-actor)).
- The actor's restrictions apply on top of the role, in every build, `DEV_AUTH` included. A client app the actor does not trust also gets the actor's `UntrustedClientRestrictions`, and an app the deployment denies gets no token (see [Client apps of the exchange](authentication.md#client-apps-of-the-exchange)). The API enforces the restrictions in the token together with those the actor gives the client app now, so a restriction added to an actor reaches tokens already issued once the API runs with the new settings.
- The token carries the time of the person's sign-in at the actor (`auth_time`), so the [step-up](authentication.md#recent-sign-in-step-up) judges it as for a direct call. For reads the restriction comes first: a new sign-in does not lift it, so the person gets `ActorRestricted`, not `StepUpRequired`.

The list of restrictions is closed, and has three entries, `NoSecretReveal`, `ReadOnly` and `ReadOnlyWithoutConsent`.

**`ReadOnly`** takes every change away from the person: every request other than a `GET`, `HEAD` or `OPTIONS` answers `403 ActorReadOnly`, except two `POST`s that only read, the lookup of deleted annotations and the export of key/values. It comes before the role checks and the step-up, and also refuses the writes that need no role: registering an account, a new organization, joining the [exhibition](#exhibition), leaving an access point. Production gives it to every client app of the MCP server that the deployment does not trust. It says nothing about secrets, which `NoSecretReveal` governs (see [Restrictions of actors](authentication.md#restrictions-of-actors)).

**`ReadOnlyWithoutConsent`** takes the same changes away, until the person allows the client app to write in a project. A change that a consent would allow answers `403 WriteConsentRequired`, and one that no consent allows answers `403 WriteConsentNotEnough`. [Write consents](#write-consents) describes what the person allows and how. `ReadOnly` next to it wins: then no consent has an effect.

**Deleting is never through an actor.** The delete, restore and purge of an organization, a project or a view answer every actor `403 ActorRestricted`, whatever its restrictions, also under `ReadOnly`, so the code is the same for every actor. The reads of a deletion stay open (see [Deletion](#deletion)).

**Neither is deciding about a write consent.** Looking up the code of a [write consent](#write-consents), allowing it, listing the consents and revoking one answer every actor `403 ActorRestricted`, a trusted client app included. Only the person decides what a client app may write.

**`NoSecretReveal`**: every actor has it unless its configuration sets `AllowSecrets: true`, and `UntrustedClientRestrictions` can give it to the untrusted client apps of an actor that allows secrets. A secret read through an assistant would enter the model's context, the client's transcript and the model provider, so `NoSecretReveal` takes the reading of secret values away from the person, also from a `ContributorWithSecrets`, an `Administrator` or an `Owner`:

- A reveal of a key/value pair or of one of its versions, a diff of secret versions and an export with secrets answer `403 ActorRestricted`. A reveal is refused before the pair is read, also for a public pair (see [Secret delivery](key-values.md#secret-delivery)).
- A resolved configuration is evaluated without secrets and carries the header `X-2S-Secrets-Withheld: actor-restricted` (see [inheritance.md](inheritance.md#headers)).
- Creating a machine with a `Secrets.*` scope, resetting such a machine and replacing its federation rules answer `403 ActorRestricted`, because the credentials or tokens of the machine read secrets. Deleting such a machine is allowed.
- Replacing an existing [trusted issuer](authentication.md#trusted-issuers) answers `403 ActorRestricted`, because new keys or pins would hand the tokens of the machines its rules name to another workload. Creating a trusted issuer and deleting one are allowed.
- Giving the secrets of the project to more kinds of machines answers `403 ActorRestricted`: an update of [Only these machines get secrets](key-values.md#only-these-machines-get-secrets) that does, and the enabling of a credential kind when machines the project already has would then get them. Limiting the secrets is allowed.
- Granting a role that reads secrets, `ContributorWithSecrets` or higher, answers `403 ActorRestricted`: by a grant (`POST v1/access/grant`), by a member's role change and by an invitation, because the person who gets the role could be the one acting through the assistant. Lower roles, revoking a role and removing a member are allowed.
- Writing secrets is not affected, because a write returns no value: the person's role decides a set, delete, restore, protect or import of secrets, as on a direct call. A write by a [write consent](#what-a-write-consent-allows) is the exception: a consent never covers a secret. A set or an import through the actor never compares a secret with the stored value, so it does not tell whether a guess was right: the same secret makes a new version, and an import reports it as `Update`.

The restriction takes away only what the role gives. A user whose role gives no secret reads, such as a `Reader`, gets `403 AccessDenied` through the actor, as on a direct call, and the role checks of machines and trusted issuers come before the restriction. Debug builds give every user the secret rights and skip those role checks, so there the answer is `ActorRestricted`. The refusal of a role that reads secrets comes before the role check of the grant, the role change or the invitation, so through the actor it answers `ActorRestricted` also to a person who may not grant that role. Invitations and role changes to `Reader` or `Contributor` stay open to an `Administrator` through an actor.

## Write consents

A write consent lets one person allow one AI app to write in one project until a time. The app is a client app that works through the [MCP server](mcp.md). The API knows it by its OAuth client id.

A consent matters only for an app under the restriction `ReadOnlyWithoutConsent` (see [Actors](#actors)). Such an app reads what the person may read, and writes in a project only while a consent of the person holds there. An app the deployment trusts needs no consent. An app under `ReadOnly` can't get one.

A consent gives the person no right. The role of the person decides every write, as on a direct call, so an app never does more than the person may do. The person needs `Contributor` on the project, both when the app asks and when the person allows it.

[Restrictions of actors](authentication.md#restrictions-of-actors) describes the restriction and how an operator turns it on. [Write consent](mcp.md#write-consent) describes the tool of the MCP server.

### Giving a write consent

1. The app writes in a project. The API answers `403 WriteConsentRequired`.
2. The app asks for a consent for this project. The API stores a request and answers its code, for example `482-915-037`.
3. The app shows the code to the person. The person opens the page **AI apps** of the admin UI (`/account/ai-apps`), signed in to the same account, and enters the code or follows the app's link.
4. The page shows which app asks for which project. The person compares the code, chooses the time and allows it. This needs a [recent sign-in](authentication.md#recent-sign-in-step-up).
5. The app repeats the write. It needs no new token.

The card **AI apps** of the account page (`/account`) lists the consents of the person and revokes them.

**The code** has three groups of three digits. It can be typed with or without the hyphens and with spaces.

- It is not a secret. It finds the request, and only among the requests of the account that the app acts for. For another account the same code answers `404 WriteConsentRequestNotFound`. So does a code that two waiting requests of the account happen to have, because it doesn't say which app the person means.
- It works once: the approval removes the request.
- It has digits on purpose. The code of a device sign-in has letters (`XXXX-XXXX`) and gives full access to the account. A consent is given only at the address of the admin UI. A page that asks to sign in a device gives far more.

**The times:**

| What | How long |
| --- | --- |
| A request waits | 15 minutes. When the app asks again in this time, the answer is the same code, and its 15 minutes start again. The link that the person already has keeps working then, and the code never stands for more than one app and one project. |
| A consent holds | 1 to 168 hours (7 days), 24 hours when the approval names none. |

A consent can't be extended. While it holds, an app that asks again gets this consent and no code. To get a longer one, the person revokes the consent, and the app asks again.

### Routes of the write consents

| Method | Route | Body | Who | Answer |
| --- | --- | --- | --- | --- |
| POST | `v1/access/account/write-consents` | `{ "Organization": "acme", "Project": "web" }` | A client app under `ReadOnlyWithoutConsent`, through its actor | `200` with `{ "Request": { … } }`, or `{ "Consent": { … } }` while a consent holds |
| GET | `v1/access/account/write-consents` | | The person | `200` with the consents that have not ended, the newest first |
| DELETE | `v1/access/account/write-consents/{id}` | | The person | `204` |
| POST | `v1/access/write-consents/lookup` | `{ "Code": "482-915-037" }` | The person | `200` with the request; it changes nothing |
| POST | `v1/access/write-consents/approve` | `{ "Code": "482-915-037", "ExpiresInHours": 8 }` | The person, with a [recent sign-in](authentication.md#recent-sign-in-step-up) | `200` with the consent |

A request and a consent:

```json
{ "Code": "482-915-037", "Organization": "acme", "Project": "web", "ActorId": "mcp", "ClientId": "client_01…", "ExpiresAt": "2026-12-28T10:15:00+00:00" }
{ "Id": "5f0c…", "Organization": "acme", "Project": "web", "ActorId": "mcp", "ClientId": "client_01…", "GivenAt": "2026-12-28T10:04:00+00:00", "ExpiresAt": "2026-12-28T18:04:00+00:00" }
```

All five routes are for users: a machine gets `403 AccessDenied`. The four routes of the person refuse every [actor](#actors) with `403 ActorRestricted`, a trusted app included, so an app never allows itself to write. The code travels in bodies only, never in a route. The answers of asking and looking up are `Cache-Control: no-store`.

**Asking** checks in this order:

1. **The restriction.** Under `ReadOnly` the answer is `403 ActorReadOnly`. So is the answer for a token that names no client app, because a consent is for one app.
2. **Something to ask for.** A direct call, and an app that needs no consent, get `409 Conflict`.
3. **The body.** `400` for one that is not JSON, `413 BodyTooLarge` above 8 KiB, `400 InvalidName` for a missing body and for names that break the [name rules](#names).
4. **The role.** Without `Contributor` on the project the answer is `403 AccessDenied`: a consent would not help. Debug builds skip this check.
5. **The target.** A [deleted](#deletion) organization or project answers `404 OrganizationDeleted` or `ProjectDeleted`.

**Looking up** refuses an actor, then a body that is missing or not JSON (`400`) or too large (`413`). Then it answers `404 WriteConsentRequestNotFound` for a code that is missing, wrong, used or older than 15 minutes, and for a code of another account. The answer is the same for all of them.

**Allowing** checks in this order:

1. **The caller.** Every actor gets `403 ActorRestricted`.
2. **The body.** `400` for one that is missing, that is not JSON, or whose `ExpiresInHours` is not 1 to 168, `413 BodyTooLarge` above 8 KiB.
3. **The code.** `404 WriteConsentRequestNotFound`, as for the lookup.
4. **The role and the target**, as for asking.
5. **The sign-in.** One that is not recent answers `401 StepUpRequired`. The code stays valid, so the person signs in again and repeats the request.

The new consent takes the place of an earlier one of the same app and project.

**Listing** names the consents of every project, so a person who lost the role in a project still sees and revokes a consent for it. **Revoking** needs no recent sign-in, because it only removes access. The id of a consent that is unknown, has ended or belongs to another account answers `404 NotFound`.

### What a write consent allows

The list is closed. These functions of the API are on it, and any other write stays refused with `403 WriteConsentNotEnough`, a new route included:

| Data | Functions |
| --- | --- |
| Annotations | `SetAnnotation`, `PatchAnnotation`, `SetAnnotations`, `SetAnnotationsSimple`, `DeleteAnnotation`, `RestoreAnnotations` |
| Configurations | `SetConfiguration`, `PatchConfiguration`, `DeleteConfiguration`, `RestoreConfigurationVersion` |
| Schemas | `SetConfigurationSchema`, `SetAnnotationSchema`, `SetDescendantTypeSchema`, `RestoreSchemaVersion`, `RestoreAnnotationSchemaVersion`, `RestoreDescendantTypeSchemaVersion` |
| Templates | `SetTemplate`, `PatchTemplate`, `RestoreTemplateVersion` |
| Public key/value pairs | `SetKeyValue`, `DeleteKeyValue` without `permanent=true` |

No consent allows:

| Refused | Why |
| --- | --- |
| Permanent deletes: `PurgeAnnotation`, `PurgeKeyValues`, `DeleteKeyValue` with `permanent=true` | Nothing brings the data back. |
| `DeleteTemplate`, `DeleteConfigurationSchema`, `DeleteAnnotationSchema`, `DeleteDescendantTypeSchema`, `RestoreKeyValues` | They record nobody, so nothing would name the app afterwards. |
| The import of key/values, and the import and export of a view | One call can replace a whole view, and a job would run on after the consent is revoked. |
| The protection level of a pair, the key/value policy, recipients and keys | They decide about secrets. |
| Machines, trusted issuers, certificates, project settings and views | They are credentials and structure. |
| Members, invitations, grants, access points, the type of an organization, the agreements and the exhibition | They are access. A delete of an organization, a project or a view answers `403 ActorRestricted`, as for every actor. |

A schema may hold any text. It only judges a document: its `default`, `const` and `examples` never become a value of a configuration, so a binding in a schema has no effect.

Four limits hold inside an allowed write too:

- **No secret pair.** A write or a delete of a secret pair answers `403 WriteConsentNotEnough`, also for a person whose role writes secrets. For a lower role it answers `403 AccessDenied`, as on a direct call.
- **No reference to a vault's secret.** An application that resolves [references](configuration-provider.md#secret-references) reads the secret with its own rights, wherever its configuration has the text of one. So a write answers `403 WriteConsentNotEnough` when it adds `kv://…`, `https://…/secrets/…` or a JSON text with such a `uri` as a whole value: to a public pair, whatever its content type says, and to a configuration, a template or the `Values` of an annotation at a place that doesn't have it already.
- **No new binding.** A [binding](binding.md) runs with the rights of whoever reads the configuration, so a binding that an app adds could give a secret to the wrong place. A write of a configuration or a template answers `403 WriteConsentNotEnough` when the new content has a binding that the stored content doesn't have at the same place. A binding is a string that starts with `@`, or an object with `$binding`, `$definition` or `$context`, which counts as one whole. `@public(key)` and `@(key, public)` with the key written out are allowed, because the platform reads no secret for them. The same holds for a patch, for the restore of a version, and for the `Values` of an annotation. Where nothing is stored, every binding is new, so an app can't bring back a deleted configuration that has bindings. The value of a public pair never starts with `@`, `@public(key)` included. A `$patch` or `$remove` that stays in the stored document is refused too, because the next merge write of somebody else would run it; the directives of the app's own write run at once and are not stored.
- **No re-creation.** A create of a [deleted](annotation-lifecycle.md#re-create) annotation, or of one below it, answers `409 AnnotationDeleted`, because it would lose what can still be restored. The app restores the annotation first, which a consent allows.

A bulk create (`SetAnnotations`, `SetAnnotationsSimple`) works key by key, so the annotations before the refused one are already created.

### How a write consent is checked

The API reads the consent from the database at every write, without a cache. A consent holds for:

- the exact account, actor and client id;
- the exact project of the route, in all its views;
- the project that exists now. A project that is created again under the same name is another project, and an old consent never counts there.

The check comes before the role checks and the recent sign-in. A write without a consent answers `403 WriteConsentRequired`, and the app can ask for one. A write that no consent allows answers `403 WriteConsentNotEnough`, also while a consent holds, and the person makes the change in the admin UI or with `sform`. When the consent can't be read, the write fails.

An allowed write is recorded with the person, and with the app in `Via` and `ViaClient` (see [Audit stamps](audit-stamps.md#the-actor)). Giving a consent and revoking it are recorded in the [access audit](access-audit.md) of the project.

### When a write consent ends

- **At its time.** The next write answers `403 WriteConsentRequired`. The app keeps reading.
- **When the person revokes it.** The next write is refused. Another instance of the API refuses it as soon as its read sees the revoke (Session consistency, normally a moment). A write that is already running ends.
- **When the person loses the role.** Every write answers `403 AccessDenied`, although the consent stays in the list. When the person gets the role back before its end, the app writes again.
- **When the project is deleted.** Its writes answer `404 ProjectDeleted`. A restored project keeps its consents. The [purge](#the-purge) removes them and the waiting requests.
- **When the operator changes the settings.** `ReadOnly` in place of `ReadOnlyWithoutConsent`, or the app's client id in the denied clients, stops the writes once the API runs with the new settings (see [Client apps of the exchange](authentication.md#client-apps-of-the-exchange)). The consent stays stored: when the operator turns the setting back before its end, it holds again.

### Limits of the write consents

- **Some changes can't be undone.** The old description, objects and lists of an overwritten annotation are gone. The [audit](annotation-lifecycle.md#audit) keeps the old simple values, and cuts long texts. A public pair keeps its versions for a year ([Lifecycle](key-values.md#lifecycle)). A pair that an app deleted is restored by the person, not by the app.
- **A configuration decides where a secret goes.** An app with a consent can write a plain value next to a binding that is already there, for example another address. The machine that reads the configuration then sends its secret to this address. A person with the role `Contributor` can do the same.
- **A new `@public(key)` can point to a reference.** The pair is public, but when a person stored a [reference](key-values.md#references) in it, an application that resolves references puts the secret at the place that the app chose. `AllowedVaults` of the [provider](configuration-provider.md#trust-model) limits which secrets an application resolves.
- **A consent covers every conversation with the app**, on every computer where the person uses it, and the app acts on what it reads. A text that it reads can make it write something the person didn't want.
- **An app that registers itself again needs a new consent**, because it gets another client id. The old consent holds until its end for the old id.
- **A client id is a name, not a proof.** A program on the person's own computer can present the client id of another local app, and the person's sign-in completes it.
- **Only the person lists and revokes their consents.** An `Administrator` of the project sees them in the access audit, and stops the writes by changing the role of the member.

## Members

| Method | Route | Body | Result |
| --- | --- | --- | --- |
| GET | `v1/access/points/{key}/members` | | `AccessPointMember[]`: `AccountId`, `UserName`, `Name`, `Role`; owners first |
| PUT | `v1/access/points/{key}/members/{accountId}` | `{ "Role": "Contributor" }` | `AccessPointMember` with the new role |
| DELETE | `v1/access/points/{key}/members/{accountId}` | | `204` |
| POST | `v1/access/exhibition/join` | Optional: `{ "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1" }` | The caller's `Account`, a `Reader` of the [exhibition](#exhibition) project |

* PUT sets the exact role, up or down. The account must already be a member (`404`, `MemberNotFound`); new members join through an invitation, through grant, or, in the exhibition project, through its join. Nobody can change their own role (`409`, `SelfRoleChange`); leave and get invited again instead. `None` and a missing body are rejected with `400`.
* DELETE removes a member. With the caller's own account ID it means "leave".
* POST makes the caller a `Reader` of the deployment's [exhibition](#exhibition) project. It is the only way into an existing project without an invitation or a grant.
* PUT, and DELETE of another member, need a [recent sign-in](authentication.md#recent-sign-in-step-up) (`401 StepUpRequired` otherwise); leaving does not.
* The older `POST v1/access/grant` and `POST v1/access/revoke` stay for `sform`. Grant only raises a role, and revoke must name the role the member holds. The caller's own account is checked, as for the other routes; the `CreatedById` of the body is not read.
* Every change is recorded in the [access audit](access-audit.md): `MemberGranted`, `MemberRevoked`, `MemberRoleChanged`, `MemberRemoved`, with the role before and after and the actor (with `Via` and `ViaClient` through an actor). A request that changes nothing records nothing.

## Invitations

An invitation offers a role on an access point to an email address. It is a Storyteller document (`inv.{id}` in the main partition of `core`). The identity provider only delivers the email.

| Method | Route | Who |
| --- | --- | --- |
| GET | `v1/access/points/{key}/invitations` | Administrator: all invitations of the access point, newest first |
| POST | `v1/access/points/{key}/invitations` | Administrator (Owner to offer `Owner`): `{ "Email", "Role", "ExpiresInDays" }` |
| POST | `v1/access/points/{key}/invitations/{id}/resend` | Administrator: sends the email again and restarts the validity |
| DELETE | `v1/access/points/{key}/invitations/{id}` | Administrator: revokes a pending invitation |
| GET | `v1/access/invitations/mine` | Any signed-in user: pending invitations for the verified email in the token |
| POST | `v1/access/invitations/{id}/accept` | The invitee: joins with the offered role |
| POST | `v1/access/invitations/{id}/decline` | The invitee |

Creating an invitation needs a [recent sign-in](authentication.md#recent-sign-in-step-up) of the Administrator (`401 StepUpRequired` otherwise), because it grants a role once accepted; resending and revoking do not.

**Lifecycle.** A new invitation is `Pending` and valid for 7 days by default (1 to 30, `Invitations:DefaultExpiresInDays` and `Invitations:MaxExpiresInDays`). It ends as `Accepted`, `Declined`, or `Revoked`. A pending invitation past its `ExpiresAt` is reported as `Expired`; it can still be resent or revoked, but not accepted (`409`, `InvitationExpired`). Answering an invitation that is no longer pending returns `409`, `InvitationNotPending`. Only one pending invitation per email and access point exists at a time (`409`, `InvitationExists`). Emails are trimmed and stored in lower case; a display-name form such as `Ada <ada@example.com>` is rejected with `400`.

**Accepting.** The invitee signs in first, so an account may not exist yet. Acceptance:

1. compares the email of the token (`preferred_username`, then `email`, `unique_name`, `upn`; under Keycloak only `email`, because `preferred_username` is a user name the realm may let its users choose) with the invitation, ignoring case (`403`, `EmailMismatch`);
2. requires a verified email (`403`, `EmailNotVerified`): the token's `email_verified` claim decides when present. Without it, AuthKit tokens count as verified only when `Auth:AuthKit:RequireVerifiedEmail` is `false`; Entra ID tokens count as verified; Keycloak tokens do not;
3. creates the account without memberships when it does not exist, with the name and email from the token;
4. joins the access point with the offered role, or keeps a higher role the account already has. The inviter's current role is not checked again: the invitation was authorized when it was created.

Accepting the same invitation twice returns the account without changes. The join is recorded in the [access audit](access-audit.md) as `MemberJoined`, by the invitee, with the invitation and its sender.

A call through an [actor](#actors) never counts as email-verified, whatever the token says: `GET v1/access/invitations/mine` answers an empty list, and accepting or declining answers `403` (`EmailMismatch` or `EmailNotVerified`). The invitee answers an invitation after signing in with the identity provider, not through an actor.

**Email delivery.** With `Auth:Provider = AuthKit` and `Auth:AuthKit:ApiKey`, Storyteller creates a WorkOS application invitation (`POST /user_management/invitations`, no organization), and WorkOS sends the email. Its link signs the invitee up even when AuthKit sign-up is disabled. A WorkOS application invitation can be accepted with any email address, which is why Storyteller always compares the email of its own invitation with the signed-in user. Resending revokes the WorkOS invitation and sends a new one, because WorkOS resends keep the old expiry. Revoking or declining also revokes the WorkOS invitation. A failed send is logged and the invitation is kept with `IsEmailSent = false`; share the admin UI link instead. Entra ID and Keycloak deployments, and AuthKit without a management key, never send emails.

## Exhibition

The exhibition is the demo project of a deployment: a project with the data of a fictional company, which any signed-in user may join as a `Reader`, without an invitation. The onboarding of the admin UI offers it to a new user, and its Organizations page to a user who has an account and is no member of it. A deployment has one exhibition or none, and the exhibition is the view `default` of its project. `sform` and the MCP server have no command or tool for it. A deployment that runs the [exhibition playground](../Exhibition/exhibition.md) also has the view `stage` in that project, which only the Director's machine writes.

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/access/exhibition` | A user, also without an account | `Exhibition`: `Organization`, `Project` and `Description`; `404` when the exhibition is not offered |
| POST | `v1/access/exhibition/join` | A user, also without an account | The caller's `Account`, with the membership; `404` when the exhibition is not offered, `400 SignUpIncomplete`, `409 Conflict` or `409 AgreementVersionsOutdated` |

Both routes are for users only: they need the scope `User.Impersonation`, and machine credentials get `403 AccessDenied`. The read takes no request body. The join takes an optional one, the acceptance of the [agreements](#agreements) (`AgreementAcceptanceRequest`): the versions that the client showed (`CustomerLicenseVersion` and `DataProcessingVersion`), whether the person signs up as a business or as a private person (`SignedUpAs`), and that they are at least 18 (`AgeConfirmed`). It counts only when the join creates the account; a body that is not that JSON object is `400`. The code is in `Api.Functions/src/V1/ExhibitionHttp.cs` and `Api.Functions/src/Exhibitions/`.

### Settings

| Setting | Environment variable | Default | Meaning |
| --- | --- | --- | --- |
| `Exhibition:Organization` | `Exhibition__Organization` | empty | The organization of the exhibition project |
| `Exhibition:Project` | `Exhibition__Project` | empty | The exhibition project |
| `Exhibition:Owner` | `Exhibition__Owner` | empty | The id of the account that owns the exhibition project: the `--owner` of its seed |

- **All three or none.** With all three, the deployment has an exhibition. With none, it has none. A blank value counts as not set. The one exception is the pair of pins: `Exhibition:Organization` and `Exhibition:Owner` without the project, while the API's [own configuration](own-configuration.md#the-pins-of-the-exhibition) names the project. The deployment then has no exhibition until the platform names one.
- **The start validation.** The API does not start with one or two of the three (but the pins, and those only while its own configuration is on), with an organization or a project that is not a valid [name](#names), or with an owner that has white space around it. The message names the three settings, never their values.
- **Compared as written.** The API neither trims the values nor changes their case. A valid name is lower-case. An account id has no white space around it, because a registration and the seed trim it, so an owner pasted with a space or a line break would never match; it stops the start instead.
- **Where they are set.** In production, `main.bicep` writes the three from its parameters `exhibitionOrganization`, `exhibitionProject` and `exhibitionOwner`, or with `ownConfigurationEnabled` the two pins alone, and fails the deployment on any other part of them ([Deployment README](../../../src/Platform/Deployment/README.md#parameters)). `local.settings.json` has none of them (see [local development](../development.md#the-exhibition)).
- **From the platform.** `Exhibition` is a section of the API's [own configuration](own-configuration.md), which the Aspire host turns on locally and `main.bicep` with `ownConfigurationEnabled`; outside Development the API takes the section only with the two pins in its app settings, so the platform can choose only the project there. The settings can be set in the configuration of the API's key, and a change applies within a poll of it (`STORYTELLER_REFRESH_INTERVAL`, 10 s in the Aspire host, 150 s in production), from the next request after it, without a restart. An app setting of the same name wins, one by one, so set the three in one place. A document whose exhibition fails the validation is rolled back, and the previous exhibition stays. Writing that configuration chooses the exhibition: without the pins (locally) a writer can name any project whose only Owner they know, in any organization, and every user who joins it stays a `Reader` after the document is changed back (see [Trust](own-configuration.md#trust)).

### The owner

The join makes every caller a member of the project that the settings name, and anyone who signs in may register a free organization name and becomes its `Owner`. Without a check, settings that are live before the seed (a wrong order of the steps, a typo, a self-hosted deployment) would hand the exhibition to the first person who registers the names: every newcomer's onboarding would offer their project, and they would list the name and the email of everyone who joins.

So both routes offer and join the exhibition only while both of these hold:

1. The account of `Exhibition:Owner` is the `Owner` of the project. A lower role is not enough.
2. No other account is an `Administrator` or an `Owner` of the project.

The owner's role alone proves nothing: an `Owner` makes any existing account an `Owner` without its consent (`POST v1/access/grant`). Whoever registered the names first could add the configured account to a project of their own, and go on managing it. The second condition closes that:

- A second `Administrator` or `Owner` switches the exhibition off: both routes answer `404` and log a Warning, until that role is removed or lowered.
- A member below `Administrator` does not: the visitors, and a `Contributor` or a `ContributorWithSecrets` who writes the content.
- Every request reads the access point of the project, so a change of its members counts from the next request. This is not a check of the caller's role, so Debug builds (`DEV_AUTH`) run it too.

The rule tells who manages the project now, not who created it: the access map does not say who created a project. What somebody wrote into a project before they left it, such as the description and the content, stays. So the project is seeded before the settings are set (see [Turning it on](#turning-it-on)).

### When the exhibition is not offered

Both routes answer `404` without a body, and so without an `ErrorCode`, in five cases. A client cannot tell them apart; the log can:

| Case | Log |
| --- | --- |
| The deployment has no `Exhibition` settings | Nothing: every newcomer of such a deployment asks |
| The settings of the API's [own configuration](own-configuration.md) failed the validation, until the provider has rolled them back | Warning: *"The exhibition is not offered: Exhibition:Organization, Exhibition:Project and Exhibition:Owner are not valid, and the previous ones are being restored."* |
| The project of the settings does not exist | Warning: *"The exhibition is not offered: the project of Exhibition:Organization and Exhibition:Project doesn't exist. Seed the exhibition, or correct the settings."* |
| The project or its organization is [deleted](#deletion) (read fresh) | Warning: *"The exhibition is not offered: the project of Exhibition:Organization and Exhibition:Project, or its organization, is deleted. Restore it, or correct the settings."* A join that races the delete answers `404` too |
| The account of `Exhibition:Owner` is not the `Owner` of the project | Warning: *"The exhibition is not offered: the account of Exhibition:Owner is not the Owner of the project of Exhibition:Organization and Exhibition:Project. Seed the exhibition with that owner, or correct the settings."* |
| Another account is an `Administrator` or an `Owner` of the project | Warning: *"The exhibition is not offered: the account of Exhibition:Owner is not the only Administrator or Owner of the project of Exhibition:Organization and Exhibition:Project. Remove the other Administrators and Owners or lower their roles, or correct the settings."* |

The cases are checked in this order, and a request logs one Warning. A Warning names the settings, never their values. The join checks them before it writes anything, so nothing is created for an exhibition that cannot be joined.

### Reading it

`GET v1/access/exhibition` answers `200` with an `Exhibition`: `Organization` and `Project`, as the settings name them, and `Description`, the [description](#projects) of the project when it has one. It works before the caller's account exists, and writes nothing.

### Joining

`POST v1/access/exhibition/join` makes the caller a `Reader` of the exhibition project. After the checks above:

1. **The account id** is the id a registration uses, as for [`POST v1/access/account`](#accounts) and the acceptance of an invitation: the lower-case `{tid}:{oid}` under Entra ID, and `sub` under AuthKit and Keycloak.
2. **The account** is created when the caller has none: without an organization and without memberships, with the user name and the name that a registration takes from the token. In a deployment that asks for the [agreements](#agreements), the creation accepts them: the body must give the answer and the age, or the join answers `400 SignUpIncomplete`, and the current versions that the answer needs, or it answers `409 AgreementVersionsOutdated` (see [The check](#the-check)). Either way nothing is created or joined. The account is created with the acceptance, path `Exhibition`. A caller who has an account joins whatever the body says, and accepts nothing. The check comes before the names: a token without the names answers `401`, as for `POST v1/access/account`, and nothing is created: an account with empty names would be a blank row of the member list. A caller who has an account needs no names. When the create fails, the route reads the account again. An account that exists now was created by a concurrent request of the same caller, and the join goes on; otherwise the failure of the create is the answer. The check of the agreements is not part of that: its `400` or `409` is the answer, whatever a concurrent request did.
3. **The membership.** The account joins the project as `Reader`. The join is idempotent, and a higher role stays: a `Contributor` of the project who calls the route stays a `Contributor`. The role and the project never come from the request. The membership is the project's only: the account gets no role in the organization.
4. **Retries.** Every newcomer writes the same document, the access point of the project, and a membership change gives up after its second attempt with `409 Conflict`. The route tries such a join again up to three more times, each time after a random delay of 50 to 250 ms. Then it answers `409` with `ErrorCode` `Conflict`: repeat the request. Any other failure is answered at once.
5. **The answer** is `200` with the caller's `Account`, whose `AccessMap` holds the project.

The account and the membership are two writes. A join that fails after it created the account leaves an account without memberships. A second call joins, and creates nothing.

Through an [actor](#actors), such as the MCP server, both routes work as for the person, also under `NoSecretReveal`: an actor may give `Reader`, and its token names an account that exists. Under `ReadOnly` the join answers `403 ActorReadOnly`, and under `ReadOnlyWithoutConsent` `403 WriteConsentNotEnough`; the read of the exhibition still works.

### What a visitor reads

A visitor is a `Reader` of the project, with no role in its organization. Through the API, a `Reader` reads:

- the annotations, their history and the deleted annotations;
- the configurations with their versions, also resolved: a public key/value pair binds, and a binding of a secret stays as stored;
- the schemas and the templates with their versions, and the binding catalog;
- the views of the project;
- the key/value pairs without the values of secrets, with their versions, and an export without secrets;
- the key/value policy of the project and its recipients. The policy names the project's key in the vault of the deployment (`KeyId`: the URI of the vault and the name of the key, no key material).

A `Reader` reads no member, invitation or machine, no key/value audit or usage and no secret value, and changes nothing.

- **Names in the versions.** A stamp carries the name and the account id of whoever made the change ([audit stamps](audit-stamps.md)), and the versions carry stamps. So change the exhibition through its seed, which writes as `System`: a change by hand shows the name of its author to every visitor. The same holds for a delete: the deleted annotations carry who deleted them, which the admin UI's **Deleted** tab shows in its **By** column and in the details.
- **Other visitors.** A visitor sees no other member. The owner sees every visitor in the list of members, with the name and the user name, which is usually the email.
- **The admin UI shows the same.** A visitor browses its **Modeling** page read-only: the schemas and the templates with their versions, without an action that changes them. Its **Export & Import** tab stays locked below `Administrator`, as in the API (see [Roles](#roles)).
- **Leaving.** A visitor leaves with **Leave project** on the Settings of the project, which the admin UI offers every member but the only Owner. It calls `DELETE v1/access/points/{key}/members/{own account id}`, because any member may remove themselves (see [Members](#members)). The account stays, and a later join adds the membership again: the Organizations page of the admin UI offers the exhibition again.

### Limits

- Every visitor adds one entry to the access map of the project: an account id and a role, about 50 bytes. A Cosmos DB item holds 2 MB, and every join replaces the whole document. At the limit of the item, a join fails with `500`.
- The list of members is not paged.
- This fits a demo with thousands of visitors. It is not reviewed beyond that.
- The exhibition holds what its seed holds (see [the set `exhibit`](data-sets.md#exhibit)).

### Deleting it

While the settings name them, the exhibition's organization and project cannot be [deleted](#deletion): a delete and a purge request answer `409 ExhibitionInUse` ("The exhibition uses this target."), also to their `Owner`. A restore is allowed. The API reads the settings on every request, so a project that its [own configuration](own-configuration.md) names while it runs is protected at once. While only the organization and the owner are set (the pins, until the platform names the project), every project of the organization is protected with it ("The project of the organization's exhibition is not known yet; try again in a few minutes."), and settings that fail the validation leave the last valid ones in force. A target that was deleted before the settings, or the own configuration, named it keeps its deletion: the purge leaves its job `Pending` (restorable) with the same text as `LastError` and looks at it again a day later, and the exhibition is not offered meanwhile. To delete the exhibition, first take it out of whatever names it: the three app settings (with the own configuration on, the two pins, and `Exhibition` of its document; see [Turning it on](#turning-it-on)), then delete the project or the organization.

### Turning it on

Seed first, then set the settings:

1. Seed the project with the account of `Exhibition:Owner` as the owner. The built-in data set [`exhibit`](data-sets.md#exhibit) is made for it: `2sInitDb seed exhibit --organization <organization> --project <project> --owner <account id>`. The seed creates the organization and the project with that account as their `Owner`, and it refuses an organization or a project that exists and that the account does not own or administer (see [The owner and the creation of the target](data-sets.md#the-owner-and-the-creation-of-the-target)).
2. Set the three settings. The API reads them at its start; set in its [own configuration](own-configuration.md), they apply within a poll of it, from the next request after it.

Until the seed has run, the names are free for anyone who signs in. Settings that are set before the seed give nothing: every request answers `404` and logs a Warning. A visitor reads the project from the moment the settings are live, so the content is complete before them.

The steps of production are in the runbook, [Turning the exhibition on](../Deployment/runbook-azure-production.md#turning-the-exhibition-on); those of a local API are in [The exhibition](../development.md#the-exhibition). Removing the three settings turns the exhibition off: the project and its members stay.

## Accounts

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/access/account` | A user | The caller's `Account`: `Id`, `UserName`, `Name`, `AccessMap`, `Agreements` and `SignedUpAs`; `404` without a body when it doesn't exist |
| POST | `v1/access/account` | A user without an account | `AccountCreate`: `Organization`, `Project`, `ProjectDescription`, `OrganizationType`, `CustomerLicenseVersion`, `DataProcessingVersion`, `SignedUpAs`, `AgeConfirmed`; the new `Account` |
| POST | `v1/access/account/agreements` | A user with an account, not through an actor | `AgreementAcceptanceRequest`; the `Account` with its acceptance (see [Agreements](#agreements)) |

`AccessMap` holds the caller's roles by the key of the organization or project. `Agreements` is the record of the [agreements](#agreements) the account accepted, oldest first, and empty when it accepted none. `SignedUpAs` is `Business` or `Consumer`, the capacity of the latest acceptance, and `null` without one.

`POST v1/access/account` creates the caller's account. With `Organization` and `Project` it also creates them and makes the caller their owner. Without both (`{}`, or both `null`), it creates an account with no memberships, for a user who joins through invitations. Giving only one of them is rejected with `400`. `ProjectDescription` is the [description](#projects) of the new project; the account and the organization get none, and a description that is not blank without `Organization` and `Project` is rejected with `400` (`A project description needs an organization and a project.`). So is an `OrganizationType` without them (`The type of an organization needs an organization and a project.`); with them it is the [type of the new organization](#the-type-of-an-organization). The body is required: an empty body or `null` is rejected with `400` too (`The account is missing.`). In a deployment that asks for the [agreements](#agreements), the creation accepts them. `SignedUpAs` must be `Business` or `Consumer` and `AgeConfirmed` must be `true`, or the route answers `400 SignUpIncomplete`. Then the versions must be the current ones that the answer needs, or the route answers `409 AgreementVersionsOutdated` (see [The check](#the-check)). Either way it creates nothing. The account is created with the acceptance, path `Organization`, with or without an organization. A deployment that asks for none ignores the four members. Two concurrent creates of the same caller answer `409 AccountExists` to the later one.

An account also comes from two other calls, which create it without memberships when the caller has none: the acceptance of an [invitation](#invitations), and the join of the [exhibition](#exhibition), which then makes it a `Reader` of the exhibition project. `POST v1/access/account` answers `400` without a body to a caller who has an account. So a user whose account comes from an invitation or from the exhibition creates an organization with [`POST v1/access/points`](#projects).

The account id comes from the caller's token under the deployment's provider: the lower-case `{tid}:{oid}` under Entra ID, and `sub` under AuthKit and Keycloak (see [Account ids](authentication.md#account-ids)). An invitation acceptance or a join of the exhibition that creates the account uses the same id. A Storyteller user token of an [actor](#actors) names an account that already exists: the exchange never creates one.

## Agreements

A deployment may ask its users to accept two agreements: the Customer License Agreement and the Data Processing Agreement. The settings name their current versions and where they are published. Creating an organization or joining the exhibition creates the account, and accepts them. An account that exists accepts them once, through a question of the admin UI. The account keeps a record of every acceptance: the versions, when, how, and in which capacity.

A person who signs up says whether they sign up as a business or as a private person, and confirms that they are at least 18 (CLA 1 and 2). A business customer accepts both agreements. A private person uses the platform mainly outside their trade, business or profession, and accepts only the Customer License Agreement: the privacy policy covers their personal data. Sole traders are business customers. Only a sign-up asks the age: an account created by an invitation, by DbCreator or before this record accepts in the question at sign-in, which doesn't ask it, so its acceptances have no `AgeConfirmed`. A client that acts for the person (the MCP server) can't create an account, so the age is never confirmed for someone else.

| Method | Route | Needs | Result |
| --- | --- | --- | --- |
| GET | `v1/access/agreements` | A user, also without an account | `CurrentAgreements`: `CustomerLicense` and `DataProcessing`, each with `Version`, `Url` and `EffectiveFrom`, and `PrivacyPolicyUrl` when the deployment sets it; `404` without a body when the deployment asks for none |
| POST | `v1/access/account/agreements` | A user with an account, not through an actor | `AgreementAcceptanceRequest`, e.g. `{ "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "SignedUpAs": "Business" }`; the `Account` with its acceptance |

Both routes are for users only: they need the scope `User.Impersonation`, and machine credentials get `403 AccessDenied`. The read answers with `Cache-Control: no-store`, also its `404`, so a new version shows at the next request. The code is in `Api.Functions/src/V1/AgreementsHttp.cs` and `Api.Functions/src/Agreements/`; the record is written by `IAccessService` (`CreateAccountAsync` and `AcceptAgreementsAsync`).

### Settings of the agreements

| Setting | Environment variable | Default | Meaning |
| --- | --- | --- | --- |
| `Legal:CustomerLicenseVersion` | `Legal__CustomerLicenseVersion` | empty | The current version of the Customer License Agreement, e.g. `0.1` |
| `Legal:CustomerLicenseUrl` | `Legal__CustomerLicenseUrl` | empty | Where the clients link it |
| `Legal:CustomerLicenseEffectiveFrom` | `Legal__CustomerLicenseEffectiveFrom` | empty | Optional, `yyyy-MM-dd`: from when this version applies |
| `Legal:DataProcessingVersion` | `Legal__DataProcessingVersion` | empty | The current version of the Data Processing Agreement |
| `Legal:DataProcessingUrl` | `Legal__DataProcessingUrl` | empty | Where the clients link it |
| `Legal:DataProcessingEffectiveFrom` | `Legal__DataProcessingEffectiveFrom` | empty | Optional, `yyyy-MM-dd`: from when this version applies |
| `Legal:PrivacyPolicyUrl` | `Legal__PrivacyPolicyUrl` | empty | Optional: where the clients link the privacy policy for a private person. Linked, not accepted, so it has no version |

- **All four or none.** The two versions and the two URLs are set together. With none, the deployment asks for no agreements: nothing is checked, recorded or asked, `GET v1/access/agreements` answers `404`, and the routes that create an account ignore the versions, the answer and the age. A self-hosted deployment has terms of its own. A blank value counts as not set.
- **The start validation.** The API does not start with one to three of the four, with an effective date or a privacy policy without them, with a version outside `[0-9A-Za-z][0-9A-Za-z._-]{0,31}`, with a URL that is not an absolute `https` URL (`http` only on `localhost`), or with a date that is not `yyyy-MM-dd`. No value may have white space around it. The message names the seven settings, never their values.
- **Compared as written.** A version is current when it is exactly the setting. There is no order of versions: `0.10` is not newer than `0.9`, only another version, and anything but the current version is outdated.
- **Read per request.** The routes read the settings at every request; in Azure a change of the app settings restarts the Function App anyway.
- **Where they are set.** In production, `main.bicep` writes the four from its parameters `legalCustomerLicenseVersion`, `legalCustomerLicenseUrl`, `legalDataProcessingVersion` and `legalDataProcessingUrl`, and the two dates and the privacy policy from `legalCustomerLicenseEffectiveFrom`, `legalDataProcessingEffectiveFrom` and `legalPrivacyPolicyUrl`, only with the four; a part of the four, or one of the three without them, fails the deployment ([Deployment README](../../../src/Platform/Deployment/README.md#parameters)). `local.settings.json` sets version `0.1` of both, their URLs and the privacy policy on 42for.software (see [local development](../development.md#the-agreements)). DbCreator and the tests need none.

### The record

`Agreements` of an `Account` lists the acceptances, oldest first. `GET v1/access/account` answers it, and so does every route that answers an account. An entry has these members:

| Member | Value |
| --- | --- |
| `CustomerLicenseVersion` | The version of the Customer License Agreement the account accepted |
| `DataProcessingVersion` | The version of the Data Processing Agreement; `null` for a private person, who doesn't accept it |
| `AcceptedAt` | The server time of the acceptance |
| `Path` | How: `Organization`, `Exhibition`, `SignIn` or `SwitchToBusiness` |
| `SignedUpAs` | The capacity: `Business` or `Consumer` |
| `AgeConfirmed` | `true` on the acceptance of a sign-up, which asks the age; `null` where it wasn't asked |

| `Path` | The acceptance came from |
| --- | --- |
| `Organization` | `POST v1/access/account`, with or without an organization: the value names the route |
| `Exhibition` | The join of the [exhibition](#exhibition) that created the account |
| `SignIn` | `POST v1/access/account/agreements`: the one-time question of the admin UI |
| `SwitchToBusiness` | `POST v1/access/account/agreements`: a private person who becomes a business customer |

- **Append-only.** A new version adds an entry, and nothing is removed. Accepting the versions that an entry already holds, in the same capacity, changes nothing.
- **The account's capacity.** `Account.SignedUpAs` is the `SignedUpAs` of the latest entry, and `null` for an account without one. It is computed when the account is read, never stored: the list stays the only source.
- **Older entries.** An entry stored before the question has no `SignedUpAs`. It accepted the Data Processing Agreement, so it reads as `Business`.
- **Complete entries only.** An entry needs the CLA version, `AcceptedAt` and `Path`, and either a DPA version or `SignedUpAs` `Consumer`. An entry that misses one of them is left out of the account.
- **Empty without an acceptance.** An account stored before the record, or created by an [invitation](#invitations) or by DbCreator, has an empty list, and is asked once (see [The one-time question](#the-one-time-question)). It accepts as a business customer: it acts for one.
- **String values.** `Path` and `SignedUpAs` are strings, not enums: an older API that meets a value it doesn't know still reads the account, which every role check reads.

The record is part of the account document in `core`, written with the account in the same write or batch. Every later change of the account (a membership, a role) keeps it.

### The check

`POST v1/access/account`, and the join of the exhibition when it creates the account, check the acceptance in two steps.

1. **The answer and the age.** `SignedUpAs` must be `Business` or `Consumer`, as written, and `AgeConfirmed` must be `true`. Otherwise the answer is `400` with `ErrorCode` `SignUpIncomplete`, and nothing is created:

   > Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).

   This step comes first. An older client that sends only the versions gets the reason it can act on.
2. **The versions.** A business needs both current versions. A private person needs the current version of the Customer License Agreement; a DPA version it sends is not recorded. Missing versions are outdated versions: an older client (an older `sform`, a cached admin UI) is refused with a message that names the current versions, not let through without a record. The answer is `409` with `ErrorCode` `AgreementVersionsOutdated`, and nothing is created:

   > The agreements changed, or the request did not name them. The current ones are the Customer License Agreement 0.1 and the Data Processing Agreement 0.1: review them (GET v1/access/agreements) and send their versions.

   For a private person the message names the CLA only: *"… The current one for a private person is the Customer License Agreement 0.1: review it (GET v1/access/agreements) and send its version."*

The code `AgreementVersionsOutdated` differs from `Conflict`, so the join never tries it again, and the clients tell it from an existing organization. A missing answer is input that the client must collect (`400`); outdated versions are a state that changed under the client (`409`). `POST v1/access/account` checks the agreements after its own checks (an existing account still gets its `400` without a body first) and before it reads the names of the token. The join checks them only when it creates the account, before the create. The acceptance of a sign-up records `AgeConfirmed` `true`.

### Accepting

`POST v1/access/account/agreements` records the acceptance of an account that exists. Its body is an `AgreementAcceptanceRequest`: the versions, and `SignedUpAs` when the capacity is not the account's own. In this order:

1. **A user.** A machine gets `403 AccessDenied`.
2. **The person.** Through an [actor](#actors), such as the MCP server, the route answers `403` with `ErrorCode` `ActorRestricted` (*"Only the person accepts the agreements, not a client that acts for them."*), whatever the actor's restrictions. Under `ReadOnly`, the middleware answers `403 ActorReadOnly` before, and under `ReadOnlyWithoutConsent` `403 WriteConsentNotEnough`.
3. **Agreements.** A deployment that asks for none answers `404` with `ErrorCode` `NotFound`.
4. **The body.** Without one, or with `null`, the route answers `400`.
5. **The account.** The route reads the caller's account (`sub`, as `GET v1/access/account`). One that doesn't exist answers `404 NotFound`.
6. **The capacity.** It is the body's `SignedUpAs`, else the account's own, else `Business`. A `SignedUpAs` that is neither `Business` nor `Consumer` answers `400 SignUpIncomplete`.
7. **Never back to a private person.** `Consumer` for an account that is `Business`, or that has no acceptance, answers `409` with `ErrorCode` `BusinessToConsumerRefused`: *"A business account becomes a private person's only through the operator of the platform."* So invited and seeded accounts are business customers.
8. **The versions** of the capacity, as in [The check](#the-check): `409 AgreementVersionsOutdated`. `AgeConfirmed` is not read here: the age was asked at the sign-up.
9. **The record.** The path is `SwitchToBusiness` when a `Consumer` account accepts as `Business`, and `SignIn` otherwise. An account that holds an entry with the same versions and capacity is answered as it is, without a write. The service decides the refusal of step 7 again on the account it replaces, with its ETag, so a concurrent switch can't slip past it. A concurrent change of the account, such as a membership, is tried again once, then answered `409 Conflict`.
10. **The answer** is `200` with the `Account`.

### The one-time question

The admin UI asks once per version of what the account's capacity accepts. At the start of a session it loads the account and the agreements. The capacity is `Account.SignedUpAs`, and `Business` for an account without an acceptance, as the API reads it. When the deployment asks for agreements and no entry of `Agreements` holds the current versions of that capacity (both for a business, the Customer License Agreement for a private person), a dialog names the documents with their links and versions, and the date they apply from when it is set and in the future. For a private person these are the Customer License Agreement, and the privacy policy as a link only, without a version. Its **Accept and continue** calls `POST v1/access/account/agreements` with the versions it showed and the account's capacity as `SignedUpAs` (`Business` without an acceptance); it doesn't ask the age again. When the account became a business meanwhile (`409 BusinessToConsumerRefused`), it loads the account again and asks in its capacity now. So the existing accounts, the accounts of invitations and of DbCreator, and every account after a new version of what it accepts are asked at their next sign-in. A private person is not asked about a new version of the Data Processing Agreement.

The Account page of the admin UI says how the account signed up, also for each acceptance. A private person gets **Switch to business**: a confirmation names the Data Processing Agreement with its version and link, and its **Sign up as a business** sends `SignedUpAs` `Business` with both current versions (the path `SwitchToBusiness`); outdated versions are loaded again and shown. A business account reads that the operator of the platform changes it to a private person's; the admin UI never sends `Consumer` for it.

The API refuses nothing to an account that has not accepted: `sform`, machines and the MCP server keep working, and none of them asks. The onboarding of the admin UI asks how the person signs up and confirms the age when the deployment asks for agreements, and sends nothing until both are answered. It sends the answer, `AgeConfirmed` `true` and the versions of the answer (no DPA version for a private person) with the creation of the organization and with the join of the exhibition; a `400 SignUpIncomplete` shows its message in the step. `sform account register` asks both, and sends them with the registration.

### Notices to the Owners

The question is also the notice of a new version to the Owners: there is no email service. When an account accepts through `POST v1/access/account/agreements`, the API stores a notice for each organization the account owns (the role `Owner` on the organization; a project's `Owner` or a lower role gets none) before it records the acceptance:

| Member | Value |
| --- | --- |
| `id` | `agn.{organization}.{hash}`, the hash a SHA-256 (hex) of the account id and both versions; an empty DPA version for a private person |
| `Organization`, `AccountId` | The organization and the Owner who was told |
| `CustomerLicenseVersion`, `DataProcessingVersion` | The versions; no DPA version for a private person |
| `SignedUpAs` | The capacity of the acceptance: `Business` or `Consumer` |
| `NotifiedAt` | The server time |
| `CustomerLicenseEffectiveFrom`, `DataProcessingEffectiveFrom` | The configured dates (`yyyy-MM-dd`), when set |

A notice is a document in the partition `access` of the container `core`, one per organization, Owner and pair of versions. A private person's notice hashes an empty DPA version, so their switch to business writes a notice of its own. A notice that exists stays, so it keeps when an Owner was first told. The notices come before the record: they are idempotent, so a failed record leaves notices that the next attempt finds. Nothing computes from when a version applies: the notice keeps the time and the configured dates, and the agreement decides. An account that creates an organization accepted the current versions with it, which its own record shows, so its creation writes no notice. No route reads the notices; support reads the documents.

### Limits of the agreements

- One entry per pair of versions and capacity an account accepted, so the record stays small. Going back to a pair that the account accepted before, in the same capacity, asks nothing.
- The record holds the versions, not the URLs or the dates: the published documents keep every version available. The privacy policy is linked, not accepted, so the record holds nothing of it.
- No email to the Owners.
- The capacity changes one way only through the API: from a private person to a business. No route changes a business into a private person; the operator of the platform does that.
- The age is recorded where it was asked, at the sign-up. The question of the admin UI and the switch don't ask it again.
- Invitations and DbCreator create accounts without an acceptance; they are asked once.

## Error codes

All errors use `ErrorResponse` without exception details, and the errors below carry a stable `ErrorCode`. `Details`, when an error has them, is any JSON value: an object (such as `Details.Version` of `SettingsPreconditionFailed`) or an array (the problems of `InvalidSettings`). See also [401 and 403](authentication.md#401-and-403).

A route that takes a JSON body does not require a `Content-Type`, and answers `400` for an empty body, `null` or JSON that does not fit the documented type, unless it documents a default for a missing body. On the routes of this page, these `400`s name the problem in `Message` and have no `ErrorCode`, except those of the [project settings](#project-settings), which carry `InvalidSettings` (`PatchInvalid` for a merge patch). Each such route reads a limited number of bytes of its body, and answers `413` with `ErrorCode` `BodyTooLarge` for a larger body or a larger declared `Content-Length`, before it parses any JSON.

The `404` of the two [exhibition](#exhibition) routes has no body, and so no `ErrorCode`: the deployment has no exhibition, or does not offer it. Neither has the `404` of `GET v1/access/agreements`: the deployment asks for no [agreements](#agreements).

| Status | `ErrorCode` | When |
| --- | --- | --- |
| `400` | `InvalidName` | A new organization, project, or view name breaks the [name rules](#names), or a route names an organization or project that breaks them or a view that is not one segment of a key ([Names in routes](#names)), checked before the credentials. |
| `400` | `InvalidOrganizationType` | The [type of an organization](#the-type-of-an-organization) is neither `Personal` nor `Commercial`, or it is another one than the organization has, sent with a new project. |
| `400` | `InvalidSettings` | [Project settings](#project-settings) that break a rule of the catalog, or a settings body that is empty or not JSON. `Details` list every problem with its `Path`, `Rule` and `Message`. |
| `400` | `InvalidPrecondition` | A settings write with a malformed `If-Match`, or with an `If-None-Match`. |
| `400` | `PatchInvalid` | A merge patch of the project settings that is empty, not JSON, or not a JSON object. |
| `400` | `SignUpIncomplete` | A request that creates an account in a deployment that asks for the [agreements](#agreements) doesn't say `SignedUpAs` (`Business` or `Consumer`), or doesn't confirm the age (`AgeConfirmed: true`); or an acceptance names a `SignedUpAs` that is neither. Nothing is created or recorded. |
| `400` | `ConfirmationRequired` | A delete, restore or purge of an organization, a project or a view without `confirm`, or with a `confirm` that is not the target's name ([Deletion](#deletion)). |
| `401` | `StepUpRequired` | The operation needs a [recent sign-in](authentication.md#recent-sign-in-step-up) and the user's is older than `Auth:StepUp:MaxAge`: a grant, a revoke, a role change, the removal of another member, a new invitation, machine credentials, secret values, allowing a [write consent](#write-consents), the delete, restore and purge of an organization, a project or a view. `Details.MaxAge` and the `WWW-Authenticate` header name the window in seconds; sign in again and repeat the request. |
| `403` | `AccessDenied` | The caller's role on the access point is too low (a delete, restore or purge needs the `Owner` of the organization or the project, or a view's `Administrator`), a machine lacks a scope of the operation, or a machine calls an operation for users only (such as registering, describing, discovering or deleting views, a permanent delete, setting the description of a project, changing its settings, listing projects, the deletion of an organization or a project and its reads, reading or joining the exhibition, reading or accepting the agreements, or the routes of the [write consents](#write-consents)). |
| `403` | `ActorRestricted` | The token acts for the person through an [actor](#actors) whose restrictions forbid the operation (under `NoSecretReveal`: reading secret values, or giving out what reads them), or, through any actor, forbid it always: accepting the [agreements](#agreements), changing the [type of an organization](#the-type-of-an-organization), or deciding about a [write consent](#write-consents), which only the person does, and a delete, restore or purge of an organization, a project or a view. |
| `403` | `ActorReadOnly` | The token acts for the person through an [actor](#actors) with a client app that may only read (`ReadOnly`), and the operation changes something; before the role checks. No [write consent](#write-consents) helps. Under `ReadOnlyWithoutConsent` it answers only a token that names no client app. A delete, restore or purge of an organization, a project or a view, and deciding about a write consent, answer `ActorRestricted` instead. |
| `403` | `WriteConsentRequired` | The client app may only read in the project until the person allows it to write there (`ReadOnlyWithoutConsent`), and no [write consent](#write-consents) holds. The app asks for one and repeats the request after the person allowed it. |
| `403` | `WriteConsentNotEnough` | The client app may only read until the person allows it to write, and [no write consent allows](#what-a-write-consent-allows) this change. The person makes it in the admin UI or with `sform`. |
| `403` | `EmailMismatch`, `EmailNotVerified` | Accepting or declining with another or an unverified email, or through an actor. |
| `404` | `WriteConsentRequestNotFound` | No request for a [write consent](#write-consents) waits with the code: it is missing, wrong, used or older than 15 minutes, or the client app acts for another account. |
| `404` | `NotFound` | The access point, account, invitation, view, deletion or [write consent](#write-consents) does not exist, or the deployment asks for no [agreements](#agreements) to accept; a restore of a purged target. |
| `404` | `OrganizationDeleted`, `ProjectDeleted`, `ViewDeleted` | The organization, project or view, or an ancestor, is [deleted](#deletion); only to those who passed its role check. `Details` hold the notice: `Kind`, `Organization`, `Project`, `View`, `DeletionId`, `DeletedAt`, `DeletedBy` (not for a machine) and `PurgeAfter`. |
| `404` | `MemberNotFound` | The account is not a member of the access point. |
| `409` | `LastOwner`, `SelfRoleChange` | Member rules above. |
| `409` | `InvitationExists`, `InvitationNotPending`, `InvitationExpired` | Invitation rules above. `InvitationNotPending` also answers an invitation to a deleted target. |
| `409` | `ViewExists` | The view is already registered, or is `default`. |
| `409` | `ViewDeleted`, `ProjectDeleted` | Registering or describing a deleted view; creating a project with the name of a deleted project, for an `Owner` of its organization. `Details` as for the `404`. |
| `409` | `DeletionInProgress` | A restore after the purge has started (`Purging`, `Failed`). |
| `409` | `TargetNotDeleted` | A purge request ("Delete now") of a target that is not deleted. |
| `409` | `ExhibitionInUse` | A delete or a purge request of the organization or the project of the deployment's [exhibition](#exhibition). |
| `409` | `DefaultViewProtected` | A delete, restore, purge or preview of the view `default`, which is never deleted. |
| `409` | `AccessPointExists` | The project already exists, or the name of the organization or the project is not free yet (a purged target's stub lives for 6 minutes). |
| `409` | `AccountExists` | A concurrent request of the same caller created the account. |
| `409` | `AgreementVersionsOutdated` | The versions of the [agreements](#agreements) that a request creating an account (or accepting them) names are not the current ones that its capacity needs, or it names none; the message names the current versions. Nothing is created or recorded. |
| `409` | `BusinessToConsumerRefused` | An acceptance of the [agreements](#agreements) as a private person for an account that is a business customer, or that accepted nothing yet. Only the operator of the platform changes a business into a private person. |
| `409` | `BusinessAccountRequired` | A [commercial organization](#the-type-of-an-organization) for an account that signed up as a private person. It accepts the [agreements](#agreements) as a business first. |
| `409` | `PersonalOrganizationExists` | The account has a [personal organization](#the-type-of-an-organization) already; the message names it. |
| `409` | `OrganizationTypeChangeRefused` | `Personal` for a commercial organization. Only the operator of the platform changes it back. |
| `409` | `FeatureNotOffered`, `FeatureNotInPlan` | The deployment doesn't offer the machine kind or the secret level, or the plan of the organization doesn't include it: [The two codes](plans.md#the-two-codes). |
| `409` | `Conflict` | The membership, the invitation, the organization whose type is set, or the project whose description or settings are set changed concurrently twice; repeat the request. The join of the [exhibition](#exhibition) answers it only after it tried again three times. A delete, restore or purge answers it after three attempts on access points that kept changing. Asking for a [write consent](#write-consents) answers it when the token needs none; repeating does not help there. |
| `412` | `SettingsPreconditionFailed` | The `If-Match` of a settings write names another version; `Details.Version` is the current one. |
| `503` | `AccessAuditUnavailable` | The identity provider replaced the client secret of a machine, but the [access audit](access-audit.md) record of the reset could not be stored; the new secret is withheld, reset the machine again. |
| `413` | `BodyTooLarge` | The body is larger than its route reads: 64 KiB for a view, 16 KiB for the project settings, 8 KiB for an account, an acceptance of the agreements, a new project, a project update, the type of an organization, a member role, an invitation, or a request, a lookup or an approval of a write consent. |
| `415` | `InvalidContentType` | A `PATCH` of the project settings with a media type other than `application/merge-patch+json` or `application/json` (a `PATCH` without a `Content-Type` is read as a merge patch); `Accept-Patch` names the patch format. A `PUT` of the project settings with `application/merge-patch+json` or `application/json-patch+json`. |
