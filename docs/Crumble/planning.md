# Crumble: current state and next steps

State as of 2026-12-25. The public road map in [`docs/42for.net/crumble/road-map.md`](../42for.net/crumble/road-map.md) has two steps: polish Orleans for 1.0, then add Azure Functions and TickerQ in 1.1.

## Summary

The core works: a crumb runs on Orleans through its generated executor, including crumb-to-crumb chains, inside the execution pipeline. Crumbs, their grains and your own Orleans types now live in one project, because the source generator problem is solved ([source-generator-issue.md](source-generator-issue.md), with its [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md)). The generator, the runtime path, the journal's records and the packages have tests.

The time trigger runs crumbs on their schedule, and the message trigger runs them for the messages of a queue, both in tests and in the Playground.

Much of what else surrounds that core is written but has never run. Nothing starts the volume trigger, the journal needs a table that nothing creates, and the published documentation describes more than the code does. It calls Crumble 60% done, which looks about right for the amount of code, but optimistic for what works.

**The next thing to do is make the core correct** (milestone 2 below), because triggers and the journal depend on it.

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
| `StartCrumbAsync` returns the id of the execution, a failure is logged under it, and starts that wait longer than the response timeout still run | Run: tests |
| The journal gets the beginning of each run before its end, and its failure is logged and does not fail the crumb. A journal that stops answering holds the crumbs that ask it before the first timeout, and then one crumb after each pause. The Azure Tables provider saves both records, once its table exists | Run: tests, the provider on Azurite |
| Each run of a crumb and of a trigger is counted once, with its outcome | Run: tests, the triggers with their dependencies mocked |
| Crumbs that call each other are one trace, with `AddActivityPropagation()` and `AddCrumbleTracing()` | Run: tests |
| Every crumb shape and the inputs that used to break the generator: each now works or gets a `CRUMB` diagnostic | Run: tests |
| The registry of the time, message and volume triggers that crumbs declare, and each trigger running its crumb with an input | Run: tests |
| The time trigger: a crumb starts at the first tick after its due time, in its time zone with daylight saving, once for each due time on a cluster of two silos. A slow crumb delays no other. What was due while the cluster was down is skipped | Run: tests, and in the Playground with three silos |
| The time trigger goes on when the silo of its scheduler is killed, and makes up for the tick that was lost | Run: the Playground. The lost tick also in tests |
| Messages in an Azure Storage queue run their crumbs on all silos and are then deleted, only the crumb that failed runs again, and a message that keeps failing ends in the poison queue. A silo that stops waits for its crumbs | Run: tests on Azurite, the Playground |
| The grains of the time and volume triggers activate on a silo, register their reminder and keep their state when they activate again | Run: tests |
| A project outside the repository using the NuGet packages | Run |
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
| `FuncMiddleware` runs its function and then the next one, so it cannot wrap an execution. Only the blank provider exists | Read |

### Triggers

