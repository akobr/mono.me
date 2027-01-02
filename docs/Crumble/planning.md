# Crumble: current state and next steps

State as of 2027-01-01. The public road map in [`docs/42for.net/crumble/road-map.md`](../42for.net/crumble/road-map.md) has two steps: polish Orleans for 1.0, then add Azure Functions and TickerQ in 1.1. TickerQ is done already.

## Summary

The core works: a crumb runs on Orleans through its generated executor, including crumb-to-crumb chains, inside the execution pipeline. The same crumbs and events run in one process on TickerQ. Crumbs, their grains and your own Orleans types now live in one project, because the source generator problem is solved ([source-generator-issue.md](source-generator-issue.md), with its [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md)). The generator, the runtime path, the journal's records and the packages have tests.

Time events run crumbs on their schedule, message events for the messages of a queue, and volume events for new blobs, all three in tests and in the Playground.

Crumbs read and write the entities of a volume in Azure Blob Storage. The journal records each run in an Azure table, and its input and output in blobs. The published documentation describes more than the code does. It calls Crumble 60% done, which looks about right for the amount of code, but optimistic for what works.

**The next thing to do is finish making the core correct** (milestone 2 below), because the release depends on it.

## How this was checked

- **Run** means it was observed, in a test or in a scratch console that started a real local silo against the Playground crumbs.
- **Read** means it was concluded from the code and not executed. Items marked this way are likely, but need confirming.

## What works

| Capability | Evidence |
|---|---|
| The whole repository builds, with one Crumble project for crumbs and grains | Run: 0 errors, also on Linux with SDK 10.0.401 |
| The Playground under Aspire with three silo replicas, `GET /dev` | Run |
| A crumb through its generated executor, and a crumb calling another crumb | Run: tests |
| A chain keeps the context key, flags and properties of its first call, chains under different keys stay apart, and an injected volume client gets the context of its crumb | Run: tests |
| Crumbs across the two silos of a test cluster, with a model of the same project | Run: tests |
| A synchronised crumb handles one call at a time | Run: tests |
| `IFlowClient` injected into an application or a crumb after `AddCrumble()`, by crumb key and by method name, under the context key of its caller | Run: tests |
| A call by method name that is not a crumb, does not fit it or cannot be replaced fails a build with analyzers, also in a `.razor` file and its code-behind | Run: tests, and consumers of the packages |
| A crumb that returns no task can block until a call ends, through its executor, `IFlowClient` or a grain. The next crumbs get its context, and its caller gets their failure | Run: tests |
| `StartCrumbAsync` returns the id of the execution, a failure is logged under it, and starts that wait longer than the response timeout still run | Run: tests |
| The journal gets the beginning of each run before its end, and its failure is logged and does not fail the crumb. A journal that stops answering holds the crumbs that ask it before the first timeout, and then one crumb after each pause. | Run: tests |
| The journal in Azure Storage creates its table and container when the host starts, and records state, duration and the event of each run. It stores the inputs and outputs, whatever their size, unless this is turned off, and a crumb can be started again with the same input. An input whose upload is too slow, that is too large or that cannot become JSON does not cost the record | Run: tests, also on Azurite, and the silo and the web client of the Playground without Aspire. Not run on Azure itself |
| Each run of a crumb and of an event is counted once, with its outcome | Run: tests, the events with their dependencies mocked |
| Crumbs that call each other are one trace, with `AddActivityPropagation()` and `AddCrumbleTracing()` | Run: tests |
| Every crumb shape and the inputs that used to break the generator: each now works or gets a `CRUMB` diagnostic | Run: tests |
| The registry of the time, message and volume events that crumbs declare, and each event running its crumb with an input | Run: tests |
| Time events: a crumb starts at the first tick after its due time, in its time zone with daylight saving, once for each due time on a cluster of two silos. A slow crumb delays no other. What was due while the cluster was down is skipped | Run: tests, and in the Playground with three silos |
| The scheduler of the time events goes on when its silo is killed, and makes up for the tick that was lost | Run: the Playground. The lost tick also in tests |
| Messages in an Azure Storage queue run their crumbs on all silos and are then deleted, only the crumb that failed runs again, and a message that keeps failing ends in the poison queue. A silo that stops waits for its crumbs | Run: tests on Azurite, the Playground |
| New blobs in Azure Blob Storage start their crumbs once, also when all silos are stopped and started again, and what came in between starts too. A changed blob starts only a synchronised crumb. A sweep goes on at its page after the stop of a silo, and the crumbs of at most one page start twice | Run: tests on Azurite, the Playground with three silos, also when the silo of the grain is killed. Not run on Azure itself |
| A crumb reads, writes and lists blobs and JSON models through an injected `IVolumeClient`, and opens the blob that started it, also in a crumb that it calls under another context key. An `IVolumeClient<TContext>` has a volume and a folder of its own | Run: tests on Azurite, reading also in the Playground. How Azure itself changes names was run with reads only |
| The grains of the time and volume events activate on a silo, register their reminder and keep their state when they activate again | Run: tests |
| Crumbs and all three events without Orleans, on a second host that only the tests have: the context of a called crumb, the inputs and outputs, and how each event starts its crumb | Run: tests |
| The same crumbs on TickerQ in one process, without a change: each form of a call, the context, the order of synchronised crumbs, one trace for a chain, and a stop that waits for the crumbs. Inputs and outputs are copied without a loss, or the call fails. With a database for TickerQ too, where a job that it starts twice runs once, and a job of an earlier process never | Run: tests in real hosts, the Playground application |
| Time, message and volume events on TickerQ. A time event starts when it is due, and the position of a volume survives a restart | Run: tests, messages and volumes on Azurite, the Playground application. Not run on Azure itself |
| A project outside the repository using the NuGet packages | Run, for both hosts |
| `dotnet watch`: a crumb body applies by hot reload, a new crumb restarts cleanly | Run |
| Traces in the Playground: `GET /dev` and both crumbs of its chain are one trace in the Aspire dashboard | Run |
| Metrics in the Playground (`42.Crumble` meter) | Read |

