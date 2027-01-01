# Crumble: the concept

Crumble lets you write an event-driven or scheduled job as a plain C# method and decide later where it runs.

You mark a method with `[Crumb]`. A source generator writes the hosting code around it, so the method itself stays free of any framework. That hosting code can target a distributed Orleans cluster, or an in-process job runner (TickerQ), from the same crumbs. The goal is to also target Azure Functions, with no reflection at runtime.

```csharp
public class InvoiceCrumbs(IInvoiceStore store)
{
    [Crumb]
    public Task<Invoice> Load(string invoiceId) => store.Get(invoiceId);
}
```

This is the idea more than the current state. For what works today, see [planning.md](planning.md). For how it is built, see [architecture.md](architecture.md).

## The problem it solves

Background work in .NET usually ties business logic to the hosting technology. A method becomes an Azure Function with its trigger bindings, an Orleans grain with its interface, or a Hangfire job. Moving it means rewriting the host glue, and often the logic with it.

Event-driven systems add a second difficulty: it is hard to see what happened. Work is spread over many small executions, and you often need to explain a run from days ago, not only the one in progress.

Crumble's answer has three parts:

1. **Keep the unit of work plain.** A crumb is an ordinary method on an ordinary class, created through dependency injection.
2. **Generate the host, do not reflect over it.** Everything specific to the host is produced at compile time, which keeps startup fast and moves many mistakes to the build.
3. **Build observability in.** Every execution passes through one pipeline that traces, measures and can journal it.

## The building blocks

### Crumb

