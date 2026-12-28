# tHolistic

tHolistic is the testing platform of the 2S Platform: the `42.Testing.UI.Automation.*` libraries, the suites built on them, and the tools around the suites. It tests a deployed product from the outside, through its admin UI, its command line and its API, alone or in journeys that cross them, and it keeps evidence of each run: results, artifacts, the input and output models of each attempt, narrated recordings and their QA reviews. Its goal is to validate a change robustly and deterministically, whether a person or an agent wrote it.

The name comes from a prototype, kept as the tag `archive/tholistic-prototype` (commit `aa5196f3f`, the last of the branch `feature/nHolistic`, which was deleted on 2026-12-19). The platform keeps the prototype's ideas, not its engine: it runs on TUnit and on the libraries that `main` already has. [tholistic-plan.md](tholistic-plan.md) explains that choice.

To learn the platform, start with [the development guide](guide/readme.md): it explains each concept, from the problem it solves to a test of the suites that uses it, and its index of concepts leads to the reference.

## What tHolistic is, and what it is not

- **It is a name, not a package.** The code stays in `42.Testing.UI.Automation.*`, and the platform grows by growing those packages' contracts.
- **It runs on one engine.** TUnit on Microsoft.Testing.Platform plans and runs the tests. tHolistic adds the session, the scope of a test, the case links, the reporting, the recordings and the checks.
- **It is not tied to one test management tool.** The libraries talk to test management through contracts ([Phase 2](specs/2026-12-19%20Test%20Management%20Providers.md)). Testiny is the only external tool today. Repository mode keeps the cases as markdown files and the recordings in a store of their own, a folder or an Azure Blob container; the CLI suite's Schemas area runs it next to Testiny.

## Principles

