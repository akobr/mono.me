# Exhibition Playground with Demo Applications and Scenarios

Linear: [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform).

## Problem

The exhibition is the live demo of the 2S Platform: the project `fourth-wall` / `toons-and-tyrants`, which anyone with an account can join as a Reader. It shows the data of the platform in the admin UI, and nothing more. No application runs on it. A visitor reads that `usg.acme.crm` sets the ticket prefix `BOOM`, but never sees a ticket numbered `BOOM-000001`, and never sees what happens when the prefix changes.

The road map promises the rest: "A playground for the exhibition. The apps of Fourth Wall Software, running and reading their configuration from the exhibition, with scenarios that change a value and show what happens." (`docs/42for.net/platform/road-map.md:62`).

Three things are missing:

- **A front door.** A new visitor has to find `app.2s.42for.net`, sign up, pass the onboarding and pick the exhibition there. Nothing leads a person from "what is this?" to "I am in".
- **Running applications.** The four Solutions of Fourth Wall Software (`rst.cad`, `rst.crm`, `rst.hr`, `rst.social`) exist only as annotations and configurations. No backend reads them.
- **Cause and effect.** The platform's point is that a change of a configuration, an annotation or a key/value pair reaches the running application without a deployment. Nothing demonstrates it.

## Current State

### The exhibition

- **API.** `GET v1/access/exhibition` and `POST v1/access/exhibition/join` (`src/Platform/Storyteller/Api.Functions/src/V1/ExhibitionHttp.cs:61-114`). Users only: both answer `401` without a user token. The join creates the account when it is missing and makes it a `Reader` of the configured project; it answers `409` after its retries and `500` when the project's access point is full (`docs/Platform/Storyteller/access.md:371-375`). Both answer `404` unless `Exhibition:Owner` is the project's `Owner` and no other account is its `Administrator` or `Owner` (`ExhibitionHttp.cs:126-159`). Members below `Administrator` and machines do not switch it off.
- **Production.** `exhibitionOrganization = 'fourth-wall'`, `exhibitionProject = 'toons-and-tyrants'` (`src/Platform/Deployment/parameters/prod.bicepparam:76-78`).
- **A Reader** reads annotations, configurations (also resolved), schemas, templates, views and key/value pairs without secret values, in every view of the project, and changes nothing (`access.md:353-369`).
- **The admin UI** offers the exhibition in its onboarding and on **Organizations** (`src/Platform/ui.admin/src/app/composables/useExhibition.ts`, `useOnboardingEnd.ts`). Its onboarding tells every new user where the data is hosted and who signs them in, before the line about the agreements (`docs/Platform/Deployment/decisions.md:75-77`). It has no sign-up entry point of its own.
- **The docs** say that the exhibition "holds what its seed holds" and that a change by hand shows its author to every visitor (`access.md:366,376`).

### The data

- **The set `exhibit`** (`src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/`): 30 annotations, 30 configurations, 11 schemas, 3 templates, 20 key/value pairs (one `Standard`), target `fourth-wall` / `toons-and-tyrants` / `default`.
- **The four Solutions are not symmetric.** CAD is Acme only (`exe.acme.cad.anvil-logistics`, with the JobInstance `uxe.acme.cad.anvil-logistics.gravity-suspension-worker`). CRM has three AppUsages over two Applications (BoomDesk for Acme, LairForce CRM for Globex). HR has four (ToonDayHR three times, HammockHR once). Social is Globex only (ScorpioSlack twice).
- **Two AppUsages expire by themselves:** `exe.acme.crm.rocket-skates` on 2027-04-01 and `exe.globex.social.doomsday-ux` on 2027-12-21 (`ExpiresAt` in their annotations).
- **Seeding.** `2sInitDb seed exhibit` takes `--organization`, `--project`, `--view`, `--owner` and `--public-pairs-only` (`DbCreator/src/Commands/SeedCommand.cs:31-52`). The seed record is per view and set, so the same set can be seeded into a second view. A seed registers a missing view with the set's `ViewDescription`, refuses a set with a `Standard` pair when there is no vault (unless `--public-pairs-only`), and never updates a document that exists.
- **Writes that change nothing write nothing.** A configuration write with equal content makes no version (`Backend.CosmosDb/src/Configuring/CosmosConfigurationService.cs:499-504`) and still finishes a pending invalidation; an annotation patch that changes nothing keeps the `ETag` and adds no audit entry (`docs/Platform/Storyteller/annotation-lifecycle.md:275`); a key/value write is skipped when its value, level and content type are all equal (`Backend.CosmosDb/src/KeyValues/CosmosKeyValueService.cs:194-207`).
- **Versions.** Every changing write of a configuration makes a version that lives 365 days; the list of versions is not paged. An annotation's audit is cut at 64 KiB.

### Reading and writing as a machine

- **Reading.** `42.Platform.Storyteller.Hosting` gives `IStorytellerCatalog` (`ListAsync(StorytellerTarget.ExecutionsOf("rst.crm").IncludingInactive())`: the ancestor, the pages and one point read per descendant) and `IStorytellerDocuments` (any configuration on demand, revalidated with `If-None-Match` on every call, no last-known-good). `services.AddStoryteller()` reads the `STORYTELLER_*` variables at the call and sends no request; it needs the endpoint, and a half-set credential stops the process there. There is no push: a change reaches a client at its next read (`docs/Platform/Storyteller/hosting.md:879`).
- **Every resolved read of this set is a full evaluation.** The three templates are JSON-e envelopes, which makes a resolve volatile (`Binding.Object/src/ConfigurationBindingResolver.cs:178-181`): the API evaluates on every read, and `If-None-Match` saves the transfer only (`docs/Platform/Storyteller/inheritance.md:358`). One resolved read of an AppUsage is about 40 point reads of Cosmos DB. The database is capped at 1000 RU/s for all organizations (`src/Platform/Deployment/main.bicep:115-117`), the API records every request in Application Insights against a daily cap of 0.15 GB, and the API has no rate limit.
- **Writing.** Only `42.Platform.Storyteller.Sdk.NSwag` writes: `IConfigurationsApiClient.PatchConfigurationAsync` (JSON Patch over the own document), `IAnnotationsApiClient.PatchAnnotationVersionedAsync` (a merge patch; an explicit `null` unsets a member), `IKeyValuesApiClient.SetKeyValueAsync`, with `AddStorytellerSdk`, `AddStorytellerCredential` and `StorytellerCredential.FromEnvironment().Bind(…)` (`Sdk.NSwag/README.md:316-321`). A configuration write can answer `500` with the change committed (`inheritance.md:225`); the next write on that configuration finishes it.
- **Machines.** A machine holds scopes, not a role, belongs to one project and can be restricted to one annotation and its descendants (`AnnotationKey`), in every view: there is no restriction to a view (`docs/Platform/Storyteller/authentication.md:1368-1386`). A restricted machine lists its descendants and reads their resolved configurations, and is refused for key/value pairs. `Annotation.Write` and `Configuration.Write` are enough for a patch of an annotation, of a configuration and for a public key/value pair. Machines live outside the access map, so they do not switch the exhibition off.
- **Credentials.** An Azure host needs no secret: a machine federated with its managed identity (`STORYTELLER_CLIENT_ID`, `STORYTELLER_MANAGED_IDENTITY_RESOURCE`, `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID`; `authentication.md:1898-1922`). It needs an Entra application as the audience, a trusted issuer on the project and `Federated` in the project's policy. No such application exists in production yet.

### Hosting and the front end

- **Container Apps.** The MCP server is the model: `modules/mcp.bicep`, `modules/mcp-existing.bicep` (keeps the image that the workflow deployed), `.github/workflows/Platform.Storyteller.Mcp.yml`. In single revision mode an old replica runs until the new one is ready. The always-on MCP replica uses the whole free grant of the subscription, so every other warm second is billed, about 0.027 USD per hour for 0.25 vCPU and 0.5 GiB (`docs/Platform/Deployment/decisions.md:111`). A cold start takes 10 to 30 seconds.
- **Budgets.** `prod-2s-budget` counts the whole subscription; `prod-2s-mcp-budget` counts the Container Apps meter of the whole subscription (`main.bicep:254-343`).
- **The deployment identity** `2S Platform Deployment` deploys the API's code and reads its connection secret; its only way in is the GitHub environment `prod.42.Platform`, with a required reviewer.
- **Naming.** `{environment}-{product}-{name}-{type}`; the resource group has the region in place of the name (`naming.bicep:31-47`). The pattern has no slot for a second group of the product `2s`.
- **CORS of the API.** One origin, the admin UI (`modules/functions.bicep:328-333`).
- **AuthKit.** One WorkOS application for the admin UI and `sform`; a new browser origin needs a redirect URI, a sign-out URI and a CORS origin in the WorkOS dashboard (`src/Platform/ui.admin/README.md:169-183`). The API validates a user token itself (`Access.AuthKit/src/AuthKitTokenSource.cs`): RS256, a skew of 30 seconds, the issuer, one of its audiences, a subject that starts with `user_`, no `act`; the keys come from `https://api.workos.com/sso/jwks/{client id}`. There is no custom AuthKit domain, so a browser session keeps its refresh token in `localStorage`, which `decisions.md:53` accepts "only while the owner and testers are the only users". `@workos-inc/authkit-js` has `signUp()` next to `signIn()`.
- **The admin UI's stack** (`src/Platform/ui.admin/src/package.json`): Vue 3.5, Vite 8, Vue Router 5 (file based), Nuxt UI 4, Pinia, TanStack Query, Zod, the TypeScript SDK as a `file:` dependency, MSW for a mock mode, Vitest, Playwright with axe, oxlint and ESLint. One build serves every environment: `app-config.json` and the CSP are written at deploy. Its boot waits for the API before it mounts and signs in on any `401`.
- **No ASP.NET Core consumer** of the platform exists in the repository, and nothing configures forwarded headers, CORS or a rate limiter.

