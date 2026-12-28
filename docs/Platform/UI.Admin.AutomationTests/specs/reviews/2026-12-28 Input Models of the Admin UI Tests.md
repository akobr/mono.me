# Input Models of the Admin UI Tests

Linear: [424-566](https://linear.app/424fun/issue/424-566/give-every-admin-ui-automation-test-a-defined-input-model).

## Overview

This review covers the whole [spec of 2026-12-28](../2026-12-28%20Input%20Models%20of%20the%20Admin%20UI%20Tests.md): each of the 256 admin UI tests that link a case now takes its data from an input model next to its class, or says with `[NoInputModel("<reason>")]` why it has none. A check without a target fails when a test has neither. The steps, their texts, the roles, the `[TestCase]` links and what a test does to the product are the same as before.

| Area | Tests | With a model | Exceptions |
|---|---|---|---|
| Access | 47 | 32 | 15 |
| Annotations | 34 | 33 | 1 |
| Configurations | 28 | 27 | 1 |
| Graph | 18 | 17 | 1 |
| Key-Values | 31 | 30 | 1 |
| Modeling | 28 | 24 | 4 |
| Monitoring | 7 | 5 | 2 |
| Navigation | 23 | 15 | 8 |
| Projects | 19 | 14 | 5 |
| Settings | 21 | 17 | 4 |
| **All** | **256** | **214** | **42** |

Three of the 214 models are from [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed); 211 are new.

## What Was Done

### 1. The rule

As planned. The exceptions are the 42 tests of the spec, listed with their reasons in [test-cases.md](../../test-cases.md#tests-without-an-input-model). No tests were merged into families.

**Clarified while implementing: the command palette.** The text that a test types into the palette to find a page or an annotation is data (24, 27, 30, 72). The name of an action that `App.RunCommandAsync` runs ("Pin the sidebar" in 33, "Keyboard shortcuts" in 115) is the name of a control and stays in the code. The guide and `automation-tests.md` say so.

### 2. The models

- 62 model files, one variant per method. Tests of an area with the same data share a record.
- Values that a test drew at random without need (`count`, `enabled`, `retries`, `mode`) are literals of the model now. Generated texts are placeholders with the names of the case.
- A test with a model has a new name, `<Method>(<$name>)`, and with it a new id and seed, so its generated values differ from those of earlier recordings once.
- Labels that a test expects and that follow from the data are computed from the model where the page objects know them (the chips of the filter in 110, the type's name in 93). Where the test looks for fixed labels, the comment of the record says that the value belongs to them (for example 96, 147, 153 and the levels in Settings).

### 3. The attribute and the check

- `Attributes/NoInputModelAttribute.cs` and the rule `ScenarioModelsCheck.UnmodelledTests`, with the test `ScenarioModelsTests.EveryTestOfACase_HasAModelOrSaysWhyNot` over the assembly, as planned.
- **Beyond the spec:** the check also reports a data source that returns the variants of another test. A copied data source with the old `nameof` would give a test the other test's data and name, and nothing else noticed it.
- The hashes of `TestNarration`, `SourceDeclarations` and `SourceGraph` leave the attribute out, also a constant that only its reason uses. A new reason therefore asks for no new recording.

### 4. The helpers

- `CreateDisposableProjectAsync` and `CreateDisposableOrganizationAsync` take the names as optional parameters, `CreateGraphTreeAsync` takes the execution's key, and `MachinesPage.CreateMachineAsync` the credential kind, as planned.
- Deleted, because nothing calls them any more: `PlatformData.GitHubSubject`, `AnnotationKeySet`, `GraphTree`, `ConfigurationDocument` and `TemplateDocument`, `ConfigurationSteps.CreateUnitAsync` and three dates of `UtcDates`. The journeys use none of them.

### 5. The areas

One commit per area in one pull request, instead of the pull request per area that the issue suggests. The areas share the attribute, the check, the helpers and the documentation, and the check over the assembly passes only with the last area.

### 6. Validation

- `Checks` 56 of 56, `Narration` 81 of 81, `ChromiumChecks` 7 of 7, and the checks of the journeys, which share the page objects, 53 of 53.
- All ten areas pass on the mock build on the desktop and on the phone layout, without a failure or a retry.
- **The outputs compared with `main`**, a snapshot of the page per step, on both layouts. What differs is explained: other generated texts, the values that became literals, the order of rows that sort by a generated key, the mock's hash of a document's length (3, 74), and what the palette finds for another generated name (75).
- **An independent review** of every area against the case, the old code and the rule found no change of behaviour. Its remarks on names, comments, reasons and the check are fixed in the commits of their areas. One is left as it was: the placeholder `<rst>` of case 105, which has the model of 424-433.

**A test that failed under load, fixed on the way.** MON-AUD-03 (case 32) checked the toast of an export after it had read the downloaded file. On a busy computer that took longer than the toast's five seconds. It now looks for the toast when the download begins, with the suite's own overload of `DownloadAsync`. The conversion did not cause it.

### 7. Snapshot, documentation and recordings

- `Narration/case-steps.json` was read again from Testiny: 211 new names, the same steps.
- The guide has two new sections in chapter 10, [What is data](../../../../Libraries/Testing/UI.Automation/guide/10-scenario-models.md#what-is-data) and [A test without data](../../../../Libraries/Testing/UI.Automation/guide/10-scenario-models.md#a-test-without-data), and the messages of the check in chapter 16. `automation-tests.md`, `test-cases.md`, the readmes, `tholistic.md`, `docs/github/workflows.md` and `CLAUDE.md` describe the rule and the new names.
- **The recordings.** The 211 converted tests, and cases 105 and 193, which use a changed helper, were recorded again with `scripts/Record-Tests.ps1` at `16af615dd` and published to their Testiny cases: 213 of 213 passed. The Model tab of each shows its data now. The new names have no earlier recording to compare with. The two tests that kept their names differ from their last recordings by one link, "Organization settings", which `main` got since then.
- **The QA reviews** of these recordings list steps whose expected result no check fully covers (290 steps in 135 tests). The steps and their checks are the same as before, so these gaps are not from this change, and closing them is not part of it.
