# Input Models of the Admin UI Tests

Linear: [424-566](https://linear.app/424fun/issue/424-566/give-every-admin-ui-automation-test-a-defined-input-model).

## Problem

The admin UI suite has 256 tests that link a case. Three of them take their data from an input model (`<Class>.json` next to the class, read with `JsonModels.Read`): ANN-DET-04, MOD-SCH-07 and KV-IEX-04. The other 253 have their data in the code: a generated key in the first line, a document as a string in the middle, a filter typed near the end.

- Nobody sees the data of a test without reading the whole test.
- The Model tab of a recording is empty for these tests, because `input.json` has no declared model.
- Generated values without a name of the case show in the output models as `<rst-1>`, or not at all.
- Nothing says whether a test without a model has no data or was only never moved.

The goal: every test that works with data has a defined input model, and every test that works with none is written down as an exception, with its reason, in a place that a check reads.

## Current State

- `src/Platform/UI.Admin.AutomationTests/src/Tests/<Area>/`: 256 methods with `[TestCase]` in 62 classes (Access 47, Annotations 34, Configurations 28, Graph 18, KeyValues 31, Modeling 28, Monitoring 7, Navigation 23, Projects 19, Settings 21). The two tests of `Tests/Maintenance` link no case and are not part of this change.
- The pattern exists since 424-433: `AnnotationDetailTests.json` with `AnnotationLineageModel`, `ModelingSchemaTests.json` with `SchemaHistoryModel`, `KeyValueImportExportTests.json` with `KeyValueReplaceModel`. The csproj embeds `Tests\**\*.json`.
- `Checks/ScenarioModelsCheck.cs` compares the model files with the tests that read them. It does not say that a test has no model.
- `Narration/TestNarration.cs` reads the tests from the source, one per variant, and hashes each method with its attributes; `Narration/SourceDeclarations.cs` hashes every declaration for the selection of recordings. An attribute added to a method makes its recording outdated.
- Helpers that generate a name themselves, so that a model could not give it: `PlatformTest.CreateDisposableProjectAsync` (`PlatformTest.Helpers.cs`), `PlatformTest.CreateDisposableOrganizationAsync` (`PlatformTest.ORG.cs`), `PlatformTest.CreateGraphTreeAsync` (`PlatformTest.GRA.cs`), `ConfigurationSteps.CreateResponsibilityAsync` and `CreateUnitAsync`.
- The guide says the opposite of the new rule in two places: chapter 10, "One case with a model" ("A test that needs one generated key gains nothing from a file"), and `automation-tests.md` ("A test that needs one generated key stays as it is").

## Proposed Changes

### 1. The rule

Every test that links a case has exactly one of the two:

- **an input model**: an entry of its method in `<Class>.json`, taken as the method's only parameter;
- **`[NoInputModel("<reason>")]`**: it creates, enters and generates nothing. The reason is one sentence that names what the test does, such as "It only opens Monitor by its old links and looks at the tabs."

What is data:

| In the model | In the code |
|---|---|
| what the test creates: keys, pairs, documents, names of projects, views, organizations and machines, titles, labels, e-mails, imported files | expected results: messages, headings, counts, badge texts, colors; what follows from the data is computed from it |
| what the test enters: a filter, a search, a date, a name typed to confirm that is not simply a created one | names of controls, tabs, pages and routes, the scenario of the mock, time-outs, the texts of the steps |
| what the test picks as its parameter: a role, a level, a credential kind, a color, a format, a key of the mock's data | the choices a test only walks through to look at each |
| the size of a generated text, a date as an offset from today | the target's organization, project and view, and the deployment's one exhibition |

- A value that is entered and expected back is in the model once; the check reads it from there.
- A disposable project is in the model where creating it is a step of the case (52, 68, 74, 514, 535, 536, 537, 539, 540). Where it is only the place the test works in, it is not.
- A test that only needs one generated key has data and gets a model.
- Dates are offsets (`"expiresInDays": 30`), never placeholders: a date as a placeholder would rename every equal date of the page in the output model.
- No tests are merged into families. The issue allows it, but it changes names and links of the cases without a gain for the goal.

### 2. The shape of a model

- One `<Class>.json` per class, also for a partial class with several files. An entry per method, in the order of the source, with a comment that names the case's reference.
- One variant per method. `$name` names the data in at most 40 characters of lower-case words joined by hyphens (`one-kept-one-dropped`). No `$case`, no `$labels`.
- Generated values are placeholders with the names of the case (`rst.<r>`, `<prefix>.keep`). The test sets each with `Placeholders.Set`, in the order in which it generated them before, and calls `Fill` once. A test whose model has no placeholder calls neither.
- `<organization>`, `<project>`, `<view>`, `<run>`, `<base-url>` and `<user>` belong to the target and the scope and are never set by a test. A generated organization is `<org>`, a generated project `<prj>` or `<disposable-project>`, a slug of the run is written `at-<run>`.
- The record is a sealed positional record in its own file next to the class, with a name that says what it holds and ends in `Model`, and a comment that says whose model it is. Tests of one area with the same data share a record.
- The data source is a public static method at the top of the class, `[MethodDataSource(nameof(…))]` stands below `[Test]`.

The steps, their texts, the roles, the other attributes and the `[TestCase]` links do not change, and neither does what a test does to the product. A test with a variant is named `<Method>(<$name>)`; an exception keeps its name.

### 3. The attribute and the check

- `Attributes/NoInputModelAttribute.cs`: `[NoInputModel("<reason>")]` on a method, in the root namespace like `[MockOnly]`, with the property `Reason`. It has no effect on the run.
- `Checks/ScenarioModelsCheck.cs`: a new rule over the public `[Test]` methods of the assembly that link a case, by the method's or the class's `[TestCase]`. It reports a test with neither a model nor the attribute, a test with both, and a blank reason; and the attribute on a test that links no case. The model counts when the file has the method's key, so a data source in code is no model.
- `Checks/ScenarioModelsTests.cs`: a test of each rule on shapes in memory, and the check over the assembly (category `Checks`: no target, no secret, on every pull request in `Platform.UI.Admin.AutomationTests-checks.yml`). The assembly's test is switched on with the last area, so that every commit passes.
- `Narration/TestNarration.cs` and `SourceDeclarations.cs` leave `[NoInputModel]` out of their hashes. The attribute changes nothing that a recording shows, so writing or correcting a reason must not make a recording outdated.

### 4. The helpers

- `CreateDisposableProjectAsync(string? description = null, string? project = null)` and `CreateDisposableOrganizationAsync(string? description = null, string? organization = null, string? project = null)`: optional names, generated as today without them.
- `CreateGraphTreeAsync(string execution, …)`: the execution's key becomes the first parameter.
- `MachinesPage.CreateMachineAsync(string credentialKind, …)`, with `CreateApiKeyMachineAsync` as a wrapper, which the journeys use.
- The Configurations tests create their annotations with `ConfigurationSteps.BulkCreateAsync` and the key of the model. A small writer, `Tests/Configurations/ConfigurationText.cs`, types a model's JSON object with the layout the tests type today (`{"count": 2}`).
- Generators that lose their last caller are deleted.
- Random values that are no text (`count`, `enabled`, `retries` of the generated documents) become literals of the model, because a placeholder fills text only.

### 5. The areas

One commit per area, in one pull request. 211 tests get a model, 42 are exceptions, 3 have a model already.

| Area | Tests | New models | Exceptions (cases) |
|---|---|---|---|
| Monitoring | 7 | 5 | 2 (9, 11) |
| Access | 47 | 32 | 15 (1, 12, 13, 20, 50, 55, 106, 139, 163, 492, 493, 497, 498, 512, 513) |
| Annotations | 34 | 32 | 1 (226) |
| Configurations | 28 | 27 | 1 (233) |
| Graph | 18 | 17 | 1 (136) |
| KeyValues | 31 | 29 | 1 (212) |
| Modeling | 28 | 23 | 4 (14, 40, 42, 44) |
| Navigation | 23 | 15 | 8 (6, 33, 35, 70, 76, 115, 120, 122) |
| Projects | 19 | 14 | 5 (28, 37, 38, 510, 541) |
| Settings | 21 | 17 | 4 (17, 41, 61, 158) |

Borderline cases, decided by the rule "creates, enters and generates nothing":

- A search typed into the command palette is entered, so 24, 27, 30 and 72 have their searches in a model, although the texts are names of pages.
- A click on "Join the exhibition" (510, 513), on the one pending invitation of the mock (106), or on the presets of a dialog that is cancelled (139) enters nothing: exceptions.
- 52 and 514 only look at a page, but the first step of their case creates the project: models.

### 6. Validation

- The build with StyleCop, and the categories `Checks` and `Narration`, after every area.
- Every area on the mock build, on the desktop and the phone layout.
- A comparison of the output models (`output.json`, with an ARIA snapshot per step) of each test with those of `main` on both layouts. Only the names of the placeholders and the values that became literals may differ. This shows that a test still does and sees the same.

### 7. Snapshot, documentation and recordings

- `Narration/case-steps.json` read again with `CaseStepsSnapshotUpdate`, for the new names of the tests.
- `docs/Libraries/Testing/UI.Automation/guide/`: chapter 10 (the rule, `[NoInputModel]`, the problems the check reports), the excerpts of chapters 3 and 5 that quote changed code, chapter 16 (the new messages).
- `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` (the rule under "Data", the names of the Elementary set) and `test-cases.md` (the new names, the list of the exceptions with their reasons).
- The changed tests recorded with `scripts/Record-Tests.ps1` after the last change and published to their cases, with the script's table in the pull request.
- `CLAUDE.md`, which names the three tests with a model today.
- A review in `specs/reviews/`.
