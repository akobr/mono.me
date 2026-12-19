# tHolistic Development Guide

> **Status:** plan, before writing. It details Phase 3 of the [tHolistic roadmap](../tholistic-plan.md#roadmap). Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test). The choices this spec makes are in [Decisions](#decisions).

## Problem

The knowledge of how to write and run tests on the platform is spread across many pages, and none of them teaches:

- **The library guide**, [readme.md](../readme.md), about 600 lines, is a reference: every package, setting, attribute and contract, with little on why or when.
- **The suites' pages**, `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` (459 lines) and `docs/Platform/Cli.AutomationTests/automation-tests.md` (671 lines), describe each suite's own rules: its users, its data, its catalogue and its CI.
- **The specs and reviews** in this `specs/` folder and next to the suites record decisions, not how to use them.
- **The prototype's pages** ([tholistic-prototype.md](../tholistic-prototype.md) and the pages it links) describe ideas that the platform takes over in a different form.

A developer or an agent who writes a first test has to read all of them to learn what a case link is, why a step has a number, when a test is Elementary, or how a recording is checked. The phases of the roadmap add more concepts: scenario models, test management providers, recording stores, the plan of a run, step libraries and journeys. Without one guide that explains each concept with an example, every phase widens the gap.

## Current State

| Page | Kind | What it covers |
|---|---|---|
| [readme.md](../readme.md) | Reference | Packages, how a run works, settings by section, `IUiAutomationSetup`, browser providers, `UiTest`, the recording mode, `AutomationTest`, attributes and filters, reporting and Testiny, adopting the framework, running, limits |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | Suite | Run, configure, users and roles, the target check, the mock target, data rules, the Elementary set, the catalogue, write, record and narrate a test, Testiny, BrowserStack, CI, troubleshooting |
| `docs/Platform/Cli.AutomationTests/automation-tests.md` | Suite | Run, configure, running `sform`, sign-in, machines, the target check, write a test (`CliTest`, `SformProcess`, attributes, data, examples, the fake editor), record a test, self tests, command coverage, the catalogue check, CI |
| `docs/Platform/*/test-cases.md` | Catalogue | Every case with its reference, Testiny id and test |
| [tholistic.md](../tholistic.md), [tholistic-plan.md](../tholistic-plan.md) | Platform | What tHolistic is, and the roadmap |

No page shows a concept from the problem it solves to a test that uses it.

## Proposed Changes

### 1. Where the guide lives

The guide is a folder of chapters, `docs/Libraries/Testing/UI.Automation/guide/`, with `readme.md` as its table of contents. A chapter is one file, numbered so that the folder lists in reading order: `01-overview.md`, `02-first-test.md`, and so on.

Each page keeps its role, and they link to each other instead of repeating each other:

| Page | Role | Rule |
|---|---|---|
| The guide | Teaches: the problem, the concept, an example, the pitfalls | Never copies a table of settings or members; links the reference |
| [readme.md](../readme.md) | The reference of the libraries | Gets a link to the guide at its top |
| The suites' `automation-tests.md` | The rules and the runbook of one suite | Each section that the guide explains links its chapter |
| [tholistic.md](../tholistic.md) | What the platform is | Links the guide as the place to start |

### 2. The shape of a chapter

Every chapter has the same parts, so a reader knows where to look:

1. **What you will learn:** two or three sentences.
2. **The concepts:** a section per concept, each with:
   - the problem the concept solves, in one paragraph;
   - the concept, in plain words;
   - an example (see [3](#3-examples-that-stay-true));
   - what goes wrong and how it shows, such as a check's message or a skip reason;
   - a link to the reference.
3. **Try it:** a command that runs the example, such as a `--treenode-filter` of a real test.
4. **Where to go next.**

A diagram is Mermaid, only where it shows more than a list can: the run's lifecycle, the providers, the recording pipeline.

### 3. Examples that stay true

An example is one of two kinds:

- **An excerpt** of real code in the repository, such as a test, a setup or a settings file. Its fence is preceded by a marker that names the source and the member:

  ```markdown
  <!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Access/SignInTests.cs#SignIn_ShowsOrganizations -->
  ```

  A check reads every marker, finds the member with Roslyn's syntax tree (as `TestNarration` does), and fails when the fence differs from the member's source, apart from indentation. A JSON excerpt names a property path instead of a member. The check is a plain TUnit test, `GuideExcerptTests`, in the admin suite's `Checks/`, which already references `Microsoft.CodeAnalysis.CSharp`. Like the other checks of sources, it skips when the test assembly runs outside the repository.
- **A sketch,** for a concept whose code does not exist yet. It is marked `<!-- sketch: Phase N -->`, and the phase that builds the code replaces it with an excerpt. The check lists the sketches, and a sketch of a finished phase fails.

So the guide shows code that compiles, and a rename or a refactor that breaks an example fails a check, instead of leaving the guide wrong.

### 4. The chapters and their concepts

Every concept of the platform appears in exactly one chapter, which is the concept's home; other chapters link to it. The chapters that need a later phase are written with that phase.

| Chapter | Concepts | Examples from |
|---|---|---|
| 01 Overview | tHolistic and its packages; the engine-neutral runtime and the TUnit adapter; a session and a test's scope; what a suite owns; the evidence of a run: results, artifacts, recordings, reviews | [tholistic.md](../tholistic.md); `UI.Automation.Runtime/src/AutomationSession.cs`, `TestScope.cs` |
| 02 A first test | `IUiAutomationSetup` and `[UiAutomationSetup<T>]`; settings layers and profiles (`testsettings*.json`, user secrets, `UITESTS_*`, `--test-parameter`); skipping without a target; the target check | `UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs`, `PlatformTargetCheck.cs`, `testsettings.json` |
| 03 Browser tests | `UiTest`; page objects; `Step(n, "…")` and `Because`; sign-in flows and the cached storage state; the pool of users and `[UserRole]`; the layouts (`[DesktopOnly]`, `[PhoneOnly]`); the mock target; browser providers, local and BrowserStack | `Tests/Access/SignInTests.cs`, `Pages/`, `PlatformTest.cs` |
| 04 Tests without a browser | `AutomationTest`; running a command line (`CliTest`, `SformProcess`, `SformResult`); homes and working directories; the terminal and the fake editor; machines | `Cli.AutomationTests/src/CliTest.cs`, `Running/`, `Tests/Account/AccessPointTests.cs` |
| 05 Test data | `SeededData` and the run's seed; generated values with Bogus; the data rules: data is kept, names are unique, a disposable project for destructive tests (`[DisposableProject]`) | `PlatformTest.cs`, the suites' "Data rules" |
| 06 Selecting and shaping runs | Categories: `[Elementary]`, `[Area]`, `[Serial]`, `Area-`; `[RequiresProvider]`, `[RequiresEngine]` and the CLI's `Requires-` and `Machine-` categories; `--treenode-filter`; `[ConfiguredRetry]`; parallel limits and `[BrowserStackSessionLimit]`; the Elementary set as a PR gate | `UI.Automation.Runtime.TUnit/src/*Attribute.cs`, the CI workflows |
| 07 Cases and test management | `[TestCase]` and `TestCaseLink`; systems and providers; the capabilities; `Reporting:CaseSystem`; Testiny; repository mode, case files, ids and aliases; catalogues and the index page; the catalogue check and `[Covers]`; command coverage | `Cli.AutomationTests/src/Coverage/`, the case files of the pilot (Phase 2) |
| 08 Reporting | The reporter contract; the dispatcher and `results.jsonl`; replaying a run; run names and descriptions; unmapped tests; transient failures and retries | `UI.Automation.Runtime/src/Reporting/`, `UI.Automation.Reporting.Testiny/src/TestinyTestRunReporter.cs` |
| 09 Recordings | The recording mode; narration and its checks; the timeline, captions and chapters; terminal recordings; recording sets and their names; publishing; recording stores, folder and Azure Blob; the player and its helper; the recording selector, the freshness check and `Record-Tests.ps1`; the QA review with Claude | `UI.Admin.AutomationTests/src/Narration/`, `scripts/Record-Tests.ps1`, `UI.Automation.Review.Anthropic/src/` |
| 10 Scenario models | A test as data plus steps; the model file and its descriptors (`$name`, `$case`, `$labels`, `$skip`); `JsonModels`; a variant's identity and case; when a family of tests becomes one method | The pilot of [Phase 1](2026-12-19%20Scenario%20Models%20as%20Data.md), `SchemaRestoreTests` |
| 11 The plan of a run | `plan.json`; determinism: the same commit gives the same plan; comparing two runs | Phase 4 |
| 12 Step libraries and shared fixtures | Business actions as step classes; fixtures shared by key; keeping the narration in the test | Phase 5 |
| 13 Journeys | A scenario across the admin UI, `sform` and the API; the shared page objects and runner; limits on sessions | Phase 6 |
| 14 Validating changes with tHolistic | Why holistic tests: cases as the contract, narration as the link between a case and its test, recordings and reviews as evidence, stable ids and seeds; what an agent that changes code runs, and what it reads when a check fails | The checks of both suites, the CI workflows, `CLAUDE.md` |
| 15 Extending the platform | Writing a provider: a test management system, a recording store, a reviewer, a browser provider, a sign-in flow; testing it against fakes | `UI.Automation.Reporting.Testiny/test`, the Phase 2 packages |
| 16 Troubleshooting | The messages of the checks and of the settings validator, skip reasons, and what each one means | The suites' "Troubleshooting" |

The guide's `readme.md` ends with an index of the concepts: each concept with its chapter and its section of the reference.

### 5. Writing it

- Chapters 01 to 09 describe what is on `main` and come first. Chapters 07 and 09 take in Phase 2's providers and stores, and chapter 10 takes in Phase 1's models, so that Phase 3 starts once both phases are done.
- Chapters 11 to 13 start as a page with their concepts and sketches. Each later phase finishes its chapter, and its spec lists that in its "Done when".
- Chapter 14 states how tHolistic serves its goal, the validation of changes that people and agents make. The root `CLAUDE.md` gets a line that points agents to it, next to the existing rules for the suites.
- A section of a suite's `automation-tests.md` that the guide now explains keeps its suite-specific rules and links the chapter for the rest.

**Done when:**

- chapters 01 to 10, 14, 15 and 16 are written, and 11 to 13 exist with their sketches;
- every concept of the table in [4](#4-the-chapters-and-their-concepts) has its section with an example;
- `GuideExcerptTests` passes, and the guide's links resolve;
- [readme.md](../readme.md), [tholistic.md](../tholistic.md) and both suites' pages link the guide.

### 6. Docs

- The guide itself, in `docs/Libraries/Testing/UI.Automation/guide/`.
- [readme.md](../readme.md): a line at its top that sends readers who are learning to the guide.
- [tholistic.md](../tholistic.md): the guide in its pages table.
- Both suites' `automation-tests.md`: links from the sections that the guide explains.
- The root `CLAUDE.md`: the pointer of [5](#5-writing-it).

### 7. Tests

- `GuideExcerptTests` in `src/Platform/UI.Admin.AutomationTests/src/Checks/`:
  - an excerpt of a C# member, matched apart from indentation, and of a JSON property path;
  - a changed member, a missing member and a missing file each fail with the marker's chapter and line;
  - a sketch of a phase that is done fails;
  - the test skips outside the repository.
- The links of the guide are checked like the other docs, by a link check over `docs/`.

## Decisions

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| A folder `guide/` with a file per chapter | Chapters of a few hundred lines each, which are easy to review and link | One long `tholistic-guide.md` next to the other tHolistic pages |
| The guide teaches, and `readme.md` stays the reference | Two pages with two jobs, and no settings table kept in two places | The guide replaces `readme.md` |
| Excerpts of real code, checked by a test | An example cannot drift from the code | Examples written for the guide, which rot silently |
| The check in the admin suite's `Checks/` | It already has Roslyn and the other checks of sources | A test project of its own for the docs |
| Chapters 11 to 13 belong to their phases | The guide never describes code that does not exist as if it did | The whole guide after Phase 6 |
| A chapter on validating changes | The platform's goal is the validation of changes, including those that agents make | The goal stated only in [tholistic.md](../tholistic.md) |

## Later

- A short "tHolistic in ten minutes" page for the 42for.net site, made from chapters 01 and 14.
- Generated reference pages from the XML documentation of the packages, if `readme.md` grows too long.
