# tHolistic prototype: catalog of concepts

This catalog lists every concept and idea of the prototype in the tag `archive/tholistic-prototype` (commit `aa5196f3f`, the last of the deleted branch `feature/nHolistic`). It covers the code, the public API, the examples, the TODO notes, the local experiments and the changes at the repository root. Each entry says how the concept is expressed, how far it is implemented, and what evidence supports that status. [tholistic-prototype-fit.md](tholistic-prototype-fit.md) assesses what each concept is worth for the UI automation on `main`.

Conventions in this page:

- Paths are relative to `src/tHolistic/` unless they start at the repository root.
- Probe ids (`P01`…) and defect ids (`D01`…) refer to [tholistic-prototype-status.md](tholistic-prototype-status.md).
- `P1`, `P2` and `P3`, with one digit, are the priorities that the prototype's TODO notes use.

## Status legend

| Status | Meaning |
|---|---|
| **Works** | Implemented, and it behaves as intended |
| **Partial** | Implemented, with confirmed gaps |
| **Broken** | Implemented, but it fails in a probe |
| **Declared** | Part of the public API, but nothing reads it |
| **Idea** | Only a name, an example, a TODO note or a package reference |
| **Experiment** | Local code outside git |

The evidence follows the status in parentheses. It is a probe id, or *code* when the status comes from reading the code alone.

## Overview

| # | Concept | Status |
|---|---|---|
| **Test model** | | |
| C01 | Method test | **Works** (P16) |
| C02 | Class scenario: a class whose methods are the steps | **Partial**: discovered, never run (P12) |
| C03 | Step order by convention (`[Order]`, `_1Name`, `Name2`) | **Works** for discovery (P02) |
| C04 | Test identity: FQN and display name with the model's name | **Works** (P02) |
| C05 | External id and priority | **Declared** / trait only (P02) |
| C06 | Prerequisites | **Declared** (code) |
| C07 | Lifetimes of the test, the steps and a step | **Declared** (code) |
| **Steps** | | |
| C08 | Step methods `[Step]` and step libraries `[Steps]` | **Partial** (P14) |
| C09 | Step interception by a proxy | **Partial** (P14) |
| C10 | Run context and step scope | **Partial** (P14) |
| **Data models (scenario as data)** | | |
| C11 | JSON model embedded next to the test | **Works** (P02) |
| C12 | JSON shapes: one test case per model | **Works** (P02) |
| C13 | Model descriptors `$name`, `$labels`, `$priority`, `$dependencies` | **Partial**: only `$name` (P02) |
| C14 | JPath slices of the model as parameters | **Partial** (P16, code) |
| C15 | Interface model slices: each step sees its part of the model | **Works** (P16) |
| C16 | Living model: steps write their results into the model | **Idea** (P02) |
| C17 | Generated data (Bogus) inside steps | **Idea** (code) |
| **Injection and fixtures** | | |
| C18 | Injection sources and their resolution order | **Works** (P16), gaps D12, D13 |
| C19 | Fixtures (`IFixture`, `IFixture<T>`) | **Broken** (P10) |
| C20 | Fixtures shared by label | **Partial** (P10) |
| C21 | Async lifetime (`IAsyncLifetime`) | **Declared** (P10) |
| C22 | A service scope per test | **Broken** (P11) |
| **Classification** | | |
| C23 | Labels and the taxonomy of testing types | **Works** (P02) |
| C24 | Path labels from the namespace and the type | **Works** (P02) |
| C25 | Labels as selectors of tests | **Works** (P03), gap D25 |
| C26 | VSTest traits and properties | **Partial** (P02, P17) |
| **Relations between tests** | | |
| C27 | Dependencies | **Broken** (P03, P04, P06, P09, P21) |
| C28 | Cycle detection | **Works** (P08) |
| C29 | Run alone (`NonParallelizable`) | **Partial** (P07, P21) |
| C30 | Mutual exclusion (`NonParallelizableWith`) | **Broken** (P05) |
| C31 | Keyed lock (`[Synchronized]`) | **Broken** (P15) |
| **Planning and execution** | | |
| C32 | The execution plan: stages of batches | **Partial** (P03, P04) |
| C33 | Batches from the components of the parallelism graph | **Partial** (P06) |
| C34 | The parallelism limit | **Works** (code) |
| C35 | A deterministic input order | **Partial** (P20) |
| C36 | A random order inside batches | **Works**, unseeded (P20) |
| C37 | Plan artifacts (DOT graphs, JSON) | **Partial** (P20) |
| C38 | Execution of stages and batches | **Works** (P16), gap D26 |
| C39 | Outcomes and error reporting | **Partial** (P13) |
| C40 | Cancellation | **Partial** (code) |
| C53 | Retries (the `WaitingForRetry` state) | **Declared** (code) |
| **Infrastructure** | | |
| C41 | Notification bus (MediatR) | **Partial** (P18) |
| C42 | Run directory and attachments | **Works** (P03) |
| C43 | A generic host per runner call | **Works** (P18) |
| C44 | Proxy factory and JSON converters | **Works** (P16) |
| **Runner** | | |
| C45 | VSTest adapter | **Broken** (P18, P19) |
| C46 | Assembly filter | **Works** (P18) |
| C47 | Round trip of a test case through VSTest | **Broken** (P17) |
| C48 | NuGet package of the runner | **Idea** (code) |
| **Experiments and repository wiring** | | |
| C49 | Step detection through a task scheduler | **Experiment** (P01) |
| C50 | Metalama | **Idea** (code) |
| C51 | Remote test environments | **Idea** (code) |
| C52 | Repository wiring | **Works** (P01) |

