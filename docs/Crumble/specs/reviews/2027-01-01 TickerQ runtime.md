# TickerQ runtime

## Overview

This review covers [the plan](../2027-01-01%20Add%20a%20TickerQ%20runtime%20for%20standalone%20applications.md) for issue 424-203. Crumbs run as background jobs of TickerQ inside one .NET application now, without a cluster. The same crumbs run on Orleans and here, with time, message and volume events on both. An application changes its packages and its set-up, but no crumb. [architecture.md](../../architecture.md#in-one-process-tickerq) describes the host for maintainers, and [deployment.md](../../../42for.net/crumble/deployment.md#run-it-as-part-of-a-net-application) for users. It is built on the host-neutral core of 424-201 (PR #314), and nothing changes for an application on Orleans but a few log texts, see section 6.

**What the owner has to know:**

- **TickerQ stays at 10.4.0.** From 10.5.0 on it has a commercial license: a build needs a certificate, and TickerQ must not be part of a development framework that is given to others. 10.4.0 is MIT or Apache-2.0 and gets no more updates, also not for security. The other hosts of one process (424-608 to 424-611) are the way out, and can use the same event projects.
- **It is for one instance of an application.** Two instances do not know about each other.
- **A start is not durable**, also when TickerQ has a database.

## What Was Done

### 1. The dependency

As planned: `TickerQ` and `TickerQ.Utilities` are pinned to `[10.4.0]` in `Directory.Packages.props`, with the reason in a comment and a row in `THIRD-PARTY-NOTICES.md`. `TickerQ.EntityFrameworkCore` is pinned the same way, for the tests only.

One thing differs: the plan expected the warning `NU1608` for a newer store or dashboard. It is the error `NU1107`, because these packages need a newer `TickerQ.Utilities`. This is better, because the mix does not run. The documents name the error, and warn of its hint to reference the newer package.

### 2. The generator

As planned: `SourceGenerator.TickerQ` with `JobSourceGenerator`, `TickerQHost`, and `JsonCheck` for `CRUMB0016`. No member of `CrumbHost` had to change, so the split of 424-201 fits a second host.

### 3. The runtime

As planned. `TickerQCrumbRunner` runs the crumbs, `CrumbCalls` and `CrumbLane` keep their order, `CrumbFunctions` registers the functions of TickerQ, and `CrumbJobsService` is the hosted service. `ICrumbHostState` is in `Runtime.Core`.

The runtime was drafted while a review of the plan still ran. That review found six defects of the draft, which were fixed before its commit and have tests: a job that TickerQ starts twice, jobs of an earlier process, an output that was copied after the next run could change it, a caller that has ended and seems to wait, work that was accepted during the stop, and a job inside the transaction of its caller.

Two things are not in the plan:

- **The stop begins in `StoppingAsync` when the host stops its services at the same time** (`HostOptions.ServicesStopConcurrently`). In the usual order the crumbs are awaited after the services that still need them have stopped. In both modes the events settle first what they have taken.
- **`CrumbExecutionContext.TurnLimit`** is the time after which the crumb of a call does not begin any more. The message events set it, see section 6.

### 4. Values as JSON

As planned. `JournalJson` is split: its rules are `CompleteJson` in `Runtime.Core/src/Serialization`, and the journal keeps what it writes around them. In this runtime `CarriedMembers` adds the members with a private setter or an `[Id]`, `CollectionCheck` refuses a collection that would lose something, and `ScalarConverter` writes what is declared as `object` with its type.

`CollectionCheck` refuses more than the plan says, because a test of many kinds of collections found more that JSON changes without a word: a set that is declared as `ICollection<T>`, a sorted collection behind an interface that takes more items, a dictionary without a type for keys that are no texts, and a class that implements a collection itself and has more than its items. What is no data of such a class is what an interface for collections asks for. Methods with `yield return` only make their items, and so does a query, so they are not checked.

### 5. Synchronised crumbs

As planned, and a call can have a limit for its wait, the `TurnLimit`. After it the crumb does not begin, and the caller gets a `TimeoutException`.

### 6. The events

Three projects for both hosts, and three with the public methods for TickerQ:

| Shared project | What it has | The place that each host has to give |
|---|---|---|
| `Events.Time` | `TimeEventSchedule`, `TimeEventStarter`, `TimeEventsScheduler` | |
| `Events.Message.AzureStorageQueue` | `MessagePollings`, `MessageQueuePolling`, `MessageProcessor`, `MessageEventsService` and the settings | `IMessageProgress`: `MessageProgressGrains` or `MessageProgressInMemory` |
| `Events.Volume.AzureStorageBlobs` | `VolumeFilter`, `VolumeSweeper`, `VolumeEventsService`, `VolumePolling` and the settings | `IVolumeSweepStore`: `VolumeEventPoolingStore` or `BlobVolumeSweepStore` |

On Orleans the grains, their states and the reminders keep their names, their assemblies and their stored shape. What is different there:

- Log texts that are shared now say "host" where they said "silo". The categories of the logs are the same.
- The polling of the queues reads the `TimeProvider` of the services. This is the clock of the system, unless the application has registered another one.
- A silo creates its pollings before it checks the grain storage, and not after. A failure of either still stops it before it polls anything.

Decisions that are not in the plan:

- **Time: what is due while the application starts is not lost.** The schedule begins with the first step of the start, not the last one.
- **Messages: a crumb that outlives its `VisibilityTimeout`** keeps its services and its context until it ends, and when it fails later, this is logged too.
- **Messages: a crumb that has not begun within the `VisibilityTimeout` does not run for this delivery.** Otherwise the runs of old deliveries hold up the new ones, until all messages are in the poison queue.
- **All events stop together**, with the new `EventSources` in `Runtime.Core`. The message events wait for their crumbs in the stop, and the host comes to the other events only after that. So the first one that stops gives the signal to all, and when an event has work then the one of the application, which a crumb can wait for. `EventSources` also knows the work that they still have, and the runtime waits for it before it refuses their calls.
- **Messages: the check for a message that could expire** reckons with the `VisibilityTimeout` where Orleans reckons with its response timeout. So a message with less than 31 minutes goes to the poison queue after its first failure, with the default settings. On Orleans this is 16.5 minutes.
- **Volumes: the first start** begins at the time of the application or at the one of the storage, whichever is earlier. With a clock that is ahead of the storage, old blobs could count as new, or new ones be missed.
- **Volumes: the container for the positions is created only when it is missing**, so the client does not need this right when it exists.
- **Volumes: a page is given up when TickerQ is stopped in the middle of it**, and goes on when it runs again.
- **The services end their loops also when the application is disposed without a stop**, as after a start that failed.
- **`Volume.AzureStorageBlobs` is packable now**, because the packages of the volume events depend on it.

### 7. The sample

As planned: `Playground/TickerQ.Application` compiles the files of `Playground/Examples` as links, and the Aspire host starts it as `standalone` with a storage account of its own. It also calls two crumbs, sends a message and uploads a file when it starts, so there is something to see.

### 8. Tests

As planned, in nine new test projects. The integration tests of the runtime link the crumbs and tests of the host that only the tests have, so both prove the same contract. The ones of the message events link the tests of Orleans in the same way.

The references to both source generators do not set `TargetFramework` any more. It made a second build of a generator beside the one of its unit tests, both wrote into one `obj` folder, and a parallel build failed now and then with a locked file, as the review of 424-201 says. Each generator is built once now.

### 9. Documents

As planned. `architecture.md` has the new chapter "In one process: TickerQ", with a table of the differences between the events of both hosts, and "What a host has to do" names what the shared event projects ask for. The page for the deployment says now that the packages for Azure Functions are only planned.

### 10. Verification

| What | Result |
|---|---|
| All Crumble tests: unit tests, tests on a cluster, in applications on TickerQ and on Azurite | All 1,141 in 23 projects pass on the development machine, on Windows. Before the change there were 890 in 14 |
| The suites of the runtime and the events that need no Docker, at least 40 times each on a busy computer | They pass. Two tests failed now and then before, because of what they assumed about the time, and are corrected |
| A full build of all Crumble projects, not incremental | No error, and no new warning |
| `42.mono.slnx` | Each project of Crumble is in it, and each path exists |
| The packages | 12 for the way on TickerQ. An application outside of the repository, which treats warnings as errors, runs all three events on them |
| `TickerQ.Application` by itself, with Azurite | The chain and the orchestrator run, time events start about 20 ms after the minute, and a new file is read. A failing message repeats only the crumb that failed, and is in the poison queue after three deliveries |
| The Aspire host, with Docker | `standalone` and the three silos run all events next to each other, and `GET /dev` and `GET /dev/runs` answer. This was before the fixes of section 11 |
| Random graphs of crumbs that call and start each other, in memory and on SQLite, also with commands of the database that fail and with a TickerQ that is stopped and started | No crumb ran twice, none was lost, and no call waited for ever |
| 600,000 calls in one application | The memory does not grow |
| 400 and 600 messages and blobs over many restarts | Each crumb ran once for each |
| Azure itself | Not run |

### 11. The code review

Four agents reviewed the whole change, each for one part: the runtime, the values and the generator, the events, and the documents with the build. Four others tried to refute the findings. Of 21 findings 20 were real, five of them of medium severity and the others low. Then the fixes were reviewed in the same way, three times, until only things of low severity were left. These rounds found eight, eight and six things, and about ten of them were new defects of the fixes before. All are corrected, and the ones in the code have tests. The corrections of the last round were tried by the reviewers, but not reviewed again.

| Finding, medium | What changed |
|---|---|
| With `ServicesStopConcurrently` the stop went on taking calls from outside. With 16 callers it took all its time, and the last crumbs were lost | Only the crumbs that run can make calls then. The same stop takes 47 ms |
| Runs for old deliveries piled up in a synchronised crumb. 200 messages made 641 runs, and 124 messages went to the poison queue | A crumb that has not begun within the `VisibilityTimeout` does not run for this delivery. Now there are 214 runs and no poison message, as on Orleans |
| Time events and volumes took new work while the messages ended. Blobs were lost | All events stop together |
| A class that implements a collection itself lost its other members | The call is refused |
| A set or a sorted collection behind an interface arrived as another kind | The call is refused |
| Of the fixes: the signal for the common stop was the one of the application. Code of the application that listens to it held up the end of the polling | `EventSources` has a signal of its own |
| Of the fixes: with `ServicesStopConcurrently` a message that was on its way went to the poison queue without a run, in its last delivery | The runtime waits for the events before it refuses calls |
| Of the fixes: what a method with `yield return` gives back was refused, also when it is a local function that uses a variable of the method around it | It is an input and an output again |
| Of the fixes: a query of Entity Framework was refused as an `IEnumerable<T>` | Its items arrive again |

| Finding, low | What changed |
|---|---|
| A crumb that began after the wait of the stop was done half | It does not begin |
| A call after `TransactionScope.Complete()` failed | It works |
| The end of a call looked at all waiting ones, which is slow with a huge `MaxRunningStarts` | It looks at one |
| The trace of a caller reached the workers of TickerQ, and so the jobs of others | It does not flow there |
| The keys of an `IDictionary` arrived as texts, a `StringBuilder` arrived changed, and deep inputs failed although the options allow them | The first two are refused, and the limit of the request is 1000 levels |
| An application that switches the reflection of `System.Text.Json` off could not call a crumb | It can |
| `CRUMB0016` did not warn about arrays with several dimensions | It does |
| Of the fixes: a crumb still began after its limit when busy threads had held up its job | It does not begin |
| Of the fixes: members without a public setter were still lost, and a sorted collection behind `IDictionary` or an immutable interface arrived as another kind | The call is refused |
| Of the fixes: an own collection with members that have an `[Id]` is refused, and the documents did not say so | `architecture.md` says it |
| Of the fixes: a `Count`, `Keys`, `Values` or `Item` that is data was lost without an error, because of its name alone. So was the data of a list that is also a query | The call is refused |
| Of the fixes: a `SortedList` without types behind `IDictionary` arrived unsorted | The call is refused |
| Of the fixes: with `ServicesStopConcurrently` calls from outside were taken again while the events settled | Only the events and the crumbs that run can call then. The context of a call names its event |
| Of the fixes: a source of events of an application had to wait for its own work in the usual order of the stop, and nothing said so | The runtime waits for it in both modes |
| Of the fixes: on `IHost.StopAsync()` a crumb of a message that waits for `ApplicationStopping` held up the stop until its time was over | It gets the signal before the events settle. Only when an event has work, because a desktop application without one could hang in its stop |
| Of the fixes: the message events did not listen to the signal of the application, although the documents said so | They do |
| Sentences in the documents that were wrong or missing: in which step of the stop nothing new comes from outside, the error for a newer package of TickerQ, what JSON needs to create an object, what `ReferenceHandler.Preserve` costs, when the `[Id]` of Orleans has to stay, and the `using` lines of the example | Corrected |

The refuted one: a dictionary whose own constructor sets its comparer is refused. This is the documented rule.

### 12. The review of the pull request

A bot reviewed PR #316, with one blocking finding, seven important ones and seven remarks. Each was checked first, against the code, the source of TickerQ 10.4.0 and mostly with an experiment, and a second agent tried to overturn each verdict. No crumb behaves differently after it: what was right about the findings are two log texts, one missing test and sentences in the documents.

| Finding | Verdict |
|---|---|
| Blocking: crumbs that wait for others take all workers of TickerQ, and wait forever | Wrong. TickerQ starts a job and does not wait for it, so a worker is free again at once. A new test has one worker and 20 crumbs that wait for 100 others. With a job that holds its worker it fails |
| A second instance with the same database deletes the jobs of the first | Right in part. Each job had a warning, but it said "is lost" although the other process could still run, or the crumb was already done. The text says now what is possible. The documents forbid to share a database, also for the time of an update, because a call can wait forever. A lock between instances is not added: the Entity Framework store of TickerQ has no sign of life of a process, and a restart after a crash would have to wait |
| The progress of a message is in memory | Documented for a restart. The page for users says now that it is also so for a second instance on the same queue |
| The position of a volume | It is written as intended. But without the rights for its container the crumbs of a volume do not start, or only those of one page, and the warning did not name this container. Now it does |
| A crumb that is longer than the `VisibilityTimeout` runs twice | Intended, and the same kind of limit as on Orleans. The page for users says it more clearly |
| The stop still takes calls in its first step | Intended: a web server finishes its last requests then. To refuse them would fail these requests. But no test would have noticed the change, so there is one now |
| Two hosts that start at once damage the functions of TickerQ | Wrong. TickerQ locks this itself |
| Cancel in the dashboard does nothing | Right, and now documented. A crumb gets no `CancellationToken` on either host |
| A call is slow when many wait, and `EventSources` leaks | Wrong, both measured |
| A job is deleted before TickerQ writes its status | True and harmless: TickerQ updates no row then, without an error, in memory and on SQLite |
| The type of an output has to match exactly, `MaxRunningStarts` counts for each crumb, the version of the SQLite package | As intended. The package is only in a test project |
| The license of TickerQ | The open decision of the overview |

### 13. What is left

- **The decision about the license**, see the overview. 424-608 to 424-611 are the other hosts of one process.
- **Azure Functions** is 424-204.
- **An application that stops in the first moments of its very first start** has no position of its volumes yet. The next start is a first one again, and blobs of the time between do not start crumbs.
- **The clocks of an application and its storage** can differ. The first start takes the earlier one, so blobs of these seconds can count as new.
- **TickerQ can stop the host when it is stopped and started again and again**: a `TaskCanceledException` of its own restart delay ends its background service. It was seen once, under stress, and the cause is in TickerQ.
- **A start that fails in the moment when TickerQ is stopped and started again** is not repeated.
- **A silo that is disposed without a stop** goes on polling its queues, as before this change.
