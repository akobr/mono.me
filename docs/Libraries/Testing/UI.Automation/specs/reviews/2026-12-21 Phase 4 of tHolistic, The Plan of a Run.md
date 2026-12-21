# Phase 4 of tHolistic: The Plan of a Run

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

Phase 4 is the fourth phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap) and part 1 of [tHolistic: Phases 4 to 6](../2026-12-21%20tHolistic%20Phases%204%20to%206.md). It executes the spec [The Plan of a Run](../2026-12-21%20The%20Plan%20of%20a%20Run.md). Every run that selects tests now writes `plan.json` into its run directory, next to `results.jsonl`, also a run without a target. The plan lists each selected test with its case ids by system, its categories, whether it is reported, its variant, a skip that an attribute or a `$skip` decided, and its parallel constraints. It also holds the run's filter and seed. The same commit with the same settings gives the same plan: the same file without a target or with a fixed `Execution:Seed`, and else two files that differ only in the seed a run with a target drew, which the comparison leaves out. `Execution:ComparePlan` logs how a run's plan differs from the `plan.json` of another run. A test that runs a variant of JSON models carries the variant in `TestIdentity.Variant` and in the name of its recording set, so two variants of one case get a set each; the publishers, the run summary, the CLI workflow and the recording player follow. Chapter 11 of the guide now shows the code by excerpts. The work is on the branch `feat/424-433`, in eleven commits: `fefbe256e` (the variant in a set's name), `0f5be6c89` (a move of test fakes), `6d2c51295` and `f1baeab48` (the plan), `c8df08ea8`, `9af9a323a` and `4d15a0729` (the users of a set's name), the review fixes `2a86015a1`, `b04a9f61b` and `44c047f11`, and the docs commit `docs(testing): describe the plan of a run and the sets of variants`. The ten code commits change 59 files (2,460 lines added, 150 removed, 23 of the files new), the docs commit 24 files. The reviews of the plan and of the sets found five minor problems, all fixed; they are marked "after the review" below. What needs a target, Testiny or the merge is in [Left for after the merge](#left-for-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Libraries/Testing/UI.Automation.Abstractions/test` | 84 passed, 0 failed, at the docs commit. `fefbe256e` added 18: 17 rows of three theories in `RecordingSetNameTests` and one fact in `RecordingSetTests` |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 576 passed, 0 failed, at the docs commit. 508 before the phase. The runtime commit added 57 and the fix 4, in `Planning/`, `AutomationSessionTests` and `TargetCheckTests`. The sets added 2, in `TestScopeRecordingTests` and `TestScopeReviewTests`. The other 5 are part 2's ([its review](2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md)) |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/test` | 70 passed, 0 failed. 55 before; 9 new in `RunPlanFactoryTests`, and 6 more after the review |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Testiny/test` | 184 passed, 0 failed. 180 before; the sets added 5, and the review folded one of them into another |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Reporting.Repository/test` | 90 passed, 0 failed. 88 before; 2 new |
| `dotnet test` of `Storage.AzureBlob/test` and `Review.Anthropic/test` | 41 and 19 passed, 0 failed. No file of these libraries changed |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 112 passed, 0 failed, before every commit of the phase. An older self test is flaky and failed in some runs; it passed when run again (section 10) |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 51 passed during the phase's code, and 101 at the docs commit, with part 2's tests. `GuideExcerptTests` prints "17 chapters, 142 excerpts, 5 sketches", against 137 excerpts and 9 sketches before the docs commit |
| `npm test` in `docs/42for.net` | 62 passed, 0 failed. 59 before; 3 new |
| `actionlint` 1.7.12 on `Platform.Cli.AutomationTests.yml` | One finding, `unexpected key "queue" for "concurrency"` at 92:3, the same as at the base |
| A check of the relative links of `docs/` (a script outside the repository), at the docs commit | 112 pages, 1,374 relative links, 0 broken |
| `dotnet build 42.mono.slnx`, after the review, at the commit of this review (the code of `2816487d8`, with the docs commit's change of `GuideExcerpts`) | 0 errors, 1,142 warnings, none of them in a file that a commit of 424-433 changes. The projects that the runs above had built were up to date, so their older warnings are not among them |
| The runs without a target of spec section 10 | Section 10 below |

## What Was Done

### 1. The records of the plan (`Runtime`)

New in `src/Libraries/Testing/UI.Automation.Runtime/src/Planning/`, namespace `_42.Testing.UI.Automation.Runtime.Planning`, one type per file: `RunPlan`, `PlanSeed`, `PlannedTest`, `PlanConstraints`, `PlanExclusion`, `PlanGroup` and `PlanLimiter`, with the spec's members. `RunPlan.SchemaName` is `42.ui-automation.plan.v1`. `PlannedTest.Model` is there and stays `null`: part 3 of this work fills it.

`RunPlan.Create` sorts everything with `StringComparer.Ordinal`, keeps `Cases` in a `SortedDictionary`, and refuses two tests with one id and a `null` in a list with the spec's messages.

| Deviation | Reason |
|---|---|
| `Create` also removes duplicates from every list (categories, the ids of a system, keys, groups, dependencies), drops a system without ids from `Cases`, sets `Constraints` to `null` when nothing is left in it, and turns a filter of whitespace into `null` | A plan that is written and a plan that is edited by hand then compare equal |
| After the review, a parallel group without a name and a limiter without a name have their own messages: `The test '<id>' has a parallel group without a name.` and `The test '<id>' has a limiter without a name.` A `null` item keeps "holds a null" | The first version let a limiter without a name through, so `Write` wrote a plan that `Read` refused. The checks of `Create` are the one place where the writer and the reader agree |

### 2. The file `plan.json` (`Runtime`)

`RunPlanFile` has `FileName`, `Write`, `Read` and `WriteForRun` as specified. `Write` writes `plan.json.tmp` and moves it over `plan.json`: camelCase, indented, UTF-8 without a byte order mark, LF at the end of every line, members that are `null` left out, `tests` last. `Read` checks the schema, then deserializes, then passes the content through `Create`. Its errors are the spec's `FileNotFoundException` and `InvalidDataException` messages. `PlanJsonContext` (internal) is source-generated, and its options are built in code with `UnsafeRelaxedJsonEscaping`, `RespectRequiredConstructorParameters` and `RespectNullableAnnotations`.

The committed fixture `Runtime/test/Planning/Fixtures/plan.json` is the spec's example, byte for byte apart from line ends, and `RunPlanFileTests` compares it with the writer's output.

| Deviation | Reason |
|---|---|
| A schema member that is not a string, such as a number, is shown as its raw JSON: `<path> has the schema '<raw>', …` | The spec names only a string and `none` |
| After the review, `PlanJsonContext` sets `PropertyNameCaseInsensitive = false`. `"Schema"` is then no schema (`'none'`), and `"Suite"` is an unknown member, so `suite` is missing | `JsonSerializerDefaults.Web` matched every member in any case, while the schema was matched exactly. Now every name is matched as the writer writes it |
| `WriteForRun` logs a difference as one entry, `The plan differs from <path>, <n> change(s):`, with the change lines joined by `Environment.NewLine`. The console logger puts `ui-automation: ` before each line | One comparison is one log entry |

`Web`'s `NumberHandling.AllowReadingFromString` stays, as the spec's options have it, so `"limit": "5"` still reads.

### 3. The case ids by system (`Runtime`)

`PlanCases` (`Planning/PlanCases.cs`) applies the three rules of the spec, with `UnknownSystem` `Unknown`. The step source of a local provider is made once per plan, with a silent logger and no recording store. A step source that throws gives one warning, `The plan has no ids of <System>: <message>`, and the provider then counts as one without its section. No rule asks an external system.

The fakes `LocalProvider`, `LocalCases` and `DigitsProvider` moved unchanged from `Runtime/test/Reporting/CaseSystemTests.cs` into `Runtime/test/Fakes/`, in the commit `0f5be6c89` of their own.

| Deviation | Reason |
|---|---|
| `DigitsProvider` moved too | `PlanCasesTests` needs a provider that refuses ids that are not digits |
| The fakes then gained an optional system name (`Local` by default), `LocalProvider.Refuse` (its step source throws) and `FindFails` | The warning paths of `PlanCases` need them |
| Rule 3: a link whose system matches a registered provider apart from letter case is written under the provider's own spelling | One system does not show up under two names |

### 4. The plan from TUnit's tests (`Runtime.TUnit`)

`RunPlanFactory` (new, internal, `src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/RunPlanFactory.cs`) has `Create`, `ConstraintsOf` and `LeftOutDataSources` with the spec's signatures:

- the identity comes from `TestIdentityFactory.Create`, as for the results, with its `Variant`;
- the skip is `context.Execution.SkipReason`, without the reason of a run without a target, and passed through `SettingsRedaction.CreateRedactor(settings, includeEmails: true)`;
- TUnit's default order of a `NotInParallel` constraint is written as no order, and a limiter is named by the full name of its type;
- a dependency is mapped to the id of the plan, and one outside the run keeps TUnit's `TestId`.

`TestIdentity.Variant` came with section 8 (`fefbe256e`): `TestIdentityFactory.Create` sets it to the `$name` of the variant it finds, so it is also in the planned tests of `results.jsonl`.

| Deviation | Reason |
|---|---|
| After the review, three internal helpers that `Create` calls: `SkipRedactor(settings)`, `SkipOf(string? reason, string? noTarget, Func<string?, string> redact)` and `DependsOnIds(testIds, planIds)` | The skip and the dependency mapping had no test, and neither suite has a skip with a secret or a dependency. `UiAutomationSession.SkipReason` is now read once per plan |
| `ConstraintsOf` keeps the order of `dependsOn` as given, and `Create` sorts it | One place sorts |
| A limiter's name falls back to `Type.Name` when `FullName` is `null` | It never is for a real class |

### 5. When the plan is written

`AutomationSessionOptions.Plan` and `ExecutionSettings.ComparePlan` are there as specified. `AutomationSession.StartAsync` calls `RunPlanFile.WriteForRun` right after it creates the run directory, with the seed it drew, so before the browser and before the target check.

`UiAutomationSession` has the static flag `started`, cleared in `Reset`, and five private methods: `CreatePlan`, `AddPlan`, `FinishPlan` and `WarnAboutDataSources` as specified, and `PlanWithoutSession`, which holds steps 1 and 2 of the spec for a run without a target and for the fallback in `StopAsync`. `StartAsync` warns about the data sources, then writes the plan without a target, or adds it to the options before the session starts, with `FinishPlan` in a `finally`. `FinishPlan` attaches `plan.json` to TUnit's session. None of these methods lets an exception out.

| Deviation | Reason |
|---|---|
| `AddPlan` sets `options.RunId ??=` | A run id the options already have still names the run directory |
| `FinishPlan` attaches `plan.json` only when the file exists. After a second failed write it attaches nothing, and only the warning of `WriteForRun` is logged | No artifact points to a file that is not there |
| `WarnAboutDataSources` names `<Class>` by the class's simple name, for example `SchemaRestoreTests.Schema_Restore`, and gives `no message` for a result without an exception. A failure of the method itself is the warning `The tests whose data source failed at discovery were not checked: <message>` | The spec gives no form of the class and no case without an exception. The method must not throw |
| `started` is set at the very start of `StartAsync`, before the checks of the settings and the replay branch | `StopAsync`'s fallback then never runs after a `StartAsync` that returned early |

The rows of the spec's table, and what shows each one:

| Run | Shown by |
|---|---|
| With a target, also when the start fails | `AutomationSessionTests.StartAsync_WritesThePlan_WithTheFixedSeed`, `…_WithTheSeedItDrew` and `…_WritesNoPlan_WithoutOne`, and `TargetCheckTests.StartAsync_LeavesThePlan_AndNoResultsFile_WhenTheCheckFails`. No run with a target was made |
| Without a target | The runs of section 10 |
| Every selected test skipped by an attribute | The run of one `[MockOnly]` test (section 10) |
| Two tests with one id | `RunPlanTests` for the message. No suite has such tests, so the warning of the hook was not seen in a run |
| Settings that do not load, a replay | Read in the code, and by the reviewer: the fallback needs loaded settings that are not a replay |
| `--list-tests`, a filter that matches nothing | The runs of section 10 |

### 6. Comparing two plans

`RunPlan.Compare`, `PlanChange` and `PlanChangeKind` are as specified. The changes of the run come first (`suite`, `filter`, `seed`), then the tests by id, each test's parts in the spec's order: `variant`, `skip`, `model`, `categories`, `cases <System>`, `reported`, `notInParallel`, `parallelGroups`, `limiter`, `dependsOn`. A random seed counts as `none`. An empty value is `none`, and a line break in a value becomes a space. The messages of `WriteForRun` are the spec's.

| Deviation | Reason |
|---|---|
| `RunPlanCompareTests` checks the changed parts in one fact over an array of tuples, not in a theory | The records cannot be serialized for xUnit's theory data |

The reviewer noted that `Compare` compares the rendered text, so a skip that changes only from `a\nb` to `a b` is no change. It is left so: it matches how a change is written.

### 7. The levels of adoption

No code, as the spec says. The plan holds the facts of levels 1 and 3 (`cases`, `variant`), and the docs commit added the spec's sentence to decision 13 of [the plan](../../tholistic-plan.md#decisions).

### 8. The variant in the name of a recording set (`Abstractions`)

`fefbe256e`, in `src/Libraries/Testing/UI.Automation.Abstractions/src/`:

- `RecordingSetName` has `Variant` as its last parameter, `BaseName` adds `-<variant>` with `_` for each `-`, `Create` takes the optional `variant` and refuses one that is not letters and digits in words joined by `-` with the spec's message, and `TryParse` reads the variant's group and turns `_` back into `-`;
- `RecordingSet` has `Variant`, filled by `Group`;
- `RecordingStoreSets.WriteAsync` names `case-<id>-<yyyyMMdd>-<commit>[-<variant>]` in its message, and the comments of `RecordingSetFile` and `RecordingSet` spell out the name;
- `TestIdentity` has `Variant` (section 4).

The excerpts of `TestIdentity` in chapter 11 and of `RecordingSetName.BaseName` in chapter 9 changed in the same commit, as the spec asks.

The users of the name (`c8df08ea8`, `9af9a323a`, `4d15a0729`), as the spec's table says:

| Place | What was done |
|---|---|
| `TestinyRecordingPublisher` | `BaseName(caseId, recordedAt, commit, variant = null)`. The title of a variant's set is `Recording <date> <commit7> (<variant>)`. The listing keeps only the files whose name starts with exactly `<base name>.` (ordinal) |
| `TestinyRecordingSource` | `DefaultLimit` is 500 |
| `RepositoryRecordingPublisher` | Passes the variant and writes the same title as Testiny's publisher |
| `RepositoryRunSummary.Recordings` | The sets of the run's commit for every variant, else the newest set of each variant. The link's text gets ` (<variant>)` |
| `AutomationSession.LogPublications`, `ReviewLine` | `recordings.jsonl` and `reviews.jsonl` have the key `variant` right after `test`. `test` stays `<Class>.<Method>` |
| `.github/workflows/Platform.Cli.AutomationTests.yml` | The summary says `Published <n> set(s) to Testiny` and `QA reviews: <n> review(s)`, and the comment on the artifact names `plan.json` |
| `src/Platform/Cli.AutomationTests/src/testsettings.recording.json` | The comment gives the store path with `[-<variant>]` |
| `docs/42for.net/tools/recording-player-server.mjs` | `SetFile` has the variant's group. `setFileOf`, `setsOf` and `completeSetsOf` return `variant`, `null` without one. The header and the answers of `/testiny/sets` and `/store/sets` describe it |
| The player's page | The list shows `2026-12-21 · 3a6b6db · type`. The new `testNameOf(test)` of `recording-set.js` gives `<Class>.<DisplayName>`, and the row `Test` and the line below the title use it |

| Deviation | Reason |
|---|---|
| The player's label is `[set.date, set.commit, set.variant].filter(Boolean).join(' · ')`. The page has no row `Variant` | The spec asks for one new function, and the variant shows in `SchemaRestoreTests.Schema_Restore(type)` |
| In the run summary's link the variant comes before ` (no video)`: `2026-12-19 3a6b6db (type) (no video)` | The spec gives no order |
| `variant` is always written in `recordings.jsonl` and `reviews.jsonl`, as `null` for a test without JSON models | Both files already write `null`s, such as `error` |
| A set's title keeps the `-` of the variant, `Recording 2026-12-03 3a6b6db (two-words)`. Only the file name has `_` | The title shows `TestIdentity.Variant` as it is |
| The "already published" answer of `TestinyRecordingPublisher` lists only the files of the set | It follows from the exact listing |
| More tests than section 10 lists: `TestinyRecordingSourceTests.ListAsync_HasASetPerVariant_OfOneDayAndCommit`, and an overload of the `Submission` helper of `RepositoryRecordingPublisherTests` with the variant | The case of two variants of one day and commit in Testiny's listing |

After the review:

- `PublishAsync_TakesOnlyTheFilesOfItsOwnSet_FromTheListing` passed without the filter it named. It now lists the set's video next to a file that a `_` wildcard matches (`twoxwords.webm`), a file of a variant whose name starts with the set's (`two_wordsx.webm`) and the set without a variant. It fails without the filter and without the dot of `<base name>.`. A second test of the same branch was folded into it, so `Reporting.Testiny` has 184 tests (`b04a9f61b`);
- a comment line of 138 characters in `Platform.Cli.AutomationTests.yml` was wrapped again (`44c047f11`).

The reviewer passed 20,000 generated names through the helper's `setFileOf` and through the .NET pattern with `DateOnly.TryParseExact`: 9,998 parsed, and the two readers gave the same answer for each. `Record-Tests.ps1` and the workflow's greps read `recordings.jsonl` and `reviews.jsonl` with the new key unchanged.

### 9. Docs

The docs commit implements every row of the spec's table:

| Page | What changed |
|---|---|
| `guide/11-the-plan-of-a-run.md` | Rewritten without "Not built yet". Excerpts of `TestIdentity`, the whole fixture `plan.json`, `UiAutomationSession.CreatePlan`, `RunPlan.Create`, `RunPlan.Compare` and `RunPlanCompareTests.Compare_ListsTheRunFirst_ThenTheTestsById`. It says `Before(TestSession)` with `After(TestSession)` as the fallback, the three cases of when the plan is written, `"reported": false` for `[Unreported]` tests, the code's messages in "What goes wrong", and the two commands of section 6 in "Try it" |
| `guide/readme.md` | Sketches only for Phases 5 and 6; the contents row of chapter 11; the index rows of the plan point to [the reference's new section](../../readme.md#the-plan-of-a-run); a row for `Execution:ComparePlan` |
| `guide/01-overview.md` | `plan.json` in the session, the sequence of a run (a note `the plan of the selected tests`), the evidence of a run and "Try it" |
| `guide/08-reporting.md`, `guide/14-validating-changes.md`, `guide/16-troubleshooting.md` | `plan.json` next to `results.jsonl`, and alone after a failed target check; a row "A move or a rename of tests, or of their classes, categories, cases or variants" with the two runs and a worktree of `main`; four rows of messages: the duplicate id, a plan that cannot be compared, `The plan has no ids of …`, and the left-out data source |
| `guide/09-recordings.md`, `guide/10-scenario-models.md` | The name of a variant's set in the text, the diagram and the store's path; the player's label; two variants of one case are two sets |
| `readme.md` (the reference) | A section "The plan of a run" after "The dispatcher and `results.jsonl`": the file, a table of its members, the case ids by system, when it is written, comparing two plans. `ComparePlan` in the table of `Execution`, the steps of "How a run works", `plan.json` in the artifacts, the names and titles of sets, the listing of at most 500 blobs, the limits (no plan for the runs of the last rows, the warning that `dotnet test` does not show, the sets that still collide) |
| `tholistic.md`, `tholistic-plan.md` | Phase 4 implemented, with the spec and, after the review, this review in the roadmap row of `tholistic-plan.md`; the check allows sketches only for Phases 5 and 6; "the hook before the first test" in the mapping, the projects and the roadmap; the sentence of section 7 in decision 13 |
| `tholistic-contract.md` | The set's name with a variant; the open question "Variants of one case recorded on one day" is closed |
| The package readmes of `Abstractions`, `Runtime`, `Runtime.TUnit`, `Reporting.Testiny` and `Storage.AzureBlob` | The plan, the name and title of a set, the variant's layout in the store, 500 blobs |
| `docs/Platform/Cli.AutomationTests/automation-tests.md`, `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | `plan.json` in the results and the CI artifact; the names of the pilot's sets, `case-491-<yyyyMMdd>-<commit7>-type` and the folder store's `SCH-TYP-06/case-SCH-TYP-06-<yyyyMMdd>-<commit7>-type.webm` |
| `docs/github/workflows.md` | `Platform.Cli.Recordings` counts sets, not cases |
| `CLAUDE.md` | The name of a set with a variant, the plan of a run with `Execution:ComparePlan`, the session hooks that build it, 500 blobs |

`GuideExcerpts.cs` has `DonePhases = { 1, 2, 3, 4 }` and `PhasesToCome = { 5, 6 }`. The two self tests of `GuideExcerptTests.cs` take Phase 5 as the phase to come; the sample line of `ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed` is `var steps = new SignInSteps(page);`. The 5 sketches left are in chapter 12 (lines 36, 82 and 123, Phase 5) and chapter 13 (lines 21 and 105, Phase 6).

| Deviation | Reason |
|---|---|
| The unit test that the chapter shows is `RunPlanCompareTests.Compare_ListsTheRunFirst_ThenTheTestsById` | The spec names "the unit test that compares two plans". This one shows the order of the changes and the text of each line in one fact |
| `guide/06-selecting-and-shaping-runs.md` changed too: a run whose tests are all skipped by an attribute has their reasons in `plan.json` | The chapter describes such a run |
| `tholistic.md` linked only the spec in the docs commit. The link to this review came in the commit that adds it | No commit links a file it does not have |
| The roadmap row of Phase 4 in `tholistic-plan.md` says implemented, not done. It linked only the spec in the docs commit, and links this review since the review's fixes | `tholistic.md` keeps Phase 4 open until a run with a target has left its plan next to its `results.jsonl`. Rows 1 to 3 of the roadmap still link no review |

### 10. Tests

What spec section 10 asks for, and where it is:

| Spec section 10 | Test |
|---|---|
| `RunPlanTests` | Any order gives one plan, an empty filter, a duplicate id, a `null` in a list; after the review `Create_RefusesAGroupOrALimiterWithoutAName` |
| `RunPlanCompareTests` | Every row of section 6, the seeds, a renamed test, several parts, the order, a line break, equal plans |
| `RunPlanFileTests` | The fixture, the temporary file, LF, sorting on read, every row of `Read`'s table with an unknown member, `WriteForRun` with each log line; after the review `"Schema"`, `"Suite"` and a test's `"Id"` |
| `PlanCasesTests` | Every case of the spec, with the fakes in `Fakes/` |
| `AutomationSessionTests`, `TargetCheckTests` | Three plan tests and one (section 5) |
| `RunPlanFactoryTests` | `ConstraintsOf` and `LeftOutDataSources` (9 tests); after the review `SkipOf` (a theory: no reason, an empty one, whitespace, the no-target reason), `SkipOf_KeepsAnyOtherReason_WithoutTheSecretsAndEmailsOfTheSettings` and `DependsOnIds_AreThePlanIds_AndTUnitsIdsForTestsOutsideTheRun` |
| `TestIdentityFactoryTests` | `Variant` |
| The names of the sets | `RecordingSetNameTests`, `RecordingSetTests`, `TestinyRecordingPublisherTests`, `TestinyRecordingSourceTests`, `RepositoryRecordingPublisherTests.Publish_OfTwoVariantsThatLinkOneCase_WritesASetOfEach`, `RepositoryRunReporterTests.Complete_ShowsTheSetsOfTheCommit_OfEveryVariant_ElseTheNewestOfEachVariant`, `TestScopeRecordingTests`, `TestScopeReviewTests` |
| The player | `recording-player-server.test.mjs` (a name with a variant, names that look like days and commits, refused names, two variants of one case, day and commit; the three `deepEqual` checks with `variant: null`) and `recording-player.test.mjs` (the row `Test` and `testNameOf`) |

**The runs without a target**, all with `dotnet run`, no `UITESTS_PROFILE` and no `Target:BaseUrl`. The plans are in `src/Platform/<suite>/src/bin/Debug/net10.0/TestResults/artifacts/<runId>/plan.json`.

| # | Run | Result |
|---|---|---|
| 1 | The CLI suite, run `6d81`, at `f1baeab48` | 383 tests, 111 succeeded, 271 skipped, 1 failed (the flaky self test). The plan has 383 tests (118,679 bytes): 271 with Testiny ids, 3 variants, 4 with constraints, no skip, no filter, no seed |
| 1 | Again, run `iqae`, compared with `6d81` | 112 succeeded, 271 skipped. "The plan is the same as …". The two files are byte-identical (`cmp`) |
| 1 | The admin suite, runs `cn2x` and `wp5b` | 312 tests, 62 succeeded, 250 skipped, each time. The plan has 312 tests: 249 with Testiny ids, 9 with constraints (the `[Serial]` pair among them), 57 not reported, no skip. Byte-identical, and "The plan is the same as …" |
| 1 | After the review's fix, runs `qf1e` (CLI) and `1ba0` (admin), compared with `6d81` and `cn2x` | The same counts, "The plan is the same as …", and byte-identical plans |
| 2 | The CLI suite with `--treenode-filter "/**[Category=Coverage]"`, run `o2w3`, compared with `6d81` | 12 tests, 12 succeeded. "372 change(s)": `~ run: filter none -> /**[Category=Coverage]` and 371 lines `- <id>` |
| 3 | By hand, then restored: `$case` of `type` 491 to 492, and a `$skip` on `annotation`, run `rhxe` | "2 change(s)": `~ …/Schema_Restore(annotation): skip none -> Waits for the fix of the annotation restore` and `~ …/Schema_Restore(type): cases Testiny 491 -> 492`. 5 coverage checks failed, rightly, on the edit; 107 succeeded, 271 skipped |
| 3 | By hand, then restored: `"$bogus": true` on `descendant`, with `--treenode-filter "/**[Category=SelfTest]"`, run `hmvl` | The warning `The data source of SchemaRestoreTests.Schema_Restore failed at discovery, and the filter left its test out of the run: SchemaRestoreTests.json: Schema_Restore[2] (descendant): $bogus is not a descriptor; …`. 100 tests, 98 succeeded, 2 failed: the self test that reads the broken file, and the flaky one |
| 4 | `--list-tests` | "found 385 test(s)": the 383 and the two `[Explicit]` tests `TestinyCaseExport` and `TerminalRecordingDemo`. No run directory |
| 4 | `--treenode-filter "/**[Category=NoSuchCategory]"` | Exit 8, "Zero tests ran", no run directory |
| 4 | One `[MockOnly]` admin test by name, `Members_ChangeRoleAndRemove_UpdatesTable`, run `wrc0` | 1 skipped. "Plan of the run: …" is logged after the test, so `After(TestSession)` wrote it, and TUnit lists it as an artifact. The plan holds the filter and the one test (Testiny 54), without a skip, because its reason is that of a run without a target |
| | The reviewer: the CLI suite with `UITESTS_Reporting__Repository__CasesPath=cases` and the filter `Area-Schemas`, run `gv40` | 24 tests, each with ids of `Repository` and `Testiny`, for example `SCH-TYP-06` and `491` for `Schema_Restore(type)` |
| | The reviewer: the admin suite's `--list-tests` | 315 tests, the 312 and three `[Explicit]` ones. No run directory |

No run warned about a duplicate id.

**The base of the pull request.** `main` writes no plan before the merge. As the spec says, the plans of the commit that finishes this part stand for it: `6d81` (CLI, 383 tests) and `cn2x` (admin, 312 tests), whose copies are `plans-base/cli-plan.json` and `plans-base/admin-plan.json`, kept outside the repository. A run at `f1baeab48` gives them again. At the last commit of part 2 (`2816487d8`) both suites ran once more, compared with them:

| Suite | Result |
|---|---|
| CLI, run `7qdd` | "The plan is the same as …cli-plan.json." 383 tests, 111 succeeded, 271 skipped, 1 failed: `FakeEditorSelfTests.BuildPathWithASpace_IsCopiedToAFolderWithout`, with `IOException: Access to the path '…\Temp\sform-automation\fake-editor\…' is denied.` in `FakeEditor.CopyWithoutSpace` (`FakeEditor.cs:207`). The self tests and coverage checks before the docs commit passed 112 of 112 |
| Admin, run `wpps` | "The plan differs from …admin-plan.json, 54 change(s):" 42 `+` (part 2's new tests of `Checks` and `Narration`), 3 `-` (the guard `NoTest_TakesJsonModels_UntilTheSuitesToolsReadThem`, and the two tests of `MemberHashes` that `SourceDeclarationsTests` took over) and 9 `~ …TestNarrationTests/…: categories none -> Narration`. 351 tests, 101 succeeded, 250 skipped, 0 failed |

So the plan shows exactly what part 2 adds, removes and moves into a category, and the CLI suite runs what it ran before. At the docs commit both suites ran again, compared with these two runs:

| Suite | Result |
|---|---|
| CLI, run `mpop`, compared with `7qdd` | "The plan is the same as …" 383 tests, 112 succeeded, 271 skipped, 0 failed |
| Admin, run `ekf2`, compared with `wpps` | "The plan is the same as …" 351 tests, 101 succeeded, 250 skipped, 0 failed. Two of part 2's new tests have TUnit's hash in their ids (`ScenarioModelsTests/Fixture_TakesItsModel/…#84e17e60` and `Fixture_WithAToken/…#0d101f6a`, whose data source writes its row in code), and the ids are the same in both runs |

**The flaky self tests.** `ProjectSettingsTerminalSelfTests.StoryTree_InATerminal_ShowsTheProjectsName_ItsRedirectedOutputTheBuiltInTag` failed in CLI run 1, in run `hmvl` and twice in a row in the fix's checks, each time with an `IOException` that `tree.txt` is used by another process. It passed on the next run, and alone. The reviewer's first check also had one failure in 112, whose test was not identified; two more runs passed 112 of 112. It failed again, with the same `IOException`, in the check before the commit of this review, and passed 112 of 112 on the next run. The `FakeEditor` failure was seen once, in run `7qdd`. Neither test touches the code of this phase.

## Left for after the merge

| Run or question | Expected |
|---|---|
| A run with a target, for example `UITESTS_PROFILE=dev` against the local platform | `plan.json` next to `results.jsonl`, with the seed of the run. Also when the target check fails. The unit tests of section 5 cover both |
| `TestinyRecordingSource` against the real Testiny | A page of 500 blobs is accepted. The exact listing makes it not matter whether `like` reads `_` as any character |
| The publisher's own listing | It still uses the default limit of `TestinyClient`, 20 files, which fits a set of up to 8 files |
| `Platform.Cli.Recordings.yml` on the pilot | The three variants publish new names such as `case-491-<yyyyMMdd>-<commit7>-type`. The sets published before keep their names and still read |
| The first plans of `main` | They become the base of a comparison of each later pull request |

Later work, as the spec lists it: the hash of a model in `model` (part 3, the input and output models), the report of the levels of adoption, and a comparison of plans in CI once a workflow runs the suites on pull requests.