## Test model

### C01 Method test

**Status:** Works (P16) · **API:** `[Test]` on a method · **Code:** `tHolistic/src/Discovering/TestDiscoverer.cs`, `tHolistic/src/Executing/TestExecutor.cs`

`[Test]` makes a method a test case. Discovery finds both public and non-public methods. The method may return `void`, `Task` or `ValueTask`. A test passes when it returns, or when its task completes, without an exception. Its class needs exactly one public constructor, and the engine creates a new instance for each test case. Parameters are resolved like constructor parameters (C18). A parameter that comes from the model makes the test data-driven: it gets one test case per model (C12).

### C02 Class scenario

**Status:** Partial: discovered, never run (P12, D09) · **API:** `[Test]` on a class · **Code:** `TestDiscoverer.cs`, `TestExecutor.cs:130-134`

With `[Test]` on a class, the class itself is the scenario. Its public declared methods are the steps, in the order of C03. The constructor receives the model, the fixtures and the services. The scenario gets one test case per model in the class's JSON, displayed as `Models[0] (3 steps)`. Without JSON it gets one case, displayed as `ExampleClassTest [3 steps]`.

Execution is missing: the executor marks every class scenario Failed (TODO P2 at `TestExecutor.cs:132`). A P1 TODO at `TestDiscoverer.cs:26` wants class scenarios and `[Order]` moved to a separate library, off by default, so the style was meant to become opt-in.

### C03 Step order by convention

**Status:** Works for discovery (P02) · **API:** `[Order(n)]`, a leading `_N` in the name, trailing digits · **Code:** `tHolistic/src/Extensions/MethodInfoExtensions.cs`, a copy in `tHolistic.Runner.VisualStudio/src/Extensions/MethodInfoExtensions.cs`

The order of a class scenario's steps is decided by these rules, in turn:

1. `[Order(n)]`.
2. A leading `_N` in the name, such as `_1Fill`.
3. Trailing digits, such as `Send_2` or `Validate3`.
4. The name.

`ExampleClassTest` uses both naming styles: `_1Fill`, `Send_2` and `Validate3`. Its first step is `_1Fill`, which also becomes part of the test's id. Only class scenarios use this order, and they never run. `OrderAttribute.cs` carries a P1 TODO: "move out of core".

### C04 Test identity

**Status:** Works (P02) · **Code:** `TestDiscoverer.cs:60-99`, `TestDiscoverer.cs:250-330`, `tHolistic/src/Model/TestCase.cs`

| Kind | Fully qualified name (the id) | Display name |
|---|---|---|
| Method test without a model | `{Type}.{Method}` | `Test4` |
| Method test with a model | `{Type}.{Method}(model: {name})` | `Test1(model: Second)` |
| Class scenario with a model | `{Type}.{FirstStep}(model: {name})` | `Models[0] (3 steps)` |
| Class scenario without a model | `{Type}.{FirstStep}` | `ExampleClassTest [3 steps]` |

A model's name is its `$name`. Without one it is `Model` for a single model, or `Models[i]` for an item of an array. Test cases are equal when their fully qualified names are. So the id of a data-driven case is stable as long as its `$name` stays. A name taken from the position in an array changes when the items are reordered.

### C05 External id and priority

**Status:** Declared (ExternalId) / trait only (Priority) (P02) · **API:** `[Test(ExternalId = "42.2057", Priority = 100)]`

`ExternalId` was meant to link a test to a case in a test management system. Nothing reads it. A non-zero `Priority` becomes the VSTest trait `Priority=100`, but it does not affect the order. The model descriptor `$priority` is ignored (C13).

### C06 Prerequisites

**Status:** Declared (code) · **API:** `[Test(Prerequisites = new[] { typeof(...) })]`

