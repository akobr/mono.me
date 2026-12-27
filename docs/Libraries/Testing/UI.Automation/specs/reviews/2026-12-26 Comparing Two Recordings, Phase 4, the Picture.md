# Comparing two recordings, phase 4: the picture

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

This review covers section 4 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md): the comparison also reads the pictures of both videos. It shows the end of each step from both with the share that differs, and marks what differs while they play. Commit `8eedcd72c`.

## What Was Done

### 1. Reading the videos

`webm.js` reads the frames of a WebM file, and `frames.js` decodes them with WebCodecs into a grid of 160 cells across, one brightness per cell. Differences from the spec:

- **Every frame is read**, not samples. The luma plane is copied straight from the decoded frame, which is twice as fast as a canvas, so the two videos of a pair take 1.8 to 5.5 s together.
- Without WebCodecs a hidden video is sought every 200 ms.
- `shared.js` has the sharing of downloads of phase 1, and the readings of the videos use it too: a reading ends when nobody waits for it, and the newest 200 MB stay.

### 2. The clock of the video

`clockOf` as the spec says. Only an action draws a label, and opening a page (`goto`) draws none.

### 3. The stills

- **`recording-diff.js` became two modules**, `picture-diff.js` (cells, shares, alignment) and `picture-compare.js` (clocks, stills, changes), and there is no `stills.js`.
- **A still may show the label of the last action.** Its band is left out of the comparison. A picture without the label would often be the one from before the action.
- **A white page.** The page is white for up to half a second before the `goto` of the next step on the timeline. That white is skipped. When the step itself ends on a white page, the row says that no settled picture was found. The first version did so for both, and lost 14 of the 196 stills of the twelve measured pairs.
- **The corner of the notifications** (the lower right 30 × 20 %, on a phone the lower 20 %) is left out only in a step whose output model shows a notification.

### 4. While playing

**The alignment is done per pair of steps**, with 500 ms of the video before and after it. The spec aligned both whole videos and forbade samples of unpaired steps to meet. Per pair it also works for a moved step, and the cost grows with the steps and not with the square of the video. The strips that are new or gone within a pair do not exist any more: a sample of one side always meets one of the other.

### 5. Terminal recordings

Both logs stand side by side, and nothing is measured.

### 6. Tests and evidence

- The Node tests check the reader, the grid, the clock, the stills and the changes on pictures made in the test. Nine browser tests use generated videos whose changed area is known.
- The twelve pairs of the investigation: the shares and times of the stills agree with its reference, within 1.2 points at most. In the six pairs of one commit, only the preparation and the last step of case 193 are marked while playing; the other five have no mark. Comparing takes 55 to 203 ms after the reading.
- Three steps of these pairs have no settled picture on one side, because the page still moved when the next step began.

### 7. Limits

- The label of an action is found by the grey of its band on a light page. A dark page was not tried: its clock is then the timeline's.
- The recordings of the phone layout were not tried on real videos, only on generated ones.
