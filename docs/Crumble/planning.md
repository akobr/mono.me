# Crumble: current state and next steps

State as of 2026-11-04. The public road map in [`docs/42for.net/crumble/road-map.md`](../42for.net/crumble/road-map.md) has two steps: polish Orleans for 1.0, then add Azure Functions and TickerQ in 1.1.

## Summary

The core works: a crumb runs on Orleans through its generated executor, including crumb-to-crumb chains, inside the execution pipeline. Crumbs, their grains and your own Orleans types now live in one project, because the source generator problem is solved ([source-generator-issue.md](source-generator-issue.md), with its [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md)). The generator, the runtime path and the packages have tests.

Much of what surrounds that core is written but has never run. Triggers cannot start, the journal is not wired up, and the published documentation describes more than the code does. It calls Crumble 60% done, which looks about right for the amount of code, but optimistic for what works.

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
| Crumbs across the two silos of a test cluster, with a model of the same project | Run: tests |
| A synchronised crumb handles one call at a time | Run: tests |
| `IFlowClient` by crumb key and by delegate, when constructed by hand | Run: tests |
| Every crumb shape and the inputs that used to break the generator: each now works or gets a `CRUMB` diagnostic | Run: tests |
| A project outside the repository using the NuGet packages | Run |
| `dotnet watch`: a crumb body applies by hot reload, a new crumb restarts cleanly | Run |
| OpenTelemetry wiring in the Playground (`42.Crumble` meter and source) | Read |

## What does not work

### Editors

| Open point | Evidence |
|---|---|
| Visual Studio 2026 18.11 works, but a new crumb reaches the executor only after a save or a build, not while the file is unsaved. This is most likely its default "Balanced" generator mode, which has not been confirmed by switching it | Run through automation |
| Rider's editor itself, including unsaved edits, has not been tried. Its engine on the command line gives the same errors and `CRUMB` diagnostics as a build, in 2026.2.4.1 and 2026.3.2 | Run through `jb inspectcode` |

### Runtime

| Problem | Evidence |
|---|---|
| Two crumbs with the same class and method name in different namespaces compile, but the silo does not start: `An entry with the key samerun is already present`. Orleans names a grain type after its class, without the namespace. A `[GrainType]` with the namespace on each generated grain would fix it, and would change the identity of every crumb grain | Run |
| `AddCrumble()` does not register `IFlowClient` or `IActionRegistry` | Run |
| `IFlowClient` as a crumb parameter is treated as the crumb's input, not injected, and fails with `CodecNotFoundException`. This is how the Playground's `Orchestrator.Orchestrate` uses it, and the build now warns about it with `CRUMB0007` | Run |
| The context key does not propagate. `OrleansCrumbExecutionContextProvider` is a singleton that captures one context at creation, and `PrepareExecutionContext` updates a different instance. Chained calls and volume clients always see `"default"` | Run for a chained call, read for volume clients |
| `IFlowClient` uses the crumb key as the grain key, while executors use the context key, so the two reach different activations | Read |
| `StartCrumb` returns a new GUID unrelated to the execution id, and does not observe the call | Read |
| `FuncMiddleware` runs its function and then the next one, so it cannot wrap an execution. Only the blank provider exists | Read |
| `DefaultCrumbTracer` does not await the journal calls, so `try/catch` cannot see failures, and "end" can overtake "begin" | Read |
| `crumble.crumbs` is incremented twice per execution, the second time with a `component` tag | Read |
| The `Telemetry*GrainCallFilter` classes extract a parent context and do not use it | Read |

### Triggers

None of the three has ever run. The Playground references none of them.

| Problem | Affects | Evidence |
|---|---|---|
| `ActionRegistryOptions.RegisterAction` throws `KeyNotFoundException` on its first call (`Actions[type] ??= new()` reads a missing key). Nothing hits this yet, because no registry is registered | All | Run |
| Grains take `IPersistentState<T>` without a `[PersistentState]` attribute, so activation should fail | All | Read |
| No code starts the message or volume startup grains, and neither has an `AddXxx()` method | Message, Volume | Read |
| The grain key is parsed from `GrainId.ToString()`, which is `type/key`, at a fixed index. The constructor would throw | Message, Volume | Read |
| Registered with input type `MessageModel`, looked up as `QueueMessage`, so no receiver is ever found | Message | Read |
| `Task.WhenAny` plus no await: failures are lost, and the message is deleted per receiver rather than once | Message | Read |
| `[VolumeAction]` with no `PathFilter` causes a `NullReferenceException` | Volume | Read |
| Nothing records which blobs were handled, so each poll triggers every matching blob again | Volume | Read |
| Occurrences run in a batch at each 10-minute tick, so a job can start up to 10 minutes late | Time | Read |
| The scheduler waits for all crumbs to finish, noted as a P1 `TODO` | Time | Read |
| A trigger attribute written through an alias, such as `using Msg = _42.Crumble.MessageActionAttribute`, registers no trigger, and nothing reports it. The `[Crumb]` attribute itself is checked, with `CRUMB0001` | All | Run |
| Time zones use `BaseUtcOffset`, which ignores daylight saving. Cronos has an overload that takes a `TimeZoneInfo` | Time | Read |

### Volume and journal

| Problem | Evidence |
|---|---|
| No real `IVolumeClientFactory` exists, only the null one | Read |
| `BlobVolumeClient.GetModel` and `WriteModel` throw `NotImplementedException` | Read |
| The journal stores state and duration, but not the inputs and outputs that the documentation promises | Read |
| The journal does not create its table | Read |

### Project and release

- The five packages of the Orleans path can be packed, but nothing has been published, and no release has been made. `Journal`, `OpenTelemetry`, `Volume.AzureStorageBlobs` and the triggers are not packable yet.
- Only the generator and the runtime path have tests. Triggers, volume and journal have none.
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

1. Propagate the context key and execution context through chained calls.
2. Give `IFlowClient` one rule for grain keys, and register it in `AddCrumble()`.
3. Let crumb methods take injected services as parameters, or remove this from the examples (the existing P2 `TODO`).
4. Make the middleware chain a real wrapping pipeline, with a way to register middleware.
5. Await the journal and report its failures.
6. Fix the telemetry counts and decide what to do with the unused call filters.

**Done when:** `Orchestrator` works end to end in the Playground, and the behaviour is covered by the cluster tests.

### 3. Make the triggers work, one at a time

Start with time, because it needs the least infrastructure, then message, then volume.

1. Register `IActionRegistry` and fix `ActionRegistryOptions`.
2. Fix persistent state injection, and add reminder and grain storage to the Playground.
3. **Time:** schedule each occurrence near its due time, trigger without waiting, and use the time zone API of Cronos.
4. **Message:** add `AddMessageActions()` and a startup task, align the input type, fix key parsing, and define delete and retry behaviour for several receivers.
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
| Delegate overloads on `IFlowClient` | Keep, or remove | They rely on reflection, which conflicts with the no-reflection promise. Keys and executors cover the same need |
| Multiple crumb parameters | Support, or keep rejecting with `CRUMB0003` | Today they are rejected |
| Static crumbs | Support, or keep rejecting with `CRUMB0003` | The old P1 `TODO` suggested support |
| Volume tracking | Marker per entity, moved entities, or a change feed | Decides whether volumes can scale to large numbers of entities, as the docs claim |
| 2S integration | Before or after 1.0 | The road map does not mention it, so this plan puts it after 1.0 |