This is a list of types that a test needs before it can run. Nothing reads it. The name suggests readiness checks or setup types that run before the test.

### C07 Lifetimes of the test, the steps and a step

**Status:** Declared (code) · **API:** `[Test(TestLifetime = typeof(...), StepsLifetime = typeof(...))]`, `[Steps(StepLifetime = typeof(...))]`, `[Step(Lifetime = typeof(...))]`

These four attributes take types that would wrap a test, its steps, or a single step, for example for setup, teardown or evidence per step. Nothing reads them.

## Steps

### C08 Step methods and step libraries

**Status:** Partial (P14) · **API:** `[Step]` on a method, `[Steps]` on a class · **Code:** `tHolistic.Abstractions/src/Attributes/StepAttribute.cs`, `StepsAttribute.cs`, the examples

A step is a method marked `[Step]`. The examples show two styles:

- **A step library.** `ExampleTestSteps` is marked `[Steps]` and injected into the test class's constructor. Its async steps each take only the slice of the model they need (C15), so several tests can share them.
- **Steps inside the test class.** `ExampleOfMethodTests` has private `[Step]` methods that the test calls, also through helper methods.

`StepsAttribute.cs` has a P1 TODO about whether `[Steps]` is needed, or `[Step]` on methods is enough.

### C09 Step interception

**Status:** Partial (P14, D15) · **Code:** `tHolistic/src/Proxying/ClassStepsInterceptor.cs`, `ProxyFactory.cs`, `tHolistic/src/Activating/TypeActivator.cs`

A class marked `[Steps]`, or with any `[Step]` method, is created as a Castle DynamicProxy class proxy around a real instance. The interceptor wraps every call of a `[Step]` method in a step scope (C10). The probe found these limits:

- Only virtual methods are intercepted. None of the example steps is virtual, so none of them is ever intercepted.
- A step that calls another step through `this` bypasses the proxy.
- The scope of an async step ends when the method returns its task, not when the task completes.
- The class is constructed twice: once for the proxy and once for its target.
- Steps of the test class itself are never intercepted, because the test class is not a proxy.

### C10 Run context and step scope

**Status:** Partial (P14) · **API:** `ITestRunContext.StartStep(string, StepAttribute)` · **Code:** `tHolistic/src/Executing/TestRunContext.cs`, `TestRunContextProvider.cs`

`StartStep` returns an `IDisposable` that ends the step. The default context only writes `Debug.WriteLine` lines when a step starts and ends. It records no step results, durations or attachments, and it reports nothing. A test can inject the context with `[FromContainer] ITestRunContext`.

## Data models (scenario as data)

### C11 JSON model embedded next to the test

**Status:** Works (P02) · **Code:** `TestDiscoverer.cs:62`, `tHolistic.Examples/src/tHolistic.Examples.csproj`

A test class's models live in a JSON file named after the class. The project embeds the file with `<DependentUpon>`:

```xml
<EmbeddedResource Include="ExampleOfMethodTests.json">
  <DependentUpon>ExampleOfMethodTests.cs</DependentUpon>
</EmbeddedResource>
```

`DependentUpon` gives the resource the manifest name `{Namespace}.{Class}`, which discovery looks up. This works even when the class's namespace differs from the project's root namespace, as `_42.nHolistic.Examples` does. Because the data sits next to the code as a reviewable file, a new case can be added by changing data alone.

### C12 JSON shapes: one test case per model

**Status:** Works (P02) · **Code:** `TestDiscoverer.cs:110-245`

| Shape | Meaning |
|---|---|
| Root object keyed by method name, `{ "Test1": [...], "Test2": {...} }` | The models of each method test |
| The root itself, when the class has a single test method | Its model or models |
| An array | One test case per item |
| An object | One test case |
| A value, such as `"First test"` | One test case whose model is the value |
| A class scenario's root: an object or an array | One case per model |

A method that needs a model and has none is not discovered, and discovery logs an error. That is what happens to `DepositToNewAccount.Test` (P02).

### C13 Model descriptors

**Status:** Partial: only `$name` (P02) · **Code:** `tHolistic/src/Model/IModelDescriptor.cs`, `ModelDescriptor.cs`

Keys starting with `$` describe the test case rather than the data:

| Key | Intended meaning | State |
|---|---|---|
| `$name` | Name of the case in its id and display name | Used |
| `$labels` | Extra labels of the case | Ignored |
| `$priority` | Priority of the case | Ignored |
| `$dependencies` | Dependencies of the case | Ignored |

`Test2` in `ExampleOfMethodTests.json` sets `$labels` and `$priority`, and its test case has neither. The idea is that a model, not only the code, can carry a case's metadata.