## Proposed Changes

### 1. Overview and decisions

A new area, `src/Platform/Exhibition/`, with six deployable parts:

```text
                       exhibition.2s.42for.net
                    ┌───────────────────────────┐
   visitor ───────► │  SPA: wizard, apps,       │
                    │  scenarios                │
                    └──┬──────┬───────────┬─────┘
        sign in, join  │      │ read,     │ start a run
        (visitor token)│      │ try       │ (visitor token)
                       ▼      ▼           ▼
                 ┌────────┐ ┌───────────────┐ ┌──────────┐
                 │ 2S API │ │ cad  crm      │─►│ Director │
                 │        │ │ hr   social   │ │          │
                 └────────┘ └──────┬────────┘ └────┬─────┘
                      ▲            │ read          │ write
                      └────────────┴───────────────┘
                         machines, view "stage"
```

- **The SPA** is the front door: a wizard that takes a visitor from nothing to a member of the exhibition, then the four applications, then the scenarios.
- **Four application backends**, one per Solution: `cad`, `crm`, `hr`, `social`. Each is a small ASP.NET Core service that serves every AppUsage of its Solution as a tenant, reads each tenant's resolved configuration from the platform, and has a few actions whose outcome depends on that configuration.
- **The Director** is the exhibition backend. It holds the catalog of scenarios and plays one at a time: it writes the changes of a scenario through the API as a machine, holds them for a while, and puts them back.

The decisions that shape everything else:

1. **The stage is a view of its own.** The applications read, and the Director writes, the view `stage` of the exhibition's project. The view `default` stays what its seed holds, as the docs promise, and stays free of versions written by a machine. The operator registers the view with its own description and seeds it once with `2sInitDb seed exhibit --view stage --public-pairs-only`: the `Standard` pair is not needed there, because no machine of the playground has a secret scope. A visitor is a Reader of every view, so the admin UI shows the stage too, and its comparison of views shows what a scenario changed in a configuration or an annotation. The cost: a member who opens the admin UI alone lands in `default`, where nothing changes; the SPA's links lead to the stage. The view is a setting everywhere.
2. **One stage, one scenario at a time, for everyone.** A copy per visitor would need a view per visitor: views cannot be deleted, a copy is an import job, and all organizations share 1000 RU/s. So the stage is shared: a run that one visitor starts is seen by all, and while it plays nobody else can start one. The SPA says so.
3. **A scenario is fully described by data.** Each write names its target and carries both values: what to apply and what to restore. The Director never has to remember a previous state, so it needs no store: every start restores the whole catalog, and writes that change nothing write nothing.
4. **No push, no background work, two speeds.** The applications read on demand, at most once per interval for all visitors together: every few seconds while a run is on stage, and every half minute otherwise. The SPA polls only while a visitor is active. An idle exhibition scales to zero.
5. **Visitors start runs, machines write.** The Director accepts a run only with a valid access token of a signed-in person, validates it itself, and never forwards or stores it. The applications take no token: they serve the demo data of a public repository and accept only fixed inputs.
6. **Reuse the admin UI's WorkOS application.** A second application needs "Multiple Applications" in WorkOS production and a second audience in the API. The SPA takes the client id from `GET v1/auth/configuration`, as the admin UI does.
7. **Its own resource group, deployment identity and Aspire host.** The exhibition is deployed and removed as one unit, and no path leads from it to the platform's deployment identity. The platform's template changes in one place, a CORS origin.

The name: "playground" already means `src/Platform/Storyteller/Playground/`. The code area is **Exhibition**; the docs call the whole "the exhibition playground".

### 2. Layout

```text
src/Platform/Exhibition/
├── README.md
├── Shared/
│   ├── src/Shared.csproj                 42.Platform.Exhibition.Shared
│   └── test/Shared.UnitTests.csproj
├── Apps.Shared/
│   ├── src/Apps.Shared.csproj            42.Platform.Exhibition.Apps.Shared
│   └── test/Apps.Shared.UnitTests.csproj
├── Apps.Cad/     src/Apps.Cad.csproj       test/Apps.Cad.UnitTests.csproj
├── Apps.Crm/     src/Apps.Crm.csproj       test/Apps.Crm.UnitTests.csproj
├── Apps.Hr/      src/Apps.Hr.csproj        test/Apps.Hr.UnitTests.csproj
├── Apps.Social/  src/Apps.Social.csproj    test/Apps.Social.UnitTests.csproj
├── Director/
│   ├── src/Director.csproj               42.Platform.Exhibition.Director
│   └── test/Director.UnitTests.csproj
├── Aspire.Host/
│   └── src/Aspire.Host.Exhibition.csproj 42.Platform.Exhibition.Aspire.Host
└── ui/
    ├── version.json
    └── src/                              @42for.net/2splatform.exhibition, exhibition.ui.esproj
```

- **Names.** Assemblies `42.Platform.Exhibition.<Name>`, root namespaces `_42.Platform.Exhibition.<Name>`. No project is packable.
- **`Shared`** is what all five services need: the service defaults, forwarded headers, CORS, the rate limiter and the errors (section 3.1). **`Apps.Shared`** is what the four applications need on top.
- **Solution.** A new folder `/Platform/Exhibition/` in `42.mono.slnx` lists every project, the test projects and the `.esproj` (with `<Build />` and `<Deploy />`, as `ui.admin`). The traversal `src/Platform/Directory.Build.proj` picks them up by itself.
- **References.** Projects reference the libraries as projects: `Hosting.csproj` for the applications, `Sdk.NSwag.csproj` for the Director, `Aspire.ServiceDefaults.csproj` through `Shared`. No new package is needed in `Directory.Packages.props`.
- **`mrepo.json`.** One item, `src/Platform/Exhibition/ui`, with the npm scripts of `src/Platform/ui.admin`; the SPA has its own `version.json`, as `ui.admin`.
- **Settings.** The services' settings live under `Exhibition:` and `Director:`. They are unrelated to the API's `Exhibition:Organization`, `Project` and `Owner`, which belong to another process.
- **Local ports.** Director 5360, cad 5361, crm 5362, hr 5363, social 5364; the SPA 5183 (`dev`), 5184 (`dev:mock`) and 4184 (the preview of the e2e tests).

### 3. The application backends

#### 3.1 `Shared` and `Apps.Shared`

`builder.AddExhibitionService()` and `app.UseExhibitionService()` of `Shared` give every service, the Director too:

- **Service defaults.** `AddServiceDefaults()` and `MapDefaultEndpoints()`, as the MCP server, without HTTP logging or header capture.
- **The order of the middleware:** forwarded headers, CORS, the rate limiter, the endpoints. So CORS answers a preflight before the limiter counts it, and a `429` carries the CORS headers.
- **Forwarded headers.** `X-Forwarded-For` with `ForwardLimit = 1` and the known proxies and networks cleared: a service is reached only through the Container Apps ingress, which appends the client's address.
- **CORS.** `Exhibition:Cors:AllowedOrigins`; methods `GET` and `POST`; headers `Content-Type`, `X-Exhibition-Session` and, for the Director, `Authorization`; a preflight age of one hour; `Retry-After` exposed. No origin configured means no cross-origin access.
- **Rate limit.** ASP.NET Core's rate limiter per client address: 600 reads and 30 actions per minute. It answers `429` (not the limiter's default `503`) with `Retry-After`. It protects the service's own CPU; the bounds on the platform are the read intervals and the directory match below.
- **Errors** are `application/problem+json`: `{ "type", "title", "status", "code", "detail" }`, and `retryAfterSeconds` with a `429`. The codes of the applications: `TenantNotFound` (`404`), `TenantInactive` (`409`), `InvalidInput` (`400`), `PlatformUnavailable` (`503`), `RateLimited` (`429`).
- **Nothing of the platform's failure reaches a caller** but its HTTP status and `ErrorCode`, with a fixed text per code. The response body, the exception text and the headers go to the log only.

`builder.AddExhibitionApp(solution)` and `app.UseExhibitionApp()` of `Apps.Shared` add what an application needs but its own settings and actions:

