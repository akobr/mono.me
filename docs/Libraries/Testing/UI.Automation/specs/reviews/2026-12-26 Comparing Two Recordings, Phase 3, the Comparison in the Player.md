# Comparing two recordings, phase 3: the comparison in the player

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

This review covers section 3 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md): the view that shows two recordings of a case next to each other, by one clock, with what changed in each step. Commit `42109e2b0`.

## What Was Done

### 1. The view

The section `#compare` of `index.html` with the heading, the notices, what the tests were given, the two videos, the lanes and the time line, the list of the steps and the differences of the chosen step, as 3.1 lists them. Differences from the spec:

- **More modules.** `compare.js` puts the view together, `compare-load.js` finds and reads the two recordings, `compare-play.js` plays them, `compare-panels.js` makes the nodes, and `settings.js` keeps the settings.
- **The layout** (side by side, one above the other) is a select. A narrow window always has them one above the other.
- Each video has a chip with its side and its step, because a label only above the pair was out of sight on a small window.

### 2. The default older recording

`olderOf` of phase 2, with the reads of the candidates. The notice says that the page chose the recording, and what speaks against it when there is no better one.

### 3. One clock

`compare-clock.js` is pure and tested without a page. A changed event is an anchor too, not only a kept one: with the kept ones alone, a step whose every check changed had none, and its two halves ran apart.

### 4. Corrections of phase 2 that the view showed

- Another page at the end of a step left its row *Same*. It is *Changed* now.
- A changed value explained a check only after its words did, so a changed title was called a reworded check. Whole values come first now.

### 5. Special cases and entry points

All of 3.5 and 3.6. Two dropped recordings of a case offer their comparison, and those of two cases get a warning.

### 6. Tests and evidence

226 Node tests and 41 browser tests passed at the end of the phase. axe found no violation, light and dark, on cases 141 and 166.
