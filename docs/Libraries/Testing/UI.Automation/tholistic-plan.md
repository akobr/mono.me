# tHolistic: the plan

Can the tHolistic prototype and the UI automation on `main` become one thing? This page answers that question, compares three ways of doing it, and recommends one with a mapping, a roadmap and the decisions of 2026-12-18 and 2026-12-19. The answer gave the platform its name: [tholistic.md](tholistic.md) describes tHolistic as it is now. This page builds on [tholistic-prototype-concepts.md](tholistic-prototype-concepts.md), [tholistic-prototype-status.md](tholistic-prototype-status.md) and [tholistic-prototype-fit.md](tholistic-prototype-fit.md). In its first sections, tHolistic means the prototype. Its paths are in the tag `archive/tholistic-prototype` (commit `aa5196f3f`, the last of the branch `feature/nHolistic`, deleted on 2026-12-19); the other paths are on `main`.

## The short answer

They can be united, but by rebuilding the prototype's ideas, not by merging its code.

TUnit already has nearly everything that the prototype's engine built by hand:

- dependencies that skip a test after its dependency fails;
- keyed exclusion, parallel groups and parallelism limits;
- shared and keyed fixtures with an async lifetime;
- data rows with names, categories and skip reasons;
- event receivers and hooks.

The libraries `42.Testing.UI.Automation.*` already have the reporting, the recordings, the users, the data seed and the settings. What is left of the prototype is a thin layer over both: scenario models kept as data, step libraries for journeys, a plan artifact, and fixtures shared by key. On 2026-12-19 the plan grew by two phases that the prototype did not have: test management that is not tied to Testiny, and a development guide.

## Why the prototype cannot be merged as it is