- **The platform.** `services.AddStoryteller()` of the Hosting library: with the endpoint set and no credential variable at all, the application starts without the platform and reads on demand. The key is `STORYTELLER_KEY`, `@{organization}.{project}.{view}.rst.{solution}`. The organization, project and view of every read come from it.
- **`StageWatch`.** Whether a run is on stage: `GET {Exhibition:Director:Url}/api/stage`, at most once in 5 seconds, in the background with a timeout of 2 seconds, never awaited by a request. The stage is live while the Director says so (section 4.3). Without the setting, or while the Director does not answer, the stage is not live; `Exhibition:Refresh:AlwaysLive` is for a developer without a Director.
- **`TenantDirectory`.** The AppUsages of the Solution: `IStorytellerCatalog.ListAsync(StorytellerTarget.ExecutionsOf("rst.{solution}").IncludingInactive())`, cached for `Exhibition:Refresh:Live:Tenants` (5 seconds) while the stage is live and `Exhibition:Refresh:Idle:Tenants` (60 seconds) otherwise. A tenant has the key, the names of its Company, Application and Department (the segments of the key), the title, the labels and the status (`Active`, `Disabled`, `Scheduled`, `Expired`, from `GetStatus(now)`).
- **`ConfigurationSnapshots`.** The resolved configuration of a tenant through `IStorytellerDocuments.GetAsync(key)`, read at most once per `Exhibition:Refresh:Live:Configuration` (3 seconds) or `Exhibition:Refresh:Idle:Configuration` (30 seconds) per key, whatever the number of callers: one read in flight per key, the others wait for it. A snapshot exists only for a key of the directory (and the job of `cad`). A failed read keeps the last good snapshot and marks it stale; without one the tenant is listed with its error.
- **`ConfigurationReader`.** Tolerant typed reads of a resolved document by path (`String("crm.tickets.prefix")`, `Int`, `Long`, `Number`, `Bool`, `Strings`), with a default for a missing member, a member of another type, or a binding that stayed as text (a value that starts with `@`). An application never throws on a document.
- **`SessionStore<TState>`.** The state of one visitor in one tenant, in memory, keyed by the header `X-Exhibition-Session` (a GUID that the SPA makes; anything else is `400`) and the tenant. The first action creates an entry, never a read: a read with an unknown session answers the empty state. Sliding expiry of 20 minutes, at most 2,000 entries; the oldest go first. Visitors never see each other's state, and nothing a visitor types is stored: every action takes a fixed input.
- **Endpoints of every application:**

| Route | Answer |
| --- | --- |
| `GET /` | `{ "app", "solution", "version" }`, without a read of the platform: the SPA wakes a sleeping application with it |
| `GET /api/app` | `{ "app", "solution": { "key", "title", "description", "values" }, "stage": { "organization", "project", "view" }, "refresh": { "live", "liveConfigurationSeconds", "idleConfigurationSeconds" }, "now" }` |
| `GET /api/tenants` | `{ "tenants": [ … ], "live", "now" }`: every tenant with its view; `503` only when the directory cannot be read and none is cached |
| `GET /api/tenants/{key}/configuration` | `{ "key", "version", "etag", "readAt", "stale", "content", "now" }`: the resolved document as the application read it |
| `POST /api/tenants/{key}/…` | The actions of the application |

- **`{key}`** is the annotation key with its dots (`exe.acme.crm.rocket-skates`), matched exactly against the cached directory. Anything else is `404` `TenantNotFound` without a call of the platform.
- **The tenant view**, one shape for the four applications:

```json
{
  "key": "exe.acme.crm.rocket-skates",
  "company": "acme", "application": "crm", "department": "rocket-skates",
  "title": "…", "status": "Active", "labels": ["production"],
  "read": { "version": 3, "etag": "W/\"…\"", "readAt": "2026-12-01T10:00:03Z", "stale": false, "error": null },
  "settings": { },
  "state": { "startedAt": null }
}
```

  `settings` is what the application made of its configuration, and `state` the visitor's state in it (`startedAt` is null until the first action). A tenant without a snapshot has `read.error` (`{ "code", "message" }`) and no `settings`. `read.version` is the version of the tenant's own document: it does not move when an ancestor, an annotation or a pair changes; `read.etag` marks what was read.
- **Common settings.** Every application has `application` (`name`, `version`, and `url`, `workspace` or `licenseServer` where the Application has one), `branding` (`primaryColor`, `tagline`), `support` (`tier`, `responseMinutes`) and `features`. `branding.primaryColor` is returned only when it is `#RRGGBB`; otherwise the application's default.

#### 3.2 Contract rules

These hold for the four applications and are what the SPA is built against:

- **JSON** members are camelCase; enum values are PascalCase words. Times are UTC in ISO 8601, and every answer has `now`, so the SPA never trusts the visitor's clock.
- **A setting that does not apply** to the tenant's Application is absent, not null. Arrays are compared as a whole.
- **Paths of `settings` are part of the contract.** The scenarios name them (`tickets.prefix`), and `status` is a reserved path for the tenant's status.
- **A refusal is not an error.** An action that the configuration refuses (a feature that is off, a quota or limit that is reached, not enough leave) answers `200` with `{ "outcome": "Refused", "reason": "…" }`. `409` is only `TenantInactive`: the application refuses to work for an AppUsage that is disabled, scheduled or expired.
- **An action answers its result and the tenant's new state:** `{ "outcome": "Done", "result": { … }, "state": { … }, "now" }`.
- **The session header** is required on a `POST` and optional on a `GET`. The SPA keeps its GUID in `sessionStorage` and says so when the server's state started anew.

One example, the ticket of 3.3:

```json
{
  "outcome": "Done",
  "result": {
    "number": "BOOM-000001", "category": "failed-to-stop", "priority": "critical",
    "queue": "propulsion-incidents", "escalateTo": "Rhoda Rocket",
    "respondWithinMinutes": 60, "autoReply": "We're sorry the product did not work as expected. …"
  },
  "state": { "startedAt": "2026-12-01T10:00:00Z", "tickets": [ { "number": "BOOM-000001", "category": "failed-to-stop", "priority": "critical", "createdAt": "…" } ] },
  "now": "2026-12-01T10:00:05Z"
}
```

- **Container.** Each service sets the SDK container properties of `Mcp.csproj`: `ContainerRepository` `akobr/2s-exhibition-{name}`, `ContainerFamily` `noble-chiseled`, the label `org.opencontainers.image.source`, `InvariantGlobalization`.

#### 3.3 `crm`: BoomDesk and LairForce CRM

Tenants: `exe.acme.crm.rocket-skates`, `exe.acme.crm.tunnel-painting`, `exe.globex.crm.talent-acquisition`.

| `settings` | From |
| --- | --- |
| `tickets.prefix`, `tickets.numberFormat` | `crm.tickets.prefix`, `crm.tickets.numberFormat` |
| `tickets.categories` | `crm.ticketCategories`; for LairForce `crm.candidates.stages` |
| `tickets.queue`, `tickets.escalateTo`, `tickets.priority` | `crm.routing.defaultQueue`, `.escalateTo`, `.priority` (default `normal`) |
| `tickets.autoCloseAfterMinutes`, `tickets.autoReply`, `tickets.digest` | `crm.autoClose.afterMinutes`, `crm.reviews.autoReply`, `crm.notifications.digest` |
| `customers.singleCustomerMode`, `customers.customerOfRecord` | `crm.customers.*` (BoomDesk) |
| `ransom.currency`, `ransom.defaultAmount`, `threats.tectonicDisruption` | `crm.ransom.*` (the amount is beyond 32 bits), `crm.threats.tectonicDisruption.enabled` (LairForce) |
| `seats` | `appUsage.seats` |

`state.tickets` keeps the last ten tickets of the session.

Actions:

- `POST /api/tenants/{key}/tickets` with `{ "category" }`, one of `tickets.categories`. The ticket gets the next number of the session in the tenant, in `tickets.numberFormat` (the zeros are the counter: `BOOM-000001`), the priority, the queue, the person it escalates to, the minutes to respond (`support.responseMinutes`) and the automatic reply.
- `POST /api/tenants/{key}/tectonic-disruption` (LairForce): refused unless `threats.tectonicDisruption` is true; otherwise a canned result.

#### 3.4 `hr`: ToonDayHR and HammockHR

Tenants: `exe.acme.hr.anvil-logistics`, `exe.acme.hr.rocket-skates`, `exe.acme.hr.tunnel-painting`, `exe.globex.hr.talent-acquisition`.

| `settings` | From |
| --- | --- |
| `leave.baseDays`, `leave.bonusDays`, `leave.totalDays`, `leave.carryOver` | `hr.leave.*` |
| `payroll.cycle`, `payroll.payday`, `payroll.currency`, `payroll.bonusDelivery` | `hr.payroll.*` |
| `reviews.frequency` | `hr.reviews.frequency` |
| `onboarding.checklist`, `onboarding.durationDays` | `hr.onboarding.*` |
| `survival.enabled`, `survival.livesPerEmployee`, `survival.resetCycle`, `survival.alertAfterLosses`, `survival.alertChannel` | `hr.survivalTracking.*` (ToonDayHR) |
| `reconstitution.methods`, `reconstitution.maxPerDay`, `reconstitution.requiresForm` | `hr.reconstitution.*` (ToonDayHR) |
| `relocation.package`, `relocation.includes`, `relocation.quarterlyTarget`, `dressCode` | `hr.relocation.*`, `hr.dressCode` (HammockHR) |
| `riskProfile`, `seats` | `appUsage.riskProfile`, `appUsage.seats` |

`state.employees` is a fixed roster of four per tenant (names in the code), each with `livesLost` and `leaveDaysTaken` of the session; `state.reconstitutionsToday` counts.

Actions:

- `POST /api/tenants/{key}/incidents` with `{ "employee" }`: the employee loses a life. The result has the lives left of `survival.livesPerEmployee`, whether the losses reached `survival.alertAfterLosses` (then the alert goes to `survival.alertChannel`), and the reconstitution method. Refused where `survival.enabled` is not true, and when the session's reconstitutions reached `reconstitution.maxPerDay`.
- `POST /api/tenants/{key}/leave-requests` with `{ "employee", "days" }` (1 to 60): done while the days taken stay within `leave.totalDays`, refused beyond.

#### 3.5 `cad`: LooneyCAD

