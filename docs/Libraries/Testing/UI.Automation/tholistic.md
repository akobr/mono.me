# tHolistic

tHolistic is the testing platform of the 2S Platform: the `42.Testing.UI.Automation.*` libraries, the suites built on them, and the tools around the suites. It tests a deployed product from the outside, through its admin UI and its command line, and it keeps evidence of each run: results, artifacts, narrated recordings and their QA reviews. Its goal is to validate a change robustly and deterministically, whether a person or an agent wrote it.

The name comes from a prototype on `feature/nHolistic`. The platform keeps the prototype's ideas, not its engine: it runs on TUnit and on the libraries that `main` already has. [tholistic-plan.md](tholistic-plan.md) explains that choice.

## What tHolistic is, and what it is not

- **It is a name, not a package.** The code stays in `42.Testing.UI.Automation.*`, and the platform grows by growing those packages' contracts.
- **It runs on one engine.** TUnit on Microsoft.Testing.Platform plans and runs the tests. tHolistic adds the session, the scope of a test, the case links, the reporting, the recordings and the checks.
- **It is not tied to one test management tool.** The libraries talk to test management through contracts. Testiny is the only external tool today, and repository mode, with the cases as markdown files and the recordings in a store of their own, is planned ([Phase 2](specs/2026-12-19%20Test%20Management%20Providers.md)).

## Principles

| Principle | What it means in practice |
|---|---|
| A case is the contract | Every test links the case it automates with `[TestCase]`, and a variant of a test with `$case`. The case's steps are what the test must do, and the catalogue check and the narration checks keep the two in step |
| A test tells what it does | `Step(n, "…")` starts step `n` of the case. The recording shows it as a chapter, and the QA review judges each step against its expected result |
| Evidence over trust | A run leaves `results.jsonl`, artifacts, recordings and reviews. A recording is checked against the source of its test |
| Determinism | Ids are stable across runs, data comes from the run's seed, and a variant of a test has an identity that does not depend on its position |
| Data next to the test | A family of tests becomes one method with its variants in JSON, `<Class>.json` next to the class ([Variants from JSON models](readme.md#variants-from-json-models), from [Phase 1](specs/2026-12-19%20Scenario%20Models%20as%20Data.md)) |
| Behind contracts | Test management, recording stores, browser providers, sign-in flows and reviewers are providers that a suite registers |

## The layers

```mermaid
flowchart TB
    subgraph Libraries["src/Libraries/Testing"]
        Abs["UI.Automation.Abstractions<br/>contracts and records"]
        Rt["UI.Automation.Runtime<br/>settings, session, scope, users, data,<br/>JSON models, reporting, recording, folder store"]
        RtT["UI.Automation.Runtime.TUnit<br/>the TUnit adapter"]
        Testiny["UI.Automation.Reporting.Testiny"]
        Repo["UI.Automation.Reporting.Repository<br/>planned, Phase 2"]
        Blob["UI.Automation.Storage.AzureBlob<br/>planned, Phase 2"]
        Review["UI.Automation.Review.Anthropic"]
    end
    subgraph Platform["src/Platform"]
        Shared["Automation.Shared"]
        Admin["UI.Admin.AutomationTests"]
        Cli["Cli.AutomationTests"]
    end
    Tools["Tools: Record-Tests.ps1, the CI checks,<br/>the recording player and its helper"]
    Rt --> Abs
    RtT --> Rt
    Testiny --> Abs
    Repo --> Abs
    Blob --> Abs
    Review --> Abs
    Shared --> Rt
    Admin --> RtT
    Admin --> Shared
    Cli --> RtT
    Cli --> Shared
    Admin --> Testiny
    Cli --> Testiny
    Admin --> Review
    Cli --> Review
    Tools -.->|"runs and reads"| Admin
```

A solid arrow points from a project to a project it references; a suite references the providers it registers in its `IUiAutomationSetup`. The dotted arrow: the tools run the admin suite and read its sources and recordings.

| Package | Role |
|---|---|
| `42.Testing.UI.Automation.Abstractions` | `[TestCase]`, the records of a run, and the contracts: reporters, case sources, recording publishers, reviewers |
| `42.Testing.UI.Automation.Runtime` | Engine-neutral: settings, `IUiAutomationSetup`, `AutomationSession`, `TestScope`, browsers, the user pool, seeded data, artifacts, the reporting dispatcher, the recording mode, the reader of the tests' JSON models (`ScenarioModels`) |
| `42.Testing.UI.Automation.Runtime.TUnit` | The TUnit adapter: `UiTest`, `AutomationTest`, the session hooks, the attributes, `JsonModels` (the variants as TUnit's data rows) and the identity of a test, a variant's included |
| `42.Testing.UI.Automation.Reporting.Testiny` | Testiny: run reports, case steps and recordings |
| `42.Testing.UI.Automation.Review.Anthropic` | The QA review of recordings with Claude |
| `42.Testing.UI.Automation.Reporting.Repository` | Planned: cases as markdown files in the repository |
| `42.Testing.UI.Automation.Storage.AzureBlob` | Planned: a recording store in an Azure Blob container |

[readme.md](readme.md) is the reference of the libraries: every setting, attribute and contract.

## Test management

A test management system is where the cases are kept. Its provider offers what the system can do:

| Capability | Testiny | Repository, planned |
|---|---|---|
| Report a run | A Testiny test run | A run summary in the recording store, optional |
| Read a case: title, link, steps | The Testiny case | One markdown file per case, in folders that mirror `Tests/` |
| Publish a recording | Attachments of the case | The recording store: a folder or an Azure Blob container |
| Read recordings back | The case's attachments | The recording store |

The [Phase 2 spec](specs/2026-12-19%20Test%20Management%20Providers.md) has the contracts, the case file and the tools that stop calling Testiny directly.

## Roadmap

| Phase | Content | State |
|---|---|---|
| 1 | [Scenario models as data](specs/2026-12-19%20Scenario%20Models%20as%20Data.md) | Implemented: the model reader, `JsonModels`, the identity of a variant, the CLI pilot (`SchemaRestoreTests`) with its catalogue check, and the admin suite's guard ([review](specs/reviews/2026-12-19%20Phase%201%20of%20tHolistic%2C%20Scenario%20Models.md)). Done once the pilot has run in CI and reported each variant to its own Testiny case |
| 2 | [Test management providers](specs/2026-12-19%20Test%20Management%20Providers.md) | Spec written |
| 3 | [The development guide](specs/2026-12-19%20tHolistic%20Development%20Guide.md) | Spec written |
| 4 | The plan of a run | Planned |
| 5 | Step libraries and keyed fixtures | Planned |
| 6 | Journeys across the admin UI, `sform` and the API | Planned |
| 7 | Retire the prototype | Planned |

[tholistic-plan.md](tholistic-plan.md#roadmap) has each phase with its "Done when". The work is tracked in Linear as [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test).

## Pages

| Page | Content |
|---|---|
| [tholistic-plan.md](tholistic-plan.md) | How the prototype's ideas join the libraries: options, mapping, roadmap, risks and decisions |
| [specs/](specs/) | The specs of the phases, with the earlier specs of the libraries |
| [readme.md](readme.md) | The reference of the libraries |
| [tholistic-prototype.md](tholistic-prototype.md) | The prototype on `feature/nHolistic`, and its pages: concepts, architecture, writing tests, status and its fit for the suites |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`, `docs/Platform/Cli.AutomationTests/automation-tests.md` | The suites: how to run, configure and write their tests |

The development guide comes with Phase 3, in `guide/`.
