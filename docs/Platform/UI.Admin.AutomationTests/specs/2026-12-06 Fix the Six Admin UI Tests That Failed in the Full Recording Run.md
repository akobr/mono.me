# Fix the Six Admin UI Tests That Failed in the Full Recording Run

Linear: [424-381](https://linear.app/424fun/issue/424-381/fix-the-six-admin-ui-tests-that-failed-in-the-full-recording-run).

## Problem

On 2026-12-03 every admin UI automation test was recorded against the mock UI (`Record-Tests.ps1 -Selection All`, commit `5ecc948`). 239 of 245 cases passed and were published to Testiny. Six failed, so their cases got no new recording:

| Group | Case | Test | Failure |
|---|---|---|---|
| 1 | TC-118 | `SettingsPreferencesTests.Preferences_ChangeAndReset_RestoresDefaults` | `System.ArgumentException: Unsupported RegularExpression flags` |
| 1 | TC-124 | `SettingsPreferencesTests.Preferences_PersonalDateFormat_WinsOverProject` | the same |
| 1 | TC-78 | `SettingsSharedTests.Settings_DateFormat_ChangesShownDates` | the same |
| 2 | TC-121 | `NavigationRoutingTests.PageMemory_ReturnToSection_RestoresItsFilter` | after `g a` the page stayed on `/configurations?q=key:…` |
| 2 | TC-116 | `NavigationShortcutTests.Shortcuts_GoTo_OpenSectionsOfLastView` | after `g c` the page stayed on `/annotations?mock-scenario=default` |
| 3 | TC-105 | `ModelingSchemaTests.Schemas_VersionsAndDelete_ShowHistoryThenNone` | the heading "No schema, no history" never showed after the delete |

The goal: all six pass on the mock UI with and without the `recording` profile, and their cases are recorded and published.

## Current State

The run's artifacts (`results.jsonl`, a trace and a screenshot per failure) were analysed. Each group has one root cause.

### Group 1: a regex flag that Playwright refuses

- `src/Platform/UI.Admin.AutomationTests/src/Pages/DateFormatSelect.cs:87` (`ExpectFormatAsync`, used by `SelectAsync`) passes `new Regex(…, RegexOptions.CultureInvariant)` to `Expect(combobox).ToHaveTextAsync`.
- Playwright for .NET turns a `Regex` into a JavaScript one (`Microsoft.Playwright.Helpers.RegexOptionsExtensions.GetInlineFlags`). A probe of Playwright 1.63.0 shows which options it takes:
  - **accepted:** `None`, `IgnoreCase` (`i`), `Multiline` (`m`), `Singleline` (`s`), and `Compiled` (ignored);
  - **refused:** `ExplicitCapture`, `IgnorePatternWhitespace`, `RightToLeft`, `ECMAScript`, `CultureInvariant` and `NonBacktracking`.
- A refused option throws only when the call runs, so the build and every test that does not reach the call stay green. The three date-format tests are the only ones that reach this method.
- `CultureInvariant` also shows up in `PlatformAutomationSetup.cs:90` and `Tests/Maintenance/AutomationDataTests.cs:146`, and in `src/Platform/Automation.Shared/src/PlatformNames.cs:14` (shared with the CLI tests). None of these reaches Playwright. Without `IgnoreCase` the option does nothing at all.

### Group 2: a chained shortcut slower than the app's chain window

- `Pages/App.NAV.cs:72-82` (`App.PressShortcutAsync`) blurs the focus, then presses each key with its own `Page.Keyboard.PressAsync`. Its comment says the keys come "well within the app's 800 ms for a chain".
- The app's go-to chains (`g-a`, `g-c`, `g-g`, `g-o`, `g-s`, `g-t`, `g-e`) are Nuxt UI 4.11 `defineShortcuts` entries (`ui.admin/src/app/components/shell/CommandPalette.vue:171-181`). `defineShortcuts` drops a started chain 800 ms after its last key (`chainDelay`, default 800). A key that comes later starts a new chain.
- The `recording` profile slows every action in two ways:
  - `Browser:SlowMoMs` = 300;
  - the screencast's action labels (`Recording:ShowActions`, `ActionDurationMs` = 800, `ScopeRecorder.ShowActionsAsync`) hold each action while its label shows.
- The trace of TC-116 shows the delay: `keyboardPress g` takes 822 ms, and `keyboardPress c` starts 1,130 ms after `g`. The chain had already expired, so `c` alone did nothing.
- TC-121 fails the same way at step 3 (`g a`).
- Only these two tests press a chain. The single-key shortcuts (`?`, `[`) passed in the same run.
- Without the `recording` profile the two presses are a few milliseconds apart, so the tests pass. This is a test problem, not a routing bug.

### Group 3: the test expects what the admin UI did before 424-221

- Case TC-105 and its test `ModelingSchemaTests.cs:376-455` were written on 2026-11-02. They expect step 7, the tab "Versions" after a typed delete, to show the empty state "No schema, no history" (`ModelingSchemaPage.NoHistory`, `Pages/ModelingSchemaPage.MOD.cs:54`).
- 424-221 (2026-11-10, "Restore a Previous Version of a Configuration, Template or Schema") made a deleted schema keep its versions, so that a restore can bring it back:
  - **the UI:** `SchemaDetail.vue:198-206` passes `:deleted="missing"` to `VersionsView`, and that view shows the alert "The schema is deleted" / "Restore one of its versions to bring it back." above the timeline;
  - **the API:** keeps the history items of a deleted schema;
  - **the mock:** does the same, so the tab never shows the empty state after a delete.
- The failure screenshot shows this state. TC-105 has failed since 424-221; the full recording run was the first run that included it.
- The screenshot also shows an admin UI bug:
  - **The bug.** Right after the delete, v2 still carries the badge "current", and v2 offers no "Restore". Only v1 does.
  - **The cause.** `SchemaDetail.vue:102` passes `current: schema.data.value?.Version` to the timeline. TanStack Query keeps the last data when the refetch after the delete fails with `404`, so `current` stays at the deleted version.
  - **The effect.** `VersionTimeline.canRestore` hides "Restore" on the current version. So the latest content of a just-deleted schema, the main use of 424-221, cannot be restored until the page loads again. After a reload there is no stale data, so v2 offers "Restore".
  - **The same in templates.** `TemplateDetail.vue:113` has the same code.
  - **Not in configurations.** `ConfigurationVersions.vue` takes the current version from `useConfiguration`.
  - **No test covers it.** The unit test "are listed for a deleted template" (`test/unit/configuration/version-restore.test.ts`) mounts the detail after the delete, so it never sees stale data.
- The case's step 8 is out of date too. It still describes the "Discard changes?" bug of 424-152. 424-158 fixed that bug, and the test (`LeaveDeletedSchemaAsync`) already expects that no dialog asks.

## Proposed Changes

### 1. Group 1: no regex option that Playwright refuses

1. **`Pages/DateFormatSelect.cs`.** `ExpectFormatAsync` passes the regex without `RegexOptions.CultureInvariant`. The pattern has no letters that change by culture, and without `IgnoreCase` the option would do nothing anyway.
2. **The other three uses.** Drop the same no-op option from `PlatformAutomationSetup.cs`, `Tests/Maintenance/AutomationDataTests.cs` and `Automation.Shared/src/PlatformNames.cs`. The new check below then holds for every regex of the code that reaches Playwright in the admin UI tests.
3. **The new check: `Checks/` in the test project.** Plain TUnit tests, run without a target, like the narration checks:
   - **Category.** A new category `PlatformCategories.Checks` = `"Checks"`, `[Unreported]`.
   - **`RegexOptionsCheck` (static).** Reads C# sources with Roslyn's syntax only, as `TestNarration` does. It finds every member access `RegexOptions.<Name>` and every `RegexOptions` argument of `[GeneratedRegex]`, and returns each option that Playwright refuses with its file and line. Its allow-list matches the probe: `None`, `IgnoreCase`, `Multiline`, `Singleline`, `Compiled`. A comment explains why: Playwright turns a .NET regex into a JavaScript one, and the failure shows only when the call runs.
   - **`RegexOptionsTests.TheRegexOptions_OfTheTestCode_ArePlaywrights`.** Scans every `.cs` of `src/Platform/UI.Admin.AutomationTests/src` and `src/Platform/Automation.Shared/src`, without `bin/` and `obj/`. It reports `<file>:<line>: RegexOptions.<Name> …`. It skips with a reason when the sources are not at hand (the narration checks' `FindRepository`).
   - **`RegexOptionsTests.TheCheck_FindsTheOptionsPlaywrightRefuses`.** Runs the check on sample sources: the old `DateFormatSelect` line, a `[GeneratedRegex]` with `CultureInvariant | IgnoreCase`, and a clean `IgnoreCase | Multiline`. This proves the check finds what it should, even when the code has no hits.
   - **Why a test and not an analyzer.** A Roslyn analyzer project or `Microsoft.CodeAnalysis.BannedApiAnalyzers` would add a new project or package. The project already reads its sources with Roslyn for the narration checks, and the test runs in `dotnet test --solution 42.mono.slnx`.
4. **Documentation.** `docs/Platform/UI.Admin.AutomationTests/automation-tests.md`:
   - "Write a test": a rule on the regex options Playwright takes;
   - a short "The checks" paragraph: the `Checks` category and how to run it;
   - a row in the troubleshooting table for "Unsupported RegularExpression flags".

### 2. Group 2: a chained shortcut in one keyboard call

1. **`App.PressShortcutAsync`.**
   - A single key keeps `Page.Keyboard.PressAsync(key)`.
   - A chain must be single characters, else `ArgumentException`. It is typed in one call, `Page.Keyboard.TypeAsync(string.Concat(keys))`. Playwright sends a keydown and a keyup per character, with no delay between them. The `SlowMo` pause and the action label then come once per call, not once per key, so the keys stay inside the app's 800 ms window in any profile.
   - The app reads `KeyboardEvent.key` (`'g'`, then `'c'`), which a typed character sets exactly as a pressed key does.
2. **The comment of `PressShortcutAsync`.** It explains why the chain is one call: the `recording` profile paces every Playwright call (SlowMo 300 ms plus the 800 ms action label), more than the app's chain window.
3. **The recording.** The recording shows one action label, `type "gc"`, for the chain (`CallText`: `keyboardType`). The step's title still says "press g, then c".

### 3. Group 3: TC-105 follows the restorable delete of 424-221

1. **Admin UI fix: a deleted schema or template has no current version.**
   - `SchemaDetail.vue`: `current: missing.value ? undefined : schema.data.value?.Version`.
   - `TemplateDetail.vue`: the same with `template`.
   - A comment explains that a failed refetch keeps the last data, so a deleted document would still name its last version as current.
   - Result: right after a delete, no version is badged "current", and every version that has not expired offers "Restore", including the latest one. This matches what a reload already shows.
2. **Unit tests** in `test/unit/configuration/version-restore.test.ts`, under "the versions of a deleted document":
   - **A schema deleted while its detail is open.** Mount `SchemaDetail` of a type schema with a history on `?tab=versions`: its newest version is badged "current" and has no "Restore". Delete it through the SDK (`deleteConfigurationSchema`) and invalidate the queries. Then:
     - the alert "The schema is deleted" shows;
     - no version is badged "current";
     - `Restore v<newest>` is offered.
   - **The same for a template** with `TemplateDetail` and `deleteTemplate`.
3. **Test `ModelingSchemaTests`, case TC-105:**
   - **The name.** `Schemas_VersionsAndDelete_ShowHistoryThenNone` becomes `Schemas_VersionsAndDelete_KeepHistoryToRestore`.
   - **Step 7, after the delete.** The tab "Versions" shows the deleted alert (a new `VersionsView.DeletedAlert(document)`: the alert titled "The <document> is deleted"). The timeline still lists v2 above v1, neither badged "current", and both offer "Restore" (a new `VersionsView.RestoreButton(version)`: "Restore v<n>"). `NoHistory` is no longer expected here. It stays for MOD-SCH-03, where nothing was ever saved.
   - **The comment above the test.** Updated to match.
   - **Steps 1–6 and 8.** No change. Step 8 already leaves without "Discard changes?" (424-158).
4. **The case in Testiny (project 1, TC-105).** Read and written as `xml`, with its `_etag`:
   - **Title:** "Schema versions show the history and a comparison, and a typed delete keeps them restorable";
   - **precondition:** "Automated:" names the new test;
   - **step 7's expected result:** the alert "The schema is deleted" with "Restore one of its versions to bring it back."; the timeline still lists v2 above v1, neither badged "current", and each offers "Restore";
   - **step 8:** "Close the detail", expected: no "Discard changes?"; section "Annotation schemas" has no row for rst.`<r>`. The note of the 424-152 bug goes, because 424-158 fixed it.
5. **The snapshot and the catalogue:**
   - `Narration/case-steps.json`: case 105's test name and steps 7 and 8, as Testiny then has them;
   - `docs/Platform/UI.Admin.AutomationTests/test-cases.md`: the row of MOD-SCH-07 (title, test).

   The historical specs and reviews are left as they are.

### 4. Verification

- **Build:** the test project builds; StyleCop is clean.
- **The plain checks:** `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"` and the `Narration` category.
- **Admin UI:** `npm test` (Vitest, at least `version-restore`), `npm run lint` and `npm run typecheck`.
- **Without recording:** the six tests on the mock profile, against the e2e mock build on `127.0.0.1:4174`.
- **With recording:** the six tests with `Record-Tests.ps1 -Preview -Selection Cases -Cases 118,124,78,121,116,105`, in Docker or `-NoContainer` against the same build.
- **Publish.** After the push, `Record-Tests.ps1 -Selection Cases -Cases 118,124,78,121,116,105` publishes the six recordings to their cases. Its table and gaps go into the pull request's description, following the routine of "Record a test". If Docker is not available, the pipeline `Platform.UI.Admin.Recordings` (cases) does it from `main` after the merge.
