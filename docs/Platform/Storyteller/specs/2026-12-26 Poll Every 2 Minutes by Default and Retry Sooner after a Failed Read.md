# Poll Every 2 Minutes by Default and Retry Sooner after a Failed Read

Linear: [424-479](https://linear.app/424fun/issue/424-479/poll-every-2-minutes-by-default-in-the-net-packages-and-retry-sooner). Written against `main` at `9038203f9`. No code is changed by this document. It must be released before the limits of 424-334 are enforced. Intervals that the server suggests, and changes that it pushes, are 424-92.

## Problem

1. **The default interval is too short for what it buys.** Every process that uses the .NET packages asks for its configuration every 30 seconds: 2,880 requests a day per process and configuration, almost all answered `304`. A configuration changes a few times a day at most. With 2 minutes it is 720 requests, 75 % fewer.
2. **A longer interval makes a failed read expensive.** Today a failed read is tried again at the next poll, whatever its cause. With 2 minutes, a deferred or background first read that fails during a deployment leaves the application without its configuration for about 2 minutes, and a worker with `WaitUntilReadyOnStart` gives up at its `StartTimeout` of 60 seconds before the second poll.
3. **`Retry-After` is honoured only inside a read.** The resilience pipeline waits for it, but at most until `ReadTimeout`; the next poll knows nothing about it. That is harmless with a fixed interval, and wrong once retries come after seconds.
4. **The documentation names 30 seconds** in tables, samples, promises of the quick start and advice about rotating secrets, and one health check sample answers with an error after a single failed poll, although the application still has its configuration.

## Current State

All under `src/Libraries/Platform/Storyteller/`:

- **Four defaults**: `Configuration/src/Settings/SettingsReader.cs:15` (the provider), `Hosting/src/StorytellerSubscriptionOptions.cs:12` (`PollInterval` of the subscriptions), `Hosting/src/Catalog/StorytellerCatalog.cs:22` and `Hosting/src/Catalog/SubscriptionCatalog.cs:24` (the `pollInterval` argument of the watches). `ReadTimeout` is 30 seconds too, and is another setting.
- **Three loops**: `StorytellerConfigurationEngine.ArmTimer` re-arms a one-shot timer after every run, `PollingSubscriptionSource.ReadAsync` and `DescendantPollingSource.ReadAsync` wait with `Task.Delay` after every poll. All three take the delay from `StorytellerConfigurationEngine.ComputeDelay(interval, random)`: the interval × (0.9 + 0.2 r), whatever the outcome of the read.
- **The class of a failure is known**: `ReadFailures` makes every failure `Transient` or `Definitive`, which `StorytellerConfigurationException.IsTransient` carries. An open circuit is transient, with Polly's `BrokenCircuitException` as the inner exception; its `RetryAfter` says how long the circuit stays open.
- **The circuit breaker** (`StorytellerResilience`, one per transport) opens for 30 seconds when half of at least 3 calls within 60 seconds failed. Afterwards it lets **one** call through and refuses the ones next to it until that call ends. The polling source of the subscriptions starts its two lists at the same time, and the subscriptions read their documents in parallel.
- **Partial failures of Hosting**: a poll whose lists were read can still fail to read one annotation or one document. Such a failure is logged, the state stays as it was and the poll counts as completed; only the next poll reads it again.
- **Zero intervals**: no timer (the provider), one poll (Hosting).
- The API in production sets its interval itself (`STORYTELLER_REFRESH_INTERVAL=150s`, `main.bicep` and `prod.bicepparam`).

## Proposed Changes

### 1. One schedule for the three loops

A new internal class `PollSchedule` in the Configuration package (`Configuration/src/Polling/`), which Hosting reaches through the existing `InternalsVisibleTo`. It holds `DefaultInterval = 2 minutes`, the only definition of the default; the four places above use it. It is given the interval, the `TimeProvider` and the random source, and answers one question: when does the next poll start?

- `Record(failure)` after every run. `null` or a definitive failure (`401`, `403`, `404`, a document that does not bind …) ends the streak of failures; a transient one starts it or keeps it going.
- `NextDelay(…)` calculates the delay:

| State | Delay | Jitter |
| --- | --- | --- |
| No failure, or a definitive one | the interval | ± 10 %, as today |
| Failing for less than 30 s | 15 s | up to 10 % longer |
| Failing for 30 s to 60 s | 30 s | up to 10 % longer |
| Failing for longer | the interval | ± 10 % |

- So the tries come **about 15, 30 and 60 seconds after the first failure**, then at the normal interval. The issue's "about 15, 30 and 60 seconds" is read as the time since the failure, not as three waits in a row: waits of 15, 30 and 60 seconds would put the third try at 105 seconds, beyond `StartTimeout`, and the second one at 45 seconds.
- The steps depend on the time since the first failure, not on a count, so `TryRefreshAsync` and switches do not use them up. The time is measured with `TimeProvider.GetTimestamp()`, which a change of the system clock does not move.
- The jitter of a retry only adds. With ± 10 % the second retry could come at 27 seconds, inside an outage of 30 seconds.
- A retry is never later than the normal poll: an interval shorter than a step is used as it is, so an application that polls every 10 seconds keeps doing so.
- `ComputeDelay` moves here, with its cap at the longest delay that a system timer takes.

Every run counts alike: a start from the cache or empty, a deferred first read, a timer poll, a manual refresh and a switch.

### 2. Never before `Retry-After`

- An innermost `DelegatingHandler` of `TransportFactory.CreateHttpClient` notes the `Retry-After` of every answer with a status of 400 or higher, as seconds or as a date. It has to sit there, as the pipeline may retry within the read or give up at `ReadTimeout`, after which the header is gone.
- The note (`RetryAfterPause`) belongs to `StorytellerSettings`, which the engine, the catalog and the documents of one registration share: they use the same credential, and the platform limits the caller, not the connection. It keeps the latest end of a pause.
- `NextDelay` never answers less than what is left of the pause, with up to 10 % on top. This applies after a success as well.
- `TryRefreshAsync`, a switch and a read that the application asks for are not held back: somebody asked for them.
- Hosting's sources reach the pause through `IAnnotationPages`, as they know no settings.

Not carried over: the `Retry-After` of a token endpoint or of Key Vault, which other clients read. The platform's token endpoint answers 5 seconds, less than the first step.

### 3. Retries and the circuit breaker

- A read that the open circuit refused was not attempted at all. The next poll then comes when the circuit lets a call through (`BrokenCircuitException.RetryAfter`, at least 1 second, up to 10 % later), if that is before the calculated delay. Otherwise a poll that met an open circuit would wait a full interval once the steps are used up.
- After a poll with a transient failure, the first read of the next poll goes alone, as a circuit that has just ended its break takes one call and refuses the rest: `PollingSubscriptionSource` reads the executions and then the usages, and the subscriptions read one document before the others. `DescendantPollingSource` already reads its list alone. Without a failure everything stays parallel.
- The defaults of the resilience pipeline do not change.

### 4. Partial failures in Hosting

A transient failure of an annotation or a document read schedules the next poll as a failed poll does. Nothing else changes: the changes of the poll are published, `IsReady`, the status and what is held stay as today. The batch of a source carries what failed (`PollFailures`), and `SubscriptionsService` adds the failed documents before it asks for the next batch.

The steps belong to the loop, not to the document: one document that fails for hours brings one minute of retries, then the normal interval. So the number of requests stays bounded.

### 5. What does not change

The API of the packages (everything above is internal), `STORYTELLER_REFRESH_INTERVAL`, `RefreshInterval` and `PollInterval` with their limits, zero intervals, `ReadTimeout` (30 s), `StartTimeout` (60 s), the resilience defaults, the hourly check of secret references, the 5 minutes of `IExecutionContext`, and the 150 seconds of the API in production.

### 6. Tests

- `EngineFixture` and `SubscriptionsHarness` set 30 seconds themselves, so the tests of the loops do not depend on the default. The tests of the polling sources and the watches pass their interval.
- New: the schedule alone (steps, limits, jitter, reset, long and short intervals, overflow); `Retry-After` as seconds and as a date, longer than `ReadTimeout`, and shared between transports; the default at all four entry points; the engine after transient and definitive failures, with a deferred first read, an optional start and a start from the cache; an open circuit and its first call; partial failures of Hosting; a worker with `WaitUntilReadyOnStart` whose platform is away for 30 seconds, with default settings.

### 7. Documentation and samples

- **The default** in every table, comment, sample and package readme: 2 minutes. The two samples that set 30 seconds lose the line.
- **How fast a change arrives** (`docs/42for.net/platform/documentation/configuration.md`, `docs/Platform/Storyteller/configuration-provider.md`, `hosting.md`): a minute on average, up to 2 minutes and 12 seconds. Faster with a shorter interval for that application, or with `TryRefreshAsync` in every process; the refresh sample says that it needs authorization and reaches only the process that gets the call, and that the subscriptions have no such method. The retries after a failed read.
- **Rotating a secret**: keep the old one valid for about 5 minutes after the change, and an hour more for a Key Vault reference.
- **The health check sample** answers `Degraded` with `200` while the application has a configuration, and `Unhealthy` only without any. It says that it must not be a liveness probe.
- **Release notes** of the .NET packages, a new page of the developer guide: the change, and how to go back to 30 seconds (`STORYTELLER_REFRESH_INTERVAL=30s` or `RefreshInterval` for the provider, `PollInterval` for the subscriptions, the argument `pollInterval` for the watches). Older versions keep 30 seconds. The page `release-notes.md` that exists belongs to the admin UI and stays as it is.
- **The quick start** sets 10 seconds, and says it is for the demo only. So do the Aspire host (the API's own configuration, locally) and the playground's `simple-configuration`; `simple-executor` already sets 10 seconds.
- `functions.bicep`: the description of `ownConfigurationRefreshInterval` names the provider's default. No value changes.

## Phases

1. The packages: sections 1 to 6.
2. Documentation, samples and local hosts: section 7.
