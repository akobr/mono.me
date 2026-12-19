# Phase 3 of tHolistic: the Development Guide

Linear: [424-432](https://linear.app/424fun/issue/424-432/tholistic-a-testing-platform-over-the-uiautomation-libraries-with-test).

## Overview

Phase 3 is the third phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap), as [tHolistic Phases 1 to 3](../2026-12-19%20tHolistic%20Phases%201%20to%203.md) details it. It executes the spec [tHolistic Development Guide](../2026-12-19%20tHolistic%20Development%20Guide.md). The platform now has a guide that teaches it, [`guide/`](../../guide/readme.md): sixteen chapters and a `readme.md` with the contents and an index of 104 concepts. Each concept has one home, a section with the problem, the concept, an example, what goes wrong and the reference. Every example of C# or JSON is an excerpt of the repository (137) or a sketch of a phase to come (9, in chapters 11 to 13). Two plain TUnit tests in the admin suite's `Checks/` keep the guide true: `GuideExcerptTests` compares each excerpt with its source and refuses a sketch of a phase that is done, and `GuideLinkTests` resolves each relative link and its anchor. The reference, `tholistic.md`, both suites' pages and the root `CLAUDE.md` link the guide, and the checks workflow now also runs when the guide or the code it quotes changes. The work is on the branch `feat/424-432`. Before this review, 7 tracked files changed (115 lines added, 12 removed), and 25 files are new: the 17 pages of the guide (4930 lines) and 8 files in `src/Platform/UI.Admin.AutomationTests/src/Checks/` (1842 lines). A review of the phase gave 33 findings: 31 problems, two of them reported twice. All were fixed, and they are marked "after the review" below. No test ran against a target, and nothing was written to Testiny or another service. What is left is in [Left for later](#left-for-later).

| Run | Result |
|---|---|
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 46 passed, 0 failed, 0 skipped. 28 before the phase; 18 new: 11 in `GuideExcerptTests` and 7 in `GuideLinkTests`. 8 of them came after the review: one in `GuideExcerptTests`, and all of `GuideLinkTests` |
| `GuideExcerptTests.TheGuidesExamples_ShowTheCode_AsTheRepositoryHasIt`, in that run | "17 chapters, 137 excerpts, 9 sketches", and no problem. The readme counts as a chapter. The sketches are 4 of Phase 4 in chapter 11, 3 of Phase 5 in chapter 12 and 2 of Phase 6 in chapter 13 |
| `GuideLinkTests.TheGuidesLinks_Resolve`, in that run | "17 chapters, 698 relative links", and no problem |
| The category `Checks` alone, before the chapters were written | 14 tests: 13 passed, and the real check failed with `docs/Libraries/Testing/UI.Automation/guide: the guide's folder does not exist`, as expected. The 13 were the check's 9 self tests of then and the 4 tests of `RegexOptionsTests` and `ScenarioModelsTests` |
| `dotnet build --no-incremental` of `src/Platform/UI.Admin.AutomationTests/src`, after the review | Succeeded, with no warning in a new or changed file |
| By hand, with a temporary test that was then removed: excerpts of real files | `SignInTests.cs#SignIn_ShowsOrganizations`, `testsettings.json#$.Target.RoleProjects`, `RefusedRegexOption.cs#RefusedRegexOption` and the whole of `RefusedRegexOption.cs` matched. A fence changed on purpose was reported |
| By hand, then restored: an expected line number of a self test changed | The self test failed, so its assertions compare |
| By hand, then restored: a fence of a chapter broken on purpose | The check named the chapter, the line and the source |
| A script with GitHub's heading slugs over the guide and the pages that link it: `readme.md`, `tholistic.md`, `tholistic-plan.md`, both suites' `automation-tests.md`, `docs/github/workflows.md` and `CLAUDE.md` | 944 relative links, 0 broken. Before the chapters were joined, 3 were broken: the guide's `readme.md` did not exist yet (linked from 01 and 16), and 06 linked `14-validating-changes-with-tholistic.md` |
| The 8 Mermaid diagrams of the guide, parsed with mermaid 11.17.2 of `docs/42for.net` and a stub of the DOM | All parse: 2 sequence diagrams and 6 flowcharts. A broken flowchart is refused, so the parse checks. None was rendered |
| actionlint on `Platform.UI.Admin.AutomationTests-checks.yml`, after the review | No finding |

