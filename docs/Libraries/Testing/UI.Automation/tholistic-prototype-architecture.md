# tHolistic prototype: architecture

This page describes how the prototype in the tag `archive/tholistic-prototype` is built: its projects, how a run flows from VSTest through the engine, how the plan is built, and how a test's parameters are resolved. Paths are relative to `src/tHolistic/`. Concept ids (`C01`…) refer to [tholistic-prototype-concepts.md](tholistic-prototype-concepts.md); defect and probe ids (`D01`…, `P01`…) refer to [tholistic-prototype-status.md](tholistic-prototype-status.md).

tHolistic does not run on TUnit, xUnit or NUnit. It has its own discovery, planning and execution engine, and it plugs into `dotnet test` and Visual Studio through a VSTest adapter.

## Projects

| Folder | Assembly | Role | References |
|---|---|---|---|
| `tHolistic.Abstractions/src` | `42.tHolistic.Abstractions` | What a test project codes against: `[Test]`, `[Step]`, `[Steps]`, `[Order]`, `[Synchronized]`, `[Label]`, `[FromContainer]`, `[FromModel]`, `[FromFixture]`, `IFixture`, `IFixture<T>`, `IAsyncLifetime` and the `Labels` constants | none |
| `tHolistic/src` | `42.tHolistic` | The engine: discovery, activation, fixtures, planning, execution, proxies and notifications | Abstractions; Castle.Core 5.1.1, MediatR 12.4.1, Newtonsoft.Json 13.0.3, QuikGraph 2.5.0 (with Graphviz and Serialization), Microsoft.Extensions.DependencyInjection.Abstractions |
| `tHolistic.Runner.VisualStudio/src` | `42.tHolistic.Runner.VisualStudio.TestAdapter`, package `42.tHolistic.Runner.VisualStudio` | The VSTest adapter (`VsTestRunner`) | the engine; Microsoft.TestPlatform.ObjectModel 17.12.0, Microsoft.Extensions.Hosting 8.0.0 |
| `tHolistic/test` | `tHolistic.Tests` (xUnit 2.6.1) | Engine tests and a comparison with xUnit theories; does not build from a clean clone (D22) | the engine |
| `tHolistic.Runner.VisualStudio/test` | `tHolistic.Runner.VisualStudio.Tests` (xUnit 2.6.1) | A debug entry point for the adapter with fakes of the VSTest handles, with no assertions | the runner |
| `tHolistic.Examples/src` | `42.tHolistic.Examples` | Example tests, models and fixtures; run by `dotnet test` through the adapter | the engine, the runner; Bogus, FluentAssertions, Microsoft.NET.Test.Sdk |

All projects target `net8.0`. The branch's `global.json` pins SDK 8.0.100 with `rollForward: latestMajor`, so `dotnet test` runs in VSTest mode.

```mermaid
flowchart LR
    Examples["tHolistic.Examples"] --> Runner["tHolistic.Runner.VisualStudio<br/>(VSTest adapter)"]
    Examples --> Core["tHolistic<br/>(engine)"]
    Runner --> Core
    Core --> Abstractions["tHolistic.Abstractions"]
    CoreTests["tHolistic.Tests"] --> Core
    RunnerTests["tHolistic.Runner.VisualStudio.Tests"] --> Runner
    Runner -.-> VsPackages["Microsoft.TestPlatform.ObjectModel<br/>Microsoft.Extensions.Hosting"]
    Core -.-> CorePackages["Castle.Core, MediatR, QuikGraph,<br/>Newtonsoft.Json"]
```

## Folders of the engine

