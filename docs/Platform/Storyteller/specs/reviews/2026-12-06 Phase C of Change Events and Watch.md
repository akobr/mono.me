# Phase C of Change Events and Watch

## Overview

Phase C of the spec [Change Events and Watch](../2026-12-06%20Change%20Events%20and%20Watch.md) (424-49) covers section 6's signals of the deliveries, section 8 (webhooks: the stored endpoint, its protection, the API, the deliveries with cursors and the HTTP client), section 9 (Event Grid), section 12 (composition, local settings, Aspire, Bicep and cost), section 14 (documentation) and their tests of section 13. The events that Phase B appends to each view's log now also go, in order and at least once, to the webhooks of a project (signed as Standard Webhooks) and to one Event Grid topic of the deployment, through a cursor per sink and view and the queue `change-event-deliveries`. Everything is still off unless `ChangeEvents:Enabled` is set; in production `parameters/prod.bicepparam` keeps it off. The phase was implemented in four parts (the endpoints and their API, the deliveries and Event Grid, the deployment and the documentation, a check against the spec); two reviews of the result were then fixed, and this file describes the result. The section 15 gaps of the spec were not built.

## What Was Done

### 6. The signals

- **`Backend.Core/src/ChangeEvents/ChangeEventDeliverySignals`** implements Phase B's `IChangeEventSignals`. After each append of a view's group it sends one message per enabled webhook of the project that takes the view, and one for Event Grid when `ChangeEvents:EventGrid:Endpoint` is set.
  - The webhooks are listed from the store each time (`IWebhookEndpointStore.ListAsync`, a query of the project's partition, no cache): the trigger runs on its own instances, and a changed webhook must reach it at once.
  - A signal names the view, the group's first sequence (`From`) and the head after the append (`Through`), never an event. A group processed again signals again; a duplicate signal costs a cursor read.
  - A failure to send fails the group, which the processor tries again and then parks (Phase B).
- **Deviation (review fix): a webhook with `Types` is signalled for every group of its views**, also one with none of its types; its delivery only moves its cursor over them. The spec sent a signal only for a group with a matching type. Then a filtered webhook's cursor rested until its next matching event, which read the whole history in between: hundreds of chained pages of passed events on a busy view, or, once that history had expired, a failed delivery and a `LastFailure` for events the webhook never wanted (with `DisableAfterFailedDeliveries = 1`, a healthy webhook disabled). The cost is one queue message and one delivery per group and filtered webhook.
- **`ChangeEventsEntryPoint.AddChangeEventDeliveries()`** removes the no-op signals and adds these, with the deliverer; it works in either order with `AddChangeEvents`.

### 8. Webhooks

#### 8.1 The endpoint

- **API models** (`Abstractions.Annotations/src/Model/ChangeEvents/`): `Webhook` (no URL and no secret: `Endpoint` shows `https://{host}/…`, `Fingerprint` the first 16 hex digits of the URL's SHA-256), `WebhookWithSecret` (the create and rotate answers only), `WebhookCreate` (`Url` required), `WebhookUpdate` (a missing `Url` keeps it), `WebhookFailure` (`At`, `Status?`, `Message`).
- **Stored model** `Backend.Core/src/ChangeEvents/WebhookEndpoint` with `Covers(view)` and `GetTypeFilter()`, and `Backend.CosmosDb/src/Entities/ChangeEvents/WebhookEndpointEntity`: id `whk.{id}`, `RecordKind = "webhook"`, partition `{project}.webhooks` of `events` (`PartitionKeys.GetWebhooks`).
- **`CosmosWebhookEndpointStore`**: list (oldest first), count, get, create, `TryReplaceAsync` with the ETag of the read (null on 412 or 404), delete.
- **Deviations: fields beyond the spec**:
  - `UrlVersion` (the version of the URL's protection identity, one more per new URL), `Endpoint` (the shown form, so a local `http` URL or a port shows right), `WebhookId`, and `PreviousSecret.Version`; the API model adds `PreviousSecretValidUntil`.
  - **Review fixes:** `Generation` (one more each time the webhook is enabled again or gets a new URL, see 8.4) and `PausedUntil` (the pause after a timeout, see 8.4). Neither is in the API model.
- **Missing container**: probing the vNext emulator showed that a point operation answers 404 with substatus 1003 and a batch or query throws 404 with substatus 0 when `events` does not exist. `EventsContainerResponses` (moved out of the log, which now uses it too) turns both into `501 ChangeEventsNotConfigured`.

#### 8.2 Protection

- **`WebhookSecrets`**: `whsec_` and the base64 of 32 random bytes, and `TryGetKey`.
- **`WebhookService`**: the secret and the URL are protected through `IValueProtector` under `(organization, project, "$webhooks", "$webhook.{id}.secret" | ".url", version)`.
  - The level is the project's default secret level when it is Standard, Hsm or Byok and allowed, else the first allowed of those; none allowed is `409 ProtectionNotAllowed` with the service's own message (the key/value factory needs a level).
  - `Protection` is the level of the current secret; the URL keeps the level it got, which can differ after a policy change. A URL with the same fingerprint is not protected again.
  - The first Standard wrap records the project's Standard key (`RecordStandardKeyAsync`, a failure only logs). The wraps count in the project's `kms.*` usage through `EnvelopeValueProtector`, whose per-instance cache (10 minutes for Standard, 5 for Hsm and Byok) also serves the deliveries' unwraps.
  - `GetUrlAsync` and `GetSigningKeysAsync` (the current key first, the previous one while its grace lasts) are for the deliveries only.

#### 8.3 The API

- **`Api.Functions/src/V1/WebhooksHttp`**: `ListWebhooks`, `CreateWebhook` (201, `no-store`), `GetWebhook`, `UpdateWebhook`, `RotateWebhookSecret` (200, `no-store`) and `DeleteWebhook` (204), on `v1/{organization}/{project}/events/webhooks[/{id}[/secret]]`; routes, ids and descriptions in `Definitions.cs`; all six user-only and Administrator in `OperationAccess`, create, update, rotate and delete with step-up; `RequestBodyLimits.Webhook` 64 KiB.
- **The order of the checks**: Administrator and users only (403; a machine gets the key/value message), then 501, then the body (400, 413), then `NoSecretReveal` on create and rotate (403 `ActorRestricted`), then a webhook that does not exist (404, one more point read), then the step-up (401). `ReadOnly` actors are refused every write by the middleware, by method.
- **Rules** (`WebhookRules`): the URL by `FederationValidation.ValidateMetadataUrl` with the query allowed and at most 2,048 characters (`Webhooks:AllowPrivateNetworks` lifts `https`, the port and the DNS host), a description of at most 256 characters, at most 100 views (valid names) and 20 types (as the watch takes them). **Deviation:** a new error code **`InvalidWebhook`** (400) for a body that is not a webhook, a description too long, too many views or types; an invalid view name is `InvalidName` and an unknown type `InvalidEventType`. `events` joins the reserved project and view names (also in the admin UI's copy, `names.schema.ts`).
- **Limit**: `Webhooks:MaxPerProject` (10), counted from the store, so instances that create at once pass it by one or two at most (`409 WebhookLimitReached`).
- **Writes against deliveries**: an update or rotation re-reads and reapplies up to 3 times when a delivery moved the ETag, then answers `409 Conflict`; an update that changes nothing writes nothing.
- **Review fixes in `UpdateAsync`**:
  - Enabling a disabled webhook clears `FailedDeliveries` and `DisabledReason` (as before), and a new URL clears `FailedDeliveries` too: they were the old receiver's. Either raises `Generation` and ends the pause, so the pages that failed are tried again at once (8.4).
  - The cursors of the views the webhook no longer takes, or newly takes (a stale cursor from before), are deleted after the replace (`IChangeEventCursorStore.DeleteWebhookCursorsAsync` with a view predicate, new). Before the fix, a view taken out and back in resumed from its old cursor and sent the events of the time it was excluded, or, past the retention, a false "expired" failure. `WebhookService` therefore takes the cursor store as its second constructor parameter.
- **Delete** removes the webhook first, then sweeps its cursors in the session of the delete. A webhook cursor is written in one batch with a `ReadItem` of its webhook, so no cursor outlives its webhook.

#### 8.4 Deliveries with cursors

- **Cursor** `ChangeEventCursor` (`DeliveredThrough`, `Attempt`, `RetryAt`, and from the review fixes `StartedAfter` and `RetryGeneration`), stored as `ChangeEventCursorEntity`: `whc.{id}.{view}` in `{project}.webhooks` for a webhook, `egc` in the view's log partition for Event Grid (the log's queries filter on `RecordKind`, tested). `CosmosChangeEventCursorStore.TrySaveAsync` creates or replaces with the ETag and returns null on 409, 412 or 404.
- **Queue**: `ChangeEventNames.DeliveryQueue` (`change-event-deliveries`, and `-poison`), `IChangeEventDeliveryQueue`, `Backend.AzureStorage/src/AzureQueueChangeEventDeliveryQueue` (the pattern of the parking queue: created on first use, a visibility delay of at most 7 days), `AddAzureStorageChangeEventDeliveries`.
- **Message** `ChangeEventDeliveryMessage` (Newtonsoft JSON, `TryParse` refuses a message that is not valid): the spec's fields and **(deviation)** `From` (the first sequence a signal names, where a new cursor starts, so a new webhook does not get the whole retained history), `Behind` (re-sends after a replica behind, at most 12, 5 s apart) and `Recovered`.
- **`ChangeEventDeliverer`**, step by step as section 8.4, with these decisions:
  - **The cursor is stored before anything is read or sent (review fix).** The first signal that reaches a sink creates it at `From - 1` (`StartedAfter`). A signal that names events before `StartedAfter` lowers the cursor (`DeliveredThrough` and `StartedAfter` to its `From - 1`), so they are delivered and some later events once more. Before the fix, a missing cursor started at whichever signal ran first and was written only after the POST: a first signal that met a replica behind, or whose POST failed and whose create then met another worker's (409, superseded), found the cursor past its events and ended `UpToDate`, losing them silently. Persisting first also keeps the page of a `410` on a first delivery (review fix; `GoneAsync` wrote no cursor that did not exist).
  - **Retries start over when the receiver may have changed (review fix).** A cursor's retry carries the webhook's `Generation` (`RetryGeneration`); when the webhook was enabled again or got a new URL since, the page's attempts start over at once and a retry of the old schedule runs as a signal (that still reads the head). Before the fix, signals after re-enabling (or after fixing the URL) were dropped as `RetryPending` until the old `RetryAt`, up to 12 hours, and the stale attempt count carried on.
  - **The retry is queued before the cursor is written (review fix, deviation from part 2's cursor-first order).** A failure between the two then leaves a retry that ends stale, never a cursor waiting for a retry nobody sent. Of two workers that failed the same page, the one whose write lost re-sends its message as a signal (`Superseded`), and its retry ends stale or delivers the page once more.
  - **A stale retry whose page is over hands on the head (review fix):** when the cursor has no attempt left, it reads the head and signals what waits, as the signals that came while it waited were dropped. Retries and recovered messages that are up to date do the same. With the two fixes above, the "liveness gap" of part 2 (a queue send failing right after a cursor write) is closed.
  - **A webhook whose receiver timed out is paused (review fix)** for `ChangeEventDeliverer.PauseAfterTimeout` (20 s, shorter than the first retry): its other pages (other views, older retries) are not sent meanwhile and count as failed attempts on their own schedule, keeping the real timeout as `LastFailure` and not extending the pause; a delivered page ends it, and so do enabling and a new URL. The deliveries of every project share one queue that runs one message at a time per instance, so a receiver that drops connections would otherwise hold a worker per view for the whole timeout.
  - A delivered retry or recovered message reads the head (one point read), as signals that arrived while it waited were dropped.
  - Platform failures (Cosmos DB, the vault, the queue, the unwraps) throw; the endpoint's state is changed only after the cursor write, re-read and reapplied up to 3 times, never touching `Modified`. A delivered page clears `FailedDeliveries` (and the pause) and keeps `LastFailure` as history; expired history counts as a failed delivery and can disable the webhook.
  - `PrepareForDelivery` drops `ViaClient` always and the actor unless `IncludeActor` (Event Grid never).
- **Signatures** (`WebhookSignatures`): `webhook-id` = `msg_{webhook}_{view}_{first}_{last}`, `webhook-timestamp`, `webhook-signature` = `v1,` + base64 HMAC-SHA256 over `{id}.{timestamp}.{body}`, the current and the previous key separated by a space. The body is serialized with `ChangeEventDeliveryJson` (the API's options).
- **Functions** (`Api.Functions/src/ChangeEvents/ChangeEventDeliveryFunctions`, **deviation**: a class of their own, so `ChangeEventFunctions` keeps its constructor): `DeliverChangeEvents` runs the deliverer and wraps a `StorytellerException` (the middleware would complete the message); an invalid message is logged and dropped; while `ChangeEvents:Enabled` is false a message is dropped. `RecoverChangeEventDeliveries` on the poison queue re-sends the message (same `Attempt`, `Recovered`) after `RecoveryDelay` (1 h); a recovered message poisoned again is logged as an error with the message and dropped.

#### 8.5 The HTTP client

- **`Access.Federation/src/PublicAddressConnector`** (the connect logic of `FederationMetadataHttpHandler`, behaviour unchanged, with an internal overload taking the filter for tests) and **`PublicAddressRefusedException`** (an `HttpRequestException` with the old message).
- **`ChangeEventWebhookClient.CreateHandler`**: no proxy, redirect, cookie or decompression, the checked connect unless `AllowPrivateNetworks`, `MaxResponseHeadersLength` 16 KB, a drain of at most 16 KB; HTTP/1.1 is set per request.
  - **Review fixes:** `ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator()` (the request is still traced but sends no `traceparent`, `tracestate` or `baggage`), and `ConnectTimeout` at most `MaxConnectSeconds` (5) within `TimeoutSeconds`.
- **`HttpWebhookSender`**: one POST with `ResponseHeadersRead`, a deadline of `TimeoutSeconds` on the injected `TimeProvider` (the client's own timeout is infinite), the body disposed unread; 2xx delivered, 410 gone, other answers and failures on the way failed, no answer in time timed out, a refused address refused; its messages name the host only. **Review fix:** the rules of the URL are checked again before each POST (`WebhookRules.FindUrlProblem`), so a URL stored while `AllowPrivateNetworks` was on (`http`, another port, an address) is refused once it is off.
- **`AddChangeEventDeliveryChannels`**: the named client (its client factory's loggers removed, as they log the request URI), the sender, `ChangeEventWebhookTelemetryInitializer` (finds the marked requests through `DependencyTelemetry.TryGetHttpRequestOperationDetail` and keeps `POST host`, `scheme://host` and the host), the Event Grid sink when configured, and `AddChangeEventDeliveries`. **Review fix:** `ConfigureTelemetryModule<DependencyTrackingTelemetryModule>` sets `SetComponentCorrelationHttpHeaders = false`, so Application Insights adds `Request-Context` (the platform's application id) and `Request-Id` to no outgoing request of the API; none of its calls goes to another application of the resource.

### 9. Event Grid

- **`EventGridChangeEventSink`** (`Azure.Messaging.EventGrid` 5.0.0 in `Directory.Packages.props`): each event as a `CloudEvent` with explicit `Id`, `Source`, `Type`, `Subject`, `Time`, the extension `sequence`, and `data` as `BinaryData` of the API's JSON without the actor (dropped by the deliverer and again here); `EventGridPublisherClient.SendEventsAsync` with the key or `DefaultAzureCredential` with `AZURE_CLIENT_ID`. Registered only with an endpoint; without a sink an Event Grid message is dropped with a warning.
- The cursor `egc`, the queue, the function, the page size and the retries are the webhooks'. **Deviations:** Event Grid uses `Webhooks:MaxAttempts` and `Webhooks:MaxEventsPerDelivery` (the spec has no settings of its own); every failure, a `Gone` too, is a failed attempt, and after the last one the page is logged as an error and skipped.
- **Review fix:** `ChangeEventGridOptions.IsValidEndpoint` requires `https` (or `http` on a loopback host, for an emulator), checked at start: the topic's key (`aeg-sas-key`) and every organization's events would otherwise go in clear. The options accepted any `http` endpoint before.

### 12. Composition and deployment

- **`Program.cs`** adds `AddAzureStorageChangeEventDeliveries` and `AddChangeEventDeliveryChannels`; the Cosmos registrations (endpoint and cursor stores) come from `AddCosmosDbAnnotations`.
- **`local.settings.json`** is unchanged: the feature off, the trigger disabled, `CosmosDbChanges` and Gateway mode. **Aspire** (`AppHost.cs`): with `ChangeEvents:Enabled=true` in the host's configuration, `api-functions` gets the feature, the trigger switched on, `CosmosDbChanges` of the host's emulator and `AllowPrivateNetworks`, under the names `local.settings.json` uses (the Functions host keeps a variable that is already set). Off by default.
- **Bicep**:
  - `modules/functions.bicep` always writes `CosmosDbChanges__accountEndpoint`, `__credential = managedidentity` and `__clientId`, and writes `ChangeEvents__Enabled`, `AzureWebJobs.ProcessChangeRecords.Disabled` and, when set, `ChangeEvents__EventGrid__Endpoint`.
  - **Deviation:** the data-plane role (Cosmos DB Built-in Data Contributor on `dbs/42.Platform.2S`) is in a module of its own, `modules/change-events.bicep`, leaving the free-tier account module untouched; `functions` depends on it. `changeEventsEventGridEndpoint` (optional, refused unless `https://`) was added; the template creates no topic.
  - **Deviation (review fix): two switches, turned on in two runs.** `changeEventsTriggerEnabled` switches the trigger on and grants the role; `changeEventsEnabled` sets `ChangeEvents__Enabled` and is refused (`fail()`) without the trigger. The spec's single parameter granted the role and switched the recorder on in one run: the listener fails with `403` until the role applies (minutes), and a listener that starts for the first time reads the change feed from that moment (no `StartFromBeginning` or `StartFromTime`), so every record written in between was never read. The runbook now switches the trigger on, waits for its leases (`change-events.` items in `leases`), then switches the feature on; turning off goes the other way round.
  - `parameters/prod.bicepparam`: both switches `false` and the endpoint `''`. Bicep CLI 0.49.2: `az bicep build` of `main.bicep`, `domains.bicep` and `trial.bicep`, and `build-params` of the three parameter files with the CI's dummy owner values, exit 0 without warnings.
- **Cost** is in `change-events.md#cost` and the runbook: the record per batch, the trigger reading every write, the segment and head per record, the cursor reads and writes, a watcher's 1.3 million GB-s a month, and (review fix, finding about throughput) the deliveries' fixed throughput: `host.json`'s `batchSize` 1 (kept for the view transfers' memory, and it applies to every queue function) and at most 10 instances of the function group `DeliverChangeEvents`, so at most 10 deliveries at once for the deployment.

### 13. Tests

- **Backend.Core/test/ChangeEvents** (2,067 tests in the project):
  - `WebhookServiceTests` (rules, limit, levels and identities, the secret once, rotation and grace, enabling, concurrent changes, delete); **new**: the generation and the pause on enabling or a new URL and the failures a new URL clears, and the cursors deleted when the views change.
  - `ChangeEventDelivererTests`: the signed page, types and actor, the first cursor, pages, stale and pending messages, replica behind, expiry, the schedule, failed deliveries and disabling, 410, superseded writes, both signatures in the grace, Event Grid, platform failures; **new**: first signals in any order, a first signal behind the replica, a cursor started by a later signal meanwhile, a webhook enabled again and a new URL starting the retries over, a retry the queue did not take, a stale retry handing on the head, the pause after a timeout, and a 410 on a first delivery keeping its page.
  - `ChangeEventDeliverySignalsTests` (a filtered webhook signalled for every group), `WebhookSignaturesTests` (the Standard Webhooks vector), `ChangeEventDeliveryMessageTests`, and `ChangeEventsOptionsTests` (**new**: an `http` Event Grid endpoint refused unless loopback).
- **Api.Functions/test** (4,524 tests): `WebhooksHttpTests`, `ChangeEventDeliveryFunctionsTests`, `EventGridChangeEventSinkTests` (the real publisher client over a recording transport), `ChangeEventWebhookTelemetryInitializerTests`, `HttpWebhookSenderTests` against `LocalHttpServer` (**new**: only the documented headers while a traced activity with baggage is current, contrasted with a default handler that sends `traceparent`; the URL rules checked again before a POST; the connect timeout; the Application Insights module's correlation headers off), the in-memory `InMemoryChangeEventCursorStore`, and rows in `TenantRoutes`, `RouteDispatchTests`, `RouteTableTests`, `OpenApiExportTests`, `FunctionTransactionNamesTests`, `ErrorResponseMappingTests` and `RequestBodyLimitsTests`.
- **Access.Federation/test**: `PublicAddressConnectorTests`; the handler's tests unchanged.
- **Backend.CosmosDb/test** (vNext, a private container): `WebhookStoreTests` (**new**: the cursors of some views deleted, the delivery state of a webhook and the new cursor fields read back), `ChangeEventDeliveryTests` (signals, the real log, cursors and webhooks; **new**: first signals in either order, a view left out losing its cursor through `WebhookService`), `NameRulesTests` (`events`).
- **Results at the end of the phase** (after the review fixes):

  | Suite | Result |
  |---|---|
  | Backend.Core/test | 2,067 of 2,067 |
  | Api.Functions/test, Debug | 4,524 of 4,524 |
  | Api.Functions/test, Release | 4,523, plus 1 skip that was there before |
  | Access.Federation/test | 536 of 536 |
  | DbCreator/test | 220 of 220 |
  | Mcp/test | 809 of 809 |
  | Backend.CosmosDb/test, `WebhookStoreTests`, `ChangeEventDeliveryTests`, `ChangeEventLogTests`, `ChangeEventPipelineTests` | 35 of 35 |
  | Backend.CosmosDb/test, 14 classes of records, hygiene, layout and entities | 157 of 157 |

  One run of the first Cosmos chunk failed in the fixture with `PostgresError E57014` on creating a container of a reused vNext container; on a fresh container it passed. The classic emulator was not run.

### 14. Documentation

- **New** `docs/Platform/Storyteller/change-events.md`: how it works and how to turn it on (the trigger before the feature), the settings, the event with examples, the guarantees, the watch with a C# loop and curl, webhooks (operations, who may call, protection, deliveries, signatures with checked C# and Node samples, rotation, errors), Event Grid, cost (with the deliveries' throughput), operations and the known gaps.
- **Updated**: `annotation-lifecycle.md` (`whk.`, `whc.`, `egc`), `inheritance.md`, `key-values.md` (batch shapes, webhook secrets), `audit-operations.md` ("With change events"), `access.md` and `authentication.md` (the watch and webhooks: roles, scopes, step-up, `NoSecretReveal`, users only), `error-reporting.md` (transaction names, codes, webhook URL privacy and, from the review fixes, no trace or correlation headers to receivers), the runbook's "Turning change events on" (two runs), `Aspire.Host/local-development.md`, the site's road map, `src/Platform/Deployment/README.md` and `CLAUDE.md`. `docs/github/workflows.md` needed no change.

## Review fixes not taken as proposed

- **The throughput finding**: its claim that the delivery instances count against the HTTP API's 10 instances is wrong for Flex Consumption, which applies `maximumInstanceCount` to each function group, and `DeliverChangeEvents` scales on instances of its own. The rest stands and was handled by the pause after a timeout, the shorter connect timeout and the cost documentation; `host.json`'s `batchSize` was not raised, because it applies to every queue function and the view transfers need 1 for their memory. A host of its own for the deliveries is open.
- **Clearing a dropped retry in the deliverer** (for a disabled webhook or a view taken out): replaced by `Generation`, which covers enabling and a new URL without writes on the user's request, and by deleting the cursors of views taken out.

## Open

- **Spec section 15**, not built: no event for an expired soft delete; `Inherited` means "may have changed"; no events for templates, schemas, views, access and DbCreator's seeds; records lost when the trigger is off longer than their retention; the record written after the change on the 404 fallback and the large path; no SSE; webhook secrets outside the policy's in-use count and re-wrap, no access-audit entries for webhook changes and no delivery log (424-340); the SDKs (NSwag, TypeScript) not regenerated, watch clients in 424-92 and 424-91.
- **New, accepted for now**:
  - The deliveries of every project share one queue and at most 10 workers; slow (answering) receivers slow everyone's deliveries. A host of their own, or a queue per tier, is a follow-up.
  - Two signals of one webhook and view handled at once can post the same events twice; within at least once.
  - A delivery in flight while an update takes a view out can write that view's cursor once more after the delete; the next change of `Views` that takes the view in deletes it.
  - A delivery that gives up after 12 re-sends behind the replica leaves its events to the next signal of the view.
  - Under Aspire both switches go on at once, so the writes before the trigger first listens have no events.
- **Not verified**: in Azure, that Flex Consumption honours `AzureWebJobs.ProcessChangeRecords.Disabled` and the retry policy, whether a database-scoped data role is enough for the trigger's metadata reads (the runbook has the account-scope fallback), a real Event Grid topic, and the real Application Insights dependency collector with the telemetry initializer and `SetComponentCorrelationHttpHeaders`; locally, the classic emulator and the Aspire switch end to end; the batch 404 of a missing container on Azure.