## What Was Done

### 1. Where the guide lives

As specified: the folder `docs/Libraries/Testing/UI.Automation/guide/`, one file per chapter, numbered in reading order from `01-overview.md` to `16-troubleshooting.md`, and `readme.md` as the table of contents:

| Part of `readme.md` | What it holds |
|---|---|
| The opening | What the guide is and who it is for, and the pages with their jobs: the guide teaches, `readme.md` is the reference, `tholistic.md` describes the platform, and the suites' pages hold each suite's rules and runbook |
| How to read it | The reading paths: 01 to 06 before a first test, 07 to 10 next, 11 to 13 for the phases that are not built yet, 14 before a change that the suites check, 15 for a provider, 16 when a run fails. Then the parts of a chapter |
| Examples that stay true | The excerpt and sketch markers, in inline code, the rules of the checks, and the command that runs them |
| Contents | The 16 chapters, one line each |
| Index of concepts | 104 concepts, each with its home in the guide and its section of the reference. A concept of Phases 4 to 6 points to [tholistic-plan.md](../../tholistic-plan.md), where the reference has nothing yet |

The other pages keep their roles and link the guide (section 6).

### 2. The shape of a chapter

Every chapter has the spec's parts: `# NN Title`, `## What you will learn` in two or three sentences, a `##` section per concept, `## Try it` and `## Where to go next`. A concept's section has its parts in bold labels, in the spec's order: **The problem.**, **The concept.**, **Example.**, **What goes wrong.** and **Reference.**

- **What goes wrong** quotes the messages of the code: a check's message, a skip reason, a settings error.
- **Try it** says what each command needs: nothing, the admin UI's mock build, Docker, or a target with secrets.
- **Where to go next** names the next chapter first, then later ones.

There are eight Mermaid diagrams. Each shows an order or a fan-out that a list does not: the run's lifecycle (01), two tests of one user sharing the cached storage state (03), a test's way through a run (06), who asks for which capability (07), the dispatcher with the replay of a run (08), the publishing of a recording set (09), the project references of the journeys (13), and where the providers plug in (15). The three that the spec names are among them: the run's lifecycle, the providers and the recording pipeline.

The chapters were written in six groups: 01 and 02, 03 and 05, 04 and 06, 07 and 08, 09 and 10, and 11 to 16. One pass then joined them:

- it wrote the guide's `readme.md`;
- it put "Where to go next" in reading order;
- it replaced each excerpt that showed a concept a second time with a link to the concept's home, so 135 excerpts became 132;
- it gave the sections of 03 to 08 the same labels as the others.

| Deviation | Reason |
|---|---|
| Some sections have no **Example.** label: where a concept has several parts, each part's example follows the part. The guide's readme says so | An example next to the part it shows reads better than one example after all the parts |

### 3. Examples that stay true

New in `src/Platform/UI.Admin.AutomationTests/src/Checks/`, namespace `_42.Platform.UI.Admin.AutomationTests.Checks`:

| File | Lines | What it holds |
|---|---|---|
| `GuideExcerpts.cs` | 730 | The check. `GuideFolder` (`docs/Libraries/Testing/UI.Automation/guide`), `DonePhases` (1, 2, 3), `PhasesToCome` (4, 5, 6) and `MarkedLanguages` (`csharp`, `cs`, `json`, `jsonc`). `Check(IFileSystem, repository, folder = GuideFolder)` reads every `.md` file under the folder, subfolders included, in the order of their paths. `CheckChapter(IFileSystem, repository, chapter, markdown)` checks one chapter. After the review, `CheckRepository(IFileSystem)` checks the guide of the repository that holds the test assembly |
| `GuideExcerptReport.cs` | 18 | `GuideExcerptReport(Chapters, Excerpts, Problems, Sketches)` and `Combine` |
| `GuideProblem.cs` | 12 | `GuideProblem(Chapter, Line, Message)`, printed `<chapter>:<line>: <message>`, the chapter as a path from the repository root. After the review the link check uses it too |
| `GuideSketch.cs` | 11 | `GuideSketch(Chapter, Line, Phase)` |
| `GuideExcerptTests.cs` | 544 | The real check and 10 self tests (section 7) |