### C14 JPath slices of the model

**Status:** Partial (P16, D16) · **API:** `[FromModel(JQuery = "$.Number")] int number` · **Code:** `TypeActivator.cs`

`JQuery` is a JSONPath, evaluated with Newtonsoft's `SelectToken`. It hands one part of the model to a parameter. It works for values and strings: `Test2` receives `10`. For a parameter of an interface type, the path is ignored and the whole model is used (`TypeActivator.cs:211`).

### C15 Interface model slices

**Status:** Works (P16) · **Code:** `tHolistic/src/Proxying/PropertyStorageInterceptor.cs`, `NewtonsoftProxyJsonConverter.cs`, the examples' `IExampleModel`

A scenario's model is an interface that combines one interface per step:

```csharp
public interface IExampleModel : IExampleFirstStepModel, IExampleSecondStepModel { }

[Step] public Task FirstStep(IExampleFirstStepModel model) { ... }   // reads Text
[Step] public Task SecondStep(IExampleSecondStepModel model) { ... } // reads Number
```

The engine creates an interface proxy without a target, which stores the properties in a property bag, and fills it from the JSON. The test passes the same object to every step, and each step sees only its slice. Each step's data contract is explicit and checked by the compiler, and one JSON model drives the whole scenario.

### C16 Living model

**Status:** Idea (P02) · **Code:** `tHolistic.Examples/src/DepositToNewAccount.cs`

Steps write what they produce back into the model, so later steps can use it. In the example:

- `CreateUser` reads `UserName`.
- `CreateAccount` sets `AccountNumber`.
- `DepositMoney` sets `DepositAmount`.

At the end, the model is a full record of the scenario. The interface slices support this, because their properties have setters. The example itself cannot run: it declares its models as a static C# field, `Models`, and discovery only reads JSON.

### C17 Generated data inside steps

**Status:** Idea (code) · **Code:** `DepositToNewAccount.cs`

The example creates account numbers and amounts with Bogus (`Faker`), without a seed. The runner offers no seeding or logging of the data.

## Injection and fixtures

### C18 Injection sources and their resolution order

**Status:** Works (P16), gaps D12, D13 · **API:** `[FromContainer(ServiceName, ServiceType)]`, `[FromModel(JQuery)]`, `[FromFixture(Label)]` · **Code:** `TypeActivator.cs`

Constructor parameters and test method parameters follow the same rules. A parameter may carry one injection attribute; two are an error. Without an attribute, the activator tries these sources in turn:

1. A value type or a string comes from the model.
2. A service from the container. A service with steps is wrapped in a steps proxy.
3. A fixture of that type.
4. An interface becomes a model proxy (C15).
5. Anything else is activated recursively, with the same rules.

`[FromContainer]` resolves a required service, or a keyed service when `ServiceName` is set. A test project has no way to register its own services: `Test5` and `Test7` fail because `IExampleService` is not registered (D13).

### C19 Fixtures

**Status:** Broken (P10, D10, D11) · **API:** `IFixture`, `IFixture<T>`, `[Label]` · **Code:** `tHolistic/src/Fixtures/FixtureStorage.cs`, `FixturesProcessingService.cs`

A class that implements `IFixture` or `IFixture<T>` is a fixture. When the first test of an assembly runs, the engine registers every non-abstract fixture class of that assembly. A fixture's key is its `[Label]`, or its full name without one. It is injected as `T`, or as the class itself. It is created when a parameter asks for it, through `[FromFixture]` or by its type (C18).

A fixture is meant to be one shared instance. It is not: every request creates a new instance (D10), and `InitializeAsync` and `DisposeAsync` are never called (D11).

### C20 Fixtures shared by label

**Status:** Partial (P10) · **Code:** `FixtureStorage.cs`

A label links a fixture to its tests. Path labels (C24) contain the namespace prefixes and, for method tests, the class's full name, so the label decides the scope of a fixture:

| Fixture label | Shared by |
|---|---|
| A custom label, `[Label("CustomFixture")]` | Every test with that label (`Test6`, `Test7`) |
| A namespace, `[Label("MyApp.Billing")]` | Every test in that namespace and below |
| A class's full name | The method tests of that class, like xUnit's `IClassFixture` |

Finding a fixture by label works. Sharing it does not (C19). `TryGetFixtureForTestCase`, which looks up a fixture by a test's id, has a P1 TODO: "this needs to die".

### C21 Async lifetime

**Status:** Declared (P10) · **API:** `IAsyncLifetime` (`InitializeAsync`, `DisposeAsync`)

This is the xUnit pattern for fixtures and test classes. Nothing calls it. `ExampleLabelFixture` throws `NotImplementedException` from both methods, yet `Test6`, which uses it, passes.

