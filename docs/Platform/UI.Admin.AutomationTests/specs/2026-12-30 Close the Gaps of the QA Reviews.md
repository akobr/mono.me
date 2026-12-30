# Close the Gaps of the QA Reviews

Linear: [424-575](https://linear.app/424fun/issue/424-575/close-the-gaps-that-the-qa-reviews-found-in-the-admin-ui-automation).

## Problem

The full recording run of pull request #301 gave every recorded case of the admin UI a QA review: Claude reads the case and the timeline of the recording, and says per step which promises of the case no verification backs. The remarks of that run and of the 27 tests recorded after it name 307 steps. The issue sorts them:

| Group | Steps | What is wrong |
|---|---|---|
| Real gaps | 43 (1 high, 10 medium, 32 low) | the test does not check what the case promises |
| Checked, not shown | 207 | the test checks it, but the recording has no verification for it, or a wrong one |
| Case text | 7 | the case promises what the test must not or cannot check on this target |
| Wrong remarks | 50 | nothing to do |

Two things follow from this. A regression in one of the 43 steps passes unnoticed. And 207 false remarks hide the real ones, so nobody can use the reviews as a gate.

## Current State

### How a check becomes a verification

- `TraceReader` reads the trace of a recorded test, `CallText.Describe` (`src/Libraries/Testing/UI.Automation.Runtime/src/Recording/CallText.cs`) words each call, and `TimelineBuilder` puts them into the steps. Only `Frame.expect`, Playwright's assertions, becomes a verification.
- `Page.WaitForFunctionAsync`, `EvaluateAsync`, a plain `Assert.That` and a thrown exception leave nothing in the timeline. The CLI suite has `Verify("sentence", check)` for this (`src/Platform/Cli.AutomationTests/src/CliTest.cs`), which writes to the terminal recording; a browser recording has no counterpart.
- `Because("…")` gives a sentence to the **next** verification. It is no verification itself.

### What the captions get wrong

- `CallText.Phrase` words `to.be.checked` without its expected value. A probe of Playwright 1.63.0 shows what the trace holds for `ToBeCheckedAsync(new() { Checked = false })`: `"expression":"to.be.checked","expectedValue":{"value":{"o":[{"k":"checked","v":{"b":false}}],"id":1},…},"isNot":false`. The caption says "is checked", the opposite of the check (`SettingsMachineAuthenticationTests.cs:124`, TC-157).
- The same probe shows two expressions that have no words at all: `to.be.readonly` (`Editable = false`) and `to.be.detached` (`Attached = false`).
- `CallText.Address` cuts the query and the fragment of an opened address without saying so, because a query can hold a sign-in code. A reader takes the caption for the whole address (TC-11 step 3).

### The shared checks that a recording does not show

| Helper | Steps | What it does today |
|---|---|---|
| `App.ExpectQueryAsync` | 119 | a wait in the page on `URLSearchParams` |
| Checks of downloaded files (`KeyValueExportFiles`, `Assert.That` on `DownloadedFile`) | 16 | plain exceptions |
| Checks of recorded requests (`WaitForRequestAsync`, `RecordedRequestsAsync`) | 10 | a wait in the page, `Assert.That` |
| `PlatformTest.WaitForCopiedTextAsync` | 11 | a wait in the page |
| `App.ExpectTypeColorAsync`, `App.ExpectStoredSettingAsync` | 11 | a wait in the page |
| `CodeEditor.ExpectTextAsync` | 10 | a wait in the page |
| Save helpers that accept success or failure, then throw (`FeatureLimits.ExpectDoneAsync` and others) | 9 | the assertion names both outcomes, so it proves neither |
| `DateFormatSelect.ExpectFormatAsync` | 4 | an assertion of the pattern, a plain comparison of the date |

### The absence of a toast

`Expect(App.ShownToasts).ToHaveCountAsync(0)` retries for the whole expect timeout (10 s; 15 s while recording). A toast closes by itself after 5 s, so a wrong toast shows, closes, and the check passes. 19 steps check the absence this way.

## Proposed Changes

### 1. Library: captions that say what was checked

`CallText.cs`:

- `to.be.checked` reads `expectedValue`: `checked: false` swaps the two phrases, `indeterminate: true` reads "is indeterminate" / "is not indeterminate". No value or `checked: true` stays "is checked".
- New phrases: `to.be.readonly` ("is read-only" / "is not read-only") and `to.be.detached` ("is not in the page" / "is in the page").
- `goto`: an address whose query was cut reads `open acme/billing/default/annotations (its query is left out)`. The fragment alone is cut without a word, and `Value` stays the path.

Unit tests in `CallTextTests` with the shapes of the probe.

### 2. Library: `Verify` in a browser recording

A check that is no assertion of Playwright becomes a verification with a sentence of the test.

- **`TestScope.VerifyAsync(string sentence, Func<Task> check)`** (`UI.Automation.Runtime`): runs the check.
  - With a trace it opens the tracing group `Verify: <sentence>` before the check and closes it after it. The sentence goes through `Redact` before it is written, so a secret never reaches the trace through it.
  - When the check throws, the group gets a nested group `Failed: <first line of the message>` (`RedactFailure`), and the exception goes on as it was. A trace that cannot take the group any more (the page closed) must not replace the check's exception.
  - In a scope with a terminal recording it calls `Terminal.Verification`, as the CLI's `Verify` does.
  - Without either it only runs the check.
- **`TimelineBuilder`**: a `Verify: ` group is a verification: name `verify`, the sentence as its text, from the group's start to its end, failed when it has a `Failed: ` child or never ended, with that message as its error. It is not a step group, so the steps keep their order. A `Because` before it goes to it like to any verification. The assertions inside a `Verify` stay verifications of their own.
- **`AutomationTest.Verify(string sentence, Func<Task> check)`** and **`UiTest.Verify(string sentence, Action check)`** (`UI.Automation.Runtime.TUnit`). `CliTest` drops its own asynchronous overload, which the base class now has, and keeps its synchronous one, which many tests call without `await`.

The sentence says what holds ("the file is named \"acme.env\""), as in the CLI suite.

### 3. `App`: what the page objects report

- **`App.Of(TestScope scope, IPage page, PlatformTarget target)`** creates the app of a test: the mock scenario, the two timeouts, whether the target is the mock (`App.IsMock`), `scope.AddSecret`, and `scope.VerifyAsync`. `PlatformTest.App`, `PlatformTest.OpenSecondPageAsync` and `JourneyTest.App` use it instead of three copies of the same constructor call. The constructor stays for the tests that open another scenario, and for the checks.
- **`App.VerifyAsync(sentence, check)`** hands a page object's check to the scope, or only runs it when the app has none.
- **`ExpectQueryAsync(name, value)`** keeps its wait and its error, and ends with `Expect(Page).ToHaveURLAsync`: for a value with the parameter as the URL writes it (`/[?&]q=key:rst\.spike(&|#|$)/`, taken from the URL whose decoded value the wait has just confirmed), for an absent one with `Not` and `/[?&]q=/`. This closes the 119 query steps.
- **`ExpectNoToastAsync()`** is the check that no toast is on screen: `Expect(ShownToasts).ToHaveCountAsync(0)` with a timeout of 1 s, which only lets a closing toast leave, and then a watch of the toaster for 1 s, so a toast that comes a little after the step's result fails too, with its text. Call it right after the step's own result shows.
- **`ExpectToastsGoneAsync()`** waits for the toasts of an earlier step to close (longer than a deletion's 10 s). A step that expects no toast after an action whose earlier toast may still show calls this first.
- **`ExpectTypeColorAsync`** becomes `Expect(html).ToHaveCSSAsync("--st-<code>", color)`; **`ExpectStoredSettingAsync`** runs its wait in `VerifyAsync`.

### 4. `PlatformTest`: files, requests and copied text

- `WaitForCopiedTextAsync` and `WaitForRequestAsync` run in `Verify`. The sentence of a copied text holds the text; a credential is `***` in it, because the page objects register it as a secret.
- New helpers for downloads: `ExpectFileNameAsync(file, name)` and `ExpectFileNotEmptyAsync(file)`. The other checks of a file's content and of `RecordedRequestsAsync` get a `Verify` with a sentence where the test makes them.

### 5. Page objects: a save that proves its success

- A helper that waits for "success or failure" ends with an `Expect` on the success: `FeatureLimits.ExpectDoneAsync`, `ConfigurationDetail.SaveAsync`, `ModelingTemplatePage.SaveAsync`, `BulkCreateDialog`, `MachineCreateDialog` and the others of this kind.
- `ConfigurationDetail.SaveAsync` accepts the toast without a version ("Configuration saved", a save that did not answer in time) only on a deployed target (`App.IsMock`). On the mock it expects exactly "Configuration saved (v<n>)".
- `CodeEditor.ExpectTextAsync` runs in `App.VerifyAsync`: the editor renders only the lines in view, so an assertion of its content could not see a long document.
- `DateFormatSelect.ExpectFormatAsync` expects the whole text ("2026-12-30 (yyyy-mm-dd)") in one assertion, and repeats it for the next day only when midnight passed meanwhile. `IsoDateTime` requires UTC or GMT with an offset as the zone.
- `GraphLegend.ExpectCountsAsync` also expects exactly seven chips and the name of each type.
- `ConfigurationEffective.ExpectLineMarkerAsync` (TC-192) runs in `App.VerifyAsync`.

### 6. The real gaps

The high and medium ones, and what closes each:

| Step | Change |
|---|---|
| TC-107 s3 (high) | on a deployed target the test expects the AuthKit authorization request to have the model's `invitation_token`; the mock ignores the token, so a unit test of the admin UI checks that `accept.vue` passes it to the sign-in |
| TC-77 s3 | the toast "1 invitation sent" and the closed dialog |
| TC-77 s6 | the invitation's id from the resend request, and the whole copied link |
| TC-182 s2 | the policy saves another lifetime than the default (from the JSON model, with a rule that refuses 365), and New machine shows it |
| TC-216 s2 | the Setup dialog's token endpoint against the class's `TokenEndpoint` pattern |
| TC-221 s1 | on the mock, the description of the binding error names the refused binding |
| TC-62 s3 | the number of dimmed nodes, which the graph now has as `data-dimmed` (change 8) |
| TC-133 s1 | the summary with the view's total |
| TC-194 s2 | a disposable project, so the toast says exactly "1 secret(s) left out"; the test then acts as an Owner, and its row and the mode counts of `test-cases.md` change |
| TC-72 s4 | the role that Organizations shows in step 1, and exactly that one in step 4 |
| TC-170 s4 | the secret's row at once; the test no longer accepts the fixed bug |

The low ones:

| Area | Steps |
|---|---|
| Access | TC-515 s1: the page's heading behind the agreements dialog. TC-518 s2: the Close button of the switch-to-business dialog |
| Annotations | TC-111 s1: the refused term's chip and the warning in its row. TC-200 s4: the earlier toast is gone, then no toast |
| Configurations | TC-3 s4, TC-109 s3, TC-150 s3, TC-187 s1 and s2, TC-221 s3, TC-231 s3 and Modeling's TC-208 s4: change 5. TC-187 s5: no dialog about unsaved changes after a delete. TC-228 s1: the total of "of N" against the number shown without a filter |
| Graph | TC-16 s3, TC-62 s2, TC-130 s5: the legend with names (TC-62 with every type shown). TC-16 s4, TC-56 s3 and s4: the announcement with the type's label. TC-62 s1: the total in the focus summary |
| Key-Values | TC-194 s6: an expected `null` fails when the key exists. TC-90 s4: the word "warning" leaves the case |
| Navigation | TC-75 s4: no write request after Cancel of the empty dialog |
| Projects | TC-8 s4: the card of the organization. TC-23 s6, TC-26 s6: no toast at all. TC-511 s2: the heading of the exhibition's offer. TC-539 s6: the name of the deleted view in its row |
| Settings | TC-78 s1: `IsoDateTime`. TC-179 s2 and s6: the alert of the card has the refusal's text. TC-211 s6: the toast of step 5 is gone, then no toast after each change |

The 19 steps without a toast use `ExpectNoToastAsync`: TC-2 s4, 176 s3, 198 s2, 169 s2, 91 s4 and s6, 194 s4, 101 s2, 36 s5, 65 s2, 78 s3, 158 s2, 166 s3, 170 s3, 179 s2 and s6, 186 s2, 188 s3, 197 s4.

A low gap that turns out not to be closable stays, with its reason in the review document.

### 7. The checks that only the recording misses

Besides the shared helpers: the files (TC-182 s4, 184 s5, 91 s5 and s6, 194 s3 to s5, 195 s2, s4 and s5, 151 s2 and s3, 153 s1, s2 and s4, 32 s5), the requests (TC-79 s5, 516 s2 and s3, 517 s3, 67 s3, 73 s2, 89 s3, 126 s3 and s4, 535 s4), and the 17 single checks:

| Area | Steps |
|---|---|
| Access | TC-132 s2: the picked credential kind. TC-135 s2, TC-183 s6: the new API key differs from the old one (the sentence never holds a key) |
| Annotations | TC-146 s1: the mock's answer. TC-207 s2: the number of rows |
| Configurations | TC-63 s8: the dialog stays open after Escape. TC-192 s2: the gutter markers |
| Modeling | TC-149 s2: the other writer's answer. TC-155 s4: the link of the document. TC-173 s2: the toast's action |
| Monitoring | TC-7 s2: the end date. TC-10 s4: the chart's days |
| Projects | TC-36 s6: the list of views. TC-535 s2 and s5: the last section, the toast's Undo. TC-540 s1: the catalog's error |
| Settings | TC-188 s2: the other writer's answer |

### 8. Admin UI

- `GraphCanvas.vue` puts `data-dimmed="<n>"` on its root: the size of the very set that both renderers draw faint. The summary, the accessible name and the pictures stay as they are.
- Unit tests: `accept.vue` passes `invitation_token` to `session.signIn` and leaves it out without one; `data-dimmed` follows the filter and is `0` in focus mode.

### 9. The cases in Testiny (project `2SP`)

| Case | Change |
|---|---|
| TC-40 s6 | the case keeps the Administrator and refers to TC-43 for the Contributor |
| TC-111 s6 | the example reads `key:exe.*.payments.*` again (the asterisks were lost) |
| TC-125 s2, TC-150 s2 | the toast on the other writer's page exists only on a deployed target: a note, not an expected result |
| TC-141 s6, TC-196 s1, TC-228 s4 | the expected result keeps the desktop; the phone and the breakpoints move to a note |
| TC-187 s5 | without the note about the unsaved-changes dialog |
| TC-90 s4 | without the word "warning" |
| TC-170 s4 | without the known bug |
| TC-194 | the precondition and s2, when the disposable project changes them |

Every edit reads and writes the format `xml` and passes the case's `_etag`. Then `CaseStepsSnapshotUpdate` reads `Narration/case-steps.json` again, and the narration follows the changed texts.

### 10. Tests of the changes

- Library: `CallTextTests`, `TimelineBuilderTests` (a passed and a failed `Verify`, its order with `Because`, no step group), `TestScopeRecordingTests` (the groups, the redaction, the exception that goes on), `Runtime.TUnit` tests of the two `Verify` overloads where they fit.
- `ChromiumChecks` of the admin suite, against a stand-in page: `ExpectNoToastAsync` fails for a toast on screen, for one that comes 300 ms later, and passes without one; `ExpectQueryAsync` passes and fails for encoded, plain and absent values; `FeatureLimitsTests` stays green.
- `KeyValueExportFiles.ExpectFlatValue` with an expected `null`.
- New model rules get their rows in `ModelValueTests`.
- The whole suite on the mock e2e build, desktop and phone, and the checks of the CLI suite and the journeys.

### 11. Documentation

`docs/Platform/UI.Admin.AutomationTests/automation-tests.md` (the helpers, narration, `Verify`), `docs/Libraries/Testing/UI.Automation/readme.md` and the guide's chapters that quote the changed code (03, 09), the catalogue `test-cases.md`.

### 12. Delivery

Commits by phase: the plan, the library, the shared helpers, the areas, the admin UI, the snapshot and documents, the review. After the push `Record-Tests.ps1 -DirectOnly` records the tests that changed themselves and publishes them with their QA reviews; the pipeline records the tests that only use changed helpers after the merge. The pull request gets the script's table, and the gaps of this issue must be gone from it.