The rules, as built:

- **A marker** is `<!-- excerpt: <path>#<selector> -->` or `<!-- sketch: Phase N -->`. A fenced code block follows it, after at most one blank line. The path is relative to the repository, with `/`.
- **C#:** the selector is a name, `Name` or `Type.Name`, with more parts for nested types. A constructor is `Type.Type`. The check reads the file with Roslyn's syntax tree, without a compilation. The fence is the declaration as `node.ToString()` gives it. It is compared line by line after the indentation of the first line is put back, the common indentation is removed and trailing whitespace is ignored. Lines end with LF for the comparison, so a source with CRLF matches.
- **JSON:** the selector is a path, `$.a.b` with `[n]` for an item and `['a.b']` for a name with a dot. The fence and the value are compared as JSON, with `JsonNode.DeepEquals`, so objects match in any order of their properties. Comments and trailing commas are allowed on both sides.
- **A whole file:** without a `#`, the fence is the whole file, compared as text. Trailing whitespace and final blank lines are ignored.
- **Fences without a marker:** every fence of `csharp`, `cs`, `json` or `jsonc` must be an excerpt or a sketch. A fence of another language needs no marker. A marker inside a fence is the fence's text, and a fence inside a list item counts.
- **Sketches:** a sketch of a phase in `DonePhases` is a problem. So is a sketch of a phase that is not in `PhasesToCome`.
- **One run, every problem:** the check collects every problem before the test fails.

The messages, each after `<chapter>:<line>: `:

| Message | When |
|---|---|
| `the excerpt's file <path> does not exist` | The source is missing |
| `<path> declares no <selector>` | No declaration has the name |
| `<selector> names N declarations of <path> (lines a, b), such as overloads: excerpt another member, whose name is its own` | Several declarations share the name |
| `the fence differs from <path>#<selector>: line X has "…" where line Y of the source has "…"` | The first line that differs, with its line in the chapter and in the source. Two other forms say that the fence ends before the source, or goes on after it |
| `<path> has no $.a.b: $.a has no property b` | A JSON path is missing; other forms say that an array has fewer items, or that a value is not an object or an array |
| `the fence differs from <path>#$… at $…: the fence has …, the source has …` | A JSON value differs; either side can be "nothing" |
| `the fence is not JSON: …`, `<path> is not JSON: …` | Either side does not parse |
| `a sketch of Phase N, which is done: show its code by an excerpt (…)` | A sketch of a phase that is done |
| `a sketch of Phase N: a sketch shows only the code of a phase to come, Phase 4, 5, 6` | A sketch of another phase |
| `the marker has no fence: a fenced code block follows a marker, after at most one blank line` | A marker without its fence |
| `a csharp fence without a marker: put <!-- excerpt: <path>#<selector> --> before it, or <!-- sketch: Phase N --> for the code of a phase to come` | A fence of C# or JSON without a marker |
| `the marker does not read as <!-- excerpt: <path>#<selector> --> or <!-- sketch: Phase N -->` | A malformed marker |
| `the fence is not closed: …` | An unclosed fence |

Others cover a path outside the repository, a name that is not valid C#, a malformed JSON path, and a selector on a file that is neither `.cs` nor `.json`. A missing folder gives `docs/Libraries/Testing/UI.Automation/guide: the guide's folder does not exist`, without a line.

The real check, `TheGuidesExamples_ShowTheCode_AsTheRepositoryHasIt`, has category `Checks` and `[Unreported]`, like the other checks of sources. It prints a summary line and every sketch, and fails with every problem at once. Outside the repository it skips with "The test assembly runs outside the repository, so the guide and the sources are not at hand."