## What does not work

### Editors

| Open point | Evidence |
|---|---|
| Visual Studio 2026 18.11 works, but a new crumb reaches the executor only after a save or a build. This is its default "Balanced" generator mode: saving any other file is enough | Run through automation |
| Rider's editor itself, including unsaved edits, has not been tried. Its engine on the command line gives the same errors and `CRUMB` diagnostics as a build, in 2026.2.4.1 and 2026.3.2 | Run through `jb inspectcode` |

### Runtime

| Problem | Evidence |
|---|---|
| Two crumbs with the same class and method name in different namespaces compile, but the silo does not start: `An entry with the key samerun is already present`. Orleans names a grain type after its class, without the namespace. A `[GrainType]` with the namespace on each generated grain would fix it, and would change the identity of every crumb grain | Run |
| A service as a crumb parameter, such as `IFlowClient`, is treated as the crumb's input, not injected, and fails with `CodecNotFoundException`. The build warns about it with `CRUMB0007`. The constructor is the place for it | Run |
| A started crumb lives in the memory of a silo until it runs. A crash loses it, and so does an orderly stop of the last silo. The journal state `Enqueued` is never written | Run (stop), Read (crash, journal) |
| A crumb that returns a task and blocks for a call waits forever, and so do a constructor and an output that is computed when it is read. Nothing reports it, see [architecture.md](architecture.md#waiting-for-a-call) | Run |
| `FuncMiddleware` runs its function and then the next one, so it cannot wrap an execution. Only the blank provider exists | Read |

### TickerQ

These are limits of the host, see [architecture.md](architecture.md#in-one-process-tickerq).

| Problem | Evidence |
|---|---|
| TickerQ 10.4.0 is the last version under an open-source license and gets no more updates. The other [hosts of one process](https://linear.app/424fun/project/crumble-7fc5ada376cc) in the plan (424-608 to 424-611) are a way out | Read, in the license of 10.5.0 and later |
| Two instances of an application each run every time event, sweep every volume, and run a synchronised crumb at the same time. Nothing reports it | Read |
| Two instances that share a database of TickerQ take jobs of each other, also during an update that overlaps. A call whose job was taken before its own process had started the job waits forever. A warning has the key and the id of the crumb | Run |
| Crumbs that wait or run are lost when the process crashes, also when TickerQ has a database | Run |
| A synchronised crumb that calls itself and does not await the call fails. On Orleans the call runs later | Run |
| Many called crumbs that block take all threads of the process: 500 at once took 90 seconds | Run |
| Jobs under a machine name that does not come back stay in the database of TickerQ | Read |

### Events

All three work, see [architecture.md](architecture.md#events), which also has their limits.

| Problem | Affects | Evidence |
|---|---|---|
| A crumb that takes longer than the response timeout of Orleans, 30 seconds by default, counts as failed although it goes on, and runs again | Message | Read |
| A message that a Base64 client cannot decode takes its whole poll with it, unless the application sets a handler on the client | Message | Run |
| Nothing tries a crumb again that a new blob has started, and a start that waits for its turn is lost when its silo crashes or the last silo stops. All starts of a volume wait on one silo | Volume | Read |
| A blob that is renamed into a volume, or undeleted, keeps its old time of creation and is not found. In an account with blob versioning a changed blob counts as new | Volume | Read, in the documentation of Azure |
| A silo that starts in the moment when the silo of the grain of a time or volume event stops can lose its call to that grain, and then it does not start. Its next start works | Time, Volume | Run, with the volume events |
| An event attribute written through an alias, such as `using Msg = _42.Crumble.MessageEventAttribute`, or on another part of a partial method than `[Crumb]`, registers no event, and nothing reports it. The `[Crumb]` attribute itself is checked, with `CRUMB0001` | All | Run |
| The CRON expression and the time zone of an event are checked only when the scheduler ticks. A wrong one is a warning in the log at each tick, not an error in the build | Time | Run |
| The grain of a time or volume event knows only the events of the silo it runs on. When the silos register different libraries, the events of the others start nothing, and nothing reports it. The same goes for a silo that references the package of an event and registers nothing. For messages, each silo polls the queues of its own crumbs. A volume that the silo of its grain does not know is a warning in the log | Time, Volume | Run, with the time events |

### Volume and journal

| Problem | Evidence |
|---|---|
| All volumes of an application are in one store, Azure Blob Storage | Read |
| A volume client in a singleton keeps the volume and the folder of the first crumb. The container refuses it only with scope validation. In a grain that is not a crumb nothing refuses it | Run |
| Nothing deletes old rows of the journal. Its blobs can have a lifecycle rule | Read |
| The journal stores all runs of a day in one partition, so a storage account records about 1,000 runs a second | Read, in the documentation of Azure |
| A run whose silo crashes stays in the state `Executing` | Read |

### Project and release

- The five packages of the Orleans path, the ones of the TickerQ path with its events, and `Volume.AzureStorageBlobs` can be packed, but nothing has been published, and no release has been made. `Journal`, `OpenTelemetry` and the events for Orleans are not packable yet.
- The docs say Crumble "natively integrates" with the 2S platform. There is no such code yet.
- The build has many StyleCop warnings in hand-written Crumble code.

## What needs to happen next

The order follows dependencies. Each milestone makes the next one testable. The work is tracked in the [crumble project in Linear](https://linear.app/424fun/project/crumble-7fc5ada376cc).

### 1. Solve the generator chain: done

See the [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md). What is left is to try both editors by hand.

### 2. Make the core correct

1. Propagate the context key and execution context through chained calls: done, see the [review](specs/reviews/2026-12-22%20Context%20key%20propagation.md).
2. Give `IFlowClient` one rule for grain keys, and register it in `AddCrumble()`: done, see the [review](specs/reviews/2026-12-23%20IFlowClient%20and%20the%20rule%20for%20grain%20keys.md).
3. Let crumb methods take injected services as parameters (the existing P2 `TODO`), or decide that they do not. The examples no longer do it.
4. Make the middleware chain a real wrapping pipeline, with a way to register middleware.
5. Await the journal and report its failures: done, see the [review](specs/reviews/2026-12-24%20One%20report%20for%20each%20crumb%20run.md).
6. Fix the telemetry counts and decide what to do with the unused call filters: done, in the same change. The filters are removed.

**Done when:** `Orchestrator` works end to end in the Playground, and the behaviour is covered by the cluster tests.

### 3. Make the events work, one at a time

Start with time, because it needs the least infrastructure, then message, then volume.

1. Register `IEventRegistry` and fix `EventRegistryOptions`: done, see the [review](specs/reviews/2026-12-24%20Trigger%20registry%20and%20grain%20state.md).
2. Fix persistent state injection and the keys of the polling grains, and add reminders to the Playground: done, see the same review.
3. **Time:** start the scheduler, run each occurrence at the first tick after its due time, start crumbs without waiting for them, and use the time zone API of Cronos: done, see the [review](specs/reviews/2026-12-25%20Time%20trigger%20on%20schedule.md).
4. **Message:** done, see the [review](specs/reviews/2026-12-25%20Message%20trigger.md). Each silo polls on its own now, without a grain and a reminder.
5. **Volume:** done, see the [review](specs/reviews/2026-12-26%20Volume%20trigger.md). Nothing is remembered for each blob: a sweep starts the crumbs of the blobs whose time of creation is in its span.
6. Show all three in the Playground: done, with Azurite from Aspire.

**Done when:** each event runs a crumb in the Playground and has an integration test (Testcontainers Azurite, as elsewhere in the repository).

### 4. Finish volume and journal

1. Implement a real volume client factory, and `GetModel` and `WriteModel` on `System.Text.Json`: done, see the [review](specs/reviews/2026-12-26%20Blob%20volume%20client.md).
2. Store inputs and outputs in the journal, with a size limit: done, see the [review](specs/reviews/2026-12-27%20Inputs%20and%20outputs%20in%20the%20journal.md). Everything is stored, and the development team is responsible for the data.
3. Create the journal table on startup: done, in the same change.

### 5. Release 1.0

1. Separate what is the same on each host from Orleans: done, see the [review](specs/reviews/2027-01-01%20Host-neutral%20abstractions.md). `Abstractions`, `Runtime.Core` and the source of the generator have nothing of Orleans, the unused `Events.*.Abstractions` projects are deleted, and [architecture.md](architecture.md#what-a-host-has-to-do) has the contract that each host keeps.
2. Make the remaining projects packable, and decide on the first published version.
3. Clear the build warnings.
4. Align the docs in `docs/42for.net/crumble/` with the code, and mark the 2S features as planned.
5. Use one name for what starts a crumb, *event*, in the code and in the docs: done, see the [review](specs/reviews/2026-12-27%20One%20name%20for%20events.md).

**Done when:** the getting started page works as written, including events, using the published NuGet packages.

### 6. After 1.0

1. **2S platform integration:** configure events from the platform without a redeploy.
2. **A second runtime (1.1):** TickerQ: done, see the [review](specs/reviews/2027-01-01%20TickerQ%20runtime.md).
3. **Azure Functions (1.1).** [What a host has to do](architecture.md#what-a-host-has-to-do) is the list for it.

## Open decisions

| Decision | Options | Note |
|---|---|---|
| Durable starts | Keep them in memory, or store them before the caller gets the id | Decides whether `StartCrumbAsync` can replace a queue, and whether each new blob is sure to run its crumb. The id and the journal state `Enqueued` are prepared for it |
| Multiple crumb parameters | Support, or keep rejecting with `CRUMB0003` | Today they are rejected |
| Static crumbs | Support, or keep rejecting with `CRUMB0003` | The old P1 `TODO` suggested support |
| Changes of a volume without polling | Keep the polling, or read the change feed or the logs of the storage | A sweep lists the whole volume, or the prefix of the filter. The change feed would cost less for very large ones, but comes minutes late and does not exist in Azurite or in accounts with a hierarchical namespace |
| 2S integration | Before or after 1.0 | The road map does not mention it, so this plan puts it after 1.0 |
