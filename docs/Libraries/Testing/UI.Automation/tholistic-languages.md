# tHolistic beyond .NET: an investigation

> **Status:** an investigation of 2026-12-20, for discussion. Nothing in it is built. Since 2026-12-20 the plan has decided its levels and its languages: five levels of adoption (decision 13) and toolkits for .NET, JavaScript with TypeScript and Python, with Java as a later language (decision 17); see [the plan's decisions](tholistic-plan.md#decisions). The files it proposes as the contract between the languages and the platform are sketched in [tholistic-contract.md](tholistic-contract.md).

## The question

How hard would it be to offer the main concept of tHolistic beyond .NET and TUnit? That means packages for TypeScript, JavaScript, Python and Java that connect to an existing Playwright suite at three depths:

1. **Scripts only:** recordings of the tests, without test cases.
2. **Scripts and test management:** each test is mapped to its case, and the case's steps are read and checked.
3. **Full integration:** precise references to cases and steps, a custom or native store, and an AI review of the checks in each step.

How much work is a package per language and per depth? And how much work is it to add one to a project that already has its tests?

## The goal of the product

AI writes features and refactorings faster than people can read them. tHolistic should show what a change does to the product: to its user interfaces and to the workflows it offers. The core concepts, the architecture and the functionality must stay correct while the code changes fast.

- **The mechanism:**
  - record a narrated video of each automated UI test;
  - compare the recordings before a pull request and after it;
  - link the changed tests from the pull request to a player that jumps from one difference to the next.

  The comparison is in the recording player ([Comparing two recordings](readme.md#comparing-two-recordings)). Its first prototype was the branch `spike/recording-player/compare`, which compared the pictures only.
- **The surfaces:** web UIs; command-line interfaces (the 2S Platform's `sform`); and journeys that combine API calls by curl, the admin UI and MCP calls in one scenario.
- **The offering:** a subscription service connected to three sources:
  - a test management tool, such as Testiny;
  - the source code, to show a test's code at the recorded commit;
  - the store of the recordings.
- **Two kinds of customer:**
  - **A green-field project** takes the full offering: TUnit, the `42.Testing.UI.Automation.*` packages and their built-in stores.
  - **An existing project in another language** connects its Playwright tests at one of the three depths above.

## What exists today, and what ties it to .NET

| Piece | Where | Tied to .NET or TUnit? |
|---|---|---|
| The video, its chapter cards and action labels | Playwright's `page.screencast` (`StartAsync`, `ShowChapterAsync`, `ShowActionsAsync`), in `ScopeRecorder` | No. It is Playwright's API: the .NET package 1.63 has it, and so does the JavaScript package 1.64 that the admin UI installs (`page.screencast` with `showChapter` and `showActions`). Python and Java are generated from the same API and should have it at the same version; this is still to be confirmed |
| The steps | Playwright's `tracing.group`, in `TestScope.StepAsync` | No. It is Playwright's API |
| The timeline: steps, actions and verifications on the video's clock | `TraceReader` and `TimelineBuilder` read `trace.zip` | The code is C#, but its input is not: the trace's format is Playwright's, the same in every language |
| Captions, chapters, SRT | `CaptionWriter`, from the timeline | C#; files in, files out |
| Terminal recordings | `TerminalRecorder`, `TerminalComposer`, `TerminalRenderer` (rendered in Chromium) | C#; the entries are kept in memory |
| The QA review | `RecordingReviewBuilder`, `Review.Anthropic` | C#; it reads the timeline and the case's steps |
| Publishing: Testiny, case files, a folder, Azure Blob | The providers | C#, behind contracts |
| The narration checks | Roslyn, in the admin suite | .NET only |
| Case links, variants from JSON models, the user pool, seeded data, keyed fixtures (Phase 5), journeys (Phase 6) | `Runtime`, `Runtime.TUnit` | .NET and TUnit |
| The player, its links and the comparison | [The player](../../../42for.net/public/tools/recording-player/) and [its helper](../../../42for.net/tools/recording-player-server.mjs). The comparison pairs the steps of the two timelines, compares the transcripts and the models, and reads both videos (a WebM demuxer, WebCodecs, a grid of cells per picture). Its rules are data with test vectors, the [conformance suite](../../../../src/Libraries/Testing/conformance/README.md), which the .NET output diff follows too | No. It is JavaScript over the files of a recording set |

The recording code is about 2,600 lines (`UI.Automation.Runtime/src/Recording/`). The providers and the reviewer are about 6,000 more.

**What follows.** The costly part reads files and does not care which language wrote them: from the trace to the timeline, the captions, the review, publishing, comparing and playing. The part that depends on the language is small:
- start the tracing and the video;
- mark the steps;
- name the test and its case;
- write the files.

## The proposed split

```mermaid
flowchart LR
    subgraph Process["The test process, any language"]
        Tests["Tests on Playwright"] --> Capture["Capture package<br/>TUnit, Playwright Test, pytest, JUnit"]
    end
    Capture -->|"trace.zip, video,<br/>run.jsonl, events.jsonl"| Core["Core CLI<br/>in the customer's CI"]
    Core -->|"recording sets: video, timeline,<br/>captions, review"| Store["Recording store<br/>folder, Azure Blob, the service's"]
    Core -->|"results, recordings"| Cases["Test management<br/>Testiny, case files"]
    Store --> Player["Player and comparison<br/>standalone app, PR comment"]
    Cases --> Player
    Source["Source code<br/>GitHub"] --> Player
```

- **A capture package per language and test runner** runs in the test process. For each test it:
  - starts the tracing and the video;
  - offers the step API, which writes a tracing group, a chapter card and a line of the event log;
  - keeps the test's identity and its case links;
  - writes the run manifest (`run.jsonl`) and the event log (`events.jsonl`).

  It is small, and it needs no network. It redacts the known secrets in the manifest and the event log as it writes them. The trace is raw: it can hold a value that the test typed, so the core redacts it before anything is published.
- **The core**, a `tholistic` CLI, has one implementation and runs in the customer's CI after the tests:
  - reads the files;
  - builds the recording sets: the timeline, captions, the terminal video and the review;
  - redacts them;
  - publishes them to the store and the test management tool, and reports the results.

  Its starting point is today's C# code, which already works with files in and files out. It would ship as a self-contained binary, so a project needs no .NET SDK, and as a container image. It needs Chromium for terminal videos and for comparisons in CI.
- **The service and the player** read the store, the test management tool and the source. They provide the standalone player with the comparison, and the comment on a pull request.

**The core runs in the customer's CI for privacy.** A trace holds DOM snapshots, network bodies and typed values. Only the derived and redacted files leave the CI, unless the service reads the customer's own store.

**The .NET suites become one producer among several.** They can keep recording in process as today, or write the same files and use the core. That choice can wait until the core exists.

## The three levels of integration

> **Replaced on 2026-12-20** by decision 13 of [the plan](tholistic-plan.md#decisions): five levels of adoption, **0** a recording with no change to the tests, **1** case links, **2** the steps of the case, **3** the input model and **4** declared prerequisites. This page's level 1 is level 0 there, and its level 2 is levels 1 and 2. The events of its level 3 feed the output model of each attempt. Levels 3 and 4 are meant for every language, because decision 15 makes JSON models the format in all of them, unlike the paragraph "Level 3 outside .NET" below. The table is kept as the investigation wrote it; the contract's spec renumbers it.

| Level | What the team adds | What the package does | What the core and the service give |
|---|---|---|---|
| 1. Scripts only | The package and a CI step. In TypeScript, JavaScript and Python no change to the tests | Traces and a video per test, the test's identity, `run.jsonl` | Recordings per test; a timeline from the trace (actions, checks, the titles of `test.step`); captions; the comparison with the base; the comment on the pull request |
| 2. Scripts and test management | A case link per test, and a `step(n, "…")` per step of the case | Also: the case links, and the step API with chapter cards | Recordings per case; the expected results on the chapter cards; results reported to the tool; run-time checks of the steps (the QA review already flags a case step that never started and a step that is not in the case); static checks as an option |
| 3. Full integration | The platform's conventions: case files or a native store, the events of every surface, `because` sentences | Also: `events.jsonl` for commands, HTTP calls and MCP calls, and the source hash of each test | The AI review of each step; journeys across surfaces on one timeline; the freshness of recordings |

**Level 3 outside .NET** gets the service's features: the review, case files with exact step references, the stores and the comparison. It does not get the framework: JSON models, keyed fixtures, the user pool, seeded data. Each ecosystem has its own of those: Playwright Test's fixtures and projects, pytest's fixtures and `parametrize`, JUnit's extensions.

## The packages, per language

| | TypeScript, JavaScript | Python | Java | .NET |
|---|---|---|---|---|
| Runner | Playwright Test | pytest with pytest-playwright | JUnit 5, TestNG later | TUnit today; NUnit, MSTest, xUnit |
| Hook | A reporter and a fixture (`test.extend`), in `playwright.config` | A pytest plugin | A JUnit extension | The session hooks; the base classes of Microsoft.Playwright's runner packages |
| The page | The `page` fixture | The `page` fixture | Playwright Java's JUnit integration (`@UsePlaywright`), or one line that hands the context over | `UiTest`, or the base class's `Page` |
| Traces and video | `trace: 'on'` and `video: 'on'` exist; the screencast for chapter cards | `--tracing on` and `--video on` exist | Started by the package | Started by the runtime |
| Steps at level 1 | `test.step`, already in the trace | None | None | `Step` |
| Steps at level 2 | `step(n, title, body)`, a helper over `test.step` | `with step(n, "…"):` | `try (var step = Steps.start(n, "…"))` | `Step(n, "…")` |
| Case links | An annotation `case` | A marker `case` | An annotation `@TestCase` | `[TestCase]` |
| Static narration checks (optional) | The TypeScript compiler API | `ast` | JavaParser | Roslyn, which exists |

- **TypeScript and JavaScript** are one package, the easiest and the largest audience.
  - Playwright Test already writes traces and videos, and `test.step` already makes trace groups.
  - Its reporter gets each test's files, annotations, tags and location.
  - So level 1 is configuration only.
- **Python:** pytest-playwright has the fixtures and the flags. Its browser parameter is part of the node id (`test_pay[chromium]`). The package moves it to the result's project, so a test's identity does not depend on the browser.
- **Java** has no single runner, so JUnit 5 comes first.
  - JUnit names parameterized tests by their position (`[1]`, `[2]`). Level 2 asks for `@ParameterizedTest(name = …)`, as tHolistic names its variants by `$name`.
  - A project that builds its own browser needs one hook line.
- **.NET:** TUnit today. For the other runners, the base classes of Microsoft.Playwright's NUnit, MSTest and xUnit packages own the page. Each adapter reuses `Runtime`.

## Effort

Rough weeks of one experienced developer working with AI, to a first usable version with tests and docs:

| Piece | Weeks | Note |
|---|---|---|
| The core CLI, the files of [the contract](tholistic-contract.md), conformance vectors | 3–5 | Mostly a lift of `Recording/`, which reads and writes files already |
| Aligning a plain `recordVideo` video, without `page.screencast` | 1–2 | Many projects use `video: 'on'`. The timeline aligns on the trace's `Page.screencastStart`, which such a run does not have |
| The standalone player, the comment on a pull request, the base's lookup, the ranking of differences in CI | 6–10 | The spike compares in the browser with WebCodecs. A summary on a pull request must compare in CI: in Playwright's Chromium, or with ffmpeg |
| Level 1, TypeScript and JavaScript: a Playwright Test reporter and preset | 1–2 | |
| Level 1, Python: a pytest plugin over pytest-playwright | 1–2 | |
| Level 1, Java: a JUnit 5 extension (TestNG: about 1 more) | 2–3 | |
| Level 1, other .NET runners: NUnit, MSTest, xUnit | about 1 each | Reuses `Runtime` |
| Level 2 per language: case links, the step API with chapter cards, run-time checks | 1–2 more each | |
| Static narration checks per language (optional) | 1 more each | |
| Level 3 outside .NET | months each | A port of the framework; not recommended |

**Totals.** The core, the player and pull requests take about 3 to 4 months. Levels 1 and 2 for TypeScript, Python and Java take 2 to 3 months more. The service itself is not counted here: accounts, billing, hosting, and the connections to Testiny, GitHub and the stores.

**The ongoing cost is larger than the build.** Four languages, several runners, and a Playwright release every month. The defence is what Storyteller does for its SDKs ([its conformance suite](../../../Platform/Storyteller/conformance.md)):
- the vectors of the contract: a trace, a manifest and an event log, with the files the core must make of them;
- a sample project per package in CI, whose output is checked against the schemas;
- a range of Playwright versions that each package supports.

## Adding it to an existing project

| Level | Work for the team | Time | What can go wrong |
|---|---|---|---|
| 1 | Add the package, turn traces and video on, add the core's step to CI, choose a store | A day or two | Noise in the comparisons; slower runs and more storage; secrets in traces |
| 2 | Link each test to its case, narrate its steps | Days to weeks, by the number of tests | The drift between the tests and their cases shows at once, in the first reviews |
| 3 | Take on the platform's conventions. In another language, more work per test but no rewrite; in .NET, adopt the framework | Weeks; a green-field project starts with it | |

The costs that are not code:

- **Noise.** A comparison is only as good as the run is repeatable. Live data, the clock, animations and random content make every recording differ. It needs:
  - a fixed clock (`page.clock`);
  - seeded data;
  - no animations;
  - hidden dynamic regions;
  - the comparison's tolerance for what remains (the spike's Strict, Normal and Loose).

  This is usually the largest part of a first integration.
- **Run time and storage.** Traces and video make runs slower and heavier. Record on pull requests and on merges to `main`, and keep the last few sets per test.
- **Privacy.** Traces hold DOM snapshots, network bodies and typed values. The core redacts in CI, and only the video, the redacted timeline and the review leave it. Or the service reads the customer's own store.
- **Mapping at level 2.** Linking hundreds of tests to their cases and narrating them is the bulk of the work. AI can propose the links and the `step(n, …)` lines from the case and the test's code, and the run-time checks confirm them. That could be a feature of its own.

## Pull requests: before and after

- **The base.** The recordings of the pull request's merge base on `main`: from a run per merge to `main`, or from the nearest ancestor that was recorded.
- **Which tests.** Every recorded test is compared with the base and ranked by the size of its difference. Beside them go the tests whose code changed (by the source hash), the new tests and the removed ones. A change of the UI shows in tests whose code did not change, so the tests changed in a pull request are not enough.
- **The comparison in CI.** The player decodes in the browser with WebCodecs, and Node has no decoder. A ranking in CI runs the comparison in Playwright's Chromium, or decodes with ffmpeg.
- **The comment.** A table of the tests with their verdict and number of changes. Each row links to the player's comparison, in the player's link format (`#<project>/<case>/compare/<newer>/<older>`), extended to tests without a case. The table of `Record-Tests.ps1` has these links today.
- **The standalone player.** Today it is a static page and a local Node helper that holds the keys. As an application, the page stays, and the helper becomes the application's backend on a desktop or the service when it is hosted.

## Risks and open questions

- **Playwright's API in each binding.** `page.screencast` in Python and Java, and since which version.
- **Plain videos.** Aligning a `recordVideo` video with its trace.
- **Older Playwright versions** without `page.screencast`. Level 1 then has plain videos and no chapter cards.
- **Remote browsers.** The clock of a remote browser (BrowserStack) may differ from the test's. [The contract](tholistic-contract.md#clocks) proposes a `mark` event to align them.
- **Renames.** A renamed test loses its history unless the core links its old id to the new one.
- **The core's language.** Today's C#, which is quick to lift, or a rewrite in TypeScript, the player's language. The proposal is C#, self-contained, for now.
- **What to record.** Every test, which is complete, or the tests of the changed areas, which is cheaper.
- **Package names and registries:** npm, PyPI, Maven Central, NuGet.

## A proposed order

1. The contract and the core CLI, from today's code, with the conformance vectors.
2. The standalone player with the comparison (the spike) and the comment on pull requests.
3. TypeScript and JavaScript at level 1, then level 2.
4. Python. Java comes later, after the three toolkits of decision 17.
5. Level 3's features in the service.

## Related pages

- [tholistic.md](tholistic.md): the platform today.
- [tholistic-contract.md](tholistic-contract.md): the sketch of the run manifest, the test identity and the event log.
- [The guide's chapter 09, Recordings](guide/09-recordings.md): the recording mode, the timeline, recording sets, stores and the player.
- [The guide's chapter 13, Journeys](guide/13-journeys.md): the journeys of Phase 6.
- [The reference: Recording mode](readme.md#recording-mode).
