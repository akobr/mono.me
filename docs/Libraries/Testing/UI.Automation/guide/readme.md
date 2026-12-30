# The tHolistic development guide

This guide teaches **tHolistic**, the testing platform of the 2S Platform: the `42.Testing.UI.Automation.*` libraries in `src/Libraries/Testing/`, the three suites built on them, and the tools around the suites. It is for a developer or an agent who writes a test, runs one, or changes code that the tests check. It explains each concept from the problem it solves to a test that uses it, with the admin UI's suite (`src/Platform/UI.Admin.AutomationTests`) and the CLI's suite (`src/Platform/Cli.AutomationTests`) as its examples, and the journeys (`src/Platform/Journeys.AutomationTests`), which cross both surfaces and the API, in chapter 13. The code that drives each surface is in a shared project: `src/Platform/UI.Admin.Automation` (the admin UI's page objects) and `src/Platform/Cli.Automation` (the runner of `sform`), beside `src/Platform/Automation.Shared`.

The guide teaches, and the other pages keep their jobs. The guide links them instead of copying their tables:

| Page | What it is for |
|---|---|
| This guide | Learning: the problem, the concept, an example and the pitfalls of each concept |
| [readme.md](../readme.md) | The reference of the libraries: every package, setting, attribute and contract |
| [tholistic.md](../tholistic.md) | What the platform is, its principles and its roadmap |
| [The admin UI's tests](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md), [the CLI's tests](../../../../Platform/Cli.AutomationTests/automation-tests.md), [the journeys](../../../../Platform/Journeys.AutomationTests/automation-tests.md) | The rules and the runbook of each suite: its target, users, data, catalogue and CI |

## How to read it

Read chapters 01 to 06 in order before a first test: they take a test from its setup to a run of the tests you choose. Chapters 07 to 10 come next, once your tests link cases, report runs, record videos or run variants from data. Chapter 11 describes the plan of a run, which Phase 4 of the [roadmap](../tholistic-plan.md#roadmap) built, and chapter 12 the step classes and the shared fixtures of Phase 5. Chapter 13 describes the journeys of Phase 6. Read chapter 14 before you change code that the suites check, chapter 15 when you write a provider, and chapter 16 when a run fails and the message is all you have.

Every chapter has the same parts:

1. **What you will learn**, in two or three sentences.
2. **A section per concept**, with its parts in the same order:
   - **The problem.** What goes wrong without the concept.
   - **The concept.** What it is, in plain words.
   - **Example.** Code of the repository. Where a concept has several parts, its examples come with each part instead.
   - **What goes wrong.** The pitfalls and the messages that show them.
   - **Reference.** The sections of the reference and of the suites' pages.
3. **Try it.** Commands that run the examples. Each says what it needs. Most need nothing, some need the admin UI's mock build, a few need a target with secrets.
4. **Where to go next**, in the order of the guide.

Every concept has one home, the section listed in the [index](#index-of-concepts). Other chapters link that section instead of explaining the concept again.

### Examples that stay true

An example of C# or JSON is either an excerpt or a sketch.

- **An excerpt** is code of the repository. A marker before its fence names the source and the member, such as `<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Access/SignInTests.cs#SignInTests.SignIn_ShowsOrganizations -->`. A member of C# is `Name` or `Type.Name`, and a constructor is `Type.Type`. A C# excerpt is the declaration from its first attribute to its closing brace, without the comments above it. A name that several declarations share, such as overloads, cannot be excerpted: choose another member. A value of JSON is a path such as `$.Target` or `$.cases[0]`. Without a `#`, the excerpt is the whole file.
- **A sketch** is code that does not exist yet. Its marker names the phase that builds it, such as `<!-- sketch: Phase 7 -->`. Only a phase to come may have sketches, and today none is to come: Phases 1 to 6 are done, so the guide has no sketch. When a phase is done, its sketches become excerpts.

The plain test `GuideExcerptTests` (category `Checks`, no target) reads every chapter of this folder. It finds each member with Roslyn and compares the fence with the declaration, apart from the indentation. It compares a value of JSON as JSON. It fails on a fence of C# or JSON without a marker, and on a sketch of a phase that is done or not to come. Next to it, `GuideLinkTests` resolves every relative link of the chapters, and its `#anchor` by the headings of the page it links. CI runs both on a pull request that changes the guide, the suites, their case files or the packages. Run them after a change to the guide, or to code or a page that the guide quotes or links:

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"
```

When an excerpt fails, copy the declaration from the source again: from its first attribute to its closing brace, without the comments above it. A fence of a shell command, YAML, markdown or Mermaid needs no marker.

## Contents

| Chapter | What it teaches |
|---|---|
| [01 Overview](01-overview.md) | The packages, the engine-neutral runtime and its TUnit adapter, a run's session and a test's scope, what a suite writes itself, and the evidence a run leaves |
| [02 A first test](02-first-test.md) | The setup of a suite, the layers and profiles of the settings, the skip without a target, and the target check |
| [03 Browser tests](03-browser-tests.md) | `UiTest`, page objects, `Step` and `Because`, sign-in flows, the pool of users, the layouts, the mock target and the browser providers |
| [04 Tests without a browser](04-tests-without-a-browser.md) | `AutomationTest` and the CLI suite's runner of `sform`: its results, homes, terminal, fake editor and machines |
| [05 Test data](05-test-data.md) | The run's seed, generated values, and the rules that let runs share a target: data is kept, names are unique, a disposable project; the generated names as placeholders, and the fixed seed of recordings |
| [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md) | Categories, the tree node filter, the requirements of a test, parallel limits, retries and the Elementary set |
| [07 Cases and test management](07-cases-and-test-management.md) | Case links, the providers of test management systems and their capabilities, the case system, Testiny, repository mode, catalogues and their checks |
| [08 Reporting](08-reporting.md) | The reporter contract, the dispatcher and `results.jsonl`, replays, run names, unmapped tests and transient failures |
| [09 Recordings](09-recordings.md) | The recording mode, narration and its checks, terminal recordings, the input and output models, recording sets, publishing, recording stores, the player, the tools that pick what to record, the output diff, and the QA review |
| [10 Scenario models](10-scenario-models.md) | One test method for a family of cases, with its variants as data in JSON: the model file, shared data, `JsonModels`, a variant's identity and case, placeholders with `Fill`, and one long case with a model |
| [11 The plan of a run](11-the-plan-of-a-run.md) | `plan.json`, written before the first test, why the same commit gives the same plan, and comparing two runs with `Execution:ComparePlan` |
| [12 Step libraries and shared fixtures](12-step-libraries-and-shared-fixtures.md) | Business actions as step classes, fixtures shared by key, and the narration kept in the test |
| [13 Journeys](13-journeys.md) | Scenarios across the admin UI, `sform` and the API, the shared projects of the surfaces, the calls of the API as observations, and the limits of journeys |
| [14 Validating changes with tHolistic](14-validating-changes.md) | Why the tests are holistic, how to read the output diff of a pull request, what a person or an agent runs before a push, and what to read when a check fails |
| [15 Extending the platform](15-extending-the-platform.md) | Writing a provider: a test management system, a recording store, a reviewer, a browser provider, a sign-in flow, and testing it against fakes |
| [16 Troubleshooting](16-troubleshooting.md) | Skip reasons, the settings validator, failures of the whole run, blocked tests, the checks of the sources, reporting, the input and output models, and exit codes |

## Index of concepts

Each concept with its home in the guide and its section of the reference. A concept of a phase to come has the plan, [tholistic-plan.md](../tholistic-plan.md), where the reference has nothing yet.

| Concept | Guide | Reference |
|---|---|---|
| `$case`, `$labels`, `$name`, `$skip` | [10, The model file and its descriptors](10-scenario-models.md#the-model-file-and-its-descriptors) | [The file](../readme.md#the-file) |
| `$shared` and `$variants`, the data that variants share | [10, Shared data](10-scenario-models.md#shared-data) | [The file](../readme.md#the-file) |
| `[Area]` and `Area-` categories | [06, Categories](06-selecting-and-shaping-runs.md#categories) | [Attributes and filters](../readme.md#attributes-and-filters) |
| Artifacts | [01, The evidence of a run](01-overview.md#the-evidence-of-a-run) | [Artifacts](../readme.md#artifacts) |
| `AutomationSession` | [01, A session and a test's scope](01-overview.md#a-session-and-a-tests-scope) | [How a run works](../readme.md#how-a-run-works) |
| `AutomationTest` | [04, `AutomationTest`](04-tests-without-a-browser.md#automationtest) | [Tests without a browser](../readme.md#tests-without-a-browser-automationtest) |
| `Because("…")` | [03, Steps and `Because`](03-browser-tests.md#steps-and-because) | [Steps](../readme.md#steps) |
| Blocked tests | [16, Blocked tests](16-troubleshooting.md#blocked-tests) | [`Users`](../readme.md#users) |
| Browser providers, local and BrowserStack | [03, Browser providers](03-browser-tests.md#browser-providers-local-and-browserstack) | [Browser providers](../readme.md#browser-providers), [`BrowserStack`](../readme.md#browserstack) |
| A browser provider of your own | [15, A browser provider](15-extending-the-platform.md#a-browser-provider) | [Browser providers](../readme.md#browser-providers) |
| `[BrowserStackSessionLimit]` and parallel limits | [06, Parallel limits](06-selecting-and-shaping-runs.md#parallel-limits) | [`BrowserStack`](../readme.md#browserstack), [`Execution`](../readme.md#execution) |
| Capabilities of a test management provider | [07, Capabilities](07-cases-and-test-management.md#capabilities) | [Test management](../readme.md#test-management) |
| Case files | [07, Case files](07-cases-and-test-management.md#case-files) | [Repository mode](../readme.md#repository-mode), the CLI suite's [The case files](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-case-files) |
| Case links, `[TestCase]` and `TestCaseLink` | [07, Case links](07-cases-and-test-management.md#case-links) | [Test management](../readme.md#test-management) |
| Cases as the contract | [14, Cases as the contract](14-validating-changes.md#cases-as-the-contract) | [Principles](../tholistic.md#principles) |
| The case system, `Reporting:CaseSystem` | [07, The case system](07-cases-and-test-management.md#the-case-system) | [The case system](../readme.md#the-case-system) |
| The catalogue check and `[Covers]` | [07, The catalogue check](07-cases-and-test-management.md#the-catalogue-check) | The CLI suite's [The catalogue check](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check) |
| Catalogues, `test-cases.md`, and the catalogue's Mode column | [07, Catalogues](07-cases-and-test-management.md#catalogues) | The admin suite's [The catalogue](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-catalogue) |
| The checks of the sources | [16, The checks of the sources](16-troubleshooting.md#the-checks-of-the-sources) | The admin suite's [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test), the CLI suite's [Self tests](../../../../Platform/Cli.AutomationTests/automation-tests.md#self-tests) |
| Command coverage | [07, Command coverage](07-cases-and-test-management.md#command-coverage) | The CLI suite's [Command coverage](../../../../Platform/Cli.AutomationTests/automation-tests.md#command-coverage) |
| Comparing two runs | [11, Comparing two runs](11-the-plan-of-a-run.md#comparing-two-runs) | [The plan of a run](../readme.md#the-plan-of-a-run) |
| `[ConfiguredRetry]` and the retries of a test | [06, Retries](06-selecting-and-shaping-runs.md#retries) | [Retries](../readme.md#retries) |
| `[DesktopOnly]` and `[PhoneOnly]` | [03, The layouts](03-browser-tests.md#the-layouts-desktoponly-and-phoneonly) | [`Browser`](../readme.md#browser) |
| A disposable project, `[DisposableProject]` | [05, A disposable project for destructive tests](05-test-data.md#a-disposable-project-for-destructive-tests) | The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules) |
| Data is kept, and the purge | [05, Data is kept](05-test-data.md#data-is-kept) | The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules) |
| The dispatcher and `results.jsonl` | [08, The dispatcher and `results.jsonl`](08-reporting.md#the-dispatcher-and-resultsjsonl) | [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl) |
| `[Elementary]` | [06, Categories](06-selecting-and-shaping-runs.md#categories) | [Attributes and filters](../readme.md#attributes-and-filters) |
| The Elementary set as a pull request gate | [06, The Elementary set](06-selecting-and-shaping-runs.md#the-elementary-set-as-a-pull-request-gate) | The admin suite's [The Elementary set](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-elementary-set) |
| The engine-neutral runtime and the TUnit adapter | [01, The engine-neutral runtime](01-overview.md#the-engine-neutral-runtime-and-the-tunit-adapter) | [How a run works](../readme.md#how-a-run-works) |
| Every test fails at once | [16, Every test fails at once](16-troubleshooting.md#every-test-fails-at-once) | [The target check](../readme.md#the-target-check) |
| The evidence of a run | [01, The evidence of a run](01-overview.md#the-evidence-of-a-run) | [Principles](../tholistic.md#principles) |
| `Execution:ComparePlan`, the comparison with the plan of another run | [11, Comparing two runs](11-the-plan-of-a-run.md#comparing-two-runs) | [`Execution`](../readme.md#execution), [The plan of a run](../readme.md#the-plan-of-a-run) |
| Exit codes | [16, Exit codes](16-troubleshooting.md#exit-codes) | [Running](../readme.md#running) |
| The fake editor | [04, The terminal and the fake editor](04-tests-without-a-browser.md#the-terminal-and-the-fake-editor) | The CLI suite's [The fake editor](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-fake-editor-mode-e) |
| One test with its data in a model | [10, One case with a model](10-scenario-models.md#one-case-with-a-model) | The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) |
| A family of tests as one method | [10, When a family of tests becomes one method](10-scenario-models.md#when-a-family-of-tests-becomes-one-method) | The CLI suite's [A test with variants](../../../../Platform/Cli.AutomationTests/automation-tests.md#a-test-with-variants) |
| The freshness check of recordings | [09, The recording selector, the freshness check and `Record-Tests.ps1`](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1) | The admin suite's [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) |
| Generated names in the output, and the fixed seed of recordings | [05, Generated names in the output](05-test-data.md#generated-names-in-the-output) | [Placeholders and `Fill`](../readme.md#placeholders-and-fill) |
| Generated values with Bogus | [05, Generated values with Bogus](05-test-data.md#generated-values-with-bogus) | [Tests: `UiTest`](../readme.md#tests-uitest) |
| `GuideExcerptTests`, excerpts and sketches, `GuideLinkTests` | [Examples that stay true](#examples-that-stay-true) | The spec, [tHolistic Development Guide](../specs/2026-12-19%20tHolistic%20Development%20Guide.md) |
| Homes and working directories of `sform` | [04, Homes and working directories](04-tests-without-a-browser.md#homes-and-working-directories) | The CLI suite's [Homes and working directories](../../../../Platform/Cli.AutomationTests/automation-tests.md#homes-and-working-directories) |
| HTTP clients of a test, the observations `http` and `mcp` | [13, Calls of the API as observations](13-journeys.md#calls-of-the-api-as-observations) | [Observations](../readme.md#observations) |
| Ids and aliases of cases | [07, Ids and aliases](07-cases-and-test-management.md#ids-and-aliases) | [Repository mode](../readme.md#repository-mode) |
| The input and output models, `input.json` and `output.json` | [09, The input and output models](09-recordings.md#the-input-and-output-models) | [Input and output models](../readme.md#input-and-output-models), [`Output`](../readme.md#output) |
| Journeys, `JourneyTest` | [13, A scenario across the admin UI, sform and the API](13-journeys.md#a-scenario-across-the-admin-ui-sform-and-the-api) | The journeys' [Write a journey](../../../../Platform/Journeys.AutomationTests/automation-tests.md#write-a-journey) |
| `JsonModels` | [10, `JsonModels`](10-scenario-models.md#jsonmodels) | [`JsonModels`](../readme.md#jsonmodels) |
| Keyed fixtures, `SharedFixture` | [12, Fixtures shared by key](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key) | [Shared fixtures](../readme.md#shared-fixtures), the CLI suite's [Shared fixtures](../../../../Platform/Cli.AutomationTests/automation-tests.md#shared-fixtures) |
| Limits on the sessions of journeys, `JourneyLimit` | [13, Limits on sessions](13-journeys.md#limits-on-sessions) | [`BrowserStack`](../readme.md#browserstack), [Attributes and filters](../readme.md#attributes-and-filters), the journeys' [One suite at a time on a target](../../../../Platform/Journeys.AutomationTests/automation-tests.md#one-suite-at-a-time-on-a-target) |
| Machines in a test | [04, Machines](04-tests-without-a-browser.md#machines) | The CLI suite's [`Machines`](../../../../Platform/Cli.AutomationTests/automation-tests.md#machines) |
| The messages of the input and output models | [16, The input and output models](16-troubleshooting.md#the-input-and-output-models) | [Input and output models](../readme.md#input-and-output-models) |
| The mock target, `[MockOnly]` | [03, The mock target](03-browser-tests.md#the-mock-target) | The admin suite's [The mock target](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-mock-target) |
| What belongs into a model, `[NoInputModel]` | [10, What is data](10-scenario-models.md#what-is-data), [10, A test without data](10-scenario-models.md#a-test-without-data) | The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) |
| The model file, `<Class>.json` | [10, The model file and its descriptors](10-scenario-models.md#the-model-file-and-its-descriptors) | [The file](../readme.md#the-file) |
| The Model tab of the player | [09, The player and its helper](09-recordings.md#the-player-and-its-helper) | [Recording mode](../readme.md#recording-mode) |
| Names are unique | [05, Names are unique](05-test-data.md#names-are-unique) | The admin suite's [Data rules](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#data-rules) |
| Narration and its checks, `case-steps.json` | [09, Narration and its checks](09-recordings.md#narration-and-its-checks) | The admin suite's [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test) |
| Narration as the link between a case and its test | [14, Narration links a case to its test](14-validating-changes.md#narration-links-a-case-to-its-test) | [Principles](../tholistic.md#principles) |
| The narration stays in the test | [12, Keeping the narration in the test](12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test) | [Steps](../readme.md#steps) |
| `Observe` and `ObserveAsync` | [09, The input and output models](09-recordings.md#the-input-and-output-models) | [Observations](../readme.md#observations) |
| The output diff, `OutputDiffUpdate` and the Output column | [09, The output diff](09-recordings.md#the-output-diff) | [The output diff](../readme.md#the-output-diff) |
| `Output:AriaSnapshots`, the snapshots of the page | [09, The input and output models](09-recordings.md#the-input-and-output-models) | [Snapshots of the page](../readme.md#snapshots-of-the-page) |
| Own data, a shared fixture or a disposable project | [05, Own data, a shared fixture or a disposable project](05-test-data.md#own-data-a-shared-fixture-or-a-disposable-project) | [Shared fixtures](../readme.md#shared-fixtures) |
| Packages of the platform | [01, tHolistic and its packages](01-overview.md#tholistic-and-its-packages) | [Packages](../readme.md#packages) |
| Page objects | [03, Page objects](03-browser-tests.md#page-objects) | The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) |
| Placeholders and `Fill` | [10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill) | [Placeholders and `Fill`](../readme.md#placeholders-and-fill) |
| The plan of a run, `plan.json` | [11, The plan file](11-the-plan-of-a-run.md#the-plan-file) | [The plan of a run](../readme.md#the-plan-of-a-run) |
| The player of recordings and its helper | [09, The player and its helper](09-recordings.md#the-player-and-its-helper) | [Recording mode](../readme.md#recording-mode) |
| The pool of users and `[UserRole]` | [03, The pool of users and `[UserRole]`](03-browser-tests.md#the-pool-of-users-and-userrole) | [`Users`](../readme.md#users) |
| Publishing a recording | [09, Publishing](09-recordings.md#publishing) | [Recording mode](../readme.md#recording-mode) |
| The QA review with Claude, `review.json` | [09, The QA review with Claude](09-recordings.md#the-qa-review-with-claude) | [Recording mode](../readme.md#recording-mode) |
| Reading the output diff of a pull request | [14, Reading the output diff of a pull request](14-validating-changes.md#reading-the-output-diff-of-a-pull-request) | [The output diff](../readme.md#the-output-diff) |
| `Record-Tests.ps1` and the recording selector | [09, The recording selector, the freshness check and `Record-Tests.ps1`](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1) | The admin suite's [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) |
| The recording mode, `Recording:Enabled` | [09, The recording mode](09-recordings.md#the-recording-mode) | [Recording mode](../readme.md#recording-mode), [`Recording`](../readme.md#recording) |
| Recording sets and their names | [09, Recording sets and their names](09-recordings.md#recording-sets-and-their-names) | [Recording mode](../readme.md#recording-mode) |
| Recording stores, `Recording:Store` | [09, Recording stores](09-recordings.md#recording-stores-folder-and-azure-blob) | [The recording store](../readme.md#the-recording-store) |
| A recording store of your own | [15, A recording store](15-extending-the-platform.md#a-recording-store) | [The recording store](../readme.md#the-recording-store) |
| Recordings and reviews as evidence | [14, Recordings and reviews as evidence](14-validating-changes.md#recordings-and-reviews-as-evidence) | [Principles](../tholistic.md#principles) |
| Replaying a run, `Reporting:ReplayFile` | [08, Replaying a run](08-reporting.md#replaying-a-run) | [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl) |
| The reporter contract, `ITestRunReporter` | [08, The reporter contract](08-reporting.md#the-reporter-contract) | [The reporter contract](../readme.md#the-reporter-contract) |
| `[assembly: ReportResults]`, the report of a test without a scope | [08, The reporter contract](08-reporting.md#the-reporter-contract) | [Attributes and filters](../readme.md#attributes-and-filters) |
| Reporting and the tools around a suite | [16, Reporting and the tools around a suite](16-troubleshooting.md#reporting-and-the-tools-around-a-suite) | [`Reporting`](../readme.md#reporting) |
| Repository mode | [07, Repository mode](07-cases-and-test-management.md#repository-mode) | [Repository mode](../readme.md#repository-mode) |
| Requirements of a test: `[RequiresProvider]`, `[RequiresEngine]`, `Requires-`, `Machine-` | [06, Requirements of a test](06-selecting-and-shaping-runs.md#requirements-of-a-test) | [Attributes and filters](../readme.md#attributes-and-filters) |
| A reviewer of recordings of your own | [15, A reviewer of recordings](15-extending-the-platform.md#a-reviewer-of-recordings) | [Recording mode](../readme.md#recording-mode) |
| Run names and descriptions | [08, Run names and descriptions](08-reporting.md#run-names-and-descriptions) | [`Reporting`](../readme.md#reporting) |
| Running a command line: `CliTest`, `SformProcess`, `SformResult` | [04, Running a command line](04-tests-without-a-browser.md#running-a-command-line) | The CLI suite's [Running sform](../../../../Platform/Cli.AutomationTests/automation-tests.md#running-sform) |
| A scenario model, a test as data plus steps | [10, A test as data plus steps](10-scenario-models.md#a-test-as-data-plus-steps) | [Variants from JSON models](../readme.md#variants-from-json-models) |
| `ScenarioModelsCheck`, the admin suite's check of its model files and of the tests without one | [10, When a family of tests becomes one method](10-scenario-models.md#when-a-family-of-tests-becomes-one-method), [10, A test without data](10-scenario-models.md#a-test-without-data) | The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) |
| `SeededData` and the run's seed | [05, `SeededData` and the run's seed](05-test-data.md#seededdata-and-the-runs-seed) | [`Execution`](../readme.md#execution) |
| `[Serial]` | [06, Categories](06-selecting-and-shaping-runs.md#categories) | [Serial](../readme.md#serial) |
| The settings: layers and profiles | [02, Settings layers and profiles](02-first-test.md#settings-layers-and-profiles) | [Layers and profiles](../readme.md#layers-and-profiles) |
| The settings validator | [16, The settings validator](16-troubleshooting.md#the-settings-validator) | [Settings](../readme.md#settings) |
| The setup of a suite, `IUiAutomationSetup` and `[UiAutomationSetup<T>]` | [02, The setup of a suite](02-first-test.md#the-setup-of-a-suite) | [The setup of a project](../readme.md#the-setup-of-a-project-iuiautomationsetup) |
| Shared code in the recording selection, the source graph and `-DirectOnly` | [09, The recording selector, the freshness check and `Record-Tests.ps1`](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1) | The admin suite's [Record a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test) |
| A shared fixture that was not set up, `SharedFixtureException` | [16, Every test fails at once](16-troubleshooting.md#every-test-fails-at-once) | [Shared fixtures](../readme.md#shared-fixtures) |
| Sign-in flows and the cached storage state | [03, Sign-in flows and the cached storage state](03-browser-tests.md#sign-in-flows-and-the-cached-storage-state) | [Sign-in](../readme.md#sign-in) |
| A sign-in flow of your own | [15, A sign-in flow](15-extending-the-platform.md#a-sign-in-flow) | [Sign-in](../readme.md#sign-in) |
| Skip reasons | [16, Skip reasons](16-troubleshooting.md#skip-reasons) | [Attributes and filters](../readme.md#attributes-and-filters) |
| Skipping without a target | [02, Skipping without a target](02-first-test.md#skipping-without-a-target) | [Layers and profiles](../readme.md#layers-and-profiles), [Limits](../readme.md#limits) |
| Stable ids and seeds, a test's id | [14, Stable ids and seeds](14-validating-changes.md#stable-ids-and-seeds) | [A variant's identity and cases](../readme.md#a-variants-identity-and-cases) |
| The same commit gives the same plan | [11, The same commit gives the same plan](11-the-plan-of-a-run.md#the-same-commit-gives-the-same-plan) | [The plan of a run](../readme.md#the-plan-of-a-run) |
| Step classes, `OrganizationSteps` | [12, Business actions as step classes](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes) | [The Platform's shared code](../readme.md#the-platforms-shared-code) |
| `Step(n, "…")` | [03, Steps and `Because`](03-browser-tests.md#steps-and-because) | [Steps](../readme.md#steps) |
| `StepClassTests`, the check that a step class never narrates | [12, Business actions as step classes](12-step-libraries-and-shared-fixtures.md#business-actions-as-step-classes) | The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test) |
| Suites: what a suite owns | [01, What a suite owns](01-overview.md#what-a-suite-owns) | [Adopt the framework in another project](../readme.md#adopt-the-framework-in-another-project) |
| The target check, `CheckTargetAsync` | [02, The target check](02-first-test.md#the-target-check) | [The target check](../readme.md#the-target-check) |
| `TargetPlaceholders`, the names of the target | [10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill) | [The setup of a project](../readme.md#the-setup-of-a-project-iuiautomationsetup) |
| The terminal, `[Terminal]` | [04, The terminal and the fake editor](04-tests-without-a-browser.md#the-terminal-and-the-fake-editor) | The CLI suite's [`SformProcess` and the terminal](../../../../Platform/Cli.AutomationTests/automation-tests.md#sformprocess-and-the-terminal) |
| Terminal recordings | [09, Terminal recordings](09-recordings.md#terminal-recordings) | [Recording mode](../readme.md#recording-mode) |
| A test management system of your own | [15, A test management system](15-extending-the-platform.md#a-test-management-system) | [Add a test management provider](../readme.md#add-a-test-management-provider) |
| Test management systems and providers, `ITestManagementProvider` | [07, Systems and providers](07-cases-and-test-management.md#systems-and-providers) | [Test management](../readme.md#test-management) |
| Testiny | [07, Testiny](07-cases-and-test-management.md#testiny) | [Testiny](../readme.md#testiny), [`Reporting:Testiny`](../readme.md#reportingtestiny) |
| Testing a provider against fakes | [15, Testing a provider against fakes](15-extending-the-platform.md#testing-a-provider-against-fakes) | [Add a test management provider](../readme.md#add-a-test-management-provider) |
| `TestScope`, a test's scope | [01, A session and a test's scope](01-overview.md#a-session-and-a-tests-scope) | [How a run works](../readme.md#how-a-run-works) |
| tHolistic | [01, tHolistic and its packages](01-overview.md#tholistic-and-its-packages) | [tholistic.md](../tholistic.md) |
| The timeline, captions and chapters | [09, The timeline, captions and chapters](09-recordings.md#the-timeline-captions-and-chapters) | [Recording mode](../readme.md#recording-mode) |
| Transient failures of a reporter | [08, Transient failures and retries](08-reporting.md#transient-failures-and-retries) | [The reporter contract](../readme.md#the-reporter-contract), [Testiny](../readme.md#testiny) |
| The tree node filter, `--treenode-filter` | [06, The tree node filter](06-selecting-and-shaping-runs.md#the-tree-node-filter) | [Running](../readme.md#running) |
| `UiTest` | [03, `UiTest`](03-browser-tests.md#uitest) | [Tests: `UiTest`](../readme.md#tests-uitest) |
| Unmapped tests, `[Unreported]` | [08, Unmapped tests](08-reporting.md#unmapped-tests) | [`Reporting`](../readme.md#reporting) |
| A variant's identity and case | [10, A variant's identity and case](10-scenario-models.md#a-variants-identity-and-case) | [A variant's identity and cases](../readme.md#a-variants-identity-and-cases) |
| `Verify("…", check)` | [03, Steps and `Because`](03-browser-tests.md#steps-and-because) | [Steps](../readme.md#steps) |
| What an agent runs before a push | [14, What an agent runs](14-validating-changes.md#what-an-agent-runs) | [Running](../readme.md#running) |
| What to read when a check fails | [14, What to read when a check fails](14-validating-changes.md#what-to-read-when-a-check-fails) | The suites' Troubleshooting: [admin](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#troubleshooting), [CLI](../../../../Platform/Cli.AutomationTests/automation-tests.md#troubleshooting), [journeys](../../../../Platform/Journeys.AutomationTests/automation-tests.md#troubleshooting) |
| The code that journeys share, `UI.Admin.Automation` and `Cli.Automation` | [13, The shared page objects and runner](13-journeys.md#the-shared-page-objects-and-runner) | [The Platform's shared code](../readme.md#the-platforms-shared-code), [Where the code goes](../tholistic-plan.md#where-the-code-goes) |
