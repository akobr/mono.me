# Telemetry of the API

What the Storyteller API (`Api.Functions`) sends to Application Insights (`prod-2s-api-appi`, stored in the Log Analytics workspace `prod-2s-log`), at which levels, how it is sampled, and how to see more for a while. Errors also go to Sentry, with rules of their own: [error reporting](error-reporting.md).

The workspace has a daily cap of 0.15 GB. Whatever arrives after it is lost until the cap resets (10:00 UTC), errors too. So the API sends what answers a question, and nothing twice.

## Two sources

The Functions host and the API's own process (the worker) each send their own telemetry, with their own levels and their own sampling. A setting of one doesn't change the other.

| | The host | The worker |
| --- | --- | --- |
| Sends | requests, metrics per function, its own warnings and errors | the API's logs and exceptions, dependencies (Cosmos DB, Key Vault, storage, HTTP) |
| Levels | `logging.logLevel` of `host.json` | `Telemetry/TelemetryEntryPoint.cs`, changed by `Logging:LogLevel` |
| Sampling | `logging.applicationInsights.samplingSettings` of `host.json` | `TelemetryEntryPoint.cs` |

## What each table holds

The names are those of Application Insights' **Logs**; in the workspace the same tables are `AppRequests`, `AppTraces` and so on, with `ItemCount` for `itemCount`.

| Table | What | Sampled |
| --- | --- | --- |
| `requests` | one row per invocation of a function, successful or not: HTTP, timer and queue, with its duration and result code | no |
| `traces` | the platform's own logs (`_42.…`) from Information, everything else from Warning; the lines a crashing worker writes to its console | the worker's above 5 items a second and process, together with its exceptions; the host's above 20 |
| `exceptions` | logged exceptions with their stacks | with the traces |
| `dependencies` | the calls of an invocation, and one `Invoke` per invocation, which ties them to the request | above 1 item a second and process |
| `customMetrics`, `performanceCounters` | count, failures and durations per function, health checks, CPU and memory | no |

- **A successful request leaves no trace of the framework.** The host's "Executing/Executed" and the lines of ASP.NET Core, the Azure SDK and `HttpClient` are not sent. Look for a function that ran in `requests`. The query string of a request is in no table: the host cuts it from the row, and only a line of ASP.NET Core had it.
- **The host doesn't report its start, its drain or its stop** ("Host started", "DrainMode mode enabled"). A new instance shows as the first request with its `cloud_RoleInstance`. That an instance was drained while an invocation was cancelled shows only with the levels below.
- **Sampling keeps or drops the logs of an invocation together**: its traces and exceptions are all there or all missing, unless the sampling rate changes while it runs. So under load a request can be there without any log line. The dependencies have a budget of their own and can be missing while the traces are there. A new process sends everything for its first 30 seconds (dependencies) or 2 minutes (the rest). After a peak the sampling goes on for a while at little traffic: about 1 to 2 minutes for dependencies, up to 15 minutes for the rest.
- **The standard metrics of the dependencies are exact.** The worker takes `dependencies/count` and `dependencies/duration` before the sampling. The log-based metrics of the same name are estimates from the sampled rows.

## Queries

Always count with `itemCount`, the number of items a row stands for. `count()` counts rows, which is wrong for a sampled table, and would be wrong for `requests` too if they were sampled one day.

| Instead of | Use |
| --- | --- |
| `count()` | `sum(itemCount)` |
| `countif(success == false)` | `sumif(itemCount, success == false)` |
| `avg(duration)` | `sum(duration * itemCount) / sum(itemCount)` |
| `percentile(duration, 95)` | `percentilew(duration, itemCount, 95)` |

Failures and durations per function:

```kusto
requests
| where timestamp > ago(1d)
| summarize requests = sum(itemCount), failed = sumif(itemCount, success == false), p50 = percentilew(duration, itemCount, 50), p95 = percentilew(duration, itemCount, 95) by name
| order by requests desc
```

