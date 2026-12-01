# Version and Release Notes in the Admin UI

Linear: [424-367](https://linear.app/424fun/issue/424-367/show-version-and-release-notes-on-production) — Show version and release notes on production.

## Problem

The lower left corner of the admin UI, the footer of the sidebar, shows the name of the environment as a badge: `local`, `mock`, and `production` on the hosted platform. Outside production the badge helps: it tells which environment you are looking at. In production it tells nothing a user needs. Three things are missing there:

1. **The version.** Nobody can tell which version of the app runs, so a user cannot say which version a problem appeared in.
2. **What is new.** Nothing tells a user what changed in the app. There are no release notes, neither in the app nor on 42for.net.
3. **A notice of a new version.** The app is a single-page application. A tab stays open for days, and keeps running the version it loaded, after a new one was deployed. It never says that a reload would bring a newer version. Worse, after a deployment the tab fails on the next page it has not loaded yet: the page's chunk of the old build no longer exists, and nothing catches that error.

The issue asks for:

- the current version in place of the `production` badge, clickable, opening a dialog with the short release notes;
- a notification when a new version has been released, telling the user to reload;
- the dialog shows only what is new in the latest version, with a link to the full release notes of all versions, a page on 42for.net.

The environment badge stays in every other environment.

## Current State

Paths are relative to the repository root. `UI` is `src/Platform/ui.admin/src`.

### The footer of the sidebar

- `UI/app/components/shell/AppSidebar.vue` (94 lines) reads `const environment = computed(() => boot.value.config?.environmentName)` (:16).
  - **Docked** (`UDashboardSidebar`, :49–76): the `#footer` slot (:70–75) holds `<UBadge v-if="environment && !collapsed" :label="environment" color="neutral" variant="subtle" size="sm" />` and `UDashboardSidebarCollapse` in a `flex w-full items-center justify-between gap-2` row. In the icon rail (collapsed) the badge is hidden. Below `lg`, Nuxt UI renders the same footer slot in its own slideover with `collapsed` false, where `UDashboardSidebarCollapse` is hidden (`hidden lg:flex`).
  - **Unpinned** (`USlideover`, :78–93): a copy of the badge at :83–90 (`class="mt-auto self-start"`).
- `UI/app/components/shell/SidebarBrand.vue` takes `{ collapsed: boolean }`. The rail is 4rem wide with `px-4` padding, room for one square icon button.
- No test asserts the badge (unit, e2e or `UI.Admin.AutomationTests`). The 34 desktop baselines of `UI/test/e2e/visual.spec.ts` show the `mock` badge in the footer, so any change of the non-production footer changes them. The mobile baselines show no sidebar.

### The environment and the release of a deployment

- `UI/app/boot/app-config.ts` loads `/app-config.json` (`cache: 'no-store'`, :43). `AppConfig.environmentName` (:12) comes from the file, then `VITE_ENVIRONMENT_NAME`, else `unknown` (:61). `release` (:19–20, :65) is the commit SHA written by the deployment; only Sentry reads it (`UI/app/boot/sentry.ts:30–31`).
- Values: `local` (`.env.development`, also Aspire), `mock` (`.env.e2e`), and on the hosted platform `vars.VITE_ENVIRONMENT_NAME` of the GitHub environment `prod.42.Platform`, which is `production` (`src/Platform/Deployment/scripts/Set-GitHubEnvironment.ps1:27–28, 146`; `docs/Platform/Deployment/cookbook-azure-production.md:535`). No code compares `environmentName` with `production` yet.
- `.github/workflows/Platform.UI.Admin.yml` deploys on a push to `main` (:130–177): `npm run build`, then `node build/write-environment-config.ts` with `RELEASE: ${{ github.sha }}` (:165), then an upload to Azure Static Web Apps. The workflow also runs, and so deploys, on changes of the README, of tests, of the SDK, of the showcase data set and of `conformance/project-settings.json` (:5–27). A deployment of an unchanged bundle therefore gets a new `release`.

### Versions

- `UI/package.json` has `"version": "0.1.0"` (:3), which nothing reads or updates.
- `src/Platform/ui.admin/version.json` is `0.1-alpha` (Nerdbank.GitVersioning, no `pathFilters`). The deployment computes no version: the checkout is shallow, and no .NET or `nbgv` runs in the UI workflow. Computed by hand, its version today is `0.1.1715-alpha`: the height counts every commit of the repository since the file was added, and changes with every commit.
- `mrepo release` writes developer release notes from the commit messages to `docs/<item>/release-notes/<version>.md` and tags `<item>/v.<version>` (`src/Monorepo/Cli/src/Commands/Release/ReleaseCommand.cs:226–228`, `ReleaseHelper.cs:53–120`). The admin UI was never released that way, and those files are not on 42for.net.
- `UI/vite.config.ts` has no `define` and embeds no version or build id. `UI/app/env.d.ts` declares only the `VITE_*` variables.

### Hosting, caching and the CSP

`UI/public/staticwebapp.config.json`:

- Every response is `Cache-Control: no-cache` (:14), `index.html` and `app-config.json` included. `/assets/*`, the hashed output of Vite, is `immutable` for a year (:7–11). A plain reload therefore loads the newest `index.html` and its newest chunks.
- `/assets/*` and root `*.json` files are excluded from the SPA fallback (:5): a chunk of an older build answers `404`.
- `connect-src` is `'self'`, the API, Sentry, PostHog and the AuthKit hosts (:15). A `fetch` of 42for.net is refused; a link to it is not.

### Lazy pages and chunk errors

- The pages come from `vue-router/auto-routes` as lazy chunks (`UI/app/router/index.ts:2, 10`).
- Vite's preload helper appends `<link rel="stylesheet">` and `<link rel="modulepreload">` elements to the head when a lazy chunk loads. When the chunk or its CSS fails, it dispatches the cancelable `vite:preloadError` on `window` and rethrows (`node_modules/vite/dist/node/chunks/node.js`, `handlePreloadError`).
- No code handles `vite:preloadError`, `router.onError` or a failed dynamic import. A tab that outlives a deployment fails on its next lazy page with an unhandled error, and the navigation does nothing.

### Dialogs, toasts, the command palette and the user menu

- `UI/app/composables/useShortcutsHelp.ts` keeps a module-level `open` ref and returns `{ open, show, hide }`. `UI/app/components/shell/ShortcutsHelp.vue` is a `UModal v-model:open` mounted once by `CommandPalette.vue` (:175). This is the pattern for an app-wide dialog.
- `UI/app/components/shell/CommandPalette.vue` lists its actions in `actionItems` (:97–126), with **Keyboard shortcuts** at :124. `UI/app/components/shell/UserMenu.vue` has **Account**, **Organizations** and **Keyboard shortcuts** in its second group (:17–21).
- Toasts come from `useToast()` (auto-imported). `UApp` shows them at the bottom right (`UI/app/App.vue:33`). A fixed `id` keeps one toast per subject (`ApiErrorToaster.vue:10`). `duration: 0` keeps a toast until it is closed (Reka's `ToastRoot` starts no timer for `0`).
- `UI/app/App.vue:12–16` starts the app-wide stores. `UI/app/layouts/DefaultLayout.vue:49–50` mounts `CommandPalette` and `TransferToaster`.
- `UI/app/composables/useUnsavedChanges.ts:75` registers `beforeunload`, so a reload of a tab with unsaved changes asks first.
- External links to 42for.net are written out, for example `BindingReference.vue:218–227` (`target="_blank"`, `trailing-icon="i-lucide-external-link"`).

### 42for.net

- The VitePress site in `docs/42for.net` has no release notes page. The `2S Platform` group of the sidebar (`docs/42for.net/.vitepress/config.mjs:82–126`) ends with **Live demo** and **Road map**. Pages are added by hand.
- `docs/42for.net/platform/admin-ui.md` describes the shell and never mentions the environment badge or a version.
- The site deploys with `.github/workflows/Docs.42for.net.yml` on a push to `main` that touches `docs/42for.net/**`, so the page and the app go live together when this change merges.

## Proposed Changes

### 1. The version of the build

The version of the admin UI is the `version` of `UI/package.json`: the version of an npm application, readable by tools, and the same number as the release notes. It changes only with a release, when its notes are written. Every build of a commit between two releases has the version of the last release; the update notice (section 5) does not depend on the version.

#### 1.1 `UI/build/app-version.ts` (new)

```ts
/** The version of the admin UI: the version of package.json. */
export function readAppVersion(packageJsonPath: string): string

/** Puts the version into the bundle (__APP_VERSION__) and into index.html (<meta name="2s-admin-version">). */
export function appVersion(version: string): Plugin
```

- `config()` returns `{ define: { __APP_VERSION__: JSON.stringify(version) } }`.
- `transformIndexHtml()` adds `<meta name="2s-admin-version" content="{version}">` to the head, in every mode. A running app compares its own version with the one of the deployed `index.html` (section 5).
- `readAppVersion` throws when the `version` is missing or not a semantic version (`major.minor.patch` with an optional pre-release).

`UI/vite.config.ts` adds `appVersion(readAppVersion(<root>/package.json))` to the plugins. Vitest merges the Vite configuration, so `__APP_VERSION__` is defined in the unit tests too.

`UI/app/env.d.ts`: `declare const __APP_VERSION__: string`.

#### 1.2 The build that runs: `UI/app/boot/build.ts` (new)

```ts
export interface BuildInfo {
  /** The version of package.json of the build. */
  version: string
  /** The hashed entry of the build; undefined without a built index.html (the dev server, the unit tests). */
  fingerprint?: string
}

/** The fingerprint of an index.html: the module scripts and stylesheets it loads from assets/, sorted. */
export function buildFingerprint(root: ParentNode, base?: string): string | undefined

/** The version a built index.html names (meta 2s-admin-version). */
export function buildVersion(root: ParentNode): string | undefined

/** The build an index.html describes; the HTML goes into an inert <template>, so nothing loads and no script runs. */
export function parseBuild(html: string): Partial<BuildInfo>

/** The build of this page, read when the module is evaluated. */
export const runningBuild: BuildInfo
```

- The fingerprint is the sorted, newline-joined path names of `script[type="module"][src]` and `link[rel="stylesheet"][href]` whose path starts with `${import.meta.env.BASE_URL}assets/`. Vite hashes these names by content, and the hash of the entry chunk follows the names of the chunks and the CSS it imports, also of the lazy pages. So a new bundle has a new fingerprint, and a deployment of the same bundle, after a change of the README or of a test, keeps it. The `modulepreload` links of `index.html` are left out: their hashes reach the entry's hash.
- `parseBuild` parses with a `<template>` element, not `DOMParser`: the content of a template is inert in browsers, and happy-dom would fetch the stylesheets of a `DOMParser` document.
- `runningBuild` is read once, when the module is evaluated. That happens before `main.ts` runs, because the module is in the static import graph of `main.ts` (through the store of section 5 and the router). Later, Vite's preload helper adds the stylesheets of lazy pages to the head, which would change the fingerprint of the live document.
- On the dev server the entry is `/app/main.ts`, not under `assets/`, so `fingerprint` is undefined: no update check runs, and the recovery of section 5.2 is not installed. The e2e build (`vite preview`) has a fingerprint, so the e2e tests can exercise the check.

### 2. The release notes

#### 2.1 `UI/app/utils/release-notes.ts` (new)

```ts
export interface ReleaseNotes {
  /** The version, equal to the version of package.json. */
  version: string
  /** The day of the release, yyyy-mm-dd. */
  date: string
  /** One or two sentences. */
  summary: string
  /** What is new, one sentence each, at most six. */
  highlights: string[]
}

/** What is new in the version this build has: the short release notes of the dialog. */
export const latestRelease: ReleaseNotes

/** The release notes of every version, on 42for.net. */
export const releaseNotesUrl = 'https://42for.net/platform/release-notes'
```

- Plain text, no Markdown. The dialog then needs no Markdown renderer (`markdown-it` stays out of the entry chunk), and it opens even after a deployment has removed the chunks of the running build.
- Only the latest version is in the app. Earlier versions are on 42for.net.
- The CSP refuses a `fetch` of 42for.net, and the notes of a version belong to its build, so they are bundled.

The first notes are those of `0.1.0`, the admin UI of the early access, released with this change. Its summary and highlights list what the app offers (onboarding and the exhibition, the catalog as a grid, a tree and a graph, configurations with their composition, modeling, compare and copy between views, export and import, the values store, members, machines, settings and the access audit) and the version and update notice of this change.

#### 2.2 `docs/42for.net/platform/release-notes.md` (new)

**Release notes**, the full notes of every version of the admin UI, newest first. A version is a section `## {version} {#v{version with dashes}}`, for example `## 0.1.0 {#v0-1-0}`, because VitePress would otherwise give a heading that starts with a digit the anchor `_0-1-0`. Each section has the date, the summary and its notes by area. The page says where the version is shown in the app.

The sidebar of the site gets `{ text: 'Release notes', link: '/platform/release-notes' }` after **Road map** (`docs/42for.net/.vitepress/config.mjs:124`). The unit test of section 7 reads the page, so the UI workflow also runs on its changes (section 8).

#### 2.3 Releasing a version

The README of the admin UI gets a section **Releases** with the steps, and a unit test keeps them together (section 7):

1. Raise the version with `npm version <version> --no-git-tag-version`, which writes `UI/package.json` and both versions of `UI/package-lock.json`.
2. Replace `latestRelease` in `UI/app/utils/release-notes.ts`.
3. Add the version's section at the top of `docs/42for.net/platform/release-notes.md`.

### 3. Production

`UI/app/boot/app-config.ts` gets:

```ts
/** The hosted production environment: environmentName "production", in any case. */
export const isProductionEnvironment = (config: AppConfig | undefined): boolean =>
  config?.environmentName.trim().toLowerCase() === 'production'
```

Only the footer of the sidebar depends on it. The dialog, its entries in the command palette and the user menu, and the update notice work in every environment.

### 4. The footer of the sidebar

#### 4.1 `UI/app/components/shell/SidebarRelease.vue` (new)

Props: `{ collapsed: boolean }`. It replaces both copies of the badge in `AppSidebar.vue`.

| Environment | Expanded | Collapsed (icon rail) |
| --- | --- | --- |
| Not production | The environment badge, as today | Nothing, as today |
| Production | The version button | The version as an icon button |
| An update is available (any environment) | The **Reload** icon button after the above | The **Reload** icon button after the above |

**Root.** One element, rendered only when it has something to show: `<div v-if="shown" class="flex min-w-0 flex-wrap items-center gap-1" :class="{ 'flex-col': collapsed }">`. In the non-production rail without an update nothing renders, so the rail stays as it is. Outside production the badge sits in a flex box of its own height at the left of the footer row, where it is today, so the 34 desktop baselines keep matching (checked with `npm run test:visual:docker`). In the unpinned slideover the root takes `class="mt-auto self-start"`.

**The environment badge** keeps its props (`UBadge`, `color="neutral" variant="subtle" size="sm"`).

**The version button** (production, expanded): `UButton` `color="neutral" variant="subtle" size="xs"`, the label `v0.1.0`, `aria-label="v0.1.0, what's new"` (the accessible name starts with the visible label, WCAG 2.5.3), in a `UTooltip` "What's new in 0.1.0". It opens the release notes dialog.

**The version in the rail** (production, collapsed): a square `UButton` `icon="i-lucide-gift"` `color="neutral" variant="ghost"` (the default size, as the collapse button), `aria-label="Version 0.1.0, what's new"`, in a `UTooltip` "What's new in 0.1.0" with `:content="{ side: 'right' }"` and `:delay-duration="0"`, as the tooltips of the navigation menu in the rail.

**Reload** (an update is available): a square `UButton` `icon="i-lucide-refresh-cw"` `color="primary" variant="soft"`, `size="xs"` when expanded and the default size in the rail, `aria-label="Reload to update"`, in a `UTooltip` "A new version is available. Reload to update." (on the right in the rail). It calls `reload()` of section 5. Icon-only also when expanded, so the row fits the narrowest sidebar (12 % of a 1280 px window: about 122 px for the version, **Reload** and the collapse button); the toast, the dialog and the command palette carry the words. `flex-wrap` puts it under the version should the row still be too narrow.

`AppSidebar.vue`:

- the docked `#footer` row keeps `flex w-full items-center justify-between gap-2` and becomes a column in the rail (`:class="{ 'flex-col': collapsed }"`), so the buttons stack above the collapse button; it holds `<SidebarRelease :collapsed="collapsed" />` and `UDashboardSidebarCollapse`;
- the unpinned slideover: `<SidebarRelease :collapsed="false" class="mt-auto self-start" />`;
- `environment` and the `useBootState` import move into `SidebarRelease`.

### 5. The update notice

#### 5.1 `UI/app/stores/app-update.ts` (new)

A Pinia setup store, `useAppUpdateStore`:

```ts
available: Ref<{ version?: string } | null>   // a newer build is deployed
current: BuildInfo                             // the build start() was given
start(build?: BuildInfo): void                 // once, from App.vue; runningBuild by default
check(): Promise<boolean>                      // true when a newer build is deployed
pageFailed(): void                             // the toast "The page could not be loaded"
reload(): void                                 // window.location.reload()
```

Every composable is created in the setup body of the store, which Pinia runs in the store's effect scope and in the app's context: `useToast()`, `useDocumentVisibility()` with a `watch`, `useIntervalFn(check, 5 * 60_000, { immediate: false })` and `useEventListener(window, 'vite:preloadError', …)`. Actions would run them in the caller's scope, which a unit test does not dispose. `start()` only sets the build, marks the store started and resumes the interval; a second call does nothing. A test disposes everything with `store.$dispose()`.

**When it checks**, once started with a build that has a fingerprint:

- every 5 minutes while the page is visible (the interval is paused while `useDocumentVisibility()` is `hidden`);
- when the page becomes visible again, if the last check is at least 60 seconds old (a tab brought back after a while);
- after a failed chunk (`vite:preloadError`, section 5.2);
- never right at the start: the page has just loaded the newest build.

**How it checks.** `check()` returns `true` at once when `available` is set, `false` without a fingerprint, and shares a check under way. Otherwise `fetch(`${BASE_URL}index.html`, { cache: 'no-store', credentials: 'same-origin', headers: { Accept: 'text/html' } })`, and `parseBuild` of its text. Same origin and `no-cache`, so the CSP and the caching allow it.

- A failed request, a status other than `2xx`, a media type other than `text/html` (the part before `;`: servers add `charset=utf-8`), or a document without a fingerprint changes nothing and returns `false`. A captive portal or an error page has no `assets/` entry. The check stays silent: no error toast, no report.
- The same fingerprint returns `false`.
- Another fingerprint sets `available` to `{ version }` (the version of the deployed `index.html`), pauses the interval, shows the toast below once, and returns `true`.

**The toast:**

- `id: 'app-update'`, `title: 'A new version of 2S Admin is available'`;
- `description`: "Reload to update to {version}." when the version is known and differs from the running one, otherwise "Reload to get it.";
- `icon: 'i-lucide-circle-arrow-up'`, `color: 'primary'`, `type: 'background'` (announced politely: the user did not ask for it), `duration: 0` (it stays until it is closed);
- `actions: [{ label: 'Reload', icon: 'i-lucide-refresh-cw', color: 'primary', onClick: reload }]`.

The toaster keeps the newest five toasts, so many toasts later this one can go; the **Reload** button of the footer, the dialog's alert and the command palette's **Reload to update** stay.

`reload()` reloads the page. `useUnsavedChanges` asks first when an editor has unsaved changes.

`pageFailed()` shows `id: 'page-load-failed'`, `title: 'The page could not be loaded'`, `description: 'Check your connection and try again.'`, `color: 'error'`, `icon: 'i-lucide-circle-alert'`.

`UI/app/App.vue` calls `useAppUpdateStore().start()` next to the other app-wide stores. In the unit tests of `App.vue` the running build has no fingerprint, so nothing runs.

#### 5.2 Chunks of an older build: `UI/app/router/chunk-errors.ts` (new)

```ts
/** A failed dynamic import or CSS preload, as browsers and Vite word it. */
export function isChunkLoadError(error: unknown): boolean

/** After a deployment, a lazy page of the old build is gone: reload at the target once. */
export function installChunkErrorRecovery(router: Router, options?: {
  check?: () => Promise<boolean>     // () => useAppUpdateStore().check(), resolved at the error
  failed?: () => void                // () => useAppUpdateStore().pageFailed()
  navigate?: (href: string) => void  // window.location.assign
  storage?: () => Storage            // () => window.sessionStorage, read inside a try
  now?: () => number
}): void
```

- `isChunkLoadError` matches `Failed to fetch dynamically imported module` (Chromium), `error loading dynamically imported module` (Firefox), `Importing a module script failed` (Safari) and `Unable to preload CSS` (Vite).
- `router.onError((error, to) => …)`, for a chunk error only:
  1. **Confirm first.** The same errors come from a lost connection, a blocked request or a single failed fetch. `check()` compares the deployed `index.html` with the running build. Unless it finds a newer build, nothing reloads and no new version is claimed: `failed()` shows "The page could not be loaded", and the navigation stays failed, to be tried again.
  2. **No loop.** The time of an automatic reload is kept in `sessionStorage` (`2s-admin.chunk-reload`). Within 60 seconds of it, the next chunk error does not reload again. A storage that cannot be read or written (even `window.sessionStorage` itself can throw) means no automatic reload. In both cases the update notice of `check()` stays, and the user decides.
  3. **Reload at the target.** `leaveWithoutPrompt()` (`useUnsavedChanges.ts:30`), then `navigate(router.resolve(to).href)`: a full page load of the newest build, at the page the user asked for. The leave guards (Discard changes?) run before the router loads a lazy page, so the user agreed to leave; the browser's own prompt does not ask a second time.
- The store and the toasts are resolved inside the callback: `main.ts` creates the router before it installs Pinia.
- `UI/app/router/index.ts` installs it after the guards, only when `runningBuild.fingerprint` is defined. On the dev server a page with a compile error also fails as a chunk, and Vite shows its own overlay.
- The store's `vite:preloadError` listener runs `check()` for a lazy component outside the router, such as the code editor; a newer build shows the notice. It does not cancel the event, so the error still reaches the router or the component.

### 6. The release notes dialog and its entries

#### 6.1 `UI/app/composables/useReleaseNotes.ts` (new)

As `useShortcutsHelp`: a module-level `open` ref, and `useReleaseNotes()` returns `{ open, show, hide }`.

#### 6.2 `UI/app/components/shell/ReleaseNotesDialog.vue` (new)

`<UModal v-model:open="open" :title :description :ui="{ content: 'max-w-lg' }">`, with the close button of its header (as `ShortcutsHelp`):

- `title`: "What's new in {latestRelease.version}";
- `description`: "Released on {date}", the date in the user's date format (`formatDateParts`), followed by " · build {first 7 characters of config.release}" when the deployment wrote a `release`. The version names the release; the build names the deployment, which changes between two releases (a fix of the README deploys too), for a report of a problem;
- `#body`:
  - when `available`: a `UAlert` (`color="primary" variant="subtle" icon="i-lucide-circle-arrow-up"`), title "A new version is available", description "Reload to get {version} and to see what is new in it." (or "Reload to get it and to see what is new in it."), action **Reload**;
  - the summary as a paragraph and the highlights as a list;
- `#footer`: **All release notes** (`:to="releaseNotesUrl" target="_blank"`, `trailing-icon="i-lucide-external-link"`, `variant="link"`).

It is mounted once, in `DefaultLayout.vue` next to `CommandPalette`. Pages with the bare layout (sign-in, onboarding) have no footer, no command palette and no user menu, so no entry to it.

#### 6.3 Entries

- the version button of the footer (production);
- `CommandPalette.vue`, `actionItems`: **What's new** (`i-lucide-gift`, `suffix: 'v0.1.0'`, `description: 'Release notes'`, so typing "version" or "release" finds it) after **Keyboard shortcuts**, and **Reload to update** (`i-lucide-refresh-cw`) while an update is available;
- `UserMenu.vue`: **What's new** (`i-lucide-gift`) after **Keyboard shortcuts**.

So the dialog is reachable in every environment and on a phone, where the sidebar is a slideover. `i-lucide-sparkles` is the exhibition's icon, and `i-lucide-tag` would look like the `i-lucide-tags` of Annotations.

### 7. Tests

Unit (Vitest). Every expected version is built from `__APP_VERSION__`, so a release changes no test.

- `test/unit/build/app-version.test.ts` (node): `readAppVersion` of the real `package.json` and its refusals; the plugin's `define` and the meta tag of `transformIndexHtml`.
- `test/unit/boot/build.test.ts`: `buildFingerprint` and `buildVersion` of built-like documents (module script and stylesheets under `/assets/`, sorted; `modulepreload` links, `theme-init.js` and favicons left out; the dev entry; another base), and `parseBuild` of an `index.html`.
- `test/unit/utils/release-notes.test.ts`: `latestRelease.version` equals `__APP_VERSION__`, the `version` of `package.json` and both versions of `package-lock.json` (its `version` and `packages[""].version`); the date is a valid day; one to six highlights; and `docs/42for.net/platform/release-notes.md` has a section `## {version} {#v…}` for it. A release that forgets one of the places fails `npm test`.
- `test/unit/stores/app-update.test.ts` (fake timers, a stubbed `fetch`, `store.$dispose()` after each test, the visibility through a getter of `document.visibilityState` and a `visibilitychange` event): no check without a fingerprint, none at the start, one every 5 minutes, none while hidden, one when the page becomes visible after 60 seconds and not before; the request (`index.html`, `no-store`); `text/html; charset=utf-8` accepted; the same fingerprint, a network error, a `404`, a JSON answer and a page without `assets/` change nothing; another fingerprint sets `available` with its version, shows one toast (and its description with and without a new version) and stops the checks; a second `start()` does nothing; concurrent checks share one request; `vite:preloadError` runs a check; `pageFailed()`.
- `test/unit/router/chunk-errors.test.ts`: `isChunkLoadError` for each wording and not for other errors; a lazy route that fails with a newer build deployed reloads at its `href`, without the browser's prompt; without a newer build it shows "The page could not be loaded" and does not reload; a second failure within 60 seconds does not reload, after 60 seconds it does; a storage that throws does not reload; another error does nothing.
- `test/unit/components/sidebar-release.test.ts`: outside production the badge expanded and nothing in the rail; in production the version button (label, name, the dialog it opens) and the rail's icon button; **Reload** in both, outside production too, and its click.
- `test/unit/components/release-notes-dialog.test.ts`: the title, the date with and without a build, the summary and the highlights; the link (`href`, `target`); the alert with **Reload** only when an update is available.
- The command palette and the user menu: **What's new** opens the dialog; **Reload to update** only with an update.

e2e (Playwright), `test/e2e/release.spec.ts`. A production environment comes from an init script that answers `/app-config.json` with `{ "environmentName": "production" }` through the page's `fetch`, as `views.spec.ts` does: `page.route` does not see the requests that the mock's service worker passes through. The running version comes from the page's `meta[name="2s-admin-version"]`, and the fake deployed version is `99.0.0`, so a release changes no e2e test.

- production on desktop: `v{version}` in the footer instead of the environment badge; the dialog with its notes and **All release notes** (`href`, `target="_blank"`); axe on the dialog; it closes;
- production in the icon rail (a 1100 px wide window): the version's icon button opens the dialog;
- production on a phone: the version at the bottom of the navigation slideover;
- the mock environment: the `mock` badge and no version button; **What's new** in the command palette and in the user menu;
- an update: the clock installed (`page.clock.install`) before the app opens, the page's `fetch` answers `index.html` with another entry and the version `99.0.0` (`text/html; charset=utf-8`) once the test asks; after 5 minutes the toast "A new version of 2S Admin is available" with "Reload to update to 99.0.0.", and **Reload** in the footer; the toast's **Reload** reloads the page, after which no notice shows.

The visual baselines do not change: the non-production footer keeps the badge where it is, and no check runs within a screenshot. `npm run test:visual:docker` confirms it.

### 8. Documentation and CI

- `src/Platform/ui.admin/README.md`:
  - the configuration table (:161): `environmentName` "Shown in the sidebar footer; `production` shows the version there instead.";
  - a section **Releases**: the version, the release notes, the steps of section 2.3, the update notice and the reload after a chunk error;
  - the e2e list: the release spec.
- `docs/42for.net/platform/admin-ui.md`: a section **Version and what's new** before **Keyboard**: the version in the lower left corner in production, the dialog, **What's new** in the command palette and the user menu, the notice of a new version, and the reload of a page of an older version.
- `docs/42for.net/platform/release-notes.md` (new) and its sidebar entry (section 2.2).
- `.github/workflows/Platform.UI.Admin.yml`: `docs/42for.net/platform/release-notes.md` joins the `push` and `pull_request` paths, with a comment naming `test/unit/utils/release-notes.test.ts`, as the showcase data set and `project-settings.json` do. A change of that page alone then also redeploys the same bundle; its fingerprint is the same, so no notice shows. `docs/github/workflows.md:13` gets the path.

### Commits

| Commit | Checks |
| --- | --- |
| `docs(platform): plan the version, release notes and update notice of the admin UI (424-367)` | — |
| `feat(platform): show the version and what's new in the admin UI (424-367)`: the version, the release notes with their 42for.net page and test, the dialog, the footer and the entries | lint, typecheck, unit tests, `npm ci && npx vitepress build` in `docs/42for.net` |
| `feat(platform): tell the users of the admin UI about a new version (424-367)`: the store, the toast, **Reload**, the chunk recovery and the e2e spec | lint, typecheck, unit tests, e2e, visual (Docker) |
| `docs(platform): describe the version and release notes of the admin UI (424-367)`: README, `admin-ui.md`, the workflow's paths and `workflows.md` | — |
| `docs(platform): review the version, release notes and update notice of the admin UI (424-367)` | — |

### Out of scope

- **The version of Nerdbank.GitVersioning.** The deployment could compute the NBGV version of `src/Platform/ui.admin` (a full clone, .NET and `nbgv` in the deploy job) and write it to `app-config.json`. Today that is `0.1.1715-alpha` and changes with every commit of the repository, without release notes for it. The version of `package.json` changes with the notes instead. `mrepo release` and the NBGV version stay as they are.
- **Release notes of the API, `sform` and the SDKs.** The page is the admin UI's; others can get sections later.
- **Testiny cases and `UI.Admin.AutomationTests`.** A deployed target runs the production build, but the tests would depend on the deployed version and its notes. The e2e tests cover the feature on the mock build.
- **A service worker** or an automatic reload of an idle tab. The notice leaves the reload to the user, except after a failed lazy page.