Tenant: `exe.acme.cad.anvil-logistics`. The application also reads the JobInstance `uxe.acme.cad.anvil-logistics.gravity-suspension-worker` and shows it as `settings.job`.

| `settings` | From |
| --- | --- |
| `units`, `precisionMm` | `cad.units`, `cad.precisionMm` |
| `simulation.gravity`, `.friction`, `.structuralIntegrity`, `.looseObjectScan`, `.ledgeDetectionCm` | `cad.simulation.*` |
| `rendering.engine`, `.maxSamples`, `.outlines`, `.style`, `.speedLines` | `cad.rendering.*` |
| `exportFormats`, `catalogParts`, `projects`, `collaboration.maxEditors` | `cad.export.formats`, `cad.catalogParts`, `cad.projects`, `cad.collaboration.maxEditors` |
| `physics.gravity`, `physics.gravityDelayMs` | `physics.*` |
| `inventory.anvilStockTons`, `inventory.reorderAtTons` | `inventory.*` |
| `safety.hazardLevel`, `safety.mandatoryGear` | `toonSafety.*` |
| `job.scan.objects`, `job.scan.minWeightKg`, `job.scan.intervalSeconds`, `job.suspend.until`, `job.suspend.hangTimeMs`, `job.onTimeout` | `job.*` of the JobInstance |

`state.simulations` keeps the last five results.

Action:

- `POST /api/tenants/{key}/simulations` with `{ "part" }`, one of `catalogParts`. The application drops the part off a ledge. The worker suspends it when the part's kind is in `job.scan.objects` and its weight, from a table in the code, is at least `job.scan.minWeightKg`. A suspended part hangs for `job.suspend.hangTimeMs`, then the worker lets go. After that, or at once for a part that is not suspended, the part falls when `simulation.gravity` is above 0 (the result has the duration of the fall) and drifts off the ledge when it is 0. The result has `suspended`, `hangTimeMs`, `falls`, `fallMs`, the drawing (`rendering.style`, `.outlines`, `.speedLines`) and a verdict in words. The SPA animates it.

#### 3.6 `social`: ScorpioSlack

Tenants: `exe.globex.social.doomsday-ux`, `exe.globex.social.talent-acquisition`.

| `settings` | From |
| --- | --- |
| `channel`, `members` | `appUsage.channel`, `appUsage.members` |
| `channels.defaults` | `social.channels.defaults` |
| `messages.maxLength`, `messages.editWindowMinutes` | `social.messages.*` |
| `moderation.profanityFilter` | `social.moderation.profanityFilter` |
| `gifs.enabled`, `gifs.rating`, `gifs.favourites`, `gifs.quotaPerDay` | `social.gifs.*`, `appUsage.teamBuilding.gifQuotaPerDay` |
| `countdown.title`, `countdown.endsAt`, `countdown.message` | `social.countdown.*` |
| `pinned`, `poll.enabled`, `poll.question`, `icebreaker`, `reactions.default` | `social.pinned`, `social.polls.*`, `appUsage.teamBuilding.icebreaker`, `social.reactions.default` |
| `welcomeMessage` | `lairCompliance.welcomeMessage` |

`countdown.endsAt` moves with every read (the template sets it seven days from now), so the SPA leaves it out of every comparison. `state.messages` keeps the last twenty, `state.gifsToday` counts, `state.votes` holds the session's vote.

Actions, all with fixed inputs:

- `POST /api/tenants/{key}/messages` with `{ "message" }`, the id of one of five canned messages in the code (one is rude): masked by `moderation.profanityFilter`, refused over `messages.maxLength`.
- `POST /api/tenants/{key}/gifs` with `{ "gif" }`, one of `gifs.favourites`: refused when `gifs.enabled` is false or the session's count reached `gifs.quotaPerDay`.
- `POST /api/tenants/{key}/poll-votes` with `{ "option" }` (`a` or `b`): refused where `poll.enabled` is not true.

### 4. The Director

An ASP.NET Core service, `42.Platform.Exhibition.Director`, on `Shared`.

#### 4.1 The catalog

Each scenario is a JSON file, `Director/src/Scenarios/{id}.json`, embedded in the assembly and validated at the start (an invalid catalog stops the service):

```json
{
  "id": "kaboom",
  "title": "Rename the tickets",
  "teaser": "BOOM is fine. KABOOM is better.",
  "story": "BoomDesk numbers its tickets with the prefix that its Application sets …",
  "level": "Application",
  "summary": "One value on the Application; both Departments inherit it.",
  "holdSeconds": 60,
  "steps": [
    {
      "id": "prefix",
      "title": "Change the prefix on the Application",
      "explain": "One JSON Patch on the configuration of usg.acme.crm. Both Departments of Acme inherit it.",
      "outcome": "Accepted",
      "write": {
        "kind": "ConfigurationPatch",
        "key": "usg.acme.crm",
        "apply":   [ { "op": "replace", "path": "/crm/tickets/prefix", "value": "KABOOM" } ],
        "restore": [ { "op": "replace", "path": "/crm/tickets/prefix", "value": "BOOM" } ]
      },
      "effects": [
        {
          "app": "crm",
          "tenants": [ "exe.acme.crm.rocket-skates", "exe.acme.crm.tunnel-painting" ],
          "baseline": { "tickets.prefix": "BOOM", "tickets.numberFormat": "BOOM-000000" },
          "expect":   { "tickets.prefix": "KABOOM", "tickets.numberFormat": "KABOOM-000000" },
          "unchanged": [ "exe.globex.crm.talent-acquisition" ],
          "note": "Both BoomDesk Departments number their tickets KABOOM. LairForce keeps its own prefix."
        }
      ]
    }
  ],
  "admin": [ { "label": "Compare the stage with default", "path": "modeling/compare?key=usg.acme.crm&to=default" } ]
}
```

- **`level`** is one of the project's type names (`Solution`, `Company`, `Application`, `Department`, `AppUsage`, `Job`, `JobInstance`) or `KeyValue`; `summary` says it in words.
- **Kinds of a write:**

| `kind` | Call | `apply` / `restore` |
| --- | --- | --- |
| `ConfigurationPatch` | `PATCH v1/{org}/{project}/{view}/configuration/{key}`, `application/json-patch+json` | A JSON Patch (RFC 6902) of `replace` operations over the own document |
| `AnnotationPatch` | `PATCH v1/{org}/{project}/{view}/annotations/{key}`, `application/merge-patch+json` | A merge patch of `Values`, `IsDisabled` or `ExpiresAt` |
| `KeyValueSet` | `PUT v1/{org}/{project}/{view}/key-values/{key}` | `{ "Value", "ContentType" }` of a public pair, with the content type of the set |

- **`outcome`** is `Accepted` or `Refused`. A `Refused` step is a write that the platform must answer with `409` (a schema): it has no `restore`, and a run fails if the platform accepts it.
- **`effects`** say what the applications must show: per application and tenants, the values at paths of `settings` (or `status`) before (`baseline`) and after (`expect`), with the same paths in both. Tenants whose values differ get an effect each. `unchanged` lists tenants of the application that the SPA shows as untouched. The SPA reads the effects; the Director does not.
- **`admin`** are paths below `{adminUrl}/{organization}/{project}/{view}/`, the comparison or page that fits the write: the comparison of views for a configuration, the comparison of the selection for an annotation, the pair for a key/value pair. None leads to the list of versions, which is not paged.
- **The baseline of the stage** is one more file, `Scenarios/_baseline.json`: writes that are applied only, before the catalog is restored. It clears `ExpiresAt` of `exe.acme.crm.rocket-skates` and `exe.globex.social.doomsday-ux` in the stage, so the scenarios do not end with the two dates of the set. It writes once, and nothing afterwards.

The first catalog:

| `id` | Change | Level | What the visitor sees |
| --- | --- | --- | --- |
| `kaboom` | `usg.acme.crm`: `/crm/tickets/prefix` `BOOM` → `KABOOM` | Application | Both BoomDesk tenants number tickets `KABOOM-…`; LairForce does not |
| `slow-skates` | Annotation `cnt.acme.rocket-skates`: value `topSpeedKmh` 1200 → 900 | Department, an annotation value behind a JSON Logic binding | Tickets of Rocket Skates drop from `critical` to `high` |
| `contract-over` | Annotation `exe.acme.crm.rocket-skates`: `IsDisabled` true | AppUsage, lifecycle | BoomDesk refuses to work for Rocket Skates |
| `hang-time` | `cnt.acme.anvil-logistics`: `/physics/gravityDelayMs` 3000 → 8000 | Department, reaching a JobInstance through `@config` | The anvil hangs for eight seconds before the worker lets go |
| `gravity-on` | `usg.acme.cad`: `/cad/simulation/gravity` 0 → 9.81 | Application | Parts fall instead of drifting off |
| `nine-lives` | `usg.acme.hr`: `/hr/survivalTracking/livesPerEmployee` 9 → 10 (refused by the schema), then 9 → 3 | Application, with a schema | The platform refuses 10; three hearts in every ToonDayHR Department |
| `more-leave` | `rst.hr`: `/hr/leave/baseDays` 20 → 25 | Solution | `leave.totalDays` grows by five in all four HR tenants: 27, 30, 22 and 35 become 32, 35, 27 and 40 |
| `west-coast` | Pair `globex.takeover.target`: `East Coast` → `West Coast` | A key/value pair | The countdown of both ScorpioSlack channels reads "West Coast takeover" |
| `gif-freeze` | `exe.globex.social.doomsday-ux`: `/appUsage/teamBuilding/gifQuotaPerDay` 10 → 0 | AppUsage | No GIFs in `#doomsday-device-ux`; the other channel keeps its 50 |
| `rebrand-acme` | Annotation `sbt.acme`: value `brandColor` `#E8412C` → `#0E8A7D` | Company, across Solutions | The six Acme tenants of CAD, CRM and HR turn teal; Globex stays purple |

