# Crumble: current state and next steps

State as of 2026-12-24. The public road map in [`docs/42for.net/crumble/road-map.md`](../42for.net/crumble/road-map.md) has two steps: polish Orleans for 1.0, then add Azure Functions and TickerQ in 1.1.

## Summary

The core works: a crumb runs on Orleans through its generated executor, including crumb-to-crumb chains, inside the execution pipeline. Crumbs, their grains and your own Orleans types now live in one project, because the source generator problem is solved ([source-generator-issue.md](source-generator-issue.md), with its [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md)). The generator, the runtime path, the journal's records and the packages have tests.

Much of what surrounds that core is written but has never run. Nothing starts the triggers, the journal needs a table that nothing creates, and the published documentation describes more than the code does. It calls Crumble 60% done, which looks about right for the amount of code, but optimistic for what works.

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
| The grains of the three triggers activate on a silo, register their reminder and keep their state when they activate again | Run: tests |
| Reminders and trigger state in the Playground's Redis: after the silo of the scheduler was killed, another silo ran the next tick with the kept state | Run, with the time trigger added by hand |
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

The registry has the declared triggers, and the grains activate, register their reminder and can keep their state. But nothing in an application starts them, and the message grains do not find the declared triggers yet. The Playground references none of the three projects.

| Problem | Affects | Evidence |
|---|---|---|
| `AddTimeActions()` puts its startup task only into the service container, where Orleans does not look for it. It needs `AddStartupTask` of the silo builder, so the scheduler never starts | Time | Run |
| A reminder with a due time of zero ticks first after one whole period, so the first tick comes 10 minutes after the start for time and volumes, and 15 minutes after it for messages | All | Run |
| No code starts the message or volume startup grains, and neither has an `AddXxx()` method | Message, Volume | Read |
| Registered with input type `MessageModel`, looked up as `QueueMessage`, so no receiver is ever found | Message | Read |
| A queue that stays empty is no longer polled. Once the interval has grown to its maximum, the next reminder that finds no message removes itself, with the warning that there is no receiver. The interval is kept, so after a restart the first empty poll can be enough | Message | Run |
| A message does not reset the kept interval, so the next empty poll goes on from the old one | Message | Read |
| When the timer of a queue reaches the maximum interval, it is disposed but not forgotten. Until the grain activates again, only the reminder polls the queue, also when messages come | Message | Run |
| `Task.WhenAny` plus no await: failures are lost, and the message is deleted per receiver rather than once | Message | Read |
| `[VolumeAction]` with no `PathFilter` causes a `NullReferenceException` | Volume | Read |
| Nothing records which blobs were handled, so each poll triggers every matching blob again | Volume | Read |
| Occurrences run in a batch at each 10-minute tick, so a job can start up to 10 minutes late | Time | Read |
| The scheduler waits for all crumbs to finish, noted as a P1 `TODO` | Time | Read |
| `crumble.actions` has the message id or the blob path as a tag, so each message and each blob is a time series of its own | Message, Volume | Read |
| A trigger attribute written through an alias, such as `using Msg = _42.Crumble.MessageActionAttribute`, registers no trigger, and nothing reports it. The `[Crumb]` attribute itself is checked, with `CRUMB0001` | All | Run |
| Time zones use `BaseUtcOffset`, which ignores daylight saving. Cronos has an overload that takes a `TimeZoneInfo` | Time | Read |

### Volume and journal

| Problem | Evidence |
|---|---|
| No real `IVolumeClientFactory` exists, only the null one | Read |
| `BlobVolumeClient.GetModel` and `WriteModel` throw `NotImplementedException` | Read |
| The journal stores state and duration, but not the inputs and outputs that the documentation promises | Read |
| The journal does not create its table. Without the table, each crumb logs an error and nothing is recorded | Run |

### Project and release

- The five packages of the Orleans path can be packed, but nothing has been published, and no release has been made. `Journal`, `OpenTelemetry`, `Volume.AzureStorageBlobs` and the triggers are not packable yet.
- The triggers are tested for their registry, for the activation, reminder and state of their grains, and for what they count, with their dependencies mocked. Nothing tests when a trigger fires, the retries of a message and its poison queue, or the volume clients.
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
3. **Time:** start the scheduler, schedule each occurrence near its due time, trigger without waiting, and use the time zone API of Cronos.
4. **Message:** add `AddMessageActions()` and a startup task, align the input type, keep polling an empty queue, and define delete and retry behaviour for several receivers.
5. **Volume:** add `AddVolumeActions()` and a startup task, and decide how handled entities are tracked. This is a design question, not only a fix.
6. Show all three in the Playground. Aspire can provide Azurite for the storage emulator.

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
| Missed occurrences | Run all of them, only the last one, or none | The scheduler remembers its last tick and runs every occurrence since then. After a day without a silo, a crumb of every 5 minutes runs 288 times in a row |
| Volume tracking | Marker per entity, moved entities, or a change feed | Decides whether volumes can scale to large numbers of entities, as the docs claim |
| 2S integration | Before or after 1.0 | The road map does not mention it, so this plan puts it after 1.0 |