A crumb is one unit of work: a method marked with `[Crumb]`. Each execution is isolated from the others. A crumb has at most one input and one output, and it can be synchronous or asynchronous. An asynchronous crumb, which returns a task, has to `await` the crumbs it calls. A synchronous one can block until they end, but holds a thread meanwhile, so a crumb that calls others is best asynchronous ([why](architecture.md#waiting-for-a-call)). Its class is resolved from dependency injection, or created with its constructor dependencies injected, so it can take services as usual. Crumbs that belong together live in the same class.

### Crumb key

Every crumb has a unique string identifier, the crumb key. It is used for loosely coupled calls, in logs and in the journal. It is calculated by default, and you can set your own with `[Crumb(Key = "...")]`. A generated `CrumbKeys` class holds the keys of a library as constants.

### Executor

For each class with crumbs the generator writes a typed client, `I<ClassName>Executor`, with one method per crumb. This is the preferred way to call a crumb: it is checked by the compiler and looks like a normal method call, even though the crumb may run on another machine.

```csharp
public class ChainedCrumbs(IChainedCrumbsExecutor executor)
{
    [Crumb]
    public Task<string> First() => executor.Second();

    [Crumb]
    public Task<string> Second() => Task.FromResult("Hello from Second.");
}
```

A crumb calling another crumb through its executor is the basic form of orchestration.

### Flow client

`IFlowClient` is the loosely coupled alternative. It calls a crumb by its key, so the caller needs no reference to the generated executor. It can wait for the result (`ExecuteCrumbAsync`) or start the crumb and move on (`StartCrumbAsync`).

```csharp
public class Orchestrator(IFlowClient flow)
{
    [Crumb]
    public async Task<string> Greet()
    {
        var name = await flow.ExecuteCrumbAsync<string>(CrumbKeys.Orchestrator.FindName);
        await flow.StartCrumbAsync(Remember, name);
        return $"Hello, {name}!";
    }

    [Crumb]
    public string FindName() => "World";

    [Crumb]
    public Task Remember(string name) => Task.CompletedTask;
}
```

`flow.StartCrumbAsync(Remember, name)` is a shorter way to write the key. The generator replaces it with the call by key at compile time, and a build with analyzers fails when the method is not a crumb or the types do not fit. [Calls by a method name](architecture.md#calls-by-a-method-name) has the limits, also of builds without analyzers.

A start gives back the id of the execution as soon as the runtime has taken the crumb over. The caller does not learn how the crumb ends: a failure is in the log and the journal, under that id. A start is kept in memory, so it is not a queue: starts that have not run yet are lost when the host crashes, or when the last host stops.

### Events: time, message and volume

Crumble deliberately supports only three kinds of event. The claim is that combining them covers almost every orchestration.

| Event | Happens when | Input to the crumb |
|---|---|---|
| Time | A CRON schedule is due, optionally in a given time zone | The time it was due, in UTC |
| Message | A message arrives on a queue | The raw text, or a `MessageModel` with the id and the text |
| Volume | A new entity in a volume matches a path filter | The path of the entity |

Each kind has its attribute: `[TimeEvent]`, `[MessageEvent]` and `[VolumeEvent]`. *Event* is the one name for them, in the code and in all documents.

An event can be declared in code as an attribute on the crumb. The plan is to also allow configuring events from the [2S platform](../42for.net/platform/introduction.md), so that they can change without a redeploy.

### Volume

A volume is an abstraction over a source of entities organised like a tree of folders: files, blob storage, or documents in a database. It is designed for large numbers of entities. A crumb reads and writes through `IVolumeClient` without knowing the backing store, and a volume event starts a crumb for each new entity that matches its filter.

An entity has a path, and a path means the same for every crumb: the one that an event gives opens the entity that started the crumb, also in the next crumbs of its chain. A crumb that needs a certain volume, or a folder for each tenant, says so in a volume context, `IVolumeClient<TContext>`. An entity that does not exist is `null`.

### Execution context

Each execution carries a context: a unique id, a context key, a set of flags and a dictionary of properties. A crumb reads and changes its own context through `ICrumbExecutionContextProvider`. The key, the flags and the properties travel along a chain of crumb calls, while each crumb of the chain gets an id of its own.

The **context key** partitions work. It is part of the identity of an execution, so the same crumb under two context keys runs independently. A natural use is one context key per tenant or per project.

The first call of a chain chooses the key, and it is `"default"` without one:

```csharp
using (RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = "tenant-a" }))
{
    await flow.StartCrumbAsync(CrumbKeys.Reports.Create);
}
```

A crumb then calls the next crumbs under its own key, through their executors or through the flow client, and a volume client injected into a crumb works for that crumb's context. Each crumb starts with the flags and properties its caller's context has when the call is made. [architecture.md](architecture.md#runtime-executing-a-crumb) lists the limits, such as a synchronised crumb that calls itself under the same key.

### Synchronised crumbs

By default a crumb can run concurrently and scales out freely. With `[Crumb(IsSingleAndSynchronized = true)]` there is one instance per context key, and its calls are processed one at a time. This gives you a simple form of mutual exclusion with no locks in your code. On Orleans this is so in the whole cluster, on TickerQ in the one process. A run of more than 2 hours needs [a higher limit in Orleans](architecture.md#runtime-executing-a-crumb).

### Middleware, tracer and journal

Every execution passes through the same pipeline:

- **Middleware** wraps the execution with cross-cutting behaviour.
- **The tracer** logs the execution, and the runtime reports OpenTelemetry traces and metrics.
- **The journal** is optional. It records each execution in persistent storage: its state, its duration, the event that started it, and its input and output. So a past run can be examined, and its crumb started again with the same input, see [architecture.md](architecture.md#the-journal). The crumb starts when its beginning is recorded, and the caller gets the answer when its end is. When the journal fails or does not answer in time, this is logged and the crumb goes on.

## How the pieces fit together

```mermaid
flowchart LR
    subgraph events["What starts a crumb"]
        T[Time]
        M[Message]
        V[Volume]
        C["Code: executor<br/>or flow client"]
    end

    subgraph crumble["Crumble"]
        P["Execution pipeline:<br/>context, middleware,<br/>tracing, journal"]
    end

    subgraph code["Your code"]
        K["Crumb:<br/>a plain method"]
    end

    subgraph host["Where it runs"]
        O["Orleans cluster"]
        F["Azure Functions<br/>(planned)"]
        Q["TickerQ in your app"]
    end

    T --> P
    M --> P
    V --> P
    C --> P
    P --> K
    K -- "calls other crumbs" --> C
    crumble -. "generated for" .-> host
```

## Using it

From the point of view of an application developer, the intended experience has four steps:

1. Create a project for your crumbs and add the source generator package for your host.
2. Write crumbs.
3. Reference the matching runtime package from your application.
4. Register everything:

```csharp
builder.Services.AddCrumble().AddCrumbs();
```

The application that runs the crumbs also adds the events they use, each from its own package. For time this is `AddTimeEvents()`, for messages `AddMessageEvents()`, and for volumes `AddVolumeEvents()`. When crumbs read or write entities, it also adds the store of the volumes: `AddBlobVolumes()` for Azure Blob Storage.

The third and fourth steps stay the same when the host changes. Only the package references differ, which is what makes swapping the host possible.

On Orleans, crumbs, generated grains and your own Orleans types all live in one project. Making that possible took a Roslyn feature that lets the Orleans generator see Crumble's output, which [source-generator-issue.md](source-generator-issue.md) explains.

## Principles

- **The method is the contract.** No base class, no interface to implement, and no framework types are required in a crumb's signature.
- **Compile time over runtime.** Discovery and wiring are generated. Runtime reflection is avoided as a goal, and mistakes should surface as build errors.
- **Few concepts.** One unit of work and three kinds of event.
- **Portable by construction.** Code that depends on a host is generated or lives in a runtime package, never in a crumb. A host can ask something of the types that a crumb takes and returns: on Orleans they need `[GenerateSerializer]`, on TickerQ they have to be JSON, and the build says so. [What a host has to do](architecture.md#what-a-host-has-to-do) has what is the same on each host.
- **Observable by default.** Tracing and metrics are part of the pipeline, not something added later for each job.

## Choosing a host

| Host | Best for | Status |
|---|---|---|
| Orleans | A central cluster for many jobs and products, with room to scale | Works, current focus |
| Azure Functions | Serverless, paying per execution | Planned for 1.1 |
| TickerQ | Smaller applications, with everything in one process and one instance | [Works](architecture.md#in-one-process-tickerq), on the last open-source version of TickerQ |
