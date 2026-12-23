# IFlowClient and the rule for grain keys

## Overview

This review covers [the plan](../2026-12-23%20Register%20IFlowClient%20with%20one%20rule%20for%20grain%20keys.md) for issue 424-193, delivered in three phases on one branch: the rule for grain keys with the registration, the start of a crumb, and the calls by a method name at compile time. `AddCrumble()` now registers `IFlowClient`. The flow client and the generated executors find a grain by the same method, so a crumb runs under the context key of its caller in both ways. `StartCrumbAsync` returns the id of the execution once a silo has the start, and a failure of the crumb is logged under that id. The calls that name a crumb by its method are replaced with calls by key at compile time, and a call that cannot be replaced fails the build. The plan holds except for one promise about an orderly stop, and the analyzer reports all wrong calls by a method name instead of the generator (sections 3 and 4). The generator project has 217 tests, the unit tests of the runtime 23 and the cluster tests 42, and all pass, on Windows and on Linux.

**To confirm by the owner:** the issue left two decisions open, and the plan made them. `StartCrumbAsync` returns the real execution id and does not report a failure to the caller, and the calls by a method name stay, without reflection.

**Breaking changes:** `StartCrumb` is `StartCrumbAsync` and returns a task. The calls by a method name need the source generator in the calling project and `using _42.Crumble;`. `ICrumbGrain` and `ICrumbGrain<TInput>` have a second method. `ICrumbExecutor.PrepareExecutionContext` has an optional parameter. `MethodInfoExtensions` and the `MurmurHash3` class of `Runtime.Core` are gone.

## What Was Done

### 1. One rule for the grain of a crumb

As planned.

- New `src/Crumble/Runtime.Orleans/src/CrumbGrainFactoryExtensions.cs`: `GetCrumbGrain<TGrain>` for the generated executors and an overload with a `Type` for the flow client. The key is `contextProvider?.ContextKey ?? "default"`. The ids that Orleans finds for a grain interface are remembered for each grain factory, so a second call needs no reflection.
- `CrumbFileEmitter` emits the call of this method in the executors.

### 2. The flow client by key

As planned.

- `IFlowClient` has only the calls by key, documented, with the missing `ExecuteCrumbAsync<TInput>(string, TInput)`.
- `OrleansFlowClient` takes the context provider and throws a `KeyNotFoundException` for an unknown key and an `InvalidCastException` for types that do not fit, both with the crumb key.
- `AddCrumble()` registers it as transient, by a factory.

### 3. Starting a crumb

As planned, except for one promise.

- `ICrumbGrain` and `ICrumbGrain<TInput>` have the one-way `StartCrumb`, new `ICrumbLauncherGrain` and `CrumbLauncherGrain` send it from inside a silo, and the generated grain runs both entries through one private `RunCrumb`.
- `PrepareExecutionContext` and `OrleansCrumbExecutionContext.FromRequestContext` take the id of the execution.
- **Deviation: an orderly stop does not always run what is queued.** The plan says that it does. The code review showed that this holds only while another silo stays to take the starts over: with one of two silos stopped, 10 of 10 and 150 of 150 queued starts ran, and with all silos stopped, 1 of 10 and 24 of 150. Orleans does not wait for them. Waiting for them in the silo was not added, because the shutdown timeout of the host would still limit it, and a durable start is out of scope. The comments of `IFlowClient` and the documents say what is true.
- **More than planned: every failure has the id.** The plan logs a crumb class that cannot be created. The review found the same gap for a tracer, a journal or a middleware that cannot be created and for services that cannot be disposed. `CrumbExecutor` now logs all of them with the execution id and the context key, through one method.

### 4. The delegate forms at compile time

In `src/Crumble/SourceGenerator.Orleans/src/Flow/`:

| File | Content |
|---|---|
| `FlowCallForm.cs` | The six forms of the call. The extension methods and the interceptors are written from it, so their signatures are the same |
| `FlowClientExtensions.cs` | Writes `FlowClientCrumbExtensions.g.cs` |
| `FlowCallReader.cs` | Finds the calls, the crumb each one names, and what does not fit |
| `FlowCallModel.cs`, `FlowCallCheck.cs` | The call as plain values for the cache, and the result of the check |
| `FlowInterceptorEmitter.cs` | Writes `FlowClientInterceptors.g.cs`, and reads the key from an interceptor |
| `FlowCallAnalyzer.cs` | Checks each call in the finished compilation, and reports the three rules |

- `CRUMB0013`, `CRUMB0014` and `CRUMB0015` are in `CrumbDiagnostics.cs`, and the targets file adds `_42.Crumble.Generated` to `InterceptorsNamespaces`.
- **Deviation: only the analyzer reports the three rules.** The plan gave `CRUMB0013` and `CRUMB0014` to the generator. This took three steps, and the last one is what is left:
  1. The generator does not see what other generators write, so a wrong call that uses such code was reported by nobody. The everyday case is a Blazor component with `@inject IFlowClient Flow` in the `.razor` file and the call in its code-behind.
  2. With both of them reporting, the generator refused right calls when another generator completes a type. And an error of a generator that cannot be configured ends the build before the compiler reports its own errors, so one wrong call hid all of those.
  3. Now the generator writes the call by key for every call that names a crumb, and reports nothing. The analyzer decides on the finished compilation.
