# Register IFlowClient with one rule for grain keys

Issue [424-193](https://linear.app/424fun/issue/424-193/register-iflowclient-and-give-it-one-rule-for-grain-keys), road map 1.0: "polish solution for Orleans". It builds on 424-188 (the context key of the running crumb) and contains number 1 and number 4 of 424-440 (no run-time reflection).

## Problem

An application should be able to inject `IFlowClient`, call a crumb by its key, and reach the same activation as a call through the crumb's generated executor. It cannot:

- `AddCrumble()` does not register `IFlowClient`, so it has to be created by hand.
- The flow client uses the crumb key as the grain key, while executors use the context key. The two reach different activations, so a synchronised crumb can run twice at the same time, and a crumb called through the flow client loses its caller's context key.
- The overloads that take a delegate find the crumb with reflection, which Crumble promises not to use.
- `StartCrumb` returns a GUID that belongs to nothing, and nobody sees when the call fails.
- An unknown key ends in an `ArgumentNullException` about a type.

## Current State

From the code at `79f187eb6` and from probes against Orleans 10.4.2, Roslyn 5.9.0 and SDK 10.0.405.

- `src/Crumble/Abstractions/src/IFlowClient.cs`: ten methods. `ExecuteCrumbAsync`, `ExecuteCrumbAsync<TOutput>`, `ExecuteCrumbAsync<TInput, TOutput>`, `StartCrumb` and `StartCrumb<TInput>`, each once with `string crumbKey` and once with `Delegate crumb`. No method awaits a crumb that has an input and no output.
- `src/Crumble/Runtime.Orleans/src/OrleansFlowClient.cs`: `(IGrainFactory, ICrumbToGrainProvider)`. Every method ends in `factory.GetGrain(type, crumbKey)`. The delegate overloads call `crumb.Method.GetCrumbKey()`.
- `src/Crumble/Runtime.Core/src/MethodInfoExtensions.cs`: `GetCrumbKey()` by reflection. It has to stay the same as `CrumbKeyCalculator` in the generator, and it is the only user of `Runtime.Core/src/MurmurHash3.cs`.
- `src/Crumble/SourceGenerator.Orleans/src/Emit/CrumbFileEmitter.cs`: an executor calls `GetGrain<TGrain>(contextProvider?.ContextKey ?? "default")`.
- `src/Crumble/Runtime.Orleans/src/EntryPoint.cs`: `AddCrumble()` has no `IFlowClient`.
- `StartCrumb` makes an ordinary grain call, drops its task and returns `Guid.CreateVersion7().ToString("N")`. The execution gets another id, created in the silo.
- `src/Crumble/Playground/Examples/src/Orchestrator.cs` takes `IFlowClient` as the parameter of a crumb, which makes it the crumb's input (`CRUMB0007`), and calls by delegate.

What the probes showed about `StartCrumb`:

- Orleans gives an ordinary call a time to live equal to the response timeout (30 seconds by default) and **drops it when it is still queued after that**. With the timeout set to 3 seconds, 96 of 384 started one-second crumbs ran, and 3 of 8 starts of a synchronised crumb. The rest were lost.
- A one-way call never expires: 384 of 384 and 8 of 8 ran.
- When a client host stops right after its starts, one-way calls can be lost without any sign (73 of 2,100).
- The caller cannot tell a crumb that still runs from one that failed with a `TimeoutException` of its own.

And about getting a grain: Orleans reads the attributes of the grain interface on each `GetGrain<T>(key)`. That is 1.2 µs and 680 B, against 0.06 µs and 72 B for `GetGrain(GrainId, GrainInterfaceType)`.

## Proposed Changes

### 1. One rule for the grain of a crumb

New public class `CrumbGrainFactoryExtensions` in `Runtime.Orleans`, the only place that decides the grain key:

```csharp
public static class CrumbGrainFactoryExtensions
{
    // the generated executors
    public static TGrain GetCrumbGrain<TGrain>(this IGrainFactory factory, ICrumbExecutionContextProvider? contextProvider)
        where TGrain : class, IGrainWithStringKey;

    // the flow client, which knows the grain interface from the registry
    public static IAddressable GetCrumbGrain(this IGrainFactory factory, Type grainInterfaceType, ICrumbExecutionContextProvider? contextProvider);
}
```

- The grain key is `contextProvider?.ContextKey ?? "default"`. The crumb key only selects the grain interface.
- The first call for an interface asks Orleans the normal way (`GetGrain<TGrain>(key)` in the generic form, so that a mocked factory works as today) and remembers the grain type and interface id of the returned `GrainReference`. Later calls use `GetGrain(GrainId.Create(type, key), interfaceType)`, with no reflection.
- What is remembered belongs to one factory, in a `ConditionalWeakTable<IGrainFactory, …>`: two hosts in one process never share it, and it goes away with its host. Only successful lookups are remembered, never a context key or a grain reference.
- `CrumbFileEmitter` emits this call. The constructors of the executors do not change.

Known limit: a client that keeps running while the grain class of a crumb gets another name in the silos keeps the old type until it restarts. Its calls fail, they never reach another crumb. The names of the grain class and interface come from the same crumb, so this needs a change of the generator (such as 424-450) between two deployments.

### 2. The flow client by key

`IFlowClient` keeps only the forms that take a key, gets the missing one, and starts asynchronously:

```csharp
public interface IFlowClient
{
    Task ExecuteCrumbAsync(string crumbKey);
    Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input);                 // new
    Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey);
    Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input);
    Task<string> StartCrumbAsync(string crumbKey);                                 // was string StartCrumb
    Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input);
}
```

- `OrleansFlowClient(IGrainFactory factory, ICrumbToGrainProvider register, ICrumbExecutionContextProvider? contextProvider = null)`. Without a provider the key is `"default"`, as in an executor.
- `AddCrumble()` registers it with `TryAddTransient<IFlowClient>(services => new OrleansFlowClient(…))`:
  - transient, as the executors are, so an application that registers a scoped `ICrumbExecutionContextProvider` of its own (a tenant for each web request) gets that key in both routes;
  - with a factory, so the container neither uses reflection to create it nor refuses to build in a host without Orleans.
- An unregistered key throws `KeyNotFoundException`, which names the key and says to call the `AddCrumbs()` of the crumb's library on this host.
- A call whose types do not fit the crumb throws `InvalidCastException` with the crumb key, the grain interface and the contract the call needs.

### 3. Starting a crumb

The decision of the issue: **`StartCrumbAsync` returns the id of the execution once a silo has taken the crumb over. It does not wait for the crumb, and a failure of the crumb is reported in the silo.**

| Question | Answer |
|---|---|
| What is returned | The execution id, in the format of the log entries and of the journal's row key (`D`) |
| When does the task end | When a silo has the start. The crumb may still wait for its turn |
| When does it throw | The key is unknown, the input does not fit or cannot be serialized, or no silo answered. After a `TimeoutException` the crumb may still run |
| The crumb fails | The tracer logs it with the crumb key, the execution id and the context key, as for any crumb, and the journal records it. The caller gets nothing |
| The silo stops before the crumb ran | An orderly stop runs what is queued. After a crash the start is lost: it lives in memory only |

How:

- `ICrumbGrain` and `ICrumbGrain<TInput>` get a second method, `[OneWay] Task StartCrumb([TInput input,] Guid executionId)`. A one-way message never expires in a queue, and the id is an argument, so it belongs to exactly this execution.
- The generated grain implements both methods with one private body, `RunCrumb([input,] Guid? executionId)`. `ICrumbExecutor.PrepareExecutionContext(Grain crumbGrain, Guid? executionId = null)` creates the context with that id, or with a new one.
- New `ICrumbLauncherGrain` and `CrumbLauncherGrain` (`[StatelessWorker]`) in `Runtime.Orleans`. The flow client resolves the crumb's grain by the rule of section 1 and awaits `Launch(grain, [input,] executionId)`. The launcher sends the one-way call from inside the silo. The awaited answer means that a silo has the start, which a one-way call from a client cannot tell.
- A crumb whose class cannot be created, for example because a service is missing, fails before the tracer sees it. With a one-way call nobody would learn its id, so `CrumbExecutor.CreateCrumbInstance` logs that failure as an error with the class, the execution id and the context key.

### 4. The delegate forms at compile time

`flow.ExecuteCrumbAsync<List<InputData>>(GetInputData)` stays, as shorthand that the generator replaces with the call by key, through C# interceptors. There is no fallback: **a call that cannot be replaced fails the build**.

**The methods.** `FlowClientCrumbExtensions` in the namespace `_42.Crumble`, one extension method with `Delegate crumb` for each of the six methods of `IFlowClient`. The bodies throw `NotSupportedException`. The generator emits the class into each project (`RegisterPostInitializationOutput`), internal and marked `[Embedded]`, so projects that see each other's internals do not clash.

**The replacement.** For each call the generator:

1. checks that it binds to one of these six methods, and takes the `crumb` argument by its parameter, without casts and `new Func<…>(…)`;
2. requires the name of a method with `[Crumb]`;
3. takes the key from the attribute, or computes it with `CrumbKeyCalculator` from the symbol. For a crumb of another assembly it also requires the key among the constants of that assembly's `CrumbKeys`, so a library built without the generator is found at build time;
4. compares the types: the requested output must be the crumb's output (an identity conversion, so names of tuple elements and nullability do not matter), the input the crumb's input or a type with an implicit reference conversion to it. Ignoring an output is allowed;
5. writes an interceptor into `FlowClientInterceptors.g.cs`:

```csharp
namespace _42.Crumble.Generated
{
    file static class FlowClientInterceptors
    {
        [InterceptsLocation(1, "…")]
        public static Task<TOutput> ExecuteCrumbAsync_0<TOutput>(this IFlowClient flow, Delegate crumb)
            => flow.ExecuteCrumbAsync<TOutput>("Orchestrator.GetInputData.1f2e3d4c");
    }
}
```

The interceptors are generic methods as the originals are, so the generated file contains no type of the user, and calls of the same form to the same crumb share one. The crumb is chosen by the declared type of the receiver, as in a generated executor, and the instance is not used.

`42.Crumble.SourceGenerator.Orleans.targets` appends `_42.Crumble.Generated` to `InterceptorsNamespaces`, so users set nothing.

**The diagnostics:**

| Id | When | Reported by |
|---|---|---|
| `CRUMB0013` | The argument is not the name of a crumb: a lambda, a variable, a condition, a method without `[Crumb]`, or a crumb its assembly has no key for | Generator |
| `CRUMB0014` | The types of the call do not fit the crumb | Generator |
| `CRUMB0015` | The call was not replaced for any other reason | New analyzer `FlowCallAnalyzer` in the same assembly |

A generator never sees what other generators write, so a call in a `.razor` file is neither replaced nor reported by it. The same goes for the extension method used as a method group. The analyzer looks at the final compilation, generated code included, and reports each use for which the compiler has no interceptor (`SemanticModel.GetInterceptorMethod`).

A project without the generator has no such methods, so the delegate form does not compile there.

**Removed:** `MethodInfoExtensions` and `Runtime.Core/src/MurmurHash3.cs`, with its mention in `THIRD-PARTY-NOTICES.md`. `CrumbKeyCalculator` is the only place that computes a key.

**Changed:** the Playground's `Orchestrator` gets `IFlowClient` in its constructor.

### 5. Tests

- **Generator, unit:** each of the six forms, with the shapes of a call that differ for the compiler (`?.`, static syntax, named arguments, a cast for an overload, a partial method, an inherited crumb); types that fit and do not fit; each diagnostic; a crumb of another assembly, with and without the generator; code of another generator; no reuse lost in the incremental pipeline; the property of the targets file. The keys in `CrumbKeyTests` become fixed expectations, because they are the identity of a crumb for its callers.
- **Runtime, unit:** the grain key with and without a provider; the cached reference equals the one Orleans gives; a failed lookup is not remembered; two factories; the registration, its replacement and a scoped context provider; the messages for an unknown key and for wrong types; the execution id in the context.
- **Cluster:** the fixture registers `AddCrumble().AddCrumbs()` on its client too. `IFlowClient` injected on the client and into a crumb; a chain through the flow client keeps the key; calls through the executor and the flow client under one key never overlap in a synchronised crumb; every delegate form; a started crumb has the returned id and the caller's key, flags and properties, its failure is logged with that id, a start does not wait for the crumb, and starts that wait longer than the response timeout still run.
- **Outside the repository:** a consumer that uses the packed packages, and one that has no generator.

### 6. Documentation

`architecture.md` (projects, generated files, loosely coupled calls, dependency injection), `concept.md` (the flow client follows the key), `planning.md` (what works, what does not, milestone 2 item 2, the decision on delegates) and `docs/42for.net/crumble/crumbs.md` (the example injects `IFlowClient` where a crumb takes its input).

### 7. Out of scope

- The other reflection of 424-440, `IActionRegistry` (424-191) and the clash of grain types across namespaces (424-450).
- A durable start, and writing the unused journal state `Enqueued`.
- Spreading started crumbs: starts of one caller run on the silo that took them, as other calls of a `[StatelessWorker]` do.

## Alternatives considered

- **A direct grain call from the interceptor** (`IOrleansFlowClient.GetCrumbGrain<TGrain>()`), as the analysis in the issue proposes. Its reason was the reflection behind a lookup by key. Section 1 removes that for both routes, and then the lookup by key is as fast (82 ns against 100 ns). The direct call would also give one crumb two routes that fail differently: without `AddCrumbs()` it would work for the crumbs of the same project and not for others. With calls by key only, the generated file has no Orleans type, so a second runtime can use the same generator code.
- **The extension methods in `Abstractions`**, also from the analysis. A project without the generator, typically a web application that references a library of crumbs, would then compile and fail at run time. An analyzer shipped with `Abstractions` would not reach it, because analyzers do not flow through a project reference by default.
- **Removing the delegate forms.** Simpler, but inside a crumb class `flow.ExecuteCrumbAsync(GetInputData)` reads best, and the owner prefers to keep it.
- **`StartCrumb` as `void`, with failures observed and logged by the caller** (the CodeRabbit plan), or the same with a real id. An ordinary call loses starts that wait longer than the response timeout, logs a healthy long crumb as failed, and logs an error for each pending start when the client stops (2,058 false errors for 2,100 starts, of which 2,092 ran).
- **A one-way call without the launcher.** The caller would not learn that no silo took the start.
- **The execution id in the Orleans `RequestContext`.** Whatever crumb reads it first takes it, for example one that a grain call filter calls.
- **A singleton client** (the CodeRabbit plan). It cannot use a scoped context provider.

The CodeRabbit plan attached to the issue was read as a second opinion. Taken from it: the weak table per factory, `KeyNotFoundException`, `AddCrumbs()` on the fixture's client, one driving crumb that uses both routes under a key of its own, and the consumer outside the repository.
