# Propagate the context key through chained crumb calls

Issue [424-188](https://linear.app/424fun/issue/424-188/propagate-the-context-key-through-chained-crumb-calls), road map 1.0: "polish solution for Orleans". It blocks 424-193 (one rule for the grain keys of `IFlowClient`) and 424-197 (the blob volume client).

## Problem

A crumb called under a context key should keep that key when it calls other crumbs, so that the work of one tenant or project stays apart from the rest. It does not:

- A crumb called under `tenant-a` calls the next crumb under `"default"`.
- The flags and properties a crumb reads through `ICrumbExecutionContextProvider` are not its own: they belong to whichever crumb first resolved the provider on that silo, and they collect the changes of every crumb since.
- A volume client injected into a crumb is created for that same shared context, with the key `"default"`.

[concept.md](../concept.md) warns not to rely on the key to separate tenants until this is fixed.

## Current State

From the code at `365e8003d` and from a run of new cluster tests against it (see 4).

- `src/Crumble/Runtime.Orleans/src/EntryPoint.cs:23` registers `OrleansCrumbExecutionContextProvider` as a singleton.
- `src/Crumble/Runtime.Orleans/src/Execution/OrleansCrumbExecutionContextProvider.cs:5` creates one `OrleansCrumbExecutionContext` from the Orleans `RequestContext` when the provider is created, and gives it out forever. Its `ContextKey` is the field initializer `"default"`.
- `src/Crumble/Runtime.Orleans/src/Execution/CrumbExecutor.cs:22-30`, `PrepareExecutionContext`, builds another context from `RequestContext`, sets its `ContextKey` to the grain's string key and returns it. The generated grain passes it to the middleware, the tracer and the journal through `CrumbInnerExecutionContext.ExecutionContext`. Nothing else ever sees it.
- The generated grain (`CrumbFileEmitter.WriteGrain`) calls, in this order: `CreateExecutor()` (a DI scope), `PrepareExecutionContext(this)`, `CreateCrumbInstance<T>()`, `ExecuteCrumbWithMiddlewares(...)`, and disposes the executor with `await using`.
- A generated executor (`CrumbFileEmitter.WriteExecutor`, `CrumbAssemblyEmitter.EmitExecutorParts`) is a transient service with the constructor `(IGrainFactory, ICrumbExecutionContextProvider?)`. A call is `GetGrain<T>(__contextProvider?.ContextKey ?? "default").ExecuteCrumb(...)`. Inside a crumb, the injected provider is the singleton, so the key is always `"default"`.
- `EntryPoint.cs:33-39` registers a transient `IVolumeClient` made by `IVolumeClientFactory.CreateClient(provider.GetExecutionContext())`, which is the singleton's context.
- Flags and properties live in `RequestContext` under `#Crumble.Flag.<name>` and `#Crumble.Prop.<name>`. `OrleansCrumbExecutionContext` reads them in `FromRequestContext()` and writes each change back through the events of `ObservableHashSet` and `ObservableDictionary`. Orleans copies `RequestContext` into every grain call, so this transport works once a crumb changes its own context. Because every crumb changes the one shared object, it is not thread-safe either: chains that run at the same time fail.
- The context key is not in `RequestContext`. The grain key is the context key: the grain identity carries it.
- `OrleansFlowClient` uses the crumb key as the grain key. That is 424-193.

## Proposed Changes

The design comes from a reading of Orleans 10.4.2 (decompiled, with small probes) and two competing designs, one minimal and one sceptical. What Orleans does that the design rests on:

- An `AsyncLocal` never crosses a grain call: Orleans starts each grain call in a flow of its own (`ExecutionContext.SuppressFlow` when it creates an activation's work).
- `RequestContext` is copied into every outgoing message when the message is created, and read by the callee before the grain method runs. What the callee changes never flows back.
- An outgoing grain call filter runs in the flow of the caller, before the message is created.
- A `[StatelessWorker]` has at most `Environment.ProcessorCount` activations per silo and grain id, each of them not reentrant.

### 1. Bind the prepared context to the running crumb

New internal type `RunningCrumbContext` in `src/Crumble/Runtime.Orleans/src/Execution/`:

```csharp
internal static class RunningCrumbContext
{
    private static readonly AsyncLocal<ICrumbExecutionContext?> Context = new();

    public static ICrumbExecutionContext? Current => Context.Value;

    // makes the context the running one until the scope is disposed, then restores the one before
    public static Scope Enter(ICrumbExecutionContext context);

    internal readonly struct Scope : IDisposable;
}
```

- The value follows the crumb across its awaits and into the tasks it starts. Each grain call runs in a flow of its own, so crumbs that run at the same time, even in one activation, never see each other's context.
- `CrumbExecutor` enters the context in two places, each with `using`, so the context is left on every path:
  - `CreateCrumbInstance<T>()`, which is synchronous: the crumb's constructor and everything DI creates for it (the generated executors, the `IVolumeClient`) see the crumb's context. It needs the context from `PrepareExecutionContext`, which the executor now keeps; without it, it throws `InvalidOperationException`.
  - `ExecuteCrumbWithMiddlewares`, for the whole asynchronous method: the middleware, the crumb and everything they await.
- `PrepareExecutionContext` builds the context as today and only remembers it. Entering it there would rely on a value set in a synchronous method staying in the grain's flow until `Dispose`; the two scopes above do not rely on the call order of the generated grain.
- The binding stays internal to `Runtime.Orleans`. No public interface, constructor or generated contract changes, and the generator does not change.

### 2. Give out the running context from the Orleans provider

`OrleansCrumbExecutionContextProvider` keeps its name, its public constructor and its singleton registration, and loses its field:

| Member | Inside a running crumb | Outside a running crumb |
|---|---|---|
| `ContextKey` | the key of the running crumb | `null` |
| `GetExecutionContext()` | the context `PrepareExecutionContext` built | a new context from the current `RequestContext`, key `"default"`, on each call |

`null` outside says that no crumb runs; a generated executor already takes it as `"default"` (`__contextProvider?.ContextKey ?? "default"`), so a client or a grain that is not a crumb still calls under `"default"`.

Consequences, with no further change:

- A generated executor injected into a crumb reads the running crumb's key, so the next crumb runs under the same key. An executor constructed with an explicit provider, such as `CrumbExecutionContextProvider.FromContextKey("b")`, still uses that provider: a crumb can call under another key on purpose.
- The transient `IVolumeClient` is resolved while the crumb instance is created, so its factory gets the crumb's own context: the same object the middleware, the tracer and the journal get.
- A crumb that injects the provider reads and changes its own flags and properties.

### 3. Send the running context's flags and properties with each call

A context writes each change to `RequestContext` in the flow that makes the change. A change made after an await in a method the crumb awaits is lost when that method returns, because an async method's changes of `AsyncLocal` values never flow back to its caller. So the next crumb would see the flags the crumb's own flow wrote, not the ones its context has.

New internal `RunningCrumbContextCallFilter : IOutgoingGrainCallFilter`, registered by `AddCrumble()` with `TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, RunningCrumbContextCallFilter>())`:

- Outside a running crumb it only calls `context.Invoke()`.
- Inside, an async method of its own replaces every `#Crumble.Flag.` and `#Crumble.Prop.` entry of `RequestContext` with the flags and properties of the running context (new `OrleansCrumbExecutionContext.WriteToRequestContext`), then awaits `context.Invoke()`. What it writes goes with the call and does not stay in the crumb's flow.

The rule becomes: the next crumb starts with the flags and properties its caller's context has when the call is made. The prefixes become internal constants of `OrleansCrumbExecutionContext`.

### 4. Prove it in the cluster

New tests in `src/Crumble/Runtime.Orleans/testint`, on the existing two-silo `CrumbClusterFixture`, with xUnit v3 and Shouldly and no new dependency:

- `ContextCrumbs`: a chain `Enter` (adds a flag and a property, can wait at a meeting, can replace its flag in an awaited method) → `Relay` (adds a flag) → `Report` (a synchronised crumb, so it can be placed on the other silo). Each returns a `ContextReport` of what it saw: the context's key, the provider's key, the execution id, the flags, the properties, whether the provider's context is the object the middleware got, and whether the injected volume client was created with that object. `Switch` calls `Report` under another key with an executor of its own; `AskGrain` calls a grain that is not a crumb.
- The fixture registers, before `AddCrumble()`, a test `IVolumeClientFactory` whose client keeps the context it was created with, and a test `IMiddlewaresProvider` that records the context it gets in an `AsyncLocal`.
- `Rendezvous` holds calls until all parties of a meeting have arrived, with a timeout of 15 seconds. The silos run in the test process, so they share it. Each party is a first crumb under a different key, so each is its own activation and the meeting cannot wait for an activation limit of `[StatelessWorker]`.
- Tests:
  1. a chain keeps the key of its first call, in all three crumbs;
  2. flags and properties reach every crumb of a chain, and each crumb's additions reach the next;
  3. each crumb has a context of its own (three execution ids), which is the context its middleware got;
  4. a volume client gets the context of the crumb it is injected into;
  5. eight chains under eight keys, held together at a meeting, each see only their own key, flags and properties;
  6. a call without a key, after a call that set flags and properties, runs under `"default"` and sees none of them;
  7. a grain that is not a crumb, called from a crumb, runs outside the crumb's context (no key), and the crumb still has its key after the call;
  8. changes a crumb makes in an awaited method reach the next crumb (fails without 3);
  9. an executor with a provider of its own calls under its key and still passes the flags on;
  10. outside a crumb the provider gives no key and a new `"default"` context on each call.
- The existing tests stay as they are, including the executors created with a `null` provider and the flow client created by hand.

Run against the code before the fix, tests 1 to 7 fail: the keys are `"default"`, the flags of other tests show up, two silos give two execution ids for three crumbs, and the overlapping chains break on the shared context.

Commands:

```bash
dotnet test --project src/Crumble/Runtime.Orleans/testint/Runtime.Orleans.IntegrationTests.csproj
dotnet test --project src/Crumble/SourceGenerator.Orleans/test/SourceGenerator.Orleans.UnitTests.csproj
```

### 5. Documentation

- `docs/Crumble/concept.md`: replace the "Not for chains yet" warning with how the key, the flags and the properties travel, and that `IFlowClient` does not follow the key yet (424-193).
- `docs/Crumble/architecture.md`: describe the running context in "Context propagation" and the provider in "Dependency injection", with the limits and pitfalls:
  - the key travels as the grain key, so a grain that is not a crumb does not pass it on, while flags and properties travel through any grain;
  - a synchronised crumb that calls itself under the same key, directly or through a chain, now waits for itself until the call times out, because the chain no longer moves to `"default"`; recursion of a `[StatelessWorker]` under one key is limited by its activations per silo;
  - a crumb called through `IFlowClient` runs under its crumb key and now passes that key on;
  - a task the crumb starts keeps its context after the crumb ends; the context is not thread-safe; `ExecutionContext.SuppressFlow` and the `Unsafe*` APIs drop it;
  - the values of properties travel in `RequestContext`, so they must be types Orleans can copy and serialize.
- `docs/Crumble/planning.md`: move the row about the context key to "What works", and mark item 1 of milestone 2 as done.

### 6. Out of scope

- `IFlowClient`: it still uses the crumb key as the grain key, inside a crumb too. One rule for executors and the flow client, built on the provider's key, is 424-193.
- A caller outside a crumb cannot send flags or properties through an executor: a context given with `CrumbExecutionContextProvider.FromContext` gives only its key. The filter could send them too once the executor tells it which context to use; that is a change of the generator.
- The context key is not added to `RequestContext`. The grain key stays the one source of the key, so a crumb always runs under the key it was called with.
- `OrleansCrumbExecutionContext` stays not thread-safe.
- The blob volume client (424-197).

## Alternatives considered

- **A scoped provider**, filled by `PrepareExecutionContext`, with generated executors that set an ambient value around each call. It needs no ambient state in the runtime, but code that resolves executors or the provider from the root provider (the trigger registry's `Executor` delegates, singleton services) would fail scope validation or share one root-scoped provider and call under `"default"` without a sign. The ambient binding works for every lifetime.
- **Entering the context in `PrepareExecutionContext` and leaving it in `Dispose`.** It works with the generated grain's order of calls, but rests on a value set in a synchronous method staying in the caller's flow for the rest of the grain method; the two `using` scopes say the same without that rule.
- **The key in `RequestContext` as well** (`#Crumble.Key`). It would carry the key through grains that are not crumbs, but gives a second source of the key that can disagree with the grain key. Not needed for the chain.
- **Changing the generated executors** to read a runtime helper. Not needed: the provider they already take gives the running key.
- **No filter**, documenting that only changes made in the crumb's own flow travel. Simpler, but a crumb that changes its flags in a helper it awaits would send stale flags without any sign.

The CodeRabbit coding plan attached to the issue reached the same ambient binding, entered in `PrepareExecutionContext`. It also proposed using the running key in `OrleansFlowClient`; that belongs to 424-193, which is to choose one rule for both routes.
