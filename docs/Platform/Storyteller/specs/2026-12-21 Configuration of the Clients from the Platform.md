# Configuration of the Clients from the Platform

Linear: 424-368. It answers what section 8 of [The Platform Uses Its Own Configuration](2026-12-01%20The%20Platform%20Uses%20Its%20Own%20Configuration.md) left open: how `sform` and the admin UI use the platform's own configuration.

## Problem

`sform` and the admin UI run on the machines of end customers. Neither can hold a machine credential: whatever ships in a tool or a bundle can be read out of it. So both carry their own settings today, and a change of one (a rotated Sentry DSN, another PostHog project) needs a release of the tool or a deployment of the UI. Every deployment of the platform also gets the settings that were compiled for ours.

A key per client, restricted to one annotation and to reads, was considered and dropped: it would have to be created in every deployment before the first client can start, it would need its own rotation, and it would publish the whole annotation, secret bindings included, to whoever takes it.

## Current State

- **The API** reads its own configuration through the provider (`Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`), in Development only until phase 2, and takes one section, `Exhibition`. App settings win over the platform.
- **`sform`** ships `src/Platform/Cli/src/app.config.json` with `logging.sentryDsn`, `telemetry.postHogProjectToken` and `telemetry.postHogHost`. `Startup.ConfigureApplication` layers it under the user's settings, the user secrets of Development and the `SFORM_<section>__<key>` variables. `Program.InitializeHost` reads `LoggingOptions` and `TelemetryOptions` once per run, before the command.
- **The admin UI** takes `sentryDsn`, `posthogProjectToken` and `posthogHost` from `/app-config.json` (written by the deployment), else from `VITE_*` (`app/boot/app-config.ts`). `.env.development` commits the values of local runs. `public/staticwebapp.config.json` limits `connect-src` to origins that `build/environment-config.ts` fills in from the same values.
- **Sign-in** is already served by the platform: `GET v1/auth/configuration`, anonymous.
- `Authorization: ApiKey …` belongs to the machines: `MachineAuthenticationMiddleware` answers `401` for a key it doesn't know, before any function runs.
- `src/Platform/Exhibition/Shared/src/ExhibitionRateLimiter.cs` limits requests per client address with `System.Threading.RateLimiting`. The Storyteller API has no rate limit.

## Proposed Changes

### 1. The endpoint

