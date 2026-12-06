# Phase B of Change Events and Watch

## Overview

Phase B of the spec [Change Events and Watch](../2026-12-06%20Change%20Events%20and%20Watch.md) (424-49) covers section 3 (the containers `events` and `leases`), section 4 (the change-feed trigger, the parking of failing groups and their replay), section 5 (the event log of each view), section 6 without the signals of the deliveries (the processor), section 7 (the watch endpoint), section 11 (the errors) and their tests of section 13. The records that Phase A writes now become numbered CloudEvents in a log per view, which `GET v1/{organization}/{project}/{view}/events` reads as a long poll. Everything is still off unless `ChangeEvents:Enabled` is set, and the trigger is also off by the host's disable setting (`AzureWebJobs.ProcessChangeRecords.Disabled`). Webhooks, Event Grid, the signals, Bicep and the topic documentation are Phase C. As an exception to the spec's phase split, `Api.Functions/src/Program.cs` already registers what the new functions need, because they cannot run without it. The phase was implemented in three parts (the backend, the API, a check against the spec); two reviews of the result were then fixed, and this file describes the result.

## What Was Done

### 3. The containers

- **`Backend.CosmosDb/src/CosmosConstants.cs`**: `EventsContainerName = "events"`, `LeasesContainerName = "leases"`.
- **`ContainerFactory`** and **`IContainerFactory`**:
  - `EnsureEventsContainerAsync` creates `events` with the hierarchical key `/Organization`, `/PartitionKey`, `DefaultTimeToLive = -1` and the indexing of `/*` without `/Events/*`, and applies those settings to an existing container.
  - `EnsureLeasesContainerAsync` creates `leases` keyed by `/id`, without a TTL.
  - Both are on the database's shared throughput. `CreateContainerIfNotExistsAsync` routes the two names to these methods.
  - `FindLayoutProblemsAsync` accepts both containers, refuses an `events` or a `leases` keyed otherwise, and still refuses `org.*`.
- **`ContainerRepositoryProvider.GetEventsContainer(organization)`** returns an `OrganizationContainer` over `events`; the provider's cache holds three entries per organization. `PartitionKeys.GetEvents(project, view)` gives `{project}.events.{view}`.
- **DbCreator**:
  - `CoreDbStructureBuilder.EnsureContainersAsync` (the base run, `2sInitDb`) creates both containers, whether change events are on or not. Switching them on later then needs no new container, which an account with a total throughput limit refuses.
  - **Deviation (review fix)**: the `seed` command calls the new `EnsureDataContainersAsync`, which ensures only `core` and `organizations` after the layout check. DbCreator writes no change events, and in production the throughput limit is lifted only for the base run, so `2sInitDb seed …` would otherwise fail against a database created before the change event containers existed.
- **Docs**: `annotation-lifecycle.md#containers` lists four containers and describes the log's items, the append rule and the resume token key. The container lists are updated in `data-sets.md` (which also says that `seed` ensures only the data containers), `Aspire.Host/local-development.md`, the cookbook and the runbook. The runbook and the cookbook also note that a database created before these containers gets them on the next base run, with the limit at `-1`.

### 4. The trigger, parking and replay

- **`Api.Functions/src/ChangeEvents/ChangeEventFunctions.ProcessChangeRecords`**:
  - The attribute is `[CosmosDBTrigger("42.Platform.2S", "organizations", Connection = "CosmosDbChanges", LeaseContainerName = "leases", LeaseContainerPrefix = "change-events.", CreateLeaseContainerIfNotExists = false, MaxItemsPerInvocation = 100, FeedPollDelay = 2000)]` over `IReadOnlyList<JsonElement>`, with `[ExponentialBackoffRetry(-1, "00:00:02", "00:01:00")]`. The retry count of -1 means a failing batch is retried forever rather than skipped, because skipping it would lose its records.
  - Its constants come from `CosmosConstants` and `ChangeEventNames`. The package `Microsoft.Azure.Functions.Worker.Extensions.CosmosDB` 4.16.1 is added to `Directory.Packages.props`.
  - While `ChangeEvents:Enabled` is false, the function drops the records it reads and logs one warning with their count.
