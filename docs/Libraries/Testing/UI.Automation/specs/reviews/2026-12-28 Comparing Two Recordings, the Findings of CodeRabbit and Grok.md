# Comparing two recordings: the findings of CodeRabbit and Grok

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

CodeRabbit and Grok reviewed pull request #291, which implements the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md). Each finding was checked against the code. The valid ones are fixed, each fix of the code with a test or a shared vector. The others are listed with the reason. The findings of the earlier reviews are in [the review and its fixes](2026-12-27%20Comparing%20Two%20Recordings,%20the%20Review%20and%20Its%20Fixes.md).

## What Was Done

### 1. The comparison (the page and .NET)

| Finding | Now |
|---|---|
| A generated name with a word (`<name>-created`) could give two older names one newer name (CodeRabbit and Grok) | The names stay one to one: the older name that had the newer one takes the one that is left. Where that one is the name of a placeholder or was already given, both stay as the lines voted. |
| Texts that hold numbered names were the same when only the numbers differed (Grok) | The numbers of the names are compared. |
| A placeholder counted as known although its value is a name of the target in the other recording (Grok) | The target's names of both recordings are left out. |
| A list of one value and the value alone were not told when the raw texts differed for another reason, such as the address | They are told. |
| .NET and the page treated the Greek sigma at the end of a word differently, which the review of phase 5 named as known | Both small sigmas are one letter in both. |
| Steps borrowed from the other recording could run back in time next to a moved event | A moved event places no step. |
| Two placeholders with one value could take each other's partner | The same name is paired first. |

### 2. The loading

| Finding | Now |
|---|---|
| Two runs whose timelines tell no test counted as one case | Missing ids match nothing. |
| The variant came from the name of the set only | It comes from the models when they tell it. |
| Dropped files were ordered by their names | They are ordered by the time at which their tests started. |
| Reading a dropped folder had no bound | It stops after 5,000 files. |
| The helper listed sets without any file that the page knows | A set needs one. |
| A search or a case of its list did not end a link that was still looked up | It does, so the link opens nothing over the choice. |
| A placeholder without a value in `input.json` ended in a null reference (.NET) | `input.json holds a placeholder without a value.` |
| A commit in capitals was another commit (Grok) | The case of its letters does not count. |

`recording.key` and `recording.name`, which CodeRabbit found wrong for sets in folders, were read by nothing and are gone.

### 3. The videos and the pictures

| Finding | Now |
|---|---|
| Recurring pictures were compared again each time | Equal pictures share one group. A step of 60 s in which two pictures alternate took 2.5 s and takes 75 ms, one of 150 s took 18.7 s and takes 156 ms. The page did not answer in that time. |
| A block group of WebM was read in one order only (CodeRabbit and Grok) | Its parts are read in either order, a block without its head is an error, and a length in an unknown form counts as missing. |
| A decoder that failed while the page waited for it left the wait open (Grok) | Its error ends the wait, and the page goes on by seeking. |
| A video whose header tells no length could not be sought through | The length that was read from its frames is used. |
| A video went back to a step that moved only after a while | It goes there at once. |
| The clock needed the times of the newer recording | It works when only the older one has them. |
| Another file of the same name and size kept the readings of the first | The readings belong to the file itself. |

### 4. The documentation

- The guide and the readme said that the panel lists only complete sets. It lists all, with what a set does not have.
- The command of the conformance suite runs in a subshell, so the next command starts in the right folder.

### 5. What was already fixed

The argument of the Pester tests' reader on Linux, which both reviews name, was fixed in `8b817ce65` before.

### 6. What was not changed

| Finding | Why |
|---|---|
| CodeRabbit: lists that a page cut (`AreCutLists`) should count as cut only when the recorder cut something | The rule is about lists that the *product* cuts at its page size. Without it, one of the 895 real pairs (case 177, step 5) says "Changed" for other generated names. The lines are shown either way. |
| Grok, important 5: an error while the pictures are read is not handled | `pictures.read` handles its errors and tells them, and so does the loading of the videos. |
| Grok, important 4, in part: `seeked` does not fire for a seek that does not move | By the HTML standard it always fires. The rest of the finding was valid. |
| Grok, nit 2: the link of a new case names no older recording, and a changed case without `changes` says "0 changes" | The page then chooses the older recording, which is tested. The diff writes `changes` for every changed case. |
| Grok, nit 4: sets are filtered by the day of their name | The times of the timelines decide what is older, and the day comes from the same run. |
| Grok, nit 5: the canvas keeps the size of the first frame | A recording has one size from its first frame to its last. |
| Grok, nit 6: the `visibilitychange` listener is never removed | The page has one player for as long as it is open, as the finding says itself. |
| Grok, nit 7: a link has seven characters of the commit | So have the names of the sets, by which the link finds them. |

### 7. Checked with

- Node's test runner: 349 tests. The browser suite: 87 tests. The Runtime tests: 1,029. The new tests fail with the code before the fixes.
- 895 pairs of real recordings, before and after: no result changed, and no recording differs from itself.
- 4,000 new generated pairs, a second generator for the edges, and 1,872 real pairs through both implementations: they agree, except for the pair in which one side has neither a timeline nor observed steps, as before.
- The checks of the admin UI's tests (`Checks`, `Narration`) and the coverage checks of the CLI's.
- Not checked: Firefox and Safari, and a real publishing by `Record-Tests.ps1`.