| Deviation | Reason |
|---|---|
| The guide names a member with its type, `SignInTests.cs#SignInTests.SignIn_ShowsOrganizations`. The spec's form, `#SignIn_ShowsOrganizations`, works too | With its type, a marker says where the member is, and stays unique when a nested type has a member of the same name |
| A constructor is `Type.Type`, so `Type` alone is the type | The spec does not say how to name a constructor |
| A name of several declarations, such as overloads, is a problem that names their lines | The check cannot tell which declaration the fence shows |
| The excerpt includes the declaration's attributes but not the comments above it. The first line's indentation is put back before the common indentation is removed | That is what Roslyn's `node.ToString()` gives: it leaves out the leading trivia. Its first line has no indentation, so without the first line's indentation nothing would be removed from a nested member |
| A whole file is an excerpt without a selector, compared as text. The guide has three: `testsettings.dev.json` with its comments, the case file `SCH-TYP-06.md` and the model file `SchemaRestoreTests.json` | A settings file with its comments, a case file and a model file are examples as a whole |
| Only fences of `csharp`, `cs`, `json` and `jsonc` need a marker. A fence of a shell, YAML, markdown, Mermaid or xml needs none | The spec's excerpts are C# members and JSON paths. Commands and diagrams are not code of the repository. The two xml fences are therefore not checked ([Left for later](#left-for-later)) |
| A marker inside a fence is the fence's text | A page can show the grammar in a markdown fence without making it a marker |
| A sketch of a phase outside `PhasesToCome` is a problem | Only Phases 4 to 6 may be sketched, so a typo such as `Phase 44` fails |
| After the review, `CheckRepository(IFileSystem)` decides the skip. It gives `null` without `42.mono.slnx` in a folder above the test assembly (`NarrationTests.FindRepository`) | So a self test can run the skip on a `MockFileSystem` (section 7) |

### 4. The chapters and their concepts

Every concept of the spec's table has its section. The sections are the chapters' `##` headings, not counting "What you will learn", "Try it" and "Where to go next":

| Chapter | Sections | Excerpts | Sketches | Diagram |
|---|---|---|---|---|
| [01 Overview](../../guide/01-overview.md) | tHolistic and its packages; the engine-neutral runtime and the TUnit adapter; a session and a test's scope; what a suite owns; the evidence of a run | 5 | – | The run's lifecycle |
| [02 A first test](../../guide/02-first-test.md) | The setup of a suite; settings layers and profiles; skipping without a target; the target check | 8 | – | – |
| [03 Browser tests](../../guide/03-browser-tests.md) | `UiTest`; page objects; steps and `Because`; sign-in flows and the cached storage state; the pool of users and `[UserRole]`; the layouts, `[DesktopOnly]` and `[PhoneOnly]`; the mock target; browser providers, local and BrowserStack | 15 | – | Two tests of one user |
| [04 Tests without a browser](../../guide/04-tests-without-a-browser.md) | `AutomationTest`; running a command line; homes and working directories; the terminal and the fake editor; machines | 12 | – | – |
| [05 Test data](../../guide/05-test-data.md) | `SeededData` and the run's seed; generated values with Bogus; data is kept; names are unique; a disposable project for destructive tests | 11 | – | – |
| [06 Selecting and shaping runs](../../guide/06-selecting-and-shaping-runs.md) | Categories; the tree node filter; requirements of a test; parallel limits; retries; the Elementary set as a pull request gate | 10 | – | A test's way through a run |
| [07 Cases and test management](../../guide/07-cases-and-test-management.md) | Case links; systems and providers; capabilities; the case system; Testiny; repository mode; case files; ids and aliases; catalogues; the catalogue check; command coverage | 16 | – | Who asks for which capability |
| [08 Reporting](../../guide/08-reporting.md) | The reporter contract; the dispatcher and `results.jsonl`; replaying a run; run names and descriptions; unmapped tests; transient failures and retries | 10 | – | The dispatcher and the replay |
| [09 Recordings](../../guide/09-recordings.md) | The recording mode; narration and its checks; the timeline, captions and chapters; terminal recordings; recording sets and their names; publishing; recording stores, folder and Azure Blob; the player and its helper; the recording selector, the freshness check and `Record-Tests.ps1`; the QA review with Claude | 15 | – | Publishing a set |
| [10 Scenario models](../../guide/10-scenario-models.md) | A test as data plus steps; the model file and its descriptors; `JsonModels`; a variant's identity and case; when a family of tests becomes one method | 8 | – | – |
| [11 The plan of a run](../../guide/11-the-plan-of-a-run.md) | The plan file; the same commit gives the same plan; comparing two runs | 1 | 4, Phase 4 | – |
| [12 Step libraries and shared fixtures](../../guide/12-step-libraries-and-shared-fixtures.md) | Business actions as step classes; fixtures shared by key; keeping the narration in the test | 2 | 3, Phase 5 | – |
| [13 Journeys](../../guide/13-journeys.md) | A scenario across the admin UI, sform and the API; the shared page objects and runner; limits on sessions | 2 | 2, Phase 6 | The project references |
| [14 Validating changes with tHolistic](../../guide/14-validating-changes.md) | Cases as the contract; narration links a case to its test; recordings and reviews as evidence; stable ids and seeds; what an agent runs; what to read when a check fails | 6 | – | – |
| [15 Extending the platform](../../guide/15-extending-the-platform.md) | A test management system; a recording store; a reviewer of recordings; a browser provider; a sign-in flow; testing a provider against fakes | 10 | – | Where the providers plug in |
| [16 Troubleshooting](../../guide/16-troubleshooting.md) | Skip reasons; the settings validator; every test fails at once; blocked tests; the checks of the sources; reporting and the tools around a suite; exit codes | 6 | – | – |

