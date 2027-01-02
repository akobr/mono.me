# Crumble: architecture overview

This document describes how Crumble is built today: the code in `src/Crumble/` as of 2027-01-01. For the ideas behind it, see [concept.md](concept.md). For what is unfinished or broken, see [planning.md](planning.md).

## In one paragraph

A Roslyn source generator reads methods marked `[Crumb]` and produces, for each one, what runs it on a host, plus a typed executor for each class and registration code for the assembly. There is one generator for each host. The one for Orleans produces a grain interface and a grain class. It does this in a phase whose output the Orleans source generator can see, so Orleans produces the proxies and metadata for those grains in the same compilation. At runtime a call goes through the generated executor and proxy to a grain, which runs the crumb inside a shared execution pipeline. The generator for TickerQ produces jobs instead, which run [in the process of the application](#in-one-process-tickerq). Time, message and volume events start crumbs too: see [Events](#events).

## Layers and projects

There are two hosts: Orleans, for a cluster, and TickerQ, for one process. `Abstractions`, `Runtime.Core`, `SourceGenerator.Shared` and three of the event projects have nothing of a host, so both share them, and the planned one for Azure Functions can too. [What a host has to do](#what-a-host-has-to-do) says what a runtime adds.

A project with crumbs and events needs no package of Orleans to compile. Only the generator decides what the crumbs become.

```mermaid
flowchart TB
    subgraph app["Application (Playground)"]
        Silo["Orleans.Silo"]
        Dev["Development"]
        Examples["Examples<br/>(your crumbs)"]
        Single["TickerQ.Application<br/>(the same crumbs)"]
    end

    subgraph events["Event implementations"]
        EO["Events.*.Orleans"]
        EQ["Events.*.TickerQ"]
        ES["Events.Time<br/>Events.Message.AzureStorageQueue<br/>Events.Volume.AzureStorageBlobs"]
    end

    subgraph runtime["Runtime"]
        RO["Runtime.Orleans"]
        RQ["Runtime.TickerQ"]
        RC["Runtime.Core"]
    end

    subgraph abstractions["Contracts"]
        A["Abstractions<br/>[Crumb], IFlowClient, event attributes, MessageModel"]
        VA["Volume.Abstractions<br/>IVolumeClient"]
    end

    subgraph optional["Optional providers"]
        J["Journal.AzureStorageTables"]
        OT["OpenTelemetry"]
        VB["Volume.AzureStorageBlobs"]
    end

    subgraph generator["Source generator (compile time only)"]
        Gen["SourceGenerator.Orleans"]
        GQ["SourceGenerator.TickerQ"]
        GS["SourceGenerator.Shared<br/>(linked source)"]
    end

    Silo --> Examples
    Silo --> EO
    Dev --> Examples
    Examples --> RO
    Single --> EQ
    Gen -. "generates code into" .-> Examples
    GQ -. "generates code into" .-> Single
    GS -. "is compiled into" .-> Gen
    GS -. "is compiled into" .-> GQ

    EO --> RO
    EO --> ES
    EQ --> RQ
    EQ --> ES
    ES --> RC
    RO --> RC
    RQ --> RC
    RC --> A
    A --> VA

    J --> RC
    OT --> RC
    VB --> RC
    ES --> VB
```

| Project | Responsibility |
|---|---|
| `Abstractions` | All that a crumb needs: `CrumbAttribute`, `IFlowClient`, `EventAttribute`, the three event attributes and `MessageModel`. Also targets `netstandard2.0`. |
| `Volume.Abstractions` | `IVolumeClient`, `IVolumeClient<TContext>`, `IVolumeContext`. Also targets `netstandard2.0`. |
| `Runtime.Core` | All of the runtime that is the same on each host: `CrumbExecutor`, which runs a crumb, the running context and its provider, middleware contracts, tracer, journal contract, telemetry, event registry, the injected volume clients, `AddCrumbleCore()`, and what the stores of volumes share: `IVolumeClientFactory`, `VolumeKeys`, `VolumePaths`, `VolumeSettings`. For a host of one process also `ICrumbHostState` and `EventSources`, which tell its events when to take nothing. |
| `Runtime.Orleans` | Orleans runtime: `ICrumbGrain` contracts, `OrleansFlowClient`, the rule that finds the grain of a crumb, the launcher of started crumbs, the crumb-to-grain registry, `AddCrumble()`, the context from the `RequestContext`, and the serializer of `MessageModel`. |
| `Runtime.TickerQ` | Runtime for one process: `TickerQCrumbRunner`, which runs each call as a job, `TickerQFlowClient`, the order of the synchronised crumbs, inputs and outputs as JSON, and `AddCrumble()`. |
| `SourceGenerator.Shared` | The source of each generator, without a project of its own: an incremental generator on `netstandard2.0` and Roslyn 5.9, the analyzer `FlowCallAnalyzer`, and the MSBuild targets that pass the sources to the generator and let the compiler take its interceptors. Its folders `testhost` and `test` have a second host for the tests. |
| `SourceGenerator.Orleans` | `GrainSourceGenerator`: the shared source, and `OrleansHost`, which writes the grains. |
| `SourceGenerator.TickerQ` | `JobSourceGenerator`: the shared source, and `TickerQHost`, which writes what runs a crumb as a job. |
| `Events.Time` | What both hosts need for time events: the occurrences of a CRON expression with its time zone (Cronos), and the start of their crumbs. Also the scheduler for one process. |
| `Events.Message.AzureStorageQueue` | The same for messages: the polling of Azure Storage queues, which retries the crumbs that failed and has a poison queue. Also the service that polls in one process. |
| `Events.Volume.AzureStorageBlobs` | The same for volumes: the glob filter, and the sweep over the blobs of a volume. Also the service that sweeps in one process. |
| `Events.Time.Orleans` | `AddTimeEvents()`: a scheduler grain on an Orleans reminder. |
| `Events.Message.AzureStorageQueue.Orleans` | `AddMessageEvents()`: the polling on each silo, and a grain that remembers the crumbs that are left. |
| `Events.Volume.AzureStorageBlobs.Orleans` | `AddVolumeEvents()`: a polling grain for each volume, which keeps the position of its sweep. |
| `Events.*.TickerQ` | The same three methods for TickerQ. |
| `Journal.AzureStorageTables` | `AddTableJournal()`: an `IJournalClient` that writes execution records to Azure Table Storage, and inputs and outputs to Azure Blob Storage. `TablesJournalReader` reads them. |
| `OpenTelemetry` | `AddCrumbleMetrics()` and `AddCrumbleTracing()`, which also listens to the Orleans calls between crumbs. |
| `Volume.AzureStorageBlobs` | `AddBlobVolumes()`: the volume clients on Azure Blob Storage. |
| `Playground/*` | Aspire-hosted demo: three silo replicas, Redis for clustering, grain state and reminders, a small web client, and the sample crumbs. `TickerQ.Application` runs the same crumbs in one process. |

## Compile time: what gets generated

The generator reads each source file and finds every method with a `[Crumb]` attribute. It then writes these files, here the ones for Orleans:

| Scope | File | Contents |
|---|---|---|
| Each source file | `Crumbs.{Class}.{hash}.g.cs` | Members of `I{Class}Executor` and `{Class}Executor`, and grain interfaces and grain classes (`I{Class}{Method}Grain`, `{Class}{Method}Grain`) |
| Assembly | `CrumbExecutors.g.cs` | The constructor of each executor |
| Assembly | `CrumbKeys.g.cs` | `CrumbKeys` constants |
| Assembly | `EventRegistrations.g.cs` | Event definitions and how each one calls or starts its crumb |
| Assembly | `ExecutorTypeRegistrations.g.cs` | Dependency injection registration of the executors |
| Assembly | `CrumblesEntryPoint.g.cs` | The `AddCrumbs()` extension method |
| Assembly | `FlowClientInterceptors.g.cs` | The calls by key that replace the [calls by a method name](#calls-by-a-method-name) |
| Assembly | `CrumbToGrainRegistrations.g.cs` | Crumb key to grain interface mapping |
| Every project with the generator | `FlowClientCrumbExtensions.g.cs` | The methods of `IFlowClient` that take the name of a method |

The grains and their mapping are the part of Orleans. For TickerQ there is a static class `{Class}{Method}Job` for each crumb in their place, and `TickerQCrumbRegistrations.g.cs` with the mapping from the crumb key to it. Of the other files, three things depend on the host: the service in the constructor of each executor, the line of an executor that makes the call, and the line of `AddCrumbs()` that registers the mapping.

On Orleans, the grain interface derives from one of four contracts in `Runtime.Orleans`, chosen by the crumb's shape:

| Crumb shape | Grain contract |
|---|---|
| No input, no output | `ICrumbGrain` |
| Input, no output | `ICrumbGrain<TInput>` |
| No input, output | `ICrumbGrainWithOutput<TOutput>` |
| Input and output | `ICrumbGrainWithOutput<TOutput, TInput>` |

The first two also have the one-way method `StartCrumb`, for [starts](#starting-a-crumb). An output does not matter there, and a grain with an output implements them too.

The grain class is marked `[StatelessWorker]` unless the crumb sets `IsSingleAndSynchronized`. It awaits a crumb that returns a task, and runs one that returns no task on the thread pool, see [Waiting for a call](#waiting-for-a-call).

### The second generator

This is about Orleans. What is generated for TickerQ has to be seen by no other generator.

Orleans has its own source generator. A grain cannot be called without what it produces: a proxy for each grain interface and metadata that registers interfaces and implementations. Roslyn normally gives each generator the same input and never shows it the output of another generator.

The one exception is the pre-compilation phase, `RegisterPreCompilationSourceOutput`. Source emitted there joins the compilation before the standard phase of any generator runs, so Crumble emits its grains there and the Orleans generator sees them as if they were hand-written:

```mermaid
flowchart TB
    Src["Project .cs files"]
    Targets["42.Crumble.SourceGenerator.Orleans.targets<br/>passes them also as AdditionalFiles"]

    subgraph pre["Pre-compilation phase: no compilation available"]
        Reader["CrumbSyntaxReader<br/>finds crumbs in the text of each file"]
        Emit["CrumbFileEmitter, CrumbAssemblyEmitter<br/>write grains, executors, registrations"]
    end

    Comp["Compilation:<br/>your code + generated grains"]

    subgraph std["Standard phase: full semantic model"]
        Orl["Orleans generator<br/>proxies, serializers, metadata"]
        Val["CrumbValidator<br/>reports CRUMB diagnostics"]
        Flow["FlowCallReader, FlowInterceptorEmitter<br/>replace the calls that name a crumb"]
    end

    Out["One assembly"]

    Src --> Targets --> Reader --> Emit --> Comp
    Src --> Comp
    Comp --> Orl --> Out
    Comp --> Val
    Comp --> Flow --> Out
    Comp --> Out
```

This has some consequences:

- **Crumbs are read from syntax.** The phase cannot use a semantic model, so types stay as written and the generated file gets the `using` directives of its source file. The reader follows an alias only when it is in the same file. `CrumbValidator` runs afterwards with the semantic model, and explains anything the reader could not see, took for something else or cannot generate.
- **The generator needs Roslyn 5.9.** An older SDK cannot load it and reports `CS9057`.
- **Rider's code analysis takes another path.** Rider hides a source file from every generator when the file is also an additional file. When Rider loads a project for its editor, the `.targets` file therefore passes no sources, only itself as a marker. The generator then reads the crumbs from the compilation, with the same reader, and writes the same code in the standard phase. The Orleans generator does not see those grains, but only a build needs their proxies, and a build always takes the path above.
- **Visual Studio updates generated code on save.** By default ("Balanced" mode) it runs generators only after a save or a build. A new crumb therefore reaches the executor once any file is saved, even when the crumb's own file is not.
- **`dotnet watch` prints a warning for each source file.** It reports "Duplicate source file", because the file is both a `Compile` item and an additional file. It does no harm.

[source-generator-issue.md](source-generator-issue.md) explains the choice, and its [review](specs/reviews/2026-11-04%20Source%20generator%20chaining.md) records what was verified.

### Calls by a method name

`flow.ExecuteCrumbAsync<List<InputData>>(GetInputData)` is shorthand for the call by the key of that crumb. `IFlowClient` itself has only the calls by key. The generator writes the others into each project as internal extension methods in the namespace `_42.Crumble`, and replaces every call of them with a C# interceptor:

```csharp
[InterceptsLocation(1, "…")]
public static Task<TOutput> ExecuteCrumbAsync_0<TOutput>(this IFlowClient flow, Delegate crumb)
{
    return flow.ExecuteCrumbAsync<TOutput>("Orchestrator.GetInputData.1f2e3d4c");
}
```

The delegate is never used, and no reflection finds the key. The body of the extension method only throws, so a call that is not replaced must fail the build:

| Id | Reported when |
|---|---|
| `CRUMB0013` | The argument is not the name of a crumb: a lambda, a variable, a local function, a method without `[Crumb]`, or a crumb of an assembly that was built without the generator |
| `CRUMB0014` | The input or output of the call is not the one of the crumb. An output may be ignored, and names of tuple elements and nullability do not matter |
| `CRUMB0015` | Nothing replaced the call with a call of this crumb, although it names a crumb and fits it, or the method is passed on as a delegate itself |

`FlowCallAnalyzer`, in the same package, reports all three, and the generator only writes the calls by key. A generator never sees what other generators write: a call in a `.razor` file, or in an ordinary file a member or a type from such code. It would refuse right calls and miss wrong ones, while an analyzer sees the finished compilation. The three rules cannot be configured, because a line such as `dotnet_analyzer_diagnostic.severity = suggestion` would hide them. Only a `[SuppressMessage]` with the id of a rule does.

Some limits:

- **The calling project needs the generator** and `using _42.Crumble;`. Without either, the compiler finds only the calls by key and reports `CS1503`, "cannot convert from 'method group' to 'string'".
- **The name decides, not the object.** The crumb is the one of the declared type, as in a generated executor, so an override in a derived class is not reached, and the object before the name is evaluated but not used.
- **In a Blazor component, inject the flow client in the code-behind file**, with `[Inject]`. A client from `@inject` is a member of generated code, so calls by a method name on it give `CRUMB0015`. Calls by key work everywhere.
- **The same goes for an input from generated code**, such as a property of `[ObservableProperty]`, because the generator cannot tell its type. Write the type in the call, as in `(string)model.Name`. When the type itself is generated, give it as the type argument: `ExecuteCrumbAsync<Row>(SaveRow, new Row())`.
- **An editor may run the generator only after a save**, as Visual Studio does by default. Until then the first call in a file can show `CRUMB0015`. The other calls of a changed file do not, although nothing replaces them yet.
- **Analyzers must run in the build.** Without them nothing reports the three rules. A call that was not replaced throws a `NotSupportedException` at runtime, and one that does not fit an `InvalidCastException`. A call that the code of another generator turns to another overload runs the crumb of the overload that the generator saw, without an exception. That is so with `RunAnalyzersDuringBuild=false`, and by default in the builds that Visual Studio starts for Start Debugging and Run Tests, unless warnings are errors. An explicit build, `dotnet build` and CI report the rules. `OptimizeImplicitlyTriggeredBuild=false` makes Visual Studio run the analyzers in all its builds.
- **The `.targets` file must be imported.** It adds `_42.Crumble.Generated` to `InterceptorsNamespaces`. The package imports it, a project reference to the generator must do it by hand. Without it the compiler reports `CS9137`.

## Runtime: executing a crumb

This chapter is about Orleans. [In one process: TickerQ](#in-one-process-tickerq) has the differences. A call to a crumb through its generated executor:

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Exec as ChainedCrumbsExecutor<br/>(generated)
    participant Proxy as Orleans proxy<br/>(generated by Orleans)
    participant Grain as ChainedCrumbsFirstGrain<br/>(generated)
    participant CE as CrumbExecutor<br/>(Runtime.Core)
    participant Crumb as ChainedCrumbs<br/>(your class)

    Caller->>Exec: First()
    Exec->>Proxy: GetGrain(contextKey).ExecuteCrumb()
    Proxy->>Grain: grain call across the cluster
    Grain->>CE: CreateExecutor() opens a DI scope
    Grain->>Grain: OrleansCrumbExecutionContext.FromGrain(this)
    Grain->>CE: PrepareExecutionContext(context)
    Grain->>CE: CreateCrumbInstance<ChainedCrumbs>(), with the running context
    Grain->>CE: ExecuteCrumbWithMiddlewares(context, action)
    CE->>CE: enter the running context, start activity, wait for the journal to record the beginning
    CE->>Crumb: First(), through the middleware chain
    Crumb-->>CE: result or exception
    CE->>CE: record metrics, wait for the journal to record the end
    CE-->>Grain: done
    Grain-->>Caller: output, through the proxy
```

Some properties follow from this design:

- **Identity.** The grain type identifies the crumb and the grain key is the context key, so an activation is one crumb under one context key.
- **Concurrency.** `[StatelessWorker]` lets Orleans run several local activations and places them on the calling silo. A synchronised crumb is a normal grain: one activation in the cluster for each context key, with Orleans processing its calls one at a time. When a run takes longer than `SiloMessagingOptions.MaxRequestProcessingTime`, 2 hours by default, Orleans takes the grain as stuck, and the next call runs beside it. Raise this option above the longest run of a synchronised crumb.
- **Scope.** Each execution has its own dependency injection scope, so scoped services behave as they would in a web request.
- **Serialisation.** Inputs and outputs cross a grain boundary, so their types need Orleans serializers (`[GenerateSerializer]`), even between activations on the same silo, because Orleans copies them. This is a rule of Orleans, and not of Crumble: the build warns about a type without a serializer with `CRUMB0007`, which only the generator for Orleans reports. `MessageModel` has no attribute of Orleans, and `Runtime.Orleans` brings its serializer.
- **Context propagation.** The grain creates the context of the call with `OrleansCrumbExecutionContext.FromGrain`: its key is the grain key, and its flags and properties come from the Orleans `RequestContext`. The executor makes it the running context, `RunningCrumbContext.Current`, in an `AsyncLocal` of the call's asynchronous flow, while it creates the crumb and while it runs the middleware and the crumb. The singleton `OrleansCrumbExecutionContextProvider` gives the running context, so the crumb, its generated executors, an injected volume client, the middleware, the tracer and the journal share one object, and calls running at the same time never see each other's. Outside a crumb, and outside of `RunningCrumbContext.Enter`, the provider has no key (`null`, which a generated executor takes as `"default"`) and gives a new context with the key `"default"` on each call.
  - The key travels as the grain key: a generated executor or an `IFlowClient` injected into a crumb calls the next crumb under the running key. An executor created with a provider of its own uses that provider's key.
  - Flags and properties travel in the `RequestContext`, under keys prefixed with `#Crumble.Flag.` and `#Crumble.Prop.`. An outgoing grain call filter (`RunningCrumbContextCallFilter`) writes the running context's flags and properties into each call, so the next crumb starts with what its caller's context has when the call is made, also after changes made in an awaited method. The context of an event, or one that an application enters, reaches the crumb only by this filter. On Orleans their values can be all that it can copy and serialize. [On each host](#the-contract-of-a-call) only some types are sure to arrive.
  - A grain that is not a crumb runs outside any crumb. It passes flags and properties on, but not the key.
  - The chain no longer falls back to `"default"`, so a crumb that calls itself under its own key, directly or through other crumbs, through its executor or through the flow client, calls the same grain:
    - a synchronised crumb waits for its own call until the call times out (30 seconds by default). It can start itself, because nobody waits for a start;
    - a `[StatelessWorker]` crumb has at most `Environment.ProcessorCount` activations on a silo for each key, each running one call at a time, and every call of that crumb under that key on the silo shares them. A call that finds them all busy waits in the queue of a busy one. When the calls that wait for a call of the same crumb under the same key fill them all, through nested calls, the branches of a `Task.WhenAll` or callers running at the same time, they wait for each other until the calls time out, even when the recursion is only one level deep. Recursive or tree-shaped work should call the next level under keys of its own, or recurse inside one crumb.
  - A task the crumb starts keeps its context after the crumb ends, and the context is not thread-safe: a crumb that changes it from several tasks at once must synchronise them. So must a crumb that returns no task and changes it at the same time as a task that it started. Code that suppresses the flow of the execution context (`ExecutionContext.SuppressFlow`, the `Unsafe*` scheduling methods) runs outside the crumb.

### Waiting for a call

A grain has one turn at a time, and Orleans needs it to send a call that the grain makes and to give the answer back. A crumb that returns a task runs on the turns of its grain, so its parts never run at the same time, and it waits with `await`. A crumb that returns no task can only wait by blocking, with `.Wait()`, `.Result` or `GetAwaiter().GetResult()`. So its grain runs the method with `Task.Run`, where it does not hold the turn:

| What blocks until a call ends | Result |
|---|---|
| The method of a crumb that returns no task | It works. A synchronised crumb still handles one call at a time |
| The method of a crumb that returns a task | It waits forever. A synchronised crumb then holds its grain, and the later calls under its key time out |
| A constructor or `Dispose` of the crumb's class, or of a service it gets | It waits forever, for each crumb |
| An output that is computed when it is read, such as `yield return` or a LINQ query | It waits forever, because Orleans reads the output after the crumb has ended. Return an array or a list |

This is about calls of crumbs and other grains. The [volume clients](#volume-clients) do not need the turn, so blocking for them works in all four places.

**A crumb that calls others should return a task.** One that blocks holds a thread, each level of nested waits holds one more, and the crumb it waits for needs a thread too. One crumb under one context key blocks at most `Environment.ProcessorCount` threads of a silo. Under many keys there is no such limit, and .NET adds threads slowly. While it does, all crumbs of the silo wait, and when this goes on for minutes, the other silos can declare the silo dead. Measured on a silo with 24 processors, with crumbs that all start at once and wait for a call of 50 ms:

| Crumbs | Time until all have ended |
|---|---|
| 500 that `await` | 0.1 seconds |
| 500 that block, under one key | 1.3 to 1.5 seconds |
| 50 that block, each under its own key | 0.2 seconds |
| 200 that block, each under its own key | 6 to 14 seconds |
| 500 that block, each under its own key | Nearly all time out after 30 seconds |

When such crumbs cannot be avoided, raise the property `ThreadPoolMinThreads` of the silo's project above the number of crumbs that block at once. With a minimum of 1,000 threads the last row took 0.1 seconds.

A crumb that returns no task differs from others in this:

- It does not run on the thread of its middleware and its constructor. What is bound to a thread does not reach it, such as a `TransactionScope` without `TransactionScopeAsyncFlowOption.Enabled`. What flows with the execution context does, such as the running context of the crumb.
- A task that it starts and does not wait for runs at the same time as the crumb.
- Orleans does not know its grain. The spans of its calls have no `rpc.orleans.source_id`, an outgoing call filter gets no `SourceId`, and `IGrainContextAccessor` gives the client of the silo. The parent span is right, and `ICrumbExecutionContextProvider` gives the context key.

A middleware has to `await` the crumb. One that blocks waits forever, for each crumb.

### Loosely coupled calls

`OrleansFlowClient` implements `IFlowClient`. It looks up the grain interface for a crumb key in `CrumbToGrainRegistry`, gets the grain and casts it to the matching `ICrumbGrain` contract. The registry holds the crumbs of the libraries whose `AddCrumbs()` ran on this host. A key that is not there gives a `KeyNotFoundException`, and an input or output that does not fit an `InvalidCastException`, both with the crumb key.

The crumb key only selects the grain interface. The grain key comes from one rule for every way to call a crumb, `CrumbGrainFactoryExtensions.GetCrumbGrain`: the context key of the caller, or `"default"` without one. The generated executors use the same method, so both reach the same activation. It also remembers the ids Orleans finds for an interface, for each grain factory, because Orleans reads them with reflection on each call. A client that keeps running while the grain class of a crumb gets another name in the silos must restart.

### Starting a crumb

`StartCrumbAsync` starts a crumb without waiting for it:

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Flow as OrleansFlowClient
    participant Launcher as CrumbLauncherGrain<br/>(any silo)
    participant Grain as grain of the crumb

    Caller->>Flow: StartCrumbAsync(key, input)
    Flow->>Launcher: Launch(grain, input, new execution id)
    Launcher-)Grain: StartCrumb(input, execution id), one-way
    Launcher-->>Flow: a silo has the start
    Flow-->>Caller: execution id
    Note over Grain: waits for its turn, then runs<br/>under this id
```

- **The returned id is the one of the execution**, as the log and the journal write it.
- **The task ends once a silo has the start.** It fails when the key is unknown, the input does not fit or cannot be serialized, or no silo answers. After a `TimeoutException` the crumb may still run, so starting it again can run it twice.
- **A failure of the crumb stays in the silo.** The tracer logs it with the crumb key, the execution id and the context key, and the journal records it, unless a record of this crumb fails (see [Observability](#observability)). What the tracer does not get or fails to log, such as a crumb class that cannot be created because a service is missing, is logged by `CrumbExecutor` with the execution id and the context key.
- **A start waits as long as it must.** Orleans drops an ordinary call that waits in a queue longer than the response timeout. A one-way call has no such limit.
- **A start is not durable.** It lives in the memory of a silo. When a silo stops in an orderly way while others stay, the starts that have not run move to them. A crash loses them, and so does an orderly stop of the last silo, which does not wait for them. Work that must not be lost belongs on a queue.
- **Starts are not spread.** A crumb that is a `[StatelessWorker]` runs on the silo that took the start: the silo of the caller, or the gateway of a client. Many starts from one place share that silo.

### Dependency injection

`AddCrumble()` registers what is of Orleans: the crumb-to-grain registry, the Orleans context provider with the outgoing grain call filter of the running context, and a transient `IFlowClient`. Then it calls `AddCrumbleCore()`, which has what is the same on each host: the event registry, the executor factory, a context provider for a host without its own, the tracer, a null journal with the guard that limits the wait for it, the [volume clients](#volume-clients) `IVolumeClient` and `IVolumeClient<TContext>` for the running crumb's context, which are scoped and need a store, and blank middleware. Most use `TryAdd`, so a provider such as `AddTableJournal()` or `AddBlobVolumes()` can replace them. The generated `AddCrumbs()` adds a library's executors and fills the crumb-to-grain and event registries through the options pattern.

An application that only calls crumbs registers `AddCrumble().AddCrumbs()` too, next to its Orleans client. It can put an `ICrumbExecutionContextProvider` of its own first that gives, for example, the tenant of the web request: the executors and the flow client both use it.

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ICrumbExecutionContextProvider, TenantContextProvider>();
builder.Services.AddCrumble().AddCrumbs(); // afterwards, because it does not replace the provider

public class TenantContextProvider(IHttpContextAccessor http) : RunningCrumbExecutionContextProvider
{
    protected override string? GetContextKey() => http.HttpContext?.User.FindFirst("tenant")?.Value;
}
```

**Derive the provider from `RunningCrumbExecutionContextProvider`, and override `GetContextKey()`.** Then the key of a running context still comes first, in a crumb and inside `RunningCrumbContext.Enter`. One that implements only the interface overrules both, without a sign.

The provider can be scoped too. Then inject neither an executor nor the flow client into a singleton. The container refuses it only with scope validation, which a host switches on by default only in the environment Development. Without it the singleton keeps the first provider it got, and all its calls run under that one key.

**All of this is for clients.** In a silo, derive the provider from `OrleansCrumbExecutionContextProvider`, which has the same `GetContextKey()`. With one derived from `RunningCrumbExecutionContextProvider`, a grain that is not a crumb gets a context without the flags, the properties and the volume of its caller. With one that implements only the interface, the key would no longer travel along a chain.

## Events

Each event starts or calls its crumb through the generated `Executor` delegate from the event registry. What the delegate does depends on the kind:

- For a time or a volume event it [starts the crumb](#starting-a-crumb) with the flow client and does not wait for it.
- For a message event it calls the crumb through its typed executor and waits for its end, because a message may be deleted only after its crumb has succeeded.

The delegate runs under a new context with the key `"default"`, which has nothing but the properties that name the event. The implementation of the event enters it with `RunningCrumbContext.Enter`, and no type of Orleans is needed for that. A delegate that is registered by hand adds its flags and properties to this context, which `ICrumbExecutionContextProvider` gives. What it writes only into the `RequestContext` of Orleans does not reach the crumb.

On Orleans, time and volumes need one grain for the cluster, which uses an Orleans reminder to survive restarts: nothing hides an occurrence or a file from the other silos. A queue does that with a message, so each silo polls on its own.

```mermaid
flowchart LR
    Reg["Event registry<br/>(IEventRegistry, filled by AddCrumbs)"]

    subgraph time["Time"]
        TB["TimeEventsBootstrap<br/>(when a silo starts)"]
        TS["TimeEventsSchedulerGrain<br/>one in the cluster, reminder every 10 minutes,<br/>starts what was due since the last tick"]
    end

    subgraph message["Message"]
        MB["MessageEventsBootstrap<br/>starts and stops with the silo"]
        MP["MessageQueuePolling<br/>one per queue on each silo,<br/>pause grows from 100 ms to 1 minute"]
        MG["MessageProgressGrain<br/>which crumbs are left<br/>for a message with a failure"]
        Q[("Azure Storage queue<br/>and poison queue")]
    end

    subgraph volume["Volume"]
        VS["VolumeEventsBootstrap<br/>(when a silo starts)"]
        VP["VolumeEventPoolingGrain<br/>one per volume in the cluster, reminder every 10 minutes,<br/>starts what is new since the last sweep"]
        B[("Blob container")]
    end

    Flow["Flow client"] -- "start" --> Crumb["Crumb grain"]
    Exec["Generated executor"] -- "call" --> Crumb

    TB --> TS
    MB --> MP
    MP --> MG
    VS --> VP
    MP <--> Q
    VP --> B
    Reg --> TS
    Reg --> MP
    Reg --> VP
    TS --> Flow
    MP --> Exec
    VP --> Flow
```

The silos of the Playground run all three, the time and the volume events with a tick every minute.

The chapters below describe the events on Orleans. Which occurrences are due, how a message is handled, and what a sweep finds is code that TickerQ shares. [Events in one process](#events-in-one-process) has what differs there.

### The event registry

`IEventRegistry` gives the events of one kind by the type of the attribute and the type of the input, in the order in which they were registered. The generated `AddCrumbs()` registers the events of a library, each one once, also when it is called twice. The registry can only be read: an event registered by hand goes into `EventRegistryOptions`, before the silo starts, and the same on each silo. The registry is the one of a single silo, while the grain of the time events and the grain of a volume have one activation each in the whole cluster and read the registry of the silo they run on. The executor of an event gets the services of that grain, or for a message those of a scope that lives as long as its run. On TickerQ each start has a scope of its own, and the events of the one process are read once, at the start.

| Event | `GetEvents` with | Input of the crumb |
|---|---|---|
| `[TimeEvent]` | `TimeEventAttribute`, `DateTime` | The time the occurrence was due, in UTC |
| `[MessageEvent]` | `MessageEventAttribute`, `MessageModel` | The model, or its text when the crumb takes a `string` |
| `[VolumeEvent]` | `VolumeEventAttribute`, `string` | The path of the blob: its name, without the container |

**An event registered by hand has to set `CrumbKey`, `Event` and `Executor`.** One that leaves any of them out does not compile (`CS9035`). This one starts a crumb every hour:

```csharp
builder.Services.Configure<EventRegistryOptions>(static registry => registry.RegisterEvent(
    new EventModel<TimeEventAttribute, DateTime>
    {
        CrumbKey = CrumbKeys.Reports.Create,
        Event = new TimeEventAttribute("0 * * * *"),
        Executor = static (services, dueTime) => services
            .GetRequiredService<IFlowClient>()
            .StartCrumbAsync(CrumbKeys.Reports.Create, dueTime),
    }));
```

- **Such an event runs only on a host with a scheduler or a polling of its own**, as Orleans and TickerQ have. A host with native triggers, such as Azure Functions, reads the attributes at compile time.
- **Only the `Executor` decides which crumb runs.** The `CrumbKey` names it in the log, is part of the [event id](#what-a-row-has) of a time event in the journal, and tells the crumbs of a queue or a volume apart. So both need the key of the same crumb.
- **The `Executor` of a message has to wait for its crumb**, with `ExecuteCrumbAsync`, because the message counts as done when the delegate ends. The one of a time or a volume event should only start the crumb.
- **`IsSingleAndSynchronized` is optional, and `false` without a value.** The model does not take it from the crumb, so set it as the crumb has it. Only the volume events use it: with `true` they start the crumb for changed blobs too, see [Volumes](#volumes).

### Time events

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTimeEvents();
```

One scheduler in the cluster starts the crumbs of the time events. It knows only the events that are registered on the silo it runs on, and it can run on any silo that references the package. So all these silos must call `AddTimeEvents()`, and `AddCrumbs()` for the same libraries: an event that is missing on the silo of the scheduler does not run, and nothing reports it.

Its reminder ticks every 10 minutes, one second after each full interval of the UTC clock: 12:00:01, 12:10:01, 12:20:01. Each tick starts what was due since the last one.

**A crumb starts at the first tick after its due time.** What is due at a full interval, such as every 10 minutes or at a full hour, starts within seconds. Anything else starts at most one interval later. The interval is a setting:

```csharp
builder.Services.Configure<TimeEventsSettings>(settings => settings.SchedulingInterval = TimeSpan.FromMinutes(1));
```

One minute is also the shortest one, unless `ReminderOptions.MinimumReminderPeriod` of Orleans is changed. With a shorter one the silo does not start. A changed interval takes effect at the first tick after the change. One that is too short is not taken: the old one stays, and the log has a failed tick at each interval until the setting is right. Until all silos have the new one, for example during a rolling update, the interval can change back and forth. No occurrence is lost by that.

**What was due while the cluster was down is skipped.** Each tick has a planned time, and the scheduler remembers the one of the last tick that ran. A tick runs what was due after that one, up to its own:

| The last tick that ran is | What it means | The tick starts what was due |
|---|---|---|
| the one before this one, or later | Nothing was lost | since the last tick |
| older, and a silo that is active now was already active at the lost tick | The cluster was up, but a silo crashed at a bad moment | since the last tick, but at most in the last two intervals |
| older, and no active silo was active then | The cluster was down | in the last interval |
| this one, or a little later | The tick was sent twice | nothing |
| more than an interval later | The clock was wrong and is right again | in the last interval |
| not known | The state is lost | in the last interval |

- What is skipped is logged as a warning with its time span.
- When the cluster is down only between two ticks, nothing is skipped. What was due in between starts at the next tick.
- The scheduler starts with the first silo that has `AddTimeEvents()`. What was due before that is not run.
- A silo counts as active from one minute after its start, because joining a cluster takes time, most of all after a crash. When the scheduler cannot find out which silos are active, it takes the cluster as down and logs a warning.
- An occurrence can start twice in rare cases: when the silo of the scheduler crashes after the crumbs of a tick started and before the tick was remembered, or when the grain storage fails twice in a row and the scheduler then moves to another silo.

**The time zone counts, also with daylight saving.** Without a `TimeZone` the expression is in UTC. The crumb always gets its due time in UTC, whatever the time zone of the event is.

- A time that daylight saving skips runs at the moment of the change.
- A time that comes twice runs once, the first time. An expression with an interval, such as `*/30 * * * *`, runs in both hours.

**The scheduler does not wait for the crumbs.** A slow one delays neither the others nor the next tick.

- Runs of one crumb can overlap, and they can come in any order. A crumb of every minute starts ten times at a tick of 10 minutes. A crumb that must not overlap itself sets `IsSingleAndSynchronized`.
- As with any start, the crumb waits in the memory of a silo until it runs, and a crash loses it.
- It does wait for the delegate of an event that is registered by hand, so this one should only start its work. No other tick runs until it ends, and a tick that waits longer than the response timeout of Orleans, 30 seconds by default, is lost.
- An event with a wrong expression or an unknown time zone, and a crumb that cannot be started, are logged with the key of the crumb and do not affect the others.

### Messages

```csharp
builder.Services.AddCrumble().AddCrumbs().AddMessageEvents(settings => settings.MaxDequeueCount = 3);
```

Each silo polls the queues of the crumbs in its own registry, from its start until it stops. A crumb without a `QueueKey` listens to the queue `messages`. The polling does not create queues, only a missing poison queue.

- **A message is deleted when all its crumbs succeeded.** When some fail, it comes again after `VisibilityTimeout`, and only those run again. `MessageProgressGrain` keeps which ones are left, with the key `{queue}:{message id}`. A message whose crumbs all succeed at once never touches the grain storage.
- **After `MaxDequeueCount` deliveries it goes to the queue `{queue}-poison`**, with its original body and without an end. A message that could expire before the next poll goes there after its first failure. The polling reckons with the longest pause and one response timeout, but not with a backlog in the queue.
- **Delivery is at least once.** A crumb can run again when a silo crashes, when the storage or the queue cannot be reached, and when it takes longer than the response timeout. In the first two cases the poison queue can get a message twice as well.
- **A silo that stops** receives no more messages and waits for the crumbs that run, as long as its shutdown allows. It waits only two seconds for each call to a queue or a grain storage that does not answer, so that the other grains get their time too. A grain storage that hangs keeps the silo until the end of its shutdown all the same, because Orleans waits for the grain that writes.

| Setting | Default | Meaning |
|---|---|---|
| `PoolingMinInterval` | 100 ms | The pause after a poll with messages. There is none after a full batch |
| `PoolingMaxInterval` | 1 minute | The pause doubles with each empty poll, up to this. So it is the longest time that a message waits for a silo without a running crumb of its queue. It also decides which messages could expire before the next poll: with 12 hours here, a message that expires less than 12 hours after its `VisibilityTimeout` goes to the poison queue after its first failure. The setting itself can be one day at most |
| `BatchSize` | the number of processors, at most 32 | How many messages of a queue run at the same time on a silo |
| `VisibilityTimeout` | 15 minutes | The time until a message with a failure comes again |
| `MaxDequeueCount` | 5 | The number of deliveries. One that cannot run the crumbs counts too, for example because the grain storage is down |

What to know before you use it:

- **A crumb has the time of `SiloMessagingOptions.ResponseTimeout`**, 30 seconds by default, and its wait for a free activation counts too. After that the run counts as failed, although it goes on, and the crumb runs again. For longer crumbs raise it, and keep `VisibilityTimeout` above it, or another silo receives a message whose crumbs still run. The silo warns about that when it starts.
- **A silo polls a queue again when all crumbs of its last poll have ended.** One long crumb holds up its queue on that silo, also when the poll had a single message. The other queues and the other silos go on.
- **A crumb that outlives the shutdown of its silo** takes the time from all other grains there, which are then not deactivated in an orderly way. When you raise `ResponseTimeout`, raise `HostOptions.ShutdownTimeout` with it.
- **A synchronised crumb gets the messages of all silos**, one at a time, and a crumb with several queues gets those of all of them. When they wait too long, make `BatchSize` smaller.
- **A silo knows only its own crumbs.** While a deployment adds a crumb to a queue, the old silos still delete messages that it never saw. A crumb that failed is not forgotten this way: a silo that does not have it leaves the message for one that does.
- **A `QueueServiceClient` with Base64** throws a whole poll away when one message is something else, and each message of it loses a delivery. Set `QueueClientOptions.MessageDecodingFailed`, and move such a message away there.

### Volumes

```csharp
builder.Services.AddCrumble().AddCrumbs().AddVolumeEvents(settings => settings.PoolingInterval = TimeSpan.FromMinutes(1));
```

A volume is a container of Azure Blob Storage, and its key is the name of the container. An event without a `VolumeKey` listens to the container `default`. The polling creates no container. Until one exists, each tick logs a warning. The crumb opens the blob with an [`IVolumeClient`](#volume-clients), which works in the volume of the event.

**A new blob starts its crumbs once.** One grain for each volume polls it for the whole cluster. A poll is a **sweep** over all blobs, and it has a span of time: from the end of the last sweep to the present, less the settling time. The next one goes on there. A crumb starts for a blob whose time is in the span:

| Crumb | The time that counts | It starts for |
|---|---|---|
| Default | `Creation-Time` | New blobs |
| With `IsSingleAndSynchronized` | `Last-Modified` | New and changed blobs. Several changes between two sweeps start it once |

Each blob is in the span of one sweep, wherever its name is and however long the sweep takes. So nothing is remembered for each blob, and the state of a volume is as small for millions of them as for ten.

- **The first start** remembers the time. What is in the volume before is not new.
- **An outage makes the next span longer.** What came while no silo ran starts afterwards. This is different from time events, which are skipped when no silo runs.
- **The times are the ones of the storage.** The clock of a silo counts only at the first start. When it was ahead of the storage then, blobs from before that time start nothing. When it was behind, blobs from shortly before the start count as new. Only a time that the storage has not reached at the first sweep is noticed: that sweep logs a warning, and the next one goes on from the time of the storage, less the settling time, because no sweep has looked at younger blobs yet.
- **A state that is lost** counts as a first start, with a warning when the reminder of the volume is still there. When both are gone, for example with one Redis for both, nothing tells it from a first start.
- **A blob that stands for a folder** in an account with a hierarchical namespace is skipped.

| Setting | Default | Meaning |
|---|---|---|
| `PoolingInterval` | 10 minutes | The time between two sweeps. One minute is the shortest, unless `ReminderOptions.MinimumReminderPeriod` of Orleans is changed. A changed interval takes effect at the first tick after the change |
| `SettlingTime` | 30 seconds | A younger blob waits for the next sweep. It covers what a listing can miss: the clocks of a storage differ a little, and a listing takes some time |

A silo does not start with a setting that cannot work. So a crumb starts at the latest one interval, one settling time and the time of one sweep after the blob was created, and later still when a sweep takes longer than an interval.

**The path filter is a glob** over the whole path of the blob. `*` is any text without a `/`, `**` any number of folders, and upper and lower case differ. A part `*.*` is the same as `*`, so it also finds names without a dot. A `/` at the beginning is ignored, and one at the end means everything below.

- No filter, or an empty one, means every blob.
- The text before the first `*` is the prefix of the listing, so `invoices/2026/**/*.pdf` costs only the calls for that folder. All events of a volume share one sweep over their prefixes.
- A crumb whose events match a blob twice starts once.
- After the prefix, an empty part in the name of a blob is skipped: `in/*.txt` also finds `in//a.txt`.
- A filter with an empty part, `.` or `..` stops the start of the silo, and so does a key that cannot be the name of a container. The message names the crumb.

**A sweep goes page by page**, up to 5,000 blobs each. `VolumeSweeper` starts the crumbs of a page, lets the grain store the position, and lists the next page. When something goes wrong, the next tick goes on from the position:

| What happens | Result |
|---|---|
| The container does not exist, or the storage cannot be reached or does not answer for a minute | A warning. The next tick lists the page again, and nothing is missed |
| The storage refuses to go on with the listing | A warning. The sweep begins again, so crumbs that it has started start again |
| The position cannot be stored | A warning. The next tick first stores it, and nothing else starts until then |
| A silo stops during a page | The page is given up, and crumbs of it that have started start again. When it stopped while it was waiting for the storage, none has |
| A silo crashes | The crumbs of at most one page start again |
| A crumb cannot be started | An error with the key of the crumb and the path. The others go on, and nothing tries it again |

What to know before you use it:

- **Nothing waits for the crumbs or tries them again**, as with time events. The starts wait in the memory of the silo that has the grain until each crumb has its turn, so more silos do not make them faster: 10,000 blobs whose crumb needs 100 ms take 45 seconds on 24 processors. A crash loses the ones that still wait, and so does the stop of the last silo. To lose as little as possible, let the crumb only send a message to a queue. Such crumbs hardly wait, and the [polling of the queue](#messages) spreads the work over all silos and tries it again. The crumb that gets the message [names the volume](#volume-clients) of the path. A start that is lost before it has sent its message is still lost. When that must never happen, the application that stores the blob has to send the message itself, and to send it later when it stopped between the two.
- **A blob that is created empty and filled later** can start a default crumb while it is still empty. This is so for append blobs, asynchronous copies, `OpenWriteAsync` of the SDK, and uploads over SFTP or the Data Lake API. A crumb with `IsSingleAndSynchronized` can start for the empty blob too, but it starts again after the last change. So it must cope with an unfinished blob.
- **A blob that keeps changing** starts a synchronised crumb only at a sweep that finds it unchanged for the settling time. A crumb that changes its own blob starts itself again.
- **In an account with blob versioning** an overwritten blob has a new time of creation, so it starts every crumb again.
- **A blob that comes into the volume with its old times is not found**: a rename in an account with a hierarchical namespace, or an undelete.
- **Azurite differs from Azure.** It takes a blob that is overwritten in one piece as new, and it does not find an upload in blocks that takes longer than the settling time.
- **The grain knows only the crumbs of the silo it runs on.** So all silos that reference the package call `AddVolumeEvents()`, and `AddCrumbs()` for the same libraries. A silo without the volume or without `AddVolumeEvents()`, such as one of the old version during an update, logs a warning at its tick. The grain usually stays there until that silo stops, and the volume is not polled until then. Nothing is lost: the next sweep starts what came in between. When such a silo has the grain at the very first start, the first tick comes after the default interval of 10 minutes. When no crumb uses a volume any more, this warning stays, once per interval. When its crumb comes back, the sweep goes on from the last one, as after an outage.
- **A large volume costs calls.** A sweep over a million blobs has 200 of them. A longer interval or a filter with a prefix makes it cheaper.

### What a silo with events needs

- **The registration of the event**, next to `AddCrumble()` and `AddCrumbs()`: `AddTimeEvents()`, `AddMessageEvents()` or `AddVolumeEvents()`.
- **A default grain storage.** The grains below keep their state there, under the names in the table. A silo with events does not start without it. For messages, turn on `DeleteStateOnClear` in its options where it is off by default, as in Redis and Azure Table storage. Otherwise an empty record stays for each message that failed once.
- **Reminders**, for time and volumes. With Redis and Aspire these are `WithReminders(redis)` in the host and the package `Microsoft.Orleans.Reminders.Redis` in the silo. They are needed as much as the storage.
- **The client of the source**, for messages a `QueueServiceClient` and for volumes a `BlobServiceClient`, in the container of the silo. Without the one of the volumes a silo does not start when it has a crumb with a volume event. Without the one of the queues it does not start with `AddMessageEvents()` at all. The client of the queues needs the rights to read, process and add messages, and to create a queue when the poison queue does not exist. The one of the volumes needs the right to list blobs, and no `GeoRedundantSecondaryUri` in its options: the second location is behind the first one, so a listing from there can miss new blobs, and their crumbs would never start.

| Grain | Key | State |
|---|---|---|
| `TimeEventsSchedulerGrain` | `default` | `scheduling`: the planned time of the last tick |
| `MessageProgressGrain` | `{queue key}:{message id}` | `progress`: the crumbs that are left for the message |
| `VolumeEventPoolingGrain` | `VolumePooling:{volume key}` | `pooling`: the end of the last sweep, and the end, prefixes and next page of one that runs |

The polling grain of volumes refuses a key without its prefix. The Playground's silos have the storage and the reminders, both in Redis.

Orleans names the type of a grain after its class, and the state and the reminder belong to that type. The classes of the states are part of what is stored too, so grains and states stay in the projects of Orleans. So when a class in this table gets another name, its grain starts as for the first time, without a warning. The reminder of the old grain stays, and Orleans logs an error at each of its ticks until somebody deletes it.

## In one process: TickerQ

```csharp
builder.Services.AddTickerQ();
builder.Services.AddCrumble().AddCrumbs();

var host = builder.Build();
host.UseTickerQ();
host.Run();
```

Without a cluster, crumbs run as jobs of [TickerQ](https://tickerq.net/) in the process of the application. The crumbs are the same as on Orleans. Everything around the run is shared too: the executor, the middleware, the tracer, the journal and the volume clients. This chapter has what differs.

**The version of TickerQ is 10.4.0, and it has to stay so.** It is the last one under an open-source license (MIT or Apache-2.0). From 10.5.0 on, a build needs a license certificate, and TickerQ must not be part of a development framework that is given to others. So the packages are pinned exactly, in `TickerQ` and in `TickerQ.Utilities`: a newer store or dashboard needs a newer `TickerQ.Utilities`, and with the pin the restore fails with `NU1107`. Take version 10.4.0 of that package too. Do not follow the hint of the error to reference a newer `TickerQ.Utilities`: then only the warning `NU1608` is left, and `AddTickerQ()` fails at the start with a `MissingMethodException`.

### How a call runs

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Runner as TickerQCrumbRunner
    participant Q as TickerQ
    participant CE as CrumbExecutor<br/>(Runtime.Core)
    participant Crumb as your class

    Caller->>Runner: call by an executor or the flow client
    Runner->>Runner: check the key and the types, write the request as JSON,<br/>take a place in the order of the calls
    Runner->>Q: add a job with the id of the run
    Q-)Runner: start the job on a worker
    Runner->>Runner: take the open call with this id, wait for its turn
    Runner->>CE: run the crumb under the context of the request
    CE->>Crumb: through the middleware chain
    Crumb-->>CE: output or exception
    CE-->>Runner: done
    Runner->>Runner: copy the output, give the next call its turn
    Runner-->>Caller: output or failure
    Runner->>Q: delete the job
```

- **Each crumb is one function of TickerQ**, named by its key, so the dashboard shows the jobs by the names of the crumbs. The functions are registered at the start. An application whose own function has the key of a crumb does not start.
- **Each call and each start is one job.** The job of a start that waits is there too. A job is deleted when its crumb has ended, because a store keeps each one otherwise. So the dashboard shows what runs or waits. What has run is in the [journal](#the-journal).
- **A job is only a signal.** The open calls are in the memory of `TickerQCrumbRunner`, and the first start of a job takes its call. With a database, TickerQ can start a job twice, or start one that was interrupted by the end of an earlier process. The second start of a job does nothing. A job without an open call is deleted, and its crumb does not run. The log says so, but not for the copy of a job of this process, which the dashboard can make. So a crumb cannot be started from the dashboard either, and not stopped: Cancel there has no effect, because a crumb gets no `CancellationToken`, and a crumb whose job is deleted runs on.
- **TickerQ never learns of a failure**, because it would try the crumb again. A failure goes to the caller, the log and the journal, as on Orleans. So the log of TickerQ itself says `Success: True` for each job, also when its crumb failed.
- **A call from outside works from the start of the application to its stop.** Before, after, and while somebody has stopped TickerQ, it is an `InvalidOperationException`. The same goes for `TickerQStartMode.Manual` until TickerQ is started. The events take nothing in this time.
- **A call has no limit of time.** On Orleans a caller gives up after the response timeout.
- **A job is not part of a transaction of the caller.** With a database and an ambient transaction, the crumb would not see its own job otherwise.

### The order of calls

**A synchronised crumb has one lane for each context key.** The calls take their places when they are made, and run one after the other. This reaches as far as the process.

**A call that would wait for itself fails at once.** A synchronised crumb that calls itself, directly or by other crumbs, would wait for its own end, and no timeout would end it. The `InvalidOperationException` names both crumbs, and it is in the log too. This is also so when the crumb does not await the call, because nobody can see that. On Orleans such a call runs after the crumb has ended. Start the crumb instead: a start is never refused, and it waits for its turn.

**The wait can have a limit.** An event that gives up after a while sets `CrumbExecutionContext.TurnLimit`, as the messages do. A crumb that has not begun by then does not run for this call, and the call is a `TimeoutException`. This is also so when nothing but busy threads has held it up. One that has begun goes on, and the calls that it makes have no limit.

**Many starts wait.** Of one crumb that is not synchronised, at most `TickerQCrumbSettings.MaxRunningStarts` starts run at the same time under one context key, by default the number of processors. Without this limit, 5,000 new files would be 5,000 crumbs at once.

**Calls that somebody waits for have no such limit**, because it could make crumbs wait for each other for ever. This is no problem for crumbs that `await`. Crumbs that block hold threads that the jobs of TickerQ need too: 500 of them, called at once and each waiting for a call of 50 ms, took 90 seconds on a computer with 24 processors. As on Orleans, `ThreadPoolMinThreads` in the project of the application helps, or crumbs that return a task.

### Inputs and outputs as JSON

A crumb and its caller never share an object: the input goes through the JSON of the request, and the output is copied the same way. The rules of the [journal](#what-cannot-be-stored) apply. What is written is read again and compared, and a value that would lose something is a `NotSupportedException` of the call, with the reason and what helps. An input is checked before the crumb runs, and an output at its end.

- **More arrives than in the journal**: a member with a private setter, and each member with the `[Id]` of Orleans, also when it is private or has `[JsonIgnore]`. So no member that Orleans carries is lost.
- **JSON has to be able to create the object.** Orleans needs no constructor for that. Here the type needs a public one, or a private one with `[JsonConstructor]`. When it has several ones and none without parameters, this attribute has to say which one counts. Each parameter needs the name of a member. Otherwise the call is refused.
- **A value that is declared as `object`** arrives when it is of one of the types for the [properties of a context](#the-contract-of-a-call), and is refused otherwise. A key of a dictionary without the type of its keys, such as an `IDictionary`, has to be a `string`.
- **A collection is its items.** One with members of its own, or with another comparer than the default one, is refused. What an interface for collections asks for is no such member, like the `Count` of an `ICollection<T>` that nobody can set from outside. Neither is a `Capacity` that is not an auto property, because lists calculate it. A query, as of Entity Framework, and what a method with `yield return` gives are their items too. So a class of your own that is a query, or has a `Capacity` with a field that you have written, needs a converter when it has more to carry. Without one this part is lost without an error.
- **A class that implements the interface of a collection itself** may have one private member with an `[Id]`, the one with its items. With more, or with a public one, it needs a converter, because nobody sees whether they are data.
- **A collection that is declared as an interface** arrives as a `List`, a `HashSet` or a `Dictionary`, or as their immutable kind. So a set that is declared as `ICollection<T>` is refused, because the crumb could add an item twice. The same goes for a sorted collection that is declared as `ISet<T>`, `IDictionary`, `IDictionary<TKey, TValue>`, `IImmutableSet<T>` or `IImmutableDictionary<TKey, TValue>`, because the items would not be sorted any more. Declare them as what they are.
- **Objects that refer to each other** in a circle, or one object that is there twice, need `ReferenceHandler.Preserve` in the options. Without it a circle is refused, and an object that is there twice arrives as two. The option counts for all crumbs, and with it a constructor cannot take objects or lists. So records that have them need `init` or `set` properties then, or a converter.
- **Nothing reports what is private** or has `[JsonIgnore]`, when it has no `[Id]`. It is missing on the other side.
- **The build warns with `CRUMB0016`** about a type that no JSON can carry, such as a `Stream`, a delegate, a `CancellationToken` or an array with several dimensions.

`TickerQCrumbSettings.SerializerOptions` are the options. Add to them, for example a converter:

```csharp
builder.Services.Configure<TickerQCrumbSettings>(settings => settings.SerializerOptions.Converters.Add(new MoneyConverter()));
```

**The models need no attribute.** Ones that have `[GenerateSerializer]` and `[Id]`, because they run on Orleans too, need only the package `Microsoft.Orleans.Serialization.Abstractions`. The global `using Orleans` comes with the package of the silo, so the project needs `<Using Include="Orleans" />` when its files rely on it.

The flags and properties of the context travel in the request too. A property has to be a `string`, a `bool`, a number, a `char`, a `Guid`, or one of the types for dates and times. Another type is a `NotSupportedException` of the call.

### The stop

The application waits for all crumbs that run or wait, as long as `HostOptions.ShutdownTimeout` allows, 30 seconds by default. The events settle first what they have taken. Then the services stop that were registered after `AddCrumble()`, and the web server, whose last requests can still call crumbs. Only after that nothing new comes from outside, and only the crumbs that run can call and start others. All of this uses the same time. When it is over, no waiting crumb begins any more, and a warning has the number of the ones that are lost.

TickerQ does not wait for its jobs. So the service of Crumble has to stop first, and this is why `AddTickerQ()` comes before `AddCrumble()`, which checks it. With `HostOptions.ServicesStopConcurrently` all services stop at once. Then the wait is one step earlier, and calls from outside are refused as soon as the stop begins. The ones of the events are not refused in either mode, until they have settled.

**A start is not durable**, as on Orleans, also when TickerQ has a database. After a crash TickerQ cannot tell a job that never ran from one that had done half of its work. So the next process deletes both and logs the keys and ids of their crumbs. It does not know whether the earlier one has really ended, or how far a crumb has come, so the warning only says what is possible. Jobs under a machine name that does not come back, as in a container, stay in the database until somebody deletes them.

### Events in one process

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTimeEvents().AddMessageEvents().AddVolumeEvents();
```

The events begin when the application has started. They stop together, whatever the order of their registrations is: the first one that stops gives the signal `EventSources.Stopping` to the others, and so does the application with `IHostApplicationLifetime.ApplicationStopping`. From then on they take nothing more, and the messages that are in work are finished first. Without the common signal a volume could start crumbs while the messages wait, until the time of the shutdown is over, and these crumbs would be lost. The first one that stops also gives the signal of the application when an event has work, because `IHost.StopAsync()` does this only after the events have settled, and a crumb that waits for this signal would hold up the stop. It does not wait for the code that listens to the signal, which can take long. No grain, no storage for grains and no reminder is needed, only the client of the source: a `QueueServiceClient` or a `BlobServiceClient`, and only when a crumb has such an event.

| | On Orleans | On TickerQ |
|---|---|---|
| **Time**: when a crumb starts | At the next tick, 10 minutes apart by default | When it is due |
| **Time**: what was due while nothing ran | Skipped, but for the last interval | Skipped. After a pause of the process, such as a computer that was asleep, the last 10 minutes are made up for, and a warning has the rest |
| **Time**: a wrong expression or time zone | A warning at each tick | One warning at the start |
| **Messages**: the time a crumb has | `SiloMessagingOptions.ResponseTimeout` | `VisibilityTimeout`. The wait of a synchronised crumb for its turn counts too. After it the run counts as failed with a warning, and the message comes again. A crumb that has begun goes on, and one that has not does not run for this delivery |
| **Messages**: which crumbs are left after a failure | In the grain storage | In memory. After a restart all crumbs of the message run again, and so they do in another application that shares the queue |
| **Messages**: what goes to the poison queue after its first failure, because it could expire before the next poll | With the defaults, a message that had 16.5 minutes left when it was received | With the defaults, one that had 31 minutes left: the `VisibilityTimeout` counts twice, because a crumb can hold up the next poll for so long |
| **Volumes**: the position of a sweep | In the grain storage | In the blob `{application name}/{volume key}.json` of the container `crumble-volume-events`, in the same account |
| **Volumes**: when a sweep runs | At the ticks of a reminder, at least one minute apart | At the start, and then at each interval, which can be any time above zero |
| **Volumes**: the begin at the first start | The time of the silo | The time of the application or of the storage, the earlier one |

- **The schedules of TickerQ are not used.** They know one time zone for the whole application, and another dialect of CRON. The dashboard does not show the events, only the jobs that they start.
- **While somebody has stopped TickerQ, the events take nothing.** When it runs again, the messages go on at once, the volumes within a second and the time events within 30 seconds, with what was due in the last 10 minutes.
- **A message whose crumb outlives the `VisibilityTimeout`** comes again while this crumb still runs, so both runs can be at work at the same time. When the first one fails later, this is a second warning. So make the setting longer than the longest crumb, with its wait for its turn.
- **The container `crumble-volume-events` is created** when it is missing, so the client needs the right to do that, and to read and write there. Two applications with one account need different application names, `IHostEnvironment.ApplicationName`. A new name is a first start: what is in the volumes then is not new.
- **A position that cannot be read does not stop the application.** When the storage does not answer or refuses the access, a warning names the container, and the next interval tries again. No crumb of the volume starts until then. When the blob is damaged, the volume begins as at a first start, also with a warning.
- **A page that is not finished when the application stops** is given up. Its crumbs that have started start again at the next start, as on Orleans.
- **A change of the clock** does not start an occurrence twice. When it is set back by more than 10 minutes, the events go on from the new time, with a warning. The schedule reads the `TimeProvider` of the application, if it has registered one.
- **An event registered by hand** whose `Executor` never ends stops all time events, or the volume that it listens to. So it should only start its work.

### Only one instance

Nothing tells two instances of an application about each other. Each one would run every time event and sweep every volume, and a synchronised crumb could run in both. Only a queue can be shared, because it hides a message from the others. An application that has to run more than once belongs on Orleans.

An update that starts the new process before the old one has ended makes two instances for this time. The other order has a price too: time events that are due in between are skipped.

**Two instances must not share a database of TickerQ**, not even for this time, and not when they only share a queue. At its start TickerQ takes back the jobs that run under its machine name, also the ones of the other instance, and it can also take a job that the other one has just added. Here the job has no open call, so it is deleted with a warning. A crumb that has begun still runs to its end in its own process. So does one that waits for its turn, when its own process has started the job already. But when the job was taken before that, the call waits forever, and for a synchronised crumb so do all later calls with this context key. Only the ones of message events give up after the `VisibilityTimeout`, and their messages can end in the poison queue. Nothing prevents this, because the process cannot tell such a job from one that a crash has left. Each instance needs a database of its own, or the default store in memory.

## Volume clients

```csharp
builder.Services.AddCrumble().AddCrumbs().AddBlobVolumes();
```

A crumb that takes an `IVolumeClient` reads and writes entities, whatever store is behind it. `AddBlobVolumes()` makes Azure Blob Storage the store of all volumes, with the `BlobServiceClient` of the application. The key of a volume is the name of its container, as for the [volume events](#volumes), and nothing creates the container.

```csharp
public class ScanCrumbs(IVolumeClient volume)
{
    [Crumb, VolumeEvent(VolumeKey = "scans", PathFilter = "in/*.json")]
    public async Task Received(string path)
    {
        var scan = await volume.GetModel<Scan>(path); // null when somebody has deleted it
        …
    }
}
```

Without a store, a crumb that takes a volume client is not created, and the error names the missing call. An application that wants to store nothing registers the `NullVolumeClientFactory`.

**A path is the name of the entity in its volume.** It is taken as it is, so a path from an event or from `GetItems` opens its own blob. The context key does not change it: crumbs of all keys see the same entities, and a path that one crumb passes to another stays right.

| Method | Good to know |
|---|---|
| `GetContent` | `null` when the blob does not exist. The stream can seek, and it is of one version: when the blob changes while it is read, the reader gets the rest of the old version or a `RequestFailedException` (412), never a mix |
| `WriteContent` | From the current position of the stream. It replaces a blob. A stream that can seek, is not empty and stands at its end is an `ArgumentException`, because it was most likely not set back after it was written |
| `GetModel` | The default of the type when the blob does not exist, so ask for an `int?` and not for an `int`. A blob that is not JSON is a `JsonException`, and so is the JSON value `null`, unless the type has a value for it, as `JsonElement` does |
| `WriteModel` | JSON in one piece: a model that cannot be serialised leaves the old blob as it was |
| `GetItems` | The paths of all blobs that start with the text, also in the folders below. `in/` is a folder, `in` also finds `inbox/a.txt`, and an empty text finds everything |

None of these calls needs the turn of a grain. So code that holds the turn can block for them, such as a constructor, where it would wait forever [for a crumb](#waiting-for-a-call). There it reads a listing with `ToBlockingEnumerable()`, because `ToArrayAsync()` and the like need the turn.

`VolumeSettings.SerializerOptions` has the options for models: `AddBlobVolumes(settings => settings.SerializerOptions = MyJson.Default.Options)`. By default the names are in camel case. Your options replace the defaults, so a `JsonSerializerContext` keeps these names only with `[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]`. Without it, the models that are already stored are read with empty properties, and without an error.

**Which volume a client works in.** The first of these that is there:

1. the `VolumeKey` of its volume context,
2. the volume that started the chain of crumbs. The polling puts its key into the property `#Crumble.Exec.VolumeKey`, which travels along the chain with the other properties,
3. `default`.

**A crumb that needs a certain volume or folder** takes an `IVolumeClient<TContext>`. This is also how an application keeps the entities of its context keys apart:

```csharp
public class TenantInvoices(ICrumbExecutionContextProvider crumb) : IVolumeContext
{
    public string? VolumeKey => "invoices";

    public string? RootPath => $"tenants/{crumb.GetExecutionContext().ContextKey}";
}

public class InvoiceCrumbs(IVolumeClient<TenantInvoices> invoices)
{
    [Crumb]
    public Task Save(Invoice invoice) => invoices.WriteModel($"{invoice.Id}.json", invoice);
}
```

All paths of this client are below its `RootPath`, and the ones that `GetItems` gives too. The context comes from the services of the crumb, or is created with them when it is not registered. It is read once, when the client is created. It cannot need its own client, also not through one of its services: such a crumb is not created, and the error names the context.

What to know before you use it:

- **A crumb with a file of its own names the volume of it**, also when that is `default`. With a plain client the same crumb writes into the volume `scans` when a volume event of `scans` has started its chain, and into `default` when a time event has.
- **A path in a message has lost its volume.** A crumb with a message event works in `default`, or in the volume of its context. So a volume context goes with the advice to do the work of a [volume event](#volumes) in such a crumb:

  ```csharp
  public class Scans : IVolumeContext
  {
      public string? VolumeKey => "scans"; // the volume of the event that has sent the path

      public string? RootPath => null; // the path of an event starts at the container
  }

  public class ScanWork(IVolumeClient<Scans> scans)
  {
      [Crumb, MessageEvent(QueueKey = "received-scans")]
      public async Task Process(string path) { … }
  }
  ```

- **Do not take a volume client in a singleton, or in a grain that is not a crumb.** The clients are scoped, because each belongs to one crumb. A singleton would keep the volume and the folder of the first one for all others. As with a scoped context provider, the container refuses it only with scope validation, which is on by default only in the environment Development. A grain that the application wrote itself lives longer than one call too, and nothing refuses a client there: it would work in the wrong volume. Let it call a crumb, or create a client in each call with `IVolumeClientFactory.CreateClient(contextProvider.GetExecutionContext())`.
- **No part of a `RootPath` can be empty.** `tenants/`, for a tenant without a key, is an `ArgumentException` and not the folder of all tenants. So is an empty text: only `null` is the whole volume. The folder of the key `a/x` is inside the one of `a`, so a key that names a folder must not have a `/`.
- **Some paths are refused** with an `ArgumentException`, because the storage or its SDK would open another blob for them: a path with a `\`, or with a part that ends with a `.`, such as `..`. So a context key such as `../b` cannot leave the folder `tenants` above. A name with a `/` at one of its ends needs `BlobClientOptions.TrimBlobNameSlashes = false` in the options of the `BlobServiceClient`. A listing and a volume event can give such a name, for example the blob `in/a/` that some tools create for a folder. An account with a hierarchical namespace takes several slashes in a row for one, so there `in//a.txt` opens `in/a.txt`, and a listing of `in//` gives nothing.
- **A chain that writes into the volume that started it** starts itself again when the filter of the event matches.
- **Two crumbs that write the same path at the same time** can get an `InvalidBlockList` error when their streams cannot seek or have 256 MB or more. The blob then has the whole content of one of them. Models are not affected.
- **An append blob or a page blob of another program** can be replaced only by content that goes up in one request: a model, or a stream that can seek and is smaller than 256 MB. Other content gets the error `InvalidBlobType`, and the old blob stays.
- **The client needs the rights** to read, write and list blobs.
- **An emulator behind a host name** needs its default port 10000. With another one the SDK takes the account for the container, so the client is refused.

## Observability

| Signal | Source | Details |
|---|---|---|
| Traces | `ActivitySource` named `42.Crumble` | Spans for context creation, which the host writes, and for instantiation, execution and events. On TickerQ also one for each job, `crumble.crumb.job`, which begins before the wait for its turn |
| Metrics | `Meter` named `42.Crumble` | `crumble.crumbs` and `crumble.events` count each run of a crumb and of an event once, with the tag `outcome`. `crumble.crumb.duration` has a phase tag |
| Logs | `ICrumbTracer` (`DefaultCrumbTracer`) | Exceptions, also the ones of the journal, with crumb key, execution id and context key |
| Journal | `IJournalClient` | Optional, per execution; the [provider for Azure Storage](#the-journal) records state, duration, event, input and output |

**The outcome of a run** is `failure` when `context.Exception` is set at its end, and `success` otherwise. The journal uses the same rule.

- `CrumbExecutor` sets the exception when the crumb fails, or when only its middleware does, and clears it each time the crumb starts. So a crumb that a middleware runs again is one run with its last result.
- A middleware that handles a failure sets the exception to `null`. If it only hides the failure from the caller, the run is still a failure.
- A run whose crumb class, middleware, or tracer with its journal cannot be created is a failure in the metric and the log. It is not in the journal, because it never got that far. So a journal should connect to its storage when it records, not when it is created.
- For message events, each run of a crumb counts once in `crumble.events`, with its own outcome. A message that cannot be deleted is an error in the log, and no failure of its crumbs. The id of the message is on the span, not in the metric.
- A time or a volume event is a success when its crumb was started. How the crumb ends is in `crumble.crumbs`, the log and the journal.
- The path of a blob is on the span of the volume event, not in the metric, and the key of the volume is in both. Each sweep is one entry in the log: how many blobs it listed, how many of them were new or changed, and how many crumbs it started. It is information when one of the listed blobs was new or changed, also when no filter matches it, and debug otherwise. After a restart in the middle of a sweep it has only the pages since then. There is no entry when the end of a sweep cannot be stored, only a warning, and none when the last sweep ended less than one settling time ago.

**The crumb waits for the journal.** It starts when its beginning is recorded, and its caller gets the answer when its end is, so the end never comes before the beginning. The wait for the beginning is part of the phase `total`, not of `execution`. The wait for the end is in no phase.

- A record that fails is an error in the log, with the id of the execution. It changes neither the result of the crumb nor the metric.
- `JournalGuard` limits the wait, for all crumbs of a silo or an application together. A record that takes longer than its `Timeout`, 5 seconds by default, counts as failed. The log has the timeout, and a warning with the cause when the record fails later.
- After such a record, or one that fails after half a second or more, the journal gets no other one for the time of `Pause`, 10 seconds by default. The crumbs that start meanwhile do not wait, and each logs an error. Then one record tries the journal again, and only its answer ends the pause. Without the pause the waits would add up in chains, loops and queues of crumbs, until their callers time out.
- So one record that is too slow costs the records of the next 10 seconds on that silo, also when the journal answers others. A journal that saves its records but needs seconds for each makes no pause, and its waits do add up. Give it a shorter `Timeout`.
- To change the limits, register a guard of your own: `services.AddSingleton(new JournalGuard { Timeout = …, Pause = … })`.
- The limit works only for a journal that waits asynchronously. One that blocks its thread holds the crumb.
- Without a recorded beginning the end is not sent, and in a pause no end is. When the storage saved the beginning but the journal gave up waiting for its answer, or when the end was not recorded, the record stays in the state `Executing`, and the log has the error.

**Crumbs that call each other are one trace** when the silos and the client use the Orleans `AddActivityPropagation()` and the application `AddCrumbleTracing()`. Orleans passes a trace on only while something listens to its source `Microsoft.Orleans.Application`, which `AddCrumbleTracing()` adds. With the source `42.Crumble` alone, each span of a crumb starts a trace of its own. On TickerQ nothing but `AddCrumbleTracing()` is needed, because the job takes the trace along.

## The journal

`AddTableJournal()` records each run of a crumb in the table `Crumbs` of an Azure storage account. It also stores all inputs and outputs, as blobs of JSON in the private container `crumble-journal`:

```csharp
builder.Services.AddSingleton(new TableServiceClient(connection)); // or builder.AddAzureTableServiceClient() of Aspire
builder.Services.AddSingleton(new BlobServiceClient(connection));  // or builder.AddAzureBlobServiceClient()
builder.Services.AddCrumble().AddCrumbs().AddTableJournal();
```

To record only the state, the duration and the event of each run, turn the full store mode off. The application then needs no `BlobServiceClient`:

```csharp
builder.Services.AddCrumble().AddCrumbs().AddTableJournal(static settings => settings.IsFullStoreEnabled = false);
```

| `TableJournalSettings` | Default | Meaning |
|---|---|---|
| `IsFullStoreEnabled` | `true` | The full store mode: stores the inputs and outputs of all crumbs |
| `MaxPayloadSize` | `null` | The largest input or output that is stored, in bytes of its JSON. Each is measured alone. `null` is no limit of the size, but the [time](#how-long-an-upload-can-take) is limited |
| `SerializerOptions` | Already configured | How an input and an output become JSON. Add to the options, for example a converter |

> **The journal stores everything**, also personal data and secrets that are in an input or an output. Nothing is found or hidden. The development team is responsible for this data: for who can read the storage account, for how long it is kept, and for what goes into the models. `[JsonIgnore]` on a property keeps it out of the journal.

**The host creates the table and the container** when it starts, before its silo runs a crumb. When this fails, it is a warning in the log, and the host starts all the same, after 30 seconds at most. Then it is tried again every 30 seconds for 15 minutes. A wrong setting, or a missing `BlobServiceClient` in the full store mode, does stop the host. A client that `AddAzureClients()` registers with a name does not count.

**The rights.** The application writes rows and blobs (`Storage Table Data Contributor`, `Storage Blob Data Contributor`). Without the right to create a table or a container, create both yourself, the container without public access. The journal does not change a container that is already there. Without the table nothing is recorded, and without the container the runs are recorded without their inputs and outputs. The warnings at the start and after 15 minutes then stay. They mean nothing when this right is the error in them. Another one, such as a storage that cannot be reached, can also keep the runs out of the journal.

### What a row has

| Column | Content |
|---|---|
| `PartitionKey` | The day in the id of the run, in UTC, such as `2026-12-27`. A start can wait, so the run itself can be later |
| `RowKey` | The id of the run, which `StartCrumbAsync` returns and the log has for a failure |
| `CrumbKey`, `ContextKey` | Which crumb ran, and under which context key |
| `VolumeKey` | The volume that started the chain of crumbs, or nothing. A path in the input is right only in it |
| `EventType`, `EventId` | The event that started the chain, or nothing. All crumbs of a chain have the same |
| `State` | `1` while the run goes on, `2` completed, `3` failed |
| `ExecutionStartedUtc`, `ExecutionDuration` | The duration includes the record of the beginning, but not the output |
| `InputState`, `InputType`, `InputSize` | What became of the input, its .NET type, and the bytes of its JSON. The same three are there for the output |

| Event | `EventType` | `EventId` |
|---|---|---|
| Time | `time` | Key of the crumb with the event, and the time that was due: `Reports.Send/2026-12-27T10:15:00.0000000Z` |
| Message | `message` | Queue and id of the message: `orders/5f1c…` |
| Volume | `volume` | Volume and path of the blob: `documents/in/a.txt` |

The path of a blob is in the row also without the full store mode, so keep personal data out of the names of blobs.

| `CrumbPayloadState` | Meaning |
|---|---|
| `0` `None` | The crumb has no input or output, the value was `null`, or the run has not completed |
| `1` `NotEnabled` | There was one, and the full store mode was off |
| `2` `Stored` | It is in the blob `{day}/{id}/input.json` or `{day}/{id}/output.json` |
| `3` `TooLarge` | It is larger than `MaxPayloadSize`. Nothing of it is stored |
| `4` `NotSerializable` | It cannot become JSON. The log has the reason |
| `5` `Failed` | The storage refused it or did not take it in time. The log has the error. When the Azure SDK was repeating a request that failed, this is only a timeout, and the log of the SDK (event source `Azure-Core`) has the cause. In rare cases the blob is there all the same |

- **The input is taken before the middleware and the crumb run**, because both can change it.
- **A failed run has no output**, also when a middleware failed after the crumb had one.
- **A payload that fails never costs the record of its run.** Only making its JSON has no limit of time: a property that never returns holds the crumb.
- **To find runs in a tool** such as the Azure Storage Explorer, filter by the day and then by the crumb or the event: `PartitionKey eq '2026-12-27' and EventId eq 'orders/5f1c…'`.

### Reading a run, and starting it again

`TablesJournalReader` finds a run by its id, or lists the runs of a day. `AddTableJournal()` registers it. A host that only reads calls `AddTableJournalReader()` instead, which creates and records nothing. It needs the `TableServiceClient`, and the `BlobServiceClient` to read inputs and outputs, but not `IsFullStoreEnabled`. When the journal has other `SerializerOptions` than the default, such as a converter, the reader needs the same: `AddTableJournalReader(settings => settings.SerializerOptions.Converters.Add(…))`. With different ones, reading is an `InvalidOperationException`, or gives another value without an error.

```csharp
var run = await journal.FindRunAsync(id) ?? throw new KeyNotFoundException($"The run {id} is not in the journal.");
var input = await journal.ReadInputAsync<Order>(run);
```

- `FindRunAsync` returns `null` when there is no record of the id: the run has not started yet, its beginning was not recorded, or the id is of something else. An id that is not a GUID of version 7 is an `ArgumentException`.
- Reading an input or an output is an `InvalidOperationException` when it is not there: for any state but `Stored` and `None`, for a blob that was deleted, and for the output of a run that has not completed. With `None` it is the default of the type.
- **Ask for the type that the run had**, which is in `run.Input.Type`. The one that the crumb declares can be a base class. Reading that is no error when the derived class adds nothing, but you get another object.
- It is also an `InvalidOperationException` when the document does not fit the type, and when a part of it would be lost or different. The order of a set, or of a list that its own type sorts, is not a difference. `ReadInputAsync<JsonElement?>` gives any document as it is.

A part would be lost or different in these cases:

| In the type | What helps |
|---|---|
| A property with a private setter: JSON shows it but cannot set it | `[JsonInclude]` on the property |
| A collection without a setter | An `init` setter, or a parameter of the constructor with the same name |
| A computed value that depends on the time | `[JsonIgnore]` on the property |
| `Stack<T>`: JSON turns it around | Another collection, or a converter |
| `ImmutableHashSet<T>` of a class without `Equals()`: its order is random | `HashSet<T>` |
| A dictionary with local times as keys, read on a host in another time zone | `DateTimeOffset`, or times in UTC |

`[JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]` helps a collection without a setter only when it starts empty, can be added to, and its class has a constructor without parameters. Anywhere else the attribute can make the whole input `NotSerializable`.

**To start a crumb again with the same input**, start it under the same context key and in the same volume, outside of a crumb:

```csharp
var context = new CrumbExecutionContext { ContextKey = run.ContextKey };

if (run.VolumeKey is not null)
{
    context.Properties[VolumeKeys.PropertyName] = run.VolumeKey;
}

using (RunningCrumbContext.Enter(context))
{
    await flow.StartCrumbAsync(run.CrumbKey, input);
}
```

`flow` is the injected `IFlowClient`. An application with a context provider of its own gets the key of the run only when this provider [derives from the default one](#dependency-injection). When the input is a value and the crumb declares another type for it, such as `int?`, name the declared one: `flow.StartCrumbAsync<int?>(run.CrumbKey, input)`.

This is a new run with a new id, and it does all its work again. Only the application knows whether this is safe. The input does not bring everything back: private members and what has `[JsonIgnore]`, the comparer of a dictionary or a set, and the type of a value that is declared as `object`. The journal does not have the other flags and properties of the context.

### What cannot be stored

These inputs and outputs are `NotSerializable`:

- An object in a list or a property that is of a **derived class**, when its base class does not list it **with a name**: `[JsonDerivedType(typeof(Circle), "circle")]`. The JSON would miss what the class adds, or which class it was. A fallback to the base class does not count. The input itself can be of a derived class.
- Objects that refer to each other in a circle, more than 64 levels, streams, dictionaries with a class or a tuple as the key, and a class with a field and a property of the same name.

Some types become JSON without all of their content, and nothing reports it when it is stored: `BigInteger`, `NameValueCollection`, and what a class adds to the collection that it derives from. Add a converter for them.

An output that is computed when it is read, such as an `IEnumerable<T>` of LINQ, is computed for the journal too. Nothing limits this time.

By default the JSON is made with reflection. To do it without, set `SerializerOptions.TypeInfoResolver` to your `JsonSerializerContext`. It must know the type of each input and output, also `DateTime`, `MessageModel` and the collections that callers use.

The journal does not take over two of the options, because they change a value without a sign: `DefaultIgnoreCondition` and `DictionaryKeyPolicy`. It also writes a `null` or a zero that `[JsonIgnore(Condition = …)]` leaves out.

### How long an upload can take

An upload can take half of `JournalGuard.Timeout`, so 2.5 seconds by default. The row has the other half. Within this time 20 MB need a connection of about 64 Mbit/s for each upload.

- An upload that takes longer is given up, and the state is `Failed`. For the time of `JournalGuard.Pause`, the next ones are not tried. Inputs and outputs of more than 1 MB have a pause of their own, so a large one that is slow does not stop the small ones.
- For large payloads, give the guard a longer `Timeout`, or keep them out with `MaxPayloadSize`. The timeout is also how long a crumb waits for a table that hangs, so on Orleans it should stay well below the response timeout, 30 seconds by default.
- When the row fails after a slow upload, the pause is the one of the rows too.

### How much it costs and how much fits

- **Each run is two writes of a row, and each input and output is one write of a blob.** The crumb waits for them one after the other. 10,000 writes of blobs cost about 0.05 USD, those of rows much less. A blob of more than 4 MB is one write for each 4 MB, and one more.
- **A storage account records about 1,000 runs a second**, for all silos together: the runs of a day are in one partition of the table, which takes about 2,000 writes a second.
- **Nothing deletes old runs.** For the blobs, add a [lifecycle rule](https://learn.microsoft.com/azure/storage/blobs/lifecycle-management-overview) to the storage account with the prefix `crumble-journal/` and `daysAfterCreationGreaterThan`. A table has no such rule: delete the rows by their day.

## Local development

`Playground/Aspire.Host` is the entry point:

```bash
dotnet run --project src/Crumble/Playground/Aspire.Host/src
```

```mermaid
flowchart LR
    Aspire["Aspire.Host"]
    Redis[("Redis<br/>clustering, grain storage, reminders")]
    Storage[("Azurite<br/>queues of the message events,<br/>container of the volume events,<br/>journal")]
    Silo["Orleans.Silo<br/>3 replicas, Orleans dashboard"]
    Storage2[("A second Azurite<br/>with the same queues<br/>and container")]
    Single["TickerQ.Application<br/>the same crumbs in one process"]
    Dev["Development<br/>web client, GET /dev, POST /dev/messages,<br/>POST /dev/files, GET /dev/runs"]

    Aspire --> Redis
    Aspire --> Storage
    Aspire --> Silo
    Aspire --> Dev
    Silo --> Redis
    Dev --> Redis
    Dev -- "grain calls" --> Silo
    Dev -- "messages, files, runs" --> Storage
    Silo <--> Storage
    Aspire --> Single
    Aspire --> Storage2
    Single <--> Storage2
```

- `GET /dev` calls `IChainedCrumbsFirstGrain`, which calls the second crumb through its executor.
- `POST /dev/messages` sends the body of the request to the queue `messages`, which has two crumbs.
- `POST /dev/messages/failing` sends it to `failing-messages`. One of its crumbs succeeds and never runs again. The other one always fails, and the message is in the queue `failing-messages-poison` after about a minute.
- `POST /dev/files/{path}` saves the body as a blob in the container `default`. Its crumb starts within about a minute, and prints the content.
- `GET /dev/runs` lists the runs of today from the journal, and `GET /dev/runs/{id}` shows one with its input and output. The silos write the journal in the full store mode.

`TickerQ.Application` compiles the same files with crumbs as the silos, as links, and runs them without Redis and Orleans. It has a storage account of its own, because both would take the messages of one queue. When it starts, it calls two crumbs, sends a message to its queue `messages` and puts a file into its container `default`. Its console, its journal and the traces in the Aspire dashboard show what becomes of them.

## Extension points

| To change | Implement or replace |
|---|---|
| Cross-cutting behaviour around crumbs | `IMiddlewaresProvider` |
| Where execution records go | `IJournalClient` |
| What the journal stores of a run | `TableJournalSettings` |
| How long crumbs wait for the journal | `JournalGuard` |
| How executions are logged | `ICrumbTracerFactory`, `ICrumbTracer` |
| Which storage a volume uses | `IVolumeClientFactory`, `IVolumeClient`. `VolumeKeys` and `VolumePaths` have the rules for volumes and paths |
| The context key of calls outside a crumb | A provider derived from `RunningCrumbExecutionContextProvider`, or in a silo from `OrleansCrumbExecutionContextProvider`, see [Dependency injection](#dependency-injection) |
| A new host | A new `Runtime.*` and `SourceGenerator.*` pair and its events, see [What a host has to do](#what-a-host-has-to-do) |
| How often the scheduler of the time events ticks | `TimeEventsSettings.SchedulingInterval`, on Orleans only |
| How inputs and outputs travel on TickerQ, and how many starts run at once | `TickerQCrumbSettings` |
| How often the volumes are polled | `VolumePoolingSettings.PoolingInterval` |
| A new source of events | A class that reads the event registry and calls the generated delegate: on each silo when the source shares its messages between readers, as a queue does, and otherwise a grain. In one process it is an `IHostedLifecycleService`, which asks `ICrumbHostState` before it takes something. It adds its work to `EventSources`, for which the host waits at its stop, calls `BeginStopAsync()` when it stops, and takes nothing more after the signal `Stopping`. It calls the delegate inside `RunningCrumbContext.Enter` with a new `CrumbExecutionContext` whose event is named by `SetEvent(type, source, id)`, so that the journal knows the event. During the stop a host can refuse a call whose context does not name an event. The [contract of an event](#the-contract-of-an-event) has the rest |

## What a host has to do

A host is where crumbs run. There are two: Orleans for a cluster, and TickerQ, which is the smaller example for a new one. The tests have another one, which runs crumbs in the process of their caller: its generator is in `SourceGenerator.Shared/testhost`, and its runtime in `SourceGenerator.Shared/test`. It shows how a host calls crumbs and how an event starts them. It is no template, because it does not keep the whole contract below: it has no retries, no storage, no order of calls and no spans of its own, and its events have no path filter and no metric.

The same crumbs have to do the same on each host. An application that moves to another one changes its package references and its infrastructure, but not its crumbs.

### The parts of a host

| Part | What it adds | What it shares |
|---|---|---|
| `Runtime.{Host}` | `AddCrumble()`, an `IFlowClient`, and the way from a call to the run of the crumb, which takes the context along. It creates the context of the run in a span `crumble.crumb.context-creation` | `Runtime.Core`. `AddCrumble()` registers its own services first and calls `AddCrumbleCore()` at the end |
| `SourceGenerator.{Host}` | A class with `[Generator]` that derives from `CrumbSourceGenerator`, and a `CrumbHost` | `SourceGenerator.Shared`: the project imports `SourceGenerator.Shared.props`, which links the source and sets the package up. A `Directory.Packages.props` next to `src` imports the one of `SourceGenerator.Shared`, which pins Roslyn 5.9 |
| `Events.{Kind}.….{Host}` | `AddTimeEvents()`, `AddMessageEvents()` and `AddVolumeEvents()` | For one process all of `Events.Time`, `Events.Message.AzureStorageQueue` and `Events.Volume.AzureStorageBlobs`, which have the services too. For a cluster only their rules. Otherwise `IEventRegistry`, `EventKeys`, `VolumeKeys` and `RunningCrumbContext` |

What the shared event projects ask a host for:

| Project | In a cluster | In one process |
|---|---|---|
| `Events.Time` | `TimeEventStarter` gets the span of time from the host, which has to remember the last one | `AddTimeEventsScheduler()` registers all of it |
| `Events.Message.AzureStorageQueue` | `MessagePollings` needs an `IMessageProgress`, the place for the crumbs that are left, and the time that a call may take | `AddMessageEventsOfOneProcess()` |
| `Events.Volume.AzureStorageBlobs` | `VolumeSweeper` needs an `IVolumeSweepStore`, the place for the position, and somebody who asks for the next page | `AddVolumePolling()` |

They are internal, so each project names the hosts that may use it in `InternalsVisibleTo`. The `AddTimeEvents()` of a host is public and calls the one in the table: an application sees both packages, and has to find only one method.

**A host of one process** also registers an `ICrumbHostState`, which says whether crumbs can be called now. Its events take no message and no occurrence while they cannot. And it follows `CrumbExecutionContext.TurnLimit` of the running context: a call whose crumb has not begun by then fails, and the crumb does not run. Without this, the runs for old deliveries of messages hold up the new ones. At its stop it waits with `EventSources.StopAsync()` until the events have settled what they took, and refuses their calls only then.

These four methods have the same names on each host. An application references one host only, so they never meet.

`CrumbHost` is an internal class, and all that a generator has to say about its host:

| Member | What it gives | On Orleans | On TickerQ |
|---|---|---|---|
| `Service` | The service that an executor needs to make a call | `IGrainFactory` | `TickerQCrumbRunner` |
| `WriteExecutorMethod` | How an executor calls the crumb | Gets the grain and calls it | Calls it by its key |
| `WriteCrumb` | The code that runs one crumb. `CrumbRunEmitter` writes the run itself, which is the same on each host | The interface and the class of the grain | A static class with a `TickerQCrumb` |
| `EmitAssemblyFiles`, `WriteRegistrations` | More files for the assembly, and more lines in `AddCrumbs()` | The mapping from crumb keys to grains | The mapping from crumb keys to these classes |
| `Check` | What this host cannot do for a crumb that is right otherwise | `CRUMB0007`, a type without a serializer | `CRUMB0016`, a type that cannot be JSON |
| `MissingPreCompilationPhase` | What to report when another generator has to see the code and cannot | `CRUMB0009` | Nothing, no other one has to |

**What a host cannot do, it refuses in the build or at the start.** It never ignores it. For example, a host whose triggers know only one time zone has to refuse an event with another one.

### The contract of a call

- **The key.** The called crumb runs under the key that the context provider of the caller gives. In a crumb, and inside `RunningCrumbContext.Enter`, this is the key of the running context. Otherwise it is `"default"`, unless the application has a provider of its own.
- **The flags and properties.** The called crumb gets a copy of those of the running context, as they are when the call is made. What it changes does not come back to its caller.
- **The values of properties.** A `string`, a `bool`, a number, a `Guid`, a `DateTime` and a `DateTimeOffset` arrive with their type on each host. Anything else works only where the host says so. Orleans takes what it can copy and serialize. TickerQ writes the context as JSON, and refuses another type.
- **The id.** Each run has an id of its own, also when the host repeats one that failed. It is a GUID of version 7 (`Guid.CreateVersion7()`), because the journal finds a run by the day in its id. A host that has ids of its own keeps them beside it. `StartCrumbAsync` returns the id of the run that it starts.
- **The input** can be of a class that derives from the one that the crumb declares, or implements it. **The output** has to be of the same type, and can be ignored.
- **A wrong call.** A key that is not registered is a `KeyNotFoundException`, and an input or an output that does not fit is an `InvalidCastException`.
- **A start.** The task of `StartCrumbAsync` ends when the host has taken the crumb over. A failure of the crumb is in the log and the journal.
- **`IsSingleAndSynchronized`.** The calls under one context key run one after the other. The host says how far this reaches: on Orleans it is the whole cluster, on TickerQ the process. A crumb that would wait for itself gets a failure.
- **A crumb that returns no task** runs on a thread of the pool, and can block there until a call ends.

What the types of inputs and outputs need is the matter of the host. `[GenerateSerializer]` is a rule of Orleans only.

### The contract of an event

An event can reach a crumb in two ways. Both keep the same contract, and there is no interface to implement:

- **A native trigger of the host**, such as the one of an Azure Function. The generator reads the attributes of the crumb and writes the trigger.
- **A scheduler or a polling of its own**, as on Orleans and TickerQ. It gets the events from `IEventRegistry` and calls the `Executor` of each one. The delegate needs the services of a scope.

| | Time | Message | Volume |
|---|---|---|---|
| Attribute, for a native trigger | `[TimeEvent]` | `[MessageEvent]` | `[VolumeEvent]` |
| `GetEvents` with, for a scheduler or a polling | `TimeEventAttribute`, `DateTime` | `MessageEventAttribute`, `MessageModel` | `VolumeEventAttribute`, `string` |
| Input of the crumb | The time it was due, in UTC | The `MessageModel`, or its text for a `string` | The path of the entity in the volume |
| Without a value | The time zone is UTC | The queue is `messages`, `EventKeys.DefaultQueueKey` | The volume is `default`, `VolumeKeys.Default`, and every entity counts |
| The event is done when | The crumb was started | All its crumbs have succeeded. After a failure it comes again | The crumb was started |
| `SetEvent` with | `time`, the key of the crumb and the time it was due (format `O`) | `message`, the queue and the id of the message | `volume`, the volume and the path |
| More in the context | | | The volume, in the property `VolumeKeys.PropertyName` |
| Tags of the metric `crumble.events` | `outcome`, `eventType` | `outcome`, `eventType`, `queueKey` | `outcome`, `eventType`, `volumeKey` |
| Tags of the span `crumble.event` | `eventType`, `eventTimeUtc` | `eventType`, `queueKey`, `messageId`, `crumbKey` | `eventType`, `volumeKey`, `blobPath`, `crumbKey` |

**On each host:**

- The crumb starts under a new context with the key `"default"`. Nobody made the call, so there is no caller to take a key from. A provider of the application that [derives from the one of its host](#dependency-injection) does not change that.
- An event can run its crumb more than once, also after a success. So a crumb must cope with that.
- A time or a volume event promises no second try, and no order.
- A crumb that has several events for the same message or entity runs once for it.
- The CRON expression has five fields: minute, hour, day of the month, month and day of the week.
- A volume event starts a default crumb for new entities, and a synchronised one for changed entities too. The path filter is the glob of [Volumes](#volumes).
- Each run of an event has a span `crumble.event` of the kind `Producer`, with the status `Error` after a failure, and counts once in the metric `crumble.events`. The id of a message and the path of an entity are only on the span.

**On Orleans and TickerQ**, and not promised by others:

- Only the crumbs that failed run again for a message.
- A slow or failed crumb delays no other occurrence and no other entity.
- All [limits and settings](#events) of the three implementations, with the [differences](#events-in-one-process) between the two.
