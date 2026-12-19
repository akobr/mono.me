# tHolistic prototype: status and known issues

This page records the state of the prototype on branch `feature/nHolistic` on 2026-12-18. The branch was deleted on 2026-12-19; its head is kept as the tag `archive/tholistic-prototype`. It covers what builds, what runs, what the probes showed, every defect found, and the TODO notes in the code. Each statement rests on a probe (`P01`…) or, where marked *code*, on reading the code alone. Paths are relative to `src/tHolistic/`.

## Snapshot

| Item | Value |
|---|---|
| Branch | `feature/nHolistic`, deleted on 2026-12-19 |
| Tag | `archive/tholistic-prototype`, on the head |
| Head | `aa5196f3f`, 2026-03-17 |
| Merge base with `main` | `91ec3fb7c`, 2024-03-23 |
| `main` ahead of the branch | 2190 commits |
| Change against the merge base | 131 files (127 new, 4 changed), +4265 lines, no deletions |
| Version | `0.1-alpha` (`src/tHolistic/version.json`) |
| Target | `net8.0`; the branch's `global.json` pins SDK 8.0.100 with `rollForward: latestMajor` |
| State | A prototype: the engine discovers and runs method tests, but no result reaches a test host |

## History

| Commit | Date | Change |
|---|---|---|
| `9e0586d44` | 2024-12-03 | The initial nHolistic test runner |
| `669cbcc9e` | 2024-12-28 | The basic logic and functionality |
| `762f22d91`, `adaade764`, `d797d3806`, `1a0d5da8e` | 2024-12-28 | The rename from nHolistic to tHolistic, in four parts |
| `aa5196f3f` | 2026-03-17 | The `DepositToNewAccount` example. Changes to `TypeActivator`, `ProxyFactory`, `PropertyStorageInterceptor`, `NewtonsoftProxyJsonConverter` and `TestExecutor`: the warning for `[Synchronized]` without a key, and the error log of a failure |

## Build

The branch was extracted with `git archive feature/nHolistic` (today `git archive archive/tholistic-prototype`) into an empty folder and built with SDK 10.0.405 (runtime 8.0.33) and `-p:EnableGitVersioning=false` (P01).

| Project | Result | Note |
|---|---|---|
| `tHolistic.Abstractions` | Builds | |
| `tHolistic` | Builds | |
| `tHolistic.Runner.VisualStudio` | Builds | |
| `tHolistic.Examples` | Builds | |
| `tHolistic.Runner.VisualStudio.Tests` | Builds | Its only test has no assertion and a hardcoded path (D23) |
| `tHolistic.Tests` | **Fails**, 5 errors (CS0103, CS0246) | `StepTaskFactory`, `StepSynchronizationContext` and `StepTaskScheduler` exist only in the git-ignored `tHolistic/src/Backup/` (D22) |

## Run

`dotnet test` on `tHolistic.Examples` runs in VSTest mode. The adapter discovers the 12 example test cases and runs them for about 20 s. Then VSTest reports "No test is available in …42.tHolistic.Examples.dll" and "Test Run Failed.", with exit code 1 (P19). The engine's own view of that run (P16):

| Test case | Outcome | Reason |
|---|---|---|
| `ExampleClassTest._1Fill(model: Models[0])`, `(model: Models[1])` | Failed | Class scenarios are not executed (D09) |
| `ExampleOfMethodTests.Test1(model: Models[0])`, `(model: Second)` | Passed | 10 s each, from the `Task.Delay` in `SecondStep` |
| `Test2(model: Named)` | Passed | Receives `10` through `$.Number` |
| `Test3(model: Models[0])` to `Models[2]` | Passed | String models |
| `Test4` | Passed | No parameters |
| `Test5` | Failed | `IExampleService` is not registered (D13) |
| `Test6` | Passed | Its fixture's throwing `InitializeAsync` is never called (D11) |
| `Test7(model: Model)` | Failed | `IExampleService` is not registered (D13) |

That makes 8 passed and 4 failed. `DepositToNewAccount.Test` is not discovered (D24).

## Probes

A throw-away console harness outside the repository references the branch's runner project. It rebuilds the adapter's DI wiring, adds MediatR handlers that record what the engine publishes, and calls `TestDiscoverer`, `ExecutionContextBuilder`, `TestExecutor` and `VsTestRunner` directly. Its probe tests live in their own namespaces, one for each scenario. None of it is committed.