### 8. CodeRabbit's second review

CodeRabbit reviewed the commit `cd5467adc` again and found 14 things, one major and 13 minor. 13 are valid and fixed, one of them in another way than it proposed.

| Finding | Now |
|---|---|
| Two generated names that change places inside one line counted as another order (the major one; the page and .NET) | Only whole lines may stand in another order. Two names that change places inside one line count, with the reason `name`. |
| A list and a text that reads like it were the same: `[1]` and `"[1]"` (the page and .NET) | Where a text reads like another kind of value, all texts of that place are quoted. |
| Two steps without a number could get one key, when the title of one looks like the second one of another title (the page and .NET) | The key begins with the occurrence, so no title can look like it. |
| An input without the facts of its run, or a declared model without its value, ended in an error | It is compared like the others. |
| Steps that start at the same time could change their order, so the wrong one was the last | They stand in the order in which the test ran them. |
| The input model was not read when the output model was there but could not be read | It is read then, and tells the variant. |
| A viewer who moved a paused video while the other one played did not take the steps along | The steps follow the video that was used last, also then. |
| The size of the kept readings left out the times | It counts them. |
| A step or an event without its data in `timeline.json` ended the reading of the recording | It is a problem of that file, which the page names, and the chapters stand in for it. A step without data in `output.json` is left out. |
| A WebM that was cut in the head of a group or of a cluster counted as whole | It counts as cut, also when it ends before the first frame of a cluster. |
| The brightness of a decoded picture and of one drawn on a canvas were computed with different weights | Both use those of BT.709. See below. |
| The readme said that dropped files are ordered by their times, which held only for the comparison and not for the two that are chosen in the list | The page now chooses the two newest of a case by their times, and the readme says so. |
| The readme did not say which sets the page never chooses by itself | It says so. |

**The brightness.** CodeRabbit proposed to take the fast way, the plane of the decoder, only for pictures of BT.601. Chromium reports BT.709 for every picture that was measured: a real recording, and generated ones in VP8, VP9 and AV1. All recordings would then go the slow way over a canvas. The weights of the canvas changed instead, and the fast way is taken only for BT.709. For strong colours the two ways differed by up to 49 of 255, and now by up to 17, less than the 24 from which a cell counts as different.

**Not changed:** the variant of a published set whose name does not tell it. `RecordingSetName` always writes the variant into the name. None of 792 real sets has a variant only in its models.

Checked with 360 tests of Node's runner, 90 browser tests, 1,033 Runtime tests and the 43 `Checks` of the admin UI's tests. The new tests of the page fail with its code before these fixes. The size of the readings has no test of its own. No result of the 895 real pairs changed, and the page and .NET agree on 4,000 new generated pairs, on the pairs for the edges and on 1,872 real ones, with the same exception as before.

### 9. The four cases that were left

A check of the answers to CodeRabbit against the code found four cases that the fixes of section 8 did not reach. Its sentences "Two names that change places inside one line count" and "The page now chooses the two newest of a case by their times" said more than the code did. Both hold now.

| Case | Now |
|---|---|
| Two generated names that change places inside the last line of a sorted list counted as another order, because the line then stands behind the last one of the other side, like one that a cut list ends with (the page and .NET) | A line at the end of a cut list has a generated name that is on no line of the other side. Without one its names only changed places, which counts, with the reason `name`. |
| Of dropped sets, one without a timeline that can be read was the oldest, also when the day in its name was the newest | It counts from the start of the day in its name. A set of the same day with a time is newer. |
| Of dropped folders of runs, whose names tell no case, the page chose the first two of the list | Where a name tells no case, the timelines tell it. The page chooses the two newest of the first case that has more than one recording, also of published sets and a run together. Without such a case it still chooses the first two. |
| A WebM that ends inside the four bytes of a cluster's id counted as whole | It counts as cut. |

`newestFirst` of `compare-load.js` became `pairToOffer`. While all names tell a case, it reads only the timelines of the case that it chooses. A test can be of more than one case, and the two that it chooses are then of one case with each other. A timeline whose `cases` are no list no longer ends the choice, and a later choice of the viewer ends the reading.

A line of a cut list whose names are all on other lines of the other side now counts too, although the list may only have been cut at another place. The page and .NET cannot tell the two apart, and a change that is shown is better than one that is hidden.

**A fifth one, found by a test that failed now and then:** where the page reads the pictures by seeking (a browser without WebCodecs, or a decoder that fails), a picture could be the one before, or a black one, so a difference was missed. On a busy computer that happened in 4 of 24 readings. The browser tells that a video has gone to a time before it shows the picture there. The page now waits until the picture is shown (`requestVideoFrameCallback`), also for the stills in full size. Of 60 readings none was wrong then.

Checked with 370 tests of Node's runner, 92 browser tests, 1,035 Runtime tests and the 43 `Checks` of the admin UI's tests, on the branch after its rebase on `main`. The tests of the five cases fail with the code before these fixes. No result of the 895 real pairs changed. The page and .NET agree on 24,346 generated pairs of sorted and cut lists, on 6,500 other generated ones and on 1,872 real ones, with the same exception as before.