- **`Backend.CosmosDb/src/ChangeEvents/ChangeRecordDocuments`** reads only the items with `RecordKind = "change"` and an id starting with `chg.`. It builds no model for any other item, including those of a view named `chg`.
  - **Review fix**: a record that cannot be read, for whatever reason (a null `Time` that the serializer reads into the required string, an invalid time, a property of the wrong type), is reported through `onUnreadable` and left out; only a cancellation passes. Before the fix, a `DateTimeOffset.Parse(null)` failed the whole invocation, and the retry policy read the same batch again forever, holding back the feed of its whole lease.
- **Parking**:
  - A group (organization, project and view) that fails its 3 tries in process is parked. One `ChangeRecordParkedMessage` `{Organization, PartitionKey, RecordIds, Attempt, ParkedAt}` is sent per partition of its records, with at most 500 ids per message.
  - The messages go to the queue `change-records-parked` (`Backend.AzureStorage/src/AzureQueueChangeRecordParking`, registered by `AddAzureStorageChangeEvents`, which opens its own connection on `AzureWebJobsStorage`). The queue is created on first use, and messages are Base64 JSON, sent with a visibility delay.
  - A record without a partition key cannot be read back, so it is logged as lost rather than failing the batch. The invocation throws only when parking fails, and then only after every group was tried.
- **Replay** (**deviation, review fix**). The spec has the replay process the records "with the queue's retries". `host.json` applies `maxDequeueCount` 3 with no visibility timeout, so a group would have been poisoned within seconds of an outage that lasted about a minute. Instead:
  - **`Backend.Core/src/ChangeEvents/ChangeRecordReplayer`** reads the records back (`IChangeRecordReader`, one ReadMany) and processes them.
  - The records of the views that fail again are parked again, later each time (`ChangeRecordParkedMessage.ReplayDelays`: 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, then 6 h until the records expire). This also applies to a read that fails. The current message is then completed.
  - The trigger's own parking already waits the first 30 s.
  - The replayer throws, so that the queue retries and then poisons the message, in only two cases:
    - parking again fails;
    - the next try would come after every record expired. Each record expires `RecordRetentionHours` after its `Time`; without a successful read, the bound is `ParkedAt` plus that retention.
  - Ids whose records are gone, or cannot be read (**review fix** in `CosmosChangeRecordReader`, per item), are logged as lost, and the rest is replayed.
  - `ReplayChangeRecords` drops a message that does not parse (a retry cannot fix it), and wraps a `StorytellerException` in `ChangeEventProcessingException`.
  - `AbandonChangeRecords` on `change-records-parked-poison` logs the ids and the message itself, so it can be put back on the queue by hand.
- **Wrapping**: `ChangeEventProcessingException` is deliberately not a `StorytellerException`, because `ExceptionHandlingMiddleware` completes a non-HTTP invocation that failed with a mapped exception.
- **`local.settings.json`**: `CosmosDbChanges` holds the emulator's connection string; `AzureFunctionsJobHost__extensions__cosmosDB__connectionMode` is `Gateway`; `ChangeEvents:Enabled` is `false`; `AzureWebJobs.ProcessChangeRecords.Disabled` is `"true"`.

### 5. The event log

**`Backend.Core/src/ChangeEvents/IChangeEventLog`** and **`Backend.CosmosDb/src/ChangeEvents/CosmosChangeEventLog`** hold one log per view in the partition `{project}.events.{view}` of `events`.

- **Items**:
  - The head is `ChangeEventHeadEntity`: id `evh`, `RecordKind = "event-head"`, `Project`, `View`, `LastSequence`, no ttl.
  - A segment is `ChangeEventSegmentEntity`: id `evs.{record guid}`, `RecordKind = "event-segment"`, `RecordId`, `FirstSequence`, `LastSequence`, `Events` with their `sequence`, and a ttl of `EventRetentionHours`, clamped to its bounds.
  - Sequences are written in 20 digits (`ChangeEventSequence`).