`GET internal/v1/clients/configuration` (under the API's base URL, so `/api/internal/v1/clients/configuration`), a function of its own in `V1/InternalClientsHttp.cs`:

- **Outside the public API.** No `OpenApi*` attribute, so it is in no OpenAPI document and in no generated SDK. `internal/` is a prefix no other route has. It may change without a new API version, as long as released clients keep working.
- **The client key.** Header `X-2S-Client-Key` with a constant of the code base, compared in constant time. A missing or wrong key: `401` with `ClientKeyInvalid`. Not `Authorization`, which belongs to users and machines.
- **What the key is worth.** The repository is public, and the key ships in the tool and in the bundle. It keeps crawlers and casual callers out, and it marks the endpoint as not public. It protects nothing: every value the endpoint answers must be fit for anybody to read.
- The header, the key, the route and the answer's records are one contract, `Clients/` in `Abstractions.Access`, which the API and `sform` both reference. The admin UI has the same constants in TypeScript, and a unit test compares them with the C# source.

The answer, with the members that are set:

```json
{
  "Sform":   { "SentryDsn": "https://…", "PostHogProjectToken": "phc_…", "PostHogHost": "https://eu.i.posthog.com" },
  "AdminUi": { "SentryDsn": "https://…", "PostHogProjectToken": "phc_…", "PostHogHost": "https://eu.i.posthog.com" }
}
```

An absent member means "the platform says nothing": the client uses its own value. An empty string means "off". Without any setting the answer is `{}`, so a deployment needs no step before its clients work.

### 2. The settings of the API

A section `Clients` with `Sform` and `AdminUi`, each with `SentryDsn`, `PostHogProjectToken` and `PostHogHost` (`Clients/ClientsOptions.cs`), read per request through `IOptionsMonitor` and validated at the start and at every change. Each rule accepts only the public kind of a value, so a mistake can't publish a secret:

| Setting | Blank, or |
| --- | --- |
| `SentryDsn` | an absolute `https` URL with a public key and no secret part (`https://<key>@<host>/<project>`) |
| `PostHogProjectToken` | a project token, `phc_…`; a personal API key (`phx_…`) is refused |
| `PostHogHost` | an absolute `https` URL without user info, a query or a fragment |

The handler copies exactly these fields into the answer. The section is never serialized, so a member added to the configuration isn't published until the code publishes it.

`Clients` joins `OwnConfigurationEntryPoint.Sections`. Both conditions of the list hold: the consumer follows a change, and no key of it reaches beyond telemetry. A writer of the chain could send the anonymous telemetry of the clients to a project of their own, which the documentation names under Trust. The own configuration stays in Development until phase 2; until then a deployment can set `Clients__Sform__SentryDsn` and so on as app settings, or nothing.

### 3. Caching and the rate limit

- The answer comes from memory: no request reads Cosmos DB.
- `Cache-Control: private, max-age=300` and an `ETag` over the values; `If-None-Match` gets `304`. A `401` and a `429` are `no-store`.
- 60 requests a minute per client address and instance, a fixed window, counted before the key is checked. Over it: `429` with `RateLimited` and `Retry-After`. The address is the last entry of `X-Forwarded-For`, the one the front end of Azure appends; the entries before it come from the caller.

### 4. What clients may take

Only the three telemetry settings above. Not from this endpoint:

- **The address of the API**: the client needs it to ask.
- **The sign-in settings**: `v1/auth/configuration` has them, and a client id or a domain from a configuration that Contributors can write could send a sign-in elsewhere.

### 5. The order of the sources in the clients

Both clients use the same order, for each setting on its own:

> built-in default < the platform < local configuration

| | Built-in default | Local configuration, which always wins |
| --- | --- | --- |
| `sform` | constants of the tool, today's values | `app.config.json`, user secrets (Development), `SFORM_logging__sentryDsn`, `SFORM_telemetry__…` |
| admin UI | none in a build; `VITE_DEFAULT_*` of `.env.development` for local runs | `/app-config.json`, then `VITE_*` |

A local value that is set but empty turns the feature off, whatever the platform says. The values that ship in `app.config.json` and `.env.development` today would always win over the platform, so they move down to the built-in defaults. Without a value of the platform nothing changes for anybody.

### 6. sform

`PlatformConfiguration/ClientConfigurationProvider.cs`, used by a `PostConfigure` of `LoggingOptions` and `TelemetryOptions` that fills only what the local configuration leaves unset:

- The address is `general.baseUrl` as the commands use it (with `STORYTELLER_ENDPOINT` for a machine), under the rule of `StorytellerUrlRule`: `https`, or `http` on the own machine.
- The answer is kept in `client-configuration.cache.json` of the state directory, per API address, with its `ETag` and the time.
- **At most one wait per API address.** Without an entry the run waits up to 2 seconds. With one, the run uses it at once; an entry older than 1 hour is read again in the background, for the next run.
- A failure keeps what was read before and is remembered for 10 minutes. `401` and `404` (an older API, another key) count as an answer without values.
- No request when all settings are set locally, or when telemetry is turned off (`DO_NOT_TRACK`, `SFORM_TELEMETRY_OPTOUT`).
- It never fails a run and prints nothing. Its request isn't tracked by `RequestTargetHandler`, so it can't change which service an error message names.

### 7. The admin UI

`app/boot/client-configuration.ts`, called from `main.ts` next to the sign-in, not after it:

- One `fetch` with the key, 3 seconds at most, kept in `sessionStorage` for 5 minutes as the sign-in discovery is. A failure leaves the values unset and changes nothing in the boot.
- No request when all three settings are set locally, and none in the modes `e2e` and `test`, where telemetry never starts.
- **The CSP.** A deployed UI may connect only to the origins its deployment wrote. An optional variable `VITE_TELEMETRY_ORIGINS` (a list of `https` origins) adds the ones the platform's values need. A deployment that keeps `VITE_SENTRY_DSN` and the PostHog variables needs nothing.

### 8. Tests and documentation

- API: the answer, each validation rule, unknown members not published, the key, `ETag` and `304`, the rate limit and the address, the route's absence from the OpenAPI document, a change of the own configuration that reaches the endpoint, the tenant route list.
- `sform`: the order of the sources, the cache (first read, fresh, stale, failure, refusal, another address, a broken file), no request when turned off, and a run of the real tool against a local HTTP server.
- Admin UI: the order of the sources, the cache, the timeout and failures, the origins of the CSP, the constants against the C# source.
- `own-configuration.md`, `docs/42for.net/cli/sform.md`, the README of the admin UI, the deployment cookbook, `CLAUDE.md`.

### Out of scope

- The API's own configuration in production (phase 2), and Bicep parameters for `Clients`.
- Any other setting for the clients. Each new one needs a field in the contract, a validation rule and a reason why anybody may read it.