The 137 excerpts:

- **By source:** 66 are from the libraries in `src/Libraries/Testing/`, 7 of them from their test projects. 35 are from the admin suite, 32 from the CLI suite and 3 from `Automation.Shared`. One is a case file in `docs/Platform/Cli.AutomationTests/cases/`.
- **By kind:** 118 are C# declarations, 16 are JSON paths and 3 are whole files.
- **No marker appears twice:** every concept is shown in its home, and other chapters link it.

Chapter 14 is in `14-validating-changes.md`; its title stays "14 Validating changes with tHolistic".

| Deviation | Reason |
|---|---|
| 06 calls the Elementary set the planned gate of a pull request. It says that a pull request runs only the target-free checks today (after the review) | The run workflows of both suites run only by hand or when another workflow calls them. Gating pull requests on the Elementary set is a follow-up |
| A test's id has its home in 14, "Stable ids and seeds", with the excerpt of `TestIdentityFactory.CreateId`, not in 11 (after the review). 05, 10 and 11 link it | The id exists today and keys the data seed, the artifact folder and the reports. Chapter 11 describes Phase 4, which is not built, and a reader who skips 11 to 13 would miss the id |
| 15, "A browser provider", says that a TUnit suite cannot plug in a provider of its own today. Only a host that starts `AutomationSession` itself can set `AutomationSessionOptions.BrowserProviderFactory`, and a new provider is a change of the runtime. 03 says the same, and links 15 | The code: the TUnit adapter builds the session's options from the setup, which has no browser provider, and `BrowserProviderKind` is `Local` or `BrowserStack`. The spec lists a browser provider among the providers that chapter 15 teaches to write |
| 07, "Catalogues", explains the Mode column of both catalogues (after the review). The admin suite has B, D, Ph, M (mock only) and P. The CLI suite has U (the default), F, M (`[MachineOnly]`), T, E, X:Feature and P | The chapters from 03 on use the modes, and M means two things |
| 08, "The reporter contract", explains `[assembly: ReportResults]` (after the review), and 02 links it | A suite declares it next to its setup (02), and no chapter explained it |

### 5. Writing it

- **Chapters 01 to 10** describe the code on the branch: `main` with Phases 1 and 2. 07 and 09 take in Phase 2's providers, recording stores and repository mode. 10 takes in Phase 1's models, with the CLI suite's `SchemaRestoreTests`.
- **Chapters 11 to 13** open with **Not built yet.** and name the phase that builds their code. Their sketches are not compiled, and their names are proposals: for example `PlanRun` and `RunPlan` (11), `OrganizationSteps` and `SchemaCatalogFixture` (12), and `JourneyTest` and `JourneyLimit` (13).
- **Chapter 14** states how tHolistic serves its goal, the validation of changes that people and agents make. The root `CLAUDE.md` has a new line in the Testing section's rules for the suites: "Before you push a change that these suites check (a test, a page object, `sform`, the admin UI, `Automation.Shared` or a UI.Automation package), read chapter 14 of the guide …".
- **The suites' pages:** each section that the guide explains keeps its suite's rules and links its chapter (section 6).