- **Append**, as the spec describes:
  1. A ReadMany of the segment ids keeps the numbers of records appended before.
  2. The remaining segments are packed into batches of at most 99 segments and about 1.5 MB, with a `Replace(head, IfMatch)` (or a `Create` of a missing head).
  3. The failing operation is the first result that is not 424:
     - A 409 on a segment leads to a ReadMany of every pending record and a new read of the head.
     - A 412 or 409 on the head leads to a new read of the head.
     - There are at most 32 conflicts, each followed by a jittered pause.
     - Any other status throws.
  - A record without entries gets no segment, and a record listed twice in one call is appended once. A record of another view is refused (`ArgumentException`).
- **Read**:
  - `ReadAsync(after, limit, consistencyToken)` queries the segments first, ordered by `LastSequence`, in the caller's session. It reads the head only when nothing comes back.
  - A head at or below `after` gives an empty page that is not expired; this is also the "not visible yet" case.
  - Otherwise the read queries again in the session of the head read before it reports the history as expired. A first segment that starts above `after + 1` is also expired.
  - An expired page carries `OldestAvailableSequence`.
  - A gap between two returned segments ends the page.
- **Deviations**:
  - **The log maps the records itself.** `AppendAsync` takes `ChangeRecord`s and maps them with the injected `ChangeEventMapper`, so a segment's id and its events cannot disagree. The processor groups the records, appends them and signals.
  - **The query runs before the head is read**, not after, so a read that finds events costs no head read.
  - **`ReadRangeAsync(after, through, limit)`** is added for the deliveries of Phase C. When the whole range is gone, a second query finds the oldest retained event above `through`. `MaxReadLimit` is 1,000.
- **Query pages (review fix)**:
  - Before the fix, a read asked for pages of 25 segments with `TOP limit`, so 100 events among invalidation segments of 99 loaded about 2,475 events.
  - Each query page now starts after the `LastSequence` of the previous one (keyset; the segments never overlap). The first page takes `FirstQueryPageSize` (4) segments. Each later page takes as many segments as the missing events need at the average events per segment seen so far, between 1 and 25 (`NextQueryPageSize`).
  - This also makes paging independent of how an emulator pages `ORDER BY`. The internal counter `LoadedSegments` lets the tests check the cost.
- **A missing container (review fix)**:
  - A point read answers 404 with substatus 1003 when the container or database does not exist. A query or a ReadMany answers any 404 for it, except 1002, which only means the read's session is not available yet.
  - In these cases the log throws `FeatureNotConfiguredException(ChangeEventsNotConfigured)` with a hint to run DbCreator, so the watch answers 501. Before the fix it showed an empty log at sequence 0, and the next resumed read failed with a 500.
  - A head read answers "no head yet" only for a 404 with substatus 0.

### 6. The processor (without the signals)

- **`ChangeRecordProcessor`**:
  - Groups the records by organization, project and view, keeping their order.
  - Appends each group with 3 tries in process. The pause before a retry (`RetryDelay`, internal) is 250 ms, then twice that.
  - A cancellation is neither retried nor parked.
  - `ProcessAsync` (the trigger) parks the groups that keep failing, with the first replay delay.
  - `ReplayAsync` returns them as `Failed`, neither parked nor thrown, so the replayer decides when they are tried again.
  - Signals are sent after every successful append, also when the segments existed already.
- **Records that can never be appended (review fix)**: a record without its organization, project, view or changes is logged as an error and left out, as before. So is a record with an entry that is null, has no key or operation, or is of an unknown kind. Before the fix, such an entry failed the mapper inside the append and took the valid records of its view into parking with it.
- **The extension point**: `IChangeEventSignals` with `ChangeEventAppendedGroup` (the records, the ranges and the head). Its default is `NoChangeEventSignals`, registered with `TryAddSingleton`, so Phase C registers its own implementation.
- **`AddChangeEvents`** registers the following with `TryAddSingleton`:
  - the mapper, the no-op signals, the processor, the replayer, the watcher;
  - an `InMemoryChangeEventTokenKeyStore` for a host without a store;
  - the `ChangeEventResumeTokenProtector`.