| Principle | What it means in practice |
|---|---|
| A case is the contract | Every test links the case it automates with `[TestCase]`, and a variant of a test with `$case`. The case's steps are what the test must do, and the catalogue check and the narration checks keep the two in step |
| A test tells what it does | `Step(n, "…")` starts step `n` of the case. The recording shows it as a chapter, and the QA review judges each step against its expected result |
| Evidence over trust | A run leaves its plan (`plan.json`), `results.jsonl`, artifacts, recordings and reviews, and each attempt what it was given (`input.json`) and what the product answered (`output.json`). A recording is checked against the source of its test, and an output model against its base: a pull request shows what changed in the product's answers, which never fails a test |
| Determinism | Ids are stable across runs, data comes from the run's seed, and a variant of a test has an identity that does not depend on its position. Two runs of one commit write the same plan, so two plans compare test by test. Generated values become placeholders in the output models, so two runs of one commit give the same outputs |
| Data next to the test | A family of tests becomes one method with its variants in JSON, `<Class>.json` next to the class, and a single test keeps its data there as one variant ([Variants from JSON models](readme.md#variants-from-json-models), from [Phase 1](specs/2026-12-19%20Scenario%20Models%20as%20Data.md)). A model holds the data the test creates, with placeholders for the keys it generates, and no expected results |
| Behind contracts | Test management, recording stores, browser providers, sign-in flows and reviewers are providers that a suite registers |

## The layers

```mermaid
flowchart TB
    subgraph Libraries["src/Libraries/Testing"]
        Abs["UI.Automation.Abstractions<br/>contracts and records"]
        Rt["UI.Automation.Runtime<br/>settings, session, scope, users, data,<br/>JSON models, input and output models,<br/>reporting, recording, folder store"]
        RtT["UI.Automation.Runtime.TUnit<br/>the TUnit adapter"]
        Testiny["UI.Automation.Reporting.Testiny"]
        Repo["UI.Automation.Reporting.Repository<br/>cases as files, recordings in the store"]
        Blob["UI.Automation.Storage.AzureBlob<br/>a recording store"]
        Review["UI.Automation.Review.Anthropic"]
    end
    subgraph Platform["src/Platform"]
        Shared["Automation.Shared"]
        AdminShared["UI.Admin.Automation<br/>page objects, sign-in, target check"]
        CliShared["Cli.Automation<br/>the sform runner"]
        Admin["UI.Admin.AutomationTests"]
        Cli["Cli.AutomationTests"]
        Journeys["Journeys.AutomationTests"]
    end
    Tools["Tools: Record-Tests.ps1, the CI checks,<br/>the recording player and its helper"]
    Rt --> Abs
    RtT --> Rt
    Testiny --> Abs
    Repo --> Abs
    Blob --> Abs
    Review --> Abs
    Shared --> Rt
    AdminShared --> RtT
    AdminShared --> Shared
    CliShared --> Rt
    CliShared --> Shared
    Admin --> RtT
    Admin --> Shared
    Admin --> AdminShared
    Cli --> RtT
    Cli --> Shared
    Cli --> CliShared
    Journeys --> RtT
    Journeys --> Shared
    Journeys --> AdminShared
    Journeys --> CliShared
    Journeys --> Repo
    Admin --> Repo
    Admin --> Testiny
    Cli --> Testiny
    Cli --> Repo
    Admin --> Review
    Cli --> Review
    Tools -.->|"runs and reads"| Admin
```

A solid arrow points from a project to a project it references; a suite references the providers it registers in its `IUiAutomationSetup` (the admin suite also references the repository provider, for the journeys' case files in its narration checks). No suite references another: what drives a surface is in its shared project. The dotted arrow: the tools run the admin suite and read its sources and recordings.

| Package | Role |
|---|---|
| `42.Testing.UI.Automation.Abstractions` | `[TestCase]`, the records of a run, and the contracts: the test management provider (`ITestManagementProvider`) with its reporters, case sources, recording publishers and recording sources; the names of recording sets; the recording store (`IRecordingStore`); reviewers |
| `42.Testing.UI.Automation.Runtime` | Engine-neutral: settings, `IUiAutomationSetup`, `AutomationSession`, `TestScope`, browsers, the user pool, seeded data, artifacts, the reporting dispatcher, the plan of a run (`plan.json`) and its comparison, the set-up of a shared fixture in a scope of its own, the case system (`Reporting:CaseSystem`), the recording mode, the recording store of `Recording:Store` with the folder store, the reader of the tests' JSON models (`ScenarioModels`), the input and output models of an attempt (`PlaceholderMap`, `OutputModel`) and their diff against a base (`OutputDiffReport`) |
| `42.Testing.UI.Automation.Runtime.TUnit` | The TUnit adapter: `UiTest`, `AutomationTest` (with `Placeholders`, `Fill`, `Observe` and `ObserveAsync`), the session hooks, which also write the plan of a run, the attributes, `JsonModels` (the variants as TUnit's data rows) and the identity of a test, a variant's included, and the base class of shared fixtures (`SharedFixture`) with its rules |
| `42.Testing.UI.Automation.Reporting.Testiny` | Testiny: run reports, case steps, and recordings published and read back |
| `42.Testing.UI.Automation.Reporting.Repository` | Repository mode: cases as markdown files in the repository, recordings and run summaries in the recording store, and the check of a suite's case files |
| `42.Testing.UI.Automation.Storage.AzureBlob` | A recording store in an Azure Blob container |
| `42.Testing.UI.Automation.Review.Anthropic` | The QA review of recordings with Claude |

[readme.md](readme.md) is the reference of the libraries: every setting, attribute and contract.

## Test management

A test management system is where the cases are kept. Its provider offers what the system can do:

| Capability | Testiny | Repository |
|---|---|---|
| Report a run | A Testiny test run | A run summary in the recording store, optional (`Reporting:Repository:Runs`) |
| Read a case: title, link, steps | The Testiny case | One markdown file per case, in folders that mirror `Tests/` |
| Publish a recording | Attachments of the case | The recording store: a folder or an Azure Blob container |
| Read recordings back | The case's attachments | The recording store |
| Canonical case ids | The digits of `1234` or `TC-1234` | The case file's id, such as `SCH-TYP-06` |

The tools around a suite read one of them, the case system (`Reporting:CaseSystem`), through the contracts instead of Testiny's client. The reference is the readme's [Test management](readme.md#test-management); the [Phase 2 spec](specs/2026-12-19%20Test%20Management%20Providers.md) has the design.

## Roadmap

| Phase | Content | State |
|---|---|---|
| 1 | [Scenario models as data](specs/2026-12-19%20Scenario%20Models%20as%20Data.md) | Implemented: the model reader, `JsonModels`, the identity of a variant, the CLI pilot (`SchemaRestoreTests`) with its catalogue check, and the admin suite's guard ([review](specs/reviews/2026-12-19%20Phase%201%20of%20tHolistic%2C%20Scenario%20Models.md)). The guard is gone: the admin suite's four tools read the JSON models, and `ScenarioModelsCheck` holds each model file to its test ([review of Shared Code and JSON Models in the Recording Tools](specs/reviews/2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md)). Every test of a case in that suite has a model with one variant, or says with `[NoInputModel]` why it has none: first three long tests ([review of 2026-12-25](specs/reviews/2026-12-25%20Checked%20Uploads%2C%20the%20Player%27s%20Fallback%20and%20Three%20Input%20Models.md)), then all of them ([review of 2026-12-28](../../../Platform/UI.Admin.AutomationTests/specs/reviews/2026-12-28%20Input%20Models%20of%20the%20Admin%20UI%20Tests.md)). Done once the pilot has run in CI and reported each variant to its own Testiny case |
| 2 | [Test management providers](specs/2026-12-19%20Test%20Management%20Providers.md) | Implemented: the provider contracts and the case system, the naming of recording sets, `Recording:Store` with the folder and Azure Blob stores, Testiny's recording source, repository mode, the CLI pilot (the Schemas area's 24 case files, their checks and the export from Testiny), the admin suite's tools through the case system, and the recording player's store sources ([review](specs/reviews/2026-12-19%20Phase%202%20of%20tHolistic%2C%20Test%20Management%20Providers.md)). Done once a recording run of the Schemas area has published each set to Testiny and to the folder store, and the player has opened one from the folder |
| 3 | [The development guide](specs/2026-12-19%20tHolistic%20Development%20Guide.md) | Implemented: [the guide](guide/readme.md) in `guide/`, sixteen chapters with an index of concepts, and its checks in the admin suite's category `Checks`: `GuideExcerptTests`, which compares every excerpt with its source and allows sketches only for the phases to come, and `GuideLinkTests`, which resolves every relative link and its anchor ([review](specs/reviews/2026-12-19%20Phase%203%20of%20tHolistic%2C%20the%20Development%20Guide.md)). Phase 4 finished chapter 11, Phase 5 chapter 12 and Phase 6 chapter 13 |
| 4 | [The plan of a run](specs/2026-12-21%20The%20Plan%20of%20a%20Run.md) | Implemented: `plan.json` in the run directory of every run that selects tests, with or without a target (built before the first test, with the end of the session as the fallback), the case ids by system, `Execution:ComparePlan`, which logs how a run's plan differs from the plan of another run, the variant in the name of a recording set with its publishers, run summaries and player, and chapter 11 of the guide as excerpts ([review](specs/reviews/2026-12-21%20Phase%204%20of%20tHolistic%2C%20The%20Plan%20of%20a%20Run.md)). Done once a run with a target has left its plan next to its `results.jsonl` |
| | [Input and output models](specs/2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md), with [its corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md) | Implemented, without a number of its own, between Phases 4 and 5: `input.json` and `output.json` of every attempt, the placeholders of a model and `Fill`, `$shared`, `Observe` and the snapshots of the page, the runs of `sform` observed by themselves, the output diff against the newest published set on the branch's history in `Record-Tests.ps1` and the CLI workflow, the Model tab of the player, and the model's hash in the plan. The admin suite's `recording` profile turns the snapshots on after a measurement of the area Annotations ([review](specs/reviews/2026-12-22%20Input%20and%20Output%20Models.md)). Left after the merge: a recording run of each suite in CI that publishes its models, and a pull request whose diff is against them |
| 5 | [Step libraries and keyed fixtures](specs/2026-12-21%20Step%20Libraries%20and%20Keyed%20Fixtures.md) | Implemented: the step class `OrganizationSteps` in `Automation.Shared`, through which both suites create their disposable projects, with the property `disposableProject` in one form, `<organization>.<project>`; the check that a step class never narrates (`StepClassTests`); the set-up of a shared fixture in a scope of its own (`AutomationSession.SetUpSharedAsync`, `SharedFixtureException`), the base class `SharedFixture` with its rules, and the adapter's integration tests in TUnit's own engine; the fixtures of each test in the plan of a run; the first fixture, `annotation-queries`, which cases 251 to 255 of the CLI suite read in `AnnotationQueryTests`; and chapter 12 of the guide as excerpts ([review](specs/reviews/2026-12-22%20Phase%205%20of%20tHolistic%2C%20Step%20Libraries%20and%20Keyed%20Fixtures.md)). Done once the first fixture has run against a target and its five cases are recorded |
| 6 | [Journeys](specs/2026-12-21%20Journeys.md) across the admin UI, `sform` and the API | Implemented: the HTTP client of a test scope (`TestScope.CreateHttpClient`), whose calls are observations of the output model of the kinds `http` and `mcp`; the page objects, the data, the sign-in and the target check of the admin UI in `UI.Admin.Automation` and the runner of `sform` in `Cli.Automation`, which records the path of `sform` itself, so no suite references another; the journey suite `Journeys.AutomationTests` with `JourneyTest`, `JourneyLimit` (`Journeys:MaxParallel`), the check of the target's API, case files of repository mode and its checks, and the first journey JRN-CFG-01, which passed against the local platform; the workflows `Platform.Journeys.AutomationTests` (by hand: a deployed target, or the platform started in the job) and `Platform.Journeys.AutomationTests-checks` (on pull requests); and chapter 13 of the guide as excerpts ([review](specs/reviews/2026-12-22%20Phase%206%20of%20tHolistic%2C%20Journeys.md)). Left after the merge: the owner's environment `test.42.Platform.Journeys.AutomationTests` with its secrets, and the first run in CI with `local_platform`, which makes the phase done |
| 7 | Retire the prototype | Done: the prototype's last commit is the tag `archive/tholistic-prototype`, the branch `feature/nHolistic` is deleted on `origin` and locally, and the prototype's pages and `CLAUDE.md` point to the tag |

[tholistic-plan.md](tholistic-plan.md#roadmap) has each phase with its "Done when". The work is tracked in Linear as [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test), and Phases 4 to 6 as [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed). A second review of Phases 4 to 6 found gaps in the masking of secrets, in the comparison of outputs and in the pipelines: [what was fixed](specs/reviews/2026-12-23%20Fixes%20of%20the%20Review%20of%20Phases%204%20to%206.md).

## Pages

| Page | Content |
|---|---|
| [guide/](guide/readme.md) | The development guide: each concept of the platform with an example, in reading order, and an index of concepts |
| [tholistic-plan.md](tholistic-plan.md) | How the prototype's ideas join the libraries: options, mapping, roadmap, risks and decisions |
| [tholistic-languages.md](tholistic-languages.md) | An investigation, not a plan: tHolistic for Playwright suites in TypeScript, JavaScript, Python and Java (a later language, by decision 17 of the plan), at the three levels of integration it started with (decision 13 of the plan replaces them with five levels of adoption), with the effort and the work of adding it to an existing project |
| [tholistic-contract.md](tholistic-contract.md) | A sketch for that investigation: the files between a capture package in any language and the core, which are the test identity, the run manifest (`run.jsonl`) and the event log (`events.jsonl`) |
| [specs/](specs/) | The specs of the phases, with the earlier specs of the libraries |
| [readme.md](readme.md) | The reference of the libraries |
| [tholistic-prototype.md](tholistic-prototype.md) | The prototype, in the tag `archive/tholistic-prototype`, and its pages: concepts, architecture, writing tests, status and its fit for the suites |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, `docs/Platform/Cli.AutomationTests/automation-tests.md`, `docs/Platform/Journeys.AutomationTests/automation-tests.md` | The suites: how to run, configure and write their tests |