| Probe | Scenario | Result |
|---|---|---|
| P01 | Clean build of every project | 5 of 6 build; `tHolistic.Tests` fails |
| P02 | Discovery of the examples | 12 test cases with the names, labels and traits of [tholistic-prototype-concepts.md](tholistic-prototype-concepts.md#c04-test-identity); `DepositToNewAccount.Test` "has invalid model"; `$labels` and `$priority` ignored; the trait `Label=_42` twice |
| P03 | 24 independent tests in 3 batches; batches 2 and 3 depend on batch 1 | Batch 3 is never planned: 8 tests never run, with no error |
| P04 | 32 tests; a diamond of 4 batches | Batch 1 is placed in two stages: 40 executions of 32 tests |
| P05 | Two tests that exclude each other through a shared label | `ArgumentException` "source must be lower than target" before any test runs |
| P06 | A and B depend on C; all three in one batch; each of the 6 input orders | 4 orders: the batch depends on itself and `GetRootVertex` never returns; 2 orders: C runs after A or B. Full plans: 6 of 10 hang, and the 4 that finish all run C after a test that needs it |
| P07 | Two run-alone tests and two free tests | The run-alone tests form the first stage; the free tests run in the next |
| P08 | A depends on B, B depends on A | `InvalidOperationException`: "Cycle(s) detected in the test case dependencies: Harness.Cycle.Loop.A -> Harness.Cycle.Loop.B" |
| P09 | A test whose dependency, in an earlier batch, throws | The dependent test runs and passes |
| P10 | Three tests ask for one labelled fixture | 3 instances; `InitializeAsync` never called |
| P11 | A scoped service in two tests | The same instance in both |
| P12 | A class scenario | Always Failed; its steps never run |
| P13 | A synchronous and an asynchronous exception | Sync: the log says only "Exception has been thrown by the target of an invocation."; async: the real message |
| P14 | A steps class: a virtual async step, a non-virtual step, a step calling another through `this` | Only virtual steps are intercepted; the async step's scope ends before its awaited work; the inner call is not intercepted; the class is constructed twice |
| P15 | A test with `[Synchronized("db")]` | The test body runs twice |
| P16 | The 12 example test cases | 8 passed, 4 failed in 20.1 s (see [Run](#run)) |
| P17 | Discovered test cases converted to VSTest test cases and back | Model present → absent; labels 10 → 0; dependencies 1 → 0 |
| P18 | `VsTestRunner.DiscoverTests` and `RunTests(sources)` with recording fakes of the VSTest handles | 12 test cases discovered; the run takes 20 s with 0 `RecordStart`, 0 `RecordResult`, 0 `RecordEnd` and 0 `RecordAttachments` |
| P19 | `dotnet test` on the examples | "No test is available", "Test Run Failed." |
| P20 | The order and the plan files of repeated runs | The order inside batches differs from run to run; the DOT files have numeric vertex ids only (`8 -> 0;`) |
| P21 | A free test that depends on a run-alone test | The run-alone batch is placed in stages 1 and 2: the run-alone test runs twice |

## Defects

Severity:

- **Blocker**: the feature cannot be used.
- **High**: wrong results without an error.
- **Medium**: wrong or missing behaviour that is visible.
- **Low**: cosmetic, or a risk.

| ID | Severity | Defect | Evidence | Where |
|---|---|---|---|---|
| D01 | Blocker | Results never reach VSTest. The runner has no handler for the started, ended and attachments notifications, so `RecordStart`, `RecordResult` and `RecordEnd` are never called. `dotnet test` fails with "No test is available", and Test Explorer shows no outcome | P18, P19 | `tHolistic.Runner.VisualStudio/src/VsTestRunner.cs:216-222` |
| D02 | Blocker | A dependency in the same batch. A dependency that is already lined up is taken to be in another batch, even when that batch is this one, so the batch depends on itself and `GetRootVertex` loops forever. Otherwise `IsBefore` misses the last node, and a placed dependency is moved after a test that needs it | P06 | `tHolistic/src/Executing/ExecutionContextBuilder.cs:266-271`, `tHolistic/src/Extensions/GraphsExtensions.cs:16`, `tHolistic/src/Extensions/LinkedListNodeExtensions.cs:14` |
| D03 | Blocker | Only one root batch of each component is placed. Batches that only a second root reaches never run, without any error | P03 | `ExecutionContextBuilder.cs:173-197`, `GraphsExtensions.cs:7-29` |
| D04 | High | No visited set in the stage walk. A batch that two paths reach is placed twice, so its tests run twice | P04 | `ExecutionContextBuilder.cs:189-195` |
| D05 | Blocker | `NonParallelizableWith` crashes the plan. `new UndirectedEdge(testCase, parallel)` throws when the declaring test sorts after the other, which a symmetric declaration always causes | P05 | `ExecutionContextBuilder.cs:47` |
| D06 | High | `[Synchronized]` runs the test twice, once inside the lock and once after it | P15 | `tHolistic/src/Executing/TestExecutor.cs:111-113`, `:128` |
| D07 | Medium | The keyed lock is unreliable. Lock objects are held by weak references with a fallback `new object()`, so two tests can get different locks. The test's task is awaited with `.Result` inside `lock` | code | `tHolistic/src/Executing/SynchronizationService.cs:12`, `TestExecutor.cs:113` |
| D08 | Medium | A test runs even when its dependency failed. No outcome is checked, and no test is skipped | P09 | `TestExecutor.cs:84-150` |
| D09 | High | Class scenarios are never executed and always fail | P12 | `TestExecutor.cs:130-134` |
| D10 | High | Fixtures are never shared. `fixturePair.Instance ??=` assigns to a copy of the value tuple read from the `ConcurrentDictionary`, so every request creates a new instance | P10 | `tHolistic/src/Fixtures/FixtureStorage.cs:28`, `:41`, `:79` |
| D11 | Medium | `IAsyncLifetime` is never called, neither for fixtures nor for test classes | P10, P16 | `tHolistic/src/Fixtures/`, `tHolistic/src/Activating/TypeActivator.cs` |
| D12 | Medium | The scope created for each test is never used. Scoped services are shared by all tests | P11 | `TestExecutor.cs:89`, `TypeActivator.cs` |
| D13 | Medium | A test project cannot register its own services, so a test that needs one fails | P16 | `VsTestRunner.cs:96-134`, `:170-222` |
| D14 | Medium | Failure details are lost. The message goes to a log, not to the result, and synchronous exceptions are not unwrapped from `TargetInvocationException` | P13 | `TestExecutor.cs:136-143`, `:159` |
| D15 | Medium | Steps are intercepted only when they are virtual methods called through the proxy. An async step's scope ends early, and a steps class is constructed twice | P14 | `tHolistic/src/Proxying/ClassStepsInterceptor.cs`, `ProxyFactory.cs` |
| D16 | Low | `[FromModel(JQuery)]` on an interface parameter ignores the path and uses the whole model | code | `TypeActivator.cs:211` |
| D17 | High | The round trip through VSTest drops the model, the labels and the dependencies. A run of selected tests has none of them | P17 | `tHolistic.Runner.VisualStudio/src/Extensions/VsTestCaseExtensions.cs` |
| D18 | Medium | The order inside batches comes from an unseeded `Random` that is never logged. An order that fails cannot be replayed, against the intent stated at `TestExecutor.cs:51` | P20 | `ExecutionContextBuilder.cs:97` |
| D19 | Low | The plan artifacts cannot be used as they are. The DOT vertices are numbers without names, and the files are never attached to the VSTest run | P20, P18 | `ExecutionContextBuilder.cs:317-329` |
| D20 | Medium | The executor URI is xUnit's (`executor://xunit/VsTestRunner/net/`), not one of tHolistic's own | code | `tHolistic.Runner.VisualStudio/src/Constants.cs:6` |
| D21 | High | A run-alone test that another test depends on runs twice. Its batch is placed in the first stage and again in the batch graph | P21 | `ExecutionContextBuilder.cs:105-121`, `:147-149`, `:162-164` |
| D22 | High | `tHolistic.Tests` does not build from a clean clone: it needs the git-ignored `Backup/` folder | P01 | `tHolistic/test/BasicStepsExample.cs`, `ExecutionTests.cs` |
| D23 | Low | The runner's test has a hardcoded absolute path to the examples' Debug output and no assertion | code | `tHolistic.Runner.VisualStudio/test/VsTestRunnerTests.cs` |
| D24 | Low | The model descriptors `$labels`, `$priority` and `$dependencies` are ignored. Models in a static C# field are not discovered | P02 | `tHolistic/src/Discovering/TestDiscoverer.cs`, `tHolistic/src/Model/ModelDescriptor.cs` |
| D25 | Low | Label issues: duplicate `Label` traits (`_42` twice); the mapper's lookup is case-sensitive, while a test's labels are not; a dependency or exclusion that matches no test is ignored without a warning | P02, code | `TestDiscoverer.cs:298-316`, `tHolistic/src/TestCasesMapper.cs:5`, `ExecutionContextBuilder.cs:25`, `:43` |
| D26 | Low | Debug and Release builds schedule differently: the batches of a stage run in parallel only in Release | code | `TestExecutor.cs:34-43` |
| D27 | Low | The informational "Number of test cases to run" is sent at the Error level | code | `VsTestRunner.cs:91-93` |
| D28 | Low | `Cancel` awaits neither its notification nor `StopAsync`. The token is checked only after a test method returns | code | `VsTestRunner.cs:230-247`, `TestExecutor.cs:166` |
| D29 | Low | Leftovers of the rename: two example files keep the namespace `_42.nHolistic.Examples` | P02 | `tHolistic.Examples/src/ExampleClassTest.cs`, `ExampleOfMethodTests.cs` |
| D30 | Low | Fixture registration can race. In parallel batches, a second test of the same assembly returns before the first one finishes registering the fixtures | code | `tHolistic/src/Fixtures/FixturesProcessingService.cs` |

## TODO notes

| Priority | Place | Note |
|---|---|---|
| P1 | `tHolistic.Abstractions/src/Attributes/OrderAttribute.cs:3` | Move out of the core |
| P1 | `tHolistic.Abstractions/src/Attributes/StepsAttribute.cs:3` | Is `[Steps]` needed, or is `[Step]` on methods enough, and what does that cost? |
| P1 | `tHolistic/src/Discovering/TestDiscoverer.cs:26` | Move class tests to a separate library, not supported by default (same for `[Order]`) |
| P1 | `tHolistic/src/Executing/ExecutionContextBuilder.cs:123` | Make the parallelism limit configurable |
| P1 | `tHolistic/src/Executing/TestExecutor.cs:96` | Should fixture preparation be part of a test's execution? |
| P1 | `tHolistic/src/Executing/TestExecutor.cs:110` | Migrate to `SemaphoreSlim`, or to `Semaphore` across processes |
| P1 | `tHolistic/src/Executing/TestExecutor.cs:142` | Report the error into the test result |
| P1 | `tHolistic/src/Fixtures/FixtureStorage.cs:70` | "This needs to die": a fixture never belongs to a single test |
| P2 | `tHolistic/src/Activating/TypeActivator.cs:118`, `:209` | A configurable serializer with null rules |
| P2 | `tHolistic/src/Executing/ExecutionContextBuilder.cs:102` | Dependencies of run-alone tests could run earlier, in parallel; the first version runs everything in sequence |
| P2 | `tHolistic/src/Executing/ExecutionContextBuilder.cs:335` | `PlaceDependenciesIntoNewBatch` is not implemented |
| P2 | `tHolistic/src/Executing/TestExecutor.cs:132` | Class tests |
| P2 | `tHolistic/src/Fixtures/FixtureStorage.cs:66` | Log a label that is already registered |
| P2 | `tHolistic/src/Proxying/ProxyFactory.cs:64` | Is resolving the constructor arguments robust enough? |
| P2 | `tHolistic.Runner.VisualStudio/src/VisualStudioTestDiscoverer.cs:89` | Log the unhandled exception |
| P3 | `tHolistic/src/Executing/TestExecutor.cs:19` | Iterate over the test cases instead of `ToList` |

That makes 17 notes: two of the P2 notes share one row.

## What it would take to make the prototype usable

If the prototype were kept as its own engine, these fixes would come first, in this order:

1. Report the results, durations and failure messages to VSTest (D01, D14).
2. Rewrite the stage placement as a topological layering of the batch graph, which places every batch exactly once (D02, D03, D04, D21). Skip a test whose dependency failed (D08).
3. Store the exclusion edges in a canonical order (D05). Replace `[Synchronized]` with an asynchronous keyed semaphore, and run the test once (D06, D07).
4. Cache fixtures by reference, and call `IAsyncLifetime` (D10, D11). Resolve from the test's scope, and let a test project register its own services (D12, D13).
5. Seed the shuffle and log the seed, or remove the shuffle (D18).
6. Carry the model and the relations through VSTest's properties (D17).
7. Make the test project build without `Backup/` (D22).
8. Run class scenarios, or move them out of the core as the TODO note at `TestDiscoverer.cs:26` proposes (D09).

[tholistic-plan.md](tholistic-plan.md) argues that rebuilding the valuable ideas on TUnit is cheaper than these fixes.