### C22 A service scope per test

**Status:** Broken (P11, D12) · **Code:** `TestExecutor.cs:89`, `TypeActivator.cs`

The executor creates a DI scope for each test, but the activator resolves from the root provider. A scoped service is therefore one instance shared by all tests.

## Classification

### C23 Labels and the taxonomy of testing types

**Status:** Works (P02) · **API:** `[Test(Labels = [...])]`, `[Label]` on a fixture, `Labels` constants · **Code:** `tHolistic.Abstractions/src/Labels.cs`

A test carries free-form labels. `Labels` defines 28 constants that name testing types: Unit, Integration, Manual, Automation, EndToEnd, Validation, Functional, Systematic, Acceptance, Holistic, Comprehensive, Regression, Performance, Security, Recovery, Accessibility, Usability, Compatibility, Load, Stress, Smoke, Sanity, System, Volume, Scalability, Reliability, Resilience and Continuity.

The list shows the holistic intent: one model and one runner for every kind of test.

### C24 Path labels

**Status:** Works (P02), gap D25 · **Code:** `TestDiscoverer.cs:298-316`

Every test also gets labels from its location:

- the segments of the path (`_42`, `nHolistic`, `Examples`, `ExampleOfMethodTests`);
- every dot prefix of the path (`_42.nHolistic.Examples.ExampleOfMethodTests`, `_42.nHolistic.Examples`, `_42.nHolistic`, `_42`).

A method test's path is its type's full name. A class scenario's path is its namespace. With these labels, an area of the code is a selector.

### C25 Labels as selectors

**Status:** Works (P03), gap D25 · **Code:** `tHolistic/src/TestCasesMapper.cs`

Dependencies (C27) and exclusions (C30) name either a label or a test's fully qualified name. The mapper resolves both to a set of tests, so `Dependencies = ["MyApp.Billing"]` means every test in that namespace. A name that matches no test is silently ignored. The lookup is case-sensitive, while a test's own labels are case-insensitive.

### C26 VSTest traits and properties

**Status:** Partial (P02, P17) · **Code:** `TestDiscoverer.cs:250-330`, `tHolistic.Runner.VisualStudio/src/Extensions/TestCaseExtensions.cs`

Labels become `Label=…` traits, and `_42` appears twice. A non-zero priority becomes the `Priority` trait. The type, the method and the model (as JSON) become properties named `42.tHolistic.<Name>` on the VSTest test case. The conversion back drops the model, the labels and the dependencies (C47).

## Relations between tests

### C27 Dependencies

**Status:** Broken (P03, P04, P06, P09, P21) · **API:** `[Test(Dependencies = ["label or FQN", ...])]` · **Code:** `tHolistic/src/Executing/ExecutionContextBuilder.cs`

A test runs after the tests it depends on: earlier in the same batch, or in an earlier stage (C32). The probes found five failures:

| Case | What happens | Defect |
|---|---|---|
| Two batches depend on one batch | The second dependent batch never runs, without any error | D03 |
| A diamond of batches | The shared batch runs twice | D04 |
| A test and its dependency share a batch | The plan hangs, or the dependency runs after the test | D02 |
| A test depends on a run-alone test | The run-alone test runs twice | D21 |
| The dependency fails | The dependent test still runs, and it passes | D08 |

A test and its dependency in the same class usually share a batch (C33). So the most natural use of the feature is the one that breaks.

### C28 Cycle detection

**Status:** Works (P08) · **Code:** `tHolistic/src/Graphs/AdjacencyGraphExtensions.cs`, `ExecutionContextBuilder.cs:80-95`

A depth-first search finds cycles in the dependency graph before planning. The run stops with a readable message: `Cycle(s) detected in the test case dependencies: Harness.Cycle.Loop.A -> Harness.Cycle.Loop.B`.

### C29 Run alone

**Status:** Partial (P07, P21, D21) · **API:** `[Test(NonParallelizable = true)]` · **Code:** `ExecutionContextBuilder.cs:105-121`

All tests that must run alone form one sequential batch in the first stage, before every other test. Their dependencies are pulled into that batch too. A P2 TODO notes that those dependencies could run earlier, in parallel. When another test depends on a run-alone test, the run-alone batch is placed a second time, in a later stage, and its tests run twice.

### C30 Mutual exclusion

**Status:** Broken (P05, D05) · **API:** `[Test(NonParallelizableWith = ["label or FQN", ...])]` · **Code:** `ExecutionContextBuilder.cs:38-48`

