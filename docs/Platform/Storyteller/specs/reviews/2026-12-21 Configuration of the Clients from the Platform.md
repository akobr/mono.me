# Configuration of the Clients from the Platform

Linear: [424-368](https://linear.app/424fun/issue/424-368/use-its-own-configuration).

## Overview

This review covers all of [the spec](../2026-12-21%20Configuration%20of%20the%20Clients%20from%20the%20Platform.md): `sform` and the admin UI take their telemetry settings (the Sentry DSN, the PostHog project token and host) from the platform. The Storyteller API reads the section `Clients` of its own configuration and answers exactly these public fields at the internal endpoint `internal/v1/clients/configuration`, with a hardcoded client key, caching and a rate limit. Neither client holds a credential, a deployment needs no step before its clients work, and a local value always wins over the platform's. Until the platform sets a value, nothing changes for anybody. The documentation is [The clients](../../own-configuration.md#the-clients).

## What Was Done

### 1. The endpoint

- **The contract** (`Abstractions.Access/src/Clients/`): `ClientsContract` (the route, the header `X-2S-Client-Key` and the key), `ClientsConfiguration` (`Sform`, `AdminUi`) and `ClientConfiguration` (`SentryDsn`, `PostHogProjectToken`, `PostHogHost`). The API and `sform` reference it.
- **`Api.Functions/src/V1/InternalClientsHttp.cs`**, function `GetClientsConfiguration`: the rate limit first (guesses of the key count too), then the key in constant time (`401` with the new `ErrorCodes.ClientKeyInvalid`), then the answer. It has no `OpenApi*` attribute; `OpenApiExportTests.Document_HasNoInternalRoute` guards that no route under `internal/` gets into the document. `Definitions.Routes.Internal` holds the prefix.
- `Publish` copies the three fields one by one, so another member of the section is never answered.
- While the settings are invalid, before the provider has rolled a document back, the endpoint answers `503` with `ErrorCodes.ClientsConfigurationUnavailable` and `no-store`, and logs a warning. The first version answered `{}`; the review of CodeRabbit pointed out that the clients would keep that answer, which undoes a setting that the platform turned off.

### 2. The settings of the API

- `ClientsOptions` (section `Clients`), `ClientOptions`, `ClientsOptionsValidator` and `ClientsEntryPoint.AddClientsConfiguration` in `Api.Functions/src/Clients/`, with `ValidateOnStart`. The messages of the validator name the setting and never its value, which may be the secret that was refused. White space around a value is refused too.
- `OwnConfigurationEntryPoint.Sections` is `[Exhibition, Clients]`.

### 3. Caching and the rate limit

- As in the spec: `Cache-Control: private, max-age=300`, an `ETag` over the values, `304`, and `no-store` for a refusal. No request reads the database.
- `ClientsRateLimiter`: 60 requests a minute per address and instance, a fixed window of `System.Threading.RateLimiting`. The address is the last entry of `X-Forwarded-For` without its port; an IPv4 address mapped to IPv6 counts as the IPv4 one. Callers without a readable address share one window, which is every caller of a local host.

### 4. sform

- **`Cli/src/PlatformConfiguration/`**: `ClientConfigurationProvider` (the request and the cache), `ClientConfigurationOptionsSetup` (a post-configuration of `LoggingOptions` and `TelemetryOptions` that fills only a missing setting) and `ClientConfigurationDefaults` (the values that `app.config.json` had).
- `app.config.json` lost `logging.sentryDsn` and the section `telemetry`, so a value there is the user's own again and wins.
- **Deviation: the cache file.** `client-configuration.cache.json` is next to the stored session (`.42for.net` of the user, or `SFORM_HOME`), not in the state directory of the tool. The folder of an installed tool may not be writable, and an update replaces it; the first run after every update would then wait for the platform again.
- `Services/CacheFile.cs` is the atomic write that `ProjectSettingsProvider` had, now used by both.
- `RequestTargetHandler.IsUntracked` keeps the request out of the address that an error message names.
- `403` counts as an answer without values, as `401` and `404` do.

### 5. The admin UI

- **`app/boot/client-configuration.ts`**: `withClientConfiguration` fills the missing settings. `main.ts` starts it next to the sign-in through `resolveTelemetryConfig` of `boot/telemetry.ts`, which asks nobody in the modes `e2e` and `test`.
- An answer counts also when `sessionStorage` is full or denied; the next page load asks again (found by CodeRabbit).
- `loadAppConfig` now tells a missing telemetry setting (`undefined`) from an empty one (`''`, turned off), and no longer fills in the PostHog host; `startTelemetry` does.
- `.env.development` has its values as `VITE_DEFAULT_*`, below the platform. The README said that local development sends nothing, which stopped being true when these values were committed; it is corrected there and in `docs/42for.net/platform/admin-ui.md`.
- **The CSP**: `TELEMETRY_ORIGINS` of `build/environment-config.ts` (the variable `VITE_TELEMETRY_ORIGINS` of the GitHub environment) fills the new placeholder `__TELEMETRY_ORIGINS__` in `connect-src`. An entry that is more than an origin, a DSN with its key for example, fails the deployment instead of being cut.
- **In addition to the spec**: `Set-GitHubEnvironment.ps1` has `-TelemetryOrigins`.

### 6. What it means for production

- The endpoint answers `{}` there: the own configuration of the API stays in Development until phase 2, and `main.bicep` has no parameter for the section. An app setting such as `Clients__Sform__SentryDsn` works at once, but the next deployment of `main.bicep`, which writes the complete app settings, removes it.
- The deployed admin UI keeps `VITE_SENTRY_DSN` and the PostHog variables, which win, so it makes no request. To let the platform choose, the operator deletes them and sets `VITE_TELEMETRY_ORIGINS`.
- A released `sform` asks the production API about once an hour of use, and 10 minutes after a failure. Until this API is deployed it gets `404`, which counts as an answer without values.

### 7. Tests

- **API** (`Api.Functions/test`): 4607 passed in Debug, 4606 passed and 1 skipped in Release.
- **`sform`** (`Cli/test`): 2741 passed, with a run of the real tool against a local HTTP server. `Cli.AutomationTests` without a target: 94 passed, 271 skipped.
- **Admin UI**: 3323 unit tests passed; lint has three warnings, all in files this change does not touch; `vue-tsc` and the build pass. The Playwright suite on the mock: 561 passed, 30 skipped, and one failed with a timeout of 30 s under the full parallel load (`deleted.spec.ts`, creating over a deleted key), which this change does not touch; that spec then passed five times in a row on desktop and mobile.
- **End to end**, with the real Functions host (`func start`, a Debug build) reading its own configuration from a throwaway Cosmos DB emulator seeded with `core`:
  - Without the key and with a wrong one `401`; with it `200` and `{}`. The preflight of a browser allowed `x-2s-client-key`.
  - A `PUT` of a `Clients` section with two extra members into `exe.42.storyteller.system` reached the endpoint within 3 seconds, without the extra members. The same `ETag` then got `304`.
  - A document whose DSN had a secret part was stored by the platform and rolled back by the API: the endpoint kept the values before it.
  - After 53 more requests within the minute the endpoint answered `429` with `Retry-After`.
  - `sform` stored the platform's DSN in its cache, and the admin UI in Chromium read the endpoint from another origin and started PostHog with the platform's token. Its requests to PostHog were blocked, so sending was not checked.
  - The processes and the containers were removed afterwards.
- **Not checked**: the endpoint behind the front end of Azure (the CORS settings of the Function App and the address in `X-Forwarded-For`), which needs a deployment.