- **`AddCosmosDbAnnotations`** registers the log, the record reader and `CosmosChangeEventTokenKeyStore`, the last with `AddSingleton`, so it wins in either order of registration.

### 7. The watch endpoint

- **`Api.Functions/src/V1/ChangeEventsHttp.WatchChangeEvents`**: GET `v1/{organization}/{project}/{view}/events`, operation `WatchChangeEvents`, tag `Events`, with the parameters `resumeToken`, `types` and `wait`. Its route, ids, tag and descriptions are in `Definitions.cs`.
- **Order of the checks**:
  1. The access, before any service is touched. `types` is parsed first without a service, because the kinds a machine asks for decide its scopes; a value that does not parse is checked with the default kinds.
  2. 501 `ChangeEventsNotConfigured`.
  3. 400 `InvalidEventType`.
  4. 400 `InvalidResumeToken`.
  5. 400 `InvalidQuery` for `wait`, which is capped at `MaxWatchWaitSeconds` rather than refused.
- **Authorization**:
  - `HttpRequestDataExtensions.CheckAccessToProjectEventsAsync` takes the kinds and returns `(Restriction, Kinds)`.
  - A user needs Reader and watches every kind by default.
  - A machine needs the read scope of every kind it asks for, stored and carried (`Security/ChangeEventScopes`: `Annotation.Read` for `annotation`, `Configuration.Read` for `configuration` and `keyvalue`). Without `types`, it needs one of the two scopes and watches the kinds it may read.
  - A machine restricted to an annotation that asks for `keyvalue` gets 403 `AnnotationRestricted` (`MachineAnnotationRestriction.EnsureUnrestricted(reason)`). Otherwise it sees only the events of its annotation and the annotation's descendants.
- **`Backend.Core/src/ChangeEvents/ChangeEventWatcher`** reads one page and never waits:
  - It reads log pages of `MaxEventsPerPage`, keeps the events of the caller's types that it may see, and moves the position over every event it considered.
  - It looks through at most `MaxScannedPages` (10) full pages that the filters leave empty.
  - A position above the head is an empty read ("not visible yet"). An expired page is 410 `ResumeTokenExpired` (`GoneException`).
- **Waiting**:
  - Without a token, the watch starts at the head.
  - `ChangeEventHeadMonitor` (`Api.Functions/src/ChangeEvents`) runs one poller per watched view and instance, which reads the head every `WatchPollIntervalMilliseconds` and wakes the view's waiters. Each poll carries a number, so a woken waiter cannot spin. The read after a wake uses the poll's consistency token, and the poller stops with the view's last waiter.
  - The deadline is a `CancellationTokenSource(remaining, TimeProvider)`. It is linked with the invocation's token and `HttpContext.RequestAborted`, so a client that goes away gets the position it reached without an error.
  - `ChangeEventWatchSlots` caps waiting watches at `MaxConcurrentWatchesPerProject` per project and instance. Above the cap a watch gets 429 `TooManyWatches` (`TooManyRequestsException`) with `Retry-After` set to the request's wait.
- **Deviation (review fix): sealed resume tokens**.
  - The spec's token, base64url of `v1|org|project|view|sequence`, showed its sequence. The token moves over the events a caller's filters leave out, so a restricted machine polling with `wait=0` could count the other changes of the view and time them. That contradicts section 7: "the timing of other changes does not leak".
  - `ChangeEventResumeTokenProtector` seals the plain token (still `ChangeEventResumeToken.Format`, padded to 32 bytes) with AES-GCM, under a 32-byte key shared by every instance, with a random nonce. Two tokens of one position therefore differ, all tokens of a view have one length, and a token cannot be made or changed by hand.
  - The key is the item `rtk.1` in partition `change-events` of `core` (`CosmosChangeEventTokenKeyStore`, `ChangeEventTokenKeyEntity`). The first watch that needs it creates it, a create conflict makes the loser read the winner's key, and an instance loads it once. A plain token, a changed token, or a token sealed under another key is 400 `InvalidResumeToken`.
  - What still leaks: the `sequence` of the events a restricted machine does see, which shows how many other events lie between two of them. It does not show when those changed.