| Folder | Contents |
|---|---|
| `Discovering/` | `TestDiscoverer`: finds class scenarios and method tests, reads the embedded JSON models, builds `TestCase`s with labels and traits |
| `Activating/` | `TypeActivator`: creates test classes and resolves parameters (C18); `TestRunScopeFactory`; the unused `ITestClassActivator` |
| `Fixtures/` | `FixtureStorage` and `FixturesProcessingService`: registers fixture classes by label and hands them out (C19, C20) |
| `Executing/` | `ExecutionContextBuilder` (the plan), `TestExecutor` (the run), `SynchronizationService` (keyed locks), `TestRunContext` (step scopes), `ResultAttachmentsService` and the plan's types `ExecutionContext`, `ExecutionStage`, `ExecutionBatch` |
| `Graphs/` | `FindCycles`, a depth-first search for cycles |
| `Extensions/` | `GetRootVertex`, `IsBefore`, `TryGetOrder` and helpers for test cases and types |
| `Proxying/` | `ProxyFactory`, `ClassStepsInterceptor`, `PropertyStorageInterceptor`, `NewtonsoftProxyJsonConverter` and the unused `NetProxyJsonConverter` |
| `Messaging/` | The MediatR notifications (C41) and `LogMessageLevel` |
| `Model/` | `TestCase`, `TestCaseProperty`, `TestRunOutcome`, the model descriptors and the unused `TestRunResult` and `TestRunResultMessage` |
| root | `TestCaseContext` (a test case with its type, method, attribute, batch and state), `TestCaseExecutionState`, `TestCasesMapper` |

## The VSTest entry points

`VsTestRunner` implements both `ITestDiscoverer` and `ITestExecutor` of VSTest. Each call builds a generic host with its own DI container and runs it until its hosted services finish.

| VSTest call | Test cases come from | Hosted services |
|---|---|---|
| `DiscoverTests(sources, …, sink)` | `TestDiscoverer`, sent to the VSTest sink | `VisualStudioTestDiscoverer` |
| `RunTests(sources, …)`, the usual `dotnet test` | A new discovery; the executor waits for it (`TestCasesProviderFromDiscoverer`) | `VisualStudioTestDiscoverer`, `VisualStudioTestExecutor` |
| `RunTests(tests, …)`, selected tests | VSTest's test cases, converted back without their model, labels and dependencies (D17) | `VisualStudioTestExecutor` |
| `Cancel()` | none | Publishes a log message and calls `StopAsync` without awaiting it |

Discovery skips every assembly that does not reference `42.tHolistic.Abstractions`.

## Discovery

```mermaid
sequenceDiagram
    participant VS as VSTest
    participant Runner as VsTestRunner
    participant VD as VisualStudioTestDiscoverer
    participant TD as TestDiscoverer
    participant Bus as MediatR
    participant Sink as Discovery sink
    VS->>Runner: DiscoverTests(sources, context, logger, sink)
    Runner->>VD: start the host and its hosted service
    loop every source that references 42.tHolistic.Abstractions
        VD->>TD: DiscoverTests(Assembly.LoadFile(source))
        loop every type
            TD->>TD: a class scenario, or its [Test] methods
            TD->>TD: read the JSON resource Namespace.Class
            TD->>Bus: TestCaseDiscoveredNotification, one per model
            Bus->>Sink: SendTestCase(ToVsTestCase())
        end
    end
    Runner-->>VS: the host stops
```

A type with `[Test]` on the class becomes a class scenario (C02). Any other type contributes its methods that carry `[Test]` (C01). Discovery builds a test case's id, display name, labels and traits as described in C04 and C23 to C26.

## Execution

```mermaid
sequenceDiagram
    participant VS as VSTest
    participant VE as VisualStudioTestExecutor
    participant TE as TestExecutor
    participant Plan as ExecutionContextBuilder
    participant Bus as MediatR
    participant FH as Framework handle
    VS->>VE: RunTests(sources), through VsTestRunner and its host
    VE->>TE: ExecuteTestCasesAsync(test cases)
    TE->>TE: sort by fully qualified name
    TE->>Plan: RegisterTestCase for each, then BuildAsync
    Plan-->>TE: stages of batches
    loop every stage, then every batch, then every test
        TE->>Bus: ReportTestRunStartedNotification
        TE->>TE: fixtures, activation, Synchronized, invocation
        TE->>Bus: ReportTestRunEndedNotification, Passed or Failed
    end
    Note over Bus,FH: no handler: RecordStart, RecordResult and RecordEnd are never called (D01)
    VE-->>VS: the host stops, with no results
```

Stages run one after another. In a Release build the batches of a stage run in parallel (`Task.Run`, `Task.WhenAll`). In a Debug build they run one after another (`TestExecutor.cs:34-43`). The tests of a batch always run one after another. A test runs in these steps:

