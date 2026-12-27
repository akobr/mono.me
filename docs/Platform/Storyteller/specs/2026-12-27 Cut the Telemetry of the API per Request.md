# Cut the Telemetry of the API per Request

Linear: [424-400](https://linear.app/424fun/issue/424-400/cut-the-apis-telemetry-from-about-66-kb-to-under-1-kb-per-request-log). Written against `main` at `df7b49db5`. No code is changed by this document.

## Problem

1. **The log volume per request is several times what is useful.** In the 15-minute window of the load test on 6 December 2026 (25,122 requests on 9 instances) the workspace `prod-2s-log` took about 6 KB per request: 1.65 KB of Cosmos DB data-plane logs, 2.5 KB of traces, 1.3 KB of requests, 0.5 KB of dependencies. The daily cap of 0.15 GB then holds about 30,000 requests a day, and drops the rest of the day's telemetry, also the errors.
2. **Most traces say nothing new.** For every request the host writes "Executing" and "Executed", and the worker about five lines of ASP.NET Core, the Azure SDK and `HttpClient`. The request row has the same facts: function, duration, result.
3. **The volume at rest doubled on 22 December**, when the API began to read its own configuration: many short-lived instances, each of which writes its start into the traces. About 57 MB a day for about 1,100 requests, 35 MB of it traces.
4. **Documented queries count wrong.** The dependencies query of the load tests uses `count()` and `avg(duration)` over a table that is sampled.

## Current State

- **`Api.Functions/src/host.json`**: no `logging.logLevel`; adaptive sampling on with `excludedTypes: "Request"`, so requests are complete and the host's traces and exceptions are sampled above 20 items a second.
- **`Api.Functions/src/Program.cs:92-93, 113-124`**: `AddApplicationInsightsTelemetryWorkerService()` and `ConfigureFunctionsApplicationInsights()`, then the rule of the Application Insights SDK that lets only warnings through is removed. No other rule exists, and the worker (a plain `HostBuilder`) doesn't bind the section `Logging`: every category logs at Information, and no app setting changes that.
- **Two sources.** The host and the worker each send their own telemetry. `host.json` changes only the host's: requests, "Executing/Executed", its start, the metrics of `Host.Aggregator`. The worker sends its logs, exceptions and dependencies itself, with the SDK's own adaptive sampling: one budget of 5 items a second per process for traces, dependencies and exceptions together.
- **Cosmos DB data-plane logs** are off: `cosmosRequestLogsEnabled = false` in `parameters/prod.trial.bicepparam`, and the last row of `CDBDataPlaneRequests` is from 8 December 2026.
- **Measured with the real Functions host** (Core Tools 4.15.2, a local stand-in for the ingestion endpoint) on the unchanged build: 9 rows per request, 2 traces of the host, about 5 of the worker, the request, and the worker's `Invoke` dependency.

## Proposed Changes

### 1. The host's log levels (`host.json`)

```json
"logLevel": {
  "Function": "Warning",
  "Host": "Warning",
  "Microsoft": "Warning",
  "Host.Results": "Information",
  "Host.Aggregator": "Information"
}
```

- `Host.Results` at Information is what makes the requests of successful calls, `Host.Aggregator` the metrics per function.
- **No `default`, unlike the issue.** The host has a list of categories of its own while `default` is missing. With `default: Warning` that list is gone, and a measurement showed new rows of `Azure.Core` at Warning (the host's storage calls that answer 404 or 409), about 80 per start. The prefixes above cover what the host writes today.
- The section `logging.applicationInsights.logLevel` has no effect, so the general one is used. It also applies to the console of `func start`.
- `samplingSettings` stays as it is.

### 2. The worker's log levels (`Api.Functions/src/Telemetry/TelemetryEntryPoint.cs`)

A new entry point `AddTelemetry(this IServiceCollection, IConfiguration)` takes over the Application Insights lines of `Program.cs`, so that a test can build them. Its rules, in this order:

1. The SDK's rule for its provider is removed, as today. A rule with a provider beats every rule without one, so none may stay.
2. Everything at `Warning`, `_42` at `Information`. An allowlist instead of the issue's list of categories (ASP.NET Core, `Azure.Core`, `Azure.Identity`, `System.Net.Http`): it covers them, and a library that is added later can't bring the volume back.
3. The overrides of the section `Logging:LogLevel`, read by the entry point itself:
   - only this section, never the whole of `Logging`: that would also bind `Logging:Sentry`, which error reporting documents as ignored;
   - nested keys are joined with a period, so `Logging__LogLevel__Microsoft__AspNetCore` names the category `Microsoft.AspNetCore`. An app setting on Linux can't be relied on to carry a period;
   - `Default` is the rule for every category;
   - a value that is no level is ignored with a warning at the start. The standard binder would stop the API.

The rules apply to every logger of the worker except Sentry's, whose own rule lets everything through, so [error reporting](../error-reporting.md) doesn't change.

### 3. Two sampling budgets in the worker

Adaptive sampling stays for traces and dependencies, but no longer with one budget. Without the routine traces the same 5 items a second would let more dependencies through: in the window of the load test about 3.5 a second and instance instead of 1.6, about 1.1 KB per request instead of 0.5.

- **Dependencies**: 1 item a second per process, with a decrease timeout of 30 seconds instead of 2 minutes, because every new instance sends everything until the first decrease.
- **Everything else** (traces, exceptions): 5 items a second, as today.

The SDK's own sampling is switched off for it (`EnableAdaptiveSampling = false`), and the two processors are added after the SDK built its chain, so the standard metrics are still taken before the sampling. `ApplicationInsights__EnableAdaptiveSampling=false`, a setting of the SDK that works today, keeps its meaning: the worker then samples nothing.

### 4. Requests stay unsampled (decision 1 of the issue)

As proposed there: every request is kept, and counts, durations and failures per function are exact. **It has a price that the issue underestimates**: a request row is billed with about 1.3 KB, not 1 KB, so with it alone the average can't get below 1 KB. The criterion "under 1 KB per API request" and the decision "don't sample requests" exclude each other. This change follows the decision, reports the measured number, and documents the two settings of `host.json` that sample requests.

So that this later needs no change of a query, every documented query over telemetry tables uses `sum(itemCount)`, weighted averages and `percentilew`.

### 5. The daily cap stays at 0.15 GB (decision 2 of the issue)

The lower volume makes room. The runbook says how many requests a day the cap holds.

### 6. Cosmos DB data-plane logs

Already off. The runbook says how to switch them on for an investigation, and off again.

### 7. Local development

`host.json` also decides what `func start` prints, and with `Function: Warning` the API's own lines of a request disappear there. `local.settings.json` sets `AzureFunctionsJobHost__logging__logLevel__Function` to `Information`, so they stay. The libraries' lines are gone locally too; `Logging:LogLevel:…` brings them back.

### 8. Tests

`Api.Functions/test/TelemetryEntryPointTests.cs`, on the logger factory and the telemetry configuration of a built service provider:

- `Microsoft.AspNetCore.Hosting.Diagnostics`, `Azure.Core`, `Azure.Identity`, `System.Net.Http.HttpClient…` at Information are off and at Warning on; `_42.Platform…` at Information is on, for the provider of Application Insights;
- overrides: a longer category, a nested key, `Default`, `_42`, an invalid value with its warning, and no effect of `Logging:Sentry` and `Logging:ApplicationInsights`;
- the chain of processors: the metrics extractor, then the two samplers with their types and rates; none with `EnableAdaptiveSampling=false`;
- `host.json`: the levels, no `default`, sampling on, requests excluded.

### 9. Measurement

The same build before and after under the real Functions host with a stand-in ingestion endpoint; the new rules replayed on production's rows with read-only queries. Production itself can be measured only after the deployment: the runbook gets the query, and a check a day after it.

### 10. Documentation

- New `docs/Platform/Storyteller/telemetry.md`: the two sources, what each table holds, levels, sampling, queries, how to raise a level for a while, the volume and the cap. Linked from `error-reporting.md`, `development.md`, the Deployment README, the cookbook and `CLAUDE.md`.
- `runbook-azure-production.md`: the volume query, the cap, the Cosmos DB logs for an investigation; the check of `KeyValueProtectionTimer` moves from `traces` to `requests` (the cookbook's too), because a successful run leaves no trace of the host any more.
- `load-tests/README.md`: weighted queries, and a new instance shown by its first request, as "Host started" is gone.
- `load-test-results-2026-12.md` stays a dated record, with a note at the numbers that this change replaces.
- `runbook-exhibition.md`: the playground's idle ceiling against the log cap, recalculated.

## Decisions

| | Decision | Why |
| --- | --- | --- |
| D1 | Requests are not sampled | The issue's proposal; section 4 |
| D2 | The cap stays 0.15 GB | The volume falls; section 5 |
| D3 | No `default` in `host.json` | It lets new categories in; section 1 |
| D4 | An allowlist for the worker | New libraries stay quiet; section 2 |
| D5 | Budgets in code, not settings | One number each, and the SDK's switch stays; section 3 |

## Out of Scope

- The fixed volume of an idle API: metrics of the health checks and of `Host.Aggregator`, performance counters, about 12 MB a day.
- The number of instance starts since 22 December.
- `Scheduler` and `Supervisor`, which have the same `host.json` and are not deployed.

## Phases

1. The levels and the sampling of the host and the worker, with tests and the local settings.
2. Documentation and measurement.
