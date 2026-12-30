# Close the Gaps of the QA Reviews

Linear: [424-575](https://linear.app/424fun/issue/424-575/close-the-gaps-that-the-qa-reviews-found-in-the-admin-ui-automation).

## Overview

This review covers the whole [spec](../2026-12-30%20Close%20the%20Gaps%20of%20the%20QA%20Reviews.md). The 43 steps that did not check what their case promises check it now. The checks that a recording did not show are verifications of the timeline, so a QA review sees them. The case texts that promised what a run cannot show are corrected in Testiny, and the snapshot follows them. Each new check of a real gap was seen failing with a wrong value before it was kept.

## What Was Done

### 1. Captions that say what was checked

`CallText` reads the expected value of `to.be.checked` ("is not checked", "is indeterminate"), words `to.be.readonly` and `to.be.detached`, and says when it cut the query of an opened address ("its query is left out"). `CallTextTests` holds the shapes of a real trace.

### 2. `Verify` in a browser recording

`TestScope.VerifyAsync` writes the tracing group `Verify: <sentence>`, with a child `Failed: <message>` when the check throws. `TimelineBuilder` makes it a verification, not a step group. The sentence is redacted first, then put on one line and cut at 1,000 characters.

**Different from the plan: both overloads are in `AutomationTest`.** The plan put the synchronous one into `UiTest`. A `Verify(string, Action)` in a derived class hides the `Verify(string, Func<Task>)` of its base: C# binds an `async` lambda to `Action`, nobody awaits it, and a check that fails passes. The compiler's warning CS4014 showed it. Both overloads are in the base class now, and `CliTest` declares both with `new`. A test for `UiTest` and one for `CliTest` read the bound overload from an expression tree. They do not cover another base class: one that declares a `Verify` of its own must declare both overloads and needs the same test.

**Added after the review:** a check that still runs when the test ends (a timeout, a cancelled run) is a failed one, "the test ended before the check did". Playwright ends its group without an error, so it looked like a passed one.

### 3. `App`

`App.Of` creates the app of a test in one place, with `IsMock` and `VerifyAsync`. `ExpectQueryAsync` ends with an assertion of the URL, `ExpectNoToastAsync` watches for a second after the step's result, `ExpectToastsGoneAsync` waits out the toast of an earlier step, `ExpectTypeColorAsync` is an assertion of the style, and `ExpectStoredSettingAsync` runs in `VerifyAsync`.

`Checks/AppTests` (category `ChromiumChecks`) shows that these checks can fail. Its late toast first started with the page, so on a busy computer the toast was gone before the watch began, and the check of the check failed. It now starts with the watch.

### 4. Files, requests and copied text

`WaitForCopiedTextAsync`, `WaitForRequestAsync`, `ExpectRequestAsync` and `ExpectNoRequestAsync` show themselves in a recording, and so do the new `ExpectFileNameAsync` and `ExpectFileNotEmptyAsync`. The content of a file is a `Verify` in its test. A sentence never names the value of a secret.

### 5. Saves that prove their success

`FeatureLimits.ExpectDoneAsync`, `ConfigurationDetail.SaveAsync`, `ModelingTemplatePage`, `BulkCreateDialog` and `MachineCreateDialog` end with an assertion of the success alone. On the mock a saved configuration must show its version. `GraphLegend` expects exactly seven chips with their names.

`DateFormatSelect.ExpectFormatAsync` expects the whole text of the format in one assertion. Two things differ from the plan. The select keeps the day on which the page was loaded, so after midnight the check accepts that day or today; it does not repeat the assertion for the new day. And `IsoDateTime` takes UTC, GMT with or without an offset, and also a short name such as EST, which the browser shows for some zones.

### 6. The real gaps

All steps of the spec's two tables are closed. The ones worth a note:

- **TC-107 s3.** On a deployed target the test reads the `invitation_token` of the authorization request that opens AuthKit. The mock never sends it, so `InvitationLandingPageTests` checks the page object against a stand-in page, and a unit test of the admin UI checks that the landing page gives the token to the sign-in. **The deployed branch has not run against a real AuthKit.**
- **TC-182 s1, s2.** The policy saves 90 days, which differs from the default of 365. A rule of the model refuses 365.
- **TC-194.** The test runs in a disposable project as an Owner, so the warning counts exactly one secret. `test-cases.md` and the counts of `automation-tests.md` follow.
- **TC-62, TC-133.** The test reads the total of the view once and expects exactly it, in TC-133 in the visible summary and in the graph's name. The number of dimmed nodes of TC-62 comes from `data-dimmed`.
- **TC-72 s4.** The palette must show the role that Organizations showed in step 1.
- **TC-170 s4, TC-187 s5, TC-114 s7.** The tests still accepted bugs that the admin UI has fixed since. They expect the right result only. TC-114 was not in the issue. `DiscardChangesDialog.DiscardIfShownAsync`, which only TC-187 used, is gone, and so are `DetailPanel.Gone` and the overload of `CodeEditor.ExpectTextAsync` that took several texts, which nothing used.

`KeyValueExportFiles.ExpectFlatValue` fails when a file has the key of a secret without its value. `KeyValueExportFilesTests` (category `Checks`) covers the checks of a file and that no error names a value.

### 7. The checks that only the recording missed

They run in `Verify`, or an assertion ends them. Checked again on the way:

- TC-60 s2: its checks ran only after step 3 had begun. They are in step 2 now.
- TC-141 s6: from 1024 pixels the button "Pin the detail" is visible, not only counted.
- TC-134 s4: the check that the URL has no query accepted the parameter of a mock scenario.
- TC-212 s3: the sentence says how many items the document has. On the mock it has none, so the check looks at nothing there (see "Left").

### 8. Admin UI

`GraphCanvas.vue` has `data-dimmed` on its root element. Unit tests cover it and the invitation token of the landing page (`invitation-landing.test.ts`). The comment about the attribute is inside the root element: before it, Vue makes a fragment of the component in a development build, and the attributes from outside get lost.

### 9. The cases in Testiny

The spec's eleven cases are changed, and six more. TC-194 and TC-228 changed in more steps than planned:

| Case | Change |
|---|---|
| TC-81 s6, TC-114 s7, TC-147 s7 and s8, TC-96 s6 and s7 | without the notes about bugs that are fixed |
| TC-96 s1 | the empty sections, which only a deployed target shows, are a note |
| TC-107 s3 | the mock's way; the way of a deployed target is a note |
| TC-182 s1, s2 | the lifetime of 90 days |
| TC-194 s4, s6 | the file names of the disposable project, and the toast of step 2 |
| TC-228 s1 | the total is the count that the list shows without a filter |

A note is in the precondition, because a QA review judges a recording by the steps alone. `case-steps.json` is read again.

### 10. Tests

| What ran | Result |
|---|---|
| The suite on the mock build, desktop | 266 passed, 5 skipped by their layout, 1 failed |
| The suite on the mock build, phone | 252 passed, 20 skipped by their layout |
| `Checks` and `Narration`, `ChromiumChecks` of the admin suite | 305 and 51 passed |
| `UI.Automation.Runtime`, `Runtime.TUnit` with its integration tests | 1,058, 93 and 16 passed |
| Self tests and coverage checks of the CLI suite, checks of the journeys | 151 and 53 passed |
| Unit tests of the admin UI | 3,677 passed, 1 failed |
| End-to-end tests of the admin UI: graph, access, accessibility | 289 passed, 1 skipped |

Both failures came from the busy computer. TC-515 lost one script of the page to `ERR_NO_BUFFER_SPACE`, a lack of sockets in Windows, and passed in the next run. The unit test `settings-project-settings.test.ts` ran into its limit of five seconds while the type check and the linter ran, and passed on its own.

After the two full runs, `TestScope` and `DateFormatSelect` changed once more (sections 2 and 5). The target-free checks and the Settings tests on both layouts ran again after that, not the whole suite.

Nothing ran against a deployed target.

### 11. Documentation

`automation-tests.md` and the `README.md` of the suite, `readme.md` and the chapters 3 and 9 of the guide, `workflows.md` and `CLAUDE.md` describe `Verify`, the helpers that show themselves, and the new checks.

### 12. Recordings

95 cases are recorded and published with their QA reviews: the 82 tests that changed, and 13 more that this work closes only through a page object or a helper. All passed. Their output models are the same as before, except for the intended changes (TC-182 with 90 days, TC-194 in its own project) and TC-84, where the revealed secret is `***` instead of its placeholder.

| | Before | Now |
|---|---|---|
| Steps with a remark, in these 95 cases | 165 | 27 of 559 |
| The 43 steps with a real gap | 43 | 40 are covered, 3 have another, smaller remark (TC-8 s4, TC-208 s4, TC-539 s6) |

The first reviews showed two checks that said less than their case, and both are tighter now: the graph's visible total (TC-133 s1), and the date of "Created" (TC-49 s1), where any text passed. TC-2, TC-197 and TC-541 show in place what the next step proved anyway.

The 27 remarks were compared with the tests. One is real and known (TC-212 s3, see "Left"). In the others the test or the next step does check it, or a recording cannot show it: a click beside a dialog (TC-132 s3), line breaks in a copied text (TC-149 s6), which of the projects is the target's (TC-134 s4), or that the test read a number from the page before it compared it (TC-192 s2).

161 tests only use changed code and are not recorded again. The pipeline `Platform.UI.Admin.Recordings` records them after the merge: selection `changed`, base the commit of `main` before the merge.

## Left

- **TC-212 s3**: the Reader's project on the mock has no key/value, so its export proves little there. It needs a secret in the mock's data (`northwind/portal`), which would change the mock for every other test.
- **The switch "Edit all as JSON/YAML"** is still named "Values" for a screen reader (`ValuesEditor.vue`). The page object accepts both names. This is a bug of the admin UI and needs its own issue.
- **The command palette** shows the role "ContributorWithSecrets", where Organizations shows "Contributor + secrets". The test maps the two.