Every `restore` value is the value of the data set `exhibit`. A test reads the set's files and fails when one differs (section 8).

#### 4.2 A run

- **The stage** is `Preparing` from the start of the process until the first restore of the catalog has ended, then `Free` or `Busy`. It is busy from the start of a run until the run is `Restored`, or `Failed` with every restore done.
- **States of a run.** `Applying` → `Applied` → `Restoring` → `Restored`, or `Failed`.
- **Start.** The Director first restores the scenario (heals a stage that is off its baseline), then sends the steps in order.
- **A step that fails** stops the run. The Director restores the whole scenario, every step with a restore in reverse order, the failed one included: a write can fail after it was stored. The run is `Failed` with the step's error.
- **Hold.** After the last step the run is `Applied` for `holdSeconds` (at most 120). The person who started it can restore earlier.
- **Restore.** The `restore` of every step, in reverse order.
- **Failures of a write.** Transient ones (a network error, a timeout, `408`, `429`, `5xx`) are sent again: twice at once with a backoff, and for a restore every 15 seconds after that, while the stage stays busy. Any other `4xx` is definitive: no retry, an error in the log, and the scenario is unavailable until the next start; the stage is free for the others. `401` or `403` makes the whole stage unavailable.
- **The HTTP clients.** The SDK clients of the Director do not carry the default resilience handler of the service defaults (its attempt timeout drops the answer of a write that the API still completes); the retries above are the Director's own. Every write is idempotent.
- **Start of the service.** The baseline, then the restore of the whole catalog, with the same retries. A crash or a scale to zero in the middle of a run so leaves nothing behind for longer than the next start.
- **Stop of the service.** The Director refuses new runs and restores a run that is `Applying`, `Applied` or `Restoring`, within the grace period of 30 seconds.
- **One replica, for a short time two processes.** The stage is a lock in memory, so the Director runs with at most one replica. At a new revision the old replica runs until the new one is ready. So the new process repeats the restore of the catalog once, 90 seconds after its start, when no run is on stage.
- **The record of a write.** What was sent and what came back: method, path, content type and body, the status, the platform's `ErrorCode` (and its `Message` for the `409` of a `Refused` step), the duration, the number of attempts, and the new version of a configuration. A `DelegatingHandler` on the SDK's client takes the method, path and status from the real request, and never the `Authorization` header.

#### 4.3 Endpoints

| Route | Access | Answer |
| --- | --- | --- |
| `GET /` | anyone | `{ "app": "director", "version" }` |
| `GET /api/scenarios` | anyone | The catalog as it will be played |
| `GET /api/stage` | anyone | The stage |
| `POST /api/runs` with `{ "scenario" }` | a visitor | `201` at once, with the run in `Applying` |
| `POST /api/runs/{id}/restore` | the visitor who started it | `202`; `403` `NotYours`; `409` `RunNotApplied` |

The three `GET` routes take no credential and ignore an `Authorization` header.

`GET /api/scenarios`:

```json
{
  "stage": { "organization": "fourth-wall", "project": "toons-and-tyrants", "view": "stage" },
  "scenarios": [
    {
      "id": "kaboom", "title": "…", "teaser": "…", "story": "…", "level": "Application", "summary": "…",
      "holdSeconds": 60, "available": true, "unavailable": null,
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
      "admin": [ { "label": "…", "path": "…" } ]
    }
  ],
  "now": "…"
}
```

`GET /api/stage`:

```json
{
  "state": "Busy",
  "live": true,
  "run": {
    "id": "…", "scenario": "kaboom", "state": "Applied", "restoring": false,
    "startedAt": "…", "appliedAt": "…", "restoresAt": "…", "restoredAt": null,
    "error": null,
    "steps": [
      {
        "id": "prefix", "outcome": "Accepted", "state": "Done",
        "apply": {
          "request": { "method": "PATCH", "path": "…", "contentType": "…", "body": [ … ] },
          "response": { "status": 200, "code": null, "message": null },
          "durationMs": 412, "attempts": 1, "version": 4, "at": "…"
        },
        "restore": null
      }
    ]
  },
  "recent": [ ],
  "now": "…"
}
```

- **`state`** is `Preparing`, `Free` or `Busy`. **`live`** is true from the start of a run until 60 seconds after it ended: the applications read at their fast intervals while it is.
- A step is `Pending`, `Sending`, `Done` or `Failed`. `restoring` is true while the restore of a failed run is still tried.
- A run leaves `run` when it is `Restored`, or `Failed` with every restore done, and is then the first of `recent` (five runs). The SPA follows a run by its id, in `run` and then in `recent`.
- **`POST /api/runs`** also answers `401` `Unauthorized`; `404` `ScenarioNotFound`; `409` `StageBusy` with the stage (also while `Preparing`) or `ScenarioUnavailable`; `503` `PlatformUnavailable`; and `429` with `retryAfterSeconds` and one of the codes `TooSoon`, `VisitorLimit`, `ScenarioLimit`, `DailyLimit`.
- **Whose run it is** is not in the stage: the SPA keeps the id of the run that its own `POST` returned in `sessionStorage` and offers **Put it back** for it. The Director still decides by the token.

#### 4.4 Visitors

- **The token goes only with the two `POST` routes.** It is validated by these rules, the API's own (`Access.AuthKit/src/AuthKitTokenSource.cs`):
  - RS256 only, a clock skew of 30 seconds, `exp` required;
  - the exact issuer `Director:Visitors:Issuer` (only a trailing slash may differ);
  - one of `Director:Visitors:Audiences`;
  - a subject that starts with `user_`;
  - no top-level `act` in the validated payload, whatever its value (a WorkOS impersonation).
- **The keys** come from the bare key set `Director:Visitors:JwksUri`, by default `https://api.workos.com/sso/jwks/{Director:Visitors:ClientId}`, cached and refreshed as the API does. WorkOS publishes no discovery document for this issuer.
- **Any signed-in person may start a run.** The Director does not check the membership of the exhibition.
- **The token is never logged, stored or sent on.** The Director calls the platform only as its machine. It keeps a salted hash of the subject in memory, for the restore and the limits.
- **Outside Development** the Director refuses to start without an issuer, a key source and an audience.
- **Development.** `Director:Visitors:Mode` `Open` accepts every caller as one visitor. The Director refuses to start with it outside the Development environment, and when `CONTAINER_APP_NAME`, `KUBERNETES_SERVICE_HOST` or `WEBSITE_SITE_NAME` is set.
- **Limits**, in `Director:Limits`: 20 seconds between two starts, 10 runs per visitor per hour, 20 runs per scenario per day and 100 runs per day. The counters live in the memory of one process and start again after a scale to zero or a new revision. Across restarts two bounds hold: one run at a time, and 20 seconds between two starts. So the limits slow an abuser down; what bounds the stage is that a run needs a signed-in account and that the versions it adds (two per patched configuration and run) expire after 365 days. A reached daily limit closes **Start** for everyone until the next day or the next start of the Director.

#### 4.5 The machine

The Director binds `StorytellerCredential.FromEnvironment()` to the organization and project of `Director:Stage` (`Organization`, `Project`, `View`; defaults `fourth-wall`, `toons-and-tyrants`, `stage`) and registers `AddStorytellerSdk` with `AddStorytellerCredential`. Its machine has the scopes `AnnotationWrite` and `ConfigurationWrite` and no restriction to an annotation (a restricted machine cannot write key/value pairs). With the endpoint set and no credential variable, the Director starts, serves the catalog and answers `503` `PlatformUnavailable` to a run. Outside Development it refuses to start when `Director:Stage:View` is `default`.

### 5. The SPA

`src/Platform/Exhibition/ui/src`, package `@42for.net/2splatform.exhibition`, on the stack and the versions of the admin UI: Vue 3.5, Vite, Vue Router (file based), Nuxt UI 4 with `primary: 'purple'` and `neutral: 'zinc'`, Pinia, TanStack Query, Zod, `@workos-inc/authkit-js`, and the TypeScript SDK as a `file:` dependency. No telemetry.

The admin UI's files that it needs:

- **Copied as they are:** `build/sdk-freshness.ts`, `build/mock-service-worker.ts`, `build/write-environment-config.ts`, `.npmrc` (`install-links`), `.nvmrc`, the lint, prettier and tsconfig files, `app/utils/return-to.ts`.
- **Adapted:** `build/prepare-local.mjs` and the `file:` dependency (the SDK is one folder further: `../../../Storyteller/sdk.typescript/src`), `build/dev-mock.ts` (port 5184, the mock's states), `build/environment-config.ts` with its two unit tests (no Sentry or PostHog, the new origins), `playwright.config.ts` (4184), the `.esproj`, `app/boot/auth.ts` (below), and a `.gitignore` with `!.env.e2e` (the root ignores `*.e2e`).

#### 5.1 Configuration

`/app-config.json`, written at deploy, then `VITE_*` for development:

```json
{
  "apiBaseUrl": "https://api.2s.42for.net/api",
  "authApiHostname": "",
  "authLocalStorageSession": true,
  "adminUrl": "https://app.2s.42for.net",
  "directorUrl": "https://…",
  "apps": { "cad": "https://…", "crm": "https://…", "hr": "https://…", "social": "https://…" },
  "environmentName": "production"
}
```

- **Variables:** `VITE_API_BASE_URL`, `VITE_AUTH_API_HOSTNAME`, `VITE_AUTH_LOCAL_STORAGE_SESSION`, `VITE_ADMIN_URL`, `VITE_DIRECTOR_URL`, `VITE_APP_CAD_URL`, `VITE_APP_CRM_URL`, `VITE_APP_HR_URL`, `VITE_APP_SOCIAL_URL`, `VITE_ENVIRONMENT_NAME`. The deploy step takes the same names without `VITE_`.
- **Rules.** The API, the admin UI, the Director and the four applications are required. At deploy they are absolute `https` URLs, stored without a trailing slash. A relative value is allowed in development and the mock.
- **`staticwebapp.config.json`** has the admin UI's headers and fallback. Its `connect-src` is `'self' __API_ORIGIN__ __DIRECTOR_ORIGIN__ __APP_CAD_ORIGIN__ __APP_CRM_ORIGIN__ __APP_HR_ORIGIN__ __APP_SOCIAL_ORIGIN__ https://api.workos.com https://__AUTH_HOSTNAME__`, filled at deploy; `script-src` stays `'self'`.

#### 5.2 Routes

| Route | Content |
| --- | --- |
| `/` | The wizard; the step is in the query (`?step=`) |
| `/callback` | The return from AuthKit, then back to where the visitor was |
| `/apps` | The four applications |
| `/apps/[app]` | One application, with its tenants (`?tenant=` carries the key) |
| `/scenarios` | The catalog and what is on stage now |
| `/scenarios/[id]` | The player of one scenario |

A header on every page links the wizard, the applications, the scenarios and the admin UI, shows who is signed in, and has **Sign out**, which returns to `/`.

#### 5.3 The session

- **The SPA mounts without waiting for the 2S API.** The sign-in boots in the background: `GET v1/auth/configuration`, then the AuthKit client. The applications and the catalog work while it boots and when it fails.
- **States:** `loading`; `unavailable` (the API or AuthKit failed; **Retry**); `signedOut`; and `signedIn` with the account `missing` (`getAccount()` answers `404`), `notMember`, or `member` (a role on `{organization}.{project}` of `getExhibition()` in the account's `AccessMap`).
- **`getAccount()`, `getExhibition()` and `joinExhibition()` are called only when signed in.** `joinExhibition()` answers the account, which the SPA takes.
- **No redirect by surprise.** A `401` of the SDK or a failed refresh sets the session to `signedOut` with a notice. Only the buttons of the wizard start a sign-in.
- **The return.** The `state` of a sign-in carries where the visitor was, a same-origin path through `safeReturnTo`. A failed callback returns to the account step with the error.

#### 5.4 The wizard

Five steps, in the house pattern of the admin UI's onboarding (a list of numbered steps, the step in the query, focus on the step's heading):

1. **Welcome.** Fourth Wall Software, Acme Corp and Globex in three sentences, and what the next minutes hold.
2. **An account.** **Create an account** (`signUp()`) and **I have one** (`signIn()`), with the note that a new account sets up an authenticator app. Back from AuthKit, the step shows the person's name.
3. **The exhibition.** Signed out, it says what the exhibition is and points to step 2. Signed in, `getExhibition()` shows its description, and **Join the exhibition** calls `joinExhibition()`, which also creates the account. Above the button stand the two facts of the admin UI's onboarding in a sentence each, with its links: the data is hosted in the EU, with the sub-processors, and WorkOS signs people in while 2S decides the access. Below it stands the line about the Customer License Agreement and the Data Processing Agreement. A member sees "You are in" and links to the admin UI: the exhibition and its stage, with the note that the admin UI asks for one more click to sign in. A `404` says that the exhibition is closed for now; a `409` or `500` of the join shows the failure with **Try again**; in each case the wizard goes on.
4. **The applications.** One card per application: what it is, who uses it, one thing to try, and how to read it: a tenant is an AppUsage, the application reads the platform every half minute and every few seconds while a scenario plays, and nothing is deployed when a value changes.
5. **The scenarios.** The catalog, with the first scenario (`kaboom`) in the player, in place: the wizard itself plays a scenario and highlights its effect. The other scenarios open at `/scenarios/[id]`.

Steps 2 and 3 can be skipped: the applications are open to everyone. Starting a run needs the sign-in, and the membership while the exhibition is offered. A visitor who presses **Start** without them goes to step 2 with the target (`/?step=account&then=/scenarios/{id}`) and comes back to it.

#### 5.5 The applications

One page component per application, with a tenant switcher and four parts:

- **The application itself**, playful and small: BoomDesk's ticket desk, ToonDayHR's roster with hearts, LooneyCAD's ledge with a part that hangs and falls or drifts (an SVG scene, animated from the result of the simulation), ScorpioSlack's channel with the countdown, the pinned messages and the GIF button.
- **"What the platform says"**: the `settings` as a list of paths and values, with the time since the last read. A value that changed since the previous poll flashes and stays marked for ten seconds, with the old value beside it. The first poll, and the first after a pause, mark nothing.
- **The configuration as read**: the resolved document of the tenant, on demand.
- **Links to the admin UI**: the tenant's annotation and its configuration with the composition.

A tenant that is not `Active` shows its status in place of the actions.

- **The brand color** is only a fill: a band and a badge. The text on it is black or white, whichever contrasts more. It is never a text or border color. The SPA checks `#RRGGBB` again before it sets the color, and renders every value of a backend as text.
- **Polling.** `GET /api/tenants` of the open application every 10 seconds, and every 3 seconds while the stage is live. `GET /api/stage` every 3 seconds on the scenario pages and the wizard's last step.
- **Pause.** The SPA stops polling when the page is hidden, when the visitor presses **Pause updates**, and after 3 minutes without a pointer, key, wheel, scroll or touch event: a banner says that the exhibition paused to let the applications sleep, and one click resumes.
- **Waking up.** An application is woken (`GET /`) only when the visitor opens it or a scenario needs it. From 2 seconds without an answer the page says that the application is waking up; after 60 seconds, that it cannot be reached, with **Retry**.
- **`429`.** The SPA waits `retryAfterSeconds`, says so in the banner, and returns to its interval after a good answer.

#### 5.6 The scenario player

One component, used by the wizard's last step and by `/scenarios/[id]`.

- **The script.** The story, then each step with its explanation and the exact call: method, path and body. During a run each step shows its state, the status that came back and the time it took. A `Refused` step shows the platform's answer.
- **The effect.** For every effect of the scenario, the affected tenants of the application, in a compact form of the application's own page. The marks come from the tenant's current view, not from having seen the change: applied when every path equals `expect`, restored when the run is `Restoring` or `Restored` and every path equals `baseline`. The old value beside a new one is the baseline. So a visitor who reloads, arrives during the hold or watches another visitor's run sees the same. An effect that is not seen 30 seconds after its step says that the application has not noticed yet, with the tenant's read state.
- **Before a start.** The player wakes the scenario's applications when it opens. **Start** is enabled once each of them answered `GET /api/tenants`.
- **Controls.** **Start**, the countdown of the hold, **Put it back** for the visitor's own run, **Next scenario**, and the way back to the wizard.
- **A busy stage.** When another visitor's run is on stage, the player shows which scenario plays and when it ends, lets the visitor watch its effect, and offers **Start** again afterwards. A stage that is `Preparing` says so.
- **Links** to the admin UI: the scenario's `admin` entries.
- **On a phone** the script and the effect are two tabs; **Start** opens the effect, and its tab shows the count of changed values.

#### 5.7 Mock mode and accessibility

- **`npm run dev:mock`** runs the SPA without any backend. MSW answers the SDK's calls, the four applications and the Director.
- **Fixtures inside the package**, `app/mock/fixtures/`: `scenarios.json` is the Director's real answer of `GET /api/scenarios`, `stage.json` a stage with a finished run, and `{app}.tenants.json` each application's answer of `GET /api/tenants` at the baseline, with the time members fixed. The .NET tests produce these files and fail when one differs (a variable rewrites them); a Vitest test parses each with the SPA's Zod schemas. So the mock cannot part from the backends unnoticed.
- **The mock's behavior.** A run sets the `expect` values of its effects on the mock tenants, holds and restores. The actions answer in a simplified form.
- **States of the mock.** Signed out by default, with `401` for the user-only calls; `?mock-state=signed-in`, `member` or `closed`. `window.exhibitionMock` has `startRunAsOther`, `setState` and `reset`.
- **Accessibility.** WCAG 2.1 AA by axe on every screen, in light and dark, and once while `rebrand-acme` is applied. Every animation has a still form under `prefers-reduced-motion`. A change is announced once per poll and application ("3 values changed in BoomDesk") in a polite live region; the time since the last read is outside it.

### 6. Local development

`src/Platform/Exhibition/Aspire.Host` is an AppHost of its own, beside the platform's, as the Storyteller playground has. Its launch settings use a third set of ports: the dashboard on 17494 and 15275, with 21238, 23235 and 22421.

```csharp
var endpoint = builder.AddParameter("storyteller-endpoint");
var crmReader = builder.AddStoryteller("storyteller-crm", endpoint)
    .WithView(organization, project, view)
    .WithApiKey(builder.AddParameter("crm-api-key", secret: true));
// … one reader per application, and "storyteller-director" for the writer
```

- **Machines as in production.** One reader per application, each made with `-a rst.{solution}`, and the writer with `-w`: five keys in the user secrets of the host. A reader that is restricted behaves differently from one that is not, so the local run uses the restricted ones.
- **The applications** get `.WithReference(reader).WithStorytellerKey("rst.{solution}")`, the Director `.WithReference(writer)` and `Director__Stage__Organization`, `__Project` and `__View` through `WithEnvironment` (`WithView` only prefixes keys). Each runs on its fixed port, with `Exhibition:Cors:AllowedOrigins` of the SPA, `Exhibition:Director:Url` and `Director:Visitors:Mode` `Open`.
- **The SPA** is `AddViteApp("exhibition-ui", "../../ui/src", "dev:aspire")` on 5183 with the `VITE_*` variables of the six services and a parameter for the admin UI's URL (`http://localhost:5173`). Its installer runs `npm run prepare:local`, which needs the TypeScript SDK built: the platform's host does that, and it runs first.
- **What a developer does once:** run the platform's host, seed `exhibit` into the view `stage`, make the five machines with `sform` and put their keys into the user secrets. `docs/Platform/Exhibition/local-development.md` has the commands.
- **Sign-in on 5183** needs the redirect URI, the sign-out URI and the CORS origin of `http://localhost:5183` in WorkOS staging; without them, `npm run dev:mock` shows everything but the real platform.

### 7. Deployment

#### 7.1 Templates

A second entry point in `src/Platform/Deployment/`, as `domains.bicep` is one: `exhibition.bicep` at subscription scope with `parameters/prod.exhibition.bicepparam`, deployed as `prod-2sx-main`. It never runs the platform's template.

- **Names.** The product code `2sx` (the 2S exhibition). `naming.bicep` gets `exhibitionResourceNames(environment, product, regionCode)` with its own closed type, and `exhibitionResourceTags(environment)` with `product: '2s-exhibition'`:

| Resource | Name |
| --- | --- |
| Resource group | `prod-2sx-eusec-rg` |
| Log Analytics workspace | `prod-2sx-log` |
| Container Apps environment | `prod-2sx-cae` |
| Container Apps | `prod-2sx-director-ca`, `prod-2sx-cad-ca`, `prod-2sx-crm-ca`, `prod-2sx-hr-ca`, `prod-2sx-social-ca` |
| Identities | `prod-2sx-director-mi`, `prod-2sx-cad-mi`, … |
| Static Web App | `prod-2sx-app-swa` |
| Budget | `prod-2sx-budget` |

- **New modules**, generic where `mcp.bicep` is not: `modules/container-environment.bicep` (the environment on the Consumption profile and its diagnostic setting), `modules/container-app.bicep` (one app: name, container name, image, identity, settings, replicas, cooldown; TCP probes on 8080; no secrets; Container Apps Contributor on the app for the deployment principal when one is given), `modules/log-workspace.bicep` (a workspace with a daily cap), `modules/staticwebapp-domain.bicep` (the custom domain), `modules/budget.bicep` (a budget at the group's scope, removed with the group). `modules/identity.bicep`, `modules/staticwebapp.bicep` and `modules/mcp-existing.bicep` are used as they are.
- **Parameters:** `staticWebAppLocation` (`eastus2`), `logDailyCapGb` (`0.05`), `exhibitionBudgetAmount` (10), `exhibitionBudgetStartDate`, `exhibitionDeploymentPrincipalId`, `storytellerAudienceAppId`, one machine id per service, `directorMinReplicas` (0), `appsExist`, one initial image per service, `bindCustomDomain`, the host names of the API and the admin UI, and `authKitDomain`, `authKitCustomDomain`, `authKitClientId`, `authKitAudience` and `authKitAudiences` with the names and meanings of `main.bicep`.
- **Each service** has its own user-assigned identity, with no Azure role, 0.25 vCPU and 0.5 GiB, `minReplicas` 0, `maxReplicas` 1 and a cooldown of 300 seconds.
- **Settings.** `STORYTELLER_ENDPOINT` always, and `STORYTELLER_KEY` for the applications. `STORYTELLER_CLIENT_ID`, `STORYTELLER_MANAGED_IDENTITY_RESOURCE` (`api://{storytellerAudienceAppId}`) and `STORYTELLER_MANAGED_IDENTITY_CLIENT_ID` are written together, and only when that service's machine id and the audience application id are both set: a half-set credential stops a service at its start, and the first run has neither. Then `Exhibition__Cors__AllowedOrigins__0`, `Exhibition__Director__Url` for the applications, and for the Director `Director__Stage__*` and `Director__Visitors__Issuer`, `__Audiences__{n}`, `__ClientId`, computed from the AuthKit parameters as `modules/functions.bicep` does for the API. No secret anywhere.
- **Images.** Public ghcr packages `akobr/2s-exhibition-{director,cad,crm,hr,social}`. The two-phase pattern of the MCP server: `appsExist = false` with the initial images for the first run, then `true`, and the template keeps what the workflow deployed.
- **The Static Web App** on the Free plan, with the custom domain `exhibition.2s.42for.net` behind `bindCustomDomain`, set once the CNAME resolves. The backends keep their default host names: only the SPA is user-facing.
- **Outputs:** the DNS record, the host names of the six services, and the principal ids of the identities (the subjects of the machines).
- **The platform's template** changes in one place: `additionalCorsOrigins` (`main.bicep`, `modules/functions.bicep`), with `https://exhibition.2s.42for.net` in `prod.bicepparam`. Its two budgets also count the exhibition's Container Apps; the runbook says so, and the amounts are the owner's.

#### 7.2 Workflow `Platform.Exhibition.yml`

- **Triggers.** A pull request and a push to `main` that touches `src/Platform/Exhibition/**`, `src/Platform/Storyteller/DbCreator/src/data-sets/exhibit/**` (the catalog test reads it), `src/Libraries/Platform/Storyteller/**`, `src/Platform/Storyteller/Sdk.NSwag/**`, `Abstractions.Annotations/**`, `KeyValues.ClientEncryption/**`, `sdk.typescript/**`, `conformance/project-settings.json`, `src/Platform/Aspire.ServiceDefaults/**`, the root build files or the workflow.
- **Checks.** The unit tests of the seven .NET test projects. For the SPA: the SDK installed and built first, then lint, type check, unit tests and build, with Node from `.nvmrc`. The e2e tests in the Playwright container of the locked `@playwright/test` version.
- **Images.** A run by hand on `main` always builds the five images (a matrix), once per commit.
- **Deployment** runs, by hand and on a push to `main`, only when the repository variable `PLATFORM_EXHIBITION_DEPLOY` is `true`; a push builds images only then too. So a push before the environment exists does nothing and fails nothing. In the environment `prod.42.Platform.Exhibition` (deployments from `main` only, with a required reviewer, as `prod.42.Platform`): `az containerapp update --image` for the five apps with a wait for the new revision, the Director last, and the upload of the SPA with its `app-config.json`.
- **`Platform.Deployment.yml`** builds the new entry point and its parameter file too.

#### 7.3 What the operator does by hand

`docs/Platform/Deployment/runbook-exhibition.md` lists it in order:

1. Register the view `stage` with its own description and seed it: `2sInitDb seed exhibit --view stage --public-pairs-only`, with the organization, project and owner of the exhibition.
2. The Entra application that is the audience of the federated machines (a new script beside `New-TokenExchangeApplication.ps1`); its id into the parameter file.
3. A run of the workflow by hand that builds the five images; the five packages made public, and one pulled without a sign-in.
4. The deployment application `2S Exhibition Deployment` (`New-DeploymentApplication.ps1` with its own display name and the new environment); its principal id into the parameter file. The platform's deployment identity gets no credential for this environment.
5. The first run of `exhibition.bicep`: `appsExist = false`, the initial images, the budget's first month, no machine ids.
6. `Federated` in the project's machine policy, the trusted issuer with a maximum lifetime of 86,400 seconds, and five machines with the principal ids of the run's outputs as subjects: four readers with `AnnotationRead` and `ConfigurationRead`, each restricted with `-a rst.{solution}`, and the writer with `-w`.
7. The machine ids into the parameter file, and the second run with `appsExist = true`.
8. The WorkOS redirect URI, sign-out URI and CORS origin of the SPA (the admin UI's sign-out URI stays the default); `additionalCorsOrigins` through the platform's template; the DNS record and `bindCustomDomain`.
9. The GitHub environment, by a new `scripts/Set-ExhibitionGitHubEnvironment.ps1`: the protection rules, the variables from the outputs of `prod-2sx-main`, and the deployment token of the Static Web App.
10. `PLATFORM_EXHIBITION_DEPLOY`, then the first deployment by hand.
11. The acceptance checks (section 8) and the first week's checks: the API's request count and log volume against its cap, the two budgets, the number of members of the exhibition.
12. The go-live gate and the public pages (section 9).

It also has the levers and the way back: `Exhibition:Refresh:*`, `directorMinReplicas`, scaling an application to zero replicas, deleting the writer machine (it is read on every call, so this stops the Director at once), and restoring a version in a view by hand.

#### 7.4 Expected cost

- **The exhibition's own.** Nothing while nobody visits, except what the second log workspace takes in; its cap is 0.05 GB a day, because the free 5 GB a month is shared with the platform's workspace. A visit that opens two applications and plays scenarios for ten minutes keeps three or four apps warm for about fifteen minutes: about 0.02 to 0.03 USD. The ceiling of the compute, all five apps warm all month, is about 97 USD; requests past the subscription's shared 2 million a month cost 0.40 USD per million and are not capped. The budget of 10 USD warns at 5.
- **The platform's side.** The applications turn anonymous traffic into reads of the platform, bounded per application and not per visitor. Idle, with every application polled without a pause, that is 11 resolved reads in 30 seconds and four lists in 60: about 0.7 requests a second, 60,000 a day, each resolved read a full evaluation of about 40 point reads. While a run is on stage it is at most about 7 requests a second, for the minutes that the limits of 4.4 allow. A script can hold the idle ceiling; nothing but the intervals bounds it. Set against the API's log cap of 0.15 GB a day, the Flex Consumption grant and the 1000 RU/s, the idle ceiling is a few percent of each. The review records the measured request units of one resolved read if a platform is at hand; the runbook's first week measures the rest.

### 8. Tests and verification

- **`Shared`.** The order of the middleware; two different last entries of `X-Forwarded-For` get two buckets, and a forged first entry changes nothing; a `429` is a problem with CORS headers; a preflight is not counted.
- **`Apps.Shared`.** The directory, the snapshots (one read per interval and key, both speeds, the stale snapshot after a failure, no snapshot for a key outside the directory), the reader's defaults, the session store (no entry by a read, the expiry, the cap), a platform failure with a stack trace that reaches no answer.
- **Each application**, through `WebApplicationFactory<Program>` over a fake Storyteller API on Kestrel (one file, linked into the test projects, as the playground's `FakeApi`): the tenant views from fixtures of resolved documents, every action with its refusals, an inactive tenant, a platform that fails. For every effect of the catalog that names the application, the baseline view has every path with the baseline value.
- **The fixtures of resolved documents** come from the files of `exhibit`: computed by the platform's own merge and binding code where that runs without a database, otherwise derived by `inheritance.md`; either way checked against the two resolved documents printed in the data set's spec.
- **The Director.** The catalog's validation; a run from start to restore against a fake API that records the writes; a refused step; a failed step is restored too; transient and definitive failures; a busy and a preparing stage; the limits; the restore at the start, its repeat and the restore at the stop; visitor tokens with a test key set: valid, a second listed audience, a wrong audience, a wrong issuer, another algorithm, `"act": []`, expired; the `GET` routes ignore a token.
- **The catalog against the data.** For every write of every scenario, the test reads the file of the data set `exhibit` (linked into the test's output, read through `IFileSystem`) and checks that the target exists, that a `replace` path exists in the stored document, that the `restore` value is the stored one, and for a pair its content type and level. For every effect it checks the keys of `tenants` and `unchanged` against the set's annotations, and that each tenant is `Active` two years from now, by the set or by the baseline.
- **The mock's fixtures.** The Director's and the applications' tests produce the files of 5.7 and fail when one differs.
- **The SPA.** Vitest: the fixtures against the Zod schemas, the marks of an effect from a view, the comparison of two views, the pause of the polling, the session's states, the wizard's steps, the environment configuration and the CSP. Playwright on the mock, desktop and mobile: the wizard signed out through step 3 and into an application without a redirect, the wizard to the join, an action in each application, one scenario from **Start** to **Put it back** with its marks, a busy stage, and axe on every screen.
- **Bicep.** `az bicep build` of `exhibition.bicep` and `build-params` of its parameter file, and the platform's two again.

**Verification, recorded in the review:** the builds and every test above; the SPA's mock in a browser; and, if a local platform can be run for it without touching the owner's data, the applications and the Director against it: every application lists its tenants with a restricted reader, and every scenario of the catalog is played once, with every `expect` value seen and restored. What could not be run is said plainly.

**Acceptance at go-live, in the runbook:** the federated token of each of the five machines, a cold start, a forged `X-Forwarded-For` that moves no caller to another bucket, a run with a real visitor token, and one scenario from the deployed SPA.

### 9. Documentation

- **New:** `docs/Platform/Exhibition/exhibition.md` (the parts, the contracts, the decisions), `scenarios.md` (the catalog and how to write a scenario), `local-development.md`, `docs/Platform/Deployment/runbook-exhibition.md`, `src/Platform/Exhibition/README.md`.
- **Updated:**
  - `docs/Platform/Storyteller/access.md`: one conditional sentence with a link: a deployment that runs the exhibition playground also has the view `stage`, which only the Director's machine writes.
  - `docs/Platform/Storyteller/data-sets.md` and the README of `exhibit`: a paragraph on the stage, the same set seeded with `--view stage`.
  - `docs/Platform/Deployment/decisions.md`: an entry for the exhibition playground with the line "not deployed yet", which the last step of the runbook removes: the product code and the group, the Director as a second receiver of 2S user tokens and why (one WorkOS application), the two budgets, and the SPA's file as the second place of the wording about hosting and sign-in.
  - `docs/Platform/Deployment/runbook-azure-production.md`: "Adding the custom AuthKit domain" and "Enabling Multiple Applications in WorkOS" each get the step for the exhibition's parameter file.
  - `src/Platform/Deployment/README.md`, `src/Platform/ui.admin/README.md` (the exhibition's entries in the WorkOS checklist), `docs/Platform/development.md` (a link to the new local development page), `docs/github/workflows.md`, `docs/github/naming-convention.md`, `CLAUDE.md` (a row `Exhibition/` and the workflow).
- **Not yet:** the public pages (`docs/42for.net/platform/live-demo.md`, `road-map.md`, the home page). They say what exists, and the playground exists for visitors only after the operator's deployment. The runbook ends with them.
- **The go-live gate.** Without the custom AuthKit domain the SPA, as the admin UI, keeps the refresh token in `localStorage`, now on a second origin and for visitors from the public. `decisions.md` accepts that only while the owner and testers are the only users. So before a public page links to the playground, either the custom domain is in place (424-247) or the owner extends that acceptance in `decisions.md`. The runbook's last step asks for it; this change does not decide it.
- **Open work.** Pull request #228 (the data set `exhibit-tse`) edits `CLAUDE.md`, `data-sets.md` and the README of `exhibit` too. This change leaves the DbCreator bullet of `CLAUDE.md` alone and adds its paragraphs beside, so the second merge is a rebase without a rewrite.

### 10. Security review

- **Who can change the stage.** Only the Director's machine, with fixed bodies from the catalog. A visitor chooses a scenario id and nothing else.
- **What the writer machine reaches.** Every view of the exhibition's project: patches of annotations, writes of configurations (also with `force`), deletes and restores of versions, writes and soft deletes of public pairs. No secret, schema, template or management operation, and no other project. So "`default` is never written" holds by the Director's code and by its refusal of that view, not by privilege: the platform has no narrower one. The stage is not a project of its own because the join gives the Reader of one configured project, and the comparison of views needs both views in it.
- **The visitor's token** is a full 2S token. It goes to the API, and to the Director with the two `POST` routes only, over HTTPS; the Director validates it by the API's rules and keeps a salted hash of the subject in memory. No route logs or captures a header.
- **The browser session.** See the go-live gate of section 9. What compensates meanwhile: `script-src 'self'`, no third-party script or host beyond the six services and AuthKit, every value of a backend rendered as text, no telemetry, and **Sign out** in the header.
- **The applications are anonymous.** They return the configuration of the stage, which is the demo data of this public repository; the machines have no secret scope, so a secret binding stays as stored. A caller chooses neither the keys that are read (the directory decides) nor a body (fixed lists), and state is per session, created by an action, in memory, capped.
- **Load on the platform.** Section 7.4: bounded per application by the intervals; the rate limit per address protects the service only.
- **Runs** are limited as 4.4 says, and the limits are not bounds across restarts.
- **Machines** are least privilege: each application reads its Solution only, the Director writes and holds no secret scope. No credential is stored: federation with managed identities.
- **Deployment.** The exhibition's deployment application has Container Apps Contributor on the five apps and nothing else. The platform's deployment identity gets no way in through the new environment.
- **The exhibition's offer.** No account gets a role: the offer rule (one Owner, no other Administrator) is untouched. The wizard makes the join the call to action; the limits of the join are those of `access.md`, and the runbook watches the number of members.

### 11. Delivery

One pull request; every subject ends with `(424-361)`.

| Commit | Content |
| --- | --- |
| `docs(platform): plan the exhibition playground` | This spec |
| `feat(platform): add the application backends of the exhibition` | `Shared`, `Apps.Shared` and the four applications with their tests |
| `feat(platform): add the Director of the exhibition` | The Director, the catalog and their tests |
| `feat(platform): add the SPA of the exhibition` | The SPA with its mock mode and tests |
| `feat(platform): run the exhibition with its own Aspire host` | The AppHost |
| `feat(platform): deploy the exhibition to its own resource group` | The templates, the scripts, the CORS origin |
| `ci(platform): check, build and deploy the exhibition` | The workflow |
| `docs(platform): document the exhibition playground` | The documentation |
| `docs(platform): review the exhibition playground` | The review |

### Not in scope

- The deployment itself, the WorkOS and DNS changes, and the public pages: the operator's, after the merge.
- A sandbox per visitor, and a scenario that creates or deletes an annotation (it needs `Annotation.Manage`).
- Custom domains of the backends, telemetry of the SPA, and visual regression tests.
- Automation tests of the SPA against a deployed target with Testiny cases, as the admin UI has.
- A shared front-end package for the admin UI and the SPA: the SPA copies the files it needs.
- A paged list of versions without content in the platform, which the stage's history will want one day.
