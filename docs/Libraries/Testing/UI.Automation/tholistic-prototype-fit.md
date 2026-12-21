# The tHolistic prototype and the UI automation on `main`

> **Status:** a comparison of 2026-12-19, before the first phase of [the plan](tholistic-plan.md). "`main`" on this page is `main` of that day. Since then the CLI suite has JSON models behind `[MethodDataSource]` ([Variants from JSON models](readme.md#variants-from-json-models)), and the libraries have test management providers, repository mode and recording stores.

This page rates every concept of tHolistic ([tholistic-prototype-concepts.md](tholistic-prototype-concepts.md)) against the UI automation of the 2S Platform on `main`. That automation is the libraries `42.Testing.UI.Automation.*` and the suites of the admin UI and of the CLI. For each concept the page answers three questions: does it add value there, does `main` or TUnit already have it, and does it conflict with a rule of the suites? The prototype's paths are in the tag `archive/tholistic-prototype` (commit `aa5196f3f`); the other paths are on `main`.

## What `main` has

| Part | What it is |
|---|---|
| `src/Libraries/Testing/UI.Automation.*` (docs: [readme.md](readme.md)) | Five `net10.0` packages. **Abstractions**: `[TestCase]`, the run, test and result records, the reporter contract, the recording contracts with `ITestCaseStepSource`. **Runtime**: layered settings, `IUiAutomationSetup`, `AutomationSession`, `TestScope` (`StepAsync`, `BecauseAsync`, `HideActionsAsync`), the check of the target, local and BrowserStack browsers, the pool of users with cached sign-ins, `SeededData`, artifacts, the reporting dispatcher with `results.jsonl`, the recording mode. **Runtime.TUnit**: `AutomationTest`, `UiTest`, `Step(n, "…")`, `Because`, and `[Elementary]`, `[Area]`, `[Serial]`, `[ConfiguredRetry]`, `[RequiresProvider]`, `[RequiresEngine]`, `[ReportResults]`, `[Unreported]`, `[BrowserStackSessionLimit]`. **Reporting.Testiny**. **Review.Anthropic**, the QA review of recordings with Claude |
| `src/Platform/UI.Admin.AutomationTests` | 249 functional cases of Testiny project `2SP`, one test per case, page objects, `[UserRole]`, `[DesktopOnly]`, `[PhoneOnly]`, `[MockOnly]`, `[DisposableProject]`; the narration is checked against `Narration/case-steps.json` |
| `src/Platform/Cli.AutomationTests` | 271 cases of Testiny project `2SC` against the real `sform`; `[Covers]` checks that every command, option and argument is tested; terminal recordings |
| `src/Platform/Automation.Shared` | The AuthKit sign-in steps, `Role`, `[UserRole]` and the target settings, shared by both suites |
| Engine | TUnit 1.78 on Microsoft.Testing.Platform (MTP). `global.json` sets the test runner to MTP, and a VSTest project (one that references `Microsoft.NET.Test.Sdk`) stops the whole run before the build |

Neither suite uses a data source (`[Arguments]`, `[MethodDataSource]`, `[ClassDataSource]`, `[Matrix]`) or `[DependsOn]`. `[NotInParallel]` appears twice in the admin suite and four times in the CLI suite.

## The rules the suites follow

These rules come from the spec `docs/Platform/UI.Admin.AutomationTests/specs/2026-10-31 UI Automation Testing Project.md` and from `CLAUDE.md` on `main`. They decide which concepts fit.

| Rule | Consequence for tHolistic's concepts |
|---|---|
| A deployed target, real AuthKit sign-in, a pool of users leased per test | Fixtures must not hold sign-ins; the pool does |
| Tests are independent and parallel; each creates its own data with Bogus and never deletes it | Dependencies between tests and shared mutable fixtures do not fit |
| No explicit random order; parallel nondeterminism and a logged seed are accepted | The unseeded shuffle does not fit |
| One test per Testiny case, linked by `[TestCase(id)]` | Class scenarios and one-method-many-cases need care |
| `Step(n, "…")` for each step of the case, checked against the case's steps | Step libraries must not add narrated steps |
| Without `Target:BaseUrl` every test is skipped | Any extension must skip in the same way |

## What validating AI-generated changes asks of the tests

The stated goal of tHolistic is robust, deterministic validation of AI-generated code and changes. This table splits that goal into needs, and shows where `main` stands on each and which concept of tHolistic adds to it.

| Need | `main` today | tHolistic adds |
|---|---|---|
| Say what a test checks, in words | `Step(n, "…")` from the Testiny case, checked by the `Narration` tests; `Because` | Step libraries with business names (C08) |
| Repeat a run | No shuffle; `SeededData` logs its seed; parallel scheduling varies | Planning in a sorted order (C35); the shuffle (C36) works against this |
| Know what will run, and why | `--list-tests`; `results.jsonl` after the run | A plan with its constraints, before the run (C32, C37) |
| Add a case without new code | Not possible: every variant is a test method | JSON models with `$name` (C11–C13) |
| Trace a test to a requirement | `[TestCase(id)]`, Testiny runs, `[Covers]` | Nothing new (C05) |
| Select the tests a change touches | `[Area]`, categories, `--treenode-filter` | Labels as selectors (C24, C25), little beyond the filter |
| Evidence a reviewer can check | Recordings, a timeline, the Claude QA review | Nothing implemented (C10) |
| Check one change across the UI, the CLI and the API | Two separate suites | Scenarios of steps over one model (C08, C15, C16) |

## Ratings

| Rating | Meaning |
|---|---|
| **High** | A clear gain at a small cost |
| **Medium** | Useful for some tests, or a gain that needs design work |
| **Low** | A marginal gain |
| **None** | Covered by TUnit or `main`, or in conflict with a rule of the suites |

| Concept | Rating | Reason | On `main` or in TUnit |
|---|---|---|---|
| C01 Method test | None | The same thing | `[Test]` |
| C02 Class scenario | Low | Conflicts with one test per case and with the narration; one test with `Step(n)` is the scenario | A test method with steps |
| C03 Step order by convention | None | Steps are numbered by `Step(n)`; tests are ordered by `[Serial(Order = n)]` | `Step(n)`, `[Serial]` |
| C04 Stable ids with the model's name | Medium | Data-driven variants need stable names in results and Testiny | `TestDataRow<T>.DisplayName` |
| C05 External id, priority | None | Covered | `[TestCase(id)]`, `[Elementary]` |
| C06 Prerequisites | None | Covered | `[RequiresProvider]`, `[RequiresEngine]`, `[DesktopOnly]`, `GetSkipReason`, the target check |
| C07 Lifetimes | Low | Covered by hooks; `TestScope` owns a test's lifetime | `[Before(Test)]`, `[After(Class)]`, `TestExecutorAttribute` |
| C08 Step libraries | **High** | Business actions shared by tests and suites, such as "create a project" or "set a configuration" | `Automation.Shared` already shares the sign-in steps; page objects cover single pages |
| C09 Interception by proxies | None | Explicit calls are clearer and need no virtual methods | `Scope.StepAsync`, `HideActionsAsync` |
| C10 Step scopes | None | Covered | `TestScope.StepAsync`, trace groups, recordings |
| C11, C12 JSON models next to the test | **High** | Variants as reviewable data: roles, annotation types, configuration formats, CLI option sets. A person or an agent adds a case by adding data | None yet: a JSON reader behind `[MethodDataSource]`, or a `DataSourceGeneratorAttribute<T>` |
| C13 Model descriptors | Medium | `$name` gives the display name, `$labels` the categories, `$skip` a skip reason, and a case id the Testiny link | `TestDataRow<T>` has `DisplayName`, `Categories` and `Skip`; a case id per variant needs `TestIdentityFactory` to read it |
| C14 JSONPath slices | Low | Typed models cover it | Records |
| C15 Interface model slices | Medium | An explicit data contract for each step of a long journey | Plain interfaces on a record, no proxy |
| C16 Living model | Medium | A journey's model records the ids it created, such as a project or annotation key, for the report | `TestScope.Properties` |
| C17 Generated data | None | Covered, with a seed | `SeededData` |
| C18 Injection sources | None | Covered | `[ClassDataSource]`, `DependencyInjectionDataSourceAttribute`, `IUiAutomationSetup` |
| C19, C20 Fixtures shared by label | Medium | Expensive read-only setups shared by an area, such as a seeded project for Reader tests. Must stay read-only under the rule of independent tests | `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]` with `IAsyncInitializer`, `IAsyncDisposable` |
| C21 Async lifetime | None | Covered | `IAsyncInitializer`, `IAsyncDisposable` |
| C22 A scope per test | None | Covered | `TestScope` |
| C23 Taxonomy of testing types | Low | A shared vocabulary (Smoke, Regression, Accessibility…) for picking suites per pipeline | `[Category]`, `[Elementary]`, `[Area]` |
| C24 Path labels | None | Covered | `--treenode-filter "/*/Namespace/Class/*"` |
| C25 Labels as selectors | Low | Only relations use them, and the suites avoid relations | Keys of `[NotInParallel]` |
| C26 Traits and properties | None | Covered | `[Property]`, `[Category]` |
| C27 Dependencies | Low | Conflicts with independent tests; TUnit has them for a journey suite, and it skips dependents after a failure | `[DependsOn]`, `ProceedOnFailure` |
| C28 Cycle detection | None | Covered | TUnit's circular dependency exception |
| C29 Run alone | None | Covered | `[Serial]`, `[NotInParallel]` |
| C30 Mutual exclusion | None | Covered: a key names the resource that tests contend for | `[NotInParallel("key")]` |
| C31 Keyed lock | None | Covered | `[NotInParallel("key")]`, `[ParallelLimiter<T>]`, `[BrowserStackSessionLimit]` |
| C32–C34 Plan, batches, limit | None | Covered by TUnit's scheduler | `--maximum-parallel-tests`, `[ParallelGroup]` |
| C35 A deterministic input order | Medium | Already a rule: keep it | No shuffle |
| C36 A random order | None | Conflicts with "no explicit random order" | — |
| C37 Plan artifacts | Medium | A `plan.json` per run (tests, case ids, categories, constraints, data seed) beside `results.jsonl`. It can be reviewed before a run and compared between the runs before and after a change | `TestDiscoveryContext.AllTests` in a discovery hook |
| C38–C40 Execution, outcomes, cancellation | None | Covered | TUnit |
| C41 MediatR bus | None | Covered; MediatR from version 13 needs a licence (see [tholistic-plan.md](tholistic-plan.md#licences)) | TUnit's event receivers, the reporting dispatcher |
| C42 Attachments | None | Covered | `ArtifactCollector`, TUnit's artifacts |
| C43, C44 Host per call, proxies | None | Not needed | — |
| C45–C48 VSTest adapter, filter, round trip, package | None | `main` runs MTP only, and a VSTest project stops the run | — |
| C49 The scheduler experiment | None | Not needed | — |
| C50 Metalama | None | Not needed: TUnit generates its code at build time | — |
| C51 Remote test environments | Low | CI already runs in Playwright's images | `.github/workflows/Platform.UI.Admin.AutomationTests.yml` |
| C52 Repository wiring | None | `42.mono.sln` is gone: `main` has `42.mono.slnx` | — |
| C53 Retries | None | Covered | `[ConfiguredRetry]` |

## The candidates

Four ideas are worth carrying to `main`. None of them needs tHolistic's engine.

### 1. Scenario models as data (High)

**What.** A data source reads models from a JSON file next to the test class. Every model becomes a variant of the test, with these fields:

| Field | Becomes |
|---|---|
| `$name` | The display name |
| `$labels` | Categories |
| `$skip` | A skip reason |
| `$case`, optional | The variant's own Testiny case, in place of the method's `[TestCase]` |

**Why.** Both suites have no data-driven test today, so every variant is a test method of its own. Cases that differ only in their data, such as one action for several roles, annotation types or configuration formats, could become one method with reviewable data. For AI-generated changes, a new variant is a data change that a reviewer can read. A variant's name is stable, so its results can be compared run by run.

**Decided** (see [tholistic-plan.md](tholistic-plan.md#decisions)):

- Variants share the method's `[TestCase]` by default. A variant whose model names a `$case` reports to that case instead. `TestIdentityFactory`, which reads the links per method today, takes it from the variant. The Testiny reporter needs no change: it already sets a case to the worst result of all the tests that link it.
- The admin suite's narration check compares a test's steps with one case's steps. With `$case`, it must compare the method's narration with every case that its variants report to, so those cases have the same steps.
- The admin suite's recording selector and freshness check look only at C# sources. They must count a test's JSON models as part of its source, or a change of the models would not lead to a new recording.
- Phase 1 pilots the models in the CLI suite, which has neither a narration check nor a recording selector. Until the admin suite's tools read JSON models, a check there refuses them ([the Phase 1 spec](specs/2026-12-19%20Scenario%20Models%20as%20Data.md)).

### 2. Step libraries for journeys (High)

**What.** Classes of business-level actions over `TestScope` and the page objects, such as `ProjectSteps` and `ConfigurationSteps`. A matching set over the CLI's runner would let one test cross surfaces: set a configuration in the admin UI, read it with `sform`, and check it through the API.

**Why.** `Automation.Shared` already does this for the AuthKit sign-in. A journey checks a change end to end, and that is where AI-generated changes break unnoticed.

**Constraint.** A library action is not a narrated step. It runs inside the test's `Step(n, "…")` and may group its own actions in the trace. The interface slices of C15 can define what each action reads and writes, without proxies.

### 3. A plan artifact (Medium)

**What.** Once discovery is done, a hook writes `plan.json` with:

- every test that will run;
- its case ids and categories;
- its parallel constraints;
- the filter of the run and the data seed.

**Why.** Today a run explains itself only afterwards, through `results.jsonl` and the recordings. A plan written before the run can be reviewed and compared with the plan of an earlier run. It can also be given to the Claude QA review as context.

### 4. Fixtures shared by key (Medium)

**What.** Expensive read-only setups shared by an area, through TUnit's `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "area")]`, with `IAsyncInitializer` and `IAsyncDisposable`. An example is a seeded project in which every Reader test only reads.

**Why.** This is what tHolistic's fixtures shared by label aimed at, and TUnit does it correctly.

**Constraint.** Each test still creates the data it changes.

## What not to bring

| Concept | Reason |
|---|---|
| The engine, its planner and the VSTest adapter (C32–C34, C45–C48) | TUnit's scheduler already covers them, and `main` runs MTP only |
| Dependencies between tests (C27) | The suites are built on independent tests |
| The random order (C36) | Conflicts with "no explicit random order" |
| Class scenarios (C02) | Conflict with one test per case and the narration check |
| MediatR, Castle DynamicProxy, Metalama (C41, C44, C50) | No need for them; MediatR's licence changed |
| Proxy-based interception of steps (C09) | Requires virtual methods and misses calls through `this` |
