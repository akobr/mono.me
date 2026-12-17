# The Exhibition Playground

The exhibition is the live demo of the 2S Platform: the project `fourth-wall` / `toons-and-tyrants`, which anyone with an account joins as a Reader ([access](../Storyteller/access.md#exhibition)). The exhibition playground makes it something to try. A SPA leads a visitor in, four small applications of Fourth Wall Software run on the configuration of the exhibition, and the Director plays scenarios that change one value and show what the applications make of it. It is for a person who wants to see what the platform does before they read how.

**The playground is not deployed yet.** The code, the templates and the workflow are in the repository; production has no `exhibition.2s.42for.net`, and the public pages do not name it. The first deployment is [the runbook](../Deployment/runbook-exhibition.md).

The code is in `src/Platform/Exhibition/` ([its README](../../../src/Platform/Exhibition/README.md)). The catalog of scenarios is in [Scenarios](scenarios.md), a local run in [Running the Exhibition Playground Locally](local-development.md). The design and its decisions are in [the spec](specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md).

- [The parts](#the-parts)
- [The decisions in short](#the-decisions-in-short)
- [The stage](#the-stage)
- [What every service has: `Shared`](#what-every-service-has-shared)
- [What an application has: `Apps.Shared`](#what-an-application-has-appsshared)
- [The contract of the applications](#the-contract-of-the-applications)
- [The four applications](#the-four-applications)
- [The Director](#the-director)
- [The SPA](#the-spa)
- [Security](#security)
- [Tests](#tests)
- [Known limits](#known-limits)

## The parts

```text
                         exhibition.2s.42for.net
                    ┌──────────────────────────────┐
   visitor ───────► │  SPA: wizard, applications,  │
                    │  scenarios                   │
                    └──┬──────────┬──────────────┬─┘
      sign in, join    │          │ read, act    │ catalog and stage (anyone),
      (visitor token)  │          │ (no token)   │ start, put back (visitor token)
                       ▼          ▼              ▼
                 ┌────────┐  ┌───────────┐  ┌──────────┐
                 │ 2S API │  │ cad  crm  │─►│ Director │
                 │        │  │ hr social │  │          │
                 └────────┘  └─────┬─────┘  └────┬─────┘
                      ▲            │ read        │ write
                      └────────────┴─────────────┘
                     five machines, the view "stage"
```

| Part | Project | What it does |
| --- | --- | --- |
| The SPA | `ui/` (`@42for.net/2splatform.exhibition`) | The front door: a wizard that takes a visitor from nothing to a member of the exhibition, then the four applications, then the scenarios |
| `cad`, `crm`, `hr`, `social` | `Apps.Cad`, `Apps.Crm`, `Apps.Hr`, `Apps.Social` (`42.Platform.Exhibition.Apps.<Name>`) | One application backend per Solution. It serves every AppUsage of its Solution as a tenant, reads each tenant's resolved configuration from the platform, and has a few actions whose outcome depends on that configuration |
| The Director | `Director` (`42.Platform.Exhibition.Director`) | Holds the catalog of scenarios and plays one at a time: it writes the changes of a scenario through the API as a machine, holds them for a while, and puts them back |
| `Shared`, `Apps.Shared` | `42.Platform.Exhibition.Shared`, `42.Platform.Exhibition.Apps.Shared` | What all five services share, and what the four applications share on top |
| The Aspire host | `Aspire.Host` (`42.Platform.Exhibition.Aspire.Host`) | The five services and the SPA on one machine, against a platform that runs apart ([local development](local-development.md)) |

How they talk:

- **The SPA to the 2S API**, with the visitor's token: the discovery of the sign-in, the account, the exhibition and its join. Nothing else.
- **The SPA to an application**, without a token: it reads the tenants and sends actions with fixed inputs.
- **The SPA to the Director:** the catalog and the stage without a token, a start and an early restore with the visitor's token.
- **An application to the 2S API**, as its own machine: it lists the AppUsages of its Solution and reads their resolved configurations.
- **An application to the Director**, without a credential: `GET /api/stage`, to learn whether the stage is live and it should read faster.
- **The Director to the 2S API**, as its machine: the writes of the catalog, and nothing else.

Local ports: the Director 5360, `cad` 5361, `crm` 5362, `hr` 5363, `social` 5364, the SPA 5183 (`dev`), 5184 (`dev:mock`) and 4184 (the preview of the e2e tests). The settings of the services live under `Exhibition:` and `Director:`. They are unrelated to the API's own `Exhibition:Organization`, `Exhibition:Project` and `Exhibition:Owner`, which belong to another process.

## The decisions in short

Each is explained in section 1 of [the spec](specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md).

1. **The stage is a view of its own.** The applications read, and the Director writes, the view `stage` of the exhibition's project. The view `default` stays what its seed holds.
2. **One stage, one scenario at a time, for everyone.** A run that one visitor starts is seen by all, and while it plays nobody else can start one.
3. **A scenario is fully described by data.** Each write carries both values: what to apply and what to restore. The Director remembers nothing and needs no store.
4. **No push, no background work, two speeds.** The applications read on demand, at most once per interval for all visitors together. An idle exhibition scales to zero.
5. **Visitors start runs, machines write.** The Director accepts a run only with a valid access token of a signed-in person, and never forwards or stores it. The applications take no token.
6. **The admin UI's WorkOS application is reused.** The SPA takes the client id from `GET v1/auth/configuration`, as the admin UI does.
7. **Its own resource group, deployment identity and Aspire host.** No path leads from the playground to the platform's deployment identity ([decisions](../Deployment/decisions.md#the-exhibition-playground)).

## The stage

The stage is the view `stage` of `fourth-wall` / `toons-and-tyrants`.

- **Who reads.** The four applications, each as a machine with `Annotation.Read` and `Configuration.Read` that is restricted to its Solution (`rst.cad`, `rst.crm`, `rst.hr`, `rst.social`). A visitor is a Reader of every view of the project, so the admin UI shows the stage too, and its comparison of views shows what a scenario changed.
- **Who writes.** Only the Director's machine, with the fixed bodies of the catalog. That machine has `Annotation.Write` and `Configuration.Write` and no restriction to an annotation, because a restricted machine cannot write key/value pairs.
- **How it is seeded.** The operator registers the view with a description of its own and seeds the data set `exhibit` into it once: `2sInitDb seed exhibit --view stage --public-pairs-only`, with the organization, the project and the owner of the exhibition ([data sets](../Storyteller/data-sets.md#the-stage-of-the-exhibition-playground), [runbook, step 1](../Deployment/runbook-exhibition.md#1-the-view-stage-and-its-seed-s1-s73)). `--public-pairs-only` leaves out the one `Standard` pair of the set: no machine of the playground has a secret scope, so the binding `@secret(…)` of LairForce CRM stays as stored either way.
- **The baseline.** The stage is the set plus `Scenarios/_baseline.json`: two writes that clear `ExpiresAt` of `exe.acme.crm.rocket-skates` and `exe.globex.social.doomsday-ux`, so the two AppUsages stay active past the dates of the set. The Director sends them at every start; after the first time they change nothing, and a write that changes nothing writes nothing.
- **How it heals.** Every start of the Director writes the baseline and then restores every scenario of the catalog. So whatever a crash, a scale to zero or a failed run left behind lasts no longer than the next start.
- **What nothing restores.** The Director puts back only what its catalog names. A value that somebody changed by hand elsewhere in the stage stays, with the name of its author in its versions.

## What every service has: `Shared`

`builder.AddExhibitionService()` and `app.UseExhibitionService()` give every service, the Director too:

- **The service defaults.** `AddServiceDefaults()` and `MapDefaultEndpoints()` of `Aspire.ServiceDefaults`, without HTTP logging and without a capture of headers: the Director's requests carry a visitor's token.
- **The order of the middleware:** forwarded headers, the exception handler, the handler of bare status codes, routing, CORS, the rate limiter, then the service's own middleware and its endpoints. So CORS answers a preflight before the limiter counts it, and a `429` carries the CORS headers. The two error handlers stand outside CORS and write only a body.
- **Forwarded headers.** `X-Forwarded-For` only, with `ForwardLimit = 1` and the known proxies and networks cleared. A service is reached only through the Container Apps ingress, which appends the address it saw. So the last entry is the client, whatever the client wrote before it. When ASP.NET Core's own switch `ASPNETCORE_FORWARDEDHEADERS_ENABLED` is on, the service adds no second middleware.
- **CORS.** The origins of `Exhibition:Cors:AllowedOrigins`; the methods `GET` and `POST`; the headers `Content-Type`, `X-Exhibition-Session` and, for the Director only, `Authorization`; a preflight age of one hour; `Retry-After` exposed; no credentials. No origin configured means no cross-origin access.
- **The rate limit.** ASP.NET Core's rate limiter, per client address, in two fixed windows of one minute: reads (`GET`, `HEAD`) and actions (everything else). It counts every request, with or without an endpoint. `GET /` is outside the limit, and a preflight is never counted. It protects the service's own CPU. What bounds the load on the platform is the read intervals of the applications.
- **Errors** are `application/problem+json` (below).
- **One JSON** (`ExhibitionJson`, below), a `TimeProvider`, and `MapExhibitionRoot` for `GET /`.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Exhibition:Cors:AllowedOrigins:<n>` | none | An origin as a browser sends it: scheme, host and port, no path, such as `https://exhibition.2s.42for.net`. An entry that is not an origin stops the service at its start: `*`, a path, an explicit default port. An empty entry is skipped, and a trailing slash is dropped |
| `Exhibition:RateLimit:ReadsPerMinute` | `600` | `GET` and `HEAD` requests of one client address in a minute; at least 1 |
| `Exhibition:RateLimit:ActionsPerMinute` | `30` | Every other request of one client address in a minute; at least 1 |

### Errors

Every error of a service has one shape:

```json
{ "type": "about:blank", "title": "Too Many Requests", "status": 429, "code": "RateLimited", "detail": "That is a lot of requests. Try again in 60 seconds.", "retryAfterSeconds": 60 }
```

- **`code`** is what a client decides by. `type` is always `about:blank`, and `title` is the phrase of the status.
- **`detail`** is a fixed text of the service: never the text of an exception or of the platform's answer, which go to the log only. A request that the server refused to read, such as a body over its limit, is not logged at all: it says nothing about the service.
- **`retryAfterSeconds`** comes with every `429`, next to the header `Retry-After`.
- **A problem can carry more members**, such as `tenantStatus` or `stage`. They are named with their code below.

The pipeline answers these by itself, on every route of every service:

| Status | `code` | When |
| --- | --- | --- |
| `400` | `InvalidInput` | A body that cannot be read |
| `404` | `NotFound` | No route has this address |
| `405` | `MethodNotAllowed` | The route does not take the method |
| `415` | `UnsupportedMediaType` | A bare `415`. An action or a start answers `400` `InvalidInput` instead when its body is not JSON, names a charset other than UTF-8, or is over its limit (16 KB for an action, 4 KB for a start) |
| `429` | `RateLimited` | The rate limit. `retryAfterSeconds` is always `60`: the limiter names the length of its window, not what is left of it |
| `500` | `InternalError` | An exception that nothing caught: "Something broke on our side. It is not you." |
| any other | the phrase of the status in one word | A bare status without a body, such as `Conflict` or `ServiceUnavailable` |

### JSON

- **Members** are camelCase. The keys of a dictionary stay as they are, because they are data: a path of settings, a key.
- **An enum** is its name, a PascalCase word (`Active`, `Applied`), and is never read from a number.
- **A null member is written** (`"error": null`). A member that must be absent is left out instead: the settings that do not apply to a tenant, the members of a result.
- **A time** is UTC in ISO 8601: `2026-12-01T10:00:03Z`, or with exactly three digits of milliseconds (`…03.250Z`).
- **A number** is read only from a number: `"days": "2"` is a `400`.
- **Every answer has `now`**, the time of the service, so the SPA never trusts the visitor's clock. In the answer of an action, `now`, the `startedAt` of a session that the action starts and the times that the action writes are one reading of the clock, taken when the action runs.

## What an application has: `Apps.Shared`

An application is one class that derives from `ExhibitionApp<TSettings, TState>`: its name, its Solution, its default brand color, the empty state of a visitor, what it makes of a tenant's configuration, and its actions. `builder.AddExhibitionApp(new CrmApp())` and `app.UseExhibitionApp()` add everything else. `Program.cs` of an application is these two calls.

### The platform

- **The library.** An application reads through `42.Platform.Storyteller.Hosting`: `IStorytellerCatalog` for its tenants and `IStorytellerDocuments` for their configurations ([Hosting](../Storyteller/hosting.md)).
- **`STORYTELLER_ENDPOINT`** is the base of the API with `/api` (`STORYTELLER_API_URL` is read when it is missing).
- **`STORYTELLER_KEY`** is `@{organization}.{project}.{view}.rst.{solution}`. The organization, the project and the view of every read come from it. A key of another Solution, or one that is no full key, stops the service at its start.
- **The credential** is that of the library's `STORYTELLER_*` variables: an API key locally, a machine federated with the managed identity of the Container App in Azure ([authentication](../Storyteller/authentication.md#azure-managed-identity)). A credential that is set by half stops the service at its start.
- **Without the endpoint or the key** the application starts, says so once in its log with the name of the variable, answers `GET /`, and answers every read with `503` `PlatformUnavailable`.
- **With the endpoint and the key and no credential** the application asks the platform anonymously, gets `401`, and answers `503` the same way. This is the state after the first run of the deployment's template.
- **The library's retries stay on:** three retries, an attempt timeout of 5 seconds and a circuit breaker. They carry a read over a cold start of the API. They also make a read of a platform that cannot be reached take about 10 seconds. A request waits that long only while the application has no earlier answer ([the wait budget](#the-two-read-speeds)).

### The two read speeds

An application reads the platform on demand, never without a request, and at the pace of an interval for all visitors together. The interval depends on whether the stage is live: a run is on stage or the Director prepares the stage, or either ended less than a minute ago.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Exhibition:Refresh:Live:Configuration` | `00:00:03` | How often the configuration of one key is read while the stage is live |
| `Exhibition:Refresh:Live:Tenants` | `00:00:05` | How often the tenants are listed while the stage is live |
| `Exhibition:Refresh:Idle:Configuration` | `00:00:30` | The same for a configuration, otherwise |
| `Exhibition:Refresh:Idle:Tenants` | `00:01:00` | The same for the tenants, otherwise |
| `Exhibition:Refresh:AlwaysLive` | `false` | The stage always counts as live: for a developer without a Director |
| `Exhibition:Refresh:WaitBudget` | `00:00:02` | How long a request waits for a read in flight when an earlier answer of the platform is at hand, counted from the start of that read |
| `Exhibition:Director:Url` | empty | The base address of the Director, an absolute `http` or `https` address without a query. Empty means that the stage is never live |

- **An interval or the budget is a `TimeSpan` text** between one second and one hour. As an environment variable: `Exhibition__Refresh__Idle__Configuration=00:00:30`. A bare `3` is three days to a `TimeSpan`, and stops the application at its start.
- **The pace.** An interval counts from the start of a read, and the next read is due once nine tenths of it have passed (`ReadPace`). So a client that polls at the pace of the interval gets a read with every poll, though its timer is never exactly on time, and the fastest client gets one read in 0.9 intervals. A read that failed is the read of its interval too.
- **The wait budget.** One read is in flight per list and per key, and it belongs to every caller. A request that has an earlier answer at hand waits only until the read is as old as the budget; then it answers from the earlier list or snapshot as it is, and the read goes on for the requests after it. Such a wait does not mark a snapshot stale: only a read that failed does. A request without an earlier answer waits for the end of the read. `GET /api/tenants` waits for the list and then for the configurations, so a platform that is away holds it for two budgets at most.
- **`StageWatch`** learns whether the stage is live from the member `live` of the Director's `GET /api/stage`. It asks at most once in 5 seconds, in the background, with one try and a timeout of 2 seconds, and only while somebody uses the application. A request never waits for the answer: it takes what the last answer said. Without the address, or while the Director does not answer, the stage is not live.
- **`TenantDirectory`** holds the tenants: `IStorytellerCatalog.ListAsync(StorytellerTarget.ExecutionsOf("rst.{solution}").IncludingInactive())`, together with the annotation of the Solution for its title. A read that fails keeps the last good list.
- **`ConfigurationSnapshots`** holds the resolved configuration of each tenant: `IStorytellerDocuments.GetAsync(key)`, at the pace of the interval per key, whatever the number of callers. A snapshot exists only for a key of the directory, and for a key that the application reads for a tenant (the JobInstance of `cad`). A read that fails keeps the last good snapshot and marks it stale; without one, the tenant is listed with its error.
- **The log** has one line when the reads of a key start to fail and one when they work again, not one per read.

What this costs the platform is in [Known limits](#known-limits).

### Reading a document

`ConfigurationReader` reads a resolved document by a path of member names in dots: `String("crm.tickets.prefix")`, `Int`, `Long`, `Number`, `Bool`, `Strings`, `Has`. Nothing throws on a document.

- **Nothing** is a member that is missing, null or of another type, and a string that starts with `@`: a binding that the platform left as text, as a secret is for a machine without the right to read it.
- **A whole number** may arrive as a decimal: a math binding answers `27.0`, which reads as `27`. `27.5` is nothing for `Int`.

### Sessions

`SessionStore<TState>` keeps the state of one visitor in one tenant, in memory.

- **The key** is the header `X-Exhibition-Session`, a GUID that the SPA makes, together with the tenant. The header is one GUID in its usual 36-character form; anything else is `400`.
- **Only an action that is done creates or changes an entry.** A read never does, and neither does a refused action or a wrong input. A read with an unknown session answers the empty state, with `startedAt` null.
- **An entry goes** when it was not used for 20 minutes; a read with its header counts as use. The store holds at most 2,000 entries, and the least recently used one goes first.
- **Visitors never see each other's state**, and nothing a visitor types is stored: every action takes a fixed input.

## The contract of the applications

These hold for the four applications and are what the SPA is built against.

### The endpoints of an application

| Route | Answer |
| --- | --- |
| `GET /` | `{ "app", "solution", "version" }`, without a read of the platform. The SPA wakes a sleeping application with it |
| `GET /api/app` | The application, its Solution, where it reads and how often; `503` while the Solution was never read |
| `GET /api/tenants` | `{ "tenants": [ … ], "live", "now" }`: every tenant with its view; `503` only when the tenants cannot be listed and no list is cached |
| `GET /api/tenants/{key}/configuration` | `{ "key", "version", "etag", "readAt", "stale", "content", "now" }`: the resolved document of the tenant as the application read it; `503` when it has none |
| `POST /api/tenants/{key}/{action}` | An action of the application |

- **`{key}`** is the annotation key with its dots (`exe.acme.crm.rocket-skates`), matched exactly against the cached directory. Any other key is `404` `TenantNotFound` without a call of the platform, also when the directory is due for a read. So a caller never chooses what the platform is asked for.
- **The header `X-Exhibition-Session`** is required on a `POST` and optional on a `GET`.

`GET /api/app` of `crm`:

```json
{
  "app": "crm",
  "solution": {
    "key": "rst.crm",
    "title": "CRM",
    "description": "**Customer Relationship Management.** …",
    "values": { "acronym": "CRM", "fullName": "Customer Relationship Management", "productOwner": "Dale Closer" }
  },
  "stage": { "organization": "fourth-wall", "project": "toons-and-tyrants", "view": "stage" },
  "refresh": { "live": false, "liveConfigurationSeconds": 3, "idleConfigurationSeconds": 30 },
  "now": "2026-12-01T10:00:00Z"
}
```

An application that has fixed lists for a visitor to pick from publishes them as one more member, `choices`, between `refresh` and `now`. Only `social` has one (its canned messages); for the others the member is absent. The plan had no such member; it is there so that the SPA keeps no copy of a list.

### The tenant view

One shape for the four applications:

```json
{
  "key": "exe.acme.crm.rocket-skates",
  "company": "acme",
  "application": "crm",
  "department": "rocket-skates",
  "title": "BoomDesk for Rocket Skates",
  "status": "Active",
  "labels": ["production", "renewal-due"],
  "read": { "version": 1, "etag": "W/\"0593f9ff7a8cb9f74e8e125e73f523fa\"", "readAt": "2026-12-01T10:00:00Z", "stale": false, "error": null },
  "settings": {
    "application": { "name": "BoomDesk", "version": "3.14.0", "url": "https://boomdesk.acme.example/v2" },
    "branding": { "primaryColor": "#E8412C", "tagline": "Quality products. Questionable outcomes." },
    "support": { "tier": "platinum", "responseMinutes": 60 },
    "features": ["accounts", "contacts", "…"],
    "tickets": { "prefix": "BOOM", "numberFormat": "BOOM-000000", "…": "…" },
    "customers": { "singleCustomerMode": true, "customerOfRecord": "A. Coyote, Super Genius" },
    "seats": 23
  },
  "state": { "startedAt": null, "tickets": [] }
}
```

- **`company`, `application` and `department`** are the three names of the key, `exe.{company}.{application}.{department}`. `application` is the segment that names the Solution (`crm`); the name of the product is `settings.application.name`.
- **`status`** is `Active`, `Disabled`, `Scheduled` or `Expired`, told for the time of the answer.
- **`read`** says how the application read the tenant's configuration. `version` is the version of the tenant's own document: it does not move when an ancestor, an annotation or a pair changes. `etag` marks what was read.
- **A stale tenant** has `"stale": true` and an `error` (`{ "code", "message" }`), the failure of the latest read, and keeps its `version`, `etag`, `readAt` and `settings`. A tenant is stale too while another document that the application reads for it fails (the JobInstance of `cad`).
- **A tenant that was never read** has no `settings` member, and `"read": { "version": null, "etag": null, "readAt": null, "stale": false, "error": { … } }`.
- **`read.error.code`** is one of four codes of the application, decided by the platform's status. The platform's own body, message and `ErrorCode` are not passed on.

| `read.error.code` | The platform | `message` |
| --- | --- | --- |
| `PlatformUnavailable` | No answer, a timeout, an open circuit, `408`, `429`, `5xx` | "The platform did not answer. The application keeps asking." |
| `PlatformRefused` | `401` or `403` | "The platform did not let the application read. Its machine is missing or may not read here." |
| `PlatformNotFound` | `404` | "The platform does not have what the application asked for." |
| `ConfigurationUnresolved` | `422` | "The platform could not resolve this configuration. One of its bindings does not evaluate." |

- **`settings`** is what the application made of the configuration: the common settings first, then its own. A setting that does not apply to the tenant's Application is absent, not null. The paths of `settings` are part of the contract: the scenarios name them (`tickets.prefix`), and `status` is a reserved path for the tenant's status, so no setting has that name.
- **`state`** is the visitor's state in the tenant. `startedAt` is null until the visitor's first action that was done. In `state`, nulls are written.

### The common settings

| `settings` | From the resolved document |
| --- | --- |
| `application.name`, `application.version` | `application.name`, `application.version` |
| `application.url`, `application.workspace`, `application.licenseServer` | `application.url`, `.workspace`, `.licenseServer`: an Application has one of them, and the others are absent |
| `branding.primaryColor` | `branding.primaryColor`, only when it is `#RRGGBB`; otherwise the application's own color: `#4A5A6A` (`cad`), `#2F6FDE` (`crm`), `#2E8B57` (`hr`, `social`) |
| `branding.tagline` | `branding.tagline` |
| `support.tier`, `support.responseMinutes` | `solution.supportTier`, `solution.sla.responseMinutes` |
| `features` | `features`; an empty array without one |

### Actions

An action answers its result and the tenant's new state:

```json
{
  "outcome": "Done",
  "result": {
    "number": "BOOM-000001", "category": "failed-to-stop", "priority": "critical",
    "queue": "propulsion-incidents", "escalateTo": "Rhoda Rocket",
    "respondWithinMinutes": 60, "autoReply": "We're sorry the product did not work as expected. …"
  },
  "state": { "startedAt": "2026-12-01T10:00:00Z", "tickets": [ { "number": "BOOM-000001", "category": "failed-to-stop", "priority": "critical", "createdAt": "2026-12-01T10:00:00Z" } ] },
  "now": "2026-12-01T10:00:00Z"
}
```

- **A refusal is not an error.** An action that the configuration refuses (a feature that is off, a quota or a limit that is reached, not enough leave) answers `200` with `{ "outcome": "Refused", "reason": "…", "state": { … }, "now" }` and no `result`. The state is unchanged.
- **`409` is only `TenantInactive`:** the application does not work for an AppUsage that is disabled, scheduled or expired.
- **A wrong input is `400`**, whatever the configuration says: an input is the id of something on a list of the application or of the tenant's settings, matched exactly and with its case.
- **In a result**, a member without a value is absent.
- **The checks run in this order**, and each one ends the request: the tenant (`404`), its status (`409`), the session header (`400`), the body (`400`), the tenant's settings (`503`). Then the action runs.

| Status | `code` | When |
| --- | --- | --- |
| `404` | `TenantNotFound` | No tenant of the application has the key |
| `409` | `TenantInactive` | The tenant is not `Active`. One more member, `tenantStatus`, says what it is: `Disabled`, `Scheduled` or `Expired` |
| `400` | `InvalidInput` | The session header is missing on a `POST` or is not one GUID; the body is not the JSON of the action, names a charset other than UTF-8 or is over 16 KB; the input is not on the list |
| `503` | `PlatformUnavailable` | The application has nothing to answer from. `detail` is one of the four messages above, or "This application is not connected to the platform yet." without an endpoint or a key |
| `429` | `RateLimited` | The rate limit of `Shared` |
| `404` | `NotFound` | An action that the application does not have |

## The four applications

Each service is `Microsoft.NET.Sdk.Web`, references `Apps.Shared`, and builds its container image with the SDK (`dotnet publish -t:PublishContainer`): `akobr/2s-exhibition-{name}` on `noble-chiseled`, with the label `org.opencontainers.image.source` and `InvariantGlobalization`.

### `crm`: BoomDesk and LairForce CRM

Tenants: `exe.acme.crm.rocket-skates`, `exe.acme.crm.tunnel-painting` (BoomDesk), `exe.globex.crm.talent-acquisition` (LairForce CRM).

| `settings` | From |
| --- | --- |
| `tickets.prefix`, `tickets.numberFormat` | `crm.tickets.prefix`, `crm.tickets.numberFormat` |
| `tickets.categories` | `crm.ticketCategories`; for LairForce CRM `crm.candidates.stages`. Always an array |
| `tickets.queue`, `tickets.escalateTo` | `crm.routing.defaultQueue`, `crm.routing.escalateTo` |
| `tickets.priority` | `crm.routing.priority`, by default `normal`. Only Rocket Skates has a rule for one |
| `tickets.autoCloseAfterMinutes`, `tickets.autoReply`, `tickets.digest` | `crm.autoClose.afterMinutes`, `crm.reviews.autoReply`, `crm.notifications.digest` |
| `customers.singleCustomerMode`, `customers.customerOfRecord` | `crm.customers.*` (BoomDesk) |
| `ransom.currency`, `ransom.defaultAmount` | `crm.ransom.*` (LairForce CRM); the amount is beyond 32 bits |
| `threats.tectonicDisruption` | `crm.threats.tectonicDisruption.enabled` (LairForce CRM) |
| `seats` | `appUsage.seats` |

`state.tickets` keeps the last ten tickets of the session, the oldest first: `{ "number", "category", "priority", "createdAt" }`.

- **`POST /api/tenants/{key}/tickets`** with `{ "category" }`, one of `tickets.categories`. The ticket gets the next number of the session in the tenant, in `tickets.numberFormat`: the last run of zeros is the counter (`BOOM-000001`). The counter goes on when the format changes (`BOOM-000001`, then `KABOOM-000002`). The result has `number`, `category`, `priority`, `queue`, `escalateTo`, `respondWithinMinutes` (`support.responseMinutes`) and `autoReply`; a ticket of LairForce CRM has no `queue`, `escalateTo` or `autoReply`. Another category is `400`. The action has no refusal.
- **`POST /api/tenants/{key}/tectonic-disruption`**, without a body. Done only where `threats.tectonicDisruption` is true: `{ "magnitude": 4.2, "platesMovedCentimeters": 4, "message": "…" }`. Refused for a BoomDesk tenant, which has no such threat, and where the setting is false.

### `hr`: ToonDayHR and HammockHR

Tenants: `exe.acme.hr.anvil-logistics`, `exe.acme.hr.rocket-skates`, `exe.acme.hr.tunnel-painting` (ToonDayHR), `exe.globex.hr.talent-acquisition` (HammockHR).

| `settings` | From |
| --- | --- |
| `leave.baseDays`, `leave.bonusDays`, `leave.totalDays`, `leave.carryOver` | `hr.leave.*`. `totalDays` is a whole number; the document has `27.0` |
| `payroll.cycle`, `payroll.payday`, `payroll.currency`, `payroll.bonusDelivery` | `hr.payroll.*`; `bonusDelivery` only for HammockHR |
| `reviews.frequency` | `hr.reviews.frequency` |
| `onboarding.checklist`, `onboarding.durationDays` | `hr.onboarding.*`. `durationDays` may be a fraction (`0.5` for HammockHR) |
| `survival.enabled`, `survival.livesPerEmployee`, `survival.resetCycle`, `survival.alertAfterLosses`, `survival.alertChannel` | `hr.survivalTracking.*` (ToonDayHR) |
| `reconstitution.methods`, `reconstitution.maxPerDay`, `reconstitution.requiresForm` | `hr.reconstitution.*` (ToonDayHR) |
| `relocation.package`, `relocation.includes`, `relocation.quarterlyTarget` | `hr.relocation.*` (HammockHR) |
| `dressCode.default`, `dressCode.neckties`, `dressCode.shoes` | `hr.dressCode.*` (HammockHR) |
| `riskProfile`, `seats` | `appUsage.riskProfile`, `appUsage.seats` |

`state.employees` is a fixed roster of four per tenant, with names in the code: `{ "id", "name", "role", "livesLost", "leaveDaysTaken" }`. `state.reconstitutionsToday` counts the incidents of the session in the tenant. "Today" is the session: the count does not start anew at midnight. Hearts are not in the state: an employee has `survival.livesPerEmployee` minus `livesLost` lives left, so a change of the setting shows at the next poll.

- **`POST /api/tenants/{key}/incidents`** with `{ "employee" }`, the id of one of `state.employees`. The employee loses a life. The result has `employee`, `name`, `livesLost`, `livesLeft`, `alert`, `alertChannel` (only with an alert), `method`, `form` and `message`. The alert is true for every loss from `survival.alertAfterLosses` on. The method is the one of `reconstitution.methods` whose turn it is. Refused, in this order: the tenant has no survival tracking (HammockHR); `survival.enabled` is not true; the employee has no life left; `reconstitutionsToday` reached `reconstitution.maxPerDay`.
- **`POST /api/tenants/{key}/leave-requests`** with `{ "employee", "days" }`, days from 1 to 60 as a whole JSON number. Done while the days taken stay within `leave.totalDays`; the result has `employee`, `name`, `days`, `leaveDaysTaken`, `leaveDaysLeft`, `totalDays` and `message`. Refused beyond, with the days that are left and the total in the reason, and where the configuration sets no total.

### `cad`: LooneyCAD

Tenant: `exe.acme.cad.anvil-logistics`. The application also reads the JobInstance `uxe.acme.cad.anvil-logistics.gravity-suspension-worker`, by the rules of the tenant's own document, and shows it as `settings.job`.

| `settings` | From |
| --- | --- |
| `units`, `precisionMm` | `cad.units`, `cad.precisionMm` |
| `simulation.gravity`, `.friction`, `.structuralIntegrity`, `.looseObjectScan`, `.ledgeDetectionCm` | `cad.simulation.*`. `gravity` is `0` at the baseline |
| `rendering.engine`, `.maxSamples`, `.outlines`, `.style`, `.speedLines` | `cad.rendering.*` |
| `exportFormats`, `projects`, `collaboration.maxEditors` | `cad.export.formats`, `cad.projects`, `cad.collaboration.maxEditors` |
| `catalogParts` | `cad.catalogParts`. Always an array |
| `physics.gravity`, `physics.gravityDelayMs` | `physics.*`. `physics.gravity` is a text (`optional`) |
| `inventory.anvilStockTons`, `inventory.reorderAtTons` | `inventory.*` |
| `safety.hazardLevel`, `safety.mandatoryGear` | `toonSafety.*` |
| `job.scan.objects`, `job.scan.minWeightKg`, `job.scan.intervalSeconds`, `job.suspend.until`, `job.suspend.hangTimeMs`, `job.onTimeout` | `job.*` of the JobInstance |

- **While the JobInstance cannot be read**, the tenant's `read` is stale with that failure, though its own document is fresh. `settings.job` is absent when the JobInstance was never read, and keeps its old values otherwise. Without `settings.job` the worker holds nothing.
- **`GET /api/tenants/{key}/configuration`** returns the tenant's own document. The JobInstance's document is not served.

`state.simulations` keeps the last five results, the oldest first.

- **`POST /api/tenants/{key}/simulations`** with `{ "part" }`, one of `catalogParts`. The application drops the part off a ledge. A table in the code gives each part a kind and a weight. The worker holds the part when its kind is in `job.scan.objects` and its weight is at least `job.scan.minWeightKg`, for `job.suspend.hangTimeMs`. After that, or at once for a part that is not held, the part falls when `simulation.gravity` is above 0, and drifts off the ledge otherwise.
- **The result** has `part`, `kind` (`anvil`, `piano`, `safe`, `boulder` or `other`), `weightKg`, `suspended`, `hangTimeMs` (0 when not held), `falls`, `fallMs` (only when it falls: the time of a fall from 20 meters, `2019` at a gravity of 9.81), `drawing` (`style`, `outlines`, `speedLines`, from `rendering`) and `verdict`, one of four fixed sentences. The service answers at once and never waits; the SPA plays the times.
- **At the baseline** five of the six parts hang 3 seconds and drift off. The dehydrated boulder weighs 2 kg in the table, below the 100 kg of the worker's scan, so the worker ignores it.
- **The action has no refusal.** A part outside `catalogParts` is `400`.

### `social`: ScorpioSlack

Tenants: `exe.globex.social.doomsday-ux`, `exe.globex.social.talent-acquisition`. Each tenant is a channel.

| `settings` | From |
| --- | --- |
| `channel`, `members` | `appUsage.channel`, `appUsage.members` |
| `channels.defaults` | `social.channels.defaults` |
| `messages.maxLength`, `messages.editWindowMinutes` | `social.messages.*` |
| `moderation.profanityFilter` | `social.moderation.profanityFilter` |
| `gifs.enabled`, `gifs.rating`, `gifs.favourites` | `social.gifs.*` |
| `gifs.quotaPerDay` | `appUsage.teamBuilding.gifQuotaPerDay` |
| `countdown.title`, `countdown.endsAt`, `countdown.message` | `social.countdown.*` |
| `pinned` | `social.pinned` |
| `poll.enabled`, `poll.question` | `social.polls.*`. Only `doomsday-ux` has a poll |
| `icebreaker` | `appUsage.teamBuilding.icebreaker` |
| `reactions.default` | `social.reactions.default` |
| `welcomeMessage` | `lairCompliance.welcomeMessage` |

- **A part of the settings** (`channels`, `messages`, `moderation`, `gifs`, `countdown`, `poll`, `reactions`) is present only when at least one of its values was read. The answer never has an empty object.
- **`countdown.endsAt`** is the text of the document, kept only when it is an ISO 8601 time with its zone. The template sets it seven days from the read, so it moves with every read: leave it out of every comparison.

`state.messages` keeps the last twenty messages of the session, the oldest first: `{ "id", "text", "masked", "at" }`. `state.gifsToday` counts the GIFs of the session. `state.votes` is `{ "a", "b", "mine" }`: the session's one vote.

- **`GET /api/app`** has `choices.messages`: the five canned messages, each `{ "id", "text", "rude" }`, with the text as written. One is rude, the way a cartoon is rude.
- **`POST /api/tenants/{key}/messages`** with `{ "message" }`, the id of a canned message. The rude word is masked while `moderation.profanityFilter` is true. The result has `id`, `text`, `masked`, `channel` and `reaction`. Refused when the text is longer than `messages.maxLength`.
- **`POST /api/tenants/{key}/gifs`** with `{ "gif" }`, one of `gifs.favourites`. The result has `gif`, `rating`, `postedToday`, `quotaPerDay` and `remaining`. Refused when `gifs.enabled` is false, and when the session's count reached `gifs.quotaPerDay`.
- **`POST /api/tenants/{key}/poll-votes`** with `{ "option" }`, `a` or `b`. The result has `option`, `previous` (absent with a first vote), `question` and `message`. A second vote moves the vote. Refused where the tenant has no poll, and where `poll.enabled` is not true.

## The Director

An ASP.NET Core service on `Shared`, `src/Platform/Exhibition/Director/src`: `Catalog/` (the files and their rules), `Staging/` (the stage and a run), `Writing/` (the machine and its writes), `Visitors/` (the tokens), `Endpoints/` and `Hosting/` (the settings).

### The catalog

Each scenario is a JSON file of `Director/src/Scenarios/`, embedded in the assembly with `_baseline.json` and `_order.json`. The Director reads and checks the catalog when it starts, and stops with the file and the rule when something is wrong. [Scenarios](scenarios.md) has the ten scenarios, the shape of a file and every rule.

### The stage and a run

All state is in one object behind one lock, in the memory of one process. That is why the Director runs with at most one replica.

- **The stage** is `Preparing` from the start of the process until the first restore of the catalog has ended, then `Free` or `Busy`. It is `Busy` from the start of a run until the run has left the stage.
- **A run** is `Applying`, then `Applied` for the hold, then `Restoring` and `Restored`; or `Failed`.
- **A step** is `Pending`, `Sending`, `Done` or `Failed`. A `Refused` step that the platform refused is `Done`.

What happens, in order:

1. **Start.** The Director first restores the scenario, the last step first. On a clean stage that writes nothing; on a stage that is off its baseline it heals it, so the run starts from the values that its effects name. A run whose scenario cannot be put back first ends as `Failed` without a step sent.
2. **The steps** are sent in order. The answer of an `Accepted` step must be a `2xx`, and the answer of a `Refused` step a `409`.
3. **A step that fails** stops the run. The Director restores the whole scenario, every step with a restore in reverse order, the failed one included: a write can fail after it was stored. The run is `Failed` with the step's error.
4. **Hold.** After the last step the run is `Applied` for the scenario's `holdSeconds`. The person who started it can restore earlier.
5. **Restore.** The `restore` of every step, in reverse order. The run is `Restored`.
6. **The end.** The run leaves `run` and is the first of `recent`, which holds five runs. The stage is `Free`.

- **Attempts of a write.** One attempt ends after 30 seconds. An attempt without a lasting answer (a network error, a timeout, `408`, `429`, `5xx`) is sent again twice, after 1 and 2 seconds. The restore of a run, and every write of a start of the service, is then sent again every 15 seconds for as long as the stage stays busy. A step of a run, and the restore before its steps, is not: the third attempt is the answer. Every write is idempotent.
- **An answer that is final.** `401` or `403` closes the whole stage: the machine may not write, and nothing can be played or put back. Any other `4xx` that the step does not ask for is logged as an error, and the scenario rests: it is unavailable until the next start of the Director, and the stage is free for the others. A scenario also rests when the platform takes a write that it had to refuse.
- **The HTTP clients.** The SDK's clients of the Director do not carry the resilience handler of the service defaults, whose attempt timeout would drop the answer of a write that the API still completes. The retries above are the Director's own.
- **Start of the service.** The baseline, then the restore of the whole catalog, each write sent until it has an answer. So the stage stays `Preparing` while the platform is away. A baseline write that the platform turns down for good is only logged.
- **The repeat.** At a new revision the old replica runs until the new one is ready, and may still write. So the new process restores the catalog once more, 90 seconds after its start. While it does, the stage is `Preparing` again for a moment. When a run is on stage at that second, the repeat waits for a free stage. A stage that `401` or `403` closed opens again when the repeat goes through.
- **Stop of the service.** The Director refuses new runs and puts back the run on stage, whatever its state, within the grace period of 30 seconds.
- **Without a machine** (no endpoint, or no credential variable) the Director starts with a `Free` stage, serves its catalog with every scenario unavailable, and answers a start with `503`.

The error of a failed run is `{ "step", "code", "message" }`; `step` is null when it was not a step.

| `error.code` | Meaning | Afterwards |
| --- | --- | --- |
| `StepRejected` | The platform turned the write of a step down | The scenario is put back and rests |
| `StepNotRefused` | The platform took a write that it had to refuse | The scenario is put back and rests |
| `PlatformUnavailable` | The platform did not answer, also after the attempts were sent again | The scenario is put back and stays playable |
| `PlatformDenied` | The platform no longer lets the machine write (`401`, `403`) | The stage is closed |
| `StageNotReset` | The restore before the run was turned down | No step was sent; the scenario rests |
| `RestoreRejected` | The platform turned a restore down | The scenario rests; `restoredAt` stays null |

### The endpoints of the Director

| Route | Access | Answer |
| --- | --- | --- |
| `GET /` | anyone | `{ "app": "director", "version" }` |
| `GET /api/scenarios` | anyone | The catalog as it will be played |
| `GET /api/stage` | anyone | The stage |
| `POST /api/runs` with `{ "scenario" }` | a visitor | `201` at once, with the run in `Applying` |
| `POST /api/runs/{id}/restore`, without a body | the visitor who started it | `202`, with the run in `Restoring` |

The three `GET` routes take no credential and never look at an `Authorization` header. `GET /api/scenarios` and `GET /api/stage` answer with `Cache-Control: no-store`.

`GET /api/scenarios`:

```json
{
  "stage": { "organization": "fourth-wall", "project": "toons-and-tyrants", "view": "stage" },
  "scenarios": [
    {
      "id": "kaboom", "title": "Rename the tickets", "teaser": "BOOM is fine. KABOOM is better.", "story": "…",
      "level": "Application", "summary": "…", "holdSeconds": 60, "available": true, "unavailable": null,
      "steps": [
        {
          "id": "prefix", "title": "…", "explain": "…", "outcome": "Accepted",
          "apply": {
            "method": "PATCH",
            "path": "/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm",
            "contentType": "application/json-patch+json",
            "body": [ { "op": "replace", "path": "/crm/tickets/prefix", "value": "KABOOM" } ]
          },
          "restore": { "method": "PATCH", "path": "…", "contentType": "…", "body": [ … ] },
          "effects": [ … ]
        }
      ],
      "admin": [ { "label": "Compare the stage with default", "path": "modeling/compare?key=usg.acme.crm&to=default" } ]
    }
  ],
  "now": "2026-12-01T10:00:00Z"
}
```

- **The order** is that of `_order.json`; the first scenario is the one that the wizard plays.
- **`unavailable`** is the reason in words, or null. It is set with `"available": false`: for one scenario that rests, and for every scenario when the Director has no machine or the stage is closed.
- **`path`** is below the base of the API, without `/api`.
- **A `Refused` step** has `"restore": null` and `"effects": []`.

`GET /api/stage`:

```json
{
  "state": "Busy",
  "live": true,
  "run": {
    "id": "0f8fad5bd9cb469fa16570867728950e", "scenario": "kaboom", "state": "Applied", "restoring": false,
    "startedAt": "2026-12-01T10:00:00Z", "appliedAt": "2026-12-01T10:00:00.360Z",
    "restoresAt": "2026-12-01T10:01:00.360Z", "restoredAt": null,
    "error": null,
    "steps": [
      {
        "id": "prefix", "outcome": "Accepted", "state": "Done",
        "apply": {
          "request": { "method": "PATCH", "path": "…", "contentType": "application/json-patch+json", "body": [ … ] },
          "response": { "status": 200, "code": null, "message": null },
          "durationMs": 180, "attempts": 1, "version": 2, "at": "2026-12-01T10:00:00.180Z"
        },
        "restore": null
      }
    ]
  },
  "recent": [ ],
  "now": "2026-12-01T10:00:30Z"
}
```

- **`state`** is `Preparing`, `Free` or `Busy`.
- **`live`** is true while the stage is `Busy` or `Preparing`, and until 60 seconds after a run or a preparation ended: the one at the start, and its repeat 90 seconds later. The applications read at their fast intervals while it is, so they show soon what a run changed and what a start of the Director put back. A Director without a machine prepares nothing, so its stage is not live.
- **A run** has the same shape in `run`, in `recent`, as the `201` and as the `202`. Its `id` is 32 hexadecimal characters. A run leaves `run` and appears in `recent` in the same answer, so a client follows a run by its id, in `run` and then in `recent`.
- **`restoring`** is true while restores are on their way: in the state `Restoring`, and for a `Failed` run whose restore is still tried.
- **`restoresAt`** is set once the run is `Applied`. **`restoredAt`** is set when everything was put back, also for a `Failed` run.
- **The record of a write** (`apply`, `restore`) is the last attempt: what was sent and what came back. A `DelegatingHandler` on the SDK's client takes the method, the path, the content type and the body from the real request, and never reads a header.
- **`response.status`** is the HTTP status, or `0` when no answer came; `code` is then `Timeout`, `Unreachable` or `Failed`. Otherwise `code` is the platform's `ErrorCode`, or null.
- **`response.message`** is null except for the `409` of a `Refused` step, which is the point of that step. It is the platform's `Message` and, when a schema refused the write, the first error of the schema after it, in the platform's own words, cut to 300 characters: `One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig`.
- **`version`** is the new version of a configuration, for a `2xx` of a configuration patch only.
- **Whose run it is** is not in the stage. The Director decides by the token.

Problems of the two `POST` routes:

| Status | `code` | When | Route |
| --- | --- | --- | --- |
| `401` | `Unauthorized` | No token, or one that the Director does not accept; with the header `WWW-Authenticate: Bearer` | both |
| `400` | `InvalidInput` | The body names no scenario | start |
| `404` | `ScenarioNotFound` | The catalog has no scenario of that id | start |
| `503` | `PlatformUnavailable` | The Director has no machine; the stage is closed; the service is stopping; or the keys of the visitors' tokens cannot be read | both |
| `409` | `StageBusy` | Another run is on stage, or the stage is `Preparing`. One more member, `stage`, is the whole answer of `GET /api/stage` | start |
| `409` | `ScenarioUnavailable` | The scenario rests until the next start of the Director | start |
| `429` | `DailyLimit`, `ScenarioLimit`, `VisitorLimit`, `TooSoon` | A limit of starts, with `retryAfterSeconds` | start |
| `403` | `NotYours` | Another visitor started the run | restore |
| `409` | `RunNotApplied` | The run is not held on stage: it is not applied yet, it is being put back, it is over, or it never was | restore |

- **The checks of a start run in this order:** `401`, `400`, `404`, `503`, `409` `StageBusy`, `409` `ScenarioUnavailable`, then the limits. The token is checked before the body, so a caller without a token learns nothing but `401`.
- **The limits answer the longest closure first:** `DailyLimit`, `ScenarioLimit`, `VisitorLimit`, `TooSoon`. Only a start that was accepted counts.

### Visitors

- **The token goes only with the two `POST` routes:** `Authorization: Bearer <the access token of the 2S Platform>`. It is validated by the API's own rules ([How AuthKit tokens are checked](../Storyteller/authentication.md#how-authkit-tokens-are-checked)):
  - RS256 only, a clock skew of 30 seconds, `exp` required;
  - the exact issuer `Director:Visitors:Issuer` (only a trailing slash may differ);
  - one of `Director:Visitors:Audiences`;
  - a subject that starts with `user_`;
  - no top-level `act` in the payload, whatever its value (a WorkOS impersonation).
- **The keys** come from the bare key set `Director:Visitors:JwksUri`, by default `https://api.workos.com/sso/jwks/{Director:Visitors:ClientId}`. The set is kept, read again from time to time, and read again when a token names a key that it does not have. One read takes at most 10 seconds and is not retried. When the keys cannot be read, the answer is `503`, not `401`.
- **Any signed-in person may start a run.** The Director does not check the membership of the exhibition.
- **The token is never logged, stored or sent on.** The Director calls the platform only as its machine. Of a visitor it keeps a hash of the subject, keyed with a salt that is made at the start and lives in the memory of the process: for the restore and the limits. Of a refused token the log has one word, in at most one line a minute: the reason of the latest refusal and the number of refusals since the line before.
- **Outside Development** the Director refuses to start without an issuer, a key source and an audience.
- **Open mode.** `Director:Visitors:Mode` `Open` accepts every caller as one visitor, and looks at no token. So anybody can put any run back, and the limits of one visitor count for all. The Director refuses to start with it outside the Development environment, and when `CONTAINER_APP_NAME`, `KUBERNETES_SERVICE_HOST` or `WEBSITE_SITE_NAME` is set.

### Limits

| Setting | Default | Meaning |
| --- | --- | --- |
| `Director:Limits:SecondsBetweenStarts` | `20` | Between any two starts, whoever starts them; `0` turns it off |
| `Director:Limits:RunsPerVisitorPerHour` | `10` | Starts of one visitor in a sliding hour |
| `Director:Limits:RunsPerScenarioPerDay` | `20` | Starts of one scenario in a day of UTC |
| `Director:Limits:RunsPerDay` | `100` | Starts in a day of UTC |

- **The counters live in the memory of one process.** They start again after a scale to zero or a new revision.
- **What they bound.** They slow an abuser down, and are no bound across restarts.
- **What bounds the stage** is that one run plays at a time, that a run needs a signed-in account, and that the versions it adds expire after 365 days: two per patched configuration and run.
- **A reached daily limit** closes **Start** for everyone until the next day of UTC or the next start of the Director.

### The machine

The Director binds the credential of the `STORYTELLER_*` variables to the organization and the project of `Director:Stage` and registers the SDK's clients (`42.Platform.Storyteller.Sdk.NSwag`) with it.

- **Its scopes** are `Annotation.Write` and `Configuration.Write`, with no restriction to an annotation: a restricted machine cannot write key/value pairs, and one scenario changes a pair.
- **Its reach** is every view of the exhibition's project: patches of annotations, writes of configurations, deletes and restores of versions, writes and soft deletes of public pairs. No secret, no schema, no template, no management operation, and no other project.
- **`default` is never written** by the Director's code and by its refusal of that view, not by privilege: the platform has no narrower right. Outside Development the Director refuses to start when `Director:Stage:View` is `default`, and the deployment's template refuses the same value.
- **What it sends** is three calls, with the bodies of the catalog:

| `kind` | Call | Content type |
| --- | --- | --- |
| `ConfigurationPatch` | `PATCH v1/{organization}/{project}/{view}/configuration/{key}` | `application/json-patch+json` |
| `AnnotationPatch` | `PATCH v1/{organization}/{project}/{view}/annotations/{key}` | `application/merge-patch+json` |
| `KeyValueSet` | `PUT v1/{organization}/{project}/{view}/key-values/{key}` | `application/json` |

### Settings of the Director

| Setting | Default | Meaning |
| --- | --- | --- |
| `Director:Stage:Organization` | `fourth-wall` | The organization of the stage. A name of letters, digits, dots, hyphens and underscores |
| `Director:Stage:Project` | `toons-and-tyrants` | The project of the stage |
| `Director:Stage:View` | `stage` | The view that the Director writes. Outside Development `default` stops the service |
| `Director:Visitors:Mode` | `Token` | `Token`, or `Open` for a developer's machine |
| `Director:Visitors:Issuer` | empty | The exact issuer of the visitors' tokens; an absolute `https` URL; required outside Development |
| `Director:Visitors:Audiences:<n>` | none | A token must carry one of them; at least one outside Development. A blank entry stops the service |
| `Director:Visitors:ClientId` | empty | The WorkOS client, which names the key set `https://api.workos.com/sso/jwks/{ClientId}` |
| `Director:Visitors:JwksUri` | empty | The key set; wins over `ClientId`. `https`, or `http` to localhost or a loopback address |
| `Director:Limits:*` | above | The limits of starts |
| `Exhibition:Cors:AllowedOrigins:<n>`, `Exhibition:RateLimit:*` | of `Shared` | The SPA's origin is needed for its calls |
| `STORYTELLER_ENDPOINT` and a credential | none | The machine. Without either the Director serves its catalog and answers a start with `503`. A credential that is set by half, or an endpoint that breaks the URL rule of the platform's clients, stops the service |

- **In Development** with the mode `Token` and no visitor settings, the Director starts and refuses every token.
- **Fixed in the code** (`Staging/StageTiming.cs`): the retry waits of 1 and 2 seconds, the pace of a restore of 15 seconds, the attempt timeout of 30 seconds, the repeat 90 seconds after the start, the 60 seconds of `live` after a run or a preparation, the grace of 30 seconds at a stop, and the five recent runs.

## The SPA

`src/Platform/Exhibition/ui/src`, the package `@42for.net/2splatform.exhibition`, on the stack and the versions of the admin UI: Vue 3.5, Vite, Vue Router (file based), Nuxt UI 4 with `primary: 'purple'` and `neutral: 'zinc'`, Pinia, TanStack Query, Zod, `@workos-inc/authkit-js`, and the TypeScript SDK as a `file:` dependency. It has no telemetry. [Its README](../../../src/Platform/Exhibition/ui/README.md) has the scripts, the session store's members, how a page of an application is written and how to add a backend to the mock.

### Configuration

One build serves every environment. At its start the app reads `/app-config.json`, which the deployment writes, and falls back to the `VITE_*` variables of development:

```json
{
  "apiBaseUrl": "https://api.2s.42for.net/api",
  "authLocalStorageSession": true,
  "adminUrl": "https://app.2s.42for.net",
  "directorUrl": "https://…",
  "apps": { "cad": "https://…", "crm": "https://…", "hr": "https://…", "social": "https://…" },
  "environmentName": "production"
}
```

| `app-config.json` | Variable | Meaning |
| --- | --- | --- |
| `apiBaseUrl` | `VITE_API_BASE_URL` | The root of the 2S API with `/api` |
| `authApiHostname` | `VITE_AUTH_API_HOSTNAME` | The custom AuthKit domain. The deploy step leaves the member out when it has none |
| `authLocalStorageSession` | `VITE_AUTH_LOCAL_STORAGE_SESSION` | `true` for a deployed host without a custom AuthKit domain: the refresh token lives in `localStorage` |
| `adminUrl` | `VITE_ADMIN_URL` | The admin UI, for links only |
| `directorUrl` | `VITE_DIRECTOR_URL` | The Director |
| `apps.cad`, `apps.crm`, `apps.hr`, `apps.social` | `VITE_APP_CAD_URL`, `VITE_APP_CRM_URL`, `VITE_APP_HR_URL`, `VITE_APP_SOCIAL_URL` | The four applications |
| `environmentName` | `VITE_ENVIRONMENT_NAME` | The name of the environment |

- **Required:** the API, the admin UI, the Director and the four applications. When one is missing, the app shows "The exhibition is not set up" with the missing members instead of its pages.
- **Addresses** are kept without a trailing slash. A relative value is allowed in development and in the mock only.
- **The deploy step** (`node build/write-environment-config.ts`) takes the same names without `VITE_`, writes `dist/app-config.json` and fills the placeholders of the CSP. Every address must be an absolute `https` URL, or the step fails and names the variable.
- **`staticwebapp.config.json`** has the admin UI's headers and fallback. Its `connect-src` is `'self'`, the origins of the API, the Director and the four applications, `https://api.workos.com` and the AuthKit host; `script-src` stays `'self'`.
- **The stage's view** is not in the configuration. The SPA takes it from the Director's `GET /api/scenarios`, and assumes `stage` until then.

### Routes

| Route | Content |
| --- | --- |
| `/` | The wizard; the step is in the query (`?step=`) |
| `/callback` | The return from AuthKit, then back to where the visitor was |
| `/apps` | The four applications |
| `/apps/[app]` | One application, with its tenants (`?tenant=` carries the key) |
| `/scenarios` | The catalog and what is on stage now |
| `/scenarios/[id]` | The player of one scenario |

No route has a guard: every page is open. A header on every page links the wizard, the applications, the scenarios and the admin UI, shows who is signed in, and has **Sign out**, which returns to `/`. Every page has a title of its own, and a change of page moves the focus to the page ([Accessibility](#accessibility)).

### The session

- **The SPA mounts without waiting for the 2S API.** The sign-in boots in the background: `GET v1/auth/configuration`, then the AuthKit client with the redirect URI `<origin>/callback`. The applications and the catalog work while it boots and when it fails.
- **States:** `loading`; `unavailable` (the API or AuthKit failed; **Retry**); `signedOut`; and `signedIn` with the account `missing` (`getAccount()` answers `404`), `notMember`, or `member` (a role on `{organization}.{project}` of `getExhibition()` in the account's `AccessMap`).
- **`getAccount()`, `getExhibition()` and `joinExhibition()` are called only when signed in.** `joinExhibition()` answers the account, which the SPA takes.
- **`getAgreements()` is called only for a person without an account.** Their join creates the account, which accepts the [agreements](../Storyteller/access.md#agreements) of the deployment. A `404` means that the deployment asks for none. A member, and a person who has an account, cause no such request.
- **Nothing redirects by surprise.** A `401` of the SDK or of the Director, or a failed refresh, sets the session to `signedOut` with a notice. Only the buttons of the wizard start a sign-in.
- **A session that ended is ended at AuthKit too.** After such a `401` the AuthKit client would still hold the session, and a reload would sign the same person in again. So the SPA ends it there in the background, without leaving the page.
- **The return.** The `state` of a sign-in carries where the visitor was, a same-origin path through `safeReturnTo`. It takes a path only: an absolute address is refused, and so is a path that the address parser would turn into `//host`. A sign-in that did not complete returns to the account step with the reason.
- **Sign-out** goes through the WorkOS logout with `<origin>/` as its `returnTo`.

### The wizard

Five steps, in the pattern of the admin UI's onboarding: a list of numbered steps, the step in the query, the focus on the step's heading.

1. **Welcome.** Fourth Wall Software, Acme Corp and Globex in three sentences, and what the next minutes hold.
2. **An account.** **Create an account** (`signUp()`) and **I have one** (`signIn()`), with the note that a new account sets up an authenticator app. A visitor who comes back from AuthKit's page with the browser's Back finds both buttons working. Signed in, the step names the person and points to the next one.
3. **The exhibition.** Signed out, it says what the exhibition is and points to step 2. Signed in, **Join the exhibition** calls `joinExhibition()`, which also creates the account. Above the button stand two facts in a sentence each, with their links: where the data is hosted, and who signs people in. A person without an account is also asked for [the agreements](#the-agreements-of-a-new-account), between the facts and the button. A member sees "You are in" and links to the admin UI: the exhibition and its stage. A `404` says that the exhibition is closed for now; a failed join shows **Try again**; in each case the wizard goes on.
4. **The applications.** One card per application: what it is, who uses it, one thing to try, and how to read it.
5. **The scenarios.** The player with the first scenario of the catalog, in place, and the way to all scenarios.

- **Steps 2 and 3 can be skipped:** the applications are open to everyone.
- **Starting a run** needs the sign-in, and the membership while the exhibition is offered. A visitor who presses **Start** signed out goes to step 2 with the target (`/?step=account&then=/scenarios/{id}`). One who is signed in and lacks the membership goes to step 3 (`/?step=exhibition&then=…`), where the join is: step 2 has nothing for them to do. The spec sends both to step 2.
- **The target** travels through the steps and the sign-in. Once the visitor may start, the wizard goes there and replaces its own address, so the browser's Back does not return to a wizard that sends them away again. Only a path of the SPA's origin counts as a target.
- **The wording of the two facts** is in `app/utils/wizard.ts`. It repeats the admin UI's `app/utils/onboarding.ts`, and the two change together ([decisions](../Deployment/decisions.md#the-wording-about-hosting-and-sign-in-in-the-admin-ui)); a unit test of the SPA reads the admin UI's file and fails when they part.

#### The agreements of a new account

A join that creates the account accepts the agreements of the deployment: the Customer License Agreement and, for a business, the Data Processing Agreement ([access](../Storyteller/access.md#agreements)). The API refuses such a join without the answers below, so the exhibition step asks them of every signed-in person who has no account yet. It is the question of the admin UI's onboarding, in the same words.

- **The question** stands between the two facts and the button: "How do you sign up?" with **As a business** and **As a private person**, and the box "I am at least 18 years old." Nothing is answered for the person.
- **The join waits for both answers.** Without them **Join the exhibition** sends nothing: each missing answer shows its error, and the focus goes to the first one.
- **The line below the button follows the answer.** It names the Customer License Agreement alone until the person answered, both agreements for a business, and for a private person the Customer License Agreement and where the Privacy Policy is (when the deployment names one). The links are those of `GET v1/access/agreements`, so a new version needs no change of the SPA. The line is a polite live region.
- **What the join sends:** the versions that the step showed (both for a business, the Customer License Agreement for a private person), `SignedUpAs` (`Business` or `Consumer`) and `AgeConfirmed: true`. The account then records the acceptance with the path `Exhibition`.
- **Agreements that changed.** New versions that arrive while the page is open make the API answer `409` `AgreementVersionsOutdated`. Nothing was created. The step reads the agreements again, says "The agreements changed since you opened this page. Review them, then try again.", and keeps the answers.
- **Agreements that did not load** hold the join, with **Retry**: a join would name no versions, or old ones.
- **`400` `SignUpIncomplete`** from a join that the step sent without the answers (the deployment got agreements since the page loaded, or the account is gone): the step shows the API's sentence, reads the agreements and asks.
- **Who is not asked.** A person who has an account sees no question and no line: the API accepts nothing with their join. An account that has not accepted the current versions is asked by the admin UI at its next sign-in there, not by the playground. A deployment without agreements shows neither.
- **Where it lives:** the wording in `app/utils/wizard.ts` (`wizardTexts.exhibition.signUp` and `.agreements`), the line and the request in `app/utils/agreements.ts`, the question in `components/wizard/WizardSignUp.vue`. They repeat the admin UI's `app/utils/onboarding.ts`, `app/utils/agreements.ts` and `OnboardingSignUp.vue`, and the unit test above fails when the wording parts.

### The applications and the scenarios

`/apps` lists the four applications and `/apps/[app]` shows one of them. `/scenarios` is the catalog, and `/scenarios/[id]` and the wizard's last step share one player. Their design is sections 5.5 and 5.6 of [the spec](specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md). The three sections after this one say what a visitor sees and can do. What all of it rests on:

- **Polling.** `GET /api/tenants` of an open application every 10 seconds, and every 3 seconds while the stage is live. `GET /api/stage` every 3 seconds while a page watches the stage: the scenario pages and the wizard's last step.
- **Pause.** The SPA stops polling when the page is hidden, when the visitor presses **Pause updates**, and after 3 minutes without a pointer, key, wheel, scroll or touch event. A banner then says that the exhibition paused, and one click resumes. A hidden page resumes by itself.
- **Waking up.** An application is woken with `GET /` only when a page needs it, and again after every pause. From 2 seconds without an answer the page says that the application is waking up; after 60 seconds, that it cannot be reached, with **Retry**.
- **`429`.** The SPA waits `retryAfterSeconds`, says so in a banner, and returns to its interval after a good answer.
- **A changed value** is found by comparing two polls of a tenant, path by path: objects are walked, an array is one value, a number is compared by value, and `countdown.endsAt` is left out. A changed value stays marked for ten seconds, with a word, an icon and its old value as well as a tint.
- **The effect of a scenario** is read from the tenant's current view, not from having seen the change: applied when every path of the effect equals `expect`, at the baseline when every path equals `baseline`. So a visitor who reloads, arrives during the hold or watches another visitor's run sees the same.
- **The catalog** is read once for the tab. While a scenario of it rests, every page that opens reads it again, so a scenario that the Director brought back opens without a reload.
- **The visitor's own run.** Whose run it is, is not in the stage. The SPA keeps the id of the run that its own `POST` returned in `sessionStorage`: that is the run that the visitor may put back early.
- **The session with the applications** is one GUID per tab in `sessionStorage`, sent as `X-Exhibition-Session`.
- **The brand color** is only a fill: a band or a badge, with black or white text on it, whichever contrasts more. It is never a text or a border color. The SPA checks `#RRGGBB` again before it sets the color, and renders every value of a backend as text.
- **Time** comes from the backends. Every answer carries `now`, and the SPA adds what its own steady clock measured since. No age and no countdown is counted on the visitor's clock alone.

### The page of an application

Each application is one component, and all four stand in the same shell. The shell draws what they share, so the four pages read as one product:

- **The tenant switcher.** The tenants of the application as links. `?tenant=` carries the key, the first tenant shows by default, and an unknown key falls back to it with a notice.
- **The band.** The tenant's title, its Company, Department and Application with the version, and its status, on the brand color of the Company.
- **The line under the band.** The time since the application last read the tenant, how often it reads, the tenant's labels, and **Pause updates**. While the updates are paused, the time stands.
- **Beside the application**, a column of the shell's own panels from 1024 px, below the application on a narrower screen:
  - **What the platform says:** the `settings` as a list of paths and values, the application's own first, a long list collapsed.
  - **The configuration as read:** the resolved document of the tenant with its version, ETag and time. It is asked only when the visitor opens it, and the application answers from its snapshot, so it costs no read of the platform.
  - **In the admin UI:** links to the tenant's annotation and to its configuration on the stage, in a new tab.
  - **The Solution:** what the application is, from `GET /api/app`.
- **The states of an application.** It is being asked, it is waking up, it cannot be reached (with **Retry**), it is awake and has nothing to show yet, or it has no tenants. After a poll that failed, the page keeps the last answer and says how old it is.
- **The states of a tenant.** The platform did not answer the application's last read, so the values are older; the application has not read the tenant at all; or the tenant is `Disabled`, `Scheduled` or `Expired`. Such a tenant shows its status above the application, and the page shows what there is to see and leaves its actions out.
- **A session that started anew.** An application forgets a visitor after twenty quiet minutes and when it restarts. The page then says so, until the visitor dismisses it.
- **An answer that does not fit.** Every answer goes through a Zod schema. When a tenant does not fit the schemas of its page, the shell stays, and in place of the application stands "This page and its application disagree" with the path.
- **An action never fails the page.** It comes to one of six outcomes: done, refused, inactive, invalid, rate limited or failed. A refusal is no error: the configuration said no, and the page shows the application's own reason beside the control. Everything but a done action has the same notice in all four applications.

### The four application pages

Every part of a page names the path of the setting that decides it, in small print, so a visitor sees what a scenario will change. A value that a poll changed is marked in place. A quota that is used up or a feature that is off keeps its button: the visitor presses it and reads the refusal in the application's words.

- **LooneyCAD** (`/apps/cad`). The ledge is a drawn scene. A visitor picks a part of the tenant's catalog and presses **Drop it**. The scene plays what the application answered: the part hops off, hangs for the hang time with a countdown, and then falls or drifts away. A hang over 12 seconds or a fall over 6 is shortened on screen, with the real numbers printed, and **Skip to the end** ends the scene. The verdict of the application stands under the scene, and the last five drops can be played again. Four cards follow: the worker, physics, the anvil stock against its reorder level, and the safety gear. A tenant that is not active shows a forecast of a drop in place of the catalog and the button.
- **BoomDesk and LairForce CRM** (`/apps/crm`). The ticket desk says first what the next ticket gets: its number, priority, queue, escalation, the minutes to respond, the auto-close and the digest. Then comes one button per category of the tenant; a press files a ticket, which shows as a card, and "Your tickets" lists the tickets of the session. BoomDesk shows its customer of record, LairForce CRM its ransom. The panel of threats has **Adjust the tectonic plates**. On LairForce CRM, whose configuration enables it, the answer is a tremor, drawn as the line of a seismograph. On BoomDesk the panel reads "Not on this desk", and the button is the way to see an application turn an action down.
- **ToonDayHR and HammockHR** (`/apps/hr`). The roster has four employees, each a card with hearts: the lives per employee less the lives that the visitor took. **Report an incident** costs an employee a life, and the answer shows in that card with the method and the form of the reconstitution, and with an alert from `survival.alertAfterLosses` on. A meter counts the reconstitutions of the day against `reconstitution.maxPerDay`. The leave desk adds up base, bonus and total, takes an employee and 1, 5, 10 or 30 days, and approves or refuses with **Request leave**. The policy at a glance closes the page. HammockHR has no survival settings: it shows its perks, the same roster without hearts, and the application's refusal for the same button. An answer that a change of the configuration left behind says so.
- **ScorpioSlack** (`/apps/social`). One tenant is one channel. The countdown shows `countdown.title`, a clock to `countdown.endsAt` and the message. The channel has the default channels as a sidebar, the pinned messages, the welcome message, the icebreaker and the visitor's own messages. Its composer offers the application's canned messages as buttons and has no text field, and it says beforehand what the channel will do with each: mask the rude one, or refuse a long one. The GIFs are the workspace's favorites as drawn stickers, each a button, with the quota of the day and what the visitor used of it. The poll has a question, two options and the visitor's vote; a channel without a poll says so.

What the four have in common beyond the shell:

- **A busy button keeps the focus.** A button that waits for its answer is marked `aria-disabled` and `aria-busy`. Where a button is disabled meanwhile, the page gives the focus back when the answer is there.
- **An answer is of its moment.** It belongs to the tenant it came from, and it goes when the application forgot the session. In `social` a refusal goes when its setting changes, and so does the answer of a GIF, which quotes the quota. A frozen channel says "No GIFs today" and what the visitor posted before the freeze.
- **Motion has a still form.** Under `prefers-reduced-motion` the ledge shows three still pictures with the numbers in their captions, and the countdown shows no seconds. The countdown also stands while the updates are paused.

### The scenario player

The catalog at `/scenarios` shows the scenarios as cards in the Director's order: the level, the title and teaser, a summary, the applications it touches, **Resting** with the Director's reason, and **On stage**. Above the cards stands the stage in words: free, being set, or busy with the scenario that plays, whose run it is, when it goes back and where to watch it. When every scenario rests, it says that nothing can be played. Below the cards the levels are explained.

The player is one component. On `/scenarios/[id]` it plays the scenario of the address. In the wizard's last step it plays the first scenario of the catalog, under a compact catalog.

- **The script.** The story, then each step with its explanation and the exact call: method, path, content type and body, with **Copy**. The call that puts the step back is folded below it. During a run a step reads Pending, Sending, Done or Failed, with the answer: status, duration, attempts and the new version. A step that the platform refuses on purpose is marked as meant to be refused before a run and reads "Refused, as planned" after it, with the platform's sentence. It is an outcome, not a failure.
- **The effect.** One card per tenant of each effect: the band, the watched paths with their values now, the baseline beside a changed value, and a mark. Each application of the scenario has **Try it in …**, which opens its page at the first tenant of the effect. The run goes on, and the player takes it up again on the way back. **Pause updates** stands here too.
- **The marks** of a card:

  | Mark | Means |
  | --- | --- |
  | `idle` | Nothing plays, or the step is not done yet. The card says where the tenant stands by itself: at the baseline, changed, or off the baseline |
  | `waiting` | The step is done and the application has not shown it yet |
  | `noticed` | Every path equals `expect`. It has the seconds since the step only when this tab saw the change happen. A visitor who arrived later, or whose tab was hidden or paused meanwhile, reads "Noticed" |
  | `late` | Still not there 30 seconds after the step, with when the application last read the platform |
  | `restoring` | The run is put back, or failed, and the application does not show the baseline yet |
  | `restored` | Every path is at the baseline again |
  | `untouched` | A tenant that the effect names as unchanged |

- **The controls.** The stage in words, **Start**, the countdown of the hold with a bar, **Put it back** for the visitor's own run while it holds, and **Next scenario** after a run. Start stays in its place in every state. When it is closed, it is marked with `aria-disabled` and the reason stands beside it: a button that is gone or disabled takes the focus of a keyboard with it.
- **When Start is closed.** The stage has not answered, is being set or is busy; the scenario plays already, or rests; the Director asked to wait; a start is on its way; an application of the scenario has not answered since the player watches it; or the sign-in is still being read. An application that answered an earlier page does not count: it may sleep again, and a run would play to nobody.
- **Without an account** Start is open and leads to the wizard, as [The wizard](#the-wizard) says. The line beside it says which step, and that the visitor comes back.
- **Which run it follows.** The player keeps the id that its own Start returned. It also takes up any run of its scenario that is on stage, whoever started it, or that ended less than a minute ago. **Put it back** is offered only for the run of this tab's own start.
- **A busy stage.** While another scenario plays, the player names it, says whose run it is and when it ends, and leads to its page with **Watch its effect**. Start opens when the stage is free. A start that lost the race for the stage gets `409` `StageBusy` with the stage, which the player shows at once.
- **What the Director refuses** shows as a notice with a title per code and the Director's own sentence. A `429` also says how long the Director asks to wait, and the wait counts down beside Start. The daily share of one scenario (`ScenarioLimit`) closes Start for that scenario only; every other limit closes every Start of the tab.
- **A scenario that rests** has Start closed, with the Director's reason. The player adds that the other scenarios still play, unless none of them does.
- **A run that failed** says how it left the stage: everything that was written is put back, not everything could be put back, or no step was sent and the run changed nothing.
- **The phone layout.** From 1024 px the script and the effect are two columns. Below that they are two tabs, the script first. Start opens the effect, a visitor who arrives while the scenario plays gets the effect too, and the tab of the effect counts the changed values.
- **Phases.** The root of the player carries `data-phase`: `asking`, `preparing`, `free`, `busy`, `applying`, `applied`, `restoring`, `restored` or `failed`.

### Mock mode

`npm run dev:mock` runs the SPA without any backend, on port 5184. MSW answers in the browser: the SDK's calls, the four applications and the Director.

- **States** are who the visitor is to the 2S API: `signed-out` (the default, with `401` for the user-only calls), `signed-in`, `member` and `closed`. `?mock-state=<name>` picks one for the tab, and `npm run dev:mock -- --state=<name>` for new tabs.
- **The agreements** of the mock are production's: the version `0.1` of both, with the addresses of `42for.software/legal`. The mock join of a visitor without an account refuses as the API does (`400` `SignUpIncomplete`, `409` `AgreementVersionsOutdated`), so `signed-in` shows the question.
- **`window.exhibitionMock`** has the hooks of the tests and of a developer, listed below. Each module of the mock declares its own (`app/mock/modules/`).
- **The mock's behavior.** A run sets the `expect` values of its effects on the mock tenants, holds and restores. Nothing runs in the background: the mock works a run out from the clock when somebody asks.
- **The admin UI is not mocked.** Its links lead nowhere.
- **The mock's sign-in** goes through `/callback` as the real redirect does. **Create an account** and **I have one** make the same visitor, Wile E. Visitor.

| Hook of `window.exhibitionMock` | What it does |
| --- | --- |
| `setState(name)`, `reset()` | The state of the visitor, and back to the state of the launch. Load the page again afterwards |
| `failNextJoin(status = 500)` | The next join fails once, with `409` or `500` |
| `changeAgreements(version = '0.2')` | The current version of both agreements changes: the join of an open page answers `409` `AgreementVersionsOutdated`. With `null` the mock asks for no agreements; load the page again afterwards |
| `platformDown(down = true)` | Every call of the mock 2S API answers `503` |
| `startRunAsOther(scenarioId)` | Another visitor starts a scenario: a busy stage with a run that is not this tab's. It answers `false` when the stage is not free |
| `setHold(seconds?)` | The hold of the runs that start from now on, so nobody waits a minute. Without a value each scenario has its own again |
| `failNextStart(code)` | The next start answers `TooSoon` (`429`), `PlatformUnavailable` (`503`) or `ScenarioUnavailable` (`409`), once |
| `failNextRun()` | The next run fails at its first write and is put back |
| `stagePreparing(on = true)` | The stage is `Preparing`, and a start answers `409` `StageBusy` |
| `appAsleep(app, seconds = 5)` | The next `GET /` of the application answers that late, once: an application that wakes up |
| `appDown(app, down = true)` | Every route below `/api` of the application answers `503` |
| `appLimited(app, seconds = 5)` | The next `GET /api/tenants` of the application answers `429`, once |
| `forgetAppSessions()` | The applications forget every visitor, as after twenty quiet minutes or a restart |

- **What the mock does not play.** A tenant whose last read failed, the statuses `Scheduled` and `Expired`, a restore that fails, a run that fails before its first write, a catalog in which every scenario rests, and the Director's limits other than `TooSoon`. A unit test writes such an answer itself.
- **No real AuthKit.** The mock redirects on its own origin, so the back/forward cache after a sign-in and the end of a session at AuthKit are covered by unit tests only.

The fixtures of the mock are the real answers of the backends, in `app/mock/fixtures/`:

| File | Is | Written by |
| --- | --- | --- |
| `scenarios.json` | The Director's answer of `GET /api/scenarios` | `MockFixtureTests` of `Director/test` |
| `stage.json` | A stage after one run of `kaboom` | `MockFixtureTests` of `Director/test` |
| `{app}.tenants.json` | An application's answer of `GET /api/tenants` at the baseline | `CatalogTests` of `Apps.Cad/test`, `Apps.Crm/test`, `Apps.Hr/test`, `Apps.Social/test` |
| `{app}.app.json` | An application's answer of `GET /api/app` | The same `CatalogTests` |

- **The .NET tests compare** each file with what the code answers now, with the clock fixed at `2026-12-01T10:00:00Z`, and fail when one differs. They compare documents, so another layout of a file passes.
- **To rewrite them** after a change of an answer on purpose, run the tests with `EXHIBITION_WRITE_FIXTURES=1`, build again, and commit the files ([local development](local-development.md#the-mocks-fixtures)). Never edit a fixture by hand.
- **A Vitest test** (`test/unit/api/fixtures.test.ts`) parses each file with the SPA's Zod schemas. So the mock cannot part from the backends unnoticed.

### Accessibility

- **WCAG 2.1 A and AA by axe**, in the light and the dark theme, in the Playwright suite, also while `rebrand-acme` is applied. A test fails on serious and critical violations.
- **One live region for everything that happens.** The layout has a polite live region that is in the page from the start. A change is announced there once per poll and application ("3 values changed in BoomDesk."), every change of a run once, and the answer of an action. The notice and the result beside a control come into the page together with their text, and such a region is skipped by some screen readers, so they are none. Only the verdict of a drop in `cad` and the desk of `crm` say their own answers, in regions that are in the page from the start. In `hr` the answer is said after the focus is back on its button.
- **Nothing that ticks is announced.** The time since the last read, the countdown of a hold and the clock of ScorpioSlack stand outside every live region: they would talk without end.
- **Every page has a title of its own**, made from its address: "LooneyCAD · 2S Exhibition", "Scenario kaboom · 2S Exhibition", "Wizard: Account · 2S Exhibition". A name of the address is written only when the app knows it: one of the four applications, or a scenario id that reads like one.
- **A change of page moves the focus** to the `main` of the layout, so a screen reader and a keyboard go on from the start of the new page. That holds for the menu of a phone too, which would otherwise give the focus back to its button when it closes. The first page moves no focus. A change of the query alone, a step of the wizard or a tenant, is the same page: a step moves the focus to its heading.
- **The brand color** keeps its contrast by the rule above: the better of black and white text is always AA on any fill.
- **Every animation has a still form** under `prefers-reduced-motion`.
- **Two looks of Nuxt UI are overridden** for the whole app, because the defaults measured below WCAG AA and axe sees neither state on a page at rest:
  - **A solid primary button under the pointer** keeps 85 % of its fill (`vite.config.ts`). The default of 75 % leaves its label at 4.1:1 on the dark theme, under the 4.5:1 for text.
  - **The ring of the keyboard's focus** has the accent color at full strength (`main.css`), with a gap of 2 px on a filled button. The default draws it at a quarter of the color, about 1.5:1 against the page, under the 3:1 for a state of a control. The links of the header draw their ring on a pseudo-element, which has a rule of its own.

## Security

Section 10 of the spec, as it stands in the code.

- **Who can change the stage.** Only the Director's machine, with fixed bodies from the catalog. A visitor chooses a scenario id and nothing else.
- **What the writer machine reaches** is [above](#the-machine): every view of the project, by privilege. That it writes only the stage holds by the Director's code, by its refusal of the view `default`, and by the same refusal of the template.
- **The visitor's token** is a full 2S token. It goes to the API, and to the Director with the two `POST` routes only, over HTTPS. The Director validates it by the API's rules and keeps a salted hash of the subject in memory. No service logs or captures a header.
- **The Director is a second receiver of 2S user tokens.** The SPA reuses the admin UI's WorkOS application, so a token for the Director is also a token for the API ([decisions](../Deployment/decisions.md#the-exhibition-playground)).
- **The browser session.** Without the custom AuthKit domain the SPA, as the admin UI, keeps the refresh token in `localStorage`, on a second origin and for visitors from the public. Whether that is accepted is an open decision of the owner before go-live ([decisions](../Deployment/decisions.md#the-exhibition-playground), [runbook, step 12](../Deployment/runbook-exhibition.md#12-the-go-live-gate-and-the-public-pages-s9)). What stands against the risk meanwhile: `script-src 'self'`, no host beyond the six services and AuthKit, every value of a backend rendered as text, no telemetry, and **Sign out** in the header.
- **The applications are anonymous.** They return the configuration of the stage, which is the demo data of this public repository. The machines have no secret scope, so a secret binding stays as stored. A caller chooses neither the keys that are read (the directory decides) nor a body (fixed lists), and state is per session, created by an action, in memory, capped.
- **No second guard for secrets.** `GET /api/tenants/{key}/configuration` returns the document as read. If a reader machine were ever given a secret scope, the application would publish the resolved secret.
- **Load on the platform** is bounded per application by the read intervals, not per visitor. The rate limit per address protects a service only.
- **Runs** are limited as [Limits](#limits) says, and the limits are not bounds across restarts.
- **Machines** are least privilege: each application reads its Solution only, the Director writes and holds no secret scope. In Azure no credential is stored: the machines are federated with managed identities.
- **Deployment.** The playground's deployment application has Container Apps Contributor on the five apps and nothing else. The platform's deployment identity gets no way in through the new GitHub environment.
- **The exhibition's offer.** No account gets a role beyond the join: the offer rule of the exhibition (one Owner, no other Administrator) is untouched, and a machine is no member.

## Tests

No test needs a platform, Docker or a secret. The .NET tests open loopback ports only.

| Project | What it checks |
| --- | --- |
| `Shared/test` | The order of the middleware; two last entries of `X-Forwarded-For` in two buckets, and a forged first entry that changes nothing; the `429` as a problem with CORS headers; the preflight that is not counted; the errors; the JSON |
| `Apps.Shared/test` | The directory, the snapshots (one read per interval and key, both speeds, the stale snapshot), the reader, the session store, the watch of the stage, the endpoints through a sample application, a platform failure that reaches no answer. Also the stage in memory (`Stage/`) and its proofs |
| `Apps.Cad/test`, `Apps.Crm/test`, `Apps.Hr/test`, `Apps.Social/test` | The application through `WebApplicationFactory<Program>` over a fake Storyteller API on Kestrel: the tenant views, every action with its refusals, an inactive tenant, a platform that fails; `CatalogTests` with the effects of the catalog and the two fixtures |
| `Director/test` | The catalog's rules and the catalog against the data set; a run from start to restore against a fake API that records the writes; a refused step; failures; a busy and a preparing stage; the limits; the start, its repeat and the stop; visitor tokens with a test key set; the two fixtures |
| `ui/src/test/unit` (Vitest) | The session's states, the wizard, the configuration and the CSP, the polling of the applications and of the stage with its pause, the comparison of two views and the marks of an effect, the brand color, the clients of the backends, the mock, and the fixtures against the Zod schemas. Also the shell, each of the four pages with its logic and its mock actions, the catalog and the player on the mock from **Start** to **Put it back**, the titles of the pages, and the two theme overrides |
| `ui/src/test/e2e` (Playwright on the mock) | On a desktop and a phone: the wizard, the navigation with the titles and the focus, the shell of an application's page, each of the four applications with its actions and its scenarios, the catalog and the player, and axe on every screen in both themes |

- **The stage in memory** (`Apps.Shared/test/Stage/`, linked into the other test projects) loads the files of the data set `exhibit` and runs the platform's own merge, patch and binding code over them. So an application's test reads what the platform would answer, and a scenario's write changes it as the platform would. It has no schemas.
- **Its proofs:** the two resolved documents that the data set's spec prints equal the stage's, and two effective documents recorded from the production exhibition equal the stage's.
- **The fake APIs** are `FakeStoryteller` (the reads, for the applications) and `FakePlatform` (the three write routes, for the Director), both on Kestrel over the stage in memory.

```sh
dotnet test --project src/Platform/Exhibition/Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Shared/test
dotnet test --project src/Platform/Exhibition/Apps.Cad/test
dotnet test --project src/Platform/Exhibition/Apps.Crm/test
dotnet test --project src/Platform/Exhibition/Apps.Hr/test
dotnet test --project src/Platform/Exhibition/Apps.Social/test
dotnet test --project src/Platform/Exhibition/Director/test

cd src/Platform/Exhibition/ui/src
npm run lint && npm run typecheck && npm test && npm run test:e2e
```

The workflow `Platform.Exhibition.yml` runs the same on a pull request and on a push to `main` ([workflows](../../github/workflows.md)). [Local development](local-development.md#tests) has the details of a local run.

## Known limits

**What was tried against a real platform.** Once, by hand on 2026-12-01, the five services ran against a local 2S API (a Debug build on the Cosmos DB emulator) with the stage seeded by `seed exhibit --view stage --public-pairs-only`, and with machines of production's shape, by API key: four readers, each restricted to its Solution, and one writer. No test of the repository repeats that run.

- **Every application** listed its tenants with its restricted reader and read their resolved configurations, `cad` also the one of its JobInstance. The answers equaled the committed fixtures, apart from the times, `read.etag` and `countdown.endsAt`.
- **The Director's start** wrote the baseline and restored the catalog. A second start, and the repeat 90 seconds later, added no version.
- **Each of the ten scenarios** was played once through `POST /api/runs`: every `expect` value showed in the applications, and the baseline came back. The real schema refused the ten lives of `nine-lives` with the message that this page quotes.
- **The views afterwards:** `default` exactly as seeded, and the stage equal to the set but for the two cleared `ExpiresAt`. Each run of a configuration patch added exactly two versions.
- **With the API down** the applications answered from their snapshots, marked stale with `PlatformUnavailable`. A run that started then ended as `Failed` without a step sent. A Director that was killed during an applied run put the value back at its next start.

**Not verified.**

- **The federated credential.** No service ever got a token from a managed identity. Only API keys were used. The `exp - iat` of such a token is not measured here: 86,700 seconds are expected, as in the 24-hour managed identity tokens published since 2020, and the runbook sets that as the trusted issuer's maximum. The API takes up to 90,000 since [424-419](https://linear.app/424fun/issue/424-419). A token that lives longer is refused, with its lifetime in the API's log, until the issuer's maximum covers it ([What is not verified yet](../Deployment/runbook-exhibition.md#what-is-not-verified-yet)).
- **A real visitor token.** The Director's validation ran against a test key set, not against a token of AuthKit or the key set of WorkOS; the local run used the open mode. `403` `NotYours` between two real visitors was never seen.
- **A real sign-in.** The SPA's sign-in, sign-up, callback, sign-out and join ran only with authkit-js and the API mocked. So did the end of a session at AuthKit after a `401`. The return from the sign-in page through the back/forward cache was tried in Chromium with the mock's redirect, not with AuthKit's page. The SPA never ran against a real platform with data, and CORS and the rate limit were never tried from a browser.
- **A screen reader.** The live region, the titles of the pages and the focus after a change of page are checked in the page and by tests. No page was tried with a screen reader.
- **The cost of a read.** The emulator charges a flat request unit, so the request units of a resolved read are not measured.
- **The restore at a graceful stop** ran only in the tests; the local run killed the Director. A write that fails for a moment while the API is up was not tried against the API either.
- **The containers.** The tests ran on Windows and, in the first run of the workflow on a pull request, on Linux. The image of `crm` was built once and not run; the others were not built.
- **The workflow and the deployment.** `Platform.Exhibition.yml` never ran on GitHub, and nothing was deployed. The runbook lists what its first runs must prove ([What is not verified yet](../Deployment/runbook-exhibition.md#what-is-not-verified-yet)).
- **The ingress.** That a forged `X-Forwarded-For` moves no caller to another bucket, and that two callers have two buckets, holds only behind the Container Apps ingress. The acceptance checks of the runbook try both.

**What an operator must watch.**

- **The load on the platform.** One refresh of a directory is the Solution's annotation twice, one page of the list and one read per tenant: 4, 6, 7 and 5 requests for `cad`, `crm`, `hr` and `social`, 22 together. The resolved reads are 11: ten tenants and the JobInstance. So one refresh of everything is 33 requests: 6 for `cad`, 9 for `crm`, 11 for `hr` and 7 for `social`. Each resolved read is a full evaluation by the platform.
  - **With the SPA open on every application**, a read comes with a poll: 11 resolved reads in 30 seconds and the 22 requests of the directories in 60, about 0.7 requests a second, 60,000 a day. While the stage is live: 11 in 3 seconds and 22 in 6, about 7 requests a second.
  - **A script that asks without a pause** gets one read in nine tenths of an interval: about 0.8 requests a second, 70,000 a day, and about 9 a second while the stage is live. Nothing but the intervals bounds it.
  - **Measured** on the real local platform, before the pace of nine tenths: 0.73 requests a second idle, with every application asked once a second, and 7.7 while the stage was live, with every application asked five times a second. The two ceilings above are a ninth higher by the arithmetic, and not measured.
- **A visitor who only looks keeps the Director warm.** Every use of an application asks the Director's `GET /api/stage` at most once in 5 seconds, which wakes a sleeping Director.
- **The limits of starts are in memory** and start again with every new replica.
- **A stage that is not seeded.** Every restore answers `404`, and every scenario is listed as unavailable; only the log names the reason. A stage that is seeded without its schemas takes the ten lives of `nine-lives`: the run fails once (`StepNotRefused`), is put back, and the scenario rests.
- **A platform that is away at the start** keeps the stage `Preparing`, with a new try every 15 seconds and no end. The stage is live for as long, so the applications that somebody uses read at their fast pace.
- **Every start of the Director makes the stage live:** during its preparation and for a minute after it, and again at the repeat 90 seconds after the start. That is about two minutes of fast reads per start, in the applications that somebody uses.
- **A `Refused` step counts any `409`** as its refusal, not only a schema's.
- **The log** of the playground has its own workspace with a small daily cap ([runbook](../Deployment/runbook-exhibition.md#the-cost)). The services log `Microsoft.AspNetCore` at `Warning`.

**Smaller things.**

- **`retryAfterSeconds` of the rate limit** is always 60, which can be longer than the wait that is left.
- **One bucket per address**, also for IPv6: a client with a prefix has many buckets.
- **The first read of an unreachable platform** takes 10 seconds and more before its `503`: the application has no earlier answer to give.
- **A run is noticed a few seconds late.** An application asks the Director at most once in 5 seconds, so its first fast read can come about 5 seconds after the start of a run.
- **In `hr`**, the alert cannot fire in Tunnel Painting within one session at the baseline: it needs 5 losses of one employee, and the Department allows 3 reconstitutions a day. Rocket Skates shows it easily.
- **In `social`**, no scenario changes `messages.maxLength`, `moderation.profanityFilter`, `gifs.enabled` or `poll.enabled`, so a visitor never sees those refusals on the stage. The 30 actions a minute of the rate limit can come before the quota of 50 GIFs.
- **In `cad`**, `fallMs` can be very long for a gravity next to nothing; a client caps its animation.
- **`countdown.endsAt`** has up to seven digits of a fraction on a real platform.
- **A comparison of an annotation with `default`** always shows a difference for the two AppUsages whose `ExpiresAt` the baseline cleared.