The query for the volume per request is in the [runbook](../Deployment/runbook-azure-production.md#the-log-volume-and-its-cap).

## See more for a while

An app setting raises a level without a deployment. It restarts the Function App (running requests are cut off), and the next run of `main.bicep` removes it.

```powershell
az functionapp config appsettings set -g prod-2s-eusec-rg -n prod-2s-api-fa -o none --settings "Logging__LogLevel__Microsoft__AspNetCore=Information"
# afterwards
az functionapp config appsettings delete -g prod-2s-eusec-rg -n prod-2s-api-fa -o none --setting-names Logging__LogLevel__Microsoft__AspNetCore
```

| To see | Setting |
| --- | --- |
| ASP.NET Core: each request's start, route and result | `Logging__LogLevel__Microsoft__AspNetCore=Information` |
| The Azure SDK: each call, token and retry | `Logging__LogLevel__Azure=Information` |
| Outgoing HTTP | `Logging__LogLevel__System__Net__Http=Information` |
| More of the platform | `Logging__LogLevel___42=Debug` (three underscores before `42`) |
| Everything of the worker | `Logging__LogLevel__Default=Information` |
| The host's "Executing/Executed" | `AzureFunctionsJobHost__logging__logLevel__Function=Information` |
| The host's start and its triggers | `AzureFunctionsJobHost__logging__logLevel__Host=Information` |
| The host's drain, stop and scaling, the start of the worker process | `AzureFunctionsJobHost__logging__logLevel__Microsoft=Information` |
| Every dependency, trace and exception of the worker, unsampled | `ApplicationInsights__EnableAdaptiveSampling=false` |
| Every trace and exception of the host, unsampled | `AzureFunctionsJobHost__logging__applicationInsights__samplingSettings__isEnabled=false` |

- **In the worker's settings, write a category with two underscores for each period**: `Logging__LogLevel__Microsoft__AspNetCore` is `Microsoft.AspNetCore`. The longest matching category wins, so `Default` doesn't change `_42`. If a category is also set with periods (`Logging:LogLevel:Microsoft.AspNetCore`, for example in a user secret), the form with underscores or colons wins, whichever source it comes from.
- **The host doesn't do that.** Its categories with a period (`Host.Results`, `Function.<name>`) belong in `host.json`. A single underscore, as App Service documents it, names another category and is ignored without a word: with `Host_Results=Information` in place of `Host.Results`, the requests were gone.
- **Write the full name of the level**, `Information`, not `Info`. The worker ignores another value with a warning at its start, but the host doesn't start with one.
- **The switches of the sampling take only `true` or `false`.** The worker ignores another value with a warning at its start and goes on sampling.
- Only `Logging:LogLevel` is read. Sections of a provider (`Logging:ApplicationInsights`, `Logging:Sentry`) have no effect.
- **Watch the cap.** At little traffic, ASP.NET Core at Information writes about 5 KB per request and the host's "Executing/Executed" about 3 KB; under load the sampling keeps less. The host's `Host` and `Microsoft` cost per start of an instance, not per request: together about 19 MB a day at rest.

Sentry doesn't follow these levels: its own rules decide what it gets.

## Locally

`host.json` also decides what `func start` and the Aspire dashboard print. `local.settings.json` sets `AzureFunctionsJobHost__logging__logLevel__Function` to `Information`, so the API's own lines of a request and "Executing/Executed" are in the console. The libraries stay at Warning there too.

- The worker's settings also work as user secrets (`Logging:LogLevel:Azure`) or in the `Values` of `local.settings.json`.
- **The console shows only what the worker logs during an invocation.** The lines at its start, and ASP.NET Core's start and end of a request, are never there, whatever their level. They are in the output window of an attached debugger.
- For `Debug`, also set `AzureFunctionsJobHost__logging__logLevel__Function` to `Debug` in `local.settings.json`: the host filters the worker's lines once more.
- `func start --verbose` shows the host's start only with the settings for `Host` and `Microsoft` above.
- `func` itself stops at a misspelled level (*"Configuration value 'Info' is not supported."*).

## The volume

Billed volume, from the change of 27 December 2026 (424-400). The numbers under "now" are calculated from production's rows with the new rules; replace them once production has run with them ([query](../Deployment/runbook-azure-production.md#the-log-volume-and-its-cap)).

| | Before | Now |
| --- | --- | --- |
| Under load, per request (the load test's 15 minutes with 25,122 requests on 9 instances) | 4.3 KB, and 1.7 KB of Cosmos DB request logs, which are off | about 1.7 KB: 1.3 KB the request, 0.3 KB dependencies, 0.1 KB metrics |
| At rest, about 1,000 requests a day | 57 MB a day | about 24 MB a day: metrics and performance counters 12, dependencies 5, the MCP server's console 3, traces 2, requests 1.4 |

The same build under the real Functions host, with 10 requests a second on one instance and no database, went from 4.0 KB to 1.3 KB per request (the size sent, not the billed one).

**Requests are not sampled**, so that counts, failures and durations per function are exact and a failed request can always be found. That sets the floor: a request row alone is billed with 1.3 to 1.4 KB. If the traffic outgrows the cap, sample them too, in `host.json`:

```json
"samplingSettings": {
  "isEnabled": true,
  "maxTelemetryItemsPerSecond": 1,
  "samplingPercentageDecreaseTimeout": "00:00:30",
  "excludedTypes": "Exception"
}
```

In the same measurement this gave 0.16 KB per request, and under the load of the load test it would be about 0.6 KB. The price: a single request, also a failed one, may be missing, and counts are estimates. The queries of the documentation already count right for it. Before you switch it on, check the alerts on `requests/count` and `requests/failed` (`trial.bicep`): the host sends no metrics of its own for them, so they would be computed from the sampled rows.

## Rules for changes

- **Leave `default` out of `logLevel` in `host.json`.** Without it the host has a list of categories of its own. With `default: Warning` the list is gone and other categories come in: about 80 warnings of `Azure.Core` per start, for storage calls that are expected to answer 404 or 409.
- **Keep `Host.Results` and `Host.Aggregator` at Information**: they are the requests and the metrics per function. At Warning, only failed calls would become requests.
- **Keep `Host.Function.Console` at Information**: it is what the worker writes to its console. When the worker crashes, the inner exception and the stack trace arrive only there; for a stack overflow, everything. In normal operation it has no rows.
- **Keep the worker's rules without a provider.** A rule for the Application Insights provider beats every other rule, so no setting could raise a level any more. The SDK adds one, which `TelemetryEntryPoint` removes.
- `TelemetryEntryPointTests` checks the levels, the overrides, the sampling and `host.json`.

The design and its measurements are in the spec [Cut the Telemetry of the API per Request](specs/2026-12-27%20Cut%20the%20Telemetry%20of%20the%20API%20per%20Request.md) and its [review](specs/reviews/2026-12-27%20Cut%20the%20Telemetry%20of%20the%20API%20per%20Request.md).
