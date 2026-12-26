# Poll Every 2 Minutes by Default and Retry Sooner after a Failed Read

## Overview

This review covers both phases of [Poll Every 2 Minutes by Default and Retry Sooner after a Failed Read](../2026-12-26%20Poll%20Every%202%20Minutes%20by%20Default%20and%20Retry%20Sooner%20after%20a%20Failed%20Read.md) ([424-479](https://linear.app/424fun/issue/424-479/poll-every-2-minutes-by-default-in-the-net-packages-and-retry-sooner)). Without an interval of their own, the configuration provider, the subscriptions and the watches of both catalogs now poll every 2 minutes instead of every 30 seconds. After a failure that may be over soon they try again about 15, 30 and 60 seconds after it, never before a `Retry-After` of the API. The guide, the reference and the package readmes say how fast a change arrives, and new release notes of the .NET packages say how to go back.

The public API of the packages did not change. The packages must be released before the limits of 424-334 are enforced.

## What Was Done

Paths are below `src/Libraries/Platform/Storyteller/` unless they say otherwise.

### 1. One schedule for the three loops

- **`Configuration/src/Polling/PollSchedule.cs`** (new, internal) holds the only definition of the default, `DefaultInterval`, which the provider (`SettingsReader`), `StorytellerSubscriptionOptions`, `StorytellerCatalog` and `SubscriptionCatalog` use.
- `Record(isTransientFailure)` takes the outcome of every run, and `NextDelay(pause)` answers the wait: the interval ± 10 %; 15 s in the first 30 seconds of a failure and 30 s in the next 30, up to 10 % longer; and never later than the interval.
- **The engine** feeds it with the outcome of every read, in the order of the reads (under the run gate), so a start from the cache, an empty start, a deferred first read, a poll, `TryRefreshAsync` and a switch all count. `ComputeDelay` is gone.
- **Hosting**: `PollingSubscriptionSource` and `DescendantPollingSource` have one schedule per enumeration, and wait with its `DelayAsync`.

### 2. Never before `Retry-After`

- **`Configuration/src/Transport/RetryAfterHandler.cs`** (new), the innermost handler of `TransportFactory`, notes the header of every answer from 400 on in **`Polling/RetryAfterPause.cs`** (new) of the settings: seconds or a date, the latest end wins, up to 10 % on top.
- Hosting's sources read it through `IAnnotationPages.RetryAfter`, a member with a default, so the test doubles stay as they are.
- The provider and Hosting read settings of their own, so each remembers what its own reads were answered.
- **A wait that has begun follows a later `Retry-After` too.** Another read of the application may get one while a loop waits. `DelayAsync` asks for the pause again when its wait is over. A timer run of the engine that waited behind a refresh or a switch looks at the pause once it has the gate, and ends as `RunState.Postponed` without a request.

### 3. Retries and the circuit breaker

- **Deviation: the special wait for an open circuit was dropped.** The spec relies on `BrokenCircuitException.RetryAfter`, which Polly has only in newer versions than the 8.4.2 that these projects resolve. Raising a dependency of the public packages for it was not worth it: the steps outlast the default break of 30 s. The failures of the polls alone open the circuit at the third one, about 30 s after the first, and the next poll comes 30 s later. A poll that the open circuit refuses counts as any transient failure. Once the steps are used up, only reads that the application asks for can still hold the circuit open, and the poll then waits for the interval.
- **Deviation: the two lists of a subscription poll are always read one after the other**, the executions first. The spec kept them parallel without a failure. Then a failed poll is two failures for the circuit, which opens at the second poll and refuses the retry after 30 s. The price is the time of one more request in a poll every 2 minutes.
- **One document goes first after a transient failure.** `SubscriptionsService` keeps the number of the poll in which a document last really failed (`FailedInPoll`), and starts with the one that failed longest ago. A refused read changes nothing, so a tenant that keeps failing does not decide about the circuit again and again.
- **Addition: the informer of the subscriptions has a transport of its own** (`CatalogTransport.ForInformer`, a keyed singleton in `StorytellerHostingBuilderExtensions`). Who am I or a watch next to it could open the circuit that they shared, and a start with `WaitUntilReadyOnStart` then missed its 60 seconds.
- **Addition: its circuit judges at least 5 calls**, also with a lower `MinimumThroughput`. When one call of a poll answers and the next one fails, two failed polls are 4 calls with 2 failures. That opens the default circuit, which refuses the retry after 30 s. The watches of the catalogs keep the options as they are, so such an outage can cost them that retry, and the next one comes after 60 s. `hosting.md` says so.

### 4. Partial failures in Hosting

- **`Hosting/src/Informer/PollFailures.cs`** (new) is a flag that the batch of a source carries (`SubscriptionBatch.Failures`): an annotation, an ancestor or a document that could not be read for a transient reason brings the next poll sooner.
- **The steps belong to the loop.** A tenant that fails for hours brings one minute of retries and then the interval. While it lasts, a new outage gets no sooner polls. This keeps the number of requests bounded, and `hosting.md` says so.

### 5. What did not change

An interval that is set, `0`, `ReadTimeout`, `StartTimeout`, the resilience defaults, the hourly check of secret references, the 5 minutes of `IExecutionContext`, and the 150 seconds of the API in production.

### 6. Tests

- New: `PollScheduleTests`, `RetryAfterPauseTests` and one `RetryTests` each for the engine, the informers and the subscriptions, among them a worker with `WaitUntilReadyOnStart` and default settings whose platform is away for 30 seconds.
- `EngineFixture`, `SubscriptionsHarness` and `InformerTests` set 30 seconds themselves, so the older tests of the loops do not depend on the default.
- `ListTests`: a stop while the usages page on after the executions failed cannot happen any more. The test now covers either list that fails as the stop comes.
- Each of these mutations of the code was caught by a new test: lists read in parallel, no lone document, no preference among the documents, documents or ancestors that do not report their failure, no turns among the failing tenants, a forgotten failure after a refused poll, the shared transport, a circuit of the informer that judges 3 calls, a wait that does not ask for the pause again, no `Postponed`, a success recorded only after the change callbacks, and a pause rounded down.

### 7. Documentation and samples

- **Guide** (`docs/42for.net/platform/documentation/`): `configuration.md` has the section "How fast does a change arrive?", the sooner retries, a health check that answers a degraded application with `200` and an application without a configuration with `503`, a warning against using it as a liveness probe, and a refresh endpoint that needs authorization. `hosting.md`, `key-vault.md` and `cheat-sheet.md` follow. The quick start polls every 10 seconds and says that this is for the demo only.
- **Release notes of the .NET packages**: `release-notes.md` of the guide, in the sidebar and linked from its start page. `docs/42for.net/platform/release-notes.md` belongs to the admin UI and did not change. The heading names "the next prerelease of 0.10", as a version is known only once it is packed; `conformance.md` tells the person who releases to keep the page.
- **Reference** (`docs/Platform/Storyteller/`): "How fast a change arrives" and "After a failed read" in `configuration-provider.md`, "After a failed poll" in `hosting.md`, and the default in every table and package readme.
- **10 seconds, marked as local or demo only**: the API's own configuration in the Aspire host (`src/Platform/Aspire.Host`) and `simple-configuration` of the playground's AppHost.
- `functions.bicep`: only the description of a parameter.

## After the Reviews

Two rounds of a review by several agents, each finding checked by another agent, confirmed 14 findings. All are fixed in this branch and part of the sections above.

- **Code** (`ad3cdb469`, `19597d4dc`): waits that ignored a `Retry-After` of another read (loops of Hosting, and a timer run of the engine behind a refresh); a circuit that opened at the second failed poll, from the parallel lists, from a watch over the same transport, or from a partial outage; and a failing tenant that decided about the circuit again after a refused poll.
- **Docs:** the guide told to answer every degraded worker with `200`, also one that is not ready yet. Four pages said that every failed read is tried again sooner, but only temporary failures are. The playground's page called the default a demo value.
- **Tests:** the `Retry-After` test asserted the wrong behaviour, a failing ancestor had no test, and one test had a `ReadTimeout` of 200 ms, too short for a loaded machine.

**CodeRabbit** left four comments in its first round (`8d6ccb12e`):

- A run with a slow change callback could end the retries of a newer failure. Fixed, with a test.
- The readme of the Key Vault package and `hosting.md` did not say that a longer interval, or none, changes how long to keep an old secret. Fixed.
- The first poll of a watch goes out during a `Retry-After`. That stays: the application asked for that read, as it asks for a `TryRefreshAsync`. `hosting.md` says so now.

And four in its second round (`a8b397235`, and the third one with the review below):

- `hosting.md` did not say what `PollInterval` 0 means for a replaced secret. Fixed.
- The test of the slow change callback could pass without the overlap it is about. Fixed.
- `hosting.md` gave 2 minutes and 12 seconds as the latest time without the time of the poll itself, which the provider's page names. Fixed.
- A run with a slow change callback arms the timer again when it ends, so the retry of a newer failure can come one wait later: 30 s after that failure instead of 15 in a test. That stays, as it happens once, and every run has always armed the timer from its own end.

**Grok** reviewed the pull request before these fixes, without a blocking finding. What it says about the behaviour was tried in tests that are not kept. One finding is fixed:

- The release notes named `AddStoryteller` for the way back to 30 seconds, but `builder.Services.AddStoryteller(…)` ignores `RefreshInterval`. They name the two calls that take it now.

The others stay as they are:

- **A `Retry-After` has no upper limit**, holds after a good refresh, and counts with every error status. True, and as asked: the issue says never before `Retry-After`. The API itself answers 5 seconds, or what Key Vault told it. A limit would guard against a wrong header of a proxy, and break the rule for a right one, so it is a decision of its own.
- **After a first document that gets a `Retry-After`, the poll still reads the others.** While the platform throttles, the circuit refuses them: every poll after the first sent one document read, with 8 as with 200 subscriptions. They go out only when the circuit is still closed, as in any poll without a failure before it. And the header can be about one document only, whose secrets need a key that is not reachable, so it must not hold back the other tenants.
- **A postponed poll may wait a whole interval** when a caller cancels a `SwitchKeyAsync` that got the `Retry-After`. The next poll comes 120 s later with and without a poll that waited for the switch, because the end of every run arms the timer again. The interval is what the application asked for.
- **Some tests of Hosting wait on the real clock** for the circuit breaker, which has no other one here. They wait at least as long as they need, so a slow machine does not fail them, apart from the poll within a break of 2 s.

## Checks

- **Tests of every project that uses the packages**, all passed: Hosting 605 (four more runs at once without a failure), Configuration 767 (2 skipped, for Unix only), ConfigurationFormats 616, Configuration.KeyVault 87, Aspire.Hosting 164, Sdk.NSwag 595, Api.Functions 4642, the exhibition's seven projects 1237 and the playground's two 43.
- **One failure that is not from this change:** `StageTests.TheStage_RemembersTheLastFiveRuns_TheNewestFirst` of the exhibition's Director timed out once while five test projects ran at once, and passed in every later run. It waits up to 20 s on the real clock, and its project loads none of the changed packages.
- **Build:** both Aspire hosts, the exhibition's host and the playground's host build. There is no new warning in the two libraries.
- **The guide's sample of a health check** ran against a small fake API: `503` without a configuration, `200` with one, and `200` "degraded" when the platform went away after a good read.
- **Docs site:** `npm run build` passes, which fails on a dead link. `main.bicep` builds without a warning.
- **Not run:** the packages against a deployed platform, and the release itself.
