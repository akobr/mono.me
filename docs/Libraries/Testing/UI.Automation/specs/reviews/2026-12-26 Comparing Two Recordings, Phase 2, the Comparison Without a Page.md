# Comparing two recordings, phase 2: the comparison without a page

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

This review covers section 2 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md): the modules that compare two recordings, their rules as data, and the vectors that the page and the .NET library share. Nothing of the page changed. Commit `6db9f7a46`.

## What Was Done

### 1. The modules

`recording-compare.js` pairs the steps and compares the transcripts, `output-compare.js` the output models, `input-compare.js` what the tests were given, and `compare-base.js` chooses the older recording. The result has the shape of 2.1. Differences from the spec:

- **One module more.** `comparison-text.js` holds the normalisation, the similarity and the longest common subsequence, which both other modules use.
- **When a placeholder becomes its value.** A placeholder of `input.json` is replaced by its value again unless both sides know it with values that still differ after the normalisation. Replacing it always made two runs with other data look changed in every line.
- **Lists in the order of generated names.** A list that both sides sort by generated names has its lines in another order in each run. Such a change is muted with the reason `order` (found in case 177).
- **Repeated blocks.** A block of a later step joins one earlier block, so a change that comes twice in one step is not told as one.
- **Toasts.** Their lines are always a block of their own, so a toast next to a real change does not mute it, and the change does not count the toast.
- **Repeated events** fold only when their names are equal too.

### 2. The conformance suite

`src/Libraries/Testing/conformance/`, version 1.0.0: `rules.json`, the vectors `normalize.json`, `steps.json`, `outputs.json` and `comparisons.json`, a JSON Schema per file, and the timelines and models of eleven real recordings and one made by `TerminalRecordingDemo` (recorded twice, the second time with a temporary edit that is not committed). Every string of them was read by a script first. They are recordings against the mock API and hold only its data.

`docs/42for.net/tools/comparison-rules.mjs` writes `comparison-rules.js` from `rules.json`, and a test keeps the two equal.

### 3. Tests and evidence

- 207 Node tests passed at the end of the phase: the vectors, and properties over them. A recording compared with itself has no change, and swapping the sides swaps added and removed.
- 542 pairs of real recordings compared in 1.8 ms on the mean.
- The findings that started the issue are gone: the inserted step of case 19 leaves the later steps alone, and the removed and added steps of case 77 are named as such.
