# The tHolistic prototype

tHolistic is a prototype of a .NET test framework for *holistic* tests. A test is a scenario made of steps and driven by data models. Tests declare their relations: dependencies, exclusions and locks. The runner plans the whole run as a graph before the first test starts. The stated goal is robust, deterministic validation of code and changes, including those that AI generates. The prototype is `src/tHolistic/` in the tag `archive/tholistic-prototype`, the last commit of the branch `feature/nHolistic`, which was deleted on 2026-12-19; it is not part of `main`.

> **Note:** tHolistic is not built on TUnit. It has its own discovery, planning and execution engine, and it reaches `dotnet test` and Visual Studio through a VSTest adapter. `main` runs TUnit on Microsoft.Testing.Platform. [tholistic-plan.md](tholistic-plan.md) shows how the ideas map onto it.

> **Two meanings of the name:** on these pages, tHolistic is the prototype. Since 2026-12-19 the name also stands for the testing platform that took over its ideas, the `42.Testing.UI.Automation.*` libraries and their suites: see [tholistic.md](tholistic.md). The prototype's paths are in the tag `archive/tholistic-prototype` (commit `aa5196f3f`); the other paths are on `main`.

## At a glance

| Item | Value |
|---|---|
| Location | `src/tHolistic/` in the tag `archive/tholistic-prototype`; not on `main` |
| To read it | `git worktree add ../tholistic-prototype archive/tholistic-prototype`, or `git archive archive/tholistic-prototype src/tHolistic \| tar -x -C <folder>` |
| History | 7 commits, from 2024-12-03 to 2026-03-17; head `aa5196f3f` |
| Size | 6 projects, 126 files (113 C#), 4182 lines; with the changes at the root, 131 files and 4265 lines |
| Version | `0.1-alpha` |
| Stack | `net8.0`; a VSTest adapter (Microsoft.TestPlatform.ObjectModel 17.12.0); MediatR 12.4.1, Castle.Core 5.1.1, QuikGraph 2.5.0, Newtonsoft.Json 13.0.3 |
| State | A prototype. Method tests with models run, but no result reaches `dotnet test`, and the planner has blocking defects |

| Project | Role |
|---|---|
| `tHolistic.Abstractions` | The attributes and interfaces that tests use |
| `tHolistic` | The engine |
| `tHolistic.Runner.VisualStudio` | The VSTest adapter, packable as `42.tHolistic.Runner.VisualStudio` |
| `tHolistic.Examples` | Example tests, models and fixtures |
| `tHolistic.Tests`, `tHolistic.Runner.VisualStudio.Tests` | xUnit tests of the engine and of the adapter |

## The idea

1. **A test is a scenario: data plus steps.** Its models are JSON kept next to the test, and every model becomes a test case. Its steps are reusable methods.
2. **A step states what it needs.** It takes only its slice of the model, through an interface, and may write its results back.
3. **The test catalog is a graph.** Labels and ids are the vertices; dependencies, exclusions and locks are the edges. Namespaces become labels, so an area of the code is a selector.
4. **Plan first, then run.** The whole run is planned in stages and batches, checked for cycles, and can be published as an artifact.
5. **Determinism.** Sorted input and stable ids let a run be repeated and compared with another run.
6. **One model for every kind of test,** from unit tests to resilience tests.

[tholistic-prototype-concepts.md](tholistic-prototype-concepts.md#the-ideas-behind-the-concepts) derives these ideas from the code.

## Pages

| Page | Content |
|---|---|
| [tholistic-prototype-concepts.md](tholistic-prototype-concepts.md) | The catalog of 53 concepts and ideas, each with its status, its evidence and its code |
| [tholistic-prototype-architecture.md](tholistic-prototype-architecture.md) | Projects, the flows of discovery and execution, the planner, activation, proxies and services |
| [tholistic-prototype-authoring-tests.md](tholistic-prototype-authoring-tests.md) | How tests are written for the prototype, with its examples, and what works today |
| [tholistic-prototype-status.md](tholistic-prototype-status.md) | What builds and what runs, 21 probes, 30 defects and 17 TODO notes |
| [tholistic-prototype-fit.md](tholistic-prototype-fit.md) | Every concept rated for the UI automation of the 2S Platform on `main` |
| [tholistic-plan.md](tholistic-plan.md) | Whether and how tHolistic and that UI automation can be united: options, mapping, roadmap, risks, licences and the decisions |
| [tholistic.md](tholistic.md) | The platform that took the name: what it is, its layers, test management and the roadmap |

## Findings

1. **What works:**
   - discovery;
   - JSON models with names and JSONPath;
   - interface model slices;
   - parameter injection;
   - labels, including labels from the namespace;
   - run-alone tests;
   - cycle detection.
2. **What does not:**
   - No result reaches `dotnet test`, which reports "No test is available" and fails, even though every test ran.
   - The planner silently drops tests, runs some twice, and hangs or breaks the order when a test and its dependency share a batch.
   - Exclusions crash the run.
   - `[Synchronized]` runs a test twice.
   - Fixtures are never shared or initialized.
   - Class scenarios never run.
   - The engine's test project does not build from a clean clone.
3. **What is worth keeping for the UI automation on `main`:**
   - scenario models kept as data (high value);
   - step libraries for journeys across the UI, the CLI and the API (high);
   - a plan artifact written before the run (medium);
   - fixtures shared by key (medium).
4. **What TUnit already has:** most of the engine's features, such as dependencies that skip after a failure, keyed exclusion, parallel limits, keyed shared fixtures with an async lifetime, and named data rows with categories and skip reasons. `main`'s libraries already have the reporting, recordings, users and seeded data.

## Recommendation

Do not merge the prototype. It targets VSTest and `net8.0`, while `main` runs Microsoft.Testing.Platform on `net10.0`, and its blocking defects would have to be fixed first.

Instead, rebuild its four valuable ideas as a thin layer over TUnit and `42.Testing.UI.Automation.*` (Option B in [tholistic-plan.md](tholistic-plan.md)). Start with a pilot of scenario models in one suite.

The four open decisions were answered on 2026-12-18 and are recorded in [tholistic-plan.md](tholistic-plan.md#decisions):

1. The layer extends the existing `Runtime` and `Runtime.TUnit` libraries; there is no new package.
2. Variants share their method's Testiny case, unless a variant's model names a `$case` of its own.
3. Journeys across the admin UI, `sform` and the API come after the step libraries: Phase 4 then, Phase 6 since 2026-12-19.
4. The prototype's last commit gets a tag, and the branch is deleted once these docs are on `main`.

On 2026-12-19 the plan gained test management that is not tied to Testiny (Phase 2) and a development guide (Phase 3); [tholistic-plan.md](tholistic-plan.md#roadmap) has the whole roadmap.

## How this was established

These pages were written on 2026-12-18 against `aa5196f3f`:

- Every file that the branch changes was read, as were the code and docs of the UI automation on `main`.
- The branch was built from a clean copy, and `dotnet test` was run on the examples.
- 21 probes ran in a throw-away harness outside the repository, which is not committed.
- TUnit 1.78's API was checked in its package, and the licences of MediatR and Metalama on the web.

No code was changed.
