# Make Event and Executor of EventModel required

Issue [424-562](https://linear.app/424fun/issue/424-562/make-event-and-executor-of-eventmodel-required-before-the-public-api), road map 1.0: "prepare all abstraction and all core concepts". It blocks 424-202, which publishes the packages of Crumble 1.0. It comes from the reviews of [424-192](reviews/2026-12-27%20One%20name%20for%20events.md), which left it out because it changes a public type and not a name.

## Problem

An application can register an event by hand with `RegisterEvent`. When it forgets the attribute of the event or the delegate that starts the crumb, nothing tells it so before a silo runs. What then happens depends on the event, and no message says that the registration is incomplete:

| Missing | Time event | Message event | Volume event |
|---|---|---|---|
| `Event` | Each tick fails with a `NullReferenceException`. The other crumbs still start, but the time of the tick is not stored | The silo does not start, and the `NullReferenceException` does not name the crumb | The same as for messages |
| `Executor` | The crumb never runs. Each time it is due, an error is logged | Each delivery fails until the message goes to the poison queue | The crumb never runs. Each blob logs an error and is not tried again |

The table is from the issue and follows from reading the code.

Crumbs with `[TimeEvent]`, `[MessageEvent]` or `[VolumeEvent]` are not affected, because the generated code always sets both.

**Why now:** a new `required` property breaks every caller that does not set it. No Crumble package is published, so today only our own tests have to change. After 1.0 it would be a breaking change of a public type.

## Current State

From the code at `9ce42e757`.

`EventModel<TEvent, TInput>` in `src/Crumble/Runtime.Core/src/Events/EventModel.cs` requires only the key of the crumb:

```csharp
public required string CrumbKey { get; init; }

public bool IsSingleAndSynchronized { get; init; }

public TEvent Event { get; init; }

public Func<IServiceProvider, TInput, Task> Executor { get; init; }
```

`Event` and `Executor` are not nullable, so the compiler warns about both in the model itself (`CS8618`, lines 11 and 13). Whoever creates a model gets no warning.

Every place that creates a model:

| Where | `Event` | `Executor` |
|---|---|---|
| `SourceGenerator.Orleans/src/Emit/CrumbAssemblyEmitter.cs:223`, the generated `AddCrumbs()` | Set | Set |
| `Runtime.Orleans/testint/ScheduleTests.cs:70` | Set | Set |
| `Events.Time.Orleans/test/TestScheduler.cs:127` | Set | Set |
| `Events.Message.AzureStorageQueue.Orleans/test/MessageEventsStartTests.cs:252`, `MessageReceiversTests.cs:23`, `Polling.cs:47` | Set | Set |
| `Runtime.Orleans/test/EventRegistryTests.cs:57`, `Model<TEvent, TInput>(crumbKey)` | **Missing** | **Missing** |
| `Events.Volume.AzureStorageBlobs.Orleans/test/EntryPointTests.cs:178`, `CreateServices` | Set | **Missing** |
| `Events.Volume.AzureStorageBlobs.Orleans/test/TestPolling.cs:74`, `On(…)` | Set | **Missing**, `Restart` sets it later with `with` |

`EventRegistryOptions` keeps a model once when it is registered twice. It compares the records, and `Executor` by its reference.

The section "The event registry" in `docs/Crumble/architecture.md` says where an event registered by hand belongs, but not what it has to set.

## Proposed Changes

### 1. The model

```csharp
public required TEvent Event { get; init; }

public required Func<IServiceProvider, TInput, Task> Executor { get; init; }
```

`IsSingleAndSynchronized` stays optional, because `false` is the default of `[Crumb]` too.

A caller that leaves one out gets the error `CS9035` with the name of the property. The generated code, the runtime and the copy of a model with `with` need no change.

### 2. The test helpers

The tests keep checking the same things. Where a test never starts the crumb, the delegate is `static (_, _) => Task.CompletedTask`, as in `MessageReceiversTests.cs`.

- **`EventRegistryTests.Model`** takes the attribute as a second parameter. `new TEvent()` is no way out, because `TimeEventAttribute` needs a CRON expression.
- **`EntryPointTests.CreateServices`** sets the delegate.
- **`TestPolling.On`** sets the delegate. `Restart` still replaces it with the one that records the starts.

### 3. Documentation

The section "The event registry" in `docs/Crumble/architecture.md` says what an event registered by hand has to set, with an example: `CrumbKey`, `Event` and `Executor`. It also says what `IsSingleAndSynchronized` is for, and that the model does not take it from the crumb.

### 4. Commits

1. This plan.
2. The model with the test helpers. They do not build without each other.
3. The documentation.
4. The review.

### 5. Verification

- `EventModel.cs` builds without a warning, and no project has a warning that it did not have before.
- A temporary project that references `Runtime.Core` compiles with a complete model. Without `Event`, and without `Executor`, it gets `CS9035`.
- All Crumble tests pass, as many as before: the unit tests, the cluster tests, and the ones on Azurite.
- The example of the documentation compiles.

## Not part of this change

- **A check at run time.** `required` does not stop somebody who sets `null!` on purpose.
- **Where `RegisterEvent` belongs.** `IEventRegistry` offers it also after the start, although the registry is not made for changes while a silo runs. 424-201 defines the contract between events and hosts.

## Second opinion

The CodeRabbit plan attached to the issue comes to the same change. Taken from it: the temporary project that checks the compiler errors one by one. Its test list lacks `Journal.AzureStorageTables/test`, which came to `main` later, and it runs here too.