- **Deviation (review fix): a watch that scans**. A read that returns no events but `HasMore` used to read again at once until the deadline, without a slot. It now waits for the next poll like any waiting watch and holds a slot. A request therefore reads at most once per poll interval and counts against the cap, and it still answers early only with events.
- **Deviation (review fix): a watch without a token above the cap** gets 200 with an empty page and its first token, at the head it read, instead of 429. Its next request resumes from that token and competes for a slot without losing the changes in between. A watch with a token still gets 429 and comes back with its token.
- **Composition**: `Program.cs` calls `AddChangeEvents` and `AddAzureStorageChangeEvents`, and registers `ChangeEventHeadMonitor` and `ChangeEventWatchSlots` as singletons.

### 11. Errors

- **New codes in `ErrorCodes`**: `ChangeEventsNotConfigured`, `InvalidResumeToken`, `InvalidEventType`, `ResumeTokenExpired`, `TooManyWatches`, and the webhook codes `InvalidWebhookUrl`, `WebhookNotFound` and `WebhookLimitReached`. Nothing uses the webhook codes until Phase C; they will be raised through the existing `InvalidInputException`, `NotFoundException` and `ConflictException`.
- **New exceptions**: `GoneException` (410) and `TooManyRequestsException` (429, with `RetryAfter`), with their arms in `ErrorResponseMapping`. `ExceptionHandlingMiddleware` sends `Retry-After` for 429 as it does for 503.
- **501**: also for a log whose container does not exist (section 5). The description `ResponseNotImplementedChangeEvents` says so.

### 13. Tests

- **Backend.Core/test/ChangeEvents** (1,950 tests in the project, all passing):
  - **The processor**: grouping and order, the tries, parking per partition with its first delay and `ParkedAt`, the failure to park, a re-run, a failed signal, `ReplayAsync` returning `Failed`, and the incomplete records and entries.
  - **`ChangeRecordReplayerTests`**:
    - the records read back, and the ids that are gone;
    - parking again with the schedule, until the records expire (about 30 tries over 168 hours);
    - only the failed views parked again;
    - a failed read;
    - the give-up bound without a read;
    - a failure to park again.
  - **The parked message**: its round trip with `Attempt` and `ParkedAt`, the delays, and the messages refused.
  - **The resume token**, and **`ChangeEventResumeTokenProtectorTests`**: the round trip, nothing of the position shown, plain, changed and foreign tokens refused, and the key shared by instances and settled by a create conflict.
  - **The watcher** over `FakeChangeEventLog`, and the registrations of `AddChangeEvents` with validation on build.
- **Backend.CosmosDb/test**, on the emulator unless marked otherwise:
  - **`ChangeEventLogTests`**:
    - gapless numbering, also under concurrent appends;
    - idempotent re-appends, batches of 99, batches split by size;
    - limits, `ReadRangeAsync`, expiry and its "not visible yet" counterpart, and isolation by organization and view;
    - **new**: the segments a read loads (4 for 100 events among segments of 99, at most 12 for the next 1,000), query pages in order over segments of one event, and the 501 of a missing container.
  - **`ChangeEventPipelineTests`**: records written by the services, read back by `CosmosChangeRecordReader`, processed and read from the logs.
  - **`ChangeEventTokenKeyStoreTests`** (new): the key stored once and shared.
  - **`ChangeRecordDocumentsTests`**, which needs no emulator: **new**, the records with a broken property.
  - **`ContainerFactoryLayoutTests`**, which needs no emulator.
  - **Layout and entities**: `OrganizationsContainerStructureTests` (four containers and their settings), `ContainerRepositoryProviderTests`, and `EntityOrganizationTests`, which now counts `ChangeEventTokenKeyEntity` among the items of `core`.
