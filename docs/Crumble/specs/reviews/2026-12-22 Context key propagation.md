# Context key propagation

## Overview

This review covers [the plan](../2026-12-22%20Propagate%20the%20context%20key%20through%20chained%20crumb%20calls.md) for issue 424-188, delivered in one phase. The executor of a crumb now makes the context it prepares the running one in the asynchronous flow of the call, while it creates the crumb and while it runs the middleware and the crumb; the Orleans context provider gives that context; and an outgoing grain call filter sends the running context's flags and properties with each call a crumb makes. A chain keeps the context key, the flags and the properties of its first call, an injected volume client gets the context of its crumb, and chains under different keys stay apart. Ten new cluster tests cover this: on the code before the fix nine of them fail in every run, and the tenth, of changes made in an awaited method, failed on the new binding without the filter. All 19 tests of the project pass. The generator and every public signature are unchanged.

## What Was Done

### 1. Bind the prepared context to the running crumb

As planned.

- New `src/Crumble/Runtime.Orleans/src/Execution/RunningCrumbContext.cs`: an internal static class over one `AsyncLocal<ICrumbExecutionContext?>`, with `Current` and `Enter(context)`, which returns a `readonly struct Scope : IDisposable` that restores the context that was current before.
- `CrumbExecutor` keeps the context `PrepareExecutionContext` built (`_context`). `CreateCrumbInstance<T>()` enters it with `using` around `ActivatorUtilities.GetServiceOrCreateInstance`, and throws `InvalidOperationException` when `PrepareExecutionContext` was not called first. `ExecuteCrumbWithMiddlewares` enters `context.ExecutionContext` with `using` as its first statement, so the context is the running one for the whole asynchronous method and is left on every path.
- `Dispose` and `DisposeAsync` are unchanged.

A first version entered the context in `PrepareExecutionContext` and left it in `Dispose`, as the CodeRabbit plan proposed. It passed the same tests, but rested on a value set in a synchronous method staying in the grain's flow until the executor is disposed. The two `using` scopes need no such rule and do not depend on the order of calls in the generated grain, so the final version uses them.

### 2. Give out the running context from the Orleans provider

`OrleansCrumbExecutionContextProvider` has no field any more: `ContextKey` is the running crumb's key, and `GetExecutionContext()` the running context; outside a crumb a new context from `RequestContext` with the key `"default"` on each call.

As planned. A first implementation kept `"default"` outside a crumb, as before, with an internal constant for it; the plan was settled on `null` before it was committed. `null` says that no crumb runs, and a generated executor already takes it as `"default"` (`__contextProvider?.ContextKey ?? "default"`), so a client or a grain that is not a crumb still calls under `"default"`. No code in `src/Crumble` reads the key of the Orleans provider and expects a value. The constant is gone.

Its registration, its constructor and the transient `IVolumeClient` in `AddCrumble()` are unchanged; their comments in `EntryPoint.cs` say what they now give.

### 3. Send the running context's flags and properties with each call

As planned; the design research added this part to the plan before it was committed. Without it, a change of the flags made after an await in a method the crumb awaits was written to the `RequestContext` of that method's flow only, and lost when it returned. The test of 4.8 showed it: the next crumb saw `["before", "relayed"]` instead of `["after", "relayed"]`.

- New `src/Crumble/Runtime.Orleans/src/Execution/RunningCrumbContextCallFilter.cs`: an internal `IOutgoingGrainCallFilter`. Outside a running crumb it returns `context.Invoke()`; inside, an async method of its own calls `OrleansCrumbExecutionContext.WriteToRequestContext(running)` and awaits `context.Invoke()`, so what it writes goes with the call and does not stay in the crumb's flow.
- `OrleansCrumbExecutionContext` has the internal constants `FlagPrefix` and `PropertyPrefix`, which its change handlers now use too, and the internal static `WriteToRequestContext`, which removes every flag and property entry of the current `RequestContext` and writes those of the given context.
- `AddCrumble()` registers the filter with `TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, RunningCrumbContextCallFilter>())`, so calling `AddCrumble()` twice adds it once.

