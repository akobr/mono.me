# Comparing two recordings: the review and its fixes

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

Two reviews, one after phase 4 and one after phase 5, and what was done about them (sections 1 to 6 and section 7). After phase 4 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md) five reviewers read the comparison, each from one side, and a verifier for each tried to refute what they found. 55 findings held: 12 in the comparison itself, 5 in the loading, 12 in the page, 15 in the pictures and 11 where the spec was not met or not tested. All are fixed, in commit `f451e8105` for the page and the shared rules and in `33be98a8c` for the .NET side. Each fix has a test that fails without it, or a shared vector that both implementations run.

## What Was Done

### 1. Differences that were hidden

The worst kind: the page said "Same" for a step that was not.

| What was hidden | Now |
|---|---|
| Another page, key or command of an action, told as "other test data" | Only what is typed or chosen is test data. |
| "RSA 3072 bits" → "RSA 4096 bits", because any number of 4 to 8 digits was taken for a random id | An id needs a letter, or exactly 8 digits. |
| `cell "enabled"` → `cell "disabled"` after another one-word change, as "nearly as in step 2" | Punctuation does not count for the likeness, the edit itself must be alike, and the lines can be read in their step. |
| A list with another item, or with one item twice, as "the same names in another order" | Both lists must be in strict order, and a missing name must sort behind the end of the other list. |
| Two generated names that change places between lines that say different things | Only lines and checks that say the same can change their order. |
| `3` → `"3"`, `true` → `"true"`, `["x"]` → `"x"` | They differ, and the shown lines too. |
| `<rst>-removed` → `<rst>-created` | The word after a generated name is no part of it. |
| The wrong one of two generated names in an event with another generated value | Each name is checked by itself. |

### 2. Differences that were none

- The context of a changed block showed lines that had changed themselves. It now has only lines that both sides have.
- Steps after a failure in a *new* step were "Removed". They are "not reached".
- Two unrelated steps with neither an expected result nor events were "Moved".
- The still of a step was often the picture before its last action took effect, because the cursor of the next action moved in the last frames. The still is now the last settled picture after the last action or, where the page changed after it, the one just before the next step. Seven measured steps had differed by 3 to 10 % only for that reason.

### 3. The page

- **A refused choice** (the same recording on both sides, a set that cannot be read) stopped the loading of the comparison on the screen for ever. The comparison and its loading now stay as they were, and a sentence says what was refused.
- **One word for a step.** The time line, the status line and the list say the same, also when only the picture differs.
- **Videos that play apart** keep their place, their time and their speed. The steps follow the one used last.
- **At 0.25×** the slower side ran too fast and jumped back. Below the slowest speed of the browser it now moves picture by picture.
- **Known and unknown.** The table of what the tests were given says `none` for a value that a test did not have and `not known` for one that the recording does not tell. "Both tests were given the same" needs the input model of both.
- **Keyboard:** Space works after the slider was used, and the focus goes to the heading of the step or view that opens.

### 4. The pictures

- The marks over the videos are those of the step on the screen, not of the nearest picture that differs.
- A step without a settled picture says so in its row, with the reason: it still moves, it ends white, or the video ends before it.
- A failure of one video is not overwritten by the progress of the other, and a video that cannot be read ends the reading at once.
- "Nothing differs outside the notification, which is not compared" replaces "Nothing differs" where a notification is in the picture.
- A recording of a browser without any action is no longer taken for a terminal.

### 5. Tests that could not fail

The reviewer of the tests changed the code and looked for tests that still passed. New tests hold a passed check that fails now, the constants of the rules, the rules of the stills, the drop of a run's folder, and what the page tells about input and settings. The shared vectors that could not fail for what their name claims were corrected.

### 6. Checked with

- 895 pairs of real recordings of the case system, before and after: no recording differs from itself. 82 pairs changed, only in the reason given for what does not count.
- 15,000 generated pairs and 1,872 real ones through both implementations: they agree, except for a pair in which one side has neither a timeline nor observed steps. The player shows a row "Preparation" there, the report does not.

### 7. The second review

After phase 5, four reviewers read the state with the fixes above: the comparison itself, the page, the pictures and the report of the pull request. A verifier for each tried to refute what they found, and 22 findings held: 8, 6, 6 and 2. Three were serious:

- **The wrong one of two generated names was hidden** when no other line of the recordings said which name is which. A name that both tests gave one placeholder now stands before every vote of the lines (`knownNames` in `comparison-text.js`, `KnownNames.cs`), when both tests gave the same set of placeholders to generated names.
- **Every recording of the CLI that names a key of a key/value pair was "Changed"**, because the run id is written there with underscores, in upper case or behind `cli-`. The rules know these forms now.
- **A recording without a timeline no longer played beside the other one.** One video waited until the other had ended.

The others:

| Area | What was fixed |
|---|---|
| Comparison | The word after a run's own slug (`at-<run>-other` → `at-<run>-default`) counts. A wrong generated name in a request or a command is told. A change that only adds text is recognized when it comes again. What a failed recording did not reach is not "removed" when it failed in a new check. `"3"` beside a new `3` is not changed. A step title that holds a name is not changed when one side has no timeline. |
| Page | A timeline without steps does not make the preparation "Picture differs". The step of a link stays when the length of a video becomes known, and when the recording is shown alone. "Open alone" tells of no link that nobody used. With "Play together" off, the keys pass over a step that the playing video does not have. |
| Pictures | Both videos are marked where a step begins. A cut video is known as cut in a browser that seeks, and when the cut is right after a frame. The clock is read every 40 ms where a label begins. The band of the action label is left out while the label fades. A comparison that is left behind ends its waits. |
| Report | `Step 2 #2` is a code span, because GitHub made a link to issue 2 of it. A test that does not fit does not hide the later ones. |

A video now goes to one millisecond after the start of a step, rounded, because a browser may still show the picture before it at the start itself. A video that waits goes to the millisecond before, so its caption is the one of the step that it ended.

Checked with the 895 real pairs again: no result changed. 6,000 new generated pairs and the 1,872 real ones: both implementations agree, with the exception named in section 6. The stills of the twelve real pairs with videos are the same as before.

**What stays:**

- A video file that was cut exactly between two clusters of WebM looks like a shorter video, so it is not told as cut.
- With "Play together" off, a click on a step that the playing video does not have opens it, and the steps go on with the video at once.
