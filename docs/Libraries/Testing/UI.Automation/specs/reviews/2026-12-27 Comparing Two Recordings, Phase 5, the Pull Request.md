# Comparing two recordings, phase 5: the pull request

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

This review covers sections 5 and 6 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md): the output report of `Record-Tests.ps1` compares by the same rules as the recording player, and its table links each published recording to its comparison. A changed output of a pull request is now told once, at the step where it begins, and one click opens the two recordings at it.

## What Was Done

### 1. The output report

`Runtime/src/Models/Diff/` was written anew in .NET. `OutputModelDiff.Compare` takes a `ComparedRecording` per side, and `ComparisonConformanceTests` runs the shared vectors of the texts, the steps and the outputs, and the output part of `comparisons.json`. `LineDiff` is gone. Differences from the spec:

- **More types.** Besides those the spec names there are `GeneratedNames`, `Observations`, `LineReader`, `LineBlocks`, `OutputRows` and the small records they pass on. Each has the part of the page's module of the same task, in the same order of its loops, because a vector pins which of two equally good pairings is taken.
- **Steps are never borrowed.** The player gives a recording without steps those of the other one, by its events. The report pairs such steps by their numbers and says so in a note.
- **Lines, not hunks.** A change has the lines that went (`Removed`) and came (`Added`), and up to 3 lines around them. The `@@` headers of the old diff blocks are gone.
- **What a recording cut** is named by the observation (`OutputDiff.Cuts`), not compared by its number of lines, which changed with every change before the cut.
- **What does not count** is one line below the changes: `Not counted: 2 in toasts, 1 only in another order.`
- **Names by their case.** The model files are now read with case-sensitive names, so `id` and `ID` of one answer, or a run for `rst.a` and one for `rst.A`, stay two.
- **One broken file** no longer ends the report. A name that an object has twice, or half of a surrogate pair, makes its test `not compared` with the reason.

`TimelineFile` reads a `timeline.json` tolerantly. The report also reads the timeline and the input model next to each output model; one that cannot be read is a note, and the outputs are compared without it. In `output-diff.json` each test has `older` and `newer`. `newer` is the name that the head's set gets when it is published, also in a preview; `older` is null when the base is a folder (`OUTPUT_DIFF_BASE`).

### 2. The link in the table

`RecordingLinks.psm1` makes the cell of the Output column, `[2 changes](https://42for.net/tools/recording-player/#2SP/TC-166/compare/20261226-6de347e/20261224-3e91e25)`. Differences from the spec:

- The project's key is read from the case links in the `timeline.json` files of the run, where the recording mode has already resolved it. Without one, the id of `Reporting:Testiny:ProjectId` is used, which `recording-needs.json` now has as `project`.
- A case system other than Testiny gets the project `~`, a recording store.
- A published recording whose output was not compared is linked too, without the two sets: the player then chooses them.

The Pester tests write links and let the player's own `recording-link.js` read them. They run in the job of `Platform.UI.Admin.AutomationTests-checks`, which now also starts when that module or the rules change.

### 3. Tests and evidence

- **The two implementations agree.** A program of the library and one of the page compared the same pairs: 12,000 generated ones, 2,900 with commands, sorted names and long lists, and 1,872 pairs of real recordings. They differ in one case only: when one side has neither a timeline nor any output, the player shows the preparation as a row and the report does not.
- The cases 105, 177 and 193, of which the old report showed 98, 630 and 158 changed lines, have no change that counts: only their placeholders and generated names had changed. In case 177 four lists in another order are named as not counted.
- The cases whose pages did change between the two recordings have five (166), four (141) and three (188) changes, each told once.
- Characters where .NET and JavaScript differ (the white space, letters outside the basic plane, the capital I with a dot) are handled and tested. Two are not: the lower case of a capital sigma at the end of a word, and of the Kelvin sign.

### 4. Documents

The library's reference (["Comparing two recordings"](../../readme.md#comparing-two-recordings) and ["The output diff"](../../readme.md#the-output-diff)), the guide's chapters 9, 14 and 16, `tholistic-languages.md`, `automation-tests.md` of the admin suite, `docs/github/workflows.md` and `CLAUDE.md`.

### 5. Limits

- The report compares the output models. A changed check, another expected result or another picture is only seen in the player.
- A link opens the comparison through the local helper (`npm run player` in `docs/42for.net`). The public page cannot read Testiny, says so, and names the command.
- The script was not run against Testiny for this change: publishing would have written to real cases. The table, the report and the links were run on recordings that are there already.
