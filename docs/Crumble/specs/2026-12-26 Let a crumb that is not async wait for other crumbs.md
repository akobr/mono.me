# Let a crumb that is not async wait for other crumbs

Issue [424-491](https://linear.app/424fun/issue/424-491/let-a-crumb-that-is-not-async-wait-for-other-crumbs), road map 1.0: "polish solution for Orleans". It was found while the blob volume client of 424-197 got a fix for the same hang.

## Problem

A crumb can be a plain method, such as `[Crumb] public void Run()`. Such a crumb can only wait for another crumb by blocking:

```csharp
[Crumb]
public void Run() => flow.ExecuteCrumbAsync(CrumbKeys.Orders.Import).Wait(); // never returns
```

The wait never ends, the called crumb is usually never started, and a crumb with `IsSingleAndSynchronized` keeps its grain blocked, so later calls with the same context key time out.

## Current State

From the code at `ed1a4c5d2`, from the source of Orleans 10.4.2, and from runs on test clusters of one and two silos.

- `src/Crumble/SourceGenerator.Orleans/src/Emit/CrumbFileEmitter.cs`, `WriteCall`: a crumb whose method returns no task (`CrumbModel.IsAsync` is `false`) is called directly in `RunCrumb`, on the turn of its grain.
- An Orleans activation has one turn at a time. Whatever awaits without `ConfigureAwait(false)` in a crumb goes on in a later turn, and there is none until the crumb returns.
- Orleans itself awaits that way when a crumb makes a call:
  - `MessageCenter.AddressAndSendMessage` waits for the silo of the target before it sends the message. A `[StatelessWorker]`, which most crumbs are, is never in the cache of silos, so its call is never sent.
  - `GrainReferenceRuntime` and `OutgoingCallInvoker.Invoke` await each outgoing call filter. `AddCrumble()` adds one, `RunningCrumbContextCallFilter`, and `AddActivityPropagation()` another.

What the runs showed, with a crumb that waits up to 10 seconds and a response timeout of 3 seconds:

| The crumb waits for | As it is | Without a call filter |
|---|---|---|
| `IFlowClient.ExecuteCrumbAsync` in each form, a generated executor, a grain that is not a crumb | hangs, the target did not run | `TimeoutException`, the target did not run |
| the same, for a synchronised crumb whose silo is known | hangs, the target ran | works |
| `IFlowClient.StartCrumbAsync` | hangs | hangs |
| an `async` method of its own with a plain `await` | hangs | hangs |

So `ConfigureAwait(false)` in `RunningCrumbContextCallFilter` and `OrleansFlowClient` would not be enough: the awaits of Orleans stay.

## Proposed Changes

### 1. The generated grain runs such a crumb on the thread pool

`CrumbFileEmitter.WriteCall` writes for a crumb that returns no task:

```csharp
await executor.ExecuteCrumbWithMiddlewares(
    context,
    () => global::System.Threading.Tasks.Task.Run(() =>
    {
        output = instance.Read(input);
        context.Output = output;
    }));
```

- The crumb still blocks a thread, but not the turn of its grain. Orleans recommends `Task.Run` for blocking code in a grain.
- The grain awaits the task, and it is not reentrant. So a synchronised crumb still handles one call at a time.
- `Task.Run` passes the `ExecutionContext` on, so the running context of the crumb, the `RequestContext` of Orleans and the current activity stay.
- `await` throws the exception of the crumb itself, so the tracer, the journal and the caller get the same failure as today.

A crumb that returns a `Task` or `ValueTask` stays on the turn of its grain. Its parts never run at the same time there, which a crumb with a `Task.WhenAll` can rely on, and it can `await`.

### 2. What changes for a crumb that returns no task

- A task that it starts and does not wait for runs at the same time as the crumb. Before, its parts ran only after the crumb had returned.
- Orleans does not know the calling grain of the calls it makes. The trace has no `rpc.orleans.source_id` for them, and an outgoing call filter of the application sees no `SourceId`. The parent span, the context key, the flags and the properties do not change.

Both are documented.

### 3. What stays

A crumb that returns a task and still blocks, with `.Wait()`, `.Result` or `GetAwaiter().GetResult()`, hangs as before. The documentation says so. No diagnostic is planned: whether a wait blocks cannot be told from the text of a crumb, because it can be in any method the crumb calls.

### 4. Tests

- Generator: a crumb that returns no task is run by `Task.Run`, in all four shapes, and one that returns a task is not.
- Cluster, in `Runtime.Orleans/testint`: a crumb that returns no task
  - waits for each call: `IFlowClient` in each form, an executor, a grain that is not a crumb, an `async` method of its own;
  - passes its context key, flags and properties on, and its volume client has the same context;
  - gives the failure of a crumb it waits for to its caller;
  - runs alone with `IsSingleAndSynchronized`, also while it waits, and its grain takes the next call after that.

### 5. Documentation

`docs/Crumble/architecture.md` (the generated grain, the properties of the design), `docs/Crumble/concept.md` and `docs/Crumble/planning.md`, and the public page `docs/42for.net/crumble/crumbs.md`.
