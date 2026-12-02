# Phase 2 of the Recording Mode: Annotations

Linear: [424-375](https://linear.app/424fun/issue/424-375/ui-automation-recording-mode-with-narrated-test-videos-webvtt-steps).

## Overview

Phase 2 is the narration row of section 10 of [Recording Mode with Narrated Test Videos](../2026-12-02%20Recording%20Mode%20with%20Narrated%20Test%20Videos.md): "steps in the admin UI tests, one area per PR, by an agent from the Testiny steps; the step self test; `Describe` where needed". This review covers three things:

- the self test, with its snapshot of the cases' steps;
- the first area, Annotations: 34 tests in 8 classes;
- the `Describe` pass and two refinements of the captions that its recordings asked for.

It builds on [phase 1](2026-12-02%20Phase%201%20of%20the%20Recording%20Mode.md) (PR #237); the branch `feat/424-375-narration` starts from it. The other nine areas follow, one per PR.

| Commit | Content |
|---|---|
| `c112e2a2` | The narration checks and the snapshot: `Narration/` (`case-steps.json`, `CaseStepsSnapshot`, `CaseStepsSnapshotUpdate`, `TestNarration`, `NarratedTest`, `NarratedStep`, `NarrationTests`), the category `Narration`, `Microsoft.CodeAnalysis.CSharp` in the project, `automation-tests.md` ("Narrate a test"), `CLAUDE.md` |
| `55862b80` | The runtime: the chapter "Preparation" and shortened quoted values in `CaptionWriter`, with tests; the library's readme |
| `cfd26513` | `Locator.Describe` on 15 locators of the page objects |
| `3a6b6db6` | The narration of `Tests/Annotations`, and `Annotations` in `NarrationTests.NarratedAreas` |

| Run | Result |
|---|---|
| `src/Libraries/Testing/UI.Automation.Runtime/test` | 338 passed (3 new) |
| `--treenode-filter "/**[Category=Narration]"` (no target) | 3 passed |
| `UITESTS_PROFILE=mock,recording`, `--treenode-filter "/**[Category=Area-Annotations]"` on `npm run dev:mock` | 33 passed, 1 skipped (`AnnotationFilter_PhoneSheet_BuildsTheQuery`, phone only); 33 recordings, each with its timeline |

## What Was Done

### 1. The snapshot of the cases' steps and the narration checks (spec section 1)

**`Narration/case-steps.json`** holds the steps of the 245 cases the tests link: 1,394 steps, each with its action and expected result, with the test that automates the case. It is 305 KB, one line per step, so a changed step is a one-line diff. The spec planned "a committed snapshot of the cases, so it runs without Testiny".

**`CaseStepsSnapshotUpdate`** writes it. It is an `[Explicit]` TUnit test: it runs only when a filter names it. Its sources:

- the case ids come from the tests' source, through `TestNarration`;
- the steps come from Testiny, through `TestinyReporterProvider.CreateStepSource` (phase 1), with `Reporting:Testiny` of the `recording` profile and the API key of the user secrets.

**`TestNarration`** reads `Tests/` with Roslyn's syntax trees, with no compilation. Per `[Test]` method it reads:

- the `[TestCase]` ids of the method, or of its class;
- the area, which is the folder below `Tests/`;
- its `Step(n, "…")` and `Step("…")` calls in source order.

**`NarrationTests`**, category `Narration`, are plain tests without a target, also in the solution. They are skipped outside the repository, like the CLI's `CatalogueTests`:

1. **A narrated test follows its case.** It links one case, and its numbers are 1 to the case's step count, in order, each once.
2. **A narrated area is complete.** Every test of an area in `NarratedAreas` is narrated; that is `Annotations` so far.
3. **The snapshot is current.** It has every linked case with its test, no case without a test, and no case without steps. Its message names the command that reads the snapshot again.

### 2. The Annotations area

**Who wrote it.** Three agents narrated the 33 tests besides the pilot ANN-BLK-01, from the snapshot and the pilot as the model. Their rules were those of "Narrate a test" in `automation-tests.md`:

- a step's line comes before its action, in the test's own body;
- titles are short and imperative, with no placeholders and no expected result;
- the code is not reordered;
- `Because` only where a caption would be cryptic.

**What the steps cover.** No case lists its steps in another order than its test acts. Every step has code of its own, except the "Look at …" steps: their line stands before their checks.

**Where the tests needed judgement:**

- **Setup.** What a test prepares before the case's first step (its data, the first page) stays above step 1. The recordings show it as the chapter "Preparation" (section 4).
- **Device branches.**
  - `AnnotationCatalog_ReturnFromSection_RestoresPageMemory`: step 2 sits inside `if (wide)`, and step 5 after the phone's early `return`. The case marks both desktop only, so a phone recording shows steps 1, 3 and 4.
  - `AnnotationAccess_Reader_SeesDetailReadOnly`: one `if (grid) { … } else { … }` was split into two, around `Step(3, …)`, so that step 3 is marked on every device. The order of the actions and checks is unchanged.
- **Helpers that do more than one action.** `ChooseLabelAsync`, `DeleteAsync`, `MoreActionsAsync` and `ExpectRedirectAsync` stay within one step each.
- **`Because`.** 53 sentences in the area, e.g. "no toast is shown" and "the count shows the subject's seven keys". Each stands before a count of 0, a regular expression, or a check whose generated text says little.

### 3. `Describe` where needed (spec section 1)

The first recording of the area showed which targets read badly. These are counted over its 33 timelines, verifications without a `Because`:

| Before | Times | Now |
|---|---|---|
| `button "Reload the catalog" or heading "The catalog could not be loaded" or text "The catalog could not be refreshed" (first)` | 72 | `the loaded catalog or its error` |
| `button /^User menu for /` | 35 | `the user menu` |
| `section#annotations-detail › …` | all of the detail | `the detail › …` |
| `section#annotations-detail › button /^Save/` | 30 | `button "Save"` |
| `dialog "Bulk create annotations" › text /^(Created \d\|No annotations were created)/ or dialog … › alert (first) (first)` | 25 | `the result or its error` |
| `span[aria-live="polite"]` | 13 | `the filter's count` |
| `grid "Annotations" › row with checkbox /^Select …/` | 15 | `the grid's rows of annotations` |
| `region "History" or section#annotations-detail › heading "No history" or … button "Retry" (first) (first)` | 8 | `the history or its empty or error state` |

The table shows 8 of the 15 locators described. The others:

| Page object | Locators |
|---|---|
| `App` | the user menu |
| `DetailPanel` | the root: "the detail" |
| `AnnotationsPage` | the catalog's wait, the filter's count, the active row's announcement, the empty state, the rows |
| `BulkCreateDialog` | the summary, the result, the result or its error, the result's description |
| `AnnotationHistory` | the entries, the wait |
| `DeletedAnnotationBanner` | the banner's text, the wait |
| `AnnotationBulkBar` | the count of selected rows |
| `AnnotationDetail` | the status badge |
| `NewAnnotationDialog` | its fields: `field "Type"`, `field "Subject"`, `field "Name"` |
| `AnnotationForm` | the Save button |

A description also names the locator in Playwright's error messages, so a failure now reads better too.

### 4. Two refinements of the captions (spec section 3)

**The chapter "Preparation".** 25 of the 33 tests do something before their first step: 3 to 39 calls that belong to no step. `recording.vtt`, `chapters.vtt` and `recording.srt` now show that time as the chapter "Preparation". A test without steps gets no such chapter.

**Shortened values.** The generated keys of the tests' data are long, e.g. `uxe.at-20261203-002929-l3ak-4a1f-…-7a25-et-ut`. In the captions, a quoted value longer than 40 characters keeps its first and last 19 characters around `…`. `timeline.json` keeps it whole.

### 5. Size

The 33 recordings of the area run 1,519 s and take 152.8 MB, so 46 s and 4.63 MB per test. That is at the level of the pilot.

For all 245 cases that would be about 1.1 GB, a little above the estimate of phase 1. Before the decision about storage in Testiny is final (the API cannot delete an older recording), note that every full re-recording adds that much.
