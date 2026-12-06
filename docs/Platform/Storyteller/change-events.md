# Change Events

The platform tells about its changes. Every write of an annotation, a configuration or a key/value pair becomes one or more **change events**: CloudEvents 1.0 that name what changed and how, never its content. A configuration whose effective document may have changed because an ancestor or a template changed gets an event too, although its own document did not change. The events of each view are kept in a numbered log for a week, and reach their consumers three ways:

- **the watch**, a long poll of a view's log that resumes from a token (`GET v1/{organization}/{project}/{view}/events`);
- **webhooks**, which post the events of a project's views to a URL, signed as [Standard Webhooks](https://www.standardwebhooks.com);
- **Event Grid**, a topic of the deployment's operator that receives the events of every organization.

Change events are **off** unless the deployment turns them on (`ChangeEvents:Enabled`). The design and its reasons are in the spec [Change Events and Watch](specs/2026-12-06%20Change%20Events%20and%20Watch.md) (424-49); the reviews of its phases are next to it in `specs/reviews/`.

## How it works

1. Each write stores a small **change record** in the same transactional batch as its change, in the container `organizations`: the keys that changed, the operation, the cause, the version, the actor, never a value. A batch keeps one of its 100 operations for the record, so a cascade of 1,000 annotations or an invalidation of 5,000 configurations writes about one record per batch, not one per key ([annotation-lifecycle.md](annotation-lifecycle.md#containers)).
2. A **Cosmos DB trigger**, `ProcessChangeRecords`, reads the change feed of `organizations` (every write of it: the feed cannot be filtered), keeps only the records, and groups them by organization, project and view.
3. The **processor** turns each record into its events and appends them to the **log of the view**, in the container `events`. The log numbers the events without gaps, so each event gets its `sequence`. A record appended twice keeps its numbers.
4. The processor then **signals** every enabled webhook of the project that takes the view, whatever its `Types` (events of other types only move its cursor), and Event Grid when the deployment has a topic. A signal is a queue message that names the view and the head of its log, never an event.
5. The **deliveries** read the log after their cursor and post the events. The **watch** reads the same log.

A group that keeps failing (3 tries in the trigger) is **parked** on a queue and replayed later, while the trigger goes on with the other views ([Parked groups](#parked-groups)). Nothing is lost while the records and the log keep the changes: records live `ChangeEvents:RecordRetentionHours` (168), events `ChangeEvents:EventRetentionHours` (168).

## Turning them on

A deployment needs four things. The containers, the connection and the role are missing until they are set up; the switch of the feature is off by default, and the trigger's is off only where a setting says so (below):

| What | Where | Why |
| --- | --- | --- |
| The containers `events` and `leases` | DbCreator's base run (`2sInitDb` without arguments) creates them, with change events on or off; `2sInitDb seed` does not ([data-sets.md](data-sets.md)). An account with a total throughput limit refuses new containers, so in production the limit goes back to `-1` for that run ([runbook](../Deployment/runbook-azure-production.md#turning-change-events-on)). | The logs, the webhooks and the cursors live in `events`, the trigger's leases in `leases`. The trigger never creates its leases container (`CreateLeaseContainerIfNotExists = false`). |
| The connection `CosmosDbChanges` | In Azure the managed identity: `CosmosDbChanges__accountEndpoint`, `CosmosDbChanges__credential = managedidentity`, `CosmosDbChanges__clientId`, which `modules/functions.bicep` always sets. Locally a connection string of the emulator (`local.settings.json`), with `AzureFunctionsJobHost__extensions__cosmosDB__connectionMode = Gateway`, which the emulators need. | The trigger's own client. The rest of the API keeps `CosmosDb:Connection`. |
| The role **Cosmos DB Built-in Data Contributor** of the API's identity on the database `42.Platform.2S` | `changeEventsTriggerEnabled = true` of `main.bicep` (`modules/change-events.bicep`) | The identity reads the change feed of `organizations` and writes the leases. |
| The switches | The trigger switched on, `AzureWebJobs.ProcessChangeRecords.Disabled = false` (`changeEventsTriggerEnabled`), and then `ChangeEvents:Enabled = true` (`changeEventsEnabled`, which `main.bicep` refuses without the trigger). | Off, the trigger does not listen at all (no leases container is needed), and every route of the feature answers `501 ChangeEventsNotConfigured`. |

**The trigger runs unless a setting turns it off.** The Functions host runs every function whose `AzureWebJobs.<name>.Disabled` is missing, so the trigger is off only where `AzureWebJobs.ProcessChangeRecords.Disabled = true` is set: `local.settings.json` and `modules/functions.bicep` set it (and `CosmosDbChanges`), the code does not. Any other host of the API must set both before it runs a build with change events; without them the host starts the trigger, cannot resolve its connection (or finds no `leases` container) and logs the function's failure at every start. In production, run `main.bicep` from the same `main` before the first publish of such a build ([runbook](../Deployment/runbook-azure-production.md#111-the-api)).

**The trigger first.** A listener that starts for the first time (no leases yet) reads the change feed from that moment on, not from the beginning of the container. Records written before it listens are never read, and a new data-plane role can take minutes to apply, during which the listener fails with `403`. So production turns the trigger on in one run of `main.bicep` and `ChangeEvents:Enabled` in a later one, once the listener runs and its leases exist ([runbook](../Deployment/runbook-azure-production.md#turning-change-events-on)). Its leases keep its place from then on: a trigger that is switched off and on again reads on from where it stopped.

With `ChangeEvents:Enabled` on, every write also writes its record, and the request units of a change roughly double ([Cost](#cost)). A trigger that runs while the setting is off still appends the records it reads, and so does the replay of parked groups: there are records only from instances that ran with the feature on, and the instances of a switch overlap for a moment (the change of the settings restarts the app), so a trigger of the old settings does not drop what the new ones wrote, and the last records of a switch-off reach their logs. Before the feature is on there are none, and the trigger only reads the writes. The deliveries have their own switch: while the setting is off, they drop their messages. A record lives `RecordRetentionHours`: a trigger that is off for longer while records are written (switched off by hand, or without its role) loses them.

**DbCreator writes no events.** It does not call `AddChangeEvents`, so its seeds and its bulk writer write no records, and nothing of a seeded data set appears in a log.

**Locally**, `local.settings.json` of the API has the feature off, the trigger disabled, `CosmosDbChanges` of the local Windows emulator (`https://localhost:8081`) and Gateway mode. To turn them on, set `ChangeEvents:Enabled` to `true` and `AzureWebJobs.ProcessChangeRecords.Disabled` to `false` (in the file or as environment variables with the same names), point `CosmosDbChanges` at the emulator that holds the data, run DbCreator once for the two containers, and set `ChangeEvents:Webhooks:AllowPrivateNetworks` to `true` for receivers on `localhost`. Under Aspire, set `ChangeEvents:Enabled` to `true` in the configuration of the host instead (its user secrets: `dotnet user-secrets set ChangeEvents:Enabled true --project src/Platform/Aspire.Host/src`): the host then gives `api-functions` all of it, `CosmosDbChanges` included, and the containers come from `db-creator` ([local development](../Aspire.Host/local-development.md)). Locally both switches go on at once: the writes made in the seconds before the trigger first listens have no events.

### Settings

Section `ChangeEvents`; the API stops at its start with a value outside its bounds.

| Setting | Default | Bounds | Meaning |
| --- | --- | --- | --- |
| `Enabled` | `false` | | Records, the watch, webhooks and Event Grid (the trigger appends the records it finds either way) |
| `RecordRetentionHours` | 168 | 24–720 | How long a change record stays in `organizations` |
| `EventRetentionHours` | 168 | 48–720 | How long the events stay in a view's log: the watch and the deliveries read them there. At least 48 hours, above the 23 hours of a webhook's retries. Lowered, it applies to the events appended after: for a while newer events expire before older ones, which leaves a gap in the log (the watch answers `410` at it, a delivery counts it as [expired](#deliveries)) |
| `DefaultWatchWaitSeconds` | 25 | 0–`MaxWatchWaitSeconds` | The wait of a watch that does not name one |
| `MaxWatchWaitSeconds` | 60 | 1–120 | The longest wait; a request that asks for more is capped |
| `WatchPollIntervalMilliseconds` | 2000 | 1000–10,000 | How often an instance reads the head of a watched view while anyone waits on it |
| `MaxEventsPerPage` | 100 | 1–500 | Events in one answer of the watch |
| `MaxConcurrentWatchesPerProject` | 10 | 1–100 | Waiting watches per project and instance |
| `Webhooks:MaxPerProject` | 10 | 1–100 | Webhooks of one project |
| `Webhooks:AllowPrivateNetworks` | `false` | | Lifts the rules of `https`, port 443, a DNS host and public addresses, for local work only |
| `Webhooks:TimeoutSeconds` | 10 | 1–30 | How long a delivery waits for the answer's headers; the connection (TCP and TLS) gets at most 5 seconds of it |
| `Webhooks:MaxAttempts` | 9 | 1–9 | Attempts of one page, the first one included (also for Event Grid) |
| `Webhooks:DisableAfterFailedDeliveries` | 5 | 1–100 | Failed deliveries in a row after which a webhook is disabled |
| `Webhooks:SecretGraceHours` | 24 | 0–168 | How long the previous signing secret signs beside a rotated one |
| `Webhooks:MaxEventsPerDelivery` | 100 | 1–500 | Events in one POST (also for Event Grid) |
| `EventGrid:Endpoint` | none | `https` | The topic's endpoint; without it nothing goes to Event Grid. `http` only for a loopback host (a local emulator): the key would go in clear |
| `EventGrid:Key` | none | | The topic's access key; without it the managed identity sends |

## The event

Every channel carries the same event, produced by one model (`ChangeCloudEvent`) and serialized with the API's JSON options: CloudEvents 1.0 in the structured JSON format, `application/cloudevents+json`, and a list `application/cloudevents-batch+json`.

| Attribute | Value |
| --- | --- |
| `specversion` | `1.0` |
| `id` | `{record}-{index}`: the GUID of the change record (version 7, 32 hex digits) and the change's index in it. A record processed twice gives the same ids. |
| `source` | `/organizations/{organization}/projects/{project}/views/{view}` |
| `type` | `net.42for.storyteller.` and one of the types below |
| `subject` | The annotation key (annotations, configurations) or the key of the pair (key/values) |
| `time` | The time of the change record, in UTC |
| `datacontenttype` | `application/json` |
| `sequence` | The event's number in the log of its view: 20 digits with leading zeros, so it also orders as text (the CloudEvents `sequence` extension) |
| `data` | What happened, below |

**Types.** The list is open: a client ignores the types it does not know, and a newer operation may bring a new type.

| Type | When |
| --- | --- |
| `annotation.created` | A create, also the re-create of a deleted key, and an ancestor created on the way |
| `annotation.updated` | An update or a patch that changed something |
| `annotation.deleted` | A soft delete: the root and every descendant of its cascade |
| `annotation.restored` | A restore: every node it brought back |
| `annotation.purged` | A permanent delete: every node it removed |
| `configuration.changed` | A configuration written, patched, cleared, restored or imported; hidden, shown again or removed with its annotation; or a descendant whose cache the invalidation cleared |
| `keyvalue.changed` | A pair created, updated, re-protected, soft deleted, restored or deleted permanently |

**`data`** (PascalCase as in the API, enums as strings, nulls left out):

| Property | Present for | Meaning |
| --- | --- | --- |
| `Operation` | every event | Annotations: `Created`, `Recreated`, `Updated`, `Deleted`, `Restored`, `Purged`. Configurations: `Written`, `Patched`, `Cleared`, `Deleted`, `Restored`, `Imported`, `Invalidated`. Key/values: `Created`, `Updated`, `Reprotected`, `Deleted`, `Restored`, `Purged`. An open set. |
| `Cause` | every event | `Direct` (the key the write addressed), `Ancestor` (created or restored because a descendant needed it), `Cascade` (deleted, restored or purged with its root), `Inherited` (a configuration whose ancestor or template changed) |
| `Version` | configurations written, key/values | The version written; a clear names the version it archived |
| `Protection` | key/values | The level of the pair |
| `Origin` | `Inherited` | `{ "Kind": "Configuration", "Key": "…" }` or `{ "Kind": "Template", "TypeCode": "…" }`: what the invalidation came from |
| `DeletionId` | annotation deletes and restores, and their configuration events | The deletion the node belongs to |
| `Actor` | when the write knows it | `{ "Kind", "Id", "Via", "ViaClient" }` of the [audit actor](audit-stamps.md#the-actor), never the display name. The watch returns it; a webhook only with `IncludeActor`, and never `ViaClient`; Event Grid never. |

**Never in an event:** a value, a configuration document, ciphertext, a wrapped key, a length, the recipients of a client-encrypted value, a calculated document, a display name. A test serializes the events of every kind of record and checks them against a list of denied property names.

A configuration written directly, as the watch returns it:

```json
{
  "specversion": "1.0",
  "id": "0193a2f4c6e87a1b9c3d5e7f8a9b0c1d-0",
  "source": "/organizations/acme/projects/billing/views/production",
  "type": "net.42for.storyteller.configuration.changed",
  "subject": "rst.invoicing",
  "time": "2026-12-06T10:15:30.1234567+00:00",
  "datacontenttype": "application/json",
  "sequence": "00000000000000000041",
  "data": {
    "Operation": "Written",
    "Cause": "Direct",
    "Version": 7,
    "Actor": { "Kind": "Account", "Id": "user_01JD8X2M4K7Q9R3T5V6W8Y0Z1A" }
  }
}
```

and one of its descendants, in the same record or the next ones:

```json
{
  "specversion": "1.0",
  "id": "0193a2f4c7a1730d8e2f4a6b8c0d2e4f-3",
  "source": "/organizations/acme/projects/billing/views/production",
  "type": "net.42for.storyteller.configuration.changed",
  "subject": "exe.northwind.invoicing.prod",
  "time": "2026-12-06T10:15:30.2345678+00:00",
  "datacontenttype": "application/json",
  "sequence": "00000000000000000045",
  "data": {
    "Operation": "Invalidated",
    "Cause": "Inherited",
    "Origin": { "Kind": "Configuration", "Key": "rst.invoicing" },
    "Actor": { "Kind": "Account", "Id": "user_01JD8X2M4K7Q9R3T5V6W8Y0Z1A" }
  }
}
```

A key/value pair updated by a machine:

```json
{
  "specversion": "1.0",
  "id": "0193a2f5d0b2741e9f3a5b7c9d1e3f5a-0",
  "source": "/organizations/acme/projects/billing/views/production",
  "type": "net.42for.storyteller.keyvalue.changed",
  "subject": "smtp.password",
  "time": "2026-12-06T10:16:02.5000000+00:00",
  "datacontenttype": "application/json",
  "sequence": "00000000000000000046",
  "data": {
    "Operation": "Updated",
    "Cause": "Direct",
    "Version": 4,
    "Protection": "Standard",
    "Actor": { "Kind": "Machine", "Id": "ci-writer" }
  }
}
```

## Guarantees

- **At least once.** An event may come twice: from a retry of a delivery, from two deliveries of a page at once, or from the trigger reading a batch again; these duplicates have the same `id`, so deduplicate by it. A [pending invalidation](inheritance.md#cache-and-descendant-freshness) that runs again after it failed half-way is another source: it writes new records, so its `Invalidated` events for the same keys come again with new `id`s and new sequences. Treat `Inherited` events as idempotent hints to read the effective document again.
- **Order within a view.** `sequence` orders the events of a view, without gaps in the log. The log's order is the order the processor appended the records, not the order of the commits: the change feed orders only within one logical partition, so a descendant's `Inherited` event may come before the write that caused it. Across views there is no order.
- **`Inherited` means *may have changed*.** The invalidation clears the cache of every stored or cached configuration below the change, also of those that override the changed value. A descendant that was never read has no item to clear and gets no event; its next read computes the new document anyway. A consumer reads the effective document again, and compares it when it needs to know.
- **Deletes send events.** A soft delete, a restore and a purge name every node, with their configurations.
- **What sends no event**: a read (also one that fills a cache), the re-wrap of key/value secrets, the relation arrays of parents, templates, schemas, views and access themselves (their invalidations do send `Inherited` events), DbCreator's seeds, and the expiry of a soft-deleted item. See [Known gaps](#known-gaps).

## The watch

```http
GET /api/v1/{organization}/{project}/{view}/events?resumeToken={token}&types={types}&wait={seconds}
```

| Parameter | Meaning |
| --- | --- |
| `resumeToken` | The `ResumeToken` of an earlier answer for this view. Without it the watch starts at the head of the log: only what happens after the request. |
| `types` | Comma-separated, in any case: the kinds `annotation`, `configuration`, `keyvalue` (every type of the kind, also a later one), or short types such as `configuration.changed`. Default: every kind the caller may read. |
| `wait` | Whole seconds to wait when no event is there: 25 by default, `0` answers at once, more than `MaxWatchWaitSeconds` (60) is capped. |

The answer is `200` with a `ChangeEventPage`:

```json
{
  "Events": [ { "specversion": "1.0", "id": "…", "sequence": "00000000000000000046", "…": "…" } ],
  "ResumeToken": "…"
}
```

- **Long poll.** When events after the token are there, the page comes at once, with at most `MaxEventsPerPage` (100). Otherwise the request waits until an event comes or its wait ends, and then answers an empty page. Each instance has one poller per watched view that reads the head every 2 seconds while anyone waits, so many watchers of a view cost one read per interval.
- **The token moves over everything the watch considered**, also the events the caller's `types` or restriction left out, so an empty page can carry a new token. Always send the newest token back.
- **The token is sealed.** It is opaque, encrypted with a key of the deployment (AES-GCM, the key `rtk.1` in the container `core`): it cannot be read, made or changed by hand, and two tokens of one position differ. A token that does not unseal, or that names another view, is `400 InvalidResumeToken`. A token of a position this instance does not see yet (another instance issued it from a newer replica) waits as if no event had come.
- **`410 Gone` `ResumeTokenExpired`**: the events after the token are no longer in the log. Read the state again, then watch from the head, without a token, as Kubernetes answers `410` to an old `resourceVersion`.
- **Limits.** At most `MaxConcurrentWatchesPerProject` (10) waiting watches per project and instance. Above it, a watch with a token gets `429 TooManyWatches` with `Retry-After` (its wait): come back with the same token. A watch without a token gets `200` with an empty page and its first token instead, so it loses nothing while it waits for a slot. A request that finds only events it may not see reads once per poll and holds a slot like any waiting watch.
- **Not for many consumers.** Each waiting request holds one of the instance's few HTTP slots (about 4 on a 512 MB instance of Flex Consumption) and is billed for its whole wait ([Cost](#cost)). The watch suits a few consumers per view: an informer, a projection, a cache. Pushed refresh of the configuration providers is a follow-up (424-92).

**Who may watch.** A user needs `Reader` on the project and watches every kind by default. A machine needs, for every kind it asks for, its read scope: `Annotation.Read` for `annotation`, `Configuration.Read` for `configuration` and `keyvalue` (the key/value reads use it too). Without `types`, a machine needs one of the two and watches the kinds its scopes read. A machine [restricted to an annotation](authentication.md#annotation-restriction-of-machines) may ask for `annotation` and `configuration` only, and gets only the events of its annotation and the annotation's descendants; it keeps waiting while only other events arrive, so the time of other changes does not leak. Asking it for `keyvalue` is `403 AnnotationRestricted` before anything is read; without `types` its watch leaves them out. What still shows is the `sequence` of the events it does see: the gap between two tells how many other events lie between them, not when.

**The order of the checks**: the access first (`401`, `403`), before anything is read; then `501 ChangeEventsNotConfigured`; then `400 InvalidEventType`, `400 InvalidResumeToken` and `400 InvalidQuery` for a `wait` that is not a whole number of seconds.

**A loop.** Take a token first (`wait=0`), then read the state, then watch from the token: a change between the read and the first wait is not missed. A `400 InvalidResumeToken` for a token the API issued means that the deployment's key of the tokens changed ([below](#the-key-of-the-resume-tokens)): start over as after a `410`.

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

// http: an HttpClient with the API's base address (…/api/) and the caller's Authorization header
async Task WatchAsync(HttpClient http, CancellationToken cancellationToken)
{
    const string events = "v1/acme/billing/production/events?types=configuration";
    var token = (await GetPageAsync(http, $"{events}&wait=0", cancellationToken))!.ResumeToken;
    await LoadEverythingAsync(cancellationToken);

    while (!cancellationToken.IsCancellationRequested)
    {
        using var response = await http.GetAsync($"{events}&wait=25&resumeToken={Uri.EscapeDataString(token)}", cancellationToken);

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            // the events after the token are gone: start again from the state
            token = (await GetPageAsync(http, $"{events}&wait=0", cancellationToken))!.ResumeToken;
            await LoadEverythingAsync(cancellationToken);
            continue;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            await Task.Delay(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(25), cancellationToken);
            continue;
        }

        response.EnsureSuccessStatusCode();
        var page = (await response.Content.ReadFromJsonAsync<EventPage>(cancellationToken))!;

        foreach (var change in page.Events)
        {
            // Inherited means "may have changed": read the effective document of the subject again
            await ReloadAsync(change.Subject, cancellationToken);
        }

        token = page.ResumeToken;
    }
}

async Task<EventPage?> GetPageAsync(HttpClient http, string url, CancellationToken cancellationToken)
    => await http.GetFromJsonAsync<EventPage>(url, cancellationToken);

record EventPage(List<ChangeEvent> Events, string ResumeToken);

record ChangeEvent(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("sequence")] string Sequence);
```

With `curl`, one request of the loop:

```bash
curl -s -H "Authorization: Bearer $TOKEN" \
  "https://api.2s.42for.net/api/v1/acme/billing/production/events?types=configuration&wait=25&resumeToken=$RESUME"
```

The SDKs and `sform` have no watch yet: the generated SDKs gain the operation when they are next generated, and watch clients for the configuration provider and the informers of [Hosting](hosting.md) are follow-ups (424-92, 424-91).

## Webhooks

A webhook posts the events of a project's views to a URL. It sends the project's activity to another system, so only **Administrators** manage webhooks, as users: machines get `403`.

| Operation | Route | Answer |
| --- | --- | --- |
| `ListWebhooks` | `GET v1/{organization}/{project}/events/webhooks` | `200` with `Webhook[]`, the oldest first |
| `CreateWebhook` | `POST v1/{organization}/{project}/events/webhooks` | `201` with `WebhookWithSecret`, the only answer with the signing secret (`Cache-Control: no-store`) |
| `GetWebhook` | `GET v1/{organization}/{project}/events/webhooks/{id}` | `200` with `Webhook` |
| `UpdateWebhook` | `PUT v1/{organization}/{project}/events/webhooks/{id}` | `200` with `Webhook`; the body replaces the settings, a missing `Url` keeps the URL |
| `RotateWebhookSecret` | `POST v1/{organization}/{project}/events/webhooks/{id}/secret` | `200` with `WebhookWithSecret`, the new secret (`Cache-Control: no-store`) |
| `DeleteWebhook` | `DELETE v1/{organization}/{project}/events/webhooks/{id}` | `204`; its cursors go with it, nothing more is posted |

The literal `events` takes the place of a view in these routes, so `events` is a reserved name of projects and views ([access.md](access.md#names)).

**Who.** All six need `Administrator` on the project and a user; a machine gets `403 AccessDenied` ("Only a user with the Administrator role may call this operation; machines cannot."), in every build. Create, update, rotate and delete need a [recent sign-in](authentication.md#recent-sign-in-step-up) (`401 StepUpRequired`); list and get do not. Through an [actor](access.md#actors) under `NoSecretReveal`, create and rotate answer `403 ActorRestricted`, because the answer carries a secret that lets its holder forge the project's events; update and delete are allowed. Under `ReadOnly` every write answers `403 ActorReadOnly`. The checks come in a fixed order: the role (`403`), the feature (`501`), the body (`400`, `413`), the actor (`403`), a webhook that does not exist (`404`), then the step-up (`401`), so a new sign-in is asked for only when it would help.

**The settings** (`WebhookCreate`, and `WebhookUpdate` for a `PUT`):

| Member | Meaning |
| --- | --- |
| `Url` | Where the events go: an absolute `https` URL on port 443 with a DNS host (no IP literal), without user information or a fragment, at most 2,048 characters; a query is allowed. **Write-only**: no answer shows it again, because a webhook URL is often a credential itself (Slack, Teams, `?code=`). `Webhooks:AllowPrivateNetworks` lifts `https`, the port and the DNS host, for local work only. |
| `Description` | Optional, at most 256 characters |
| `Views` | The views whose events it gets, at most 100; none for every view (also a view created later). A view need not exist yet. A name of the [name rule](access.md#names), or of a view created before it: at most 200 characters, without `/`, `\`, `?`, `#` or control characters (`400 InvalidName`) |
| `Types` | Kinds or short types as the watch's `types`, at most 20; none for every type |
| `IncludeActor` | Whether the events carry the `Actor` (without `ViaClient`); `false` by default |
| `Enabled` | `true` by default |

**What the API shows** (`Webhook`): `Id` (a GUID of 32 hex digits), `Endpoint` (the scheme and host of the URL, as `https://hooks.example.com/…`), `Fingerprint` (the first 16 hex digits of the URL's SHA-256, to tell two URLs apart), the settings, the state of the deliveries (`Enabled`, `DisabledReason`, `FailedDeliveries`, `LastFailure` with `At`, `Status` and `Message`), `SecretVersion`, `PreviousSecretValidUntil`, `Protection`, `Created` and `Modified`. Never the URL or a secret, also not in logs: they name the host and the fingerprint.

**Protection.** The signing secret and the URL are stored like key/value secrets, wrapped with the project's key ([Envelope encryption](key-values.md#envelope-encryption)), under identities that no key or view can take (`$webhooks`, `$webhook.{id}.secret` and `$webhook.{id}.url`). The level is the project's default secret level when it is `Standard`, `Hsm` or `Byok` and allowed, else the first allowed of those three. A project that allows none of them gets `409 ProtectionNotAllowed`; a level the deployment has no key for, `501 ProtectionNotConfigured`. `Protection` is the level of the current secret; the URL keeps the level it got when it was set, which can differ after the policy changed. The first Standard wrap of a project records its Standard key in the policy, as the first Standard pair does. The wraps and unwraps count in the project's key/value usage (`kms.*`). Webhook secrets are **not** in the policy's count of secrets in use and are not re-wrapped after a rotation of the key; the old key versions stay usable, so they keep working ([key-values.md](key-values.md#project-policy)).

**Limits.** At most `Webhooks:MaxPerProject` (10) webhooks per project: one more is `409 WebhookLimitReached` (instances that create at once can pass it by one or two). A body larger than 64 KiB is `413 BodyTooLarge`.

**Writes and deliveries.** A delivery changes the state of a webhook too, so an update or a rotation that meets one reads the webhook again and applies its change once more, up to 3 times, then answers `409 Conflict`. An update that changes nothing writes nothing. Enabling a disabled webhook clears `FailedDeliveries` and `DisabledReason`, and a new `Url` clears `FailedDeliveries` too (they were the old receiver's); `LastFailure` stays as history. Either one also starts the pages that failed over: they are tried again with the next change of their view, at once, with their attempts counted from 1, instead of waiting for a retry that may be 12 hours away. A view that the new `Views` leave out loses its cursor, and so does a stale cursor of a view they add: a view taken (again) starts at its next change, never with the events of the time it was left out.

### Deliveries

Each webhook has a **cursor per view** (`DeliveredThrough`, the attempt and when the next one is due), and the deliveries of one webhook and view go one page at a time, in the order of the log:

- **The first delivery** of a webhook in a view starts at the events of the first signal after the webhook was created (or after the view was added to its `Views`), never with the older history of the log. The cursor is stored before anything is read or sent. The first signals of a view can arrive in any order (several instances, a replica behind, a group replayed after it was parked), so a signal that names events before the cursor's start lowers the cursor to them: they are delivered, and the later events once more.
- **Every change of a view signals every enabled webhook that takes the view**, whatever its `Types`. A page is up to `Webhooks:MaxEventsPerDelivery` (100) events after the cursor, of the webhook's types; events of other types only move the cursor, without a POST. So the cursor of a webhook with `Types` follows the log, and its next event of its types is posted at once, not after the history in between. More events waiting are signalled at once after a delivered page.
- **The POST**: the page as a JSON array (`Content-Type: application/cloudevents-batch+json; charset=utf-8`), the events as the watch returns them (`Actor` only with `IncludeActor`, never `ViaClient`), `User-Agent: 2S-Platform-Webhooks/1`, over HTTP/1.1. Its headers are `Host`, `Content-Type`, `Content-Length`, `User-Agent` and the three of the signature, nothing else: no trace context (`traceparent`, `tracestate`, `baggage`) and none of Application Insights' (`Request-Context`, `Request-Id`). No proxy, no redirect (a `3xx` is a failure), no cookies, no compression; only public addresses unless `AllowPrivateNetworks` (a host that resolves to a private, loopback or link-local address is refused); the rules of `Url` checked again before each POST, so a URL stored while `AllowPrivateNetworks` was on (`http`, another port) is refused once it is off; at most 16 KB of answer headers; 5 seconds to connect and `Webhooks:TimeoutSeconds` (10) to get the answer's headers. The answer's body is never read.
- **The answer decides.** `2xx`: delivered; the cursor moves and the webhook's failures are cleared. `410 Gone`: the receiver is gone; the webhook is disabled (`DisabledReason`) and the page stays for when it is enabled again (also on a first delivery: the cursor exists before the POST). Anything else, a timeout or a refused address: the page is tried again after 30 s, 2 min, 10 min, 30 min, 1 h, 3 h, 6 h and 12 h (`Webhooks:MaxAttempts` = 9, about 23 hours in all). The retry is queued before the cursor is written, so a failure between the two never leaves a cursor waiting for a retry that nobody sent. After the last attempt the page counts as a **failed delivery**, its events are skipped and the cursor moves past them; `Webhooks:DisableAfterFailedDeliveries` (5) failed deliveries in a row disable the webhook. Signals of the view that come while a retry waits are left to it, and a retry whose page is over hands on the head of the log, so none of them is lost.
- **A receiver that does not answer in time pauses its webhook** for 20 seconds: the pages of its other views (and other retries) that come meanwhile are not sent and count as failed attempts on their own schedule, with the timeout as `LastFailure`. The deliveries of every project share one queue that runs one delivery at a time per instance (see [Cost](#cost)), so a receiver that holds each request for the whole timeout would otherwise hold a worker per view. The pause is shorter than the first retry, so the page that timed out is tried again on its own schedule, and a delivered page ends it.
- **Expired events.** When the log no longer holds the events after a cursor (a webhook disabled for longer than `EventRetentionHours`), that counts as a failed delivery, noted in `LastFailure`, and the cursor moves to the oldest event kept. A gap inside the log (newer events that expired first after `EventRetentionHours` was lowered) ends a page: the events before it are delivered, then the gap counts the same way.
- **Enabling again.** A webhook that is enabled again resumes from its cursors with the next change of each view, as long as the log keeps the events, and the pages that failed before start over at once (above).
- **A failure of the platform** (Cosmos DB, the vault, the queue, also a customer key that is not available) is not the receiver's: it never counts against the webhook. The queue tries the message again, and a message that still fails is sent once more an hour later; a later signal resumes from the cursor in any case ([Poisoned deliveries](#poisoned-deliveries)).

Answer quickly with a `2xx` and do the work later: a slow answer is a failed attempt. A receiver that never wants the events again answers `410`.

### Signatures

The headers of [Standard Webhooks](https://www.standardwebhooks.com):

| Header | Value |
| --- | --- |
| `webhook-id` | `msg_{webhook}_{view}_{first}_{last}`: the webhook, the view and the sequences of the page's first and last events. The same for every attempt of the page. |
| `webhook-timestamp` | The Unix time of this attempt, in seconds |
| `webhook-signature` | `v1,` and the base64 of the HMAC-SHA256 of `{webhook-id}.{webhook-timestamp}.{body}` over the exact bytes sent. During the grace of a rotation, a second `v1,…` signature of the previous secret, separated by a space. |

The secret is `whsec_` and the base64 of 32 random bytes; those bytes are the HMAC key. A receiver checks:

1. the timestamp is within 5 minutes of its clock (a replay of an old request fails here; every attempt has a fresh timestamp);
2. one of the `v1` signatures matches, compared in constant time, over the **raw body**: never parse and serialize it again before the check;
3. the `webhook-id`, or better each event's `id`, was not processed before (deliveries are at least once).

The reference libraries of Standard Webhooks take the secret with its `whsec_` prefix and check all of this. By hand, in C#:

```csharp
using System.Security.Cryptography;
using System.Text;

// secret: whsec_…; the headers as received; body: the raw bytes of the request
static bool IsValidDelivery(string secret, string id, string timestamp, string signatures, byte[] body, DateTimeOffset now)
{
    if (!long.TryParse(timestamp, out var seconds) || Math.Abs(now.ToUnixTimeSeconds() - seconds) > 300)
    {
        return false;
    }

    var key = Convert.FromBase64String(secret.StartsWith("whsec_", StringComparison.Ordinal) ? secret[6..] : secret);
    byte[] signed = [.. Encoding.UTF8.GetBytes($"{id}.{timestamp}."), .. body];
    var expected = HMACSHA256.HashData(key, signed);

    foreach (var entry in signatures.Split(' ', StringSplitOptions.RemoveEmptyEntries))
    {
        var parts = entry.Split(',', 2);
        var given = new byte[expected.Length];

        // a signature of another version, or one that is not base64 of 32 bytes, never matches
        if (parts.Length == 2 && parts[0] == "v1"
            && Convert.TryFromBase64String(parts[1], given, out var length) && length == given.Length
            && CryptographicOperations.FixedTimeEquals(given, expected))
        {
            return true;
        }
    }

    return false;
}
```

In Node.js or TypeScript:

```ts
import { createHmac, timingSafeEqual } from "node:crypto";

// secret: whsec_…; body: the raw bytes of the request (express.raw(), or await request.arrayBuffer())
export function isValidDelivery(secret: string, headers: Headers, body: Buffer, now = Date.now()): boolean {
  const id = headers.get("webhook-id");
  const timestamp = headers.get("webhook-timestamp");
  const signatures = headers.get("webhook-signature");
  if (!id || !timestamp || !signatures) return false;

  const seconds = Number(timestamp);
  if (!Number.isInteger(seconds) || Math.abs(now / 1000 - seconds) > 300) return false;

  const key = Buffer.from(secret.startsWith("whsec_") ? secret.slice(6) : secret, "base64");
  const expected = createHmac("sha256", key).update(`${id}.${timestamp}.`).update(body).digest();

  return signatures.split(" ").some((entry) => {
    const [version, signature] = entry.split(",", 2);
    if (version !== "v1" || !signature) return false;
    const given = Buffer.from(signature, "base64");
    return given.length === expected.length && timingSafeEqual(given, expected);
  });
}
```

**Rotation.** `RotateWebhookSecret` answers a new secret (`SecretVersion` one higher) at the level the policy gives now. The previous secret keeps signing beside it for `Webhooks:SecretGraceHours` (24; `PreviousSecretValidUntil`), so the receiver can switch to the new one without losing a delivery: give it the new secret, and it accepts either signature meanwhile. A second rotation within the grace ends the first one's previous secret: only the two newest secrets sign. With a grace of 0 the old secret stops at once.

### Errors

| Status | `ErrorCode` | When |
| --- | --- | --- |
| `400` | `InvalidWebhookUrl` | The URL breaks a rule of `Url` (the message never repeats it) |
| `400` | `InvalidWebhook` | The body is not a webhook, a description is longer than 256 characters, or more than 100 views or 20 types |
| `400` | `InvalidName` | A view name is not valid |
| `400` | `InvalidEventType` | A type is neither a kind nor a known short type |
| `401` | `StepUpRequired` | A write without a recent sign-in |
| `403` | `AccessDenied` | Not an Administrator, or a machine |
| `403` | `ActorRestricted`, `ActorReadOnly` | Through an actor: a secret under `NoSecretReveal`, a write under `ReadOnly` |
| `404` | `WebhookNotFound` | The webhook does not exist |
| `409` | `WebhookLimitReached` | The project has `Webhooks:MaxPerProject` webhooks |
| `409` | `ProtectionNotAllowed` | The policy allows none of `Standard`, `Hsm`, `Byok` |
| `409` | `Conflict` | The webhook changed three times while the write applied |
| `413` | `BodyTooLarge` | A body larger than 64 KiB |
| `424`, `503` | the key/value codes | A customer key is not available, or the vault did not answer ([key-values.md](key-values.md#the-byok-level)) |
| `501` | `ChangeEventsNotConfigured` | Change events are off, or the container `events` does not exist |
| `501` | `ProtectionNotConfigured` | The deployment has no key for the level |

Endpoint changes are not in the [access audit](access-audit.md) yet, and there is no delivery log beyond `LastFailure`; both come with 424-340, with the webhooks of the admin UI and `sform`.

## Event Grid

The deployment's operator can send every event to one **Event Grid custom topic** with the **CloudEvents 1.0 input schema**. The topic receives the events of every organization, so it belongs to the operator, not to a customer.

- **Settings**: `ChangeEvents:EventGrid:Endpoint`, the topic's endpoint (`https://<topic>.<region>-1.eventgrid.azure.net/api/events`; the API refuses to start with an `http` endpoint other than a loopback one, as the key would go in clear), and optionally `ChangeEvents:EventGrid:Key`. Without a key the API sends as its managed identity (`AZURE_CLIENT_ID`; `DefaultAzureCredential` locally), which needs the role **EventGrid Data Sender** on the topic. In production `changeEventsEventGridEndpoint` of `main.bicep` writes the endpoint; the template creates no topic and sets no key ([runbook](../Deployment/runbook-azure-production.md#turning-change-events-on)).
- **The event** keeps its `id`, `source`, `type`, `subject`, `time` and `sequence` (an extension attribute), and its `data` without the `Actor`, which Event Grid never gets.
- **Deliveries** go through a cursor per view (`egc` in the view's log) and the same queue, function, page size (`Webhooks:MaxEventsPerDelivery`) and retries (`Webhooks:MaxAttempts`) as webhooks. Every failure of the topic, a `410` too, is a failed attempt; after the last one the page is logged as an error and skipped. Without a topic, nothing is signalled.

## Cost

With `ChangeEvents:Enabled` on, expect the request units of a change to **more than double**. They share the throughput of the database (1000 RU/s on the free tier) with everything else:

- **Every batch with a change writes one more small item**, its record (about 7 RU; `/Changes/*` is not indexed). Batch shapes are in [audit-operations.md](audit-operations.md#with-change-events).
- **The trigger reads every write of `organizations`**, because the change feed cannot be filtered: cache fills caused by reads, every configuration an invalidation patches, the audits and the usage documents too. It polls the feed every 2 seconds while an instance runs.
- **Each record becomes a segment and moves the head** of its view's log (a batch of a create and a replace in `events`), and each group of a view lists the project's webhooks (one query of a small partition, also when it has none) and signals every enabled webhook that takes the view, also one with `Types` that the group has none of.
- **Each delivery** reads the webhook, the cursor and the log, and writes the cursor (a webhook's first delivery in a view writes it once more first); a POST reads the URL and the signing keys back through the project's key, as a key/value read does. Their plaintext is cached per instance for the level's cache duration (10 minutes for Standard, 5 for Hsm and Byok), so a busy webhook costs a few vault operations per instance and window. Each delivery is also a few queue operations.
- **Deliveries have a fixed throughput.** `host.json` runs one message of a queue at a time per instance (`batchSize` 1, which the view transfers need for their memory, and which applies to every queue function), and Flex Consumption runs `DeliverChangeEvents` on instances of its own, at most `functionMaximumInstanceCount` (10 in production) of them: at most 10 deliveries at once for the whole deployment, apart from the HTTP API's instances. A POST holds its worker until the answer's headers (up to `Webhooks:TimeoutSeconds`, 10 seconds). A receiver that does not answer at all pauses its webhook (above), so it holds about one worker per pause and retry wave; receivers that answer slowly still slow the deliveries of every project. More throughput needs a host of its own for the deliveries (a follow-up). The queue's messages that wait for their retry still count in its length, so the platform may start delivery instances that find nothing to do (they bill nothing while idle).
- **A connected watcher keeps an instance busy for its whole wait.** Flex Consumption bills the time an instance executes: one watcher that is always connected keeps one 512 MB instance executing all month, about 1.3 million GB-s, 13 times the monthly free grant (100,000 GB-s), in the order of 30 USD a month at the on-demand list price. More watchers on the same instance add little, but each holds one of its few HTTP slots, so the app scales out sooner. With always-ready instances the baseline is billed anyway.

## Operations

### Parked groups

A group of records (one organization, project and view) that fails its 3 tries in the trigger is parked: the references of its records (organization, partition key, ids) go to the queue `change-records-parked`. `ReplayChangeRecords` reads the records back and processes them; a view that fails again is parked again, later each time (30 s, 2 min, 10 min, 30 min, 1 h, 3 h, then every 6 h) until its records expire after `RecordRetentionHours`. A record that is gone or cannot be read is logged as lost; the rest is replayed. Only when parking again fails, or the next try would come after the records expired, does the message go to `change-records-parked-poison`, where `AbandonChangeRecords` logs an error with the ids and the message itself. **To replay it by hand** while the records exist, put that message back on `change-records-parked` (as Base64, like the [check of error reporting](error-reporting.md#check-it-in-production)). A batch of the trigger fails as a whole only when parking fails; it is then read again, at most a minute apart, and never skipped.

### Poisoned deliveries

A delivery that fails on the platform's side is retried by the queue (`maxDequeueCount` 3 of `host.json`) and then moved to `change-event-deliveries-poison`. `RecoverChangeEventDeliveries` sends it once more an hour later, marked as recovered; a recovered message that is poisoned again is logged as an error with the message and dropped. Nothing is lost while the log keeps the events: the next signal of the view resumes from the cursor. A delivery that sees fewer events than its signal named (a replica behind) tries again 5 seconds later, at most 12 times, and then leaves them to the next signal.

### The container is missing

A deployment with `ChangeEvents:Enabled` on whose database has no `events` container answers `501 ChangeEventsNotConfigured` on the watch and the webhook routes, with a hint to run DbCreator. Run its base run (in production with the throughput limit at `-1`).

### The key of the resume tokens

The key that seals the watch's tokens is the item `rtk.1` in the partition `change-events` of `core`, 32 random bytes, stored by the first watch that needs it; each instance loads it once. Deleting it invalidates every token issued before (`400 InvalidResumeToken`, after each instance has restarted): watchers then start again from the head.

### Logs and telemetry

The functions report as `cosmosdb ProcessChangeRecords`, `queue ReplayChangeRecords`, `queue AbandonChangeRecords`, `queue DeliverChangeEvents` and `queue RecoverChangeEventDeliveries` ([error-reporting.md](error-reporting.md#what-an-event-carries)). Logs of a delivery name the webhook's host and fingerprint, never its URL; the dependency telemetry of the webhook client keeps only the method, the scheme and the host (`POST hooks.example.com`), and the client logs no request URI.

### Turning them off

`ChangeEvents:Enabled = false` (in production `changeEventsEnabled = false`, and then `changeEventsTriggerEnabled = false` in a later run, once the trigger has read the last records) stops the records and the deliveries; the watch and the webhook routes answer `501`. The trigger still appends the last records it reads to their logs, and a parked group is still replayed. The logs, the webhooks and their cursors stay in `events` (the segments expire), the trigger's leases in `leases`, and the role of the identity stays until it is removed by hand. Turned on again (the trigger first, as above), the trigger reads on from its leases and deliveries resume from their cursors with the next change of each view; changes made while it was off have no events.

## Known gaps

- No event when a soft-deleted item's `ttl` expires: no write happens.
- `Inherited` is "may have changed", and only for descendants with a stored or cached configuration; the context-to-unit-of-execution rule of the invalidation over-matches.
- No events for templates, schemas, views and access themselves (424-340), and none from DbCreator's seeds.
- A trigger that is off longer than `RecordRetentionHours` while records are written loses them, and so does a parked group that keeps failing until its records expire; both are logged.
- Some changes write their record after the change instead of in its batch: a batch that only its record pushes over the request limit (`413`: a configuration close to 2 MB, a batch of annotations at the limit) runs again without it, and the large-configuration path writes it on its own. If that write fails, the change has no event; a warning is logged. The invalidation's 404 fallback fails instead, and its pending invalidation runs again (new events, see [Guarantees](#guarantees)).
- Two signals of one webhook and view handled at once on different instances can post the same events twice (different `webhook-id`s, the same event `id`s): within at least once, the cursor's ETag stops only the second cursor write.
- A delivery in flight while an update takes a view out of `Views` can write that view's cursor once more after the update deleted it; the next change of `Views` that takes the view in deletes it again, and until then it holds only a recent position.
- The deliveries of every project share one queue and at most 10 workers (above); a project with many slow receivers slows the others.
- No server-sent events; long poll only, for a few consumers per view.
- Webhook secrets are outside the policy's count of secrets in use and its re-wrap; no access-audit entries for webhook changes and no delivery log yet (424-340).
- No SDK, `sform` or admin UI support yet: the generated SDKs gain the operations when they are next generated (424-340 for `sform` and the admin UI); watch clients for the configuration provider and the informers are 424-92 and 424-91.
