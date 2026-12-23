# Fixes of the review of Phases 4 to 6

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

Pull request #274 brings [Phases 4 to 6 of tHolistic](../2026-12-21%20tHolistic%20Phases%204%20to%206.md) and the input and output models. A second review of the whole pull request on 2026-12-23 raised ten medium findings, M1 to M10, and 66 low ones. This review covers the fixes of M1 to M7. They have no spec of their own: the finding was the plan. Each fix was then checked by somebody else than its author, who tried to break it, and what they broke was fixed too.

| Finding | Fixed |
|---|---|
| M1 | TUnit's HTML report held the results compressed, where no masking of the workflows could reach them |
| M2 | The workflow of the admin UI tests masked nothing for a deployed target |
| M3 | A check that failed while the dialog with a machine's one-time API key was open printed the key into the reports |
| M4 | No workflow ran the tests of the libraries |
| M5 | About a third of the admin UI's outputs changed between two recordings of one commit |
| M6 | The output diff said "No test's output changed." when it had compared nothing |
| M7 | The output diff passed over the recordings of merged pull requests and took an older base without a word |

M8, M9 and M10 and the low findings are not part of it, see [Not done](#not-done).

## Commits

The commits are named by subject, because their hashes change when the pull request is merged by rebase.

| Finding | Commit |
|---|---|
| M1, M2, M4 | `fix(platform): mask the results of the three automation workflows with one script (424-433)` |
| M1, M2 | `fix(platform): upload only a masked copy of the automation results (424-433)` |
| M6, M7 | `fix(testing): count what the output diff compared, and note newer sets it passed over (424-433)` |
| M7 | `fix(platform): fetch the pull requests' heads before the output diff of a recording run (424-433)` |
| M7 | `ci(platform): never ask for a credential in the CLI recordings' fetch (424-433)` |
| M3 | `fix(testing): show a test's failure without its secrets in TUnit's reports (424-433)` |
| M3 | `fix(platform): register the credentials of the one-time dialog before the first check (424-433)` |
| M3 | `fix(testing): hide a cut secret in a failure and cover registered ones in the end screenshot (424-433)` |
| M3, M4 | `ci(platform): check the one-time credentials dialog in Chromium on every pull request (424-433)` |
| M6, M7 | `fix(testing): find a merged commit whose neighbouring lines changed, and say what the output diff left out (424-433)` |
| M1, M2 | `fix(platform): mask what sform prints in color, and keep a deployed target's videos out of the artifact (424-433)` |
| M5 | `fix(platform): leave the times, dates and random ids that change in every run out of the admin suite's outputs (424-433)` |
| M3 | `fix(testing): give a retry rule the thrown exception, and hide a secret that Playwright quotes (424-433)` |
| M1, M2 | `fix(platform): count a secret's own characters in a cut part, and find a key in a large file quickly (424-433)` |
| M7 | `fix(testing): take no merge commit for a merged pull request's, and find one that renamed a file (424-433)` |
| M5 | `docs(platform): name the check of the recording profile's patterns (424-433)` |
| M7 | `fix(testing): tell two changes of a binary file apart, and find a merged commit whatever its clock (424-433)` |
| M3 | `fix(testing): keep the end screenshot when a frame does not answer, and the result when two hooks fail (424-433)` |
| M5 | `fix(platform): name a cut thumbprint by its length, and hold the recording patterns tighter (424-433)` |
| M3, M7 | `fix(testing): look for a long secret in the end screenshot without an expression, and take no empty commit for a merged one (424-433)` |

## What Was Done

### 1. M1 and M2: one script masks the results of the three workflows

- **`src/Platform/Automation.Shared/scripts/Protect-TestResults.ps1`** replaces the masking that the CLI's and the journeys' workflow each had inline, and the admin UI's did not have. A step of its own after `Run` calls it, also after a failure or a cancel. It copies the results into another folder, masked, and writes the job summary from the masked copy. Only the copy is uploaded, and only when the step succeeded.
- **What it masks**: each secret of the run (the pool's passwords, the machine, Testiny, Anthropic), in the forms a file can hold it (as it is, JSON, XML, HTML, URL, with a color or a line break inside), each part of 12 characters or more, the keys of machines that a test created, the access tokens, client secrets and certificate passwords that `sform` printed, and the names of files.
- **`mask-log.sed`** filters the same shapes out of the log of `Run`, where GitHub masks only the secrets it knows.
- **TUnit's HTML report is off** in the three workflows (`TUNIT_DISABLE_HTML_REPORTER`): its data is compressed inside the page. Only a run of the admin UI tests against the mock without Testiny keeps it, because that run has no secret.
- **Left out of the copy by name**: traces, and for a deployed target recordings and output models.

| Decision | Reason |
|---|---|
| A copy, not the results in place | GitHub ends the shell of a cancelled step, not the tests it started. They wrote into the results after the masking had passed |
| The HTML report off, not unpacked and masked | The TRX and the logs have the same content, and an unknown format of a later TUnit would pass unmasked |
| A part of a secret from 12 characters | A failed comparison of TUnit prints some 50 characters around the first difference. Shorter parts would replace ordinary words |

### 2. M3: the credentials that are shown once

The library, in `src/Libraries/Testing`:

- **`[MaskedFailures]`** on `AutomationTest` (`Runtime.TUnit`): an executor around the one a test already has. A failure whose text holds a secret of the test goes to TUnit as a masked exception of the same family, so the outcome, the retries and the blocked and skipped results stay the same. A failure without a secret stays the same object. The library's own reporting and a retry rule of the project see the original.
- **`TestScope.RedactFailure`** also hides each part of 12 characters or more of a secret that the test registered with `AddSecret`.
- **The screenshot at the end** of a test covers each element whose text holds such a secret, and an embedded document (a frame) whole.

The page objects, in `src/Platform/UI.Admin.Automation`:

- **`OneTimeSecretDialog.WaitForAsync`** is the only way to get the dialog. It waits without a snapshot of the page, registers what the dialog shows as secrets of the test, and refuses a dialog that shows none. `MachineCreateDialog`, `IssueCertificateDialog` and the reset of a machine return it, and the journey no longer registers the key itself.
- **`App.WaitForCopiedTextAsync`** masks the text of the clipboard in its failure.
- **`OneTimeSecretDialogTests`**, the category `ChromiumChecks`: the page objects against a stand-in page in a headless Chromium, without a target.

### 3. M4: a job for the tests of the libraries

`Platform.UI.Admin.AutomationTests-checks.yml` has three jobs now: every project in the `test/` and `testint/` folders of the UI.Automation libraries and of `Automation.Shared`, compared with `42.mono.slnx`, so a new project cannot be forgotten; the masking (the Pester tests, PSScriptAnalyzer, `actionlint`); and the checks and the narration of the admin UI tests, with `ChromiumChecks`. It also runs on a change of the root build files and of the three automation workflows.

### 4. M5: two recordings of one commit have the same outputs

`testsettings.recording.json` had patterns for generated keys, the timer of a toast and dates as `2026-12-23` only. New ones, each as narrow as it can be:

- **Dates and times**: the other four date formats, with the format in the name (`<date dd.mm.yyyy>`), the time beside a date, the browser's zone (GMT+1 and GMT+2; any other zone, or none, shows) and the time in the name of an exported archive.
- **Times ago at an edge**: `1 minute ago` to `9 minutes ago`, `23 hours ago`, `in 5 days` and `in 6 days` become the text they have most often. Every other one shows.
- **Random ids of what a test makes**: machines and their objects, deletions, certificate thumbprints, correlation ids, and the names and versions of keys. The ids of the mock's own data are excluded, so they stay.
- **`RecordingPatternsTests`** (category `Checks`) holds the patterns: two runs' lines read the same, a real change beside each value still shows, what is the same in every run stays, and a pattern without a line of its own fails.
- **`RecordingProfile`** loads the committed profile for this test and for `OutputDiffUpdateTests`.
- The one-time credentials have no pattern: they are `***` since M3.

Two full recording runs of the desktop layout at one commit, compared with the suite's own `OutputDiffUpdate`:

| State | Outputs that differ |
|---|---|
| Before | 90 of 245 |
| The new patterns, without the fix of M3 | 10 of 246: 6 by a one-time credential, 4 by timing |
| The new patterns, the page's clock 195 days and 5 hours later | 13 of 243, none by a date, a time or a zone |
| Everything merged, on `f2aaf855d` | 7 of 246, all by timing |

What still differs is timing: a toast that is there at the end of a step in one run and gone in the next, a page that is still loading, a dialog that is still closing. That is another finding of the review (L24) and is not fixed here; `automation-tests.md` names the share. No made-up credential was in any of the 3,178 text files of a run.

### 5. M6: the output diff says what it compared

- **`output-diff.md` begins with a line of counts**: how many outputs were compared, are new, were not compared, and belong to tests that did not pass. "No test's output changed." is there only when every output was compared and is the same.
- It lists the outputs that were not compared with the reason, the bases with a note, and the new outputs whose case has recordings of which none is a base.
- **`output-diff.json`** has a new member, `leftOut`, the count of the outputs of tests that did not pass.
- **`Record-Tests.ps1`** says `The outputs were not compared: <reason>` in its report when the comparison failed, and lists an output that has no row in its table.

### 6. M7: the recordings of merged pull requests are bases

- **The commits are fetched.** A pull request is merged by rebase, and its branch is deleted, so git did not know the commit that a recording names. `Record-Tests.ps1` and the CLI's workflow fetch `refs/pull/*/head` into `refs/output-diff/pull/` before the comparison. A failure of the fetch is a warning. `automation-tests.md` has the command that removes these refs from a clone.
- **A third step of `GitCommitAncestry`.** `git cherry` compares the lines around a change too, so about one merged pull request in twenty looked like another branch's. A commit of the history with the same author, date and subject that changes the same lines is now its copy. The five commits of `main` that `git cherry` missed are found, each in about 0.3 seconds, and the head of this branch is still not a commit of `main`.
- **A note, not silence.** When the base is a known ancestor and a newer set of unknown history was passed over, the base has a note that names it.

## Checks

| Run | Result |
|---|---|
| `UI.Automation.Runtime/test` | 841 passed |
| `UI.Automation.Runtime.TUnit/test`, `testint` | 92 and 16 passed |
| Admin suite, `Checks`, `Narration` and `ChromiumChecks` | 128 passed |
| `Automation.Shared/test` | 70 passed |
| CLI suite, self tests and coverage | 143 passed |
| Journey suite, `Checks` | 53 passed |
| Pester tests of the masking | Windows 106 passed and 1 skipped (links), the Linux image 107 passed |
| Admin suite, desktop, against the mock build, twice | 374 passed, 4 skipped, 0 failed, each time |
| The pull request's checks in CI | All passed |

The two tests that M3 changed (TC-135 and TC-183) were recorded and published on the final code. Run against the code before the fixes, 16 of the Pester tests fail, and so do the tests of the retry, of the ancestry and of the quoted forms of a secret; the tests that read the workflows notice each line taken out of them. Of 14 edits that make a recording pattern wider or narrower, `RecordingPatternsTests` notices each.

## What the independent checks found

Agents that had not written the fixes tried to break them, in four rounds. No round broke a fix as a whole; each found gaps beside it. What they proved and what became of it:

| Found | What was done |
|---|---|
| A cancelled job's tests wrote into the results after they were masked | The workflows upload a masked copy |
| A credential in color, split over two lines, escaped by JSON inside JSON, or in the name of a file stayed | Masked, with a test for each |
| A video of a deployed target can show a page with a secret | Left out of the artifact |
| A retry rule of the project read the masked exception, so a result was lost or reported twice; the same when a hook of the class failed as well | The rule and the adapter read the same original |
| A password with a quote or a backslash stayed readable in a snapshot, where Playwright escapes it | Those forms are known |
| The search for a secret inside embedded frames cost the picture when a frame did not answer | A frame is covered whole |
| `git cherry` answers for the commits inside a merge commit, so a merge looked merged, and so did an empty commit; a renamed file, a wrong clock, an amended picture or a byte that is no UTF-8 misled the comparison of the lines | Each has a test with a real repository |
| One regular expression of all the secrets, written in the third round, overflowed the stack of .NET with a secret of 5,000 characters and ended the process | Plain texts again; a PEM key of 52,000 characters and a token of 60,000 are covered in Chromium |
| Two patterns matched nothing, and the check did not notice a pattern that had become too wide | Removed, and lines added that notice it |

## Not done

- **M8, M9 and M10**, and the low findings except L1 to L4, which the masking closes. M8 is a run of the CLI suite against an API, M9 the owner's steps after the merge, M10 the retry of a shared fixture's set-up.
- **No run of the three test workflows on GitHub.** They run by hand, with the environments' secrets. The script ran on Windows and in the Linux image, and tests read the workflows' files.
- **Limits of the masking**, which its script and README name: a secret that is escaped twice and also cut, and a created key of which every file has only a part. The library hides the second case before it reaches a file.
- **A machine whose id a test never read** is not deleted by the clean-up after a failure in the dialog.
- **The timing of a snapshot (L24).** About one output in 35 changes between two runs of one commit.
- **The bases of the output diff.** The output models come with this pull request, so nearly every case still has no base. The three sets of 2026-12-22 (TC-18, TC-74 and TC-164) were written with fewer patterns, so their next recordings differ once. A full refresh from `main` (`Platform.UI.Admin.Recordings`, `selection` `all`) after the merge makes the bases.
- **A failing `[AfterEvery(Test)]` hook** next to a failing `CleanUpAsync` can still lose a result or report it twice. No suite has such a hook.
- **An amended commit that adds the same line in another place of a file** counts as the merged one: the third step compares the lines, not their places.
- **Seen in the admin UI and not changed**: the dialog that deletes a machine shows "Delete undefined?" while it closes.