- The analyzer also compares the key of the replacement with the key of the crumb. They differ when another generator turns a call to another overload, which ran the wrong crumb without a sign.
- An editor that runs generators only after a save, as Visual Studio does by default, keeps the replacements of the earlier text. Every call of the changed file then looked as if nothing had replaced it. The analyzer leaves these calls out while the compiler reports `CS9234` for the replacements, which also means that no build can pass in this state.
- **The price:** a build without analyzers reports none of the three rules. By default this is also so in the builds that Visual Studio starts for Start Debugging and Run Tests. A wrong call then throws when it runs. `architecture.md` says so.
- **Deviation: the three rules cannot be configured.** One line in `.editorconfig` that lowers the severity of all analyzers hid `CRUMB0015`.
- A local function with `[Crumb]` gives `CRUMB0013`, and a call with a dynamic argument in the static syntax `CRUMB0015`.
- Removed: `Runtime.Core/src/MethodInfoExtensions.cs`, `Runtime.Core/src/MurmurHash3.cs` and its mention in `THIRD-PARTY-NOTICES.md`.
- The Playground's `Orchestrator` gets `IFlowClient` in its constructor.

### 5. Tests

As planned, with these notes:

- `FlowCallTests` compiles and runs each accepted call against a client that writes down the calls by key, so a test sees which call really takes the place of the one by name.
- `CrumbKeyTests` has the keys written out. They were computed with a second implementation of the hash, outside the repository.
- `QueuedStartTests` runs on a cluster with a response timeout of 1.5 seconds.
- These changes made on purpose were each found by a test: the flow client under the crumb key again, an ordinary call instead of a one-way one, an analyzer that does not compare the keys, one that does not leave a misspelled crumb to the compiler, rules that can be configured, and failures outside of the tracer that are not logged. The review did the same with a cache shared by all factories and with properties lost in the launcher, which no test found reliably, and added a test for each.

Outside the repository, with the packed packages:

| Project | Result |
|---|---|
| A library of crumbs and an application with a silo, with its own `InterceptorsNamespaces` and warnings as errors | Builds without a warning. Calls by a method name of the library's crumb and of its own work, also from a crumb |
| Without the generator | Does not compile: `CS1503` |
| A call in a `.razor` file, with the severity of all analyzers lowered | `CRUMB0015` |
| Calls in the code-behind of a component with `@inject`: not a crumb, a wrong input, a right call | `CRUMB0013`, `CRUMB0014`, `CRUMB0015` |
| A right call in a code-behind with `[Inject]` | Builds |
| A lambda, a wrong input, a misspelled crumb in a cast, and an error in another file | `CRUMB0013`, `CRUMB0014`, `CS1061` and `CS0029`, each once |
| Wrong calls in a build that skips analyzers as Visual Studio does (`IsImplicitlyTriggeredBuild=true`) | Builds. The lambda throws a `NotSupportedException`, the wrong input an `InvalidCastException`, and a right call runs. With `OptimizeImplicitlyTriggeredBuild=false` the build reports both |

### 6. Documentation

As planned: `architecture.md` (new sections "Calls by a method name" and "Starting a crumb"), `concept.md`, `planning.md` and `docs/42for.net/crumble/crumbs.md`, and one line in `CLAUDE.md`. The open decision about the delegate overloads is gone from `planning.md`, and a new one asks whether starts should be durable.

### 7. Out of scope

Unchanged from the plan: the other reflection of 424-440, `IActionRegistry` (424-191), the clash of grain types across namespaces (424-450), a durable start and the spreading of starts.

## Code review

Agents reviewed the change in three rounds, and in each round others tried to refute every finding with a probe of their own.

| Round | Looked at | Findings that held |
|---|---|---|
| 1 | The runtime, the generator, and the whole against the plan | 12 of 12, all fixed |
| 2 | The fixes of round 1, and the documents | 7 of 7, all fixed: only the analyzer reports, the comparison of keys, and four texts |
| 3 | The move to the analyzer: right calls it refuses and wrong calls it misses | 3 of 4, all of them gaps in `architecture.md`, filled |

The finding that did not hold is older than this change: a `[Crumb]` method that another generator writes gets no grain, and nothing reports it. When it is an overload with the same number of parameters as a crumb of the source files, both have the same calculated key, and a call of it runs the other one.

## After the pull request

CodeRabbit reviewed the pull request and left three minor findings. All three held:

- **A failure of the tracer had no id in the log** when it happened at the end of a crumb or while the tracer was disposed. A test showed a third case: when the tracer fails while it logs a failure of the crumb, that failure was lost as well. `CrumbExecutor` now logs what the tracer does not get or fails to log. The context of the crumb also gets the exception before the tracer does, so the journal no longer records such a crumb as completed. A failure of the tracer itself can still be missing from the log when a middleware catches it.
- **`QueuedStartTests` could pass without a queue**, when both starts reached the crumb after the gate was open. The second start is now sent only when the first crumb runs.
- **`crumbs.md` and `concept.md` promised that a wrong call by a method name fails the build**, without saying that this needs analyzers.

The new workflow `.github/workflows/Crumble.AllTests.yml` runs the three test projects on a pull request or a push to `main` that touches Crumble or what it builds on. Its check is required on `main`, so it starts on every pull request and skips the tests when nothing of that changed. Until then no workflow ran them. They needed no change to pass on Linux.

## Not checked

- Rider's analysis engine (`jb inspectcode`), which is not installed here. The generator tests run the mode that the targets file selects for Rider, and the calls are replaced there.
- The editors by hand. For unsaved changes, the tests change a file without running the generator again.
- The Playground under Aspire. Its projects build.
- A library built with an earlier version of the generator. No version has been published.