1. Publish `ReportTestRunStartedNotification`.
2. Register the fixture classes of the test's assembly, when this is the first test of that assembly (`TestExecutor.cs:97`, `FixturesProcessingService`). The fixtures themselves are created when a parameter asks for one.
3. Activate the test class with its constructor parameters (`TypeActivator`). A class with steps becomes a proxy.
4. For a method test, resolve the method's parameters and invoke it, awaiting a `Task` or `ValueTask`. A method with `[Synchronized]` runs inside a `lock` of its key, and then once more (D06).
5. A class scenario is not invoked. It is marked Failed (D09).
6. Publish `ReportTestRunEndedNotification` with `Passed`, or `Failed` after an exception. The exception's message goes to a `LogNotification` (D14).

## Planning

`ExecutionContextBuilder` turns the sorted test cases into an `ExecutionContext`: a list of stages, each a list of batches, each a linked list of test cases.

```mermaid
flowchart TD
    A["Test cases, sorted by fully qualified name"] --> B["Dependency graph: an edge from a test to each dependency<br/>Parallelism graph: an edge for each NonParallelizableWith (D05)"]
    B --> W["Write the DOT graphs and non-parallelizable.json"]
    W --> C{"A cycle in the dependencies?"}
    C -->|yes| X["InvalidOperationException with the cycle"]
    C -->|no| D["Run-alone tests: one sequential batch, the first stage"]
    D --> E["Weakly connected components of the parallelism graph"]
    E --> F{"More than 3 tests?"}
    F -->|yes| G["A batch of its own"]
    F -->|no| H["Packed 8 components to a batch"]
    G --> I["PrepareBatch: shuffle, then pull dependencies in front (D02)"]
    H --> I
    I --> J["Batch dependency graph"]
    J --> K["Per component: from one root batch, walk to its dependencies,<br/>one stage earlier each time (D03, D04)"]
    K --> L["Stages of at most max(cores - 1, 2) batches"]
```

Each step in detail:

1. **Graphs.** `RegisterTestCase` adds each test to the dependency graph, with an edge to every test that a dependency name resolves to (C25). A run-alone test goes into a set of its own. Every other test goes into the parallelism graph, with an undirected edge to every test it excludes. QuikGraph's `UndirectedEdge` requires the source to sort before the target, so this step throws whenever the declaring test sorts after the test it excludes (D05).
2. **Artifacts and cycles.** `BuildAsync` writes `dependency-graph.dot`, `parallelism-graph.dot` and `non-parallelizable.json` when they are not empty (C37). Then it stops on a dependency cycle (C28).
3. **Run-alone batch.** The run-alone tests are shuffled into one batch with `IsNonParallelizable`, which forms the first stage. When a later batch depends on one of its tests, the run-alone batch also enters the batch graph of step 6, so it is placed a second time (D21).
4. **Batches.** Each weakly connected component of the parallelism graph with more than three tests becomes a batch. The smaller components are packed eight at a time into shared batches. Inside a batch the tests are shuffled with an unseeded `Random` (D18).
5. **Dependencies inside a batch.** `PrepareBatch` walks the dependency graph from each test of the batch:
   - A dependency that is not placed yet goes right before the test.
   - A dependency that is in another batch adds that batch to the batch's dependencies.
   - A dependency that is earlier in the same batch should stay where it is.

   Two defects break this step (D02). A dependency that is already marked `LineUp` is counted as being in another batch, even when that batch is this one, so the batch depends on itself. And `IsBefore` does not recognise the last node of the list, so a correctly placed dependency is moved after other tests that need it.
6. **Stages.** The batches and their dependencies form a batch graph. For each weakly connected component of it, the largest first, `GetRootVertex` follows the incoming edges from the component's first batch to a batch that nothing depends on. A breadth-first walk then places that root in the last stage and each dependency one stage before the batch that needs it. `GetAvailableStage` moves a batch to an earlier stage when a stage is full (`max(ProcessorCount − 1, 2)` batches), or when it holds a run-alone batch or an excluded batch. It adds a stage after a stage that holds one of the batch's dependencies.

   The walk starts from a single root and follows only the edges from a batch to its dependencies, so a second root of the same component is never placed (D03). It keeps no set of visited batches, so a batch reached by two paths is placed twice (D04). A batch that depends on itself makes `GetRootVertex` loop forever (D02).

## Activation

`TypeActivator.Activate` needs a type with exactly one public constructor. If the type has steps, either `[Steps]` on the class or `[Step]` on any method, the activator creates a Castle class proxy around a real instance (C09), and the constructor runs twice. Each parameter of the constructor, and of a test method, is resolved like this:

```mermaid
flowchart TD
    P["A parameter"] --> A{"Injection attribute?"}
    A -->|"two or more"| E["Error"]
    A -->|"FromContainer"| C1["The service, or the keyed service named ServiceName"]
    A -->|"FromModel"| M1["The model or its JQuery token<br/>an interface gets the whole model (D16)"]
    A -->|"FromFixture"| F1["The fixture of Label, or of the type among the test's labels"]
    A -->|"none"| V{"Value type or string?"}
    V -->|yes| M2["From the model"]
    V -->|no| S{"A registered service?"}
    S -->|yes| S1["The service, as a steps proxy if it has steps"]
    S -->|no| FX{"A fixture of the type?"}
    FX -->|yes| F2["The fixture, a new instance each time (D10)"]
    FX -->|no| I{"An interface?"}
    I -->|yes| M3["A model proxy filled from the model's JSON"]
    I -->|no| R["Activate the type, recursively"]
```

Services come from the host's root provider. The scope that the executor creates for each test is never used (D12). The container holds only the engine's own services: a test project has no way to register its own (D13).

## Proxies

| Proxy | Created for | Castle kind | Behaviour |
|---|---|---|---|
| Model proxy | An interface parameter filled from the model (C15) | Interface proxy without a target | `PropertyStorageInterceptor` keeps the properties in a dictionary; `NewtonsoftProxyJsonConverter` fills it from the JSON |
| Steps proxy | A class with `[Steps]` or a `[Step]` method (C09) | Class proxy with a target | `ClassStepsInterceptor` wraps every `[Step]` call in `ITestRunContext.StartStep`; virtual methods only |

`ProxyFactory.CreateStepsProxy(object)` resolves the proxy's constructor arguments from the container. A P2 TODO doubts that this is robust.

## Services of the execution host

The host of `RunTests(sources)` registers these services. All of them are singletons, except `ITestRunContext`. So the planner's graphs, the fixtures and the locks live once for each host, that is, once for each VSTest call.

| Service | Implementation |
|---|---|
| `ITestDiscoverer` | `TestDiscoverer` |
| `IVisualStudioTestDiscoverer`, a hosted service | `VisualStudioTestDiscoverer` |
| `ITestCasesProvider`, `ITestCasesRegister` | `TestCasesProviderFromDiscoverer` |
| `ITestExecutor` | `TestExecutor` |
| `IExecutionContextBuilder` | `ExecutionContextBuilder` |
| `ITestCasesMapper` | `TestCasesMapper` |
| `ITypeActivator` | `TypeActivator` |
| `IProxyFactory` | `ProxyFactory` |
| `IFixtureStorage`, `IFixtureProvider`, `Lazy<IFixtureProvider>` | `FixtureStorage` |
| `IFixturesProcessingService` | `FixturesProcessingService` |
| `ISynchronizationService` | `SynchronizationService` |
| `ITestRunScopeFactory` | `TestRunScopeFactory` |
| `ITestRunContextProvider`; `ITestRunContext` (scoped) | `TestRunContextProvider` |
| `IRunDirectoryProvider` | `VisualStudioRunDirectoryProvider` |
| `IResultAttachmentsService` | `ResultAttachmentsService` |
| `IFrameworkHandle`, `IMessageLogger`, `ITestExecutionRecorder` | The VSTest framework handle |
| `IRunContext`, `IDiscoveryContext` | The VSTest run context |
| MediatR handlers | `LogNotificationHandler` (`LogNotification`), `TestCaseNotificationForRunnerHandler` (`TestCaseDiscoveredNotification`) |
| Hosted service | `VisualStudioTestExecutor` |

`TestHostedService` and `TestCaseDiscoverySinkForExecution` exist, but they throw `NotImplementedException` and are not registered.

## What a run writes

| File | Written when |
|---|---|
| `<run directory>/attachments/runner/dependency-graph.dot` | Some test has a dependency |
| `<run directory>/attachments/runner/parallelism-graph.dot` | Some test excludes another |
| `<run directory>/attachments/runner/non-parallelizable.json` | Some test must run alone |

The run directory is VSTest's `TestRunDirectory`, or the current directory without one. Nothing else is written: no results file, no logs, no per-test artifacts.