| Deviation | Reason |
|---|---|
| Chapters 11 to 13 also show what exists today, by five excerpts. They are `TestIdentity` (11), `AuthKitHostedPage.EnterCredentialsAsync` and `RecordingSelector.ProjectFolder` (12), and `SformLocator.RecordedPath` and `BrowserStackSessionLimitAttribute.SessionLimit` (13) | A sketch shows only what a phase adds. What it builds on is real code, which the check keeps true |
| The table "What an agent runs" in 14 has the guide's checks in the rows of the CLI suite and of a package. It also has a row of its own for the guide and the pages it links (after the review) | The guide quotes the code of both suites (67 excerpts) and of the packages (66). An agent that followed the table after a rename there would not run the check that the rename breaks |
| The line in `CLAUDE.md` also says: "Fix the code, the test or the case; never change a check, a snapshot or a catalogue only to make it pass." | Chapter 14: they are the contract that the change is checked against |

### 6. Docs

| File | Change |
|---|---|
| `docs/Libraries/Testing/UI.Automation/guide/` (new) | The 16 chapters and `readme.md` |
| `docs/Libraries/Testing/UI.Automation/readme.md` | At its top: "Learning the platform? Start with the development guide …. This page is the reference." Last, its Browser providers section says what chapters 03 and 15 say: only a host that starts `AutomationSession` itself can set `AutomationSessionOptions.BrowserProviderFactory`, and a TUnit suite cannot yet |
| `docs/Libraries/Testing/UI.Automation/tholistic.md` | A paragraph near the top that sends learners to the guide. The guide's row in the pages table. Phase 3's row: Implemented, and with this review its link. The line "The development guide comes with Phase 3, in `guide/`." is gone |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | An opening paragraph, and a line "In the guide: …" under 16 sections. The suite's rules are unchanged |
| `docs/Platform/Cli.AutomationTests/automation-tests.md` | The same opening paragraph, and an "In the guide" line under 25 sections. The Elementary set lists 13 cases, with ACC-PRS-01 |
| `CLAUDE.md` | The UI automation line of the tech stack names the guide. The Testing section points agents to chapter 14 (section 5). After the review, the line of `Platform.UI.Admin.AutomationTests-checks.yml` has its new paths and the guide's checks |
| `docs/github/workflows.md` | After the review, the row of `Platform.UI.Admin.AutomationTests-checks` has its new paths and the guide's checks |
| `.github/workflows/Platform.UI.Admin.AutomationTests-checks.yml` | After the review, new paths for pull requests and pushes: `src/Platform/Cli.AutomationTests/**`, `docs/Libraries/Testing/UI.Automation/**`, `docs/Platform/UI.Admin.AutomationTests/**`, `docs/Platform/Cli.AutomationTests/**` and `docs/github/workflows.md`. Its header says why, and names the guide's checks |

`tholistic-plan.md` says, last, that the guide is in `guide/`, with its link. The spec is unchanged.

| Deviation | Reason |
|---|---|
| The checks workflow runs on the guide, the CLI suite, the docs of the libraries and the suites' pages (after the review). The spec does not name the workflow | Before, only the admin suite, `Automation.Shared`, the libraries, `Directory.Packages.props` and the workflow itself started it. The guide quotes the CLI suite's code and one of its case files, and links the reference and the suites' pages. Without these paths, a pull request that changed only the guide, or only that code, passed with a broken guide |
| The CLI page's Elementary set has 13 cases. It listed 12 | The code has 13 `[Elementary]` tests. ACC-PRS-01, in `Tests/Account/ProjectSettingsTests.cs`, was missing. Chapter 06's writer found it |

### 7. Tests