A test names the tests that must not run at the same time as it, typically by a shared label. Exclusions form an undirected parallelism graph, and every connected component of it becomes a sequential batch (C33). The plan crashes with `ArgumentException` as soon as the declaring test's name sorts after the excluded test's. A symmetric declaration always does that, so the feature cannot be used as intended.

### C31 Keyed lock

**Status:** Broken (P15, D06, D07) · **API:** `[Synchronized("key")]` on a method · **Code:** `TestExecutor.cs:103-128`, `SynchronizationService.cs`

Tests with the same key must not run at the same time, whichever batch they are in. The executor takes a `lock` per key, but:

- it runs the test once inside the lock and then once more after it;
- the lock objects are held by weak references, so two tests can get different objects;
- the test's task is awaited with `.Result` inside the lock.

A P1 TODO wants a `SemaphoreSlim`, or a named `Semaphore` across processes.

## Planning and execution

### C32 The execution plan

**Status:** Partial (P03, P04) · **Code:** `ExecutionContextBuilder.cs`, `ExecutionContext.cs`, `ExecutionStage.cs`, `ExecutionBatch.cs`

The whole run is planned before the first test starts:

- **Stages** run one after another.
- **Batches** within a stage run in parallel.
- **Tests** within a batch run one after another.

Every batch knows the batches it depends on, and stages are assigned so that a batch comes after them. The planning is described in [tholistic-prototype-architecture.md](tholistic-prototype-architecture.md#planning).

### C33 Batches from the components of the parallelism graph

**Status:** Partial (P06) · **Code:** `ExecutionContextBuilder.cs:126-165`, `ExecutionContextBuilder.cs:227-315`

1. Tests that exclude each other (C30) are connected. Each weakly connected component of more than three tests becomes a batch of its own.
2. The smaller components are packed eight at a time into shared batches, so independent tests usually run in batches of eight.
3. While a batch is filled, the dependencies of its tests are placed before them in the batch. A dependency that is already in another batch becomes a dependency of the whole batch.

That last step goes wrong when a dependency shares the batch (D02).

### C34 The parallelism limit

**Status:** Works (code) · **Code:** `ExecutionContextBuilder.cs:123-124`

A stage holds at most `max(ProcessorCount − 1, 2)` batches. A P1 TODO wants the limit configurable.

### C35 A deterministic input order

**Status:** Partial (P20) · **Code:** `TestExecutor.cs:51-52`

The executor sorts the test cases by fully qualified name before planning, "to make dependency tree and other relations deterministic and idempotent". The batches are then shuffled (C36), so the run order is not deterministic.

### C36 A random order inside batches

**Status:** Works, unseeded (P20, D18) · **Code:** `ExecutionContextBuilder.cs:97`, `108`, `142`, `157`

The tests of every batch are shuffled with `new Random()`, probably to expose hidden coupling between tests. No seed is set or logged, so a failing order cannot be replayed.

### C37 Plan artifacts

**Status:** Partial (P20, D19) · **Code:** `ExecutionContextBuilder.cs:51-78`, `317-329`

Before the run, the builder writes up to three files under `<run directory>/attachments/runner/`:

- `dependency-graph.dot` and `parallelism-graph.dot`, in Graphviz DOT through QuikGraph.Graphviz;
- `non-parallelizable.json`, the ids of the tests that run alone.

It announces them with `ReportAttachmentsNotification`. The DOT files have only numeric vertex ids (`8 -> 0;`), and the runner never attaches them to the VSTest run. The idea is a plan you can review before you trust its results.

### C38 Execution of stages and batches

**Status:** Works (P16), gap D26 · **Code:** `TestExecutor.cs`

Stages run one after another. In a Release build, the batches of a stage run in parallel with `Task.Run` and `Task.WhenAll`. In a Debug build they run one after another (`#if DEBUG`). After every stage, the keyed locks are cleaned up. Each test goes through these steps:

1. The started notification.
2. Registering the fixture classes of the assembly, on its first test.
3. Activating the class.
4. Handling `[Synchronized]`.
5. Invoking the method.
6. The ended notification with the outcome.

### C39 Outcomes and error reporting

**Status:** Partial (P13, D14) · **Code:** `TestExecutor.cs:136-181`, `tHolistic/src/Model/TestRunOutcome.cs`, `TestRunResult.cs`

`TestRunOutcome` has `None`, `Passed`, `Failed`, `Skipped` and `NotFound`, but the executor sets only `Passed` and `Failed`. An exception's message goes to an error log notification, not into the result (P1 TODO at `TestExecutor.cs:142`). A synchronous exception arrives wrapped, so the log says only "Exception has been thrown by the target of an invocation." `TestRunResult` (duration, messages) and `ReportTestResultNotification` exist but are never used.

### C40 Cancellation

**Status:** Partial (code) · **Code:** `TestExecutor.cs:166`, `tHolistic.Runner.VisualStudio/src/VsTestRunner.cs:230-247`

A cancellation token is passed to the executor, which checks it only after a test method returns. `VsTestRunner.Cancel` publishes a log message and calls `StopAsync` on the host, and awaits neither.

### C53 Retries

**Status:** Declared (code) · **Code:** `tHolistic/src/TestCaseExecutionState.cs`, `TestCaseContext.cs`

A test case moves through the states `None`, `LineUp`, `Executing` and `Done`. A fifth state, `WaitingForRetry`, is never set, and `TestCaseContext.StageIndex` is never written. Both point at a planned retry of failed tests within the plan.

## Infrastructure

### C41 Notification bus

**Status:** Partial (P18, D01) · **Code:** `tHolistic/src/Messaging/`, `tHolistic.Runner.VisualStudio/src/Messaging/`

MediatR 12.4.1 notifications decouple the engine from the runner that hosts it:

| Notification | Published by | Handled by the VSTest runner |
|---|---|---|
| `TestCaseDiscoveredNotification` | Discovery | Yes, sent to the VSTest sink |
| `LogNotification` | Everything | Yes, sent to the VSTest logger |
| `ReportTestRunStartedNotification` | Executor | No |
| `ReportTestRunEndedNotification` | Executor | No |
| `ReportAttachmentsNotification` | Plan builder | No |
| `ReportTestResultNotification` | Nobody | No |

### C42 Run directory and attachments

**Status:** Works (P03) · **Code:** `tHolistic/src/Executing/ResultAttachmentsService.cs`, `tHolistic.Runner.VisualStudio/src/VisualStudioRunDirectoryProvider.cs`

`IRunDirectoryProvider` gives the run's folder: VSTest's `TestRunDirectory`, or the current directory. `IResultAttachmentsService` writes files and JSON (System.Text.Json) under its `attachments/` subfolder.

### C43 A generic host per runner call

**Status:** Works (P18) · **Code:** `VsTestRunner.cs`

Each VSTest entry point builds a `Microsoft.Extensions.Hosting` host with its own DI container. Discovery and execution are hosted services.

### C44 Proxy factory and JSON converters

**Status:** Works (P16) · **Code:** `tHolistic/src/Proxying/`

Castle DynamicProxy 5.1.1 creates the interface models (without a target, backed by a property bag) and the step classes (a class proxy around a target). `NewtonsoftProxyJsonConverter` fills interface models from JSON. `NetProxyJsonConverter`, a System.Text.Json converter, is never used.

## Runner

### C45 VSTest adapter

**Status:** Broken (P18, P19, D01) · **Code:** `tHolistic.Runner.VisualStudio/src/VsTestRunner.cs`, `Constants.cs`

`VsTestRunner` implements VSTest's `ITestDiscoverer` and `ITestExecutor`, so that `dotnet test` in VSTest mode and Visual Studio's Test Explorer can run tHolistic tests. Discovery works, and execution runs every test. But no result is ever recorded: `dotnet test` ends with "No test is available" and fails. The executor URI is copied from xUnit (`executor://xunit/VsTestRunner/net/`, D20).

### C46 Assembly filter

**Status:** Works (P18) · **Code:** `tHolistic.Runner.VisualStudio/src/VisualStudioTestDiscoverer.cs`, `Extensions/AssemblyExtensions.cs`

Discovery skips every assembly that does not reference `42.tHolistic.Abstractions`. It loads the rest with `Assembly.LoadFile`.

### C47 Round trip of a test case

**Status:** Broken (P17, D17) · **Code:** `tHolistic.Runner.VisualStudio/src/Extensions/VsTestCaseExtensions.cs`

When VSTest runs selected tests, for example from Test Explorer or with a filter, it hands back its own test cases. The conversion to tHolistic test cases keeps the ids and drops the model, the labels and the dependencies.

### C48 NuGet package of the runner

**Status:** Idea (code) · **Code:** `tHolistic.Runner.VisualStudio/src/tHolistic.Runner.VisualStudio.csproj`

The runner is packable as `42.tHolistic.Runner.VisualStudio`. Its assembly is named `42.tHolistic.Runner.VisualStudio.TestAdapter`, which follows VSTest's `*.TestAdapter.dll` naming for adapters. The branch's `Directory.Build.props` packs `docs/tHolistic/tHolistic.Runner.VisualStudio/package-readme.md` as the package's readme when that file exists. It does not exist.

## Experiments and repository wiring

### C49 Step detection through a task scheduler

**Status:** Experiment (P01, D22) · **Code:** `tHolistic/src/Backup/` (ignored by `.gitignore`, `Backup*/`)

`StepTaskScheduler`, `StepTaskFactory` and `StepSynchronizationContext`, dated 2024-12-28, tried to find out which `[Step]` method a running task belongs to. They read the private `m_action` field of the task, which would detect steps without proxies. The tests in `tHolistic/test` (`BasicStepsExample`, `ExecutionTests`) use these types, so the test project does not build from a clean clone.

### C50 Metalama

**Status:** Idea (code) · **Code:** repository root `Directory.Packages.props`

`Metalama.Framework` and `Metalama.Framework.Redist` 2024.2.30 are pinned, but no project references them. They were probably meant to weave `[Step]` scopes at compile time, instead of using runtime proxies; that is an inference from the rest of the design. Metalama's core became open source under MIT with version 2025.1 ([PostSharp](https://postsharp.net/blog/metalama-open-source), [Metalama 2025.1](https://blog.postsharp.net/metalama-2025-1), [open-source pricing](https://postsharp.net/metalama/pricing/open-source)). The pinned 2024.2 predates that.

### C51 Remote test environments

**Status:** Idea (code) · **Code:** repository root `testEnvironments.json`

This is Visual Studio's template for remote testing, which runs tests in a container, WSL or over SSH. Every entry is commented out.

### C52 Repository wiring

**Status:** Works (P01) · **Code:** repository root

| File | Change |
|---|---|
| `42.mono.sln` | A solution folder `tHolistic` and six projects: the abstractions, the core with its tests, the runner with its tests, and the examples |
| `42.mono.sln.DotSettings` | ReSharper naming rules and the dictionary word "Parallelizable" |
| `Directory.Packages.props` | MediatR 12.4.1, MediatR.Contracts 2.0.1, QuikGraph.Graphviz 2.5.0, Castle.Core 5.1.1, Metalama.Framework(.Redist) 2024.2.30 and Microsoft.TestPlatform.ObjectModel 17.12.0 |
| `mrepo.json` | The item `src/tHolistic` ("tHolistic is a holistic approach to software testing."), `custom.isSuppressed: true` |
| `testEnvironments.json` | New; see C51 |
| `src/tHolistic/version.json` | `0.1-alpha` |

## Ideas in the TODO notes

The prototype carries 17 TODO notes: 8 at P1, 8 at P2 and 1 at P3. They are listed in [tholistic-prototype-status.md](tholistic-prototype-status.md#todo-notes). These are the ideas behind them:

| Idea | TODO |
|---|---|
| Class scenarios and `[Order]` as an opt-in library, not in the core | `TestDiscoverer.cs:26`, `OrderAttribute.cs:3` (P1) |
| `[Step]` alone, without `[Steps]` on the class | `StepsAttribute.cs:3` (P1) |
| Report a failure's details in the test result | `TestExecutor.cs:142` (P1) |
| Asynchronous keyed locks, also across processes | `TestExecutor.cs:110` (P1) |
| A configurable parallelism limit | `ExecutionContextBuilder.cs:123` (P1) |
| Fixture preparation outside the test's own execution | `TestExecutor.cs:96` (P1) |
| Drop fixtures bound to a single test | `FixtureStorage.cs:70` (P1) |
| Run the dependencies of run-alone tests earlier, in parallel | `ExecutionContextBuilder.cs:102` (P2) |
| Place dependencies into a batch of their own | `ExecutionContextBuilder.cs:335` (P2) |
| A configurable serializer with null rules for models | `TypeActivator.cs:118`, `209` (P2) |
| Running class scenarios | `TestExecutor.cs:132` (P2) |

## The ideas behind the concepts

Read together, the concepts describe one design:

1. **A test is a scenario: data plus steps.** The data is a model kept as a reviewable file (C11–C13). The steps are reusable methods with explicit inputs (C08, C15). The same steps run with many models (C12).
2. **A step states what it needs.** A step takes only its slice of the model, and it may write its results back (C15, C16), so the model records the scenario.
3. **The test catalog is a graph.** Labels and ids are its vertices (C23–C25). Dependencies, exclusions and locks are its edges (C27–C31). Path labels turn code areas into selectors.
4. **Plan first, then run.** The engine builds the whole plan before any test starts, detects cycles and can publish the plan as an artifact (C28, C32–C37).
5. **Determinism.** Sorted input and stable ids (C04, C35) aim at a run that can be repeated and compared. The unseeded shuffle (C36) works against this.
6. **One model for every kind of test.** The taxonomy, from unit to resilience tests, and the name "holistic" express that (C23).

For AI-generated changes, these ideas add up to tests whose intent can be read from data and step names, whose plan can be reviewed, and whose ids stay stable between runs. Results before and after a change can then be compared case by case.
