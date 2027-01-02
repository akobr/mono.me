# Separate host-neutral abstractions from the Orleans runtime

Issue [424-201](https://linear.app/424fun/issue/424-201/separate-host-neutral-abstractions-from-the-orleans-runtime), road map 1.0: "prepare all abstraction and all core concepts". It blocks the hosts of 1.1, such as TickerQ (424-203) and Azure Functions (424-204), and it has to be in the first published packages (424-202).

## Problem

Crumble promises that a crumb runs on any host, and that only the package references change. Today only Orleans has a runtime, and the line between Crumble and Orleans is not clean:

| What | Where it leaks |
|---|---|
| `MessageModel`, the input of a crumb with `[MessageEvent]` | It is in `Runtime.Orleans` and has Orleans attributes. Such a crumb does not compile without Orleans |
| `ICrumbExecutor.PrepareExecutionContext` | It takes an Orleans `Grain` |
| The executor, the running context, the injected volume clients, most of `AddCrumble()` | They need nothing of Orleans, but are in `Runtime.Orleans`. A second host would have to copy them |
| The events | Each one puts its data into the `RequestContext` of Orleans before it starts a crumb. Nothing says what a host has to do for an event |
| `OpenTelemetry` | It references `Runtime.Orleans` for one constant, the name of an activity source. An application on another host that wants traces would get Orleans too |
| The source generator | One project for Orleans. Discovery, checks and the calls by a method name are the same for each host, but cannot be used by another one |
| `Events.Time.Abstractions`, `Events.Message.Abstractions`, `Events.Volume.Abstractions` | Unused copies of the event attributes |

**Why now:** moving a public type to another assembly and changing a public interface break users. No Crumble package is published, so today only this repository has to change.

The issue has the decisions, and this plan follows them:

- **The generator:** linked source, and one generator package for each host. Everything but the output and the checks of a host is shared.
- **The contract of an event:** two levels and no new interface. The event attributes are the contract for hosts with native triggers. `EventModel` in `IEventRegistry` is the contract for hosts with a scheduler or a polling of their own. The rules for the input, the waiting and the context are documented.
- **`[GenerateSerializer]`:** a documented rule of the Orleans host only.
- **The unused `Events.*.Abstractions`:** deleted. All basic events are in `Abstractions`.

## Current State

From the code at `f5f3d3f87`.

### Contracts and runtime

- `Abstractions` (`net10.0` and `netstandard2.0`) has `CrumbAttribute`, `IFlowClient` and the event attributes, without a reference to Orleans. `MessageEventAttribute` can be written on anything (`AttributeTargets.All`), the other two only on methods.
- `Runtime.Core` has no reference to Orleans. It has the contexts, the middleware and journal contracts, the tracer, the telemetry, the event registry and the shared parts of the volumes. It has no test project: its tests are in `Runtime.Orleans/test`.
- `CrumbExecutor` (`Runtime.Orleans/src/Execution/CrumbExecutor.cs`) uses Orleans in one method only, lines 46–58: `PrepareExecutionContext(Grain crumbGrain, Guid? executionId)` takes the key of the grain, and the flags and properties of the `RequestContext`.
- `RunningCrumbContext` is an internal `AsyncLocal` with the context of the running crumb. `OrleansCrumbExecutionContextProvider` gives it, or a new context from the `RequestContext` outside of a crumb. `RunningCrumbContextCallFilter` writes its flags and properties into each grain call.
- `EntryPoint.AddCrumble()` registers 17 services. Only the crumb-to-grain registry, the context provider, the call filter and the flow client belong to Orleans.
- `IEventRegistry` extends `IEventRegister`, so an event can also be registered while the host runs. Whether such an event ever starts its crumb depends on the kind of the event and on the silo: each implementation reads the registry of its own silo, at its start or at a tick. 424-562 left this question to this issue.
- `CrumbExecutionContext.Id` has no setter. A caller that only starts a crumb has to know the id of the execution first, so the Orleans context has an `init` setter.

### Events

`TimeEventsSchedulerGrain.cs:239`, `MessageProcessor.cs:156` and `VolumeEventPoolingGrain.cs:339` do the same: they create an `OrleansCrumbExecutionContext` from the `RequestContext`, name the event with `SetEvent`, and call `EventModel.Executor`. The properties reach the crumb only because this context writes each change into the `RequestContext`.

### Source generator

`SourceGenerator.Orleans/src` has about 2,700 lines. Orleans is in these places only:

| File | What is of Orleans |
|---|---|
| `Emit/CrumbFileEmitter.cs` | The grain interface and the grain class, the contracts they implement, and the body of an executor method, which gets the grain. Of the method that runs the crumb only one line: how the context is created |
| `Emit/CrumbAssemblyEmitter.cs` | The `IGrainFactory` in the constructor of an executor, `CrumbToGrainRegistrations.g.cs`, and one line of `AddCrumbs()` |
| `Model/CrumbModel.cs` | `GrainInterfaceName` and `GrainClassName` |
| `Validation/` | `CRUMB0007` (no serializer), `CRUMB0009` (the Orleans generator cannot see the grains), `CRUMB0012` (two crumbs with one grain name), and the words "grain" in the texts of `CRUMB0001` and `CRUMB0002` |
| `GrainSourceGenerator.cs` | The name of the targets file |

One rule comes from Orleans without naming it: `Flow/FlowCallReader.cs` decides with `CRUMB0014` which types a call by a method name may have. An input may be of a derived type, an output must be the same type, and an output may be ignored. That is what the variance of the grain contracts allows.

`build/42.Crumble.SourceGenerator.Orleans.targets` has nothing of Orleans but its name. NuGet imports a targets file only when it has the name of its package.

## Proposed Changes

After the change, a host consists of three things: a `Runtime.<Host>` on `Runtime.Core`, a `SourceGenerator.<Host>` on the shared source, and its event implementations.

### 1. `Abstractions`: everything a crumb needs

1. **The three projects `Events.*.Abstractions` are deleted**, also from `42.mono.slnx`.
2. **`MessageModel` moves to `Abstractions/src/Events/`.** The namespace stays `_42.Crumble`, and so do the two required properties. The Orleans attributes go away, and the record is `sealed`, because the surrogate of Orleans (section 3) stands for exactly one type.
3. `netstandard2.0` has none of the types that the compiler needs for `init` and `required`. They are added as internal types for this target only: `IsExternalInit`, `RequiredMemberAttribute`, `CompilerFeatureRequiredAttribute`, and `SetsRequiredMembersAttribute`, which the compiler puts on the copy constructor of such a record. The `net10.0` build forwards `IsExternalInit` to the framework. Without that, a library built against the `netstandard2.0` version could not find the setters at run time, when the application has the `net10.0` version.
4. **`MessageEventAttribute` can be written only on a method**, like the other two.
5. `CrumbAttribute` and the three event attributes get XML documentation: what starts the crumb, what its parameter has to be, the default of each property, the rules of a path filter, and both meanings of `IsSingleAndSynchronized`. `IFlowClient` says which types a call may have.

### 2. `Runtime.Core`: everything a host needs

**These types move from `Runtime.Orleans`**, with the same namespace:

| Type | Change |
|---|---|
| `ICrumbExecutorFactory`, `CrumbExecutorFactory` | None |
| `ICrumbExecutor`, `CrumbExecutor` | `void PrepareExecutionContext(ICrumbExecutionContext context)`: the host creates the context, and the executor keeps it for the crumb, its constructor and the log |
| `RunningCrumbContext` | Public, with `Current`, `Enter` and its `Scope` |
| `InjectedVolumeClient<T>`, `MissingVolumeClientFactory` | Stay internal |

**New or changed:**

- **`RunningCrumbContext.Enter(context)` says under which context crumbs are called.** The executor enters the context of a crumb. An event enters the one that it made, and so does an application that wants to start a crumb under a key or with properties of its own. How the context gets to the next crumb is the matter of the host.
- **`RunningCrumbExecutionContextProvider`** is the default provider: the running context, and outside of a crumb what two virtual methods give: `GetContextKey()`, which is `null`, and `CreateContext()`, a new context under that key.
- **The key and the rest come from two places, as today.** An executor or a flow client takes the key from the `ICrumbExecutionContextProvider` that it got, and the flags and properties always come from the running context. So a provider of the application that does not know the running context overrules the key of `Enter`, without a sign. An application that has a key of its own, such as the tenant of a web request, should therefore derive its provider from the one above and override `GetContextKey()`. The documentation shows that, and a test covers it.
- **`CrumbExecutionContext`**: `Id` gets an `init` setter, and the constant `DefaultContextKey` has the key `"default"`, which is written in three places today.
- **`AddCrumbleCore()`** in `CrumbleCoreEntryPoint` registers everything that is the same for each host, all with `TryAdd`: the options, the event registry, the executor and its factory, the provider above, the tracer, the null journal and its guard, the volume clients and the blank middleware. A host calls it at the end of its own `AddCrumble()`, after the registrations that replace one of them. An application does not call it.
- **`IEventRegistry` only reads.** It no longer extends `IEventRegister`, and `EventRegistry` loses `RegisterEvent`. Events are registered on `EventRegistryOptions`, before the host starts, as the generated `AddCrumbs()` and the example in the documentation do. That the registry always gives the same events is no promise, because events from the 2S platform are planned.
- **`EventKeys.DefaultQueueKey`** has the queue `"messages"` of an event without a `QueueKey`. It is a constant of the Orleans package today. The one of volumes, `VolumeKeys.Default`, is already here.

### 3. `Runtime.Orleans`: only Orleans

- `OrleansCrumbExecutionContext.FromGrain(Grain grain, Guid? executionId = null)` has the body of the old `PrepareExecutionContext`, with its activity `crumble.crumb.context-creation`. The generated grain calls it.
- `OrleansCrumbExecutionContextProvider` derives from `RunningCrumbExecutionContextProvider`, and creates a context from the `RequestContext`, as today.
- `AddCrumble()` registers the crumb-to-grain registry, the provider, the call filter and the flow client, and then calls `AddCrumbleCore()`.
- **A surrogate for `MessageModel`**: an internal struct with `[GenerateSerializer]` and a converter with `[RegisterConverter]`. So a crumb can take a `MessageModel`, alone or in another type, without an attribute of Orleans in `Abstractions`.

`OpenTelemetry` references `Runtime.Core` instead of `Runtime.Orleans`, and has the name of the activity source of Orleans, `Microsoft.Orleans.Application`, as a constant of its own. Listening to a source that nobody creates costs nothing, so `AddCrumbleTracing()` stays the same for each host.

### 4. The events start crumbs under a neutral context

The three event implementations stay Orleans packages. What they do before a start no longer names Orleans:

```csharp
var context = new CrumbExecutionContext();
context.SetEvent(EventKeys.Message, queueKey, message.MessageId);

using (RunningCrumbContext.Enter(context))
{
    await receiver.Executor(services, input);
}
```

On Orleans the existing call filter writes the flags and properties of the running context into the call, so the crumb gets the same as before. Two things are new:

- The context of an event is always empty at its start. Nothing of the `RequestContext` of a tick or a reminder can get into it, and nothing of it stays in the calls that the scheduler or the polling makes for itself.
- A delegate that was registered by hand and adds a property has to do it on the running context, which `RunningCrumbContext.Current` and `ICrumbExecutionContextProvider` give. What it writes into the `RequestContext` only is removed from the call, as in a crumb today.

The example that starts a run of the journal again, in `architecture.md`, gets shorter in the same way. It uses the injected `IFlowClient` and no type of Orleans. Beside it stands what an application with a context provider of its own has to do (section 2).

### 5. The source generator: shared source and a part for each host

```
src/Crumble/
├── SourceGenerator.Shared/
│   ├── Directory.Packages.props            # the pin of Roslyn 5.9, for each generator
│   ├── src/
│   │   ├── SourceGenerator.Shared.props    # imported by each generator project: links the source, sets the package up
│   │   ├── build/42.Crumble.SourceGenerator.targets
│   │   ├── CrumbSourceGenerator.cs         # the pipeline, the base class of each generator
│   │   ├── CrumbHost.cs                    # what a host brings
│   │   ├── Discovery/ Model/ Flow/ Validation/ Emit/
│   │   └── …
│   ├── testhost/                           # the generator of a second host, see section 6
│   └── test/
└── SourceGenerator.Orleans/
    ├── Directory.Packages.props            # imports the shared one
    ├── src/
    │   ├── GrainSourceGenerator.cs         # [Generator], with the host below
    │   └── Orleans/                        # OrleansHost, its output and its diagnostics
    └── test/
```

There is no project in `SourceGenerator.Shared/src`. The files are compiled into each generator, so a generator package still has one assembly and no dependency.

**`CrumbHost` is the only seam.** It is an internal abstract class, so it is no public API and can change with each new host:

| Member | Orleans |
|---|---|
| The service that an executor needs besides the context provider: its type and its name | `global::Orleans.IGrainFactory`, `grainFactory` |
| Writes the body of an executor method | Gets the grain by `GetCrumbGrain` and calls it |
| Writes what runs one crumb | The grain interface and the grain class |
| Gives more files for the assembly, and writes its lines into `AddCrumbs()` | `CrumbToGrainRegistrations.g.cs`, and the line for `CrumbToGrainRegistryOptions` |
| Checks the types of one crumb | `CRUMB0007` |
| The diagnostic for a compiler without the pre-compilation phase, or none when the host does not need the phase | `CRUMB0009` |

- **The run of a crumb is shared.** `CrumbRunEmitter` writes the statements from the creation of the executor to the output. A host gives it the expressions of the executor factory and of the context. So a crumb that returns no task runs with `Task.Run` on each host, and behaves the same.
- **`CrumbModel.GrainName` becomes `GeneratedName`**, the class and the method, with a hash for overloads. The names of a grain are made of it in the Orleans part. No generated grain gets another name. Two crumbs can still have the same name, such as `Order.ItemAdd` and `OrderItem.Add`. Each host that writes a type for each crumb has this problem, so the check `CRUMB0012` is shared, with a text without "grain".
- **`CrumbProblem` holds its `DiagnosticDescriptor`** instead of an id that one list has to know. A descriptor compares by value and refers to no compilation, so the incremental cache works as before.
- The ids of the diagnostics stay. `CRUMB0001` and `CRUMB0002` get a text without "grain" and without the name of one targets file. `CRUMB0007` takes `MessageModel` as a type with a serializer.
- `GrainKeys.g.cs`, the file with the class `CrumbKeys`, gets the name `CrumbKeys.g.cs`.
- **The targets file is shared** and gets packed as `build/<package id>.targets`, which is the name that NuGet wants. A project in this repository that references a generator project imports the shared file. The generator recognises the file as the sign to read the compilation by the beginning `42.Crumble.SourceGenerator.` and the end `.targets` of its name, so with and without the name of the host.

The content of the generated files does not change, except for the lines with the context.

### 6. Tests

- **`Runtime.Core/test`** (`42.Crumble.Runtime.Core.UnitTests`) gets the tests of `Runtime.Orleans/test` that need nothing of Orleans: the executor, the counts, the journal and its guard, the running context, the event registry, the volume clients and paths. They move with `git mv` and check the same, on `AddCrumbleCore()` and `CrumbExecutionContext`. The project has no reference to Orleans, and one test checks that no assembly of Orleans is next to it. `MetricRecorder.cs` moves too, so the three event test projects that link it get another path.
- **A second host, only for the tests.** It runs the crumbs in the process, without a job or a grain.
  - `SourceGenerator.Shared/testhost` is its generator: a project that imports the shared props, with one class for the host. So the props, the seam and the package setup are proven by a second user.
  - `SourceGenerator.Shared/test` (`42.Crumble.SourceGenerator.Shared.UnitTests`) has its runtime, on `Runtime.Core` and `AddCrumbleCore()`, and classes with crumbs and all three event attributes. The build of this project runs the generator, as the one of a user does. It has no reference to Orleans, and the same test as above checks that.
- **What the tests of the second host check** is what each host has to keep:
  - a crumb called by its executor, by its key and by its method gets the key of its caller and a copy of its flags and properties, and its own changes do not come back;
  - a call may have an input of a derived type, and may ignore the output;
  - an event starts a crumb with its input under the context of the event, a time or volume event does not wait for it, and a message event does;
  - a model without an attribute of Orleans gets no diagnostic.
- The tests of the generator in `SourceGenerator.Orleans/test` stay there. They run the shared code with the Orleans generator, which is the host that users have. The tests for the targets file and for reading the compilation run with both names of the file.
- **The `StartContextTests` of the three events** read the `RequestContext` today. They read the running context instead, in the delegate, and check that there is none when the scheduler or the polling stores its state and after the poll.
- **New tests for Orleans:** a `MessageModel` in a list and in a model of the user crosses the cluster, a crumb that an event started gets the properties of the event from the neutral context, and a provider derived from the default one gives its key outside of a crumb and the running one inside.
- **A test goes away:** `EventRegistryTests.An_event_registered_at_run_time_joins_the_declared_ones`, with the feature it checks.
- Both new projects are in `42.mono.slnx`, and each one is a step of the job `tests` in `Crumble.AllTests.yml`. The name of the job stays, because it is a required check.

### 7. Documentation

`docs/Crumble/architecture.md`:

- The table and the picture of the projects, the generator, the picture of a call, "Context propagation", dependency injection with the provider of an application, the example that starts a run again, and the row "A new source of events" of the extension points.
- **A new section "What a host has to do"** replaces "Where the host leaks today". It has the parts of a host, and the contract of an event, which each host keeps:

| | Time | Message | Volume |
|---|---|---|---|
| Native trigger: what the host reads | `[TimeEvent]` | `[MessageEvent]` | `[VolumeEvent]` |
| Own scheduler or polling: `GetEvents` with | `TimeEventAttribute`, `DateTime` | `MessageEventAttribute`, `MessageModel` | `VolumeEventAttribute`, `string` |
| Input of the crumb | The due time in UTC | The `MessageModel`, or its text for a `string` | The path in the volume |
| Without a value | UTC | The queue `messages` | The volume `default`, all paths |
| The event is done when | The crumb was started | All its crumbs succeeded. After a failure it comes again | The crumb was started |
| Context | Key `"default"`, `SetEvent` with the key of the crumb and the due time | Key `"default"`, `SetEvent` with the queue and the id of the message | Key `"default"`, `SetEvent` with the volume and the path, and the volume in `VolumeKeys.PropertyName` |

  A native trigger cannot promise all that Orleans does, so the section separates the two:

  - **On each host**, an event can run its crumb more than once, also after a success. A time or a volume event promises no second try and no order. What a trigger of the host cannot do, such as a time zone for one event, is refused in the build or at the start, and never ignored.
  - **On Orleans**, only the failed crumbs of a message run again, and a slow or failed crumb delays no other occurrence and no other entity.

  The section also has what the code of Orleans does and nothing says: a crumb that is named twice for one message or entity runs once, each try has an execution id of its own, each delegate gets a dependency injection scope, the span `crumble.event` and the metric `crumble.events` with their tags, the format of the CRON expression, what `IsSingleAndSynchronized` promises, and the names `AddCrumble()`, `AddTimeEvents()`, `AddMessageEvents()` and `AddVolumeEvents()`, which have to be the same on each host, so that only package references change. An event registered by hand runs only on a host with a scheduler or polling of its own.
- **The contract of a call between crumbs:** the called crumb gets the key of the caller and a copy of its flags and properties as they are at the time of the call. What it changes does not come back. An input may be of a derived type, an output is of the same type and may be ignored.
- **The values of properties.** Today the rule is "what Orleans can serialize". The one for each host is narrower: a `string`, a `bool`, a number, a `Guid`, a `DateTime` and a `DateTimeOffset` arrive with their type on each host. Anything else works only where the host says so, and Orleans takes what it can serialize. Without this rule, a crumb that is right on 1.0 could lose a value on a host that sends the context as JSON.
- `[GenerateSerializer]` is described as a rule of the Orleans host.

Also `docs/Crumble/planning.md`, `concept.md` (its example creates an executor by hand to choose a key), `overview.md` in `docs/42for.net/crumble/`, which shows an `IMessageModel` that does not exist and a `DateTimeOffset` that the generator refuses, `docs/github/workflows.md`, `THIRD-PARTY-NOTICES.md` (the path of `MurmurHash3.cs`), and `CLAUDE.md` (the projects of Crumble, the rule for generators, the tests in the workflow). `source-generator-issue.md` says that it is kept as written, so it stays.

### 8. Commits

1. This plan.
2. `Abstractions`: the deleted projects, `MessageModel` with its surrogate and its exception in `CRUMB0007`, the event attributes.
3. `Runtime.Core`: the moved types, the lines of the generator with the context, `AddCrumbleCore()`, the read-only registry, `OpenTelemetry`, with the moved tests.
4. The events on the neutral context.
5. The generator: the shared source and the Orleans part. Its output changes only in the name of the file with `CrumbKeys`.
6. The second host and its tests.
7. The documentation and the workflow.
8. The review.

Each commit builds and passes the tests.

### 9. Verification

- All Crumble tests pass: 863 before the change, unit tests, tests on a cluster and on Azurite. The number changes only by the tests named in section 6.
- **The generated code of the Orleans host is compared before and after** for the crumbs of the Playground and of the test projects. Only the lines of section 5 may differ.
- The assemblies `42.Crumble.Abstractions`, `42.Crumble.Runtime.Core` and `42.Crumble.OpenTelemetry`, and the packages of the first two, have no reference to Orleans.
- The packages are packed. The generator package has one assembly, the targets file under its own name, and no dependency. A temporary project outside of the repository uses the packages, and passes only the packed targets file to the generator with the properties of Rider's code analysis.
- A temporary library on `netstandard2.0` creates a `MessageModel`, and an application on `net10.0` runs it.
- The Playground runs under Aspire with three silos, and all three events run their crumbs.
- No project has a warning that it did not have before.

## Not part of this change

- **A second host for users.** 424-203 and 424-204 write them. The host of the tests is no template: it has no retries, no store and no order of calls.
- **The event implementations for other hosts.** They stay Orleans packages. What of the queue and volume polling another host can share is decided when one needs it.
- **The form in which a host stores the context** that it sends in a job, and one call at a time for each key inside a process. Both belong to 424-203.
- **The matcher of path filters stays in the Orleans package.** Its rules are in the documentation of `[VolumeEvent]`.
- **The executors keep `IGrainFactory` in their constructor.** They are generated for a host, and applications get them from the container by their interface, which is neutral.

## Second opinion

The issue has no comment and no plan of CodeRabbit. Three agents criticised a draft of this plan against the code, one each for the generator, the runtime and a second host on paper. They tried the riskier parts out in copies of the code: the surrogate, the forward of `IsExternalInit`, the neutral context in the events, the linked source, and a generated Azure Function that the generators of the worker see. Taken from them: the fourth internal type, the derived context provider, the contract that native triggers can keep, the rule for property values, the shared `CRUMB0012`, and `OpenTelemetry`.