| Class | Tests |
|---|---|
| `GuideExcerptTests` (category `Checks`, `[Unreported]`) | The real check, and 10 self tests on a `MockFileSystem` rooted at `/repo`, with the C# sample in CRLF: `AnExcerpt_OfACSharpMember_MatchesApartFromIndentation` (a method with its attribute and an inner comment, a nested property in a list item, `Sample.Sample` and `Sample.Nested`), `AnExcerpt_OfAJsonPath_IsComparedAsJson`, `AnExcerpt_OfAWholeFile_IsComparedAsText`, `AChangedMember_FailsWithTheFirstLineThatDiffers`, `AMissingMember_AnAmbiguousMember_AndAMissingFile_FailAtOnce` (also a path that leaves the repository and a name that is not C#), `AJsonPath_ThatIsMissing_OrWhoseValueDiffers_Fails`, `ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed`, `AFenceOfCSharpOrJson_WithoutAMarker_Fails_AndAMarkerWithoutAFence` (also a bash fence, a marker in a markdown fence, two blank lines after a marker, a malformed marker and a marker at the end of the file), `TheCheck_ReadsEveryChapterOfTheFolder` (subfolders, a file that is not `.md`, an unclosed fence, a missing folder), and after the review `TheCheck_SkipsOutsideTheRepository_AndReadsTheGuideInIt` |
| `GuideLinkTests` (category `Checks`, `[Unreported]`, after the review) | The real check, `TheGuidesLinks_Resolve`, and 6 self tests: `ALink_ToAPage_ItsHeadings_AndItsHtmlAnchors_Resolves`, `ABrokenLink_FailsWithTheChapterAndTheLine`, `ALink_InAFenceOrInCode_IsText`, `TheSlugOfAHeading_IsGitHubs`, `TheCheck_SkipsOutsideTheRepository_AndReadsTheGuideInIt` and `TheCheck_ReadsEveryChapterOfTheFolder` |

The link check is `GuideLinks.cs` (313 lines), with `GuideLinkReport.cs` (17 lines):

- **What it reads:** every relative link of a chapter: `[text](target)`, an image, or a reference definition `[label]: target`.
- **What it skips:** a target with a scheme, such as `https:`, and the text of fences and of inline code spans of any length.
- **The path:** it is URL-decoded and must name a file or a folder of the repository. An empty path is the chapter itself, and a path outside the repository is a problem.
- **The anchor:** it must be a heading of the markdown page it links, by GitHub's slugs, with `-1`, `-2` … for a heading that repeats, or an `<a id>` or `<a name>` of the page. An anchor into a file that is not markdown is a problem.
- **Outside the repository:** `GuideLinks.CheckRepository` gives `null`, and the test skips with "The test assembly runs outside the repository, so the guide is not at hand."

What spec section 7 asks for, and where it is:

| Spec section 7 | Test |
|---|---|
| An excerpt of a C# member, matched apart from indentation, and of a JSON property path | `AnExcerpt_OfACSharpMember_MatchesApartFromIndentation`, `AnExcerpt_OfAJsonPath_IsComparedAsJson`, and `AnExcerpt_OfAWholeFile_IsComparedAsText` for a whole file |
| A changed member, a missing member and a missing file each fail with the marker's chapter and line | `AChangedMember_FailsWithTheFirstLineThatDiffers`, `AMissingMember_AnAmbiguousMember_AndAMissingFile_FailAtOnce`, `AJsonPath_ThatIsMissing_OrWhoseValueDiffers_Fails` |
| A sketch of a phase that is done fails | `ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed` |
| The test skips outside the repository | `TheCheck_SkipsOutsideTheRepository_AndReadsTheGuideInIt`, in both classes, after the review |
| The links of the guide are checked by a link check over `docs/` | `GuideLinkTests`, after the review (below) |

| Deviation | Reason |
|---|---|
| The links are checked by a plain test of the guide's folder, `GuideLinkTests`, next to the excerpt check (after the review). The spec planned "a link check over `docs/`" | No link check over `docs/` existed: no workflow runs one, and the VitePress build covers only `docs/42for.net`. The pages that link the guide were checked by a script (the table of the overview), not by a test |
| The self tests' C# sample has CRLF line ends | On Windows the sources are checked out with CRLF (`core.autocrlf`), and the chapters are written with LF, so a self test shows that they match |

## Left for later

