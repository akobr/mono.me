# Cut the Telemetry of the API per Request

## Overview

This review covers both phases of [Cut the Telemetry of the API per Request](../2026-12-27%20Cut%20the%20Telemetry%20of%20the%20API%20per%20Request.md) ([424-400](https://linear.app/424fun/issue/424-400/cut-the-apis-telemetry-from-about-66-kb-to-under-1-kb-per-request-log)). Application Insights gets the requests, everybody's warnings and errors, and the platform's own information logs, but no longer the routine lines of the Functions host, ASP.NET Core, the Azure SDK and `HttpClient`. A request under load costs about 1.7 KB instead of 4.3 KB (6 KB with the Cosmos DB request logs, which were off already), and an API at rest about 24 MB a day instead of 57 MB. The page [telemetry](../../telemetry.md) describes it.

**One acceptance criterion is not met: under 1 KB per request.** The request row alone is billed with 1.3 to 1.4 KB, and the issue proposes to keep the requests unsampled. Both together are not possible; section 4 has the numbers for the decision.

## What Was Done

### 1. The host's log levels

As planned: `logging.logLevel` in `Api.Functions/src/host.json` with `Function`, `Host` and `Microsoft` at Warning, `Host.Results` and `Host.Aggregator` at Information, and no `default`. **Addition:** `Host.Function.Console` at Information, see [What the Review Changed](#what-the-review-changed).

### 2. The worker's log levels

- **`Api.Functions/src/Telemetry/TelemetryEntryPoint.cs`** (new): `AddTelemetry` registers Application Insights, removes the SDK's rule, and adds the rules Warning for everything and Information for `_42`, then the levels of `Logging:LogLevel`. `Program.cs` calls it instead of its own lines.
- The rule is `_42`, not `_42.`: the longer one would beat the app setting `Logging__LogLevel___42`.
- **`Telemetry/TelemetryWarnings.cs`** (new) names the settings with an invalid level once at start. It looks like `ErrorReportingWarnings` and stays separate: merging the two would change the log category and the tests of the Sentry warnings.

### 3. Two sampling budgets in the worker

Dependencies at 1 item a second with a decrease timeout of 30 seconds, everything else at 5. **Addition:** an increase timeout of 1 minute for the dependencies. `ApplicationInsights__EnableAdaptiveSampling=false` switches both off.

### 4. Requests stay unsampled

As planned. What the alternative would give, for the decision (one instance, 10 requests a second, the second half of 200 seconds, size sent):

| | Rows of requests | Per request |
| --- | --- | --- |
| Before | 1,000 of 1,000 | 3.97 KB |
| Now | 1,000 of 1,000 | 1.25 KB (1.28 KB with the final build) |
| Requests sampled at 1 a second as well | 44 of 1,000 | 0.16 KB |

The settings for it and their price are in [telemetry](../../telemetry.md#the-volume).

### 5. The daily cap

Unchanged at 0.15 GB. It now holds about 75,000 requests a day in bursts like the load test's, and about 35,000 to 50,000 spread evenly over the day, because the budget of the dependencies is per second and instance.

### 6. Cosmos DB data-plane logs

They were off in production already (last row on 8 December 2026). The runbook says how to switch them on for an investigation.

### 7. Local development

As planned. `func start` with the new `host.json` was checked with and without the setting in `local.settings.json`: without it, "Executing/Executed" and the worker's Information lines are missing.

### 8. Tests

`Api.Functions/test/TelemetryEntryPointTests.cs`: 38 tests on the registration of `Program.cs` with a recording channel, so they check what is sent, not only the rules.

### 9. Measurement

- **The real Functions host** (Core Tools 4.15.2) ran the Release build before and after against a local stand-in for the ingestion endpoint, without a database. All requests answered as before; the refused request's warning and the failing request's error with its stack arrived.
- **Production's rows, read-only.** In the load test's window (6 December, 09:16 to 09:31 UTC) the new rules drop 63.6 of 63.6 MB of traces and keep 31 warnings and platform lines. The requests stay at 32.2 MB, and the dependencies come to about 7.7 MB instead of 12.9 MB, most of it from the first seconds of each new instance. From 23 to 26 December the rules drop 33 of 35 MB of traces a day.
- **Not measured: production with this build.** That needs the deployment. The runbook has the query and asks for the check a day later.

### 10. Documentation

As planned, and two corrections that the numbers made necessary: the load test's results called the telemetry "unsampled", which was true for the requests only, and the exhibition's runbook called its idle ceiling "a few percent" of the log cap, which it exceeds.

## What the Review Changed

Three independent reviews (code, lost telemetry, documentation) found defects, which were checked and fixed before the pull request:

1. **The stack trace of a crashing worker was lost.** The host writes the worker's console under `Host.Function.Console`, and gives only lines with words such as "error" a higher level than Information. With `Host` at Warning, a crash at start arrived without its inner exception and its frames, a stack overflow not at all. The category now stays at Information. Checked with a worker that fails at start: 1 line before the fix, all 6 after it.
2. **A quiet instance dropped half of its dependencies for 15 minutes.** The calls of a start alone can exceed 1 item a second, and the SDK raises the percentage again only after 15 minutes. The increase timeout is now 1 minute. Checked with a burst of 40 requests followed by one every 2.5 seconds: from the 100th second on, 9 of 20 dependencies arrived before the fix and 20 of 20 after it.
3. **`Debug,Information` was taken as `Warning`**, without the promised message: `Enum.TryParse` joins names. Only one name of a level counts now, and no number.
4. **The journeys workflow** prints the API's log when the start fails, and that log had lost the host's start. The step sets `Host` and `Microsoft` to Information.
5. **The documentation**: the cap holds fewer requests when they are spread over the day; the local console never shows ASP.NET Core's request lines; the settings for the host's drain and stop were missing; the check of `KeyValueProtectionTimer` did not see a failed maintenance; the cap's day begins at 10:00 UTC; switching on the Cosmos DB logs also switches the Defender plans on again.

After the pull request was opened, CodeRabbit had five comments, all on the documentation: where the sampling and the cap limit what an empty query proves, which metrics are exact, and how to check that the Cosmos DB logs are off. Four were right. The fifth, that the sampling can hide a failed run of `KeyValueProtectionTimer`, holds only in theory: in three days of production each of its 72 runs had an instance of its own, and a new instance sends everything for its first 2 minutes. The runbook says so.

A review by Grok had eight more points, each checked against the sources or by running it. Three led to a change:

1. **A misspelled sampling switch** (`ApplicationInsights__EnableAdaptiveSampling=0`) left the sampling on without a word, as in the SDK. `TelemetryWarnings` now names it at the start, like a misspelled level.
2. **A category in both spellings** (`Microsoft.AspNetCore` and `Microsoft:AspNetCore`): the second one wins, whichever source it comes from. That can happen only locally, so it is documented and has a test, and the code stays as it is.
3. **No test logged with both providers.** One now checks that an error still reaches Sentry when the levels of the logs are `None`.

Not changed:

- **The processors are built twice**, but nothing is reported twice or lost. Against a stand-in for Live Metrics, with and without the second `Build()`: 8.7 and 8.8 dependencies a second in the live view, and `Dependency duration` with a count of 300 for 300 calls in both.
- `Enum.GetNames` in the loop runs once at the start, for the few levels that are set.
- `_42` without a period would also match `_420`: no such namespace exists, and with the period the app setting for `_42` would lose.
- Exceptions share the budget of the traces: so it was before, with the dependencies in it too, and it is documented.
- The volume query without any request answers `Infinity` in one column, not an error.

## Checks

- `Api.Functions/test`: 4,742 tests in Release (1 skipped, only for Debug) and in Debug, all passed.
- The queries of the runbook ran against the production workspace, read-only.
- No Bicep file changed.
- Not run: the Cosmos DB suites (Docker did not answer on the machine; no code they cover changed) and the journeys.

## After the Deployment

1. A day later, run the volume query of the runbook ("The log volume and its cap") and put the measured numbers into [telemetry](../../telemetry.md#the-volume).
2. Decide on sampling the requests if the workspace comes near its cap (from about 35,000 requests a day), or if 1 KB per request is a hard target.

## Left Out

- An API at rest still sends about 12 MB a day of health-check metrics and performance counters, half of what is left.
- The scale controller of Azure Functions logs an exception about 100 times a day while it asks for the length of the queue of `AbandonViewTransfer` ("Error querying for queue scale status"). It was there before the change and stays visible.
- `Scheduler` and `Supervisor` have the old `host.json`.
