# Crumbs and how work with them

Crumbs are created by decorating a method with `[Crumb]` attribute. By default, a crumb is designed as a unit of work, with each execution totally isolated and unrelated to the others. Crumbs can be grouped logically by defining them in the same class. Each crumb is called asynchronously, and it can have an input and an output.

## Crumb identification (key)

Each crumb has a unique identifier that can be used for lossecoupling execution and be included in observability logs. The identification is calculated by default based on the full qualified name and the number of parameters. If you want to manage your crumb keys yourself, you can do it by `Key` property on the attribute. It is important to make sure the keys are globally unique.

```csharp
public class SimpleCrumbs
{
    [Crumb(Key = "SimpleCrumbs.CustomAndUniqueCrumbKey")]
    public Task SimpleJob() => Task.CompletedTask;
}
```

## Execution of a crumb

Executing a crumb can be done in two ways. The first option is a strongly typed approach, which will be preferred within the application and in directly referenced libraries. It is done by calling the generated `I<CrumbsClassName>Executor` interface. Each crumb is represented as a method on the interface.

```csharp
public interface IAsyncCrumbsExecutor
{
    Task SimpleJob();
}
```

The second way is more loosely coupled, where you need to know the key and use the generic interface `IFlowClient`. There are multiple methods to call a crumb with/without input and output. The client is registered by `AddCrumble()` and injected through a constructor. To simplify the management of the crumb keys, each library of them contains generated list of all keys in the static class `CrumbKeys`.

```csharp
public class Orchestrator(IFlowClient flow)
{
    [Crumb]
    public async Task Orchestrate()
    {
        var data = await flow.ExecuteCrumbAsync<List<InputData>>(CrumbKeys.MyCrumbs.Input);
        await flow.ExecuteCrumbAsync<List<InputData>, string>(CrumbKeys.MyCrumbs.Process, data);
    }
}
```

Both ways run the crumb under the context key of the caller.

When you have a reference to the class with the crumbs, you can write the name of the method instead of the key. The source generator replaces it with the key, and the build fails if the method is not a crumb or if the types do not fit. This check needs a build with analyzers. Visual Studio skips them by default when it builds for *Start Debugging* or *Run Tests*, and then a wrong call fails only when it runs.

```csharp
var data = await flow.ExecuteCrumbAsync<List<InputData>>(myCrumbs.Input);
```

### Waiting for another crumb

A crumb that calls another one should return a `Task` or a `ValueTask` and `await` the call, as above. Never block in such a crumb with `.Wait()`, `.Result` or `.GetAwaiter().GetResult()`, it would wait forever.

Only a crumb that returns neither of them can wait by blocking. It holds a thread until the other crumb ends, so do not use it where many crumbs wait at the same time: the application runs out of threads.

```csharp
[Crumb]
public string Greet(string name)
{
    return flow.ExecuteCrumbAsync<string, string>(CrumbKeys.MyCrumbs.Translate, name).GetAwaiter().GetResult();
}
```

### Fire-and-forget

`StartCrumbAsync` starts a crumb and does not wait for it. You get the identification of the execution, which is used in the logs and the journal. A failure of the crumb is reported there, not to the caller. A start is kept only in memory, use a message when the work must not be lost.

```csharp
string executionId = await flow.StartCrumbAsync(CrumbKeys.MyCrumbs.Process, data);
```

## Observability

A major focus is on observability and the potential for reverse-engineering. In event-driven systems, this is one of the most important aspects, not just to understand what is happening right now, but also to check the process that happened a couple of days ago. For these reasons, there is native integration with OpenTelemetry, everything is detailedly logged, and many metrics are reported. Everything around crumbs, their orchestration, and initial events.

When more is needed, it is possible to enable **a journal** that will report and store details of the processing: the state, the duration, the event that started it, and all input and output models. This is extremely handy for reverse engineering, and for starting a crumb again with the same input. The journal can be stored in your favorite persistent storage. The only requirement is to reference or implement a desired provider. A crumb waits a moment for the journal, but a record that fails never fails the crumb, it is only logged.

```csharp
// needs a TableServiceClient, and a BlobServiceClient for the inputs and outputs
services.AddTableJournal();
```

Everything in the inputs and outputs that becomes JSON is stored, also personal data and secrets. You are responsible for who can read them and for how long they are kept. To store none of them, set `IsFullStoreEnabled` to `false`.

## Syncronization of a crumb

There is a built-in option to ensure each crumb is a singleton, and that every call is processed synchronously. The behavior can be enabled by setting the `[Crumb]` attribute's `IsSingleAndSynchronized` property to `true`.

```csharp
[Crumb(IsSingleAndSynchronized = true)]
public void HelloWorld()
{
    Console.WriteLine("Hello, World!");
}
```

On Orleans this is so in the whole cluster, and on TickerQ inside your application. A synchronised crumb must not wait for itself, also not through other crumbs: such a call fails.

On Orleans, if a run can take more than 2 hours, raise `SiloMessagingOptions.MaxRequestProcessingTime` above its longest time. Otherwise Orleans takes the crumb as stuck, and the next call runs beside it.