Chapters 11 to 13 are finished by Phases 4 to 6:

- Each phase replaces its sketches with excerpts: Phase 4 the 4 of chapter 11, Phase 5 the 3 of chapter 12, and Phase 6 the 2 of chapter 13.
- Each moves its number from `PhasesToCome` to `DonePhases` in `GuideExcerpts.cs`, so that a sketch left behind fails.
- Each spec lists its chapter in its "Done when", as spec section 5 asks. Phases 4 to 6 have no spec yet.

The commands of the chapters' "Try it" sections did not run in this phase, apart from the admin suite's `Checks` and `Narration` (the overview). The messages that the chapters quote come from the code; some, such as 07's alias failures and the shape of 04's `SformAssertionException`, are not from a captured run:

| Run | Expected |
|---|---|
| The commands that need nothing: the library tests of 03, 05, 08 and 15 (`*StorageStateCacheTests`, `*SeededDataTests`, `*ReportingDispatcherTests`, `*TestinyRecordingSourceTests`, the Testiny and Azure Blob test projects); the CLI suite's self tests and checks (04's `SelfTest`, `SformRunnerSelfTests` and `EditorThroughSformSelfTests`, 06's `SelfTest` and `Coverage`, 07's `Coverage` and `CaseFilesTests`, 10's `Coverage`); `--list-tests` (01, 06, 10, 11) | They pass, or list the tests that the chapters name |
| The runs without a target: the admin suite's `SignIn_ShowsOrganizations` (01), the CLI suite's Elementary set (02) and `Story_SetGet_RoundTrip` (16) | Each test is skipped with its reason, and the run exits `0` |
| 12's `DevicePageSelfTests`, with Playwright's Chromium | They pass |
| By hand, then restored: 07's `testiny` alias of SCH-TYP-06 changed from 491 to 492, and 10's `"kind"` misspelled as `"annotaton"` | The failures that the chapters quote |
| `UITESTS_PROFILE=nosuch` (02) and `UITESTS_PROFILE=nonexistent` (16) | Every test fails at once with the settings error, and the run exits `2` |
| On the admin UI's mock build (`npm run dev:mock`, port 5174): `SignIn_ShowsOrganizations` with its trace (01 to 03), `Target:Organization=nosuch` (02), the layouts with `mock,mobile` (03), the purge and the reruns with one seed (05), and the Elementary set (08) | The results that the chapters describe. For example, the target check fails every test with `Target:Organization 'nosuch' was not found: …`, the `[PhoneOnly]` test runs while the two `[DesktopOnly]` tests skip, the purge skips with its reason, and one seed gives the same generated key in two runs, apart from the run's id |
| 09's `TerminalRecordingDemo` with Playwright's Chromium, and `Record-Tests.ps1 -Preview -Selection Cases -Cases 1` with Docker | A terminal recording in `.recordings/cli-demo`, and case 1 recorded without publishing |
| The `dev` profile against the local platform (04, 06, 10, 11, 13), with the pools' passwords | The tests that the chapters run pass |

Open points that this phase found and did not change (the reference's sentence on `BrowserProviderFactory` and the line of `tholistic-plan.md` on the guide were changed last, after this list was written):

- A TUnit suite has no seam for a browser provider of its own: the adapter builds the session's options from the setup. A seam in the setup would let a suite plug one in without a change of the runtime.
- The two xml fences are not checked: 01's `ProjectReference` items of the admin suite, and 10's `EmbeddedResource` item.
- 09's excerpt `case-steps.json#$.cases[0]` follows Testiny's case 1. When `CaseStepsSnapshotUpdate` writes a change of that case, the check fails until the fence is copied again.
- Only the guide's links are checked by a test. The rest of `docs/` has no link check.

The spec's "Done when" holds:

- chapters 01 to 10, 14, 15 and 16 are written, and 11 to 13 exist with their sketches;
- every concept of the table has its section with an example (07's repository mode after the review);
- `GuideExcerptTests` passes, and the guide's links resolve;
- `readme.md`, `tholistic.md` and both suites' pages link the guide.

So Phase 3 is done. Its chapters 11 to 13 are finished by Phases 4 to 6.
