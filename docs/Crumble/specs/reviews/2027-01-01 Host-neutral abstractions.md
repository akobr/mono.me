# Host-neutral abstractions

## Overview

This review covers [the plan](../2027-01-01%20Separate%20host-neutral%20abstractions%20from%20the%20Orleans%20runtime.md) for issue 424-201. What a crumb needs, what each host shares and what only Orleans needs are in separate projects now. A class with crumbs and event attributes compiles without a reference to Orleans, and a second host in the tests runs such crumbs without it. [architecture.md](../../architecture.md#what-a-host-has-to-do) says what a host has to do.

**What is different for a user:** no package is published, so no application has to change. Compared with the code before:

- `MessageModel` is in `42.Crumble.Abstractions`, and is `sealed`. A crumb still takes it without a serializer of its own.
- The unused packages `42.Crumble.Events.{Time,Message,Volume}.Abstractions` do not exist any more.
- An event can be registered only before the host starts, on `EventRegistryOptions`.
- An application starts a crumb under a key or with properties of its own by `RunningCrumbContext.Enter`. An `ICrumbExecutionContextProvider` of the application should derive from `RunningCrumbExecutionContextProvider`, and in a silo from `OrleansCrumbExecutionContextProvider`, or it overrules that key.
- A delegate of an event that is registered by hand adds its properties to the running context. What it writes only into the `RequestContext` does not reach the crumb any more.
- A provider of the application in a silo that gives the key of the running context first, such as one that wraps the provider of Orleans, does not choose the key of an event any more. It is `"default"`.

## What Was Done

### 1. `Abstractions`

As planned: the three projects are deleted, `MessageModel` is in `Abstractions/src/Events/`, and the compiler types for `netstandard2.0` are in `CompilerTypes.cs`. `MessageEventAttribute` can be written only on a method. The attributes and `IFlowClient` have XML documentation.

### 2. `Runtime.Core`

As planned. The types of the executor, the running context and the injected volume clients moved with their history. New are `RunningCrumbExecutionContextProvider`, `AddCrumbleCore()`, `CrumbExecutionContext.DefaultContextKey` and `EventKeys.DefaultQueueKey`. `IEventRegistry` only reads.

### 3. `Runtime.Orleans`

As planned: `OrleansCrumbExecutionContext.FromGrain`, the derived provider, and the surrogate with its converter for `MessageModel`. `OpenTelemetry` references `Runtime.Core` only.

### 4. The events

As planned. The three implementations create a `CrumbExecutionContext`, name the event and enter the context before they call the delegate.

### 5. The source generator

As planned, with three differences:

- **The files of the Orleans part are directly in `SourceGenerator.Orleans/src`**, not in a folder `Orleans/`. There is nothing else in the project.
- **`CrumbHost.Check` gets the whole crumb**, not only its types, because the diagnostic has to point to the method.
- **The vendored `MurmurHash3` is internal**, because each generator has its own copy. The StyleCop rules that its style breaks are switched off in the file.

### 6. Tests

As planned: `Runtime.Core/test` with the moved tests, and the second host in `SourceGenerator.Shared/testhost` and `SourceGenerator.Shared/test`. Its generator has one class for the host and one for the generator. Two details are not in the plan:

- `Runtime.Core/test` also needs the package `Microsoft.Extensions.Logging`, which came with Orleans before.
- The second host runs each crumb by its key through one runner, which copies the context as the contract says.

### 7. Documentation

As planned. `architecture.md` has the new section "What a host has to do", with the parts of a host, the contract of a call and the contract of an event.

### 8. Verification

| What | Result |
|---|---|
| All Crumble tests: unit tests, tests on a cluster and on Azurite | All 893 pass on the development machine, on Windows. Before the change there were 863 |
| The tests of the second host, run 8 more times | No failure. With a context that is shared instead of copied, two of them fail, as they should |
| Generated code of the Orleans host, for the Playground and the test projects | Only the lines that create the context and the name of `CrumbKeys.g.cs` differ |
| Warnings of a full build of all Crumble projects | 28 different ones, 34 before. The six of `MurmurHash3` are gone, and none is new |
| Build of the whole solution, before the fixes of section 9 | No error |
| References of `42.Crumble.Abstractions`, `42.Crumble.Runtime.Core` and `42.Crumble.OpenTelemetry` | No assembly of Orleans, and no package of Orleans in the first two |
| The packages | The generator has one assembly, the targets file under its own name and no dependency. The one of the second host too, when it is packed |
| A temporary application outside of the repository, on the packages | Builds without a warning and runs on a local silo. A `MessageModel` from a library on `netstandard2.0` crosses a grain call, the provider of the application gives its key, and the context of `Enter` reaches the crumb |
| The Playground under Aspire with three silos | All three events run their crumbs. A failing message runs only the failed crumb again, and the journal has the right event of each run |

### 9. The code review

Four agents reviewed the change, each for one question: the runtime with the events, the generator, the public API against the issue and the plan, and the documents. Four others tried to refute the findings. They found nothing wrong in the behaviour of the code. There were 12 findings. All are real, and after the check all are of low severity. Three things were found by two agents each, so there were 10 to fix, and all are fixed:

| Finding | What changed |
|---|---|
| In a silo, a provider derived from `RunningCrumbExecutionContextProvider` gives a grain that is not a crumb a context without the flags, the properties and the volume of its caller. The documentation did not say so | `architecture.md` and the comment of the class say to derive from `OrleansCrumbExecutionContextProvider` there |
| A comment said that the provider gives a new context in an event. It gives the one of the event | The comment is right now. `architecture.md` also says where a delegate that is registered by hand adds its properties |
| The comment of the call filter said that each context writes its changes into the `RequestContext`. A neutral one does not, so the filter is its only way | The comment is right now |
| `architecture.md` said that only one line of the shared generated code depends on the host | There are three, and it names them |
| The contract of a call forgot `RunningCrumbContext.Enter` as a source of the key | Added |
| The contract did not say that the id of a run has to be a GUID of version 7. The journal finds a run by the day in its id, so a host with other ids could not look a run up | Added, also to the comments of `ICrumbExecutionContext.Id` and `ICrumbExecutor` |
| The tags of the span `crumble.event` were missing, and that the host writes the span of the context creation | Added |
| The parts of a host did not name the `Directory.Packages.props` that pins Roslyn for a new generator | Added |
| The comments of `[TimeEvent]` and `[VolumeEvent]` said that nothing tries a failed crumb again. The contract only does not promise it, and a native trigger can do it | They say what the contract says |
| The documentation said that the second host shows the least that a host needs, but it does not keep the whole contract of an event | The second host runs a crumb once for a message that two of its events name, and knows the default volume, with a test for each. The documentation says what it leaves out |

### 10. The review of the pull request

**CodeRabbit** had two minor comments on commit `b06f11a`, both with the same point: the two `HostNeutralityTests` read their output folder with `System.IO`, and `CLAUDE.md` asks for `IFileSystem`. Right, and nothing in these tests needs more than `IFileSystem` has, so they use it now. They still fail when an assembly of Orleans is in the folder.

**Grok** had four important findings and six nits on commit `3c30c6b`, and nothing that blocks. Each one was checked against the code, and by an experiment where reading was not enough. Three are fixed in the code or the tests, and three in the documents:

| Finding | What changed |
|---|---|
| A `RunningCrumbContext.Scope` that is empty or disposed twice takes the running context away | Right, and the next crumb then runs under `"default"`. Fixed in another way: `Scope` is a class that restores once, so there is no empty one. The proposed check, whether the entered context is still the running one, would add a mistake: after an inner scope that nobody disposed, the outer one would not restore any more |
| A test that looks only at file names misses a reference to Orleans | Right: a package with `PrivateAssets="all"` passed. A second test reads the references of the assemblies |
| The parallel build fails because the references to the generator have other global properties | Right, but `SetTargetFramework`, one of the two proposed remedies, is the cause. Five references had it, so a full build compiled the generator twice. Without it, it is once, and five full builds in a row had no error |
| Nothing at `ICrumbExecutionContextProvider` says that a provider of an application has to derive from the one of the host | The interface has XML documentation now. There is no new interface for the key only: `GetContextKey()` is that place, and another one can come later without a break |
| Events ignore the key of the provider of an application | Right only for a provider that gives the key of the running context first. This is now in the list of the overview and in the contract of an event. One that implements only the interface still chooses the key, as before. The key `"default"` itself stays, because the plan decided it for each host |
| `MessageModel` is `sealed`, and the pull request did not say so | Added there |

The other four need no change:

| Finding | Why not |
|---|---|
| `AddCrumbleCore()` before `AddCrumble()` leaves the neutral provider in place of the one of Orleans | True, but only the runtime of a host calls it, at the end of its own `AddCrumble()`, and its comment says so. It cannot be internal, because each host is another assembly |
| Orleans copies `MessageModel` only since it has a surrogate | Wrong. Orleans 10.4.2 copied the old record too. A measurement gave the same 32 bytes for both, and less time for the new one |
| `CRUMB0007` also warns about a type of a user that has a surrogate | Right, but it is the same on `main`. It is a warning, and can be switched off |
| The pattern `**\*.cs` of the shared props would take files of `bin` and `obj` | There is no project in that folder, so nothing writes them |

Two agents then checked the answers and the fixes. One tried to prove the rejected findings right, and could not. They found two mistakes in a new sentence about the key of an event, which are corrected.

### 11. What is left

- **The hosts for users:** 424-203 (TickerQ) and 424-204 (Azure Functions). Both were designed on paper by one of the agents and fit the public API as it is.
- **A host that stores its starts** has to change the comment of `IFlowClient.StartCrumbAsync`, which says that a start is kept in memory only. This is right for Orleans, and older than this change.
- **A test on the cluster failed once for one of the agents:** `ScheduleTests.What_was_missed_while_no_silo_ran_is_skipped` waited in vain for the reminder after the second start of the cluster. 18 more runs passed, and this change does not touch the code that it waited for. So it is probably a matter of time in the test.