- **Api.Functions/test**:
  - **`ChangeEventsHttpTests`**:
    - the order of the checks, the tokens, the long poll, the cap, the types, the scopes, the restrictions and anonymous callers;
    - **new**: sealed tokens (a plain or foreign token is 400; a restricted machine cannot tell its tokens apart), the link to `RequestAborted` through an `HttpContext` (the slot and the monitor freed), a scanning watch that reads once per poll and holds a slot, and the first token of a watch without one above the cap.
  - **`ChangeEventFunctionsTests`**:
    - the trigger's filter, a record without its time, parking, the failure to park, and the attributes;
    - the replay: a replay that fails parked again with its delay, a failure to park again wrapped, and records that expire before the next try failing;
    - the poison log.
  - **`ChangeEventHeadMonitorTests`**.
  - **Rows for the new route and functions** in `TenantRoutes` (the watch with `ControlStatus = 501`), `OpenApiExportTests`, `RouteDispatchTests`, `RouteTableTests`, `FunctionTransactionNamesTests` (`cosmosdb ProcessChangeRecords`, `queue ReplayChangeRecords`) and `ErrorResponseMappingTests` (also that `Retry-After` is sent for 429).
- **DbCreator/test**: the base run creates the change event containers, and the `seed` command does not.
- **Results at the end of the phase**:

  | Suite | Result |
  |---|---|
  | Backend.Core/test | 1,950 of 1,950 |
  | Api.Functions/test, Debug | 4,396 of 4,396 |
  | Api.Functions/test, Release | 4,395, plus 1 skip that was there before |
  | DbCreator/test | 220 of 220 |
  | Mcp/test | 809 of 809 |
  | DbCreator/testint (vNext, its own container and vault) | 35 of 35 |
  | Backend.CosmosDb/test, chunks after the review fixes | 29, 123 and 52 tests passed (once the new core entity was listed), plus 14 without an emulator |

  The run of the whole Backend.CosmosDb suite before the review fixes passed 1,074 of 1,080 tests, and the 6 others are the `Emulator=Classic` tests that skip on vNext. The classic emulator was not run, because its containers were in use by other sessions.

## Open for Phase C

- **Do not deploy this branch to Azure before the Bicep of Phase C.** One review proposed adding the minimal slice of section 12 to `functions.bicep` now; it was left out because Bicep belongs to Phase C. Until then:
  - The Function App has no `CosmosDbChanges__accountEndpoint`, `__credential` or `__clientId`.
  - It has no `AzureWebJobs.ProcessChangeRecords.Disabled=true`.
  - The database may have no `leases` container.
  - So the host would log listener errors for the trigger on every start.
  - Also still to check: that Flex Consumption honours the retry policy and the disable setting (the documented `AzureWebJobs.<name>.Disabled` form also works on Linux for names without hyphens).
- **Aspire**: `AppHost.cs` sets no `CosmosDbChanges`, so the value from `local.settings.json` (port 8081) applies. This is harmless while the function is off.
- **Signals and deliveries**: implement `IChangeEventSignals`, then webhooks, cursors, the delivery queue and Event Grid. `ReadRangeAsync` is ready for the deliveries.
- **Reserved name**: add `events` to `NameRules.ReservedProjectAndViewNames` (section 8.3). Today a view named `events` reaches the watch.
- **Docs** (section 14):
  - `change-events.md`, which should cover:
    - the sealed tokens and the leak that remains through the `sequence` of visible events;
    - the key `rtk.1`, which instances load once, so deleting it takes full effect as they restart;
    - the replay schedule and the poison queue's message for a replay by hand;
    - the 501 of a missing container.
  - The new transaction names in `error-reporting.md`, the watch in `access.md` and `authentication.md`, and the runbook's "Change events".
  - `CLAUDE.md` still names two containers; the user should update it.
- **SDKs**: the generated SDKs gain `WatchChangeEvents` when they are next regenerated.
- **Verification gaps**:
  - The classic emulator was not run.
  - The 404 substatuses of a missing container were seen on vNext only (1003 for a point read, 0 for a query), and the code relies on the documented 1003 for point reads in Azure.
  - `AzureQueueChangeRecordParking`, and its visibility delay, have no test, because Backend.AzureStorage has no test project.