The change handlers of the context still write `RequestContext` as before; with the filter they are no longer needed for calls made by a running crumb, and they are kept for the code that uses a context outside one.

### 4. Prove it in the cluster

As planned, in `src/Crumble/Runtime.Orleans/testint`, with one type per file:

| File | Content |
|---|---|
| `ContextCrumbs.cs` | `Enter` → `Relay` → `Report` (synchronised), `Switch` (calls `Report` under another key) and `AskGrain` |
| `ContextReport.cs`, `ContextRequest.cs` | The serializable report of one crumb, and the input of `Enter` |
| `ContextProbeGrain.cs`, `ProbeReport.cs` | A grain that is not a crumb, placed on its caller's silo, that tells the key its provider gives and its silo |
| `ContextVolumeClient.cs`, `ContextVolumeClient{TVolumeContext}.cs`, `ContextVolumeClientFactory.cs` | A volume client that keeps the context it was created with, and its factory |
| `RecordingMiddlewaresProvider.cs` | A middleware that records, in an `AsyncLocal`, the context the runtime gives it |
| `Rendezvous.cs` | Holds calls until all parties of a meeting arrive, 15 seconds at most |
| `ContextPropagationTests.cs` | The ten tests of the plan, on a cluster of its own |
| `CrumbClusterFixture.cs` | Registers the volume factory and the middleware before `AddCrumble()` |

Notes:

- Test 2 first runs eight chains under other keys with the flag and property `stale`, so a context shared by the crumbs of a silo would carry them into the chain it checks.
- Test 7 checks the key before, inside and after the call to the plain grain: `["tenant-f", null, "tenant-f"]`. The grain has `[PreferLocalPlacement]` and a new `Guid` key in each run, and the test checks that it ran on the crumb's silo, so it shows in every run that an `AsyncLocal` set in a crumb does not reach a grain the crumb activates on its own silo, and that the call does not disturb the crumb's own context.
- Test 8 replaces the flag in an awaited method after `Task.Yield()`. It failed before the filter was added and passes with it.
- Test 10 reads the provider from a silo's services (`GetSiloServiceProvider()`), outside any crumb.
- `ContextPropagationTests` has its own `IClassFixture`, so its cluster runs beside the one of `CrumbExecutionTests`. The project's tests take about 3 to 6 seconds.
- On the code before the fix (the runtime of `365e8003d` with the new tests, in a copy outside the worktree), nine of the ten tests failed in each of six runs of the class: the keys were `"default"`, flags of other tests showed up in the first crumb, three crumbs had two execution ids (one shared context per silo), the plain grain and the provider outside a crumb gave `"default"`, and the overlapping chains broke on the shared context. Test 2 also failed in three runs on its own. Test 8 passes there in most runs: the old context was one object per silo, so a change made in any flow was in it.

### 5. Documentation

As planned.

- `docs/Crumble/concept.md`: the warning is replaced by how the first call chooses the key and how the key, flags and properties travel, with a link to the limits and a new warning that `IFlowClient` does not follow the key yet (424-193).
- `docs/Crumble/architecture.md`: "Context propagation" describes the running context, the provider outside a crumb, the key as the grain key, the filter and the flags and properties in `RequestContext`, grains that are not crumbs, the flow client, a synchronised crumb that calls itself under its own key, the activations of a `[StatelessWorker]` under one key, started tasks, thread safety and suppressed flows. The sequence diagram shows when the context is the running one, "Dependency injection" names the filter, and "Loosely coupled calls" says that the flow client leaves the key behind.
- `docs/Crumble/planning.md`: a new row in "What works", the row about the context key removed from "What does not work", the flow client's row extended, and item 1 of milestone 2 marked done.

### 6. Out of scope

Unchanged from the plan: the flow client's grain key (424-193), flags and properties sent by a caller outside a crumb, the key in `RequestContext`, the thread safety of the context, and the blob volume client (424-197).

## Code review

Two rounds of review agents went over the diff, each finding checked by an agent that tried to refute it.

