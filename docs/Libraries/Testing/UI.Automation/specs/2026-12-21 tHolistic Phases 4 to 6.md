# tHolistic: Phases 4 to 6

> **Status:** plan, before implementation. Linear: [424-433](https://linear.app/424fun/issue/424-433). It sets the scope, the order and the delivery of the second implementation of the [tHolistic roadmap](../tholistic-plan.md#roadmap). What each part builds is in its own spec, which is the source of truth for that part:
>
> 1. Phase 4: [The Plan of a Run](2026-12-21%20The%20Plan%20of%20a%20Run.md);
> 2. the item "The admin suite's JSON models" of Phase 1, and shared code in the selector: [Shared Code and JSON Models in the Recording Tools](2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md);
> 3. the input and output models: [Input and Output Models of a Test](2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md), decided on 2026-12-20, with [its corrections](2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md);
> 4. Phase 5: [Step Libraries and Keyed Fixtures](2026-12-21%20Step%20Libraries%20and%20Keyed%20Fixtures.md);
> 5. Phase 6: [Journeys](2026-12-21%20Journeys.md).

## Problem

Phases 1 to 3 are on `main` (pull request #269). Three phases of the roadmap are left, and chapters 11 to 13 of the guide still show sketches instead of code.

- Nobody can see what a run runs, except in its results. A test that stops running is not visible, and two runs cannot be compared.
- Two variants of one test that link the same case share one recording set per day and commit. The second one is not published.
- A run says "passed" or "failed", but not what the test observed. The decided spec of 2026-12-20 describes the answer. No code exists.
- The two suites have the same steps twice, for example the disposable project. The admin suite's recording selector reads only the suite's own folder, so a change of a shared helper would select no recording.
- The admin suite's tools (narration checks, case snapshot, selector, freshness check) do not read JSON models. A guard refuses any model there.
- No test covers more than one part of the platform: a value set in the admin UI, exported by `sform` and read through the API.

## Current State

- Branch `feat/424-433`, from `main` at `3a742140f`. No code has changed.
- The libraries are `42.Testing.UI.Automation.Abstractions`, `Runtime`, `Runtime.TUnit`, `Reporting.Testiny`, `Reporting.Repository`, `Storage.AzureBlob` and `Review.Anthropic` in `src/Libraries/Testing/`. The suites are `src/Platform/UI.Admin.AutomationTests` and `src/Platform/Cli.AutomationTests`, and `src/Platform/Automation.Shared` has what they share. The "Current State" sections of the specs give the files and lines.
- Before the plans were written, the parts they rely on were probed: the hooks, the ids and the shared fixtures of TUnit 1.78, the names of recording sets in the publishers and in the player, a Roslyn graph over the suites, the ARIA snapshots of the mock UI, and the move of the shared code. The specs name what was tried.
- What this machine can run: the unit tests, the target-free checks, the admin suite on the mock UI, the recordings in Docker, and a local platform (Aspire, a Cosmos DB emulator in a container, AuthKit's staging environment) with the pool `ui-test-*` of the admin suite. The CLI suite's pool has no passwords here, and no workflow has run against a deployed target yet.

## Proposed Changes

### 1. Scope

| Part | In this work | Left for later |
|---|---|---|
| Phase 4, the plan of a run | All of its spec | – |
| The admin suite's JSON models, shared code in the selector | All of its spec. The guard `Checks/ScenarioModelsTests.cs` goes | The first data-driven admin test, when a family of cases needs one |
| Input and output models | Both specs. The pilot is the three schema restores of the CLI suite | A pilot run against a target, because the CLI pool has no passwords here |
| Phase 5, step libraries and keyed fixtures | All of its spec | The run of the first fixture against a target |
| Phase 6, journeys | All of its spec. The first journey runs against the local platform on this machine | The run in CI, which needs the workflow on `main` and the owner's secrets in its environment |
| Carried over from Phases 1 and 2 | The lines `Automated:` of the Testiny cases 489 to 491 name the variants of `SchemaRestoreTests.Schema_Restore` (changed on 2026-12-21) | They need a target or a key: the CLI pilot in CI, the recordings of the area Schemas, a run against a real Azure Blob container, `TestinyCaseExport` for project `2SC` |

The pull request lists each left item with the exact command or step.

### 2. The open choices

The issue asks for a spec per phase and for its open decisions before code. The owner gave the issue the label `AI-ready`, so each spec takes its choices and lists them under "Choices of this spec, open to review". The pull request lists the ones that matter most. The review can still turn one over before the merge.

Three choices differ from what the issue or the roadmap says, and the pull request names them:

- The plan of a run has the facts from which a level of adoption follows (the cases, the variant, the model), not the level itself (decision 13), because the numbered steps of a test are known only when it runs.
- A keyed fixture leases a user and has a scope while it is set up. The issue says that it has neither. The scope ends before the first test, so no test waits for the user.
- The base of an output diff is also found after a rebase. The issue asks for `git merge-base --is-ancestor`, which finds no recording of a merged pull request in this repository, because its pull requests are merged by rebase.

The rules from the issue's comments of 2026-12-19 are decided and are not open: `Step(n, "…")` stays, `n` is the number of the step in the linked case, a step is never numbered automatically, a step class never calls `Step`, and a shared action that covers several steps has one method per step.

### 3. The order

One branch and one pull request. Every commit builds, and the target-free checks pass after every commit.

| # | Part | Why at this place |
|---|---|---|
| 1 | Phase 4 | The plan makes the later parts checkable: the plan before a move and after it must have the same tests. The variant's part in a set's name (`TestIdentity.Variant`) is what the tools of part 2 need to tell two variants apart |
| 2 | The recording tools | They must read shared code before any code moves into a shared project. Otherwise a move or a change of a shared step is not seen, or selects every test |
| 3 | Input and output models | They change the scope, the runner and the recording files. The later parts then get their observations without more work. The plan of a run gets the hash of each input model |
| 4 | Phase 5 | The journey uses its step classes |
| 5 | Phase 6 | It builds on all of the above |

Commits, in this order:

1. these plans;
2. for each part: the libraries with their unit tests, then the suites, then the docs with the chapter of the guide. A move of files is a commit of its own, without a change of behaviour;
3. for each part: its review in `specs/reviews/`.

A phase that is done moves from `PhasesToCome` to `DonePhases` in `GuideExcerpts`, in the commit that replaces the sketches of its chapter, because the check fails on a sketch of a finished phase and on an excerpt that does not match.

### 4. CodeRabbit's Coding Plan

CodeRabbit's plan (`2026-12-20 tHolistic Phases 4 to 6.md`, a reply on the issue) was read as a second opinion. What it changes here:

| CodeRabbit's point | Taken? | How |
|---|---|---|
| Start from the integrated Phases 1 to 3 | Yes | They are on `main` |
| A plan for runs with and without a target; none for a list, a replay or a filter that matches nothing | Yes | Phase 4 |
| The final selection comes from `Before(TestSession)`, not from `After(TestDiscovery)` | Yes | The probe showed the same. Discovery only gives the tests whose data source failed |
| Duplicate test ids fail instead of collapsing into one row | Partly | A plan is written before the tests and must not stop them, so the writer never fails a run. The spec says what it does with a duplicate |
| The generated seed outside the canonical plan | Partly | It stays in the file, because it is what a person needs to repeat the run, and the comparison leaves it out |
| A comparison in the library, no new executable | Yes | Plus one setting that names the plan to compare with, so that the comparison is one command |
| The variant after the short commit in the name of a set, older names stay readable | Yes | Phase 4 |
| The first fixture is a view for annotation queries | Yes | Phase 5 |
| The fixture signs in with a machine of its own, behind an opt-in setting, and the old arrangement stays | No | Two arrangements mean two behaviours to maintain, and the one that is off is not tested. The fixture leases a user in a scope of its own and closes the scope before the tests run |
| A step class never calls `Step` | Yes | Decided by the owner, and now checked |
| The report's property `disposableProject` in one form, `<organization>/<project>` | Partly | One form, but `<organization>.<project>`, because a person copies it into `sform -p` |
| A shared-only change selects the tests that use it, with a conservative fallback | Yes | Part 2, with a bound Roslyn graph |
| Move the pages and the runner into `Automation.Shared` | Partly | They move into two projects next to it. `Automation.Shared` stays free of a test engine, and the admin suite does not start to build `sform` |
| Each executable passes its own `SformPath` to the locator | No | The shared project of the CLI carries the path and the project reference. A probe showed that it works for every suite that references it |
| Journeys in repository mode, case `JRN-CFG-01` | Yes | Phase 6 |
| A dedicated target and pool for journeys | No | Only the accounts of the admin suite's pool are seeded and provisioned. The journeys use them, and the two suites do not run at the same time against one target |
| The journey exports as the same user | No | It exports as a machine with an API key, because a pipeline does so, and because `sform`'s device sign-in has never been run against the real AuthKit |
| `Journeys:MaxParallel`, one by default, with the sessions of BrowserStack as a second limit | Yes | Phase 6 |
| The job in CI fails when no journey ran | Yes | Phase 6 |
| Carried-over work as a track of its own | Yes | The admin suite's models are part 2. The rest needs a target or a key |

### 5. Verification

Every part is checked by runs that need no target:

- the unit tests of every library touched (`dotnet test --project <library>/test`);
- `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"`;
- `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"`;
- the target-free checks of the journey suite;
- `npm test` in `docs/42for.net` for the player;
- `actionlint` on the workflows that change, and `Invoke-ScriptAnalyzer` on `Record-Tests.ps1`;
- two runs of one commit whose plans have no difference. `main` writes no plan yet, so the plan at the commit that finishes part 1 stands for it, because part 1 changes no test of the suites. The plan of the finished branch against it shows only the tests that this work adds, moves or removes;
- the build of the solution.

Then the runs on this machine that need more:

- the admin suite on the mock UI (`UITESTS_PROFILE=mock`), and `Record-Tests.ps1 -Preview` twice for one area at one commit, to measure what changes in the output models between two runs of the same code;
- the first journey against the local platform.

The reviews say what ran, with the numbers, and what is left for after the merge.
