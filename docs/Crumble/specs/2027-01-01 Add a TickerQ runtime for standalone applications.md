# Add a TickerQ runtime for standalone applications

Issue [424-203](https://linear.app/424fun/issue/424-203/add-a-tickerq-runtime-for-standalone-applications), road map 1.1. It is built on the host-neutral core of [424-201](https://linear.app/424fun/issue/424-201/separate-host-neutral-abstractions-from-the-orleans-runtime) (PR #314).

## Problem

Crumble promises that a crumb runs on any host, and that only the package references change. Orleans is the only host for users, and it needs a cluster: silos, a membership table, a grain storage and reminders. That is too much for an application that is one process.

The issue wants crumbs to run as background jobs inside one .NET application, on [TickerQ](https://tickerq.net), with no cluster. Its decisions, which this plan follows:

- **A call of another crumb** goes through a TickerQ job.
- **`IsSingleAndSynchronized`:** a mechanism knows that a job of the crumb is running, queues the next ones, and lets them run one after another.
- **Events:** time events come from TickerQ's schedules or from a scheduler for them. When a message or a volume event occurs, it triggers a TickerQ job.
- **The context key** travels in the request of the job with the flags and the properties. Chained calls inherit it. The synchronisation is per crumb and key, within one process.

It is done when a project with the two TickerQ packages runs the same crumbs as on Orleans without a change, the events work or a missing one is documented, a sample and tests exist, and the deployment documents describe the real behaviour.

## Current State

From the code at `3c30c6b64`.

### Crumble

- `docs/Crumble/architecture.md`, "What a host has to do", has the contract of a host, a call and an event. This plan is measured by it.
- `SourceGenerator.Shared/src/CrumbHost.cs` is what the generator of a host writes. `SourceGenerator.Shared/testhost/InProcessHost.cs` and `SourceGenerator.Shared/test/Host/` are a second host for tests. They show how a host calls a crumb in its own process, but have no storage, no order of calls, no spans, and no real events.
- `Runtime.Core` has the executor of a crumb, the running context, the event registry, the tracer and the contracts of the journal and the volumes. `AddCrumbleCore()` registers them.
- **The events are only of Orleans, although most of their code is not.** Of the queues, `MessageQueuePolling`, `MessageProcessor`, `MessageQueues`, `StoppingCalls` and the settings use Orleans only for `IMessageProgressGrain` and for one timeout. Of the volumes, `VolumeFilter`, `Volumes`, `VolumeCrumb` and the sweep in `VolumeEventPoolingGrain` need only a place for their state. Of the time events, `GetOccurrences` and `StartCrumbAsync` of `TimeEventsSchedulerGrain` need nothing of it.
- `Journal.AzureStorageTables/src/JournalJson.cs` has rules for JSON that never loses a part of a value without a sign. They are internal to the journal.
- `docs/42for.net/crumble/deployment.md` names `42.Crumble.Runtime.TickerQ` and `42.Crumble.SourceGenerator.TickerQ` for standalone applications, and nothing else.

### TickerQ

**Version 10.4.0 is the last one under an open-source license** (MIT or Apache-2.0). From 10.5.0 on, TickerQ has a commercial license: a build needs a license certificate, and the software must not be part of a development framework that is given to others, which a Crumble package is. So this runtime is built on 10.4.0 and pins it.

What was read in its source and, where it says so, measured. A review of this plan corrected several of these points before any code was committed:

- **Functions can be registered without its source generator**, by the public `TickerFunctionProvider.RegisterFunctions()` and `Build()`. Measured: also after the host has started, and repeatedly. The table of functions is static, so one process has one.
- **A job is added with `ITimeTickerManager<TimeTickerEntity>.AddAsync()`.** It stores the job and dispatches it at once when it is due. It never throws: the result says whether it worked. A job has a `Request` of bytes, and its id can be given.
- **Latency,** measured in memory: 0.2 ms at the median for calls one after the other, 16 ms after a pause and 31 ms at most, because a worker that sleeps has to wake up. With the EF Core store on SQLite 12 ms at the median.
- **A job that awaits holds no worker.** Measured: 500 jobs that wait 300 ms each end together after 318 ms on 24 workers. So a crumb that awaits another crumb cannot starve the pool. One that blocks a thread can: 500 jobs that block for another job took 90 s, and nothing else in the process got a thread in this time. With a limit of 24 at once it was 1.5 s.
- **The store keeps each job that ended.** Measured: a job that is deleted inside its own delegate leaves nothing, in memory and with EF Core.
- **The execution context of whoever woke a worker up leaks into later jobs.** Measured: 20 of 20 jobs saw the `AsyncLocal` value of an earlier caller.
- **TickerQ can start one job twice**, with the EF Core store. Measured: when the application has started, TickerQ releases all jobs of its machine, also those that run in this process, and starts them again about a second later. And with a schedule of the application's own, 1 of about 1,000 jobs was started by the call and by the loop of the scheduler. In memory it never happened.
- **`AddAsync()` stores a job before it dispatches it**, so a job can be in the store, and run later, although adding it failed. `DeleteAsync()` can throw.
- **A job becomes a part of the transaction of the caller** with a database, when there is an ambient one. The job does not see its own row then.
- **While its scheduler is stopped**, `AddAsync()` gives the failure "Scheduler is frozen", and the job stays in the store. This is so after the stop of the host, before the start with `TickerQStartMode.Manual`, and after somebody pressed Stop in the dashboard.
- **TickerQ does not wait for its jobs** when the host stops.
- **Its CRON schedules have one time zone for the whole application** and another dialect than Cronos, which Crumble uses. `[TimeEvent]` has a time zone per event. Each occurrence of a schedule also leaves a record in the store.
- **After a crash, the EF Core store gives the interrupted jobs to the next process, and they run again** under the same id. Measured with a killed process. Redis marks them as skipped.
- **Only the package `TickerQ` is pinned by a pin of it.** Its store and its dashboard need only `TickerQ.Utilities`, so a newer one of them brings a newer `TickerQ.Utilities` without a warning, and `AddTickerQ()` fails with a `MissingMethodException`.

## Proposed Changes

### 1. The dependency

`TickerQ` and `TickerQ.Utilities` `[10.4.0]` in `Directory.Packages.props`, pinned exactly and with a comment, as `FluentAssertions` is. The runtime references both, so that a newer store or dashboard gives the warning `NU1608`. A note in `THIRD-PARTY-NOTICES.md`, and in the documents for users: the line gets no more updates, each package of TickerQ has to be 10.4.0, and an application that raises the version itself needs a license of TickerQ.

### 2. The generator: `SourceGenerator.TickerQ`

`42.Crumble.SourceGenerator.TickerQ` links the shared source and brings a `TickerQHost`:

| Member | On TickerQ |
|---|---|
| `Service` | `TickerQCrumbRunner` |
| `WriteExecutorMethod` | A call by a `TickerQFlowClient` with the key of the crumb |
| `WriteCrumb` | A static class `{crumb}Job` with a `TickerQCrumb`: the types of the crumb, `IsSingleAndSynchronized`, and how it runs |
| `EmitAssemblyFiles`, `WriteRegistrations` | `RegisterCrumbs()` on `TickerQCrumbOptions`, called by `AddCrumbs()` |
| `Check` | `CRUMB0016`, a warning: the input or the output has a type that no JSON can carry, such as a delegate, a `Stream`, a `Type`, a `CancellationToken` or an `IAsyncEnumerable<T>`, also as an element or a type argument |
| `MissingPreCompilationPhase` | Nothing: no other generator has to see this code |

It writes no `[TickerFunction]`, so TickerQ's own generator is not needed.

### 3. The runtime: `Runtime.TickerQ`

`42.Crumble.Runtime.TickerQ` references `Runtime.Core` and `TickerQ`.

```csharp
builder.Services.AddTickerQ();
builder.Services.AddCrumble().AddCrumbs();

var host = builder.Build();
host.UseTickerQ();
host.Run();
```

**Registration.** `AddCrumble()` registers the runner, a transient `IFlowClient` and a hosted service, and ends with `AddCrumbleCore()`. It throws an `InvalidOperationException` when `AddTickerQ()` was not called before, or with entities of the application's own, because the hosted service has to stop before the ones of TickerQ.

**One function per crumb,** named by its key, so that the dashboard of TickerQ shows the crumbs by name. All have the same static delegate, which takes the runner from the services it gets. The hosted service registers them in `StartingAsync`. It refuses to start when the key of a crumb belongs to another function of TickerQ, and when TickerQ has its background services disabled, because then no crumb would ever run. When TickerQ is started by hand later, the service says so in the log.

**While TickerQ is stopped**, a call is an `InvalidOperationException` at once. `ICrumbHostState.TakesCalls`, a new interface in `Runtime.Core`, tells the events the same, so that they take no message and no occurrence then.

**A call is one job:**

1. `TickerQFlowClient` finds the crumb and checks the types: `KeyNotFoundException` and `InvalidCastException` as on Orleans.
2. It writes the request of the job. What does not survive it is a failure of the call, see section 4.
3. A synchronised crumb takes its place in the order of calls, see section 5.
4. The job is added, outside of the transaction of the caller: `Id` is the id of the run (a GUID of version 7), `Function` the key of the crumb, no retries, priority `Normal`. When that fails, the call is taken back, the job is deleted again, and the call is an `InvalidOperationException`. When the job has started all the same, the call goes on.
5. The delegate of the job leaves the execution context of the worker and takes the call with this id. It waits for the turn of the call, creates the context in the span `crumble.crumb.context-creation`, and runs the crumb by `ICrumbExecutor`.
6. The output is copied, then the next call gets its turn, then the caller gets the output or the failure, and the job is deleted. In this order a synchronised crumb can return what the next run changes. The store has only the crumbs that wait or run.

**A start of the job is only a signal.** The runner keeps the open calls by their id, with the request. The first start takes the call, and each other one returns at once. The request is not read back from the store: when this fails, the caller would wait for ever.

**Whatever ends a call** gives its turn to the next one first, and completes the caller then. The delegate never fails towards TickerQ: the log, the journal and the metrics have the failure of a crumb, as on each host, and a retry by TickerQ would run it twice. A job that cannot be deleted is logged, and changes no result.

**The request** is a JSON object, compressed when TickerQ is set up so:

| Member | |
|---|---|
| `hostId` | A GUID of the host that made the job |
| `contextKey`, `flags` | From the context provider of the caller and the running context |
| `properties` | Each value with the name of its type: `string`, `bool`, the numbers, `char`, `Guid`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly` and `TimeSpan`. Another type is a `NotSupportedException` of the call |
| `input` | The input |
| `traceParent`, `traceState` | The span of the caller |

**A start** is a job too. `StartCrumbAsync` ends when TickerQ has the job, and returns its id. Of one crumb and one context key, at most `TickerQCrumbSettings.MaxRunningStarts` starts run at the same time, and the others wait in their order. The default is the number of processors, which is the limit on Orleans too. Otherwise a page of 5,000 new files would be 5,000 crumbs at once, and if they block, no thread would be left for anything else. A call that a caller waits for has no limit, because a limit could make both wait for ever.

**The trace.** The run has a span `crumble.crumb.job` of the kind `Consumer`, whose parent is the span of the caller. It includes the wait for the turn. Everything else of the run is below it.

**The stop.** The hosted service stops before TickerQ and waits for all crumbs that run or wait, as long as `HostOptions.ShutdownTimeout` allows. In this time only the crumbs that still run can call and start others. Any other call is an `InvalidOperationException`, so nothing is accepted that nobody would wait for. When the time is over, no waiting crumb begins any more, and the number of the lost ones is logged. With `HostOptions.ServicesStopConcurrently` the service waits in `StoppingAsync` already, because TickerQ stops at once then.

**Jobs of an earlier process** exist only with a persistent store. They are deleted with a log entry and never run: TickerQ gives an interrupted job and one that never began back in the same way, so the crumb could have done its work already. So they are lost, as on Orleans. A persistent store does not make a start durable, and the documents say so. A job with the id of this host and without an open call is a second start of an ended one, and is only deleted.

**No call has a time limit.** On Orleans a caller gives up after `ResponseTimeout`. Here it waits as long as the crumb needs.

### 4. Values as JSON, without a loss

Orleans copies inputs and outputs, so a crumb and its caller never share an object. Here they are copied by JSON, the input through the request.

- **The rules of the journal are used again.** `JournalJson` moves to `Runtime.Core` as an internal class that the journal and this runtime share: no left out null or default, no derived object written as its base, and a check that what was read has everything that was written.
- **The check runs when the crumb is called.** The input is written, read and compared. A difference is a `NotSupportedException` with the type and what to do. For the output the same happens when the crumb has ended.
- **What this check cannot see is refused or carried too**, because it compares JSON with JSON. A value that is declared as `object` is written with the name of its type, for the same types as the properties of the context, and refused for others. A collection whose class has members of its own, or that has another comparer than the default one, is refused.
- **More than the journal carries:** a property with a setter that is not public, and a member with Orleans' `[Id]`, also with `[JsonIgnore]` or when it is not public, because Orleans carries them.
- **What is still lost without a sign** is in the documents: private state and members with `[JsonIgnore]`, both without an `[Id]`. Orleans does not carry them either, or does not compile them.
- **A value of a derived type** is written as its own type, when JSON would lose what it adds. A collection is written as the declared one.
- `TickerQCrumbSettings.SerializerOptions` are the options of the application, for example with a converter.

### 5. Synchronised crumbs

`CrumbCalls` has a lane for each crumb with `IsSingleAndSynchronized` and each context key. A call takes its place when it is made, and the lane gives the turn in this order. A lane without calls is removed. The starts of other crumbs have lanes too, with more than one place. One lock guards all lanes, so that two crumbs that call each other at the same moment cannot both pass the check below. The reach is one process.

**A call that would wait for itself fails at once.** On Orleans the response timeout ends it. Here nothing would: a synchronised crumb that calls itself, or two that call each other, would wait forever. Each awaited call knows its caller. When the run that holds a lane waits, directly or by other calls, for the crumb that makes the call, the call is an `InvalidOperationException` that names both crumbs, and it is logged. A caller that has ended waits for nobody. A start has no caller, so it is never refused.

**A difference to Orleans that stays:** a synchronised crumb that calls itself and does not await this call. On Orleans the call waits until the crumb has ended. Here it is refused, because nobody can see whether a task is awaited. Such a crumb has to be started, and the documents say so.

### 6. Events

The parts that are the same for Orleans and for TickerQ move to three new projects, and nothing is copied:

| Project | What it has |
|---|---|
| `Events.Time` | The occurrences of an event, the start of its crumb with span and metric, and a scheduler for a host of one process |
| `Events.Message.AzureStorageQueue` | The polling of a queue, the processing of a message, the poison queue, the settings, and a service that polls in one process. `IMessageProgress` is the place for the crumbs that are left of a message |
| `Events.Volume.AzureStorageBlobs` | The path filter, the sweep page by page, the settings, and a service that sweeps in one process. `IVolumeSweepStore` is the place for the state |

`Events.{Kind}.….Orleans` keep their grains, timers, state records, reminders and checks, and use these. Their behaviour and stored state do not change, and their tests stay. So the shared sweep handles one page and throws its failures, and what the grain does with a failure stays in the grain.

`Events.{Kind}.….TickerQ` have `AddTimeEvents()`, `AddMessageEvents()` and `AddVolumeEvents()`, which register the services for one process. Each crumb of an event runs as a TickerQ job, because the delegate of the event calls it by the flow client or its executor. A later host of one process (424-608 to 424-611) can use the same three projects.

**Time.** A scheduler of its own, not the schedules of TickerQ: they know one time zone for the application, and the rule for a host is to refuse what it cannot do. With its own one it can do all, and the same expression gives the same times as on Orleans.

- It waits for the next occurrence, at most 30 seconds at once, so that a changed clock is noticed. It starts what was due since it looked the last time.
- What was due while the application did not run is skipped, as on Orleans when the cluster is down. After a longer pause of the process, such as a suspended computer, the occurrences of the last 10 minutes start, and the rest is skipped with a warning.
- An event with a wrong expression or an unknown time zone is logged and does not affect the others, as on Orleans.

**Messages.** The polling as on Orleans: a message is deleted when all its crumbs succeeded, only the ones that failed run again, and after `MaxDequeueCount` deliveries it goes to the poison queue. Which crumbs are left is kept in memory. After a restart all crumbs of a message run again, which the contract allows.

The polling waits for the crumbs of a message at most `VisibilityTimeout`. On Orleans the response timeout ends this wait. Without a limit one crumb that never ends would stop its queue for good. After it the run counts as failed with a warning, the crumb itself goes on, and the next poll begins. The message is visible again by then in any case.

**Volumes.** The sweep as on Orleans, with the same filter and settings. Its state is a small blob in the container `crumble-volume-events` of the same account, `{application name}/{volume key}.json`. So an outage makes the next span longer, and nothing is missed. When the application stops or crashes during a page, the crumbs of this page start again. There is no reminder, so the sweep runs at the start and then at each interval.

**The start and the stop.** The services begin in `StartedAsync`. In `StoppingAsync` they receive nothing more and wait for the crumbs of the messages that they have, as long as the shutdown allows. The host calls both steps before and after those of all other services, so the order of the registrations does not matter, as on Orleans. While `ICrumbHostState.TakesCalls` is false, they take nothing.

**One instance.** Two instances of an application each run every time event, and a sweep each. The documents say that this host is for one instance, and that the queue is the only source that can be shared.

### 7. The sample

`Playground/TickerQ.Application`: one console application with the TickerQ packages that compiles the same files of crumbs as `Playground/Examples`, as links. It shows that no crumb changes. One of its models has Orleans' `[GenerateSerializer]` and `[Id]`, so the sample references `Microsoft.Orleans.Serialization.Abstractions`, which has only these attributes, and has a global using of `Orleans`. `Playground/Aspire.Host` starts it too, with a storage account of its own, because the crumbs name their queues and containers.

### 8. Tests

| Project | What it shows |
|---|---|
| `SourceGenerator.TickerQ/test` | The generated code compiles and is what it should be, `CRUMB0016` |
| `Runtime.TickerQ/test` | Values and requests as JSON, the lanes, the refusals at the registration and the start, a store that fails, a job that starts twice |
| `Runtime.TickerQ/testint` | The crumbs of `SourceGenerator.Shared/test/Crumbs`, without a change, in a real host with TickerQ: each form of a call, the context, the order of synchronised crumbs, the trace, the stop, jobs of an earlier process, TickerQ with a database |
| `Events.*/test` | The scheduler, the polling and the sweep for one process, with a fake clock and sources in memory |
| `Events.*.TickerQ/testint` | Each event in a real host, messages and volumes on Azurite |

The suites run in `.github/workflows/Crumble.AllTests.yml`: those without Docker in the job whose check is required, the others in the jobs `queues` and `volumes`. All projects are in `42.mono.slnx`.

### 9. Documents

- `docs/42for.net/crumble/deployment.md`: the set-up, the limits of one process, the license. The road map and the introduction, where they say that only Orleans runs crumbs.
- `docs/Crumble/architecture.md`: the layers, how a call runs on TickerQ, the events for each host, and "What a host has to do", which now has two examples and the shared projects of the events. Also `concept.md` and `planning.md`.
- `CLAUDE.md` and `docs/github/workflows.md`.

### What is not part of it

- Publishing the packages (424-202), and the other hosts.
- More than one instance of an application, and starts that survive a crash.
- Crumbs as functions of a schedule in the dashboard of TickerQ. The time events are not visible there, only the jobs that they start.