The first round, by runtime semantics, tests and documentation:

- **Test 2 did not fail on the old code every time** (confirmed). It passed in six of nine runs against the runtime before the fix, whenever the shared context of the silo was still clean. Fixed: it leaves another flag and property on both silos first; it then failed in every run against the old runtime.
- **The grain of test 7 was placed at random** (plausible). Only a grain on the crumb's own silo can show that the crumb's flow does not reach it. Fixed: `[PreferLocalPlacement]`, a new key per run and a check of the silo.
- **architecture.md described the `[StatelessWorker]` limit as a limit of nesting depth** (confirmed). The `Environment.ProcessorCount` activations per key and silo are shared by every call of the crumb under that key, so calls that wait for calls of the same crumb and key time out once they fill them, even one level deep. A probe in a test cluster showed it: 12 concurrent calls one level deep under one key passed and 24 timed out on 24 cores. Rewritten. The spec's shorter wording stays as written.
- The agent of runtime semantics found nothing.

The second round, after the fixes, by the other consumers in the repository (Playground, actions, journal, triggers, the client side: none reads the provider's key and expects a value), the filter against Orleans internals, and the hardened tests and docs (with the tests also run as if on one and two cores), found nothing.

## Review of the pull request

CodeRabbit reviewed PR #272 without comments. A review by Grok approved it, with four nits, each checked against the code and against Orleans 10.4.2 decompiled:

1. **Each call of a running crumb rewrote all its entries of the request context.** Valid: `RequestContext.Set` and `Remove` each copy the whole dictionary of entries, and `WriteToRequestContext` removed and set every flag and property on every call. It now removes only the entries the context no longer has and sets only those that are missing or hold another object (`ReferenceEquals`, so a value that is equal but another object is still written), so an unchanged context costs no write. The filter still runs for calls to grains that are not crumbs, as the review noticed: such a grain passes flags and properties on, which the documentation promises.
2. **`FromRequestContext` matched the prefixes by fixed lengths.** Valid: it uses the constants now, and a flag or a property with an empty name, which was written but skipped on reading, travels like any other. The old LINQ chain's nullability warnings are gone with it.
3. **The tests did not cover a property changed in an awaited method, nor the executor's guard.** Valid: the cluster test changes the property too (without the filter, the next crumb saw `tenant=before`), and the new unit test project `src/Crumble/Runtime.Orleans/test` (`42.Crumble.Runtime.Orleans.UnitTests`, in the solution, `InternalsVisibleTo` from the runtime) covers the guard, the writing and reading of the request context, the call filter (with a strict `Moq` mock of `IOutgoingGrainCallContext`: the call gets the running context, the crumb's flow keeps what it had), and the scopes of `RunningCrumbContext`. Against the code before these changes, the test of an unchanged context and the test of empty names fail, and the other ten pass.
4. **Disposing a `Scope` twice, or a `default` one, overwrites the running context.** True, and not changed: the two uses are `using var` in `CrumbExecutor`, and a check of what is running would leave a stale context behind a scope that was never disposed. The summary of `Scope` now says it is disposed once, in the flow that entered it.

## Verification

| Check | Result |
|---|---|
| `dotnet test --project src/Crumble/Runtime.Orleans/testint/Runtime.Orleans.IntegrationTests.csproj` | 19 passed, three runs in a row after the last change, and again after the review of the pull request |
| `dotnet test --project src/Crumble/Runtime.Orleans/test/Runtime.Orleans.UnitTests.csproj` | 12 passed |
| The ten new tests on the code before the fix | 9 failed in each of 6 runs; test 8 passed in 5 of them |
| Test 8 without the call filter | failed (`["before", "relayed"]`) |
| `dotnet test --project src/Crumble/SourceGenerator.Orleans/test/SourceGenerator.Orleans.UnitTests.csproj` | 136 passed |
| Build warnings in the changed and new files | None new; the warnings left in `CrumbExecutor.cs` and `OrleansCrumbExecutionContext.cs` were there before |
