# Input and Output Models

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

The input and output models are the [roadmap's](../../tholistic-plan.md#roadmap) row without a number between Phases 4 and 5, and part 3 of [tHolistic: Phases 4 to 6](../2026-12-21%20tHolistic%20Phases%204%20to%206.md). They execute the decided spec [Input and Output Models of a Test](../2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md) as its addendum [Input and Output Models, Corrections](../2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md) corrects it; the section numbers below are the addendum's. Each attempt of a test now writes `input.json` (the declared model with `$shared` merged in, its placeholders and the facts of the run) and `output.json` (what each step observed: the runs of `sform`, ARIA snapshots, values). A recording's set carries both as `.input.json` and `.output.json`, and the player shows them in a tab Model. The output diff compares the output models of a run with the newest published set of each case on the branch's history, or with another run's folder; `Record-Tests.ps1` puts it in its report and the CLI workflow in its job summary. The admin suite's `recording` profile turns the snapshots of the page on, after the measurement of section 16. The work is for the branch `feat/424-433`: 17 code commits, the docs commit, the commit of this review and the commit of its review's fixes. The commits from `4a9e23e24` on were made on the branch `wip/424-433-measure`, on top of `9150c9f6a`:

| Commits | Part |
|---|---|
| `1ec42979f` | (a) Steps 1 to 3: the parser, `PlaceholderMap`, the settings, the kinds and files, the output model, the scope and `AutomationTest` |
| `2582178c8`, `f48bde1b1`, `fcccf286b` | (a) Steps 4 and 5: the diff, the player's Model tab, the model's hash in the plan |
| `4f87ede4d` | (a) The fixes of the first review |
| `694dd98a8`, `9df021f83`, `475406f4d`, `0a23409a5` | (b) Steps 1 to 3: `RunObserver`, the suites' placeholders and observations, the pilot, case 18 |
| `6ecc996b0`, `a684fb833`, `de558f518` | (b) Step 4: `OutputDiffUpdate`, `Record-Tests.ps1`, the workflows |
| `0f3e1117f` | (b) The fixes of the second review |
| `25578e378`, `9150c9f6a` | Two flaky self tests of the CLI suite, which the [Phase 4 review](2026-12-21%20Phase%204%20of%20tHolistic%2C%20The%20Plan%20of%20a%20Run.md#10-tests) names |
| `4a9e23e24`, `5a41f3f9f` | (b) Step 5: the measurement's fixes, then `AriaSnapshots` on |
| `d14768961` | The docs of section 18 |
| `f71946740` | This review |
| `docs(testing): address the review of the measurement and the docs of the input and output models` | The fixes of the third review, with the time of section 16 measured again |

The code commits change 111 files (7,874 lines added, 288 removed, 43 of the files new), the docs commit 20 files. The first review found one important problem and eight minor ones, the second three minor ones. All were fixed, one of them in the docs commit, except two, which were rejected with a reason. The third review, of the measurement, the docs and this review, found three important problems and seven minor ones, in this review, the docs, a comment and a test. All were fixed, one of them by a note ([Reviews](#reviews)). What needs a target, CI or the merge is in [Left for after the merge](#left-for-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 130 passed, 0 failed, at the docs commit, at the commit of this review and at the commit of its fixes. 112 before part 3 |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 107 passed, 0 failed, at the docs commit, at the commit of this review and at the commit of its fixes. 101 before part 3. `GuideExcerptTests` prints "17 chapters, 151 excerpts, 5 sketches", against 142 excerpts before |
| A check of the relative links of `docs/` (a script outside the repository) | 114 pages, 1,477 relative links, 0 broken, at the docs commit; 115 pages, 1,493 relative links, 0 broken, at the commit of this review; 115 pages, 1,496 relative links, 0 broken, at the commit of its fixes |
| The unit tests of the libraries, the player, `actionlint` and PSScriptAnalyzer | The numbers of the implementers and the reviewers, in [section 19](#19-tests) |

## What Was Done

### 1. The corrections in one table

All 27 rows are built as the table says, row 26 included: the admin suite may take JSON models, and its `input.json` then has the model. Where a row's detail differs, its section below says so.

### 2. The declared input

`ScenarioModelParser` reads both forms of a method's value: the array of variants, and the object `{ "$shared": { … }, "$variants": [ … ] }`. Each variant gets the shared keys merged under its own, and a variant's own key wins. `ScenarioVariant.ModelHash` hashes the merged model, so a variant with `$shared` has the hash of the same model written out (`ScenarioVariantHashTests`). `BindOptions` and `Child` are internal. The new problems are collected with the other problems of the file into one `ScenarioModelException`: `$shared` that is no object, `$variants` that is no array or is missing, another key of the method's object, a descriptor in `$shared`, a key twice in `$shared` (once, with its path `$shared.<key>`), a variant's key that differs from a shared key only in case, and a file without the method's key, whose message names both forms (also in `JsonModels.cs`).

The scope gets the variant through `CreateScopeOptions` ([section 9](#9-the-files-the-artifacts-and-the-sets)), and `model` of each test in `plan.json` is the variant's `ModelHash` (`RunPlanFactoryTests`).

Deviations:
- The problem of a key that differs from a shared key only in case starts with the variant's location, `<file>: <method>[<index>] (<name>): `, not with `<file>: <method>: ` of the spec's table. Every other problem of a variant starts so, and the location also names a variant whose `$name` is missing or wrong.
- A test without a JSON model has no member `model` in `plan.json`, where 2.4 says it "stays `null`": `PlanJsonContext` leaves out every `null` member of the plan, as it has since Phase 4, so the file never had `"model": null`. `RunPlanFile.Read` gives a missing `model` the value `null`, so `RunPlan.Compare` treats a missing and a `null` model the same.

### 3. The names of the target

`IUiAutomationSetup.TargetPlaceholders(settings)` gives the target's names, and `AutomationSessionOptions.FromSetup` copies it. Both suites return `PlatformTargetSettings.Placeholders()`: `organization`, `project` and `view`, without the projects of `RoleProjects`. The session checks each name and refuses a name with angle brackets or of another form, a field of the run (`runId`, `seed`, `testSeed`, `profile`, `target`, `user`) and a name every scope registers (`run`, `base-url`, `user`), each with a message that starts with `IUiAutomationSetup.TargetPlaceholders:`. A wrong name fails the start of the session.

Deviations:
- The names are checked right after the plan is written and before the browser provider starts, so a wrong name costs no browser, and the plan is still there. The names of the run and of the scope are refused in any case of their letters, and an empty value is left out.
- `run.target` in `input.json` is the same text as `<base-url>`: the target without user info, query, fragment and trailing `/`. The target's names follow the fixed fields of `run`.

### 4. `PlaceholderMap`

New `Models/PlaceholderMap.cs`, with `JsonStrings.cs`, the one internal walk over the strings and property names of a JSON document. `Set(name, value, forms)`, `Next(kind, value)`, `Fill(record)`, `Fill(text)`, `FillJson(node)`, `Normalize(text)` and `Values`, as the spec has them:
- a name from `Set` takes a value over from its automatic name, and the next number of the kind stays; between two names from `Set` the first counts;
- a name set again fills with its later value, and its earlier values still normalize to it;
- a value under 4 characters fills and never normalizes;
- the target's names are replaced as whole tokens only, and the value `default` never;
- `Normalize` works in one pass, the longest value first;
- property names are filled and normalized too, and two keys that become one key throw a `ScenarioModelException` with both;
- `Fill<T>` refuses what is not a record (`Fill<T> fills records; use FillJson for a <Type>.`);
- a `<name>` that the test did not register stays, with one warning per name and the variant's location.

Deviation, the cases the spec leaves open: `Next` on a value that has a name adds no number; a `<kind-n>` that is already a name skips that number; `Values` keeps a name's first position and its latest value; and a name of the target under 4 characters, like the value `default`, is never normalized.

### 5. What the suites register

The scope registers `<run>` in its three forms, `<base-url>`, the setup's names of the target and `<user>`, the leased user's display name when the pool gives one; `LeaseAnotherUserAsync` names the second user `<user-1>` (`Next("user")`). The generators name what they make through `Named(kind, value)`, which calls `placeholders?.Next(kind, value)`:
- `PlatformData` (admin): `org`, `prj`, `view`, `mach`, each type code, `part`, `kv`, `label`, `recipient` and `email`;
- `CliData` (CLI): `prj`, `view`, `mach`, each type code, `part`, `kv`, `label`, `value` and `prefix`.

The CLI suite also names the test's working directory `<work>` (also with `/` for each `\`), the home `CreateHome` makes `<home>`, the code of a device sign-in `<user-code>` (`DeviceCodeSignIn` and the test of case 239), and both suites the disposable project `<disposable-project>`. Both recording profiles set `Execution:Seed` to 4711, so the words of titles, texts and documents repeat; these, and secrets, get no name.

Deviation: `AsAnotherUserAsync` names the other user's home with `Next("home")` too, as `FreshHome` and `NewMachineHome` do, so every home a test uses has a name: `<home-1>`, `<home-2>`. The spec names only the three others. Homes named by `Next` have no second form with `/`, because `Next` takes no forms; only `<work>` and `<home>` have it.

### 6. The output model

New `Models/OutputModel.cs`, `OutputStep.cs` and `CommandOutput.cs`. `Observe(name, value)` (kind `value`), `ObserveAsync(name, locator)` (`aria`), `ObserveCommand(command)` (`command`) and the scope's `url` and `page`; `http` and `mcp` are reserved. An observation stays raw until `output.json` is written, which builds every step once: `Redact`, the placeholders, `<time>` and `<guid>`, `Output:Normalize`, the lines (`\r\n`, `\n` and `\r` only), the cuts. Names pass through the same rules; over 120 characters a name keeps 111, then `…` and 8 hex digits of an FNV-1a hash, and a repeated name gets ` #2`.

Deviations:
- `Observe` throws for an empty name, an `ILocator` and a task also while the model is off, and `ObserveAsync` refuses an empty name or a `null` locator while off, so a test behaves the same in every profile.
- A `CommandOutput` with a screen holds the screen alone, and an empty stream is left out.
- A string of several lines becomes the array of its lines at any depth of a value, not only at its top.
- A cut line or string keeps `MaxValueLength - 1` characters and `…`, so it is never longer than the limit; an error is cut at 200 the same way.
- Step titles are normalized like names (redaction, placeholders, `<time>`, `<guid>`, the patterns, one line).
- The error of an observation, and that of a pattern that timed out, is normalized too. If a pattern times out on the error's own text, the error is only redacted: without this guard the build of the model would throw out of its own `catch`.

### 7. The end of a step

`TestScope.CompleteStepsAsync` ends the steps once: `AutomationTest` calls it before `CleanUpAsync`, and the end of the scope for a scope without one. Later calls return the same task, and it never throws. With `Output:AriaSnapshots`, the start of each step and `CompleteStepsAsync` observe the page of the step that ends: `page`, the snapshot of `Output:AriaRoot`, with `body` when the root matches nothing, then `.First`; and `url`, the path. The values of password fields are `***`, in the two forms a snapshot writes (`AriaSnapshots.cs`). A snapshot that fails records `InvalidOperationException: the locator matches no element.` or `TimeoutException: the snapshot took more than 2 s.`; the three calls of a snapshot give no event of the timeline.

Deviation: `ObserveAsync` counts the locator's matches first, and 0 is the error at once; it reads within the same 2 s as the page's snapshot. Its observation goes to the step that was current at the call, and is dropped when the model closed while the snapshot ran. The snapshot's reading is the nested record `AriaSnapshots.Reading`.

### 8. The commands of the CLI suite

New `Running/RunObserver.cs`: a finished run is observed at once, except inside `OnlyLastAsync`, which keeps a flow's runs back and forgets them when the action calls again before a repetition. `Sform` wraps a run and its renewal of an expired session in it, so the refused run is forgotten; `EventuallyAsync` calls again before each read of a poll, so only the last read is observed. The runs are kept per flow in an `AsyncLocal`, nested calls hand their runs to the outer one, and a run that ends after its call goes to the outer one or is observed at once. The sign-in a run needs is not observed (`UnrecordedAsync`), and a run after `CompleteStepsAsync`, such as one of the clean-up, is ignored without a warning; the recording's terminal still shows every run at once. `CliTest.ObserveRun` turns a run into a `CommandOutput` through `CommandOf`: the command line, the exit code and both texts whole, so a secret over several lines is found, or the screen alone for a run in a terminal (after the second review).

Deviation: `CommandOf` is a member of its own, `internal static`, so `ModelSelfTests` checks the real conversion; the spec builds the command in the callback.

### 9. The files, the artifacts and the sets

New `Models/InputModelFile.cs`, `OutputModelFile.cs` and `ModelTest.cs`, with the schemas `42.ui-automation.input.v1` and `42.ui-automation.output.v1`. The scope writes both in `EndCoreAsync`, after the video and before `console.log`, each in its own `TryAsync`: for a recorded scope while `Output:Enabled` is on, always in recording mode, else as `Output:Keep` says; a blocked attempt that has a scope gets them too. `ArtifactKind` has `InputModel` and `OutputModel` at its end, `AttachTextAsync` refuses the two names, and `RecordingSetFiles` has `Input` and `Output` after the timeline and before the cast, the review and the video. A published set is never extended.

Deviations:
- `model.resource` is the embedded resource's name, `<namespace>.<Class>.json`, which is the class's full name plus `.json`.
- The records `DeclaredModel` and `RunFacts` are nested in `InputModelFile`, because StyleCop's SA1402 allows one type per file and section 17 lists the files.
- `AutomationTest` passes the identity's variant to its scope, and the new parameter `variant` of `CreateScopeOptions` is required, so every caller decides.
- After the first review, `OutputModelFile.Read` refuses a file without a test, its id, class, method, display name or cases, a case without its id, a file without steps, and a step without its title or observations, each with an `InvalidDataException` that says so ([Reviews](#reviews)).

### 10. Settings

New `Settings/OutputSettings.cs` and `OutputNormalizer.cs`: `Enabled` (`true`), `Keep` (`Always`), `AriaSnapshots` (`false`), `AriaRoot` (`main`), `MaxLines` (200), `MaxValueLength` (2,000) and `Normalize`. `Normalize` resolves like `Users:Pool`, whole from the highest layer that gives it; each pattern is culture-invariant with a timeout of 1 s. The checks and the section in the logged settings are as the spec has them. The CLI suite's `testsettings.json` has the four patterns `<time>`, `<date>`, `<account>` and `<version>`, checked on what the real `sform --version` printed. The admin suite's `recording` profile got `AriaRoot` `body`, `MaxLines` 500 and two patterns of the RSA keys some tests generate (`<public-key>`, `<key>`) with (b)'s step 2, and with the measurement `MaxLines` 1500, the patterns of a toast's timer and of every date (`<date>`), and `AriaSnapshots` on ([section 16](#16-the-measurement-before-the-snapshots-are-on)).

### 11. The diff

New `Models/Diff/`, namespace `_42.Testing.UI.Automation.Runtime.Models.Diff`:
- **`OutputModelDiff.Compare`** pairs steps by their case step and its occurrence, then by title; observations by name; the commands left over in a step by their leading words, so a renamed command is one change. `OutputChange` has the kind, the step, the observation and its earlier name, the path and both values.
- **`OutputDiffMarkdown`**: at most 40,000 characters, 20 changes per test and 40 lines per change, with 3 lines of context; names in code, so `<rst>` shows. Without a change: `No test's output changed.`
- **`OutputDiffReport.RunAsync`** reads `OUTPUT_DIFF_ARTIFACTS`, `OUTPUT_DIFF_HEAD`, `OUTPUT_DIFF_OUTPUT`, `OUTPUT_DIFF_SINCE` and `OUTPUT_DIFF_BASE`, takes of each test and layout the last attempt that passed, finds its base and writes `output-diff.json` (`OutputDiffEntry`, status `same`, `changed`, `new` or `unread`) and `output-diff.md`.
- **`GitCommitAncestry`** asks `git merge-base --is-ancestor`, then `git cherry` in the history of `OUTPUT_DIFF_SINCE`, so a commit merged by rebase is found.
- **The suites:** `OutputDiffUpdate`, `[Explicit]` and `[Unreported]`, in `Narration/` of the admin suite and `Coverage/` of the CLI suite, with the line `The output of <n> test(s) of <head>: a same, b changed, c new, d not compared.`; `Record-Tests.ps1` runs it on the host after publishing, with `OUTPUT_DIFF_SINCE` the merge base with `-Base`; the CLI workflow runs it after the masking of the secrets with `record`, and writes `### Changes of the output`.

Deviations of (a):
- `output-diff.md` is written always, also without a change; it shows only the tests that changed, with the layout in each test's summary.
- The labels of steps are `Step n`, `Step n #k` for a repeated number, the title for a step without one and `Preparation`, and a change of lines has `@@ -s,n +s,n @@` hunks, except one hunk that starts at the first line on both sides.
- A renamed command is one change with the path `null`, a change of kind is one change of the whole observation, and an observation added or removed shows `name: value`.
- A required variable that is missing or blank is an `InvalidOperationException` that names it; a blank optional variable counts as missing.
- More cases are `unread` than the spec lists: a head's `output.json` that cannot be read (named by its folder), a missing base folder in the folder mode, a case system or recording source that cannot be made (every case), and a base whose output model cannot be read (with no fall back to an older set). A test that links no case of the system is `new` with the note `the test links no case of <System>`, and without a base `changes` is `null`. A base set must be complete and have an output model.
- `GitCommitAncestry` keeps its answers per commit and head, stops git after 30 s, and answers unknown without git for an empty commit or one that starts with `-`. After `git cherry`, exit 0 with a line `-` is an ancestor and exit 0 without one is none; another exit code or an exception is unknown.
- `LineDiff` trims the lines both texts start and end with, and a comparison of more than 4,000,000 cells is shown as one replacement.
- Public members more than the spec lists: `OutputDiffReport.ToJson()`, `Write(fileSystem, folder)`, the names of the files and variables and the two notes; `OutputModelDiff.PreparationStep`; `OutputDiffMarkdown.MaxCharacters`, `MaxChanges`, `MaxLines` and `NoChange`.

Deviations of (b):
- `Restore-CallerEnvironment` in `Record-Tests.ps1` removes a variable the caller did not have, instead of setting it to `$null`: PowerShell made that an empty string, and an empty `UITESTS_Reporting__Testiny__ApiKey` would hide the key of the user secrets.
- The diff's run also removes `UITESTS_Target__BaseUrl`, and in the CLI workflow `UITESTS_Execution__ArtifactsPath`, so it starts no session and leaves no plan in the run's artifacts.
- The report's cell is `1 change` in the singular.
- The script adds **Changes of the output** only when a test's status is `changed`; the CLI workflow adds its heading whenever `output-diff.md` exists.
- The script's new progress line, `Comparing the outputs with their base…`, is one more `PSAvoidUsingWriteHost` (15 against 14).
- Both tools print their line through `internal static Summary(OutputDiffReport)`, which shows only with `--output Detailed`, or in the script when the tool fails; the spec names no output.
- The fake provider of `OutputDiffUpdateTests` is both a step source (whose `CreateStepSource` throws) and the recording source, because the recording profile sets no `Reporting:CaseSystem` and the case system is the one configured provider that reads cases.

### 12. The player's Model tab

`recording-set.js` reads `.input.json` and `.output.json` (`readInput`, `readOutput`, which refuse another schema), and the pure `modelOf(input, output)` returns text only; `groupFiles` leaves out a set of only the two models when another set has more. The facts of the run have the library's labels, and any other field its name with a capital first letter. `player.js` has the tabs `steps`, `review`, `model` and `log`; the tab is hidden without a model, each value is a text node, each observation a `<details>`, and a step's title moves the video.

Deviations: `player.css` has rules for the tab's pairs, labels, kinds, steps and observations, which the prototype lacked; the known facts of the run come first in their fixed order, then the other fields in the file's order; a set without steps that has a model opens on the Model tab, as in the prototype. After the first review, a `null` in an observation is shown as `null` and no longer dropped.

### 13. What leaves the machine

As the table of the spec says. The admin workflow's step is called `Keep the traces and pages private`: for a deployed target, without `use_mock_ui`, it deletes every `.zip`, `output.json` and `output_*.json`, and keeps `input.json`. The CLI workflow's step `Keep the recordings out of the artifact` also deletes the numbered copies of the TRX report (`recording_*`, `chapters_*.vtt`, `timeline_*.json`, `review_*.json`); its artifact keeps `input.json`, `output.json` and, with `record`, the output diff, all masked by the step `Run`. The comments of both workflows say why.

### 14. Existing behaviour that changes

With the default settings, every test of both suites leaves a folder with the two files, and the comment of `ArtifactCollector` says so. TUnit's result of each attempt has two more attachments. The snapshots cost time only in the admin suite's `recording` profile ([section 16](#16-the-measurement-before-the-snapshots-are-on)).

### 15. The pilot and the example

**`SchemaRestoreTests`** (`475406f4d`) is as the spec shows it: `SchemaVersions` in a file of its own, the parameter `declared`, `Placeholders.Set("rst", …)` and `Set("unt", …)` before `Fill(declared)`, `SchemaTarget.Of(model.Kind, rst)` with `Noun` and `Subject`, the configuration as `-x <name>=<value>` of scalars, and the checks unchanged. The file uses `$shared` for the two versions of the schema and the configuration. Deviation: the working files keep their names, `requires-req.json` and `s.json`.

**Case 18** (`0a23409a5`): `BulkCreate_CompactLines_CreatesMissingAncestors` observes `annotations` at the end of step 6, the grid or on a phone the list. It needs a new recording.

### 16. The measurement before the snapshots are on

On this machine, with `pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview -Selection Area -Area Annotations -Force`, fifteen runs of the area Annotations: eight by the implementer (runs 1 to 8) and seven after the third review (runs 9 to 15, for the time). Each had 34 tests, 33 on the desktop and 1 on a phone, all passed in their first attempt. `APPDATA` was empty, so no user secret and no Testiny or Claude key were read, and `gh` was not on the `PATH`. Each run with snapshots had 229 of them (195 steps and 34 preparations), none with an error. The runs with snapshots were compared in pairs through `OUTPUT_DIFF_BASE`, the earlier run as the base.

| Runs | Commit and settings | Result |
|---|---|---|
| 2 against 1 | `9150c9f6a`, `UITESTS_Output__AriaSnapshots=true`, `MaxLines` 500 | 18 changes in 8 tests: 13 values of a toast's progress bar (case 114 steps 2, 4, 5, 7 and 8; 220 steps 3, 4 and 5; 200 step 6; 205 steps 1, 2 and 5; 225 step 4), 1 progress bar gone (225 step 5), 1 toast of an earlier action still open ("Annotations disabled" at 9 %, 114 step 3), and 3 changes of `truncated` only (176 step 3: 105 and 102 lines; 178 step 6: 128 and 124; 202 step 3: 73 and 69). `MaxLines` 500 cut 117 of the 229 snapshots: the pages have up to 642 lines, and the bulk create of 1,001 keys 1,239 |
| The fix | `4a9e23e24` | `MaxLines` 1500 and a pattern `<date>` for every date, both deviations (below); a pattern removes the progress bar after a toast's Close button; two checks of `OutputDiffUpdateTests` run the patterns on lines of snapshots. 79,372 lines a run, none cut |
| 4 against 3, with the variable | `9150c9f6a` with the fix not yet committed: the files of `4a9e23e24` but for a comment and the two checks, a deviation (below) | 34 of 34 `same` |
| 6 against 4, with the variable | Run 6 `4a9e23e24`, run 4 as above | 34 of 34 `same` |
| 5 and 7 | `4a9e23e24`, without snapshots | For the time |
| 8 against 6 | `677cd9059`, the setting and no variable. Its amend made it `5a41f3f9f` and changed only the comment above the setting and the message | 1 change: in step 5 of case 113 (`AnnotationTree_Perspectives_ShowEveryPath`) the grid without a sort listed an execution before a unit, run 6 a unit before an execution |
| 9 to 14, in turn without and with snapshots | `f71946740`, which has the code of `5a41f3f9f`; without them `UITESTS_Output__AriaSnapshots=false`, with them the setting | 12 against 10 and 14 against 12: 34 of 34 `same` each |
| 15 | `f71946740`, the setting and `UITESTS_Output__MaxLines=500` | For the time; 117 observations cut, as in runs 1 and 2 |

**The changes left, with their reasons:**
- **The order of rows in a grid without a sort** (once in six comparisons). The grid keeps the order in which the catalog's seven type lists answered, four requests at a time (`stores/catalog.ts` of the admin UI), so rows of two types can swap. No placeholder, pattern or wait in the test fixes the order of the product's answers.
- **A toast of an earlier action** (once, in the first comparison, and in none of the five after the fix). A toast closes 5 s after it shows, and the step ended at about that moment. No pattern hides it without hiding every toast.

**Deviations of the measurement:**
- Section 16 asks for the work committed. Runs 3 and 4 recorded `9150c9f6a` with the fix not yet committed, which `-Preview` allows. Their files were those of `4a9e23e24` but for a comment and the two new checks, which change no recording. So the comparisons of two committed states are 8 against 6, 12 against 10 and 14 against 12.
- `MaxLines` 1500, against the 500 that section 10 sets for the profile. Section 16 offers a placeholder, a pattern or a wait, but 117 of the 229 snapshots were cut at 500. The cut hid each step's detail and its toasts at the end of `body`, so their changes showed only as another count of `truncated`. It costs size: 4.36 MB of output models a run, against 3.91 MB at 500.
- The pattern `<date>` came before any run showed a date, because all runs were on one day. The mock computes some dates from today, such as the end of a deleted annotation's 90 days, so a base recorded on another day would differ in them; the CLI suite has the same pattern. It hides every date of the page, also one that a test types: case 200 types dates relative to today and checks the status they give, so a wrong date fails its check but no longer shows in the diff.

**The time**, the sums of `results.jsonl` for the 34 tests:

| Runs | Commit | Sums | Medians per test |
|---|---|---|---|
| 9, 11, 13, without snapshots | `f71946740` | 650.9 s, 647.6 s, 650.0 s; mean 649.5 s | 18.42 s, 18.54 s, 18.61 s |
| 10, 12, 14, with snapshots | `f71946740` | 665.3 s, 667.1 s, 670.8 s; mean 667.7 s | 19.04 s, 19.22 s, 18.94 s |
| 15, with snapshots, `MaxLines` 500 | `f71946740` | 663.3 s | 19.00 s |
| 3, 4, 6, 8, with snapshots | As in the table above | 677.1 s, 697.8 s, 670.7 s, 676.0 s; mean 680.4 s | 19.47 s, 19.84 s, 19.13 s, 19.43 s |
| 5, 7, without snapshots | `4a9e23e24` | 667.9 s, 647.2 s; mean 657.6 s | 19.28 s, 18.56 s |
| 1, 2, with snapshots, `MaxLines` 500 | `9150c9f6a` | 899.1 s, 913.3 s | 25.06 s, 28.00 s |

The implementer compared runs 3, 4, 6 and 8 with runs 5 and 7: the snapshots added 3.5 % to the mean of the sums and 4.0 % per test (the median of the tests' ratios). Runs 1 and 2 were left out. They were about a third slower than every later run, with snapshots or without: their TUnit phase took 4 min 32 s and 4 min 25 s, against 3 min 3 s to 3 min 27 s for runs 3 to 15. With them, the six runs with snapshots have a mean of 755.7 s against 657.6 s, 14.9 % more, over the limit of 10 %. This review first gave a reason that does not explain their time ("runs of another commit and other settings"), so the third review asked for the time again before the decision.

After the third review, runs 9 to 14 ran at one commit, in turn without and with snapshots. The snapshots added 2.8 % to the mean of the sums (667.7 s against 649.5 s) and 3.2 % per test. The tests' ratios range from +0.1 % (`BulkCreate_DeletedKey_OffersRestore`) to +11.1 % (`AnnotationDetail_OldTabUrls_Redirect`, 6.87 s against 6.18 s). Run 15 had `MaxLines` 500, the one setting of runs 1 and 2 that the later runs lack, and took 663.3 s, like the other runs with snapshots: the cut is made when `output.json` is written, after the snapshots are read. Besides that, the code of runs 1 and 2 lacks two patterns, which can only save time. So neither the snapshots nor the settings made runs 1 and 2 slower, and the cause was not found. The machine also ran a local platform and the admin UI's mock server of another worktree, so its load is the likely cause. Runs 1 and 2 are left out of the time for this reason.

The output models of one run are 0.05 MB without snapshots, 3.91 MB with `MaxLines` 500 and 4.36 MB with 1500; the largest `output.json` of run 10 has 0.27 MB (`AnnotationForm_FieldLimits_BlockSave`). The report of each run has the column Output; that of run 4 says `same` for every test. The builds of the mock UI in the script's container installed their packages from the npm registry (`npx npm@11 ci`); nothing was published.

**The decision:** the spec's rule holds on the time measured again. After the fix, five comparisons had no change and one had the order of the grid; that change and the toast of the first comparison are named with their reasons. The snapshots add 2.8 % to the time. So `testsettings.recording.json` of the admin suite keeps `"AriaSnapshots": true` (`5a41f3f9f`). Counted with runs 1 and 2, the time would be over the limit (+14.9 %); they are left out because the snapshots did not make them slow.

### 17. The order of the work and the files

Two implementers worked at the same time, (a) on the libraries and the player and (b) on the suites, the script and the workflows, each in a worktree of its own, after (a) had committed steps 1 to 3. They are one commit, not one per step: without a stash or another worktree, a state between the steps could not be built and tested. Their commits were rebased onto `feat/424-433` in the order of the table in the [Overview](#overview). The files are those of the spec's tables, with the deviations of the sections above, and `OutputDiffUpdateTests` came with (b)'s step 2, before `OutputDiffUpdate` of step 4 needed it. The suites' checks ran on the rebased tip (130 and 105, then 107 after the measurement); the rebased commits were not built one by one.

### 18. Docs

The docs commit (`d14768961`) implements both lists of the section:

| Page | What changed |
|---|---|
| `readme.md` (the reference) | The `Output` settings; a section "Input and output models" (the files, placeholders and `Fill`, observations, the snapshots of the page with the measurement's numbers, the output diff and its base); "Variants from JSON models" with both forms, `$shared`, data and not expectations, and the new problems; `TargetPlaceholders`; the members of a test; the files of a set; the Model tab; the limits; `tests[].model` of the plan; the copied sample of `SchemaRestoreTests.json` |
| `guide/01`, `05`, `09`, `10`, `14`, `16`, `readme.md` | 01: the two files in the evidence of a run. 05: a section "Generated names in the output" (the names of the generators, the seed of the recordings). 09: "The input and output models", the Model tab, "The output diff". 10: "Shared data" and "Placeholders and `Fill`". 14: "Reading the output diff of a pull request", and `input.json` first for a failed attempt. 16: two settings and "The input and output models" with its messages. The index has 11 rows more. Chapter 07's marker was changed by `475406f4d` with its source |
| `tholistic.md`, `tholistic-plan.md`, `tholistic-contract.md` | The models in the principles, the layers and the packages; the roadmap's row without a number; the paragraph that said the models were not a phase yet; the kinds `input` and `output` and the sets, as they exist now |
| The package readmes of `Abstractions`, `Runtime` and `Runtime.TUnit` | The kinds and the set's files; the namespaces `Models` and `Models.Diff`, `$shared` and `ModelHash`, `TargetPlaceholders`; the members of a test |
| The suites' pages, `src/Platform/Automation.Shared/README.md`, `docs/github/workflows.md`, `CLAUDE.md` | The column Output and the steps of `Record-Tests.ps1`, the files, what the CLI suite observes, the pilot's current sample, the CI artifacts and summaries; `Placeholders()`; the line of `Testing/UI.Automation.*` and the pull request routine's table |

| Deviation | Reason |
|---|---|
| The package readme of `Runtime.TUnit` changed too | It lists the members of a test, and `Placeholders`, `Fill`, `Observe` and `ObserveAsync` are new ones |
| `guide/11-the-plan-of-a-run.md` changed too: `model` of the plan is the `ModelHash`, and a changed model is a line `~ <id>: model sha256:… -> sha256:…` | The chapter said that part 3 fills it |
| The guide's new sections are excerpts of the code; it has no sketch of this work | The section says so: the work has no phase number |
| The links to this review came in the commit that adds it | No commit links a file it does not have |
| A link of the reference to a chapter that does not exist (`guide/05-users-and-data.md`) was fixed before the docs commit | The link check found it |

### 19. Tests

What section 19 asks for, and where it is:

| Section 19 | Test |
|---|---|
| (a) `Abstractions`, `Reporting.Repository` | The order of `All` and the two files in `RecordingSetTests`, `RecordingStoreSetsTests` and `RepositoryRecordingPublisherTests` |
| (a) The parser | `ScenarioModelsParseTests` (the problems, the merge and its order, the new messages) and `ScenarioVariantHashTests` |
| (a) `PlaceholderMap` | `Models/PlaceholderMapTests.cs`, 24 methods |
| (a) `OutputModel` | `Models/OutputModelTests.cs`, 18 methods |
| (a) The settings | `SettingsLoaderTests`, `SettingsRedactionTests` |
| (a) The session | `AutomationSessionTests` with the fake `NamedSetup` |
| (a) The scope with a mocked page | `Models/TestScopeModelTests.cs` (13 methods), `Models/AriaSnapshotsTests.cs` (4), `Recording/CallTextTests.cs` |
| (a) The files | `Models/ModelFilesTests.cs` (4) and the changed `TestScopeRecordingTests` and `TestScopeWithoutBrowserTests` |
| (a) The diff, the base, `GitCommitAncestry`, the report, the Markdown | `Models/Diff/`: `OutputModelDiffTests` (12 methods), `OutputDiffReportTests` (17), `GitCommitAncestryTests` (5), `OutputDiffMarkdownTests` (6) and `LineDiffTests` (5) |
| (a) `Runtime.TUnit` | `AutomationTestTests` (the parameter of `CreateScopeOptions`), `JsonModelsTests`, `RunPlanFactoryTests` (the model's hash) |
| (a) The player | `recording-player.test.mjs`: the two files, `modelOf`, `groupFiles`, a field of `run` the page does not know |
| (b) The CLI suite's self tests | `RunObserverSelfTests.cs` (9 methods), `ModelSelfTests.cs` (5) and, after the second review, `CliTestRunsSelfTests.cs` (3) |
| (b) The admin suite's checks | `Narration/OutputDiffUpdateTests.cs` (6 methods: the report over recordings in memory, the patterns on a generated PEM key and JWK and, after the measurement, on lines of snapshots, the kinds of `PlatformData`). The four checks of the patterns test the patterns alone, because the constructor and `Build` of `OutputModel` are internal: they apply the profile's `Output:Normalize` in its order with their own `Regex.Replace`, and with `RegexOptions.None`, because the suite's `RegexOptionsTests` refuses `CultureInvariant` in test code. In a model the patterns come after the redaction, the placeholders, `<time>` and `<guid>`, which `OutputModelTests.Build_NamesTimesAndGuids_ThenAppliesTheSuitesPatterns` checks; so in a real model a run's id, such as the one in the text of `ThePatternsOfTheRecordingProfile_HideADate`, is already `<run>` when the pattern sees it. The CLI suite checks its patterns through a session, a scope and `output.json` (`ModelSelfTests.ThePatternsOfTestsettings_HideTheTimesDatesAccountAndVersion_ThatSformPrints`) |
| (b) `Automation.Shared` | `PlatformTargetSettingsTests` (`Placeholders()`) |
| By hand | The measurement (section 16). A smoke check of the Model tab in headless Chromium, over a scratch folder store with two sets of variants: the labelled facts, a value `<img onerror>` that stays text, a step's title that moves the video, no error in the console. A real preview in the player is left for after the merge; the CLI pool has no passwords on this machine |

The numbers of the runs, by part (the implementers' and the reviewers' runs; the suites' last two also at the docs commit and at this review):

| Project | Before part 3 | After |
|---|---|---|
| `UI.Automation.Abstractions/test` | 84 | 84 (the lists changed, no test was added) |
| `UI.Automation.Runtime/test` | 621 | 680 after (a)'s steps 1 to 3, 730 after the diff, 746 after the first review's fixes |
| `UI.Automation.Runtime.TUnit/test` | 70 | 72 |
| `UI.Automation.Reporting.Repository/test`, `Reporting.Testiny/test` | 90, 184 | 90, 184 |
| `Automation.Shared/test` | | 57 |
| `npm test` in `docs/42for.net` | 62 | 69 after the player, 70 after the first review's fixes |
| The CLI suite's self tests and coverage checks | 112 | 121, 124 and 125 during (b)'s steps 1 to 3; 125 three times after step 4; 129 twice after the second review's fixes; 130 with the fixes of the flaky self tests |
| The admin suite's checks and narration | 101 | 104 after (b)'s steps 1 to 3; 105 four times after step 4; 107 after the measurement |
| `actionlint` 1.7.12 on the two changed workflows | 3 findings | The same 3, none new: `queue` at `Platform.Cli.AutomationTests.yml:92` and `Platform.UI.Admin.AutomationTests.yml:95`, SC1012 at `Platform.UI.Admin.AutomationTests.yml:260` |
| PSScriptAnalyzer on `Record-Tests.ps1` (warnings and errors) | 14 `PSAvoidUsingWriteHost`, 1 `PSUseBOMForUnicodeEncodedFile` | 15 and 1; no error |

During (a)'s steps 1 to 3 the CLI suite once had a failure of the `FakeEditor` self test, and after the first review's fixes one of the `StoryTree` terminal self test; both are the flaky tests that `25578e378` and `9150c9f6a` fix. The admin suite's check of regex options failed once (103 of 104), when the test of the admin patterns used `RegexOptions.CultureInvariant`, which Playwright does not take; the test uses `RegexOptions.None` now. A run of `SchemaRestoreTests` without a target wrote a plan with a `sha256:` model for each of the three variants. The folder mode of both tools and the script's new step and table were also run on their own, with made-up output models; `Record-Tests.ps1` end to end ran only in the measurement.

## Reviews

Each part had a review by a reviewer of its own before its fixes.

**The first review, of (a)** (`1ec42979f` to `fcccf286b`), fixed by `4f87ede4d`:
- **Important:** `OutputModelFile.Read` accepted a file without a test or without steps, and the diff then failed with a `NullReferenceException`. `Read` now checks what a reader needs, with the messages of [section 9](#9-the-files-the-artifacts-and-the-sets).
- **Minor, fixed:** in the folder mode a base that could not be read made its test `new` and an entry of its own, now it is the note of the head's test of the same folder, which is `unread`; the walk of a folder ran outside its `try`, so an error of the walk escaped instead of becoming a note; `ReplaceLineEndings` also split lines at form feed, NEL, LS and PS (`WithNewLines` splits at `\r\n`, `\n` and `\r` only); a comment in `AutomationSession` was at the wrong member; the test of the one pass of `Normalize` could pass without it; the player dropped a `null`.
- **Rejected:** the prefix of the spec's table for the case-only problem of section 2. The variant's location starts every other problem of a variant, and it also names a variant whose `$name` is missing or wrong, which the table's prefix cannot.
- **For the docs:** the quote of a message in `guide/10-scenario-models.md` (line 127 then), which the docs commit corrected with the message's two forms.

**The second review, of (b)** (`694dd98a8` to `de558f518`), fixed by `0f3e1117f`, found nothing important:
- **Fixed:** no self test covered how `CliTest` wires the runner, `RunObserver` and the output model. `CliTestRunsSelfTests` (3 tests) does now: a run is observed, then recorded; a run while `unrecorded` is set is neither; of the reads of `EventuallyAsync` each is recorded and only the last observed. A probe derived from `CliTest` stands in for the scope, so `OnFinished` and `UnrecordedAsync` became `private protected` and `ObserveRun` and `Record` `private protected virtual`; a mutation of the wiring made the three fail. `CommandOf` put a terminal's screen into `stdout` as well as `screen`, which only the output model's preference for the screen kept out of `output.json`; `ModelSelfTests.ATerminalRun_IsItsScreenAlone` checks the screen alone.
- **Rejected:** the new `PSAvoidUsingWriteHost`. The line is a progress line like the script's 14 others that the analyzer names.

**The third review, of the measurement, the docs and this review** (`4a9e23e24` to `f71946740`), fixed by the commit `docs(testing): address the review of the measurement and the docs of the input and output models`:
- **Important, fixed:** this review left runs 1 and 2 out of the time for a reason that does not explain it, and with them the snapshots add 14.9 %. [Section 16](#16-the-measurement-before-the-snapshots-are-on) now gives the numbers with them, the time measured again (runs 9 to 14: 2.8 %), and run 15, which shows that their `MaxLines` 500 does not explain it either.
- **Important, fixed:** the table gave `4a9e23e24` for runs 3 and 4, which recorded `9150c9f6a` with the fix not yet committed, against "with the work committed" of section 16; it also called the amend of `677cd9059` a rebase. Both are corrected, the first is named as a deviation, and the repeat added two comparisons of committed states.
- **Important, fixed:** `MaxLines` 1500 and the pattern `<date>` were listed as plain fixes. Section 16 now names both as deviations, with what each costs.
- **Minor, fixed:** "Left for after the merge" lacked the implementer's open points on the snapshots in every area (three rows now). The reference said the order of rows changed "once in 8 runs" (now once in six comparisons of runs with snapshots). Its text on a scope without a browser left out `Output:Keep` `Off`, and that recording mode writes both files with `OnFailure`. The comment of the `<date>` pattern in `testsettings.recording.json`, and the suite's page, named only the mock's dates, while the pattern hides every date of the page, also one that a test types. Section 2 did not name implementer (a)'s deviation of the plan's missing `model`. The Overview said the work was on `feat/424-433`, and did not count the commit of this review.
- **Minor, fixed by a note:** the new checks of the admin patterns test the patterns alone, not through `OutputModel`; [section 19](#19-tests) says so and why. A check through a session and a scope, like the CLI suite's, would also have to turn off the recording and the review of the recording profile; it was not written.
- **Found during the fixes:** the row "8 against 6" had the two rows of the grid the wrong way round. Run 8 listed the execution first.

## Left for after the merge

| Run or question | Expected |
|---|---|
| The CLI pilot with a target, and its recordings in CI (`Platform.Cli.Recordings`) | The three variants of `Schema_Restore` publish sets with `.input.json` and `.output.json`, whose model has `<rst>` and `<unt>` and whose placeholders have their values; the job summary has **Changes of the output**, `new` for each test the first time |
| A recording of case 18 and of the three `Schema_Restore` variants | Their newest sets have the models, and the freshness check stops warning about them |
| The first real preview of the Model tab | The player opens a published set of each suite and shows its model, placeholders, facts and observations |
| The diff in CI against Testiny and `git cherry` | A second recording run finds the first one's sets as bases, also when their commits came to `main` by rebase; the status `same` for a test that did not change |
| `Record-Tests.ps1` with the Testiny key of the user secrets | The diff finds the bases among the published sets; the measurement compared runs in the folder mode only, without user secrets |
| A recording of every area with the snapshots on (`Platform.UI.Admin.Recordings.yml`, `selection` `all`) | The measurement covered the area Annotations only. In every area: the time with the snapshots at most 10 % over the time without, no observation with `truncated` at `MaxLines` 1500, and a second run of one commit with no change, or each change with its reason |
| The size of the output models in a full refresh | 4.36 MB for the 34 tests of Annotations, the largest `output.json` 0.27 MB. Each set's `.output.json` stays under `Reporting:Testiny:MaxAttachmentBytes` (25 MB): the publisher leaves a larger file out of its set, and a set without its `.output.json` is no base of the diff |
| The toast of an earlier action | Seen once, in the first comparison. If it comes back: a wait for a quiet page (the spec's Later), or a pattern that hides the toasts, which also drops their texts from the models |
| `TUNIT_DISABLE_GITHUB_REPORTER` in `Platform.UI.Admin.Recordings.yml` | `Record-Tests.ps1` runs `OutputDiffUpdate` without it, so TUnit's GitHub reporter may add a second summary of one test to that job's summary. The CLI workflow sets it |

**Telemetry.** While (b) checked the CLI suite's patterns, it ran `dotnet src/Platform/Cli/src/bin/Debug/net10.0/42.Platform.Cli.dll --version` once without `DO_NOT_TRACK`. sform printed its notice of anonymous usage data, so one event may have gone to PostHog. Every other run of sform went through the suite's runner, which sets `DO_NOT_TRACK=1` and `SFORM_TELEMETRY_OPTOUT=1`.

Later work, as the spec lists it: a CLI recording twice at one commit, display names in the CI pool, the observations as evidence of the QA review, HTTP and MCP observations with Phase 6, and a longer wait for a quiet page only if a later measurement needs it.
