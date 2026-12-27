# Comparing two recordings, phase 1: a player that can hold two

Linear: [424-490](https://linear.app/424fun/issue/424-490/recording-player-compare-two-recordings-of-a-case-side-by-side-step-by).

## Overview

This review covers section 1 of the [spec of 2026-12-26](../2026-12-26%20Comparing%20Two%20Recordings%20of%20a%20Case.md): browser tests of the recording player, its page split into modules, links to recordings, downloads that several readers share, and a list that also names incomplete recordings. The page still shows one recording; phase 3 shows two. Commits `3a686fbda` (the browser tests, against the page as it was) and `46f3e08a7`.

## What Was Done

### 1. Browser tests first

`docs/42for.net/test/browser/` runs the page in Chromium with `@playwright/test` `1.64.0` (`npm run test:browser`). `support/site.mjs` starts the helper over a store, or over a Testiny of the test's own, and a plain server for the public page. `support/recordings.mjs` writes a recording from a description of its steps, and `support/webm-writer.mjs` muxes the frames that the test's Chromium encodes, so no video is in the repository.

The first twelve tests described the page before the split and passed unchanged after it. In CI they are the job `Browser Test Job` of `Docs.42for.net.yml`, in Playwright's image of the same version.

### 2. Modules

The modules are those of the spec's table 1.2: `dom.js`, `files.js`, `recording-link.js`, `source.js`, `recording.js`, `pane.js`, `panels.js`, `tabs.js` and `player.js`. Differences from the spec:

- `createTabs(names, { tab, panel })` takes the functions that find a tab and its panel, in place of a root element.
- `docs/42for.net/package.json` has `"type": "module"`, so that Node imports the page's modules without a warning.
- A file that cannot be downloaded is a notice of the opened recording. Before, one failed caption ended the opening.
- The `.cast` file of a terminal recording is no longer downloaded: the page never used it.

### 3. Small corrections

All of 1.3: the keys work while a checkbox or a button has the focus, `caseLabel` names a case of repository mode by its own id in the Review tab, the steps are a list inside their tab panel, `scrollTo` is not smooth with `prefers-reduced-motion`, and the speed stays.

### 4. Links

`parseLink`, `linkOf`, `helperLink` and `helperCommand` in `recording-link.js`, with the forms of 1.4. The page writes the address while it plays and opens it again with the browser's Back. The public page shows the case that a link names, the helper's command and the button **Open the link on this computer**.

### 5. Downloads, incomplete recordings, and sets that stay apart

- `source.fileOf` shares a download, keeps the newest 400 MB, runs four at a time, and aborts one that nobody waits for any more.
- The helper lists every set (`storeSetsOf` in place of `completeSetsOf`). The page marks one without a video or steps, and a link to a case takes the newest whole one.
- `groupFiles` never joins files of two published sets.

### 6. Tests and evidence

22 browser tests and 112 Node tests passed at the end of the phase, and the VitePress site built.