The time and message triggers work, see [architecture.md](architecture.md#triggers). For volumes the registry has the declared triggers, and the grains activate, register their reminder and can keep their state. But nothing in an application starts them, and the Playground does not reference their project.

| Problem | Affects | Evidence |
|---|---|---|
| A reminder with a due time of zero ticks first after one whole period, so the first tick comes 10 minutes after the start | Volume | Run |
| No code starts the volume startup grain, and there is no `AddVolumeActions()` | Volume | Read |
| A crumb that takes longer than the response timeout of Orleans, 30 seconds by default, counts as failed although it goes on, and runs again | Message | Read |
| A message that a Base64 client cannot decode takes its whole poll with it, unless the application sets a handler on the client | Message | Run |
| `[VolumeAction]` with no `PathFilter` causes a `NullReferenceException` | Volume | Read |
| Nothing records which blobs were handled, so each poll triggers every matching blob again | Volume | Read |
| `crumble.actions` has the blob path as a tag, so each blob is a time series of its own | Volume | Read |
| A trigger attribute written through an alias, such as `using Msg = _42.Crumble.MessageActionAttribute`, registers no trigger, and nothing reports it. The `[Crumb]` attribute itself is checked, with `CRUMB0001` | All | Run |
| The CRON expression and the time zone of a trigger are checked only when the scheduler ticks. A wrong one is a warning in the log at each tick, not an error in the build | Time | Run |
| A trigger grain knows only the triggers of the silo it runs on. When the silos register different libraries, the triggers of the others do not run, and nothing reports it. The same goes for a silo that references the package of a trigger and registers nothing. For messages, each silo polls the queues of its own crumbs | Time, Volume | Run, with the time trigger |

### Volume and journal

| Problem | Evidence |
|---|---|
| No real `IVolumeClientFactory` exists, only the null one | Read |
| `BlobVolumeClient.GetModel` and `WriteModel` throw `NotImplementedException` | Read |
| The journal stores state and duration, but not the inputs and outputs that the documentation promises | Read |
| The journal does not create its table. Without the table, each crumb logs an error and nothing is recorded | Run |

### Project and release

- The five packages of the Orleans path can be packed, but nothing has been published, and no release has been made. `Journal`, `OpenTelemetry`, `Volume.AzureStorageBlobs` and the triggers are not packable yet.
- The volume trigger is tested for its registry, for the activation, reminder and state of its grains, and for what it counts, with its dependencies mocked. Nothing tests when it fires, or the volume clients.
- `Actions.Time.Abstractions`, `Actions.Message.Abstractions` and `Actions.Volume.Abstractions` are unused duplicates.
- The docs use `[TimeEvent]`, `[MessageEvent]` and `[VolumeEvent]`, while the code has `[TimeAction]`, `[MessageAction]` and `[VolumeAction]`. The docs' time example takes `DateTimeOffset`, but the generator passes `DateTime`.
- The docs say Crumble "natively integrates" with the 2S platform. There is no such code yet.
- `deployment.md` lists TickerQ and Azure Functions packages that do not exist, without saying so.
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

### 3. Make the triggers work, one at a time

Start with time, because it needs the least infrastructure, then message, then volume.

1. Register `IActionRegistry` and fix `ActionRegistryOptions`: done, see the [review](specs/reviews/2026-12-24%20Trigger%20registry%20and%20grain%20state.md).
2. Fix persistent state injection and the keys of the polling grains, and add reminders to the Playground: done, see the same review.
3. **Time:** start the scheduler, run each occurrence at the first tick after its due time, start crumbs without waiting for them, and use the time zone API of Cronos: done, see the [review](specs/reviews/2026-12-25%20Time%20trigger%20on%20schedule.md).
4. **Message:** done, see the [review](specs/reviews/2026-12-25%20Message%20trigger.md). Each silo polls on its own now, without a grain and a reminder.
5. **Volume:** add `AddVolumeActions()` and a startup task, and decide how handled entities are tracked. This is a design question, not only a fix.
6. Show all three in the Playground: done for time and messages, with Azurite from Aspire.

**Done when:** each trigger runs a crumb in the Playground and has an integration test (Testcontainers Azurite, as elsewhere in the repository).

### 4. Finish volume and journal

1. Implement a real volume client factory, and `GetModel` and `WriteModel` on `System.Text.Json`.
2. Store inputs and outputs in the journal, with a size limit and a verbosity setting. Consider where sensitive data must be left out.
3. Create the journal table on startup.

### 5. Release 1.0

1. Move host-neutral parts out of `Runtime.Orleans` (see "Where the host leaks today" in [architecture.md](architecture.md)), move the triggers behind contracts, and decide what happens to the unused `Actions.*.Abstractions` projects. The road map asks for all abstractions in 1.0.
2. Make the remaining projects packable, and decide on the first published version.
3. Clear the build warnings.
4. Align the docs in `docs/42for.net/crumble/` with the code, and mark the Azure Functions, TickerQ and 2S features as planned.

**Done when:** the getting started page works as written, including triggers, using the published NuGet packages.

### 6. After 1.0

1. **2S platform integration:** configure triggers from the platform without a redeploy.
2. **A second runtime (1.1):** TickerQ is the smaller step.
3. **Azure Functions (1.1).**

## Open decisions

| Decision | Options | Note |
|---|---|---|
| Naming | "Event" (docs) or "Action" (code) | Cheapest to change before 1.0. `Event` is what readers have seen so far, and `Action` is what the code uses |
| Durable starts | Keep them in memory, or store them before the caller gets the id | Decides whether `StartCrumbAsync` can replace a queue. The id and the journal state `Enqueued` are prepared for it |
| Multiple crumb parameters | Support, or keep rejecting with `CRUMB0003` | Today they are rejected |
| Static crumbs | Support, or keep rejecting with `CRUMB0003` | The old P1 `TODO` suggested support |
| Volume tracking | Marker per entity, moved entities, or a change feed | Decides whether volumes can scale to large numbers of entities, as the docs claim |
| 2S integration | Before or after 1.0 | The road map does not mention it, so this plan puts it after 1.0 |