| Obstacle | Detail |
|---|---|
| Test platform | The prototype is a VSTest adapter, and its examples reference `Microsoft.NET.Test.Sdk`. `main` runs `dotnet test` on Microsoft.Testing.Platform only, where "a VSTest project stops the whole run before the build" (`CLAUDE.md` on `main`) |
| Target framework | `net8.0`, while every project on `main` targets `net10.0` |
| Solution | The branch adds its projects to `42.mono.sln`; `main` uses `42.mono.slnx` |
| Divergence | `main` is 2190 commits ahead. Both sides changed `Directory.Packages.props`, `mrepo.json` and `42.mono.sln.DotSettings`. The branch edits `42.mono.sln`, which `main` has deleted, and `main` moved `global.json` to SDK 10 and the MTP runner |
| Defects | Results never reach the host (D01). The planner loses tests, runs some twice or hangs (D02–D04, D21). Exclusions crash (D05). Fixtures are not shared (D10). Class scenarios never run (D09). The test project does not build (D22) |
| Missing pieces | Reporting to Testiny, recordings, BrowserStack, the user pool, settings, the target check, and skipping without a target |
| Dependencies | MediatR, whose licence changed from version 13 (see [Licences](#licences)), plus Castle DynamicProxy and QuikGraph, which `main` does not need |
| Two engines | A second scheduler next to TUnit's, with other rules for parallelism and order |

## Options

| | A: merge the prototype | **B: rebuild the ideas on TUnit** | C: port the engine to MTP |
|---|---|---|---|
| What | Rebase the branch onto `main`, fix it, keep its engine and its VSTest adapter | Add a thin layer to the `42.Testing.UI.Automation.*` libraries and the suites | Rewrite the adapter as a Microsoft.Testing.Platform test framework, keep the engine |
| Runs in `main`'s `dotnet test` | No | Yes | Yes, after the rewrite |
| Reuses reporting, recordings, users, settings | No | Yes | Only through new glue code |
| Defects to fix first | D01–D30 | None: the prototype's code is not used | D01–D30 |
| New code | Large | Small: a data helper, a discovery hook, step classes | Large |
| Engines to maintain | Two | One | Two |
| Fits the rules of the suites | No | Yes | Partly |
| Verdict | Not viable | **Recommended** | Not recommended |

## Option B in detail

### Mapping

| tHolistic | On TUnit and `main` | New code |
|---|---|---|
| `[Test]` on a method | `[Test]` on a test of `UiTest` or `AutomationTest` | None |
| JSON models next to the test, `$name`, `$labels` | A static data method that reads the class's JSON and yields `TestDataRow<T>` with `DisplayName`, `Categories` and `Skip`, used through `[MethodDataSource]`; later perhaps a generator attribute | The model reader in `Runtime`; `JsonModels`, which yields the rows, in `Runtime.TUnit` |
| A model's case id | `[TestCase(id)]` on the method, shared by its variants | An optional `$case` per variant, which `TestIdentityFactory` reads; the reporter stays as it is |
| `[FromModel(JQuery)]` | A typed model record | None |
| Interface model slices | Plain interfaces implemented by the model record | None |
| `[Steps]` and `[Step]` | Classes of business actions over `TestScope` and an interface of the surface the test drives, such as `OrganizationSteps` in `Automation.Shared/src/Steps`; `Step(n, "…")` stays the only narration, and a step class never calls it (`StepClassTests`) | Step classes, by domain |
| Fixtures shared by label | `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]` on a `required` property, never the constructor, of a type derived from `SharedFixture`, which sets the fixture up once per run as a leased user in a scope of its own | `SharedFixture` and `SharedFixtureRules` in `Runtime.TUnit`, `AutomationSession.SetUpSharedAsync` in `Runtime` |
| `IAsyncLifetime` | `IAsyncInitializer`, `IAsyncDisposable` | None |
| `Dependencies` | `[DependsOn]`, with `ProceedOnFailure` when needed | None |
| `NonParallelizable` | `[Serial]`, `[NotInParallel]` | None |
| `NonParallelizableWith`, `[Synchronized]` | `[NotInParallel("resource")]` | None |
| The parallelism limit | `--maximum-parallel-tests`, `[ParallelLimiter<T>]`, `[BrowserStackSessionLimit]` | None |
| Labels and the taxonomy | `[Category]`, `[Area]`, `[Elementary]`, plus constants for the testing types if wanted | Constants |
| Path labels as selectors | `--treenode-filter` | None |
| Lifetimes of a test and of its steps | `[Before(Test)]`, `[After(Test)]`, `TestExecutorAttribute`, `TestScope` | None |
| Prerequisites | `[RequiresProvider]`, `[RequiresEngine]`, `GetSkipReason`, the target check | None |
| Plan artifacts | The hook before the first test (`[Before(TestSession)]`, with `[After(TestSession)]` as the fallback) that writes `plan.json` from TUnit's selected tests, `TestSessionContext.AllTests` | The hook in `Runtime.TUnit`, the writer in `Runtime` |
| Results and attachments | The reporting dispatcher, `results.jsonl`, `ArtifactCollector` | None |
| Retries | `[ConfiguredRetry]` | None |
| The notification bus | TUnit's event receivers | None |

### Where the code goes

As [decided](#decisions), the layer extends the existing libraries and follows their layering: `Runtime` does not depend on TUnit, and `Runtime.TUnit` connects it to TUnit. The scenario models, the plan, the step libraries and the journeys need no new library package. Test management (Phase 2) adds two provider packages, because a provider is a package of its own, like Testiny's.

| Project | What it gets |
|---|---|
| `42.Testing.UI.Automation.Abstractions` | Phase 2: `ITestManagementProvider`, the base of the provider contracts; `ITestRecordingSource`; `IRecordingStore`; the names of recording sets, `RecordingSetName` |
| `42.Testing.UI.Automation.Runtime` | The model reader: the class's embedded JSON, `$name`, `$labels`, `$skip` and `$case`, and the validation of the models. The plan of a run in `Planning/` (Phase 4): its records, `RunPlanFile`, which writes `plan.json` next to `results.jsonl`, the comparison of two plans, and `PlanCases`, the case ids by system. Phase 2: one list of providers, `Reporting:CaseSystem`, `Recording:Store` and the folder store. Phase 5: the set-up of a shared fixture in a scope of its own (`AutomationSession.SetUpSharedAsync`), `SharedFixtureException`, and the fixtures of a test in the plan. Phase 6: `TestScope.CreateHttpClient` and `Http/` (`ObservingHttpHandler`, `JsonRpcCall`): the calls of a test as observations of the kinds `http` and `mcp`, with unit tests in `test/Http/` |
| `42.Testing.UI.Automation.Runtime.TUnit` | `JsonModels.Read<T>`, which turns the models into `TestDataRow<T>`; the variant's `$case` in `TestIdentityFactory`; the hook before the first test that builds the plan (`RunPlanFactory`) and has it written. Phase 5: `SharedFixture`, `SharedFixtureRules`, and their integration tests in TUnit's own engine (`testint/`) |
| `42.Testing.UI.Automation.Reporting.Testiny` | Phase 2: `TestinyRecordingSource`, the canonical ids, and the naming of sets from `Abstractions` |
| `42.Testing.UI.Automation.Reporting.Repository`, new | Phase 2: the cases as markdown files, publishing to the recording store, and a run summary |
| `42.Testing.UI.Automation.Storage.AzureBlob`, new | Phase 2: a recording store in an Azure Blob container |
| `src/Platform/Automation.Shared` | Phase 5: the step classes in `Steps/` (`OrganizationSteps`, `IProjectCreator`, `DisposableProject`), with unit tests in `test/`. Phase 6: `ConfigurationApiSteps`, the reads of a configuration through the API, with its unit tests |
| `src/Platform/UI.Admin.Automation`, new | Phase 6: what drives the admin UI, moved out of the admin suite: the page objects (`Pages/`), the data (`Data/`), the sign-in (`Access/AuthKitSignIn`), the helpers (`Support/`), the target check (`PlatformTarget`, `PlatformTargetCheck`) and the step class `ConfigurationSteps`. It references `Runtime.TUnit` and `Automation.Shared`, and holds no test |
| `src/Platform/Cli.Automation`, new | Phase 6: what runs `sform`, moved out of the CLI suite: the runner (`Running/`, with `SformLocator`, which reads the path of `sform` that this project's build records), the homes and the sign-ins (`Access/`), `CliData`, `CliSettings` and the step class `ConfigurationExportSteps`. It references `Runtime`, `Automation.Shared` and the build output of the CLI, and holds no test |
| `src/Platform/Journeys.AutomationTests`, new | Phase 6: the journey suite: `JourneyTest`, `JourneyLimit`, the check of the target's API, its case files of repository mode (`docs/Platform/Journeys.AutomationTests/cases/`), its checks, and the first journey, JRN-CFG-01 |
| `UI.Admin.AutomationTests` | Phase 1: a check that refused JSON models, gone again with [Shared Code and JSON Models in the Recording Tools](specs/2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md): its narration checks and case snapshot read `$case`, its recording selector and freshness check count a test's JSON models and the shared code of `Automation.Shared`, and `ScenarioModelsCheck` holds every model file to its test. Phase 2: its tools read through the contracts instead of Testiny's client. Phase 3: the check of the guide's excerpts. Phase 5: its disposable projects through `OrganizationSteps` and the surface `OverviewProjectCreator`, and the checks `StepClassTests` and `SharedFixtureTests` |
| `Cli.AutomationTests` | `CatalogueTests`, which reads one test per method and its `[TestCase]` by reflection, also reads the variants and their `$case`: one catalogue row per variant. Phase 2: the pilot of repository mode, in the Schemas area. Phase 5: its disposable projects through `OrganizationSteps`, and the first shared fixture, `annotation-queries`, which cases 251 to 255 read in `AnnotationQueryTests` |

The docs of the platform are in `docs/Libraries/Testing/UI.Automation/`, with the other docs of these libraries: [tholistic.md](tholistic.md), this plan, the prototype's pages and the specs; the guide is in [`guide/`](guide/readme.md) (Phase 3). `main` has no `src/tHolistic/`; `CLAUDE.md` names tHolistic as the platform and the prototype as its tag (Phase 7).

```mermaid
flowchart LR
    subgraph Libraries["src/Libraries/Testing"]
        Abs["UI.Automation.Abstractions<br/>plus the provider base, recording sources and stores"]
        Rt["UI.Automation.Runtime<br/>plus the model reader, plan.json, the folder store and the HTTP observer"]
        RtT["UI.Automation.Runtime.TUnit<br/>plus JsonModels, $case and the plan hook"]
        Repo["UI.Automation.Reporting.Repository, new"]
        Blob["UI.Automation.Storage.AzureBlob, new"]
    end
    subgraph Platform["src/Platform"]
        Shared["Automation.Shared<br/>plus the step libraries"]
        AdminShared["UI.Admin.Automation, new<br/>the page objects and the target check"]
        CliShared["Cli.Automation, new<br/>the sform runner"]
        UI["UI.Admin.AutomationTests"]
        CLI["Cli.AutomationTests"]
        Journeys["Journeys.AutomationTests, new"]
    end
    Rt --> Abs
    RtT --> Rt
    Repo --> Abs
    Blob --> Abs
    Shared --> Rt
    AdminShared --> RtT
    AdminShared --> Shared
    CliShared --> Rt
    CliShared --> Shared
    UI --> RtT
    UI --> Shared
    UI --> AdminShared
    UI --> Repo
    CLI --> RtT
    CLI --> Shared
    CLI --> CliShared
    CLI --> Repo
    Journeys --> RtT
    Journeys --> Shared
    Journeys --> AdminShared
    Journeys --> CliShared
    Journeys --> Repo
```

An arrow points from a project to a project it references. The suites also reference the Testiny provider and the review library, which the diagram leaves out. The CLI suite takes the repository provider for its pilot, the journey suite for its case files, and the admin suite for the journeys' case files that its narration checks read; a suite that keeps recordings in Azure takes the blob store. No suite references another suite.

### A sketch

The sketch shows the shape of a data-driven test, on a hypothetical test of the admin suite. It is not compiled, and its names are proposals.

`Tests/Configurations/ConfigurationExportTests.json`, embedded next to the class:

```json
{
  "Export_InFormat_ShowsTheValues": [
    { "$name": "flat", "format": "flat" },
    { "$name": "yaml", "format": "yaml", "$labels": [ "Smoke" ], "$case": 1240 },
    { "$name": "env", "format": "env", "$skip": "An example of a skipped variant" }
  ]
}
```

The test:

```csharp
public sealed record ExportModel(string Format);

public sealed class ConfigurationExportTests : PlatformTest
{
    // JsonModels reads the class's embedded JSON and yields one TestDataRow<ExportModel> per model:
    // DisplayName "Export_InFormat_ShowsTheValues(flat)", Categories from $labels, Skip from $skip.
    public static IEnumerable<TestDataRow<ExportModel>> Formats()
        => JsonModels.Read<ExportModel>(typeof(ConfigurationExportTests), nameof(Export_InFormat_ShowsTheValues));

    [Test]
    [TestCase(1234)]  // the case of every variant without a $case: flat and env; yaml reports to 1240
    [MethodDataSource(nameof(Formats))]
    public async Task Export_InFormat_ShowsTheValues(ExportModel model)
    {
        await Step(1, "Open the configuration of the responsibility");
        // ...
        await Step(2, "Export it in the chosen format");  // constant titles: the narration is checked against the case
        // ... uses model.Format
    }
}
```

`TestDataRow<T>` and its `DisplayName`, `Skip` and `Categories` are TUnit 1.78 API. `JsonModels` and `$case` are the new code. The rules come from the prototype, plus `$case` from [decision 2](#decisions); the [Phase 1 spec](specs/2026-12-19%20Scenario%20Models%20as%20Data.md) has them in full:

- The file is named after the class, lies next to it and is embedded without `DependentUpon`, so its resource name is the class's full name plus `.json`. With `DependentUpon`, as the prototype does it, MSBuild names the resource after the first type of the `.cs` file and drops `.json`.
- The models are keyed by method name.
- `$name` is required, so a variant's identity does not depend on its position.
- Every model is validated when the tests are discovered, and an unknown property fails the method's test.
- `$case` is optional. A variant without it reports to the method's `[TestCase]`. A variant with it reports to that case instead, never to both, so a narrated variant still links one case, which must have the steps of the method's narration.

## Roadmap

Each phase starts with a spec under the documentation workflow of `main`, in the `specs/` folder of the affected area's docs.

| Phase | Content | Done when |
|---|---|---|
| 0. Decide | Answer the open decisions, and do not merge `feature/nHolistic` | Done on 2026-12-18: see [Decisions](#decisions) |
| 1. Scenario models | [The spec](specs/2026-12-19%20Scenario%20Models%20as%20Data.md), written on 2026-12-19. The model reader in `Runtime` and `JsonModels` in `Runtime.TUnit`, with unit tests. The optional `$case`, read by `TestIdentityFactory` and by the CLI's catalogue check. The pilot in the CLI suite: the three restore cases of the schemas (SCH-TYP-06, SCH-ANN-06 and SCH-DSC-06) become the variants of one method. The admin suite gets a check that refuses JSON models until its narration checks, recording selector and freshness check read them | The pilot runs in CI and reports to Testiny, each variant to its own case |
| 2. Test management providers | [The spec](specs/2026-12-19%20Test%20Management%20Providers.md), written on 2026-12-19. One list of providers with capabilities (report a run, read a case, publish and read recordings), so a system no longer poses as a reporter. Recording sets named in `Abstractions`, and recording stores: a folder in `Runtime`, Azure Blob in a new package. Repository mode in a new package: one markdown file per case in folders that mirror `Tests/`, ids and aliases, a check of the files. The tools stop calling Testiny directly. The pilot: the CLI suite's Schemas area, next to Testiny | A recording run of the Schemas area publishes to Testiny and to the folder store, the player opens a set from the folder, and the admin suite's tools run unchanged through the contracts |
| 3. Development guide | [The spec](specs/2026-12-19%20tHolistic%20Development%20Guide.md), written on 2026-12-19. A guide in `guide/`, a chapter per topic, which explains every concept of the platform with an example: excerpts of real code, checked by a test, or sketches for the phases still to come. It starts after Phases 1 and 2, so that it shows their code | Every concept of the spec's table has its section with an example, and the check of the excerpts passes |
| 4. Plan artifact | [The spec](specs/2026-12-21%20The%20Plan%20of%20a%20Run.md), written and implemented on 2026-12-21 ([review](specs/reviews/2026-12-21%20Phase%204%20of%20tHolistic%2C%20The%20Plan%20of%20a%20Run.md)). A hook in `Runtime.TUnit`, before the first test, writes `plan.json` through `Runtime` (tests, case ids by system, categories, parallel constraints, the filter, the data seed) into the run's artifacts, next to `results.jsonl`, also in a run without a target. `Execution:ComparePlan` logs how a run's plan differs from another one, and a variant's recording set has the variant in its name | Two runs of the same commit give the same plan, and the guide's chapter 11 shows it |
| Input and output models | [The spec](specs/2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md), written on 2026-12-20, and [its corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md), written on 2026-12-21, implemented on 2026-12-22 ([review](specs/reviews/2026-12-22%20Input%20and%20Output%20Models.md)). A row without a number, so the phases keep theirs, and tracked on 424-433 with Phases 4 to 6. Each attempt keeps `input.json` (the declared model with `$shared` merged, its placeholders and the facts of the run) and `output.json` (what each step observed: the runs of `sform`, the snapshots of the page, values), in the run's artifacts and in its recording set. `Record-Tests.ps1` and the CLI workflow show how the output differs from the newest published set on the branch's history, and the player has a tab Model | The unit tests of the libraries, the checks and self tests of both suites and the player's tests pass; a preview of the area Annotations has both files for each test and the column Output; a second preview of the same commit has no change, or the review names each one left; the admin suite's `recording` profile turns the snapshots on, or the review says why not |
| 5. Step libraries and keyed fixtures | [The spec](specs/2026-12-21%20Step%20Libraries%20and%20Keyed%20Fixtures.md), written on 2026-12-21 and implemented on 2026-12-22 ([review](specs/reviews/2026-12-22%20Phase%205%20of%20tHolistic%2C%20Step%20Libraries%20and%20Keyed%20Fixtures.md)). Business actions that both suites use move into step classes in `Automation.Shared`: the first, `OrganizationSteps`, creates the disposable projects of both suites, and `StepClassTests` checks that a step class never narrates. Read-only setups are shared by key: `SharedFixture` sets one up once per run in a scope of its own, and the CLI suite's `annotation-queries` serves cases 251 to 255 | Both suites use the shared steps, and the guide's chapter 12 shows them |
| 6. Journeys | [The spec](specs/2026-12-21%20Journeys.md), written on 2026-12-21 and implemented on 2026-12-22 ([review](specs/reviews/2026-12-22%20Phase%206%20of%20tHolistic%2C%20Journeys.md)). The HTTP client of a test scope, `TestScope.CreateHttpClient`, keeps each call as an observation of the output model (the kinds `http` and `mcp`). The admin suite's page objects, data, sign-in and target check move to `UI.Admin.Automation`, and the CLI suite's `sform` runner to `Cli.Automation`, so no suite references another. The journey suite `Journeys.AutomationTests` crosses the admin UI, `sform` and the API in one scenario, on the step classes of Phase 5 and the admin suite's users; its first journey, JRN-CFG-01, passed against the local platform. Its workflows: `Platform.Journeys.AutomationTests` by hand, against a deployed target or the platform started in the job, and `Platform.Journeys.AutomationTests-checks` on pull requests. Left after the merge: the owner creates the environment `test.42.Platform.Journeys.AutomationTests` with its secrets, and runs the workflow with `local_platform` once | The first journey runs in CI, and the guide's chapter 13 shows it. The guide's part is done; the first run in CI waits for the owner's steps |
| 7. Retire the prototype | The docs moved to `docs/Libraries/Testing/UI.Automation/` on 2026-12-19, on branch `feat/424-432-tHolistic`. Done on 2026-12-19: the tag `archive/tholistic-prototype` on `aa5196f3f`, pushed; the prototype pages' paths point to the tag; the `tHolistic/` entry of `CLAUDE.md` reworded; `feature/nHolistic` deleted locally and on `origin` | Only the tag refers to the prototype |

Phase 7 does not depend on Phases 1–6, so it can run at any time once the docs are on `main`. Each phase from 4 on finishes its chapter of the guide.

## Risks

| Risk | Mitigation |
|---|---|
| A variant's results map to the wrong Testiny case | A variant reports to its `$case`, or else to the method's `[TestCase]`, never to both. The CLI's catalogue check gives each variant a row and compares its `$case` with the row's Testiny id |
| A variant's own case does not match the narration | The CLI suite has no narration check: the pilot's step titles name the kind, as each case's steps do. The admin suite's narration checks compare the method's narration with every case that its variants report to |
| A change of a test's models does not select the test for a new recording | The recording selector and the freshness check of the admin suite take each variant with the hash of its model (`ScenarioVariant.ModelHash`), and `ScenarioModelsCheck` refuses a model file that does not match its test. The CLI suite records on demand only |
| A change in a shared project does not select the tests that use it for a new recording | The recording selector compares the declarations of every folder of `RecordingSelector.SourceFolders`, `Automation.Shared` among them, and takes the tests that reach a changed one through a graph of bound symbols. `SourceGraphTests` keeps the folders and the paths of the freshness check's workflow in step. A project that step libraries or page objects move to joins the list: since Phase 6 the list is the admin suite, `UI.Admin.Automation` and `Automation.Shared`. The CLI suite and the journeys record on demand only, so `Cli.Automation` is not on it |
| The docs point to code that is gone | The docs link to the tag, not to the branch |
| Models drift away from the code | Validate the models against the record at discovery, and fail on unknown properties |
| Step libraries hide what a test does | Keep them thin; the test keeps its `Step(n, "…")` narration. `StepClassTests` (the admin suite's `Checks`) fails on a call of `Step` or `StepAsync` in a step class of `Automation.Shared`, `UI.Admin.Automation`, `Cli.Automation` or one of the three suites |
| Journeys are slow and use more BrowserStack sessions | They are a suite of their own, `Journeys.AutomationTests`: every journey has the category `Journey` and `[ParallelLimiter<JourneyLimit>]`, which runs `Journeys:MaxParallel` journeys at a time (1 by default), and on BrowserStack never more than `BrowserStack:MaxParallelSessions` |
| The journeys and the admin suite take the same users at the same time | The journeys lease the admin suite's pool of eight users, so the two suites never run against one target at the same time. The journeys' workflow and the admin suite's workflow against a deployed target share the concurrency group `ui-admin-automation-target`, and the journey page says so in its first section |
| A link meant for one system is taken by another | A repository reference such as `SCH-TYP-06` is not a Testiny id, so Testiny leaves it out, and `NormalizeCaseId` returns null for it. The check of the case files refuses a duplicate id or alias |
| The recordings of a case end up in two places and differ | The tools read only the case system (`Reporting:CaseSystem`). The pilot publishes to both from one run, so both get the same set |
| The store's secrets leak | A connection string comes only from user secrets or a `UITESTS_` variable, and the settings' redaction learns the word ConnectionString and masks the query of a container URL. In CI the blob store signs in with a role instead |
| The guide drifts from the code | Its examples are excerpts that a test compares with the code, and a sketch of a finished phase fails that test |

## Licences

Option B uses none of the prototype's packages. For Options A and C, two of them matter:

- **MediatR** 12.x, the version the prototype pins, is Apache-2.0. From version 13, MediatR has a dual licence, RPL-1.5 or commercial, with a free Community edition for organizations under USD 5 million of revenue. Sources: [the announcement](https://github.com/LuckyPennySoftware/MediatR/discussions/1123), [the commercial editions](https://www.jimmybogard.com/automapper-and-mediatr-commercial-editions-launch-today/), [an overview from 2026](https://startdebugging.net/2026/05/mediatr-vs-plain-service-classes-in-2026/), [the NuGet package](https://www.nuget.org/packages/mediatr).
- **Metalama**, declared but unused, became open source under MIT with version 2025.1. The pinned 2024.2 predates that. Sources: [Metalama goes open source](https://postsharp.net/blog/metalama-open-source), [Metalama 2025.1](https://blog.postsharp.net/metalama-2025-1), [open-source pricing](https://postsharp.net/metalama/pricing/open-source).

## Decisions

The four open decisions were answered on 2026-12-18. They settle the open points of Option B. The decisions of Phase 1, taken on 2026-12-19 (the pilot, the CLI suite only with a check in the admin suite, no Linear issue of its own), are in [its spec](specs/2026-12-19%20Scenario%20Models%20as%20Data.md#decisions). Four more were taken on 2026-12-19, when test management and the guide joined the plan; the work is tracked in Linear as [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test).

Two decisions on the narration were taken on 2026-12-19, for Phase 5. They are tracked on [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed). Two on the input and output models of a test were taken on 2026-12-20. [Their spec](specs/2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md) and [its corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md) came before the code, and the models are the roadmap's row without a number between Phases 4 and 5. Four more were taken on 2026-12-20, on what tHolistic offers a team with tests that already exist: the levels of adoption, the prerequisites of a test, the format of its model in every language, and the 2S Platform's format for a state. A fifth, on the same day, settled which languages get a toolkit.

| Decision | Answer | What follows |
|---|---|---|
| 1. Name and place | Extend the existing `Runtime` and `Runtime.TUnit` libraries | No new package for the layer. The model reader and the `plan.json` writer go into `Runtime`; `JsonModels`, `$case` and the plan hook go into `Runtime.TUnit` (see [Where the code goes](#where-the-code-goes)). A sixth library, `42.Testing.UI.Automation.Scenarios`, and libraries under `src/tHolistic/` that keep the name were the alternatives |
| 2. Variants and Testiny | Shared by default, plus an optional case per variant | Every variant of a method reports to the method's `[TestCase]`. A variant whose model names a `$case` reports to that case instead. `TestIdentityFactory` and the suites' checks of case links change. The Testiny reporter does not, because it already sets a case to the worst result of all the tests that link it |
| 3. Journeys | Yes, after the step libraries | Decided as Phase 4; since 2026-12-19 it is Phase 6, because test management and the guide came in as Phases 2 and 3. A journey suite under `src/Platform/`, on the step libraries of Phase 5 |
| 4. The prototype | Tag its last commit, then delete the branch once these docs are on `main` | `aa5196f3f` gets a tag (proposed: `archive/tholistic-prototype`), and the prototype pages point to the tag. `feature/nHolistic` is then deleted locally and on `origin` (Phase 7). Done on 2026-12-19, at the owner's request before the docs reached `main`: the tag is `archive/tholistic-prototype` |
| 5. tHolistic and the packages (2026-12-19) | tHolistic is the platform's name in the docs, in Linear and in the branch | The code stays in `42.Testing.UI.Automation.*`, and its contracts grow. [tholistic.md](tholistic.md) describes the platform. New `42.Testing.tHolistic.*` packages, or renaming the existing ones, were the alternatives |
| 6. Test management (2026-12-19) | A strong abstraction, with Testiny as the only external system for now, plus repository mode | Phase 2: the cases as markdown files in the repository, and the recordings in a folder or an Azure Blob container ([spec](specs/2026-12-19%20Test%20Management%20Providers.md)) |
| 7. Cases in the repository (2026-12-19) | One file per case, with front matter and numbered steps, in folders that mirror `Tests/`, and an index page per suite | One catalogue per suite with a structured steps section per case was the alternative |
| 8. The roadmap and the docs (2026-12-19) | Test management is Phase 2, right after the scenario models; the later phases move down. The docs go to `docs/Libraries/Testing/UI.Automation/`, without a sub-folder, on a branch from `main` | The guide became Phase 3, so the plan, the step libraries, the journeys and the retirement are Phases 4 to 7. The prototype's pages are named `tholistic-prototype*.md` there, because the folder's `readme.md` is the libraries' reference |
| 9. The number of a step (2026-12-19) | `Step(n, "…")` stays: `n` is the number of the step in the linked case, not a counter. Steps are never numbered automatically | Automatic numbering by position would tie the code to the case by order alone. It breaks a step done in a loop or chosen by the data, and code moved in a refactoring would take the case's expected results with it, with nothing to say so. The guide explains it in [chapter 03](guide/03-browser-tests.md#steps-and-because). The Phase 5 spec writes it down as a rule: a step class never calls `Step`, and `StepClassTests` checks it |
| 10. Shared actions of several steps (2026-12-19) | A step class has one method per step, and the test narrates each step before it calls that method | Rejected: a method that narrates its steps from a first number the test passes in (`Step(first++, "…")`), which the narration checks cannot read and which ties the cases to the order of its code; and narrated blocks with numbers relative to the block, which hide the case's steps from the test. See the guide's [chapter 12](guide/12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test) |
| 11. The input model (2026-12-20) | A test's JSON model holds its parameters and its data: the annotations, schemas and configurations the test creates, with placeholders such as `<rst>` for generated keys. The expected results stay in the code's checks | The run keeps the **resolved input** as an artifact: the model as declared, the value each placeholder took from the run's seed, and the run's target, project and user (a hash). The model holds no logic, so it never becomes a second test language. Rejected: expected values in the model (a third place for an expectation, beside the case and the checks), and parameters only, as in Phase 1 |
| 12. The output model (2026-12-20) | Each attempt of a test builds an **output model**, an artifact apart from the immutable input. It is filled automatically from what the framework sees (each `sform` run, HTTP and MCP calls, the ARIA snapshot of a page at the end of each step) and by an explicit `Observe("name", value)`. It is shown, never asserted | It is keyed by the case's steps and by stable names, never by positions. Generated values are written back as their placeholders, and everything is redacted. A pull request shows its difference from the base beside the comparison of the recordings, and the QA review can summarize it. A change of the output never fails a test: the checks in the code decide that. Rejected: failing until someone approves a new output, which at AI speed teaches people to approve without reading, and pinned fields that fail |
| 13. The levels of adoption (2026-12-20) | Five levels. Each adds one thing to the tests and unlocks one benefit the team can see: **0** a recording with no change to the tests, **1** case links, **2** `Step(n, "…")` for each step of the case, **3** the input model, **4** declared prerequisites. They structure the docs, the toolkits and a migration report | tHolistic is an evidence layer over existing tests first, and a method second: level 0 never needs the method. The plan of a run (Phase 4) reports each test's level and its next step, so the migration path is a report the team reads. Phase 4 gives the facts and not the level, because level 2 is not known before the test runs, and level 4 does not exist yet: `cases` shows level 1, and `variant` level 3 (with `model` once the input models are there); the report of the levels reads the plan with the recordings and the source, and is later work ([the spec](specs/2026-12-21%20The%20Plan%20of%20a%20Run.md#7-the-levels-of-adoption)). A test at level 0 has no case, so it is compared with the last recording of the same test, in sets keyed by the test (`test-<key>-…` of [the contract sketch](tholistic-contract.md#1-the-test-identity)). The five levels replace the three of [the investigation](tholistic-languages.md#the-three-levels-of-integration) and the contract sketch. Rejected: keeping three levels, and one recommended way adopted test by test with no levels |
| 14. The prerequisites of a test (2026-12-20) | The input model declares the **state** a test needs before its first step: data, users and their roles, configuration and feature flags, and time. The target's settings choose how it is created: through the API by default, or into the database where the product offers a loader built on its own persistence code | The same test runs unchanged against a deployed target (the API) and locally on an emulator (the database). The UI creates data only when creating it is what the case checks. The **environment** (the target, the browser, the user pool, the credentials) stays in the settings, and the resolved input records it. Tests depend on states, never on other tests: a shared state that tests only read has a name and one definition (Phase 5's keyed fixtures), and a state a test changes goes into a disposable project. So the graph of tests and states can be drawn from the files. Rejected: each test choosing its way, and the model naming the way for each state |
| 15. The format of a model (2026-12-20) | JSON with comments in every language, with a JSON Schema generated from each model type for the editors | Tools read the models without running any code: the plan of a run, the graph of tests and states, the sync with the case system. The input artifact is JSON in every language too. The toolkits of other languages read JSON models as well, unlike the investigation's "Level 3 outside .NET". Rejected: typed data modules per language (TypeScript objects, Python dataclasses) with JSON only as the artifact, and both |
| 16. The 2S Platform's format for a state (2026-12-20) | DbCreator's data sets: a folder in the view export's format with `set.json`, and the optional `annotations.jsonl`, `key-values.json` and `project-settings.json` ([data sets](../../../Platform/Storyteller/data-sets.md)) | One format with two loaders. Into the database, `2sInitDb seed --path` loads all of it today. Through the API, `sform story import` loads the documents, `sform story kv import` the pairs, and the project's settings have their own command; the generated lines of `annotations.jsonl` have no loader through the API yet. A set carries no accounts or roles, so the users and roles of a state stay with the user pool. tHolistic defines the outer structure (named states, keys, placeholders, when a state is set up, what the run records), and the product defines its data and its loaders. Rejected: a new state format of the test suites |
| 17. The languages (2026-12-20) | The toolkits are .NET, JavaScript with TypeScript (one package with types) and Python. Java is a later language | The guide, its checked examples and the contract cover these three. Java stays in [the investigation](tholistic-languages.md) (a JUnit 5 extension) for after them. Rejected: removing Java from the investigation, and Java as a fourth toolkit now |
