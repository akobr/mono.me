# Version and Release Notes in the Admin UI

Linear: [424-367](https://linear.app/424fun/issue/424-367/show-version-and-release-notes-on-production) — Show version and release notes on production.

## Overview

This review covers the whole spec, [Version and Release Notes in the Admin UI](../2026-12-01%20Version%20and%20Release%20Notes%20in%20the%20Admin%20UI.md), delivered in one pull request. In production, the lower left corner of the admin UI now shows the version of the app instead of the `production` badge. The version opens **What's new**: the short release notes of that version, the day of the release, the build of the deployment, and a link to the release notes of every version on a new page of 42for.net. An open tab learns when a newer build is deployed: a toast, a **Reload** button in the sidebar footer, an alert in What's new and **Reload to update** in the command palette. A lazy page of an older build that is gone after a deployment loads from the newer build instead of failing. Other environments keep their badge. Neither the API nor the deployment changed: the version comes from the build, and the deployed `index.html` is the manifest a tab compares with.

## What Was Done

### 1. The version of the build

Commit "feat(platform): show the version and what's new in the admin UI".

- `build/app-version.ts` (new): `readAppVersion(packageJsonPath)` reads the `version` of `package.json` and refuses anything that is not `major.minor.patch` with an optional pre-release. `appVersion(version)` is a Vite plugin: `config()` defines `__APP_VERSION__`, and `transformIndexHtml()` adds `<meta name="2s-admin-version" content="…">` to the head in every mode. `vite.config.ts` adds it; Vitest merges the configuration, so the unit tests have `__APP_VERSION__` too.
- `app/env.d.ts` declares `__APP_VERSION__`, with an `oxlint-disable-next-line no-underscore-dangle` for the name Vite's defines use.
- `app/boot/build.ts` (new): `BuildInfo`, `buildFingerprint(root, base)`, `buildVersion(root)`, `parseBuild(html)` and `runningBuild`, as specified. `parseBuild` puts the HTML into a `<template>`, so nothing loads and no script runs.
- A probe build with the repository's Vite 8 (Rolldown) confirmed the shape: `index.html` has the entry `<script type="module" src="/assets/index-….js">`, about 70 `modulepreload` links and the stylesheet `/assets/index-….css`. The fingerprint keeps the module script and the stylesheet.

**Deviation.** `buildFingerprint` keeps only the addresses of the page's own origin. A module script or stylesheet of another origin whose path starts with `/assets/` (an extension, say) would be in the running fingerprint and never in the deployed `index.html`, and every check would find a newer build. The review of the code found this; the app itself loads nothing from another origin.

### 2. The release notes

- `app/utils/release-notes.ts` (new): `ReleaseNotes`, `latestRelease` and `releaseNotesUrl` (`https://42for.net/platform/release-notes`). The first notes are those of **0.1.0**, dated 2026-12-01: the admin UI of the early access and the first version with release notes, with six highlights (the version and the notice, onboarding and the exhibition, the catalog, configurations with their composition and the comparison and copy between views, export and import and the values store, and members, machines, settings and the access audit).
- `docs/42for.net/platform/release-notes.md` (new): **Release notes**, the full notes of 0.1.0 by area under `## 0.1.0 {#v0-1-0}`, and where the version is shown in the app. `npx vitepress build` writes the anchor `id="v0-1-0"`. The sidebar of the site has **Release notes** after **Road map**.
- The release steps of section 2.3 are in the README (section 8).

The review of the documentation corrected one claim of the page: "compare two whole views" became "compare the effective configuration of a key in two views, and compare and copy a selection of annotations and configurations to another view". No screen compares two whole views.

### 3. Production

`isProductionEnvironment(config)` in `app/boot/app-config.ts`: `environmentName` is `production`, after a trim, in any case. Only the sidebar footer depends on it.

### 4. The footer of the sidebar

- `app/components/shell/SidebarRelease.vue` (new), props `{ collapsed }`. One root, `flex min-w-0 flex-wrap items-center gap-1`, a column in the rail, rendered only when there is something to show: production, an available update, or the badge of another environment outside the rail.
  - outside production the `UBadge` keeps its props;
  - in production, expanded: `UButton` `v0.1.0` (`neutral`, `subtle`, `xs`), named "v0.1.0, what's new", in a tooltip "What's new in 0.1.0";
  - in production, in the rail: a square ghost `UButton` with `i-lucide-gift`, named "Version 0.1.0, what's new", its tooltip on the right without delay;
  - with an update, in every environment: the square `UButton` `i-lucide-refresh-cw` (`primary`, `soft`), named "Reload to update", its tooltip "A new version is available. Reload to update.".
- `AppSidebar.vue`: the footer row becomes a column in the rail and holds `SidebarRelease` and the collapse button; the unpinned slideover has `<SidebarRelease :collapsed="false" class="mt-auto self-start" />`. `useBootState` moved into the new component.
- The 88 visual baselines match unchanged (`npm run test:visual:docker`), so the `mock` badge kept its place in the 34 desktop screenshots.

### 5. The update notice

Commit "feat(platform): tell the users of the admin UI about a new version".

#### 5.1 `app/stores/app-update.ts` (new)

As specified: every composable lives in the setup body of the store (`useToast`, `useDocumentVisibility` with its watch, `useIntervalFn` and the `vite:preloadError` listener), `start(build = runningBuild)` starts once and only with a fingerprint, `check()` shares a request under way, and a newer build sets `available`, pauses the interval and shows the toast once (`id: 'app-update'`, `type: 'background'`, `duration: 0`, action **Reload**). `pageFailed()` shows "The page could not be loaded". `App.vue` calls `start()`.

**Deviations.**

- `start` takes the build as a parameter (`runningBuild` by default), so the tests need no module mock. `current` holds it.
- The request has `signal: AbortSignal.timeout(10_000)` (`checkTimeout`). A stalled request would otherwise hold every later check that shares it, and the recovery of section 5.2 that waits for it. The review of the code proposed it as hardening.

#### 5.2 `app/router/chunk-errors.ts` (new)

As specified: `isChunkLoadError` matches the four wordings; `installChunkErrorRecovery(router, options)` confirms a newer build with `check()` first, then reloads at `router.resolve(to).href` after `leaveWithoutPrompt()`, at most once in 60 seconds (`sessionStorage` `2s-admin.chunk-reload`; a storage that throws means no automatic reload). The store and the toast are resolved inside the listener. `router/index.ts` installs it only when `runningBuild.fingerprint` is defined.

**Deviation.** The listener writes other navigation errors, and the chunk errors that no newer build explains, to `console.error`. vue-router writes a navigation error to the console only while no `onError` listener exists, so the listener keeps that report for everything it does not handle. This is the app's only `router.onError`.

### 6. The release notes dialog and its entries

- `app/composables/useReleaseNotes.ts` (new): `{ open, show, hide }` over a module-level ref.
- `app/components/shell/ReleaseNotesDialog.vue` (new), mounted once in `DefaultLayout.vue`: the title "What's new in 0.1.0", the description "Released on {date} · build {7 characters of release}" (the build only when the deployment wrote one, the date in the user's date format), the alert with **Reload** while an update is available, the summary and the highlights, and **All release notes** (`target="_blank"`) in the footer. The close button of the header closes it, as in the shortcuts help.
- `CommandPalette.vue`: **What's new** (`i-lucide-gift`, the suffix `v0.1.0`), and **Reload to update** while an update is available. `UserMenu.vue`: **What's new** after **Keyboard shortcuts**.

**Deviation.** The palette's **What's new** has the description "Version and release notes", not "Release notes": the palette's fuzzy search did not find "version" with the planned text, which the review of the code showed with the palette's own Fuse options. **Reload to update** has the description "A new version is available".

### 7. Tests

Unit (Vitest), new: `build/app-version.test.ts` (15), `boot/build.test.ts` (11), `utils/release-notes.test.ts` (4), `stores/app-update.test.ts` (20), `router/chunk-errors.test.ts` (15), `components/sidebar-release.test.ts` (13, with the user menu's **What's new**) and `components/release-notes-dialog.test.ts` (9). They cover the cases of the spec's section 7, plus the timeout signal of the request, a deployed `index.html` without a version (a rollback to an older build), addresses of another origin, the console report of other errors, and the recovery installed before Pinia exists. Every expected version comes from `__APP_VERSION__`.

e2e (Playwright), `test/e2e/release.spec.ts` (new), on desktop and mobile:

- production on desktop, in the rail (1100 px) and in the navigation of a phone; axe on the dialog;
- the `mock` badge, and **What's new** in the command palette (found by "version" and "release notes") and in the user menu;
- a newer build, in two tests: the tab first checks the real `index.html` of the e2e build and shows nothing (a counter in the page's `fetch` waits for that check), then after five minutes the toast "A new version of 2S Admin is available" with "Reload to update to 99.0.0.", **Reload** in the footer, and **Reload to update** in the command palette, which was not there before; one test reloads from the toast, the other from the palette, and after the reload no notice shows.

**Deviations.**

- The command palette and its **Reload to update** are covered by the e2e tests, not by a unit test of `CommandPalette.vue`, which needs the dashboard group of Nuxt UI.
- The update test is two tests because `Escape`, which closes the palette, also closes the toast.
- The update test waits for the shell before it moves the clock: under a full parallel run, the clock sometimes moved before `App.vue` had started the checks.

### 8. Documentation and CI

Commit "docs(platform): describe the version and release notes of the admin UI".

- `src/Platform/ui.admin/README.md`: the configuration table (`environmentName`, `release`), a section **Releases** (the version, the three steps of a release, the newer build and the pages of an older build), the e2e list and the architecture tree.
- `docs/42for.net/platform/admin-ui.md`: the section **Version and what's new** before **Keyboard**.
- `.github/workflows/Platform.UI.Admin.yml`: `docs/42for.net/platform/release-notes.md` joins the paths of `push` and `pull_request`, with a comment naming the test; `docs/github/workflows.md` lists it.
- `src/Platform/UI.Admin.AutomationTests/src/Pages/App.cs`: the comment of the user menu names **What's new** (no test asserts the list of items).

### Commits

| Commit | Content |
| --- | --- |
| `docs(platform): plan the version, release notes and update notice of the admin UI (424-367)` | the spec |
| `feat(platform): show the version and what's new in the admin UI (424-367)` | sections 1 to 4 and 6, the release notes page on 42for.net and its sidebar entry |
| `feat(platform): tell the users of the admin UI about a new version (424-367)` | section 5, the Reload of the footer, the dialog and the palette, the fixes of the code review, the e2e spec |
| `docs(platform): describe the version and release notes of the admin UI (424-367)` | section 8 and the correction of the release notes page |
| `docs(platform): review the version, release notes and update notice of the admin UI (424-367)` | this review |

## Pictures in the release notes (added after the review, 2026-12-01)

The owner asked for pictures in the dialog, and chose to bundle them with the app in this pull request:

- `app/utils/release-notes.ts`: a highlight is a sentence or `{ text, image, alt }` (`ReleaseHighlight`), and `highlightParts` reads both. A picture is a file of `app/assets/release-notes/`, imported there, so Vite bundles it with a hashed name and it belongs to its build.
- `ReleaseNotesDialog.vue`: the picture under its sentence, `loading="lazy"`, with its text alternative, in a link that opens it at full size in a new tab ("{alt} (full size)").
- The CSP allows the pictures already (`img-src 'self'`). The notes of 0.1.0 have none, so nothing changes on the screen yet.
- Tests: `test/unit/components/release-notes-images.test.ts` (new, the dialog with notes that have a picture), and `release-notes.test.ts` checks that every picture has an address and a text alternative. The README's release steps describe it.

## Fixes after the CodeRabbit review (2026-12-02)

- **Edits made during the check** (`router/chunk-errors.ts`): the recovery turns off the browser's prompt only when no page has unsaved changes once the check of the deployed build ends. The page stays editable while the check runs, so an edit made meanwhile now gets the browser's prompt instead of being lost. A page that was dirty before, and whose leave the user confirmed, gets the browser's prompt a second time; losing edits would be worse.
- **A page the user went on to** (`router/chunk-errors.ts`): the recovery counts the completed navigations (`router.afterEach` without a failure) and reloads nothing when one has completed during the check, also a return to the same page; the notice stays. The first fix compared the paths, which a return to the same page passed; the second CodeRabbit review (2026-12-02) found it.
- **Pictures stay files** (`vite.config.ts`): `assetsInlineLimit` never inlines a file of `app/assets/release-notes/`. A picture under 4 KB would otherwise be a `data:` URL, which a browser does not open as a page from a link.
- Unit tests for the first two (`test/unit/router/chunk-errors.test.ts`, 18 tests; the second one fails without its fix).
- **Not changed:** the suggestion that the e2e test serve the newer build to the reload itself and assert the new build. The reload is a document navigation, which the mock's service worker passes on and `page.route` does not see, and the e2e build has one bundle; the test checks that Reload reloads the page and that the new page shows no notice, and the comparison of builds is covered by the unit tests of `boot/build.ts` and `stores/app-update.ts`.

## Decisions for the owner

- **The version is the one of `package.json`, written by hand with each release.** The NBGV version of `src/Platform/ui.admin` would need a full clone, .NET and `nbgv` in the deploy job, and is `0.1.<height>-alpha` today, where the height counts every commit of the repository. If a version per commit is wanted, the deploy job can compute it and write it to `app-config.json`; the dialog already names the build of each deployment.
- **The first version is 0.1.0, dated 2026-12-01.** Its notes describe the admin UI of the early access. Change the date in `app/utils/release-notes.ts` and on the 42for.net page if the release happens on another day.
- **The release notes are written by hand**, short in the app and in full on 42for.net. The notes that `mrepo release` writes from the commit messages are for developers and are not used.
- **Production is `environmentName` `production`.** A deployment with another name keeps its badge; its tabs still get the update notice.
- **No Testiny cases.** The deployed target would depend on the deployed version and its notes. The e2e tests cover the feature on the mock build.

## Known limits

- The toaster keeps the five newest toasts, so many toasts after it the update toast can go; the footer, the dialog and the command palette keep **Reload**.
- A newer build with the same version, or without one (a rollback to a build from before this change), says "Reload to get it." without a version.
- A chunk that fails outside the router, such as the code editor, only brings the notice when a newer build is deployed; it does not reload.
- The checks run every five minutes while the tab is visible, so a deployment shows within five minutes, or at once when the tab comes back after a minute or more.
- The page on 42for.net covers the admin UI only.

## Runs

Vitest 152 files and 3126 tests; Playwright desktop and mobile, the release spec 27 of 27 three times in a row, and the whole suite 551 passed with one failure, `deleted.spec.ts` "creating over a deleted key restores it, or creates it new" (the **Create** button of New annotation still disabled after 30 seconds on a loaded machine), which passed alone twice; an earlier run of the whole suite failed another unrelated test the same way, `views.spec.ts` "a long selection is compared by the id of its list", which passed alone; the visual suite in the Playwright image 88 of 88 with the baselines unchanged; `vue-tsc --build` and `npm run lint` clean (two warnings that were there before); `npx vitepress build` of 42for.net clean.
