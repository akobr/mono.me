# Crumble: architecture overview

This document describes how Crumble is built today: the code in `src/Crumble/` as of 2027-01-01. For the ideas behind it, see [concept.md](concept.md). For what is unfinished or broken, see [planning.md](planning.md).

## In one paragraph

A Roslyn source generator reads methods marked `[Crumb]` and produces, for each one, an Orleans grain interface and grain class, plus a typed executor for each class and registration code for the assembly. It does this in a phase whose output the Orleans source generator can see, so Orleans produces the proxies and metadata for those grains in the same compilation. At runtime a call goes through the generated executor and proxy to a grain, which runs the crumb inside a shared execution pipeline. Time, message and volume events start crumbs too: see [Events](#events).

## Layers and projects

Only Orleans has a runtime today. `Runtime.Core` is meant to stay independent of any host, so the planned Azure Functions and TickerQ runtimes can share it.

```mermaid
flowchart TB
    subgraph app["Application (Playground)"]
        Silo["Orleans.Silo"]
        Dev["Development"]
        Examples["Examples<br/>(your crumbs)"]
    end

    subgraph events["Event implementations"]
        AT["Events.Time.Orleans"]
        AM["Events.Message.AzureStorageQueue.Orleans"]
        AV["Events.Volume.AzureStorageBlobs.Orleans"]
        AF["Events.Volume.FileSystem.Orleans"]
        AO["Events.Volume.Orleans"]
    end

    subgraph runtime["Runtime"]
        RO["Runtime.Orleans"]
        RC["Runtime.Core"]
    end

    subgraph abstractions["Contracts"]
        A["Abstractions<br/>[Crumb], IFlowClient, event attributes"]
        VA["Volume.Abstractions<br/>IVolumeClient"]
    end

    subgraph optional["Optional providers"]
        J["Journal.AzureStorageTables"]
        OT["OpenTelemetry"]
        VB["Volume.AzureStorageBlobs"]
        VF["Volume.FileSystem"]
    end

    Gen["SourceGenerator.Orleans<br/>(compile time only)"]

    Silo --> Examples
    Silo --> AT
    Silo --> AM
    Silo --> AV
    Silo --> AF
    Dev --> Examples
    Examples --> RO
    Gen -. "generates code into" .-> Examples

    AT --> RO
    AM --> RO
    AV --> AO
    AF --> AO
    AO --> RO
    RO --> RC
    RC --> A
    A --> VA

    J --> RC
    OT --> RO
    VB --> RC
    VF --> RC
    AV --> VB
    AF --> VF
```

| Project | Responsibility |
|---|---|
| `Abstractions` | `CrumbAttribute`, `IFlowClient`, `EventAttribute` and the three event attributes. Also targets `netstandard2.0`. |
| `Volume.Abstractions` | `IVolumeClient`, `IVolumeClient<TContext>`, `IVolumeContext`. Also targets `netstandard2.0`. |
| `Runtime.Core` | Host-neutral runtime: execution context, middleware contracts, tracer, journal contract, telemetry, event registry, and what the stores of volumes share: `VolumeMap`, `IVolumeClientFactory`, `VolumeKeys`, `VolumePaths`, `VolumeFilter`, `VolumeSettings`. |
| `Runtime.Orleans` | Orleans runtime: `ICrumbGrain` contracts, `CrumbExecutor`, `OrleansFlowClient`, the rule that finds the grain of a crumb, the launcher of started crumbs, the crumb-to-grain registry, `AddCrumble()`, the Orleans-based context. |
| `SourceGenerator.Orleans` | `GrainSourceGenerator`, an incremental generator on `netstandard2.0` and Roslyn 5.9, the analyzer `FlowCallAnalyzer`, and the MSBuild targets that pass the sources to the generator and let the compiler take its interceptors. |
| `Events.Time.Orleans` | `AddTimeEvents()`: a scheduler grain on an Orleans reminder, with CRON expressions and time zones by Cronos. |
| `Events.Message.AzureStorageQueue.Orleans` | Polls Azure Storage queues on each silo, retries the crumbs that failed, and has a poison queue. |
| `Events.Volume.Orleans` | What the volume events of all stores share: the start of the polling, the base of the polling grains, and the settings. |
| `Events.Volume.AzureStorageBlobs.Orleans` | `AddBlobVolumeEvents()`: a polling grain for each volume that starts the crumbs of new blobs. |
| `Events.Volume.FileSystem.Orleans` | `AddFileVolumeEvents()`: a polling grain for each volume that starts the crumbs of new files. |
| `Journal.AzureStorageTables` | `AddTableJournal()`: an `IJournalClient` that writes execution records to Azure Table Storage, and inputs and outputs to Azure Blob Storage. `TablesJournalReader` reads them. |
| `OpenTelemetry` | `AddCrumbleMetrics()` and `AddCrumbleTracing()`, which also listens to the Orleans calls between crumbs. |
| `Volume.AzureStorageBlobs` | `AddBlobVolumes()` and `AddBlobVolume(key)`: the volume clients on Azure Blob Storage. |
| `Volume.FileSystem` | `AddFileVolume(key, folder)`: the volume clients on the files of a folder. |
| `Events.*.Abstractions` | Unused. They redefine event attributes that already live in `Abstractions`. |
| `Playground/*` | Aspire-hosted demo: three silo replicas, Redis for clustering, grain state and reminders, a small web client, and the sample crumbs. |

## Compile time: what gets generated

`GrainSourceGenerator` reads each source file and finds every method with a `[Crumb]` attribute. It then writes these files:

| Scope | File | Contents |
|---|---|---|
| Each source file | `Crumbs.{Class}.{hash}.g.cs` | Grain interfaces and grain classes (`I{Class}{Method}Grain`, `{Class}{Method}Grain`), and members of `I{Class}Executor` and `{Class}Executor` |
| Assembly | `CrumbExecutors.g.cs` | The constructor of each executor |
| Assembly | `GrainKeys.g.cs` | `CrumbKeys` constants |
| Assembly | `CrumbToGrainRegistrations.g.cs` | Crumb key to grain interface mapping |
| Assembly | `EventRegistrations.g.cs` | Event definitions and how each one calls or starts its crumb |
| Assembly | `ExecutorTypeRegistrations.g.cs` | Dependency injection registration of the executors |
| Assembly | `CrumblesEntryPoint.g.cs` | The `AddCrumbs()` extension method |
| Assembly | `FlowClientInterceptors.g.cs` | The calls by key that replace the [calls by a method name](#calls-by-a-method-name) |
| Every project with the generator | `FlowClientCrumbExtensions.g.cs` | The methods of `IFlowClient` that take the name of a method |

The grain interface derives from one of four contracts in `Runtime.Orleans`, chosen by the crumb's shape:

| Crumb shape | Grain contract |
|---|---|
| No input, no output | `ICrumbGrain` |
| Input, no output | `ICrumbGrain<TInput>` |
| No input, output | `ICrumbGrainWithOutput<TOutput>` |
| Input and output | `ICrumbGrainWithOutput<TOutput, TInput>` |

The first two also have the one-way method `StartCrumb`, for [starts](#starting-a-crumb). An output does not matter there, and a grain with an output implements them too.

The grain class is marked `[StatelessWorker]` unless the crumb sets `IsSingleAndSynchronized`. It awaits a crumb that returns a task, and runs one that returns no task on the thread pool, see [Waiting for a call](#waiting-for-a-call).

### The second generator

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

A call to a crumb through its generated executor:

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Exec as ChainedCrumbsExecutor<br/>(generated)
    participant Proxy as Orleans proxy<br/>(generated by Orleans)
    participant Grain as ChainedCrumbsFirstGrain<br/>(generated)
    participant CE as CrumbExecutor<br/>(Runtime.Orleans)
    participant Crumb as ChainedCrumbs<br/>(your class)

    Caller->>Exec: First()
    Exec->>Proxy: GetGrain(contextKey).ExecuteCrumb()
    Proxy->>Grain: grain call across the cluster
    Grain->>CE: CreateExecutor() opens a DI scope
    Grain->>CE: PrepareExecutionContext(grain)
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
- **Serialisation.** Inputs and outputs cross a grain boundary, so their types need Orleans serializers (`[GenerateSerializer]`), even between activations on the same silo, because Orleans copies them.
- **Context propagation.** `PrepareExecutionContext` builds the context of the call: its key is the grain key, and its flags and properties come from the Orleans `RequestContext`. The executor makes it the running context, in an `AsyncLocal` of the call's asynchronous flow, while it creates the crumb and while it runs the middleware and the crumb. The singleton `OrleansCrumbExecutionContextProvider` gives the running context, so the crumb, its generated executors, an injected volume client, the middleware, the tracer and the journal share one object, and calls running at the same time never see each other's. Outside a crumb the provider has no key (`null`, which a generated executor takes as `"default"`) and gives a new context with the key `"default"` on each call.
  - The key travels as the grain key: a generated executor or an `IFlowClient` injected into a crumb calls the next crumb under the running key. An executor created with a provider of its own uses that provider's key.
  - Flags and properties travel in the `RequestContext`, under keys prefixed with `#Crumble.Flag.` and `#Crumble.Prop.`. An outgoing grain call filter (`RunningCrumbContextCallFilter`) writes the running context's flags and properties into each call a crumb makes, so the next crumb starts with what its caller's context has when the call is made, also after changes made in an awaited method. Their values must be types Orleans can copy and serialize.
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

`AddCrumble()` registers the crumb-to-grain registry, the event registry, the executor factory, the Orleans context provider with the outgoing grain call filter of the running context, the tracer, a null journal with the guard that limits the wait for it, the [volume clients](#volume-clients) `IVolumeClient` and `IVolumeClient<TContext>` for the running crumb's context, which are scoped and need a store, blank middleware, and a transient `IFlowClient`. Most use `TryAdd`, so a provider such as `AddTableJournal()` or `AddBlobVolumes()` can replace them. The generated `AddCrumbs()` adds a library's executors and fills the crumb-to-grain and event registries through the options pattern.

An application that only calls crumbs registers `AddCrumble().AddCrumbs()` too, next to its Orleans client. It can put an `ICrumbExecutionContextProvider` of its own first, also a scoped one that gives, for example, the tenant of the web request: the executors and the flow client both use it. With a scoped provider, inject neither into a singleton. The container refuses it only with scope validation, which a host switches on by default only in the environment Development. Without it the singleton keeps the first provider it got, and all its calls run under that one key. All of this is for clients only. In a silo such a provider takes the place of the one that knows the running crumb, and the context would no longer travel along a chain.

## Events

Each event starts or calls its crumb through the generated `Executor` delegate from the event registry. What the delegate does depends on the kind:

- For a time or a volume event it [starts the crumb](#starting-a-crumb) with the flow client and does not wait for it.
- For a message event it calls the crumb through its typed executor and waits for its end, because a message may be deleted only after its crumb has succeeded.

Time and volumes need one grain for the cluster, which uses an Orleans reminder to survive restarts: nothing hides an occurrence or a file from the other silos. A queue does that with a message, so each silo polls on its own.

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
        VP["VolumeEventPoolingGrain for blobs,<br/>FileVolumeEventPoolingGrain for files<br/>one per volume in the cluster, reminder every 10 minutes,<br/>starts what is new since the last sweep"]
        B[("Blob container<br/>or folder")]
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

### The event registry

`IEventRegistry` gives the events of one kind by the type of the attribute and the type of the input, in the order in which they were registered. The generated `AddCrumbs()` registers the events of a library, each one once, also when it is called twice. An event registered by hand belongs there too: before the silo starts, and the same on each silo. The registry is the one of a single silo, while the grain of the time events and the grain of a volume have one activation each in the whole cluster and read the registry of the silo they run on. The executor of an event gets the services of that grain, or for a message those of a scope that lives as long as its run.

| Event | `GetEvents` with | Input of the crumb |
|---|---|---|
| `[TimeEvent]` | `TimeEventAttribute`, `DateTime` | The time the occurrence was due, in UTC |
| `[MessageEvent]` | `MessageEventAttribute`, `MessageModel` | The model, or its text when the crumb takes a `string` |
| `[VolumeEvent]` | `VolumeEventAttribute`, `string` | The path of the entity in its volume: the name of the blob without the container, or the path of the file below the folder |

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

- **Only the `Executor` decides which crumb runs.** The `CrumbKey` names it in the log, is part of the [event id](#what-a-row-has) of a time event in the journal, and tells the crumbs of a queue or a volume apart. So both need the key of the same crumb.
- **The `Executor` of a message has to wait for its crumb**, with `ExecuteCrumbAsync`, because the message counts as done when the delegate ends. The one of a time or a volume event should only start the crumb.
- **`IsSingleAndSynchronized` is optional, and `false` without a value.** The model does not take it from the crumb, so set it as the crumb has it. Only the volume events use it: with `true` they start the crumb for changed entities too, see [Volumes](#volumes).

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
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddBlobVolume("invoices")
    .AddFileVolume("scans", "/mnt/data/scans")
    .AddBlobVolumeEvents(settings => settings.PoolingInterval = TimeSpan.FromMinutes(1))
    .AddFileVolumeEvents();
```

A volume is a container of Azure Blob Storage or a folder. Its key says which one, see [Which store a volume is in](#which-store-a-volume-is-in). An event without a `VolumeKey` listens to the volume `default`. The polling creates no container and no folder. Until the one of a volume exists, each tick logs a warning. The crumb opens the entity with an [`IVolumeClient`](#volume-clients), which works in the volume of the event.

One grain for each volume polls it for the whole cluster. A poll is a **sweep** over all entities of the volume:

| Crumb | It starts for |
|---|---|
| Default | New entities |
| With `IsSingleAndSynchronized` | New and changed entities. Several changes between two sweeps start it once |

What is in the volume before the first start is not new. What comes while no silo runs starts its crumbs afterwards. This is different from time events, which are skipped when no silo runs. How a sweep knows what is new depends on the store: for [blobs](#blobs) by their times, for [files](#files) by what it remembers of each one.

| Setting | Default | Meaning |
|---|---|---|
| `PoolingInterval` | 10 minutes | The time between two sweeps. One minute is the shortest, unless `ReminderOptions.MinimumReminderPeriod` of Orleans is changed. A changed interval takes effect at the first tick after the change |
| `SettlingTime` | 30 seconds | A younger entity waits for the next sweep. For blobs it covers what a listing can miss: the clocks of a storage differ a little, and a listing takes some time. For files it is how long a writer may pause |

Each store has settings of its own, so the call above does not change the interval of the files. `services.ConfigureAll<VolumePoolingSettings>(…)` sets them for all stores, and `Configure` without a name has no effect. To take them from a configuration, bind them with the name of the store: `services.Configure<VolumePoolingSettings>(FileStorage.StoreName, section)`, or `BlobStorage.StoreName`. Only then a silo that is running sees a change of the configuration. A silo does not start with a setting that cannot work. So a crumb starts at the latest one interval, one settling time and the time of one sweep after the entity was created, and later still when a sweep takes longer than an interval.

**The path filter is a glob** over the whole path. `*` is any text without a `/`, `**` any number of folders, and upper and lower case differ, also for files on Windows. A part `*.*` is the same as `*`, so it also finds names without a dot. A `/` at the beginning is ignored, and one at the end means everything below.

- No filter, or an empty one, means every entity.
- The text before the first `*` limits the listing, so `invoices/2026/**/*.pdf` costs only the calls for that folder. All events of a volume share one sweep.
- A crumb whose events match an entity twice starts once.
- After this text, an empty part in the name of a blob is skipped: `in/*.txt` also finds `in//a.txt`.
- A filter with an empty part, `.` or `..` stops the start of the silo, and so does a volume without a store. The message names the crumb.

**A sweep goes page by page**, up to 5,000 entities each. The grain starts the crumbs of a page, stores its state, and lists the next page. What both stores have in common when something goes wrong:

| What happens | Result |
|---|---|
| The volume does not exist or cannot be reached | A warning. The next tick tries again, and nothing is missed |
| The state cannot be stored | A warning. The next tick first stores it, and nothing else starts until then |
| A silo crashes | The crumbs of at most one page start again |
| A crumb cannot be started | An error with the key of the crumb and the path. The others go on, and nothing tries it again |

What to know before you use it:

- **Nothing waits for the crumbs or tries them again**, as with time events. The starts wait in the memory of the silo that has the grain until each crumb has its turn, so more silos do not make them faster: 10,000 blobs whose crumb needs 100 ms take 45 seconds on 24 processors. A crash loses the ones that still wait, and so does the stop of the last silo. To lose as little as possible, let the crumb only send a message to a queue. Such crumbs hardly wait, and the [polling of the queue](#messages) spreads the work over all silos and tries it again. The crumb that gets the message [names the volume](#volume-clients) of the path. A start that is lost before it has sent its message is still lost. When that must never happen, the application that stores the entity has to send the message itself, and to send it later when it stopped between the two.
- **An entity that keeps changing** starts a synchronised crumb only at a sweep that finds it unchanged for the settling time. A crumb that changes its own entity starts itself again.
- **The grain knows only the crumbs of the silo it runs on.** So all silos that reference the package of a store turn on its events, and call `AddCrumbs()` for the same libraries. A silo without the volume or without the events of its store, such as one of the old version during an update, logs a warning at its tick. The grain usually stays there until that silo stops, and the volume is not polled until then. Nothing is lost: the next sweep starts what came in between. But what a sweep finds while the grain is on a silo that has other crumbs for the same volume is old for the crumb that is missing there. When a silo without the volume has the grain at the very first start, the first tick comes after the default interval of 10 minutes. When no crumb uses a volume any more, this warning stays, once per interval. When the volume is in another store now, an information says so instead. When its crumb comes back, the sweep goes on from the last one, as after an outage.
- **A state that is lost** counts as a first start, with a warning when the reminder of the volume is still there. When both are gone, for example with one Redis for both, nothing tells it from a first start.

#### Blobs

A sweep has a span of time: from the end of the last sweep to the present, less the settling time. The next one goes on there. A crumb starts for a blob whose time is in the span. For a new blob this is its `Creation-Time`, and for a synchronised crumb its `Last-Modified`. Each blob is in the span of one sweep, wherever its name is and however long the sweep takes. So nothing is remembered for each blob, and the state of a volume is as small for millions of them as for ten.

- **The first start** remembers the time. An outage makes the next span longer.
- **The times are the ones of the storage.** The clock of a silo counts only at the first start. When it was ahead of the storage then, blobs from before that time start nothing. When it was behind, blobs from shortly before the start count as new. Only a time that the storage has not reached at the first sweep is noticed: that sweep logs a warning, and the next one goes on from the time of the storage, less the settling time, because no sweep has looked at younger blobs yet.
- **The state has the position of a sweep.** After an interruption the next tick goes on from there. A silo that stops gives up its page, and the crumbs of it that have started start again. When it stopped while it was waiting for the storage, none has. When the storage refuses to go on with a listing, the sweep begins again, so crumbs that it has started start again.
- **A blob that stands for a folder** in an account with a hierarchical namespace is skipped.
- **A blob that is created empty and filled later** can start a default crumb while it is still empty. This is so for append blobs, asynchronous copies, `OpenWriteAsync` of the SDK, and uploads over SFTP or the Data Lake API. A crumb with `IsSingleAndSynchronized` can start for the empty blob too, but it starts again after the last change. So it must cope with an unfinished blob.
- **In an account with blob versioning** an overwritten blob has a new time of creation, so it starts every crumb again.
- **A blob that comes into the volume with its old times is not found**: a rename in an account with a hierarchical namespace, or an undelete.
- **Azurite differs from Azure.** It takes a blob that is overwritten in one piece as new, and it does not find an upload in blocks that takes longer than the settling time.
- **A large volume costs calls.** A sweep over a million blobs has 200 of them. A longer interval or a filter with a prefix makes it cheaper.

#### Files

A file can come into a folder with any time: when it is moved, unpacked, or copied with its time. So the grain remembers each file, with 16 bytes: a hash of its name, and one of its last write time and length. They are grouped by folder.

| The file | Result |
|---|---|
| Unknown | New |
| Known, with another time or length | Changed, also when it is older than before |
| Known, and its folder was listed without it | Forgotten. When it comes back, it is new |
| Younger than `SettlingTime`, or it cannot be opened for reading | It waits for the next sweep, a file that cannot be opened with a warning |

- **A file counts as new only in a folder that was listed before.** The first start lists the folder at once and remembers all files in it, and so does a wider filter with its part of the volume. When the folder does not exist yet, the first listing that succeeds is the first start.
- **An empty folder counts as listed.** On Linux the place of a disk is often an empty folder until the disk is mounted. When the first start finds it like this, all files of the disk are new later. So mount the disk before the first start, or register a folder on the disk, such as `/mnt/disk/volume`, and not its mount point. Without the disk this folder is missing, and the first listing waits for it. That holds only when nobody has created the same folder below the mount point while the disk was not mounted.
- **The listing shows nothing that the [client](#volume-clients) cannot open**: links, names that the client refuses, and its temporary files. One warning per sweep has the number of the refused names and one example.
- **A folder that cannot be read keeps its files.** It is a warning, nothing in it is forgotten, and the other folders go on.
- **A volume that had files and now has nothing at all** is taken for a disk that is not mounted. One warning says so, and nothing is forgotten. When the disk comes back with the same files, they start nothing. A known file with another time or length is new then, so an inbox that gets a `report.csv` each day works. For a folder that the first sweep cannot read, this holds until a sweep can. All this is only for the volume as a whole, and only while its place stays empty. When a disk is mounted in a folder below it and goes away, its files are forgotten, and they are new when it comes back. The same happens to all files of the volume, and without a warning, when a crumb writes into the empty place of the disk. A folder on the disk does not have this problem either: while it is missing, the client writes nothing, and the polling forgets nothing.
- **A silo that stops** stores the files whose crumbs have started, so a stop starts no crumb twice. The walk is not stored: the next sweep begins at the front, and what it knows starts nothing.

What to know before you use it:

- **A program that writes a file slowly has to hide it until it is complete.** It writes it under a name that no filter matches, such as `scan.pdf.tmp`, and renames it at the end. A file that is still being written is noticed only while its last write is younger than the settling time, or while the writer has locked it. This works on Windows, and on Linux only between .NET programs, and not while the file is still empty. Otherwise the crumbs start with half a file.
- **All silos must see the same files.** One silo lists them and the crumbs run on any of them. Where the folder is can differ: each silo registers its own path.
- **The state grows with the number of files**: 2 MB for 100,000. It is one entry in the grain storage, and the storage has to take it. Azure Table storage takes 1 MiB, which is about 40,000 files. When the state is too large, a warning has the number of files and the size. Then no crumb starts until files are deleted, and after a restart the crumbs of the last page start again.
- **A file or folder that is renamed inside the volume is new.** One that is deleted and created again between two sweeps is changed. A replacement with the same time and the same length is not noticed.
- **When a volume key gets another folder**, all files with unknown paths are new.
- **A new filter can miss files of its first time.** It counts from the first listing of its folder, which normally begins when the first silo with it starts. Two things delay it, and the files that come until then start nothing:
  - The volume had files and now has nothing at all. The folder is listed when something is there again, and a warning says so.
  - The silo that has the grain stops before the listing is complete, and the grain goes to a silo of the old version. The next silo of the new version that starts asks again.
- **A folder is always listed completely.** So a filter such as `in/invoice-*` costs as much as `in/**`. The files of folders that no filter needs any more stay in the state.
- **On Windows**, a file that is open during the first sweep can look changed when it is closed later. And a Windows folder that is mounted into a Linux container is slow: about 5 seconds for 10,000 files.
- **Folders cost more time than files.** On Windows a sweep over 10,000 folders took about 5 seconds, and one over 100,000 files in a single folder half a second. On Linux both took half a second.
- **Network shares** (NFS, SMB, Azure Files) **were not tried.**

### What a silo with events needs

- **The registration of the event**, next to `AddCrumble()` and `AddCrumbs()`: `AddTimeEvents()`, `AddMessageEvents()`, `AddBlobVolumeEvents()` or `AddFileVolumeEvents()`.
- **The volumes**, for volume events: `AddBlobVolumes()`, `AddBlobVolume()` or `AddFileVolume()`, see [Which store a volume is in](#which-store-a-volume-is-in). A silo does not start when a crumb listens to a volume without a store, or to one whose events are not turned on. A silo that turns on no volume events at all does not check this: as with time and messages, its crumbs then never start, and nothing reports it.
- **A default grain storage.** The grains below keep their state there, under the names in the table. A silo with events does not start without it. For messages, turn on `DeleteStateOnClear` in its options where it is off by default, as in Redis and Azure Table storage. Otherwise an empty record stays for each message that failed once.
- **Reminders**, for time and volumes. With Redis and Aspire these are `WithReminders(redis)` in the host and the package `Microsoft.Orleans.Reminders.Redis` in the silo. They are needed as much as the storage.
- **The client of the source**, for messages a `QueueServiceClient` and for volumes in Blob Storage a `BlobServiceClient`, in the container of the silo. Without it the silo does not start when it has a crumb with such an event. The client of the queues needs the rights to read, process and add messages, and to create a queue when the poison queue does not exist. The one of the volumes needs the right to list blobs, and no `GeoRedundantSecondaryUri` in its options: the second location is behind the first one, so a listing from there can miss new blobs, and their crumbs would never start.
- **The folder**, for a volume of files. The user that runs the silo needs the right to list and enter the folder and the ones below it, and to read the files.

| Grain | Key | State |
|---|---|---|
| `TimeEventsSchedulerGrain` | `default` | `scheduling`: the planned time of the last tick |
| `MessageProgressGrain` | `{queue key}:{message id}` | `progress`: the crumbs that are left for the message |
| `VolumeEventPoolingGrain` | `VolumePooling:{volume key}` | `pooling`: the end of the last sweep, and the end, prefixes and next page of one that runs |
| `FileVolumeEventPoolingGrain` | `VolumePooling:{volume key}` | `pooling`: the folders that were listed, and the hashes of their files |

The polling grains of volumes refuse a key without its prefix. The Playground's silos have the storage and the reminders, both in Redis.

Orleans names the type of a grain after its class, and the state and the reminder belong to that type. So when a class in this table gets another name, its grain starts as for the first time, without a warning. The reminder of the old grain stays, and Orleans logs an error at each of its ticks until somebody deletes it.

## Volume clients

A crumb that takes an `IVolumeClient` reads and writes entities, whatever store is behind it:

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

### Which store a volume is in

The application says it once, for the clients and for the [volume events](#volumes). When all volumes are in Azure Blob Storage, it does not name them:

```csharp
builder.Services.AddCrumble().AddCrumbs().AddBlobVolumes();
```

Otherwise it names each one:

```csharp
builder.Services
    .AddCrumble()
    .AddCrumbs()
    .AddBlobVolume("invoices")
    .AddFileVolume("scans", "/mnt/data/scans");
```

- **The key of a blob volume is the name of its container**: 3 to 63 lower-case letters, digits and single hyphens. The application also needs a `BlobServiceClient`.
- **The folder of a file volume is a full path.** It can be a link, and it can be another path on each server, when all of them see the same files there.
- **Nothing creates a container or the folder of a volume.** A missing folder can be a disk that is not mounted.
- **The host does not start** when a volume is in two places, when `AddBlobVolumes()` is used next to a volume of files, or with a folder that is no full path. The same registration twice is one.
- **A volume without a store has no client.** A crumb that takes one is not created, and the error names the volume and the missing call. This includes `default`, the volume of a crumb that no volume has started. An application that wants to store nothing registers the `NullVolumeClientFactory`.

`VolumeMap` in `Runtime.Core` has these registrations. A store adds itself with `AddVolumeStore<TFactory>(name)`, and its `IVolumeClientFactory` then creates the clients of its volumes.

### What the client does

**A path is the name of the entity in its volume.** It is taken as it is, so a path from an event or from `GetItems` opens its own entity. The context key does not change it: crumbs of all keys see the same entities, and a path that one crumb passes to another stays right.

| Method | Good to know |
|---|---|
| `GetContent` | `null` when the entity does not exist. The stream can seek, and it is of one version when the entity is replaced as a whole, as `WriteContent` does: a reader never gets a mix. When a blob is replaced while it is read, the reader gets the rest of the old version or a `RequestFailedException` (412) |
| `WriteContent` | From the current position of the stream. It replaces an entity. A stream that can seek, is not empty and stands at its end is an `ArgumentException`, because it was most likely not set back after it was written |
| `GetModel` | The default of the type when the entity does not exist, so ask for an `int?` and not for an `int`. An entity that is not JSON is a `JsonException`, and so is the JSON value `null`, unless the type has a value for it, as `JsonElement` does |
| `WriteModel` | JSON in one piece: a model that cannot be serialised leaves the old entity as it was |
| `GetItems` | The paths of all entities that start with the text, also in the folders below. `in/` is a folder, `in` also finds `inbox/a.txt`, and an empty text finds everything |

None of these calls needs the turn of a grain. So code that holds the turn can block for them, such as a constructor, where it would wait forever [for a crumb](#waiting-for-a-call). There it reads a listing with `ToBlockingEnumerable()`, because `ToArrayAsync()` and the like need the turn.

`VolumeSettings.SerializerOptions` has the options for models, for all stores: `services.Configure<VolumeSettings>(settings => settings.SerializerOptions = MyJson.Default.Options)`. By default the names are in camel case. Your options replace the defaults, so a `JsonSerializerContext` keeps these names only with `[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]`. Without it, the models that are already stored are read with empty properties, and without an error.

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

      public string? RootPath => null; // the path of an event starts at the volume
  }

  public class ScanWork(IVolumeClient<Scans> scans)
  {
      [Crumb, MessageEvent(QueueKey = "received-scans")]
      public async Task Process(string path) { … }
  }
  ```

- **Do not take a volume client in a singleton, or in a grain that is not a crumb.** The clients are scoped, because each belongs to one crumb. A singleton would keep the volume and the folder of the first one for all others. As with a scoped context provider, the container refuses it only with scope validation, which is on by default only in the environment Development. A grain that the application wrote itself lives longer than one call too, and nothing refuses a client there: it would work in the wrong volume. Let it call a crumb, or create a client in each call with `IVolumeClientFactory.CreateClient(contextProvider.GetExecutionContext())`.
- **No part of a `RootPath` can be empty.** `tenants/`, for a tenant without a key, is an `ArgumentException` and not the folder of all tenants. So is an empty text: only `null` is the whole volume. The folder of the key `a/x` is inside the one of `a`, so a key that names a folder must not have a `/`.
- **Some paths are refused** with an `ArgumentException`, because a store would open another entity for them: a path with a `\`, or with a part that ends with a `.`, such as `..`. So a context key such as `../b` cannot leave the folder `tenants` above. Files have [more rules](#files-as-entities).
- **A chain that writes into the volume that started it** starts itself again when the filter of the event matches.

### Blobs as entities

- **Names with empty parts.** A name with a `/` at one of its ends needs `BlobClientOptions.TrimBlobNameSlashes = false` in the options of the `BlobServiceClient`. A listing and a volume event can give such a name, for example the blob `in/a/` that some tools create for a folder. An account with a hierarchical namespace takes several slashes in a row for one, so there `in//a.txt` opens `in/a.txt`, and a listing of `in//` gives nothing.
- **Two crumbs that write the same path at the same time** can get an `InvalidBlockList` error when their streams cannot seek or have 256 MB or more. The blob then has the whole content of one of them. Models are not affected.
- **An append blob or a page blob of another program** can be replaced only by content that goes up in one request: a model, or a stream that can seek and is smaller than 256 MB. Other content gets the error `InvalidBlobType`, and the old blob stays.
- **The client needs the rights** to read, write and list blobs.
- **An emulator behind a host name** needs its default port 10000. With another one the SDK takes the account for the container, so the client is refused.

### Files as entities

- **A path must mean one file on every system**, or it is an `ArgumentException`. So no part of it is empty, has more than 255 characters, ends with a `.` or a space, or has one of `\ : * ? " < > |` or a control character. Names that Windows keeps for devices, such as `con` or `aux.txt`, are refused too. The rules are the same on Linux. Files with such names are not listed, and start no crumb. On Windows a file also has only one name here: the short one that Windows gives to a long name, such as `LONGFI~1.TXT`, is refused.
- **Linux takes at most 255 bytes for a name**, so one with many letters outside ASCII can be too long there and not on Windows. Then it is a missing file for a reader, and a `PathTooLongException` for a writer.
- **Links are not followed.** A path that goes through a link is an `ArgumentException`, and a listing does not show what is behind one. Only the folder of the volume itself can be a link. The check is for links that are there, not against somebody who replaces a file or a folder by a link in this very moment. A hard link is a file like any other, and nothing tells it apart. So only programs that you trust should be able to write into the folder.
- **A file is replaced in one step.** `WriteContent` writes a file `.<guid>.partial` next to it and renames it at the end, so nobody reads half a file, and no crumb starts for one. The content is on the disk before the rename, so this also holds when the computer loses its power: the file is then complete, or as it was before. This costs a few milliseconds for each write. `WriteContent` creates the folders below the one of the volume. A crash can leave such a file, and nothing removes it.
- **On Windows a file that is open cannot be replaced.** `WriteContent` tries it for two to three seconds and then throws an `IOException`. So a crumb that replaces the file it has read must close the stream first.
- **Upper and lower case** differ in `GetItems` on every system. Whether `A.txt` opens `a.txt` is up to the file system.
- **A folder that is missing or cannot be read is an exception**, and not an empty volume. In a folder below, `GetItems` leaves out what it may not read, and any other problem is an exception. So is a disk that goes away while `GetItems` works on the folders below.
- **The mount point of a disk that is not mounted is an empty volume.** `GetContent` returns `null` there, `GetItems` has nothing, and `WriteContent` writes next to the disk. With a folder on the disk as the volume, each of them is an exception.
- **The user that runs the silo needs the rights** to list and enter the folders, to read the files, and to create, rename and delete files when crumbs write.

## Observability

| Signal | Source | Details |
|---|---|---|
| Traces | `ActivitySource` named `42.Crumble` | Spans for context creation, instantiation, execution and events |
| Metrics | `Meter` named `42.Crumble` | `crumble.crumbs` and `crumble.events` count each run of a crumb and of an event once, with the tag `outcome`. `crumble.crumb.duration` has a phase tag |
| Logs | `ICrumbTracer` (`DefaultCrumbTracer`) | Exceptions, also the ones of the journal, with crumb key, execution id and context key |
| Journal | `IJournalClient` | Optional, per execution; the [provider for Azure Storage](#the-journal) records state, duration, event, input and output |

**The outcome of a run** is `failure` when `context.Exception` is set at its end, and `success` otherwise. The journal uses the same rule.

- `CrumbExecutor` sets the exception when the crumb fails, or when only its middleware does, and clears it each time the crumb starts. So a crumb that a middleware runs again is one run with its last result.
- A middleware that handles a failure sets the exception to `null`. If it only hides the failure from the caller, the run is still a failure.
- A run whose crumb class, middleware, or tracer with its journal cannot be created is a failure in the metric and the log. It is not in the journal, because it never got that far. So a journal should connect to its storage when it records, not when it is created.
- For message events, each run of a crumb counts once in `crumble.events`, with its own outcome. A message that cannot be deleted is an error in the log, and no failure of its crumbs. The id of the message is on the span, not in the metric.
- A time or a volume event is a success when its crumb was started. How the crumb ends is in `crumble.crumbs`, the log and the journal.
- The path of an entity is on the span of the volume event, as `path`, not in the metric, and the key of the volume is in both. Each sweep is one entry in the log: how many entities it listed, how many of them were new or changed, and how many crumbs it started. It is information when one of them was new or changed, and debug otherwise. Each blob that is new or changed counts there, also when no filter matches it, but of the files only the ones whose crumbs have started. After a restart in the middle of a sweep over blobs it has only the pages since then. There is no entry when the end of a sweep cannot be stored, only a warning, and none for blobs when the last sweep ended less than one settling time ago.

**The crumb waits for the journal.** It starts when its beginning is recorded, and its caller gets the answer when its end is, so the end never comes before the beginning. The wait for the beginning is part of the phase `total`, not of `execution`. The wait for the end is in no phase.

- A record that fails is an error in the log, with the id of the execution. It changes neither the result of the crumb nor the metric.
- `JournalGuard` limits the wait, for all crumbs of a silo together. A record that takes longer than its `Timeout`, 5 seconds by default, counts as failed. The log has the timeout, and a warning with the cause when the record fails later.
- After such a record, or one that fails after half a second or more, the journal gets no other one for the time of `Pause`, 10 seconds by default. The crumbs that start meanwhile do not wait, and each logs an error. Then one record tries the journal again, and only its answer ends the pause. Without the pause the waits would add up in chains, loops and queues of crumbs, until their callers time out.
- So one record that is too slow costs the records of the next 10 seconds on that silo, also when the journal answers others. A journal that saves its records but needs seconds for each makes no pause, and its waits do add up. Give it a shorter `Timeout`.
- To change the limits, register a guard of your own: `services.AddSingleton(new JournalGuard { Timeout = …, Pause = … })`.
- The limit works only for a journal that waits asynchronously. One that blocks its thread holds the crumb.
- Without a recorded beginning the end is not sent, and in a pause no end is. When the storage saved the beginning but the journal gave up waiting for its answer, or when the end was not recorded, the record stays in the state `Executing`, and the log has the error.

**Crumbs that call each other are one trace** when the silos and the client use the Orleans `AddActivityPropagation()` and the application `AddCrumbleTracing()`. Orleans passes a trace on only while something listens to its source `Microsoft.Orleans.Application`, which `AddCrumbleTracing()` adds. With the source `42.Crumble` alone, each span of a crumb starts a trace of its own.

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
| Volume | `volume` | Volume and path of the entity: `documents/in/a.txt` |

The path of an entity is in the row also without the full store mode, so keep personal data out of the names of blobs and files.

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
var properties = OrleansCrumbExecutionContext.FromRequestContext().Properties;
properties.Remove(VolumeKeys.PropertyName); // of a run that was started here before

if (run.VolumeKey is not null)
{
    properties[VolumeKeys.PropertyName] = run.VolumeKey;
}

var flow = new OrleansFlowClient(grains, crumbs, CrumbExecutionContextProvider.FromContextKey(run.ContextKey));
await flow.StartCrumbAsync(run.CrumbKey, input);
```

`grains` is the `IGrainFactory` and `crumbs` the `ICrumbToGrainProvider` of the host. When the input is a value and the crumb declares another type for it, such as `int?`, name the declared one: `flow.StartCrumbAsync<int?>(run.CrumbKey, input)`.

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
- For large payloads, give the guard a longer `Timeout`, or keep them out with `MaxPayloadSize`. The timeout is also how long a crumb waits for a table that hangs, so it should stay well below the response timeout of Orleans, 30 seconds by default.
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
    Drop[("Folder<br/>in the temporary folder of the user")]
    Silo["Orleans.Silo<br/>3 replicas, Orleans dashboard"]
    Dev["Development<br/>web client, GET /dev, POST /dev/messages,<br/>POST /dev/files, POST /dev/drop, GET /dev/runs"]

    Aspire --> Redis
    Aspire --> Storage
    Aspire --> Silo
    Aspire --> Dev
    Silo --> Redis
    Dev --> Redis
    Dev -- "grain calls" --> Silo
    Dev -- "messages, files, runs" --> Storage
    Silo <--> Storage
    Dev -- "files" --> Drop
    Silo <--> Drop
```

- `GET /dev` calls `IChainedCrumbsFirstGrain`, which calls the second crumb through its executor.
- `POST /dev/messages` sends the body of the request to the queue `messages`, which has two crumbs.
- `POST /dev/messages/failing` sends it to `failing-messages`. One of its crumbs succeeds and never runs again. The other one always fails, and the message is in the queue `failing-messages-poison` after about a minute.
- `POST /dev/files/{path}` saves the body as a blob in the container `default`. Its crumb starts within about a minute, and prints the content.
- `POST /dev/drop/{name}` saves the body as a file in the folder `in` of the volume `drop`, which is the folder `42-crumble-playground` in the temporary folder of the user. For a new name that ends with `.txt`, a crumb starts within about a minute and writes the number of its words to `out/{name}.json`. The same name again is a changed file, which does not start this crumb.
- `GET /dev/runs` lists the runs of today from the journal, and `GET /dev/runs/{id}` shows one with its input and output. The silos write the journal in the full store mode.

## Extension points

| To change | Implement or replace |
|---|---|
| Cross-cutting behaviour around crumbs | `IMiddlewaresProvider` |
| Where execution records go | `IJournalClient` |
| What the journal stores of a run | `TableJournalSettings` |
| How long crumbs wait for the journal | `JournalGuard` |
| How executions are logged | `ICrumbTracerFactory`, `ICrumbTracer` |
| A new store for volumes | `IVolumeClientFactory` and `IVolumeClient`, registered with `AddVolumeStore()`. `VolumeKeys` and `VolumePaths` have the rules for volumes and paths, and `VolumeFilter` the one for the filter of an event |
| A new host | A new `Runtime.*` and `SourceGenerator.*` pair, sharing `Runtime.Core` |
| How often the scheduler of the time events ticks | `TimeEventsSettings.SchedulingInterval` |
| How often the volumes are polled | `VolumePoolingSettings.PoolingInterval`, for each store |
| Volume events of a new store | `IVolumePooling`, registered with `AddVolumePooling()`, and a grain on `VolumePoolingGrain<TState>`. Both are internal until the events have their contracts (424-201) |
| A new source of events | A class that reads the event registry and calls the generated delegate: on each silo when the source shares its messages between readers, as a queue does, and otherwise a grain. Before each start it calls `OrleansCrumbExecutionContext.FromRequestContext().SetEvent(type, source, id)`, so that the journal knows the event |

## Where the host leaks today

The aim is for hosts to be interchangeable, but some generated and shared code is still tied to Orleans:

- The executors take `IGrainFactory`, and the generated files use Orleans types.
- `MessageModel` lives in `Runtime.Orleans`, although crumbs on any host would use it.
- `ICrumbExecutor.PrepareExecutionContext` takes an Orleans `Grain`.
- All event implementations are written for Orleans: grains, or a part of the silo.

This is expected at this stage, because only one host exists. It becomes work when the second runtime starts.
