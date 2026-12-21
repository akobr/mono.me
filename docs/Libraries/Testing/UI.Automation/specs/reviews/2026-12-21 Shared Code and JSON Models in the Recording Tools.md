# Shared Code and JSON Models in the Recording Tools

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

This is part 2 of [tHolistic: Phases 4 to 6](../2026-12-21%20tHolistic%20Phases%204%20to%206.md). It executes the spec [Shared Code and JSON Models in the Recording Tools](../2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md) and closes the item "The admin suite's JSON models" of Phase 1. The four tools around the admin suite (the narration checks, the case snapshot, the recording selector and the freshness check) now read the code of `Automation.Shared` next to the suite's, find the tests that reach a changed declaration through a graph of bound symbols instead of simple names, and take each variant of JSON models as a test of its own. The guard that refused JSON models in the suite is gone; `ScenarioModelsCheck` holds each model file to its test instead. `ScenarioVariant.ModelHash` is new in `Runtime`. `Record-Tests.ps1` counts the tests that changed and those that only use changed code, names variants, and has `-DirectOnly`. The work is on the branch `feat/424-433`, in six commits: `b948fa6ae` (the library), `5fe0b2d2a` (the suite's tools), `fb66e5731` (the script), `22bfb8426` (the docs), and the review fixes `afde36b0c` and `2816487d8`. Together they change 41 files (2,914 lines added, 336 removed, 7 of the files new). A review found seven minor points: five were fixed, one is this review, and one needs no code change (section 2). On Windows, 5 of the 249 published source hashes change (section 2). What needs a target, Testiny or the merge is in [Left for after the merge](#left-for-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 513 passed, 0 failed, on the part's own branch. 508 before; 5 new: 3 in `ScenarioVariantHashTests`, 2 in `RecordingSelectionTests`. 576 at the end of the branch, with [Phase 4](2026-12-21%20Phase%204%20of%20tHolistic%2C%20The%20Plan%20of%20a%20Run.md) |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 51 before; 100 after commits 2 to 4; 101 after the review's fix, which added a test. Before commit 2 one run failed on the guide's excerpt of `RecordingFreshness.CheckAsync`, which changed in the same commit as the code |
| `dotnet build src/Platform/UI.Admin.AutomationTests/src` | 0 errors. Only the 3 older warnings: SA1143 at `PlatformTest.Helpers.cs:85` and `:136`, SA1515 at `SignInTests.cs:141` |
| `dotnet build 42.mono.slnx`, after the review, at the commit of this review (the code of `2816487d8`, with Phase 4's docs commit's change of `GuideExcerpts`) | 0 errors, 1,142 warnings, none of them in a file that a commit of 424-433 changes. The projects that the runs above had built were up to date, so their older warnings are not among them |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 112 passed, 0 failed, before each commit |
| `Invoke-ScriptAnalyzer -Path src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Severity Warning,Error` | 14 `PSAvoidUsingWriteHost` and 1 `PSUseBOMForUnicodeEncodedFile`, against 13 and 1 at the base `fefbe256e`: one more `Write-Host`, in `Write-Unused`. No new rule, 0 parse errors |
| `actionlint` 1.7.12 on `Platform.UI.Admin.Recordings-check.yml` and `Platform.UI.Admin.AutomationTests-checks.yml` | Exit 0, no findings |
| The admin suite without a target at `2816487d8`, compared with Phase 4's plan of the suite (312 tests) | "54 change(s)": 42 tests added, 3 removed, and 9 tests of `TestNarrationTests` with `categories none -> Narration`. 351 tests, 101 succeeded, 250 skipped |
| The runs of the spec's "Done when" | [Done when](#done-when) below |

## What Was Done

`S` is `src/Platform/UI.Admin.AutomationTests/src`, as in the spec.

### 1. One list of source folders

`RecordingSelector.SourceFolders` is `[ProjectFolder, "src/Platform/Automation.Shared/src"]`. The git diff, the source graph and `RegexOptionsTests` read it; `RegexOptionsTests.Folders` takes its value from it. The selector and the graph leave out `bin/` and `obj/` of a folder and `Narration/` and `Checks/` of the suite. A folder that does not exist has no sources. As specified.

### 2. Changed declarations

`S/Narration/SourceDeclarations.cs` has `Of`, `KeyOf`, `Hashes` and `Changed` with the spec's signatures, and the internal `TextOf`, which gives a token's text with `\r\n` turned into `\n`. It replaces `TestNarration.MemberHashes`. The keys follow the spec's table, access modifiers and the other modifiers of a type do not count, and the parts of overloads and partial types are hashed in ordinal order. `TestNarration.Tokens` uses the same rule, and `RecordingSelector.Git` reads git's output as UTF-8.

| Deviation | Reason |
|---|---|
| The header of an `extension(…)` block is hashed under the key of its enclosing type | The block has no name of its own |
| A field declaration is one part: a change of one variable changes the keys of all the variables of that declaration | The declaration's attributes and type belong to all of them |
| A type without header parts and without attributes has no key of its own | It has nothing to hash |

**The 5 hashes that change on Windows.** The spec says that no test has a literal over several lines, so the published hashes stay. That is true of the test methods, but not of the class constants the tests use, which the source hash covers. Five tests use constants that are raw string literals over several lines:

| Case | Test | Constant |
|---|---|---|
| 227 | `ConfigurationBindingTests.Configurations_FormBinding_UseAndConvertToValue` | `EndpointSchema` |
| 159 | `ConfigurationSchemaFormTests.Configurations_SchemaForm_SavesValue` | `RetriesAndEnabledSchema` |
| 169 | `ConfigurationSchemaFormTests.Configurations_SchemaViolation_SaveAnywayStoresIt` | `RetriesMaximumSchema` |
| 174 | `ConfigurationSchemaFormTests.Configurations_InheritedValue_OverrideAndReset` | `RetriesSchema` |
| 185 | `ConfigurationSchemaFormTests.Configurations_FormListsAndMaps_SaveNestedValues` | `TiersAndHeadersSchema` |

On a checkout with CRLF the old rule hashed `\r\n` and the new one hashes `\n`, so these five hashes change on Windows. On a checkout with LF, as on the Linux runners of the check and of the pipeline, there is no `\r\n` to change, so the old and the new rule give the same hash. The run over LF copies of the two files gave the same 249 hashes as the run with CRLF after the change (run A). The code follows the spec's rule, which gives one hash on every system; the reviewer agreed to keep it. A set of one of these cases that was published from Windows before this change carries the old hash (section 8).

### 3. The source graph

`S/Narration/SourceGraph.cs` has `Build`, `Unbound` and `UsersOf` with the spec's signatures, and the edges of the spec's table. The global usings of the build are the internal constant `GlobalUsings`. The references are the assemblies of `TRUSTED_PLATFORM_ASSEMBLIES` without `42.Platform.*`, created once per process. The comment at the top lists what the graph does not see. Here the graph builds in under 3 s.

The reviewer's probes: named tuple elements and anonymous types bind; classic and generic extension calls, an implicit `new()` and an override called through its base are reached; a `GetEnumerator` without an interface is not reached, as the spec says.

### 4. The selection `Changed`

`RecordingSelector` has `Changed`, which returns a `ChangedSelection`, and `ChangedSince`, with the spec's steps and reasons. `SelectedTest` has `Members` and `Direct`. `All`, `Cases` and `Area` give direct tests without members, as before.

| Deviation | Reason |
|---|---|
| `ChangedSelection` is a record nested in `RecordingSelector`, like `SelectedTest`, not a type next to it | The two records belong together |
| `ChangedSince` also returns the keys of test methods, which step 5 leaves out | The result is the same: `Members` never holds a test method |
| `Changed` gives `new variant` when the old state has any test of the method, skipped variants included. `BlankCases` is counted per variant | A method that existed before is not new |
| The internal `Code()` gives the current sources | The test of the graph over the real sources uses it |
| After the review, the old tests are a lookup by name (`ToLookup`). A test is unchanged when one old test of its name has its `SourceHash`; otherwise the reason is `model changed` when one has its `MethodHash`, else `test changed`, and `new test` or `new variant` when there is none | Two test classes of one name in two folders made every `Changed` run throw `ArgumentException: An item with the same key has already been added. Key: ListTests.Lists`. The spec already lets two types of one name share a key. The new test `Changed_WithTwoTestClassesOfOneName_ComparesEachTestWithTheOldTestsOfItsName` fails with that message on the code before the fix |

### 5. Tests with JSON models

The project embeds `Tests\**\*.json`. `TestNarration.Parse` takes the text of the models beside a file and reads it with `ScenarioModels.Parse`. `NarratedTest` has `Variant`, `Skipped`, `MethodName`, `Name` (`<Class>.<Method>(<$name>)` for a variant), `MethodHash` and `SourceHash`; `Identifiers` is gone. A variant's source hash adds the line `model <ModelHash>`, and with a `$case` the line `case <canonical id>`, so a test without models keeps its hash.

`ScenarioVariant.ModelHash` (`src/Libraries/Testing/UI.Automation.Runtime/src/Scenarios/ScenarioVariant.cs`) is `CanonicalJson.HashOf(Model)`, with the new internal `CanonicalJson` in `Scenarios/`. It does not build `$shared` and `$variants`: part 3 of this work does.

The narration checks compare the method's steps with the case of each variant. The snapshot's update writes the test's `Name`, or its `MethodName` when several variants share a case, and the check accepts both. The committed `case-steps.json` did not change. A skipped variant stays in the checks and the snapshot and is left out of every selection.

### 6. The selection file

`RecordingSelection` has `Unused`, and each entry `Variant` and `Shared`, as optional members at the end. `Find` takes an entry whose variant is `null` or the test's. An older file reads as before (`RecordingSelectionTests.Read_AFileWithoutTheNewMembers_ReadsAsBefore`), and the round trip writes `"variant": null` for an entry without one. `recording-needs.json` did not change.

### 7. `Record-Tests.ps1`

As specified:

- above the list, `<n> test(s) to record: <d> changed, <s> use changed code.`, and each line names the variant, for example `NavigationShortcutTests.Shortcuts_Help_OpensFromKeyUserMenuAndPalette(all) (case 115): new variant`;
- `Changed, but no recorded test uses: <keys>`, at most 20 keys, from the new function `Write-Unused`;
- the stop above `-MaxTests` with both numbers, and the hint about `-DirectOnly` only when it helps;
- `-DirectOnly` removes the entries with `shared` from `recording-selection.json` and writes it with `ConvertTo-Json -Depth 5`;
- the line about what `-DirectOnly` left out, with the pipeline and its inputs;
- results matched by class, method and variant; sets and reviews by `test`, `variant` and `case`; one row per test, variant and case;
- the help text names shared code and `-DirectOnly`.

| Deviation | Reason |
|---|---|
| The line about what `-DirectOnly` left out is directly below the table, before the gaps | It belongs to the table's count |
| Without a hint, the stop of `Changed` keeps the old words after the two numbers: `Record them with -Force, or narrow the selection (-Selection Cases or Area).` | The spec gives only the text with the hint |
| The parsed selection is `$selectionData` | The first preview failed before it recorded anything: `$selection` was the parameter `-Selection`, because PowerShell's names ignore case |

### 8. The freshness check

`RecordingFreshness.CheckAsync` and `WarningsAsync` take `changedSince`, and `RecordingFreshnessCheck` passes `RecordingSelector.ChangedSince`. A case is checked against the newest complete set of the test's variant, then its source hash, then, for a test with members, the declarations that changed since the set's commit. The messages are the spec's: `… has no complete recording of the variant <v> yet.`, `… is older than the change of <members>.`, and `… is of commit <c>, which is not in this repository, so it may show older code.` A direct test keeps its annotation per case. The tests that only use changed code share one annotation, `::warning title=Recordings of tests that use changed code::…`.

`Platform.UI.Admin.Recordings-check.yml` runs for the spec's paths, and `Platform.UI.Admin.AutomationTests-checks.yml` has `Platform.UI.Admin.Recordings-check.yml` in both of its path lists. `SourceGraphTests.TheRecordingsCheck_RunsForEverySourceFolder` compares the paths with `SourceFolders`.

| Deviation | Reason |
|---|---|
| The shared annotation names at most 3 members and 10 tests, then `…` and `, and <n> more` | The spec gives the form, not the numbers |
| After the review, the warning for one test reads `1 test uses changed code (…), and its newest recording does not show it: <name>. Record it: <command>`. The plural keeps `Record them` | The singular first version still ended with `Record them` |

The five cases of section 2 are the one place where the check's answer changes: on Windows a set of one of them that was published from Windows before this change now shows "an older version of the test". The check on Linux already compared the LF hash with those sets, so CI behaves as before.

### 9. The checks of the sources

The guard is gone. `S/Checks/ScenarioModelsCheck.cs` has `Problems(Assembly)` and `Problems(Type, ScenarioModelFile)` with every rule of the spec, and `S/Checks/ScenarioModelsTests.cs` is rewritten around it, in the category `Checks`. No admin test takes JSON models.

| Deviation | Reason |
|---|---|
| Three internal helpers, `UnreadResources`, `ProblemsOf` and `DataSourceProblems`, and the public `IsSuiteCategory` and `SuiteCategories` (the constants of `PlatformCategories`) | The rules can be tested on models in memory. `SuiteCategories` sits before a private constant because of SA1202 |
| `DataSourceProblems` calls only static data sources | It needs no instance of the test class |
| After the review, the check that drops a data-source problem already reported compares with `StringComparison.Ordinal` | The method group `problem.EndsWith` compared with the current culture |

The tests of the tools, as the spec's table lists them:

| Test class | What it covers |
|---|---|
| `SourceDeclarationsTests` (new) | The keys, each variable of a field, an escaped name, moves and layout that change nothing, an overload, a base list and an enum member that change their key. It took over the two tests of `MemberHashes` |
| `SourceGraphTests` (new) | Two members of one name, a step reached through the base, a step class and an interface, fixtures, hooks and models, a name that does not bind; over the real sources: every name binds, every source folder exists and has sources, `AuthKitHostedPage.EnterCredentialsAsync` reaches the sign-in tests, and the workflow's paths |
| `RecordingSelectorTests` | Shared steps, a helper or header of a test class, a move to another source folder, `Unused`, the models, skipped variants, models that do not parse, `ChangedSince`, and after the review two test classes of one name |
| `RecordingFreshnessTests` | The set of a variant, a set before and after a change, an unknown commit, one annotation for the shared tests |
| `TestNarrationTests`, `NarrationChecksTests` | Variants with and without `$case`, the narration per variant, the snapshot's names, the hash with a model and a pinned hash without one. `TestNarrationTests` has the category `Narration` now |
| `ScenarioModelsTests` | Each rule on models in memory, with fixture methods of the class itself, and the check over the assembly |
| `ScenarioVariantHashTests` (new, `Runtime`) | The canonical JSON: key order, layout, comments and escapes do not count; a value, a number's text and the order of an array do |
| `RecordingSelectionTests` (`Runtime`) | `Find` with and without a variant, a file without the new members, the round trip |

After the review, two comments of `RecordingSelectorTests` claimed more than their tests assert. The move test now moves an `internal sealed class` as a `public sealed partial class` with a new namespace, and the skip test also renames the variant `annotation` to `descendant` and expects `new variant`.

### 10. Docs

`22bfb8426` changed what the spec's table lists: `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`; chapters 09, 10, 12, 14 and 16 of the guide, with two rows of its index; the reference `readme.md`; `tholistic-plan.md` and `tholistic.md`; `src/Platform/Automation.Shared/README.md`; `docs/github/workflows.md`; and the rows of `CLAUDE.md`. Chapter 12's excerpt shows `RecordingSelector.SourceFolders`. The excerpt of `RecordingFreshness.CheckAsync` in chapter 9 changed in `5fe0b2d2a`, with its code, and so did the comments and the paths of the two workflows.

| Deviation | Reason |
|---|---|
| `tholistic.md` linked the spec in the Phase 1 row. It links this review since the commit that adds it | The review came after the part, as the order of the work in the umbrella spec has it |
| After the review (`2816487d8`), chapter 9 and the suite's page give the reason of a changed header of a test class as `uses <Class>`, and of a changed helper as `uses <Class>.<member>` | They gave `uses <Class>.<member>` for both, and the selector gives `uses ModelTests` for a header |

### 11. Errors

As the spec's table says. A model file that does not parse stops the tools with the message of `ScenarioModelException`; in the old state of `Changed` it counts as absent, so its variants are new (`Changed_WithModelsThatDoNotParse_StopsNowAndTakesThemAsNewBefore`).

### Done when

Each `Changed` run used `RECORDING_SELECTION=Changed`, `RECORDING_BASE=HEAD` and `--treenode-filter '/*/*/RecordingSelectionUpdate/*'`, on the part's branch. Every edit was taken back afterwards.

| Item | Run | Result |
|---|---|---|
| `Narration`, `Checks` and the `Runtime` tests pass without the guard | The checks of the overview | 101 and 513 passed |
| A. The same 249 source hashes with `All`, before and after | `RecordingSelectionUpdate` with `All` at the base and after the part, and again on LF copies of the two files of section 2 | 249 tests each, 249 different hashes, the same names. 244 hashes are the same and 5 differ on Windows (section 2). The LF run matches the run after the change for all 249. The reviewer repeated the comparison in a worktree of the base with `core.autocrlf=true` and found the same 5 |
| B. A comment edited in `App.SET.cs` selects nothing | Once with CRLF kept, once with the file in LF | No test, nothing unused, both times |
| C. A change in `Automation.Shared` selects its tests as shared | `ThrowIfNullOrEmpty` to `ThrowIfNullOrWhiteSpace` in `AuthKitHostedPage.EnterCredentialsAsync` | 2 tests, `shared` true, reason `uses AuthKitHostedPage.EnterCredentialsAsync`: `SignInTests.SignIn_SignOutAndContinue_ReturnsToLastProject` and `SignIn_SignedOutDeepLink_ReturnsToThePage` |
| D. A move of a page object selects none | `Pages/ConfirmDialog.cs` moved to `Automation.Shared/src`, without and with a new namespace | No test, nothing unused, both times. The reviewer also made it `public` and LF: nothing |
| E. A trial model file | `NavigationShortcutTests.Shortcuts_Help_OpensFromKeyUserMenuAndPalette` with `[MethodDataSource]`, a record model and `NavigationShortcutTests.json` with the variants `general` and `all` | 0 errors (one more SA1402 of the trial's record), `Checks` and `Narration` 100 passed, `--list-tests` shows `(general)` and `(all)`, and `Changed` gives 2 entries with reason `new variant`, `shared` false. Then taken back |
| F. `Record-Tests.ps1 -Preview` with both groups | The trial and a reorder of the initializer of `GraphLegend.AllTypesButton` (2 shared tests, one on the phone layout), with `APPDATA` an empty folder, so no user secrets, no Testiny key and no Claude key | `-MaxTests 1`: `4 tests are more than -MaxTests 1: 2 changed, 2 use changed code. Record them with -Force, …`. `-MaxTests 2`: `Record the 2 with -DirectOnly, all of them with -Force, or others with -Selection Cases or Area.` The full preview: `4 test(s) to record: 2 changed, 2 use changed code.`, all 4 passed and were recorded, one table row per test and variant, and each variant's timeline has its own `sourceHash` |
| F. Once with `-DirectOnly` | The same selection | `2 test(s) to record: 2 changed, 0 use changed code.`, the file rewritten with 2 entries and `cases` still arrays, 2 recordings, and `-DirectOnly left out 2 test(s) that only use changed code. Record them after the merge with the pipeline Platform.UI.Admin.Recordings: …` |
| `Invoke-ScriptAnalyzer` and `actionlint` report nothing new | The checks of the overview | One more `Write-Host`, no new rule; `actionlint` clean |

More probes of the reviewer, each taken back: a comment edit in `ConfigurationsPage.cs`, which has a literal with `…`, selects nothing; a change of `PlatformTest.RequiredUser` selects all 249 tests as shared; a change in `AuthKitSignInFlow`, which only the session runs, selects nothing and lists `AuthKitSignInFlow.IsSignInStorageItem` as unused; a model file with a key without a method, a `PhoneOnly` label and a stray `.json` gives each problem of `ScenarioModelsCheck`.

## Left for after the merge

| Run or question | Expected |
|---|---|
| The freshness check of cases 159, 169, 174, 185 and 227 on Windows | A set published from Windows before this change warns once. If their newest sets came from Windows, record them again; the pipeline's sets (Linux) are current |
| `Record-Tests.ps1 -Preview` with a variant on the integrated branch | In the part's preview the Review cell of a variant's row was empty, because `reviews.jsonl` had no `variant` yet. Phase 4 writes it now, so the cell should be filled. Not run since; no admin test has variants |
| A change that hundreds of tests reach, in `Platform.UI.Admin.Recordings-check.yml` | Hundreds of reads in Testiny, one after the other. The spec estimates a few minutes against the job's 20; not measured |
| `Platform.UI.Admin.Recordings.yml` with `selection` `changed` after a merge whose pull request used `-DirectOnly` | It records the tests that only use changed code |

`RecordingSelectorTests` has no `[Unreported]`, unlike the classes next to it, so its tests are in `results.jsonl` of a recording run. It was so at the base and stays so.

Later work, as the spec lists it: the first data-driven test of the admin suite, changes of `testsettings*.json` and of the project files, and output models matched to a recording by the rule for variants (part 3).
