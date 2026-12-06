# Change Events and Watch

Linear: [424-49](https://linear.app/424fun/issue/424-49/introduce-change-events-and-watch). Blocks [424-340](https://linear.app/424fun/issue/424-340/webhooks-people-can-use-endpoints-in-the-admin-ui-and-sform-slack-and) (the admin UI, `sform`, Slack and Teams, the delivery log and access events, built on this engine). Related: 424-92 (push refresh of the providers), 424-91 (the informers of `42.Platform.Storyteller.Hosting`), 424-230 (the shared container), 424-236 (no closed enums for clients).

Line numbers refer to the tree this plan was written against (`63ed4d860`). No application code is changed by this document. Paths are under `src/Platform/Storyteller/` unless they start with `src/` or `docs/`.

Inputs: the issue, the comment of 24 November 2026 on it, and the coding plan CodeRabbit attached to it (taken as a second opinion: it predates 424-230 and runs one change-feed processor per `org.` container, which no longer exist). A first draft of this plan was reviewed through three lenses (Cosmos DB correctness and cost, security and privacy, Functions hosting and API conventions) before this version; their findings are folded in.

## Problem

Nothing leaves the platform when something changes. A configuration provider, the informers of the hosting library, the admin UI and any external system learn about a change only by asking again: polling with `ETag`s, refetching lists. Polling is late, costs a request per client per interval, and misses the configurations whose effective document changed because an ancestor or a template changed: their own document did not change, so nothing about them looks different until they are read.

The issue asks for:

- **Change events**: CloudEvents `…configuration.changed`, `…annotation.created` and `…keyvalue.changed` for the written key **and** for every descendant the cache invalidator touched.
- **A source** that cannot lose them: a Cosmos DB change-feed consumer.
- **Delivery**: signed webhooks, Azure Event Grid, and a watch endpoint (long-poll or SSE) that resumes from a token, as etcd's watch resumes from a revision.
- Push refresh, projections, the informer, Kubernetes and the Scheduler are the consumers this enables; they are follow-ups.

The comment on the issue adds: one container `organizations` now holds every organization, so one consumer is enough; its change feed also carries audits, cache fills and usage documents; **deleted annotations must send an event**, a webhook receiver expects one; who manages endpoints is decided together with 424-340, which recommends Administrators.

## Current State

### Storage

- One database `42.Platform.2S`, containers `core` (`/PartitionKey`) and `organizations` (hierarchical key `/Organization`, `/PartitionKey`, `DefaultTimeToLive = -1`, indexing `/*` minus `/Entries/*`, `/Created/*`, `/Modified/*`, `/Deleted/By/*`, `/Deletion/DeletedBy/*`, `/Actor/*`): `Backend.CosmosDb/src/CosmosConstants.cs:5-13`, `ContainerFactory.cs:16-36, 59-99, 175-196`. Only DbCreator creates containers (`DbCreator/src/Logic/CoreDbStructureBuilder.cs:61-76`); Bicep creates the account only (`src/Platform/Deployment/modules/cosmos.bicep:7`). The database has shared autoscale throughput up to 1000 RU/s on the free tier, and with `totalThroughputLimit = 1000` the account refuses to create a container (runbook step 16 lifts the limit for DbCreator).
- A transactional batch holds one full logical key, at most 100 operations and 2 MB. The partition of an item (`PartitionKeys.cs`, `FullKeyExtensions.cs:12-33`):

| Items | `PartitionKey` | ids |
|---|---|---|
| annotations rst/unt/usg/exe/uxe, their configurations, versions and audits | `{project}.rst.{responsibility}` (all views) | `{view}.{key}`, `{view}.cnf.{key}`, `{view}.cfv.{key}.{version}`, `{view}.adt.{key}` |
| the same for sbt/cnt | `{project}.sbt.{subject}` | same |
| templates | `{project}.template` (all views) | `{view}.gen.{type}`, `{view}.gns.{type}`, `{view}.gnv.{type}.{version}` |
| key/value pairs | `{project}.kv.{view}` | `kv.{key}`, `kvv.{key}.{version}` |
| key/value audit, usage | `{project}.audit`, `{project}.usage` | `kva.…`, `kvu.…` |

- New document kinds must not carry `AnnotationType` (annotation queries rely on it, `CosmosAnnotationService.cs:129-131, 842-855`, `Deletion.cs:47-49`, `CosmosConfigurationService.cs:1621-1622`), `ViewName` (view discovery, `CosmosViewService.cs:147-148`), a top-level `Content` with `Protection` (the re-wrap query, `KeyValues/Maintenance/CosmosKeyValueMaintenanceService.cs:219-221`) or `Status` (`CosmosViewTransferStore.cs:97`), and their ids must not start with `{view}.{typeCode}.`, `{view}.cnf.`, `{view}.adt.` (`AnnotationItemStore.cs:448-458`), `kv.` or `kvv.` (`CosmosKeyValueService.cs:711, 1049`, `CosmosKeyValueUsageService.cs:209-238`). `{project}.access` and `{project}.federation` list by deny-list (`CosmosAccessService.cs:460`, `CosmosFederatedIssuerStore.cs:252, 327`), so nothing new goes there.
- No code uses the change feed. The CosmosClient uses the account key (`CosmosClientProvider.cs:40-81`; `modules/cosmos.bicep:54-55` keeps local auth, no data-plane role assignment exists).

### The writes

**Configurations** (`Backend.CosmosDb/src/Configuring/CosmosConfigurationService*.cs`): every public write gets a `FullKey` and runs `ReadForWriteAsync` → `CompletePendingWorkAsync` → a write helper, up to 4 attempts (`:1344-1431`).

- `TryCreateVersionAsync` (`:1226-1255`): a batch of 1 (`CreateItem(cnf)`).
- `TryWriteNextVersionAsync` (`:1259-1316`): a batch of 1-2 (`CreateItem(cfv)`, `ReplaceItem(cnf, IfMatch)`); above `MaxBatchPayloadBytes = 1_500_000` two standalone writes (`:1302-1315`).
- `TryArchiveAndDeleteAsync` (`:1320-1340`): a batch of 1-2 (`CreateItem(cfv)` or `PatchItem(cfv)`, `DeleteItem(cnf, IfMatch)`).
- Callers: `WriteConfigurationAsync` (`:385-478`, create and update, also `ImportConfigurationAsync` `:630-790`), `PatchConfigurationAsync` (`:480-524`), `ClearConfigurationAsync` (`:526-558`), `ForceDeleteConfigurationAsync` (`:1103-1154`, no production caller), `RestoreConfigurationVersionAsync` (`CosmosConfigurationService.Restore.cs:13-99`). Equal content returns before any write (`:451-457`, `:501-504`, `Restore.cs:46-49, 69-72`).
- After the commit: the audit, best effort (`:1669-1685`), then the invalidation (`:1434-1501`). `PendingInvalidationId` is written in the same batch and removed after a successful invalidation; a failed one is finished by the next write of the key.
- Reads write too: a cache row (`Version` 0, `:890-917`) and its `CalculatedContent` (`:959-979`).

**The invalidator** (`ConfigurationCacheInvalidator.cs`): `InvalidateAsync(repository, targets)` (`:88-101`) and `InvalidateForTemplateAsync` (`:73-80`) receive no source key. Per level (`:43-53, 90-100`) it queries the existing, not deleted `cnf` rows of the targets (`:112-136`), groups them by partition, and patches them in chunks of `MaxBatchOperations = 100` (`:19, 138-204`; `Set /CalculatedContent null`, `Set /CalculatedContentHash null`, `Increment /AffectedCounter 1`), 8 batches at a time. A chunk with a 404 is patched again item by item outside a transaction (`:186-198`). Targets of a configuration write: `GetDescendantTargets` (`CosmosConfigurationService.cs:991-1099`, same view, partition-local or cross-partition); of a template write: every configuration of the affected types in the view (`:24-40, 217-240`).

**Templates** (`CosmosConfigurationTemplateService.cs`): batches of 2-3 in `{project}.template` (`:555-667`), then `InvalidateForTemplateAsync` and the `IsInvalidationPending` flag (`:692-723`).

**Annotations** (`Annotating/CosmosAnnotationService*.cs`) write through `BatchPlan` (`BatchPlan.cs`: units of `(Wave, PartitionKey, Operations, PayloadBytes)`, packed per partition up to `MaxOperationsPerBatch = 100` and 1.5 MB, never split): create and re-create (`CreateCoreAsync`, `:410-538`, one unit per node with the audit), update (`UpdateCoreAsync`, `:604-651`, one unit, nothing when unchanged), soft delete with its cascade (`Deletion.cs:189-329`), restore (`:331-521`), purge (`:545-606`, hard deletes including the audit). Relation arrays of the parents (wave 10) carry no audit. The bulk writer of DbCreator (`CosmosAnnotationService.Bulk.cs:455-530`) builds its own `BatchPlan`s; the view import goes through the service methods (`Backend.Core/src/Transferring/ViewImporter.cs:266-298`).

**Key/value pairs** (`KeyValues/CosmosKeyValueService.cs`, `CKVS`): the first write is a standalone `CreateItemAsync` (CKVS:181); an update and a re-protection are a batch of `CreateItem(kvv)` + `ReplaceItem(kv, IfMatch)` (`TryWriteNextVersionAsync`, 884-900); soft delete and restore are batches (902-938); a permanent delete and a purge delete the versions in batches and then the current item with a standalone `DeleteItemAsync` (941-982); the import writes 50 keys per batch (`MaxImportBatchKeys = MaxBatchOperations / 2`, 1379-1441) and falls back to `SetAsync` per key. The re-wrap patches items without a logical change (`CosmosKeyValueMaintenanceService.cs:200-332`). Secret material: `Content.Value`, `Content.Encrypted`, `Content.Length`, `Content.Recipients` (`Backend.Core/src/KeyValues/Protection/StoredValue.cs`).

The precedent of a record in the batch of its change: the access audit (`aca.`, `docs/Platform/Storyteller/access-audit.md:35`, `CosmosKeyValuePolicyStore.cs:84-99`) and the annotation audit.

### The API host

- Azure Functions, isolated worker, ASP.NET Core integration (`Api.Functions/src/Program.cs`), Flex Consumption with scale to zero (`src/Platform/Deployment/modules/functions.bicep:287-361`; always-ready goes back to 0 on 7 December). A hosted `IHostedService` runs only while an instance lives (`KeyValueUsageFlushService`, `Program.cs:136`); a trigger gets its own scale group and wakes the app. Production runs 512 MB instances, at most 10 (`parameters/prod.bicepparam:71-72`), without `perInstanceConcurrency`: about 4 concurrent HTTP requests per instance.
- The Cosmos account uses Session consistency (`modules/cosmos.bicep:36-39`) and every instance has its own client, so a read on another instance may see an older prefix of a partition.
- Queue functions: `Transfers/ViewTransferFunctions.cs` (queue, poison queue, timer); `host.json` sets `batchSize: 1`, `maxDequeueCount: 3` for every queue, without backoff. `Backend.AzureStorage/src/AzureQueueViewTransferQueue.cs` sends Base64 messages on `AzureWebJobsStorage` with the managed identity.
- `ExceptionHandlingMiddleware.cs:41-67, 100-113` swallows every mapped `StorytellerException` in a non-HTTP trigger: such a failure completes the message or advances a checkpoint.
- Errors: `ErrorHandling/ErrorResponseMapping.cs:16-31` (no 410 yet), codes in `Backend.Core/src/ErrorCodes.cs`, `FeatureNotConfiguredException` → 501.
- Authorization: `Security/HttpRequestDataExtensions.cs` (`CheckAccessToProjectAsync` 356 refuses annotation-restricted machines, `CheckAccessToAnnotationsAsync` 401 returns the restriction, `EnsureUser` 315, `EnsureRecentSignIn` 267, `HasActorRestriction` 516), `KeyValueRequests.cs:12` (`CheckAdministratorAsync`), `Security/ReadOnlyOperations.cs`, `OpenApi/OperationAccess.cs` (user-only and step-up sets).
- Conventions enforced by tests: `RouteTableTests`, `RouteDispatchTests` (no two routes of a method take one request), `TenantIsolation/TenantRoutesTests` (every HTTP function classified; the check runs before any service), `OpenApiExportTests` (every operation in the machine, user-only or anonymous table with its 403 text), `ActorRestrictionMiddlewareTests`, `FunctionTransactionNamesTests`.
- Outbound HTTP to customer URLs exists once: the federation metadata client (`Access.Federation/src/FederationMetadataHttpHandler.cs`: no proxy, no redirects, no cookies, a checked-IP `ConnectCallback` with `PublicAddressFilter`, bounded reads) and its URL rules (`Backend.Core/src/Accessing/Federation/FederationValidation.cs:257`).
- Server-side secrets: `IValueProtector` (`Backend.Core/src/KeyValues/Protection/IValueProtector.cs`) wraps with the project's key-encryption key; without a Standard vault it throws `ProtectionNotConfigured` (501).

### What the platform cannot answer today

Which keys changed in a view since a point in time; which configurations' effective documents may have changed because of an ancestor or a template; that an annotation was deleted or purged. The audit cannot be the source: it is one item per key replaced in place (the latest-version change feed merges its versions), the configuration audit is best effort after the commit, and a purge deletes it.

## Proposed Changes

The design in one paragraph: every mutation writes, **in the same transactional batch**, a small immutable **change record** that names the changed keys and nothing of their content. A **Cosmos DB trigger** on `organizations` reads the change feed, keeps only the records, turns each into CloudEvents and appends them to a **per-view event log** in a new container `events`, numbered without gaps. The **watch endpoint** reads that log with a resume token; **delivery cursors** send the same events, in order, to **webhooks** (signed as Standard Webhooks) and to **Event Grid**. Everything is off unless `ChangeEvents:Enabled` is set.

Why records and not the entity documents: the latest-version change feed shows no deletes and merges intermediate versions, a document cannot tell an invalidation from a cache fill or a re-wrap, and the all-versions-and-deletes mode needs continuous backup, cannot start from the beginning and is preview-only in the emulator. A record committed with its change gives the key, the operation and the cause, including deletes and purges, at the price of one small write per batch.

Why a Functions trigger and not a hosted `ChangeFeedProcessor`: production scales to zero, and only a trigger wakes the app when changes arrive (its own scale group, target-based scaling). With one container there is nothing to discover.

Why a separate `events` container: the change feed cannot be filtered, so every write to `organizations` is read by the trigger. The log, the endpoints and the cursors change on every delivery; in `organizations` each of those writes would wake the trigger again and be read for nothing.

### 1. The event contract

CloudEvents 1.0, structured JSON (`application/cloudevents+json`; a list is `application/cloudevents-batch+json`). Every channel carries the same event, produced by one model and one serializer.

| Attribute | Value |
|---|---|
| `specversion` | `1.0` |
| `id` | `{record}-{index}`: the record's GUID (version 7, `N` format) and the change's index in the record. Deterministic: a record processed twice gives the same ids. |
| `source` | `/organizations/{organization}/projects/{project}/views/{view}` |
| `type` | `net.42for.storyteller.` + one of the types below |
| `subject` | the annotation key (annotations, configurations) or the key of the pair (key/values) |
| `time` | the record's time (UTC) |
| `datacontenttype` | `application/json` |
| `sequence` | the event's number in its view's log, a 20-digit zero-padded decimal string (the CloudEvents `sequence` extension: lexicographically ordered within its `source`) |
| `data` | metadata only, below |

Types (the list is open: clients must ignore types they do not know, 424-236):

| Type | When |
|---|---|
| `annotation.created` | a create (also a re-create of a deleted key, and an ancestor created on the way) |
| `annotation.updated` | an update or patch that changed something |
| `annotation.deleted` | a soft delete, for the root and every descendant of the cascade |
| `annotation.restored` | a restore, for every node restored |
| `annotation.purged` | a permanent delete, for every node purged |
| `configuration.changed` | a configuration written, patched, cleared, restored or imported (`Direct`); a configuration hidden, shown again or removed with its annotation (delete, restore, re-create, purge: `Direct` or `Cascade`); a descendant the invalidator touched (`Inherited`) |
| `keyvalue.changed` | a pair created, updated, re-protected, soft deleted, restored or permanently deleted |

`data` (PascalCase, like the API; enums as strings):

| Property | Present for | Meaning |
|---|---|---|
| `Operation` | all | annotations: `Created`, `Recreated`, `Updated`, `Deleted`, `Restored`, `Purged`; configurations: `Written`, `Patched`, `Cleared`, `Deleted`, `Restored`, `Imported`, `Invalidated`; key/values: `Created`, `Updated`, `Reprotected`, `Deleted`, `Restored`, `Purged`. Open set. |
| `Cause` | all | `Direct` (the addressed key), `Ancestor` (created or restored because a descendant needed it), `Cascade` (deleted, restored or purged with its root), `Inherited` (a configuration whose ancestor or template changed) |
| `Version` | configurations written, key/values | the version written (a clear names the archived one); absent when none |
| `Protection` | key/values | the pair's protection level |
| `Origin` | `Inherited` | `{ Kind: "Configuration", Key }` or `{ Kind: "Template", TypeCode }`: what caused the invalidation |
| `DeletionId` | annotation deletes, restores, and their configuration entries | the deletion the node belongs to |
| `Actor` | when the write knows it | `{ Kind, Id, Via?, ViaClient? }` of `AuditActor`, without the display name. The watch returns it (Readers see audit stamps already); a webhook gets it only when its endpoint sets `IncludeActor`, and never `ViaClient`; Event Grid never gets it. |

Never in an event: `Content`, values, `Encrypted`, wrapped keys, ciphertext, `Length`, recipients, calculated content, display names. A test checks the serialized event of every record kind against a deny list of property names.

The model is `ChangeCloudEvent` (Abstractions) with a concrete `ChangeEventData` (no `object` or `JsonElement`), each attribute carrying both `[JsonPropertyName]` and Newtonsoft `[JsonProperty]` with the lower-case CloudEvents name, so the API (System.Text.Json), the OpenAPI document (Newtonsoft) and the stored segments (the Cosmos serializer) agree. A test serializes one event through the watch, a webhook body and the Event Grid mapping and compares them.

`Inherited` means **may have changed**: the invalidator touches every stored or cached configuration below the change, including those that override the changed value, and a descendant that was never read has no row to touch and gets no event (its next read computes the new document). Consumers re-read the effective document.

Delivery is **at least once**. Duplicates come from retries, from a re-run of a pending invalidation, and from the trigger re-reading a batch; the `id` is stable for the duplicates of one record and `sequence` orders a view's events. Order: the change feed orders only within one logical partition, so the log order is the order the consumer appended, not the commit order across partitions; descendants may appear before the write that caused them.

### 2. Change records at the source

**2.1 Model.** `Backend.Core/src/ChangeEvents/`:

- `ChangeEventTypes` (the prefix and the short types of §1), `ChangeKind` (`Annotation`, `Configuration`, `KeyValue`), `ChangeCause`, `ChangeOrigin`, `ChangeActor`.
- `ChangeRecord`: `Id`, `Organization`, `Project`, `View`, `Time`, `Actor?`, `Origin?`, `Changes` (list of `ChangeEntry { Kind, Key, Operation, Cause, Version?, Protection?, DeletionId? }`). The kind is per entry, so one record can hold an annotation's delete and its configuration's.
- `ChangeEventMapper`: a pure function from a record to its `ChangeCloudEvent`s.
- `ChangeEventsOptions` (§10) and `ChangeEventsEntryPoint.AddChangeEvents(configuration)`, bound and validated like `ViewTransferEntryPoint` (`TryAdd…`, bounded values).

**2.2 The stored record.** `Backend.CosmosDb/src/Entities/ChangeEvents/ChangeRecordEntity.cs`: id `chg.{guid N}`, `Organization`, `PartitionKey` (the partition of the change), `RecordKind = "change"`, `Project`, `View`, `Time`, `Actor`, `Origin`, `Changes`, `ttl` = `RecordRetentionHours`. No `ViewName`, `AnnotationType`, `Content`, `Status` or `Entries`. The indexing of `organizations` excludes `/Changes/*`; DbCreator applies it with the other settings.

**2.3 The recorder.** `Backend.CosmosDb/src/ChangeEvents/ChangeRecorder.cs`, a singleton: `IsEnabled` (from `ChangeEventsOptions.Enabled`), `Create(…)` → the entity, `Add(TransactionalBatch, entity)`, `EstimateBytes(entity)`. Disabled, it adds nothing, so a deployment without the feature writes exactly what it writes today. The services take it as an optional constructor parameter (default `null` = disabled), so the tests that construct them with `new` keep compiling. DbCreator does not call `AddChangeEvents`: its seeds and the bulk writer emit no events (documented).

**2.4 `BatchPlan` aggregates.** A unit gets optional `ChangeEntry`s; a plan created with a `ChangeContext` (organization, project, view, actor, recorder) reserves one operation and the record's bytes in every batch it packs (99 + 1) and adds, as the batch's last operation, **one record of the entries of the batch's units**. A unit is never split, so every entry commits with its record. Batches without entries (relation arrays, re-rooted children) get no record. A cascade of 1,000 nodes writes about as many records as batches, not 1,000.

**2.5 Where records are written.**

| Path | Change | Entries |
|---|---|---|
| `TryCreateVersionAsync` | batch of 1 → 2 | `configuration.changed`, `Written`/`Imported`/`Restored`, the new version |
| `TryWriteNextVersionAsync` (batch) | 1-2 → 2-3 | same, `Patched` for a patch, `Imported` for an import |
| `TryWriteNextVersionAsync` (large path) | the replace becomes a batch of replace + record; a 413 falls back to the replace and then a standalone record | same |
| `TryArchiveAndDeleteAsync` | 1-2 → 2-3 | `Cleared` (or `Deleted` from the force delete), the archived version |
| the force delete of a cache row | none (no logical change) | none; its invalidation still records the descendants |
| invalidator chunk | chunks of 99 patches + 1 record | every touched key: `Invalidated`, `Inherited`, the origin |
| invalidator 404 fallback | patches one by one, then one standalone record of the keys actually patched | same; if the record fails, the invalidation fails and the pending-invalidation recovery runs it again (duplicates, not losses) |
| template writes | none in the template's batch (no template events yet, 424-340) | the invalidation records with `Origin = Template` |
| annotation create / re-create | an entry on each node's unit | `annotation.created` (`Created`/`Recreated`, `Direct` or `Ancestor`); a re-create that removes the old configuration adds `configuration.changed` `Deleted` |
| annotation update / patch | an entry on the unit | `annotation.updated` |
| soft delete | an entry per node | `annotation.deleted` (`Direct` or `Cascade`, `DeletionId`); a node with a configuration adds `configuration.changed` `Deleted` |
| restore | an entry per node | `annotation.restored`; with a configuration, `configuration.changed` `Restored` |
| purge | an entry per node | `annotation.purged`; with a configuration, `configuration.changed` `Deleted` |
| relation arrays, re-rooted deleted children | none | none (no change of the annotation itself) |
| bulk writer | entries on its units when the recorder is on | `annotation.created` |
| key/value first write | standalone create → batch of create + record | `keyvalue.changed`, `Created` |
| key/value update, re-protection | 2 → 3 | `Updated` / `Reprotected` |
| key/value soft delete, restore | +1 | `Deleted` / `Restored` |
| key/value permanent delete, purge | the final standalone delete → batch of delete + record | `Purged` |
| key/value import | 49 keys per batch (`(MaxBatchOperations - 1) / 2`) + one record of the chunk; the per-key fallback records through `SetAsync` | `Created`/`Updated` per key |
| key/value re-wrap | none | none (no logical change) |

The invalidator's signature gains a `ChangeOrigin` and the actor (`InvalidateAsync(repository, targets, origin)`), passed by the configuration service (the written key) and the template service (the type); the chunk record's partition is the chunk's.

**2.6 The actor.** Records carry `AuditActor` without `Name` where the write path has one (configuration writes, annotations, key/values through `KeyValueCaller`); the invalidator's records carry the actor of the write that caused them.

**2.7 Query hygiene.** The prefix `chg.` and the property names keep records out of every query listed in Current State; tests write records next to each kind and run the listings (annotations, configurations, views, key/values, usage, history, descendants, purge). The test helpers that classify batches (`RecordedBatch.IsInvalidation`, `InvalidationOrderTests.LevelOf`, `InterceptedBatch.IdOf`) learn the record.

### 3. The containers

- `leases` (partition key `/id`) for the trigger, and `events` (hierarchical key `/Organization`, `/PartitionKey`, `DefaultTimeToLive = -1`, indexing excludes `/Events/*`) for the log, the endpoints and the cursors. Both on the database's shared throughput, created by `ContainerFactory` (`EnsureLeasesContainerAsync`, `EnsureEventsContainerAsync`) from `CoreDbStructureBuilder`; `FindLayoutProblemsAsync` accepts them; the layout tests and `annotation-lifecycle.md#containers` name four containers. `ContainerRepositoryProvider.GetEventsContainer(organization)` returns an `OrganizationContainer` over `events`.
- In production DbCreator creates them during the throughput-limit steps of the runbook (the limit refuses new containers).

### 4. The trigger

- `Api.Functions/src/ChangeEvents/ChangeEventFunctions.ProcessChangeRecords`: `[CosmosDBTrigger("42.Platform.2S", "organizations", Connection = "CosmosDbChanges", LeaseContainerName = "leases", LeaseContainerPrefix = "change-events.", CreateLeaseContainerIfNotExists = false, MaxItemsPerInvocation = 100, FeedPollDelay = 2000)] IReadOnlyList<JsonElement> documents` with an exponential retry policy for whole-batch failures (at most 1 minute between tries). Only documents with `RecordKind = "change"` and an id starting with `chg.` are deserialized; everything else is skipped without allocation of a model.
- **Failures stay in their group.** The processor (§6) handles each (organization, project, view) group on its own and retries it in process (3 tries). A group that still fails is **parked**: its record references (organization, partition key, ids) go to the queue `change-records-parked`, whose function `ReplayChangeRecords` reads them back by point read (they live for `RecordRetentionHours`) and processes them with the queue's retries; its poison queue is logged as an error with the ids. The invocation succeeds for every other group. Only a failure to park, or a failure before grouping, throws for the whole batch.
- A mapped `StorytellerException` is rethrown wrapped (`ChangeEventProcessingException`), because `ExceptionHandlingMiddleware` swallows mapped exceptions in non-HTTP triggers.
- **Connection `CosmosDbChanges`**, always configured so the binding indexes even while the function is off: in Azure the managed identity (`CosmosDbChanges__accountEndpoint`, `__credential = managedidentity`, `__clientId`), which needs the data-plane role **Cosmos DB Built-in Data Contributor** on the database when the feature is on (§12); locally a connection string with Gateway mode (`AzureFunctionsJobHost__extensions__cosmosDB__connectionMode`), as the Linux emulator requires.
- The function is off unless the feature is on, by the host's disable setting of the function, in the form the Linux plan accepts (checked during the implementation), so a deployment without the leases container starts no listener.
- Package `Microsoft.Azure.Functions.Worker.Extensions.CosmosDB` (central version).

### 5. The event log

`IChangeEventLog` (Backend.Core) and `CosmosChangeEventLog` (Backend.CosmosDb), partition `{project}.events.{view}` of `events`:

- **Head**: id `evh`, `RecordKind = "event-head"`, `Project`, `View`, `LastSequence`, no ttl.
- **Segment**: one per change record, id `evs.{record guid}`, `RecordKind = "event-segment"`, `FirstSequence`, `LastSequence`, `Events` (the CloudEvents of the record with their `sequence`), `ttl` = `EventRetentionHours`.
- **Append** `AppendAsync(organization, project, view, records)` → the sequence range of every record:
  1. `ReadMany` the segment ids of the records: those found were appended before (a retry) and keep their numbers;
  2. the others, in order, are packed into batches (at most 99 creates and about 1.5 MB) with a `Replace(head, IfMatch)` (or a `Create` of a missing head) that moves `LastSequence`;
  3. a 412 or a 409 on the head → read the head and renumber; a 409 on a segment (a race) → read it, keep its numbers, drop it; the failing operation is found by its index in the batch response.
  Commits are serialized by the head's ETag, so numbers are visible without gaps.
- **Read** `ReadAsync(organization, project, view, after, limit, sessionToken?)`: `c.RecordKind = 'event-segment' AND c.LastSequence > @after ORDER BY c.LastSequence` with `TOP`, in the partition, flattened to the events after `after`. The head's session token is passed to the query, so the query sees at least what the head read saw.
- **Expired**: a returned segment's first event after `after` is not `after + 1`, or nothing is returned while the head (read in the same session) is above `after`. Only then is the history gone.
- **Head** `GetHeadAsync(…)`: a point read (0 when missing), with its session token.

One segment per record keeps the log's cost proportional to records, not events: a template that touches 5,000 configurations writes about as many segments as it wrote chunk records.

### 6. The processor

`Backend.Core/src/ChangeEvents/ChangeRecordProcessor.ProcessAsync(records)`:

1. group the records by organization, project and view, keeping their order;
2. per group, in process with 3 tries: map the records (`ChangeEventMapper`), append them (§5), and **signal** the sinks: list the project's endpoints (a partition query, no cache: the trigger runs on its own instances) and send one signal per enabled endpoint whose `Views` contain the view and whose `Types` match one of the group's events, and one Event Grid signal when Event Grid is configured;
3. park a group that keeps failing (§4).

A signal (§8.4) names the view and the head after the append; it carries no events. Signals are sent on every processing of a group, also when its segments existed already, so a retry after a lost signal delivers; a duplicate signal costs a cursor read.

### 7. The watch endpoint

`GET v1/{organization}/{project}/{view}/events?resumeToken={token}&types={list}&wait={seconds}`, operation `WatchChangeEvents`, tag `Events`, handler `V1/ChangeEventsHttp.cs`.

- **Order of checks**: access first, then the feature (501 `ChangeEventsNotConfigured`), then the token; the handler touches no service before the access check (the tenant tests).
- **Token**: opaque, base64url of `v1|{organization}|{project}|{view}|{sequence}`. Without a token the watch starts at the head. A token that does not parse or names another view → 400 `InvalidResumeToken`. A token above the head this instance sees is "not visible yet": the watch waits as for no events (another instance issued it from a newer replica). A token whose next event is gone (§5) → **410 Gone** `ResumeTokenExpired`: the client reads the state again and watches from the head (as Kubernetes answers 410 to an old `resourceVersion`).
- **Long poll**: if visible events after the token exist, the page returns at once. Otherwise the request waits on the instance's **head monitor**: one poller per watched view and instance reads the head every `WatchPollIntervalMilliseconds` (2 s) while anyone waits and wakes every waiter of that view, so N watchers of a view cost one head read per interval. The wait ends at `wait` (default 25 s, at most `MaxWatchWaitSeconds` = 60) with 200, no events and the same token. Time comes from an injected `TimeProvider` (`Task.Delay(…, timeProvider, …)`), so the tests use `FakeTimeProvider`. The invocation's token is linked with `RequestAborted`; a cancelled wait returns without an error log.
- **Limits**: at most `MaxConcurrentWatchesPerProject` (10) waiting watches per project and instance; above it 429 `TooManyWatches` with `Retry-After`. Each waiting request holds one of the instance's few HTTP slots and is billed for its wait; the runbook states the cost of a connected watcher. The watch is for a few consumers per view (informers, projections); push refresh of the providers is 424-92.
- **Response** 200 `ChangeEventPage { Events: ChangeCloudEvent[], ResumeToken }`, at most `MaxEventsPerPage` (100) events; the token is the sequence of the last event considered, so events left out by the filter still move it.
- **`types`**: comma-separated kinds (`annotation`, `configuration`, `keyvalue`) or short types (`configuration.changed`); unknown values → 400 `InvalidEventType`. Default: the kinds the caller may read.
- **Authorization**: a user needs Reader. A machine needs, for every kind it asks for, its read scope: `Annotation.Read` for `annotation`, `Configuration.Read` for `configuration` and for `keyvalue` (the key/value reads use `Configuration.Read`, `KeyValuesHttp.cs:69`). A new helper `CheckAccessToProjectEventsAsync(access, organization, project, Reader, scopes)` requires all the scopes and admits annotation-restricted machines, returning the restriction. A restricted machine may ask only for `annotation` and `configuration`, gets only the events whose subject it may read (`MachineAnnotationRestriction.Allows`), and keeps waiting while only events it may not see arrive, so the timing of other changes does not leak; asking for `keyvalue` → 403 before any read.

### 8. Webhooks

**8.1 The endpoint.** `WebhookEndpoint` (stored, `Backend.CosmosDb`) in partition `{project}.webhooks` of `events`, id `whk.{id}` (`id` a GUID `N`), `RecordKind = "webhook"`: `Url` (protected, §8.2), `UrlHost`, `UrlFingerprint` (the first 16 hex characters of SHA-256 of the URL), `Description`, `Views` (empty: all), `Types` (empty: all; values as the watch's `types`), `IncludeActor`, `Enabled`, `DisabledReason`, `FailedDeliveries`, `LastFailure { At, Status, Message }`, `Secret` and `PreviousSecret { Value, ValidUntil }` (protected), `SecretVersion`, `Protection`, `Created`, `Modified`. ETag-guarded writes. The API model `Webhook` has no secret and no URL: it shows `Endpoint = "https://{host}/…"` and the fingerprint. A webhook URL is often a credential itself (Slack, Teams, `?code=`), so it is write-only.

**8.2 Protection.** The signing secret is `whsec_` + base64 of 32 random bytes; the HMAC key is those 32 bytes (Standard Webhooks). The secret and the URL are protected through `IValueProtector` with the identity `(organization, project, "$webhooks", "$webhook.{id}.secret" or ".url", version)`, names no key or view can take. The level is the project's `DefaultSecretProtection` when it is Standard, Hsm or Byok and allowed, else the first allowed of those; none allowed → 409 `ProtectionNotAllowed`; the level not configured → 501 `ProtectionNotConfigured`. A first Standard wrap records the project's Standard key as the first secret does (`IKeyValueMaintenanceService.RecordStandardKeyAsync`). The wraps count in the project's key/value usage. Not covered (documented): the policy's in-use count and the re-wrap after a rotation do not see webhook secrets (old key versions stay usable).

**8.3 The API** (users only, **Administrator**: an endpoint sends the project's activity to another system; decided for 424-340 too). Every write needs a **recent sign-in** (step-up) and is refused to actors with `NoSecretReveal` when it returns a secret; `ReadOnly` actors are refused every write by the middleware.

| Operation | Route | Notes |
|---|---|---|
| `ListWebhooks` | `GET v1/{organization}/{project}/events/webhooks` | |
| `CreateWebhook` | `POST …/events/webhooks` | 201 with `Secret` once, `Cache-Control: no-store`; at most `Webhooks:MaxPerProject` (10) |
| `GetWebhook` | `GET …/events/webhooks/{id}` | |
| `UpdateWebhook` | `PUT …/events/webhooks/{id}` | `Url` (optional: kept when absent), `Description`, `Views`, `Types`, `IncludeActor`, `Enabled`; enabling clears the failures |
| `RotateWebhookSecret` | `POST …/events/webhooks/{id}/secret` | 200 with the new `Secret` once; the previous one keeps signing beside it for `Webhooks:SecretGraceHours` (24) |
| `DeleteWebhook` | `DELETE …/events/webhooks/{id}` | 204; its cursors go too |

`events` joins `NameRules.ReservedProjectAndViewNames`. URLs: absolute `https`, port 443, a DNS host (no IP literal), no user info, no fragment, at most 2,048 characters (the rules of `FederationValidation.ValidateMetadataUrl` with the query allowed); `Webhooks:AllowPrivateNetworks` lifts https, port and host for local work. Access-audit entries for endpoint changes stay with 424-340 (they add values to the audit's enums, which the clients read as closed sets today, 424-236).

**8.4 Delivery with cursors.** A cursor per endpoint and view, `whc.{id}.{view}` in `{project}.webhooks`: `DeliveredThrough`, `Attempt`, `RetryAt`. Queue `change-event-deliveries` (and `-poison`), `IChangeEventDeliveryQueue` with `AzureQueueChangeEventDeliveryQueue` (the `AzureQueueViewTransferQueue` pattern, sends with a visibility delay). A message holds references only: `Organization`, `Project`, `View`, `Sink` (`Webhook`, `EventGrid`), `WebhookId`, `Through` (the head the signal saw), `Attempt` (0 for a signal).

`ChangeEventFunctions.DeliverChangeEvents` (queue trigger), for a webhook:

1. read the endpoint (a point read) and its cursor; gone, disabled, or the view no longer in `Views` → done;
2. a signal while a retry is scheduled (`RetryAt` in the future) → done (the retry will deliver it); a retry whose `Attempt` is not the cursor's → done (stale);
3. read up to `MaxEventsPerDelivery` (100) events after `DeliveredThrough` (§5), keep the endpoint's `Types`; fewer visible than `Through` → re-send the signal after a short delay (a replica behind; not a failure); history gone → count a failed delivery, note it in `LastFailure`, move the cursor to the oldest retained event;
4. nothing left after the filter → move the cursor;
5. POST the page as `application/cloudevents-batch+json` with the headers `webhook-id` = `msg_{webhook}_{view}_{first}_{last}` (stable across retries), `webhook-timestamp` (Unix seconds of this attempt), `webhook-signature` = `v1,` + base64(HMAC-SHA256(key, `{id}.{timestamp}.{body}`)) over the exact bytes sent, with a second `v1,` signature of the previous secret during its grace;
6. 2xx → move the cursor, clear `Attempt` (and the endpoint's failures when it had any), and signal again at once when more events wait; **410** → disable the endpoint (`DisabledReason`); anything else, a timeout or a refused address → `Attempt + 1`, `RetryAt`, and a retry message delayed 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, 6 h, 12 h (`Webhooks:MaxAttempts` = 9, about 23 h); after the last attempt the page counts as a failed delivery, the cursor moves past it, and after `Webhooks:DisableAfterFailedDeliveries` (5) consecutive failed deliveries the endpoint is disabled;
7. the cursor is written with its ETag; a 412 means another worker moved it, and this one stops.

Failures of the platform (Cosmos, Key Vault, the queue) are not the endpoint's: they throw, the queue retries, and the poison function sends the signal once more with a long delay (`Recovered`) and logs a second poisoning; they never count against the endpoint. A later signal resumes from the cursor, so nothing is lost while the log keeps it. Mapped exceptions are rethrown wrapped (§4).

**8.5 The HTTP client.** A named client `change-event-webhooks`: `SocketsHttpHandler` without proxy, redirects, cookies or decompression, a checked-IP `ConnectCallback` that connects only to public addresses (the connect logic of `FederationMetadataHttpHandler` becomes a public `PublicAddressConnector` in Access.Federation, behaviour unchanged), `MaxResponseHeadersLength` 16 KB, HTTP/1.1 only (the connect callback does not cover HTTP/3), `Webhooks:TimeoutSeconds` (10); requests are sent with `ResponseHeadersRead` and the body is disposed unread. `User-Agent: 2S-Platform-Webhooks/1`. A telemetry initializer reduces the dependency telemetry of this client to the host, and logs name the host and the fingerprint only.

### 9. Event Grid

- `ChangeEvents:EventGrid:Endpoint` (a custom topic with the CloudEvents 1.0 input schema) and optional `ChangeEvents:EventGrid:Key`; without a key, `DefaultAzureCredential` with the managed identity (`AZURE_CLIENT_ID`), which needs **EventGrid Data Sender** on the topic. One topic receives every organization's events: it belongs to the operator.
- `EventGridChangeEventSink` (Api.Functions) maps each event to `Azure.Messaging.CloudEvent` with explicit `Id`, `Source`, `Type`, `Subject`, `Time`, the extension `sequence` and `data` as `BinaryData` serialized with the API's JSON options; no `Actor`. It sends pages with `EventGridPublisherClient.SendEventsAsync` (package `Azure.Messaging.EventGrid`), through a cursor `egc` per view in the log's partition and the same delivery function, retries and poison handling as webhooks; after the last attempt the page is logged as an error and skipped.
- Registered only when the endpoint is set. Bicep creates no topic (the runbook describes one).

### 10. Options (`ChangeEvents`)

| Setting | Default | Bounds |
|---|---|---|
| `Enabled` | `false` | |
| `RecordRetentionHours` | 168 | 24–720 |
| `EventRetentionHours` | 168 | 48–720 (above the delivery retries' 23 h) |
| `DefaultWatchWaitSeconds` | 25 | 0–`MaxWatchWaitSeconds` |
| `MaxWatchWaitSeconds` | 60 | 1–120 |
| `WatchPollIntervalMilliseconds` | 2000 | 1000–10,000 |
| `MaxEventsPerPage` | 100 | 1–500 |
| `MaxConcurrentWatchesPerProject` | 10 | 1–100 |
| `Webhooks:MaxPerProject` | 10 | 1–100 |
| `Webhooks:AllowPrivateNetworks` | `false` | |
| `Webhooks:TimeoutSeconds` | 10 | 1–30 |
| `Webhooks:MaxAttempts` | 9 | 1–9 |
| `Webhooks:DisableAfterFailedDeliveries` | 5 | 1–100 |
| `Webhooks:SecretGraceHours` | 24 | 0–168 |
| `Webhooks:MaxEventsPerDelivery` | 100 | 1–500 |
| `EventGrid:Endpoint`, `EventGrid:Key` | none | |

### 11. Errors

New codes in `ErrorCodes`: `ChangeEventsNotConfigured` (501), `InvalidResumeToken` (400), `ResumeTokenExpired` (410: a new `GoneException : StorytellerException` and its arm in `ErrorResponseMapping`), `InvalidEventType` (400), `TooManyWatches` (429 with `Retry-After`: a new `TooManyRequestsException`), `InvalidWebhookUrl` (400), `WebhookNotFound` (404), `WebhookLimitReached` (409), and the existing `ProtectionNotAllowed`/`ProtectionNotConfigured` where they fit.

### 12. Composition and deployment

- `Program.cs`: `AddChangeEvents`, the Cosmos registrations (recorder, log, endpoint and cursor store), `AddAzureStorageChangeEventDeliveries`, the webhook client, its telemetry initializer and the Event Grid sink.
- `local.settings.json`: `ChangeEvents:Enabled = false`, the function off, a `CosmosDbChanges` connection string of the local emulator and Gateway mode; `AppHost.cs` keeps the feature off by default and documents how to turn it on.
- Bicep: the `CosmosDbChanges__*` settings always; a parameter `changeEventsEnabled` (default `false`) that adds the data-plane role assignment of the API's identity on the database, `ChangeEvents__Enabled` and switches the function on. The containers come from DbCreator (the runbook's throughput-limit steps). The runbook gets a section "Change events" (containers, role, settings, Event Grid topic, cost).
- **Cost** with the feature on: each mutation batch writes one more small item; the trigger reads **every** write of `organizations` (the change feed cannot be filtered), including cache fills caused by reads and every configuration the invalidator patches; each record becomes a segment and moves the head; each delivery reads and writes a cursor. Expect the RU of a change to more than double; it shares the free tier's 1000 RU/s. A connected watcher keeps an instance busy for its whole wait.

### 13. Tests

- Backend.Core: the mapper (every record kind; no denied property in any event; one event serialized for watch, webhook and Event Grid gives the same JSON), the token, the types filter, the options' bounds, the processor with fakes (grouping, order, per-group failure and parking, idempotent re-run, signals per matching endpoint), the signature against the Standard Webhooks example, the delivery state machine with fakes (signal, retry, stale retry, 410, exhausted attempts, disabling, behind replica, expired history).
- Backend.CosmosDb (Testcontainers): one record per batch for each path of §2.5 and none for a no-op or with the feature off; the invalidator's records (one per chunk, the 99 limit across more than 100 descendants, cross-partition, template origin); annotation cascades produce configuration entries; records next to each kind change no listing; the log (gapless numbering under concurrent appends, idempotent re-append, expiry detection); the endpoint and cursor stores; the processor end to end on records read back from the container; the containers' layout.
- Api.Functions: the watch (check order, token errors, not-yet-visible token, 410, empty page at the deadline, the head monitor's single poller, the per-project cap, filters, scopes per kind, restricted machines, anonymous, `DEV_AUTH`, 501), the webhook operations (Administrator only, users only, step-up, `NoSecretReveal`, URL rules, limit, rotation, no URL or secret in responses), the delivery function (headers, both signatures in the grace, retry schedule, platform failures not counted, poison), the trigger (filters records, parks a failing group, rethrows mapped exceptions), Event Grid mapping, the HTTP client's settings, and the route, tenant, OpenAPI and actor tables.
- Access.Federation: the extracted connector keeps its tests.

### 14. Documentation

`docs/Platform/Storyteller/change-events.md` (the contract, the watch, webhook verification with a sample, Event Grid, limits, guarantees, cost and gaps); updates to `annotation-lifecycle.md` (items, containers), `inheritance.md` (invalidation records), `key-values.md` (records, import chunks, webhook secrets), `audit-operations.md` (batch shapes and cost), `access.md` and `authentication.md` (roles and scopes of the new operations), `error-reporting.md` (the new transaction names), the deployment runbook, and the road map of the site.

### 15. Known gaps (follow-ups)

- No event when a soft-deleted item's ttl expires (no write happens).
- `Inherited` is "may have changed", only for descendants with a stored or cached configuration; the context-to-unit-of-execution predicate over-matches.
- No events for templates, schemas, views and access (424-340), and none from DbCreator seeds.
- Records live `RecordRetentionHours`: a trigger off longer than that (the function disabled while writes record, a missing role) loses them; a parked group that keeps failing until its records expire is lost (both logged).
- The invalidator's 404 fallback and the large-configuration path write their record after the change (a failure there is repaired by the pending invalidation or reported).
- No SSE; long poll only. The watch suits a few consumers per view.
- Webhook secrets are outside the policy's in-use count and the re-wrap; no access-audit entries for endpoint changes and no delivery log yet (424-340).
- The SDKs gain the operations when they are next generated; watch clients for the configuration provider and the informers are 424-92 and 424-91.

## Phases

- **Phase A — change records at the source**: §1 (model), §2, §10 (options), the Cosmos tests.
- **Phase B — the containers, the trigger, the log and the watch**: §3, §4, §5, §6 (without signals), §7, §11, their tests.
- **Phase C — delivery, composition and documentation**: §6 (signals), §8, §9, §12, §14.

One review per phase in `docs/Platform/Storyteller/specs/reviews/`.
