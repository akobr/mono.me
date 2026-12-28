# 2S Exhibition SPA

The front door of the exhibition playground: a wizard that takes a visitor from nothing to a member of the exhibition, then the four applications of Fourth Wall Software, then the scenarios. It is open to everyone: only joining the exhibition and starting a scenario need an account.

- **Stack:** the admin UI's, at the same versions: Vue 3.5 + TypeScript, Vite, Vue Router 5 (file-based, typed routes), Nuxt UI 4 (through its Vite plugin, `primary: 'purple'`, `neutral: 'zinc'`), Pinia, TanStack Query for Vue, Zod 4.
- **2S API:** the generated SDK [`@42for.net/2splatform.sdk`](../../Storyteller/sdk.typescript/README.md), for four calls only: the discovery, the account, the exhibition and its join.
- **Sign-in:** WorkOS AuthKit (`@workos-inc/authkit-js`), with the admin UI's WorkOS application.
- **No telemetry:** no Sentry, no PostHog, no third-party script.
- **Spec:** [Exhibition Playground with Demo Applications and Scenarios](../../../../docs/Platform/Exhibition/specs/2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md), section 5.

## Getting started

The npm package lives in `src/`. Node 22.18 or newer is required; Node 24 LTS is pinned in `src/.nvmrc`.

```bash
# the SDK is a file: dependency and is installed as a packed copy (src/.npmrc install-links=true)
cd src/Platform/Storyteller/sdk.typescript/src && npm run prepare:local   # npm ci + npm run build, when needed
cd ../../../Exhibition/ui/src && npm run prepare:local                     # npm ci, or a reinstall of a rebuilt SDK

npm run dev:mock   # http://localhost:5184, no backend at all: MSW answers in the browser, a fake visitor signs in
npm run dev        # http://localhost:5183, the real 2S API, AuthKit, Director and applications of .env.development
```

The exhibition's Aspire host (`dotnet run --project src/Platform/Exhibition/Aspire.Host/src`, after the platform's host) runs the Director, the four applications and this app together: it installs through `npm run prepare:local` and starts `npm run dev:aspire` on port 5183 with the `VITE_*` variables of the six services. [Local development](../../../../docs/Platform/Exhibition/local-development.md) has what a developer sets up once.

`prepare:local` keeps a stamp of what it installed and skips what is up to date (`--force` redoes everything); the plain `npm ci` works as well. After a change of the SDK, rebuild it and run `npm run prepare:local` in both folders.

| Script | Command |
| --- | --- |
| `dev` | Vite dev server on port 5183 against the backends in `.env.development` / `.env.local` |
| `dev:mock` | `build/dev-mock.ts`: Vite in the `e2e` mode on port 5184 with the mock (`app/mock`); `-- --state=<name>` picks the state it starts in |
| `dev:aspire` | Vite without a fixed port; the exhibition's Aspire host passes `--port 5183` |
| `prepare:local` | Installs the packages when the lockfile or the built SDK changed |
| `build` | `vue-tsc --build` and `vite build` → `dist/` |
| `build:e2e` | Build with the mock, for Playwright |
| `typecheck` | `vue-tsc --build` |
| `lint` / `lint:fix` | oxlint, then ESLint |
| `test` | Vitest (happy-dom) |
| `test:e2e` | Playwright flows and axe checks, desktop 1440×900 and mobile 390×844, against the e2e build on port 4184; with `E2E_BASE_URL`, against a server that runs already |
| `format` | Prettier. `app/mock/fixtures` is left out (`.prettierignore`): the .NET tests own the layout of those files |

`dotnet build` builds `exhibition.ui.esproj` without Node. Pass `-p:BuildJavaScript=true` to run `npm install` and `npm run build` as well.

**Ports:** 5183 (`dev`, also the origin WorkOS staging must know), 5184 (`dev:mock`), 4184 (the preview of the e2e tests). The backends of local development: the 2S API on 7071, the admin UI on 5173, the Director on 5360, `cad` 5361, `crm` 5362, `hr` 5363, `social` 5364.

**Node 26:** Vitest prints `ExperimentalWarning: localStorage is not available` there, once per worker. The tests pass all the same; `NODE_OPTIONS=--no-experimental-webstorage npm test` runs them without the warning, and is the fix if `localStorage` ever misbehaves in a test.

## Configuration

One build serves every environment. At start-up the app reads `/app-config.json` (written by the deployment) and falls back to the `VITE_*` variables (`.env.development`, `.env.e2e`, `.env.local`):

| `app-config.json` | Variable | Meaning |
| --- | --- | --- |
| `apiBaseUrl` | `VITE_API_BASE_URL` | The root of the 2S API including `/api` |
| `authApiHostname` | `VITE_AUTH_API_HOSTNAME` | Custom AuthKit domain. Required on every host except localhost, unless `authLocalStorageSession` opts in |
| `authLocalStorageSession` | `VITE_AUTH_LOCAL_STORAGE_SESSION` (`true`) | A deployed host without a custom AuthKit domain: the refresh token lives in `localStorage` (a stopgap, see the go-live gate of the spec) |
| `adminUrl` | `VITE_ADMIN_URL` | The admin UI, for links only |
| `directorUrl` | `VITE_DIRECTOR_URL` | The Director |
| `apps.cad`, `apps.crm`, `apps.hr`, `apps.social` | `VITE_APP_CAD_URL`, `VITE_APP_CRM_URL`, `VITE_APP_HR_URL`, `VITE_APP_SOCIAL_URL` | The four application backends |
| `environmentName` | `VITE_ENVIRONMENT_NAME` | The name of the environment |

- **Required:** the API, the admin UI, the Director and the four applications. When one is missing, the app shows "The exhibition is not set up" with the missing members instead of its pages.
- **No trailing slash:** every address is kept without one.
- **Relative values** (`/api`, `/mock/director`) mean the app's own origin. They are allowed in development and in the mock only; a deployed build refuses them.
- **In code:** `getAppConfig()` of `app/boot/app-config.ts` gives the configuration anywhere; the pages render only with one.

**The deploy step** runs `node build/write-environment-config.ts` in the package folder after the build (Node 24 runs TypeScript). It takes the same names without `VITE_` (`API_BASE_URL`, `AUTH_API_HOSTNAME`, `AUTH_LOCAL_STORAGE_SESSION`, `ADMIN_URL`, `DIRECTOR_URL`, `APP_CAD_URL`, `APP_CRM_URL`, `APP_HR_URL`, `APP_SOCIAL_URL`, `ENVIRONMENT_NAME`), writes `dist/app-config.json` and fills the placeholders of the CSP in `dist/staticwebapp.config.json`: `__API_ORIGIN__`, `__DIRECTOR_ORIGIN__`, `__APP_CAD_ORIGIN__`, `__APP_CRM_ORIGIN__`, `__APP_HR_ORIGIN__`, `__APP_SOCIAL_ORIGIN__` and `__AUTH_HOSTNAME__`. Every address must be an absolute `https` URL, or the step fails and names the variable. `connect-src` allows the six backends and AuthKit and nothing else; `script-src` stays `'self'`. Playwright serves `vite preview` without the CSP, so `test/unit/build/` pins the policy, the file and the script.

**WorkOS** needs three entries per environment for the origin of the SPA, in the admin UI's application: the redirect URI `<origin>/callback`, the sign-out URI `<origin>/` and the CORS origin `<origin>` (Staging: `http://localhost:5183`). The origin must also be in the CORS settings of the 2S API.

## What is where

```
src/
├── build/                 # dev-mock + mock-state (npm run dev:mock), environment-config + write-environment-config
│                          #   (the deploy step), prepare-local, sdk-freshness, mock-service-worker
├── public/                # app-config.json ({}), staticwebapp.config.json (headers, CSP), theme-init.js, favicons
├── app/
│   ├── main.ts            # app-config → mount → the sign-in boots in the background
│   ├── App.vue            # the layout around the pages, or "The exhibition is not set up"
│   ├── boot/              # app-config, auth (AuthKit), api (the SDK fetcher), query (the QueryClient)
│   ├── api/               # the clients of the applications and the Director, their Zod schemas, the one error
│   ├── stores/            # session (below), banners, activity (the pause), app-feeds (the tenants of an
│   │                      #   application), stage, scenarios, announcer (the live region of the changes)
│   ├── composables/       # useAppPage, useAppTenants, useStage, useScenarioEffects, useTick
│   ├── router/            # the router; no guard, every page is open. page-title: a title per page, and the
│   │                      #   focus on the page when it changed
│   ├── layouts/           # DefaultLayout: header, banners, the live region, page, footer
│   ├── pages/             # file-based routes: / (the wizard), /callback, /apps, /apps/[app], /scenarios,
│   │                      #   /scenarios/[id], and the page that is not found
│   ├── components/        # auto-imported: shell/ (header, footer, banners, the live region), common/ (the
│   │                      #   empty, error and loading states), wizard/ (a component per step, and WizardSignUp:
│   │                      #   the question of a join that creates the account), apps/ (AppShell
│   │                      #   with its parts in shell/, AppPanel, ActNotice, BrandFill, TenantEffectCard, AppCard,
│   │                      #   and a folder per application: cad/, crm/, hr/, social/), scenarios/ (the catalog and
│   │                      #   the player)
│   ├── mock/              # the mock of the e2e mode: state, auth, registry, apps + stage (the mock applications
│   │                      #   and Director), fixtures/ (the real answers of the backends), modules/
│   └── utils/             # wizard (every text and link of the wizard), agreements (the line below the join
│                          #   and what the join sends), apps (the four applications),
│                          #   admin-links, return-to, errors, changes (two polls compared), effects (an effect
│                          #   read from a tenant), brand (the brand fill), tenants, values, shell-texts,
│                          #   app-session, server-clock
└── test/                  # unit/ (Vitest, a folder per folder of app/), e2e/ (Playwright: a spec per area and
                           #   support.ts), setup, helpers, backends (a fetch of the test's own), mock-backends
                           #   (the mock in msw/node), answers (answers from the fixtures)
```

### The session

`useSessionStore()` (`app/stores/session.ts`) is the sign-in of the visitor. The app mounts at once; the sign-in boots behind it (the discovery `GET v1/auth/configuration`, then the AuthKit client), and the pages work while it boots and when it fails.

| Member | Meaning |
| --- | --- |
| `status` | `loading`, `unavailable` (the API or AuthKit failed; `retry()`), `signedOut`, `signedIn` |
| `isSignedIn`, `user` | Whether somebody is signed in, and their name, email and picture |
| `membership`, `isMember` | Of a signed-in person: `missing` (no account yet), `notMember`, `member`; `unknown` otherwise |
| `exhibition`, `exhibitionState` | The organization, project and description as the API offers them; `offered`, `closed` (its 404), `loading`, `error` |
| `agreements`, `agreementsState`, `agreementsError` | The current agreements of the deployment, read only for a person without an account: `ready`, `none` (its `404`: the deployment asks for none), `loading`, `error`; `unknown` for everyone else |
| `asksAgreements` | The account is missing and the deployment has agreements: the exhibition step asks how the person signs up |
| `loadAgreements(force?)` | `GET v1/access/agreements`, once; forced, it reads again and keeps what it has when that fails, with the failure in `agreementsError` |
| `canStart` | Signed in, and a member while the exhibition is offered: who may start a run |
| `getAccessToken()` | The token of the signed-in person, for the Director's two `POST` routes; `undefined` for a visitor |
| `adminLinks`, `adminLinkTo(path, view?)`, `adminHome` | Links below `{adminUrl}/{organization}/{project}/{view}/`: the exhibition (`default`) and its stage |
| `setStageView(view)` | The view of the stage, once the Director named it; `stage` until then |
| `join(answer?)` | `POST v1/access/exhibition/join`, with the acceptance of the agreements while `asksAgreements`; answers `joined`, `closed` or `agreementsChanged`, throws any other failure |
| `signIn(returnTo)`, `signUp(returnTo)`, `signOut()` | Only the wizard's buttons call the first two; `signOut()` returns to `/` |
| `expire()` | The session ended: a `401` that survived a refresh. Signs out with a notice, never redirects, and ends the session at AuthKit in the background (`endSession()` of the auth service), so a reload does not sign the same person in again. Call it for a `401` of the Director too |
| `notice`, `dismissNotice()` | `sessionEnded`, which the layout shows as a banner |

- **Nothing redirects by surprise.** `getAccount()`, `getExhibition()`, `getAgreements()` and `joinExhibition()` are called only for a signed-in person. A `401` of the SDK or a failed refresh of AuthKit calls `expire()`.
- **The agreements of a new account.** A join that creates the account accepts the agreements of the deployment (`docs/Platform/Storyteller/access.md#agreements`). So the session reads them when `getAccount()` answers `404`, and for nobody else. The exhibition step then asks how the person signs up (as a business, or as a private person) and that they are at least 18, and sends nothing until both are answered. The join sends `signUpRequestOf(...)` of `app/utils/agreements.ts`: the versions that the step showed (both for a business, the Customer License Agreement for a private person), `SignedUpAs` and `AgeConfirmed: true`. The line below the button follows the answer, and its links are the API's.
  - `409 AgreementVersionsOutdated`: the versions changed while the page was open. The session reads them again and answers `agreementsChanged`; nothing was created, and the step says so and keeps the answers.
  - `400 SignUpIncomplete`: the API asks for the answers, so the account is missing, whatever the session knew. It reads the agreements when it knew of none, and the step shows the API's sentence.
  - Agreements that did not load hold the join, with **Retry**: a join would name no versions, or old ones.
  - A person who has an account is asked nothing: the API accepts nothing with their join. The admin UI asks an account that has not accepted the current versions.
  - The question and its wording repeat the admin UI's (`OnboardingSignUp.vue`, `app/utils/onboarding.ts`, `app/utils/agreements.ts`), and change with them.
- **The return of a sign-in** is a same-origin path (`safeReturnTo`, which also refuses a path that the address parser would turn into `//host`); `/callback` waits for the session and goes there. A sign-in that did not complete goes to the account step with the reason.
- **Back from AuthKit.** A browser shows the account step again from its back/forward cache, as it was when it left. The step listens to `pageshow` and frees its two buttons. Playwright switches that cache off, so only a unit test sees it.
- **A page that needs an account** sends the visitor to the wizard with itself as the target (`app/utils/wizard.ts`). Signed out: `router.push(accountStepFor(route.fullPath))`, which is `/?step=account&then=…`. Signed in without the membership: `exhibitionStepFor(route.fullPath)`, which is `/?step=exhibition&then=…`, where the join is. The wizard returns to the target once `canStart` is true.
- **Cleanup at sign-out:** `onSignOut(hook)` of the store runs a hook when the person signs out or the session ends.

### Global banners

`useBannerStore()` (`app/stores/banners.ts`) shows a line under the header of every page: `show({ id, title, description?, icon?, color?, actions? })` and `hide(id)`. Showing an id again replaces its banner in place. The session's notice is one (`session`), the pause of the updates another (`paused`), the wait of a `429` of an application a third (`limit-<app>`).

### The backends

`app/api/` is the only way to the exhibition's own backends. Every answer goes through a Zod schema, which is also the only source of its TypeScript type; a failure of any kind is one `BackendError`.

| Module | What it has |
| --- | --- |
| `api/apps.ts` | `appClient(app)`: `root()` (`GET /`, the wake-up call), `getApp()`, `getTenants()`, `getConfiguration(key)`, `postAction(key, action, body?)`. Every call carries `X-Exhibition-Session`, one GUID per tab (`utils/app-session.ts`); none carries a token |
| `api/director.ts` | `directorClient()`: `root()`, `getScenarios()` (tells the session the view of the stage), `getStage()`, `startRun(scenarioId)`, `restoreRun(runId)`. Only the two `POST` routes carry the visitor's token. A `401` is tried once more with a fresh token, then `session.expire()`; a `503` leaves the session alone; a `409` `StageBusy` carries the stage |
| `api/app-schemas.ts` | `tenantSchema` / `TenantView`, `tenantsAnswerSchema`, `appAnswerSchema`, `configurationAnswerSchema`, `actionAnswerSchema`, and the shapes an application's own schemas start from: `commonSettingsShape`, `sessionStateShape`, `isoTime` |
| `api/director-schemas.ts` | `scenarioSchema` / `Scenario`, `ScenarioStep`, `ScenarioEffect`, `stageSchema` / `StageView`, `RunView`, `RunStep`, `WriteRecord`, and the codes of the Director's problems |
| `api/errors.ts` | `BackendError`: `backend`, `status` (0 without an answer), `code` (the problem's, or `Unreachable`, `Timeout`, `InvalidAnswer`, `Failed`), `detail` (the sentence for the visitor), `retryAfterSeconds`, `tenantStatus`, `stage`. `asBackendError(error)` for a catch block |

Nothing of a backend is shown that did not go through a schema: a failure without a problem document shows a fixed text, never its body.

### Polling and the pause

- **`useActivityStore()`** says whether the exhibition may ask for updates: the page is visible, the visitor did not press **Pause updates**, and a pointer, key, wheel, scroll or touch event came in the last three minutes. A pause shows the banner `paused` with **Resume**; a hidden page goes on by itself when it shows again. `pause()`, `resume()`, `paused`, `active`.
- **`useAppTenants(app)`** gives the feed of one application for as long as the calling component lives (`useAppFeeds(apps)` for a list). The feed wakes the application (`GET /`: "waking up" from 2 s, `unreachable` after 60 s with `retry()`), then polls `GET /api/tenants` every 10 s, and every 3 s while the application or the stage says that the stage is live (a run is on, the stage is being set, or either ended less than a minute ago). It stops while paused, waits `retryAfterSeconds` at a `429` with the banner `limit-<app>`, and keeps the last good answer when a poll fails (`failure`). One feed per application is shared by every component that watches it. `feed.ready` says that the feed has an answer, which may be one of an earlier page; `feed.fresh` says that the application answered since the feed was last watched or resumed, which is what the gate of **Start** asks.
- **What changed** between two polls is in `feed.marksOf(key)`: the changed paths with the old values, for ten seconds (`utils/changes.ts`). The first poll and the first after a pause mark nothing. Each poll that changed something says one sentence in the polite live region of the layout (`ChangeAnnouncer`), such as "3 values changed in BoomDesk."
- **`useStage()`** polls `GET /api/stage` every 3 s while a component uses it, under the same pause: `stage`, `run`, `recent`, `runById(id)` (on stage, then among the recent runs), `live`, `ownRunId` (kept in `sessionStorage`), `isOwn(run)`, `start(scenarioId)`, `restore()`, `startWaitSeconds(scenarioId?)`, `serverNow()`. A `429` closes **Start** for as long as it says: `ScenarioLimit` for its scenario only, every other limit for every scenario.
- **`useScenariosStore()`** reads `GET /api/scenarios` once (`load()`) and again on demand (`reload()`): `scenarios`, `first`, `byId(id)`, `next(id)`, `adminLinkOf(entry)`. While a scenario of the catalog rests, `load()` reads again, so every page that opens asks whether the Director brought it back.
- **Time** comes from the backends: every answer has `now`, and `feed.serverNow()` and `stage.serverNow()` add what the page's steady clock measured since. `useTick()` makes a computed run again every second.

### The page of an application

Each application is one component, `components/apps/<app>/<App>App.vue`, which `/apps/[app]` renders under its heading (the name of the address is checked against the four first). The component wraps itself in `<AppShell>` and gets everything else from `useAppPage`:

```vue
<!-- app/components/apps/crm/CrmApp.vue -->
<script setup lang="ts">
import { ref } from 'vue'
import { useAppPage, type ActResult } from '@/composables/useAppPage'
import { crmSettingsSchema, crmStateSchema, ticketResultSchema, type CrmState, type TicketResult } from './crm-schemas'

const page = useAppPage('crm', { settings: crmSettingsSchema, state: crmStateSchema })
const last = ref<ActResult<TicketResult, CrmState>>()

async function open(category: string): Promise<void> {
  const outcome = await page.act('tickets', { category }, ticketResultSchema)
  last.value = outcome
  // For a screen reader: the notice and the list come into the page with their text, so they are no live region.
  page.announce(outcome, (ticket) => `Ticket ${ticket.number} filed.`)
}
</script>

<template>
  <AppShell :page="page">
    <template #default="{ settings, state, active }">
      <AppPanel title="The ticket desk" icon="i-lucide-ticket" :description="`Numbered ${settings.tickets.numberFormat}`">
        <div v-if="active" class="flex flex-wrap gap-2">
          <UButton
            v-for="category in settings.tickets.categories"
            :key="category"
            :label="category"
            :loading="page.acting.value === 'tickets'"
            @click="open(category)"
          />
        </div>
        <ActNotice class="mt-3" :result="last" />
        <ul class="mt-3 space-y-1 text-sm">
          <li v-for="ticket in state.tickets" :key="ticket.number">{{ ticket.number }} · {{ ticket.category }}</li>
        </ul>
      </AppPanel>
    </template>
  </AppShell>
</template>
```

```ts
// app/components/apps/crm/crm-schemas.ts
import { z } from 'zod'
import { commonSettingsShape, isoTime, sessionStateShape } from '@/api/app-schemas'

export const crmSettingsSchema = z.object({
  ...commonSettingsShape, // application, branding, support, features
  tickets: z.object({ prefix: z.string().optional(), numberFormat: z.string().optional(), categories: z.array(z.string()) }),
  seats: z.number().optional(),
})
export type CrmSettings = z.infer<typeof crmSettingsSchema>

const ticketSchema = z.object({ number: z.string(), category: z.string(), priority: z.string(), createdAt: isoTime })
export const crmStateSchema = z.object({ ...sessionStateShape, tickets: z.array(ticketSchema) })
export type CrmState = z.infer<typeof crmStateSchema>

export const ticketResultSchema = z.object({ number: z.string(), category: z.string(), priority: z.string() })
export type TicketResult = z.infer<typeof ticketResultSchema>
```

- **The shell draws** the tenant switcher (`?tenant=` carries the key; the first tenant by default; an unknown key falls back with a notice), the band in the Company's brand color with the tenant's title, Company, Department, Application, version and status, the time since the last read with **Pause updates**, the states of an application that wakes up, cannot be reached, has nothing to show or shows an older answer, the notice of a session that started anew, and beside the application "What the platform says", "The configuration as read", the links to the admin UI and the Solution.
- **Slots of `<AppShell>`:** `default` (`{ tenant, settings, state, active }`, typed by the page's schemas; drawn only for a tenant with settings that fit them), `inactive` (`{ tenant, status }`, in place of the shell's sentence about a tenant that is not `Active`), `aside` (`{ tenant }`, more panels in the side column).
- **`active`** is false for a tenant that is `Disabled`, `Scheduled` or `Expired`. The shell says so above the application; the page shows what there is to see and leaves its actions out.
- **`useAppPage(app, { settings, state, choices })`** returns `tenant`, `settings`, `state`, `active`, `marks` (the changed paths of the tenant, for a page that flashes its own parts), `choices` (of `GET /api/app`, by the page's schema), `acting` (the name of the action on its way), `feed`, `tenantKey`, `select(key)`, `act(action, body?, resultSchema?)` and `announce(outcome, done?)`.
- **`act` never throws.** It answers one of `{ kind: 'done', result, state }`, `{ kind: 'refused', message }` (the configuration said no: no error), `{ kind: 'inactive', message, tenantStatus }`, `{ kind: 'invalid', message }`, `{ kind: 'rateLimited', message, retryAfterSeconds }` or `{ kind: 'failed', message, error }`. The tenant's state is taken from the answer at once. `<ActNotice :result>` shows everything but `done` in one look for the four applications.
- **`announce` says the answer to a screen reader**, once, in the polite live region of the layout, which is in the page before any answer. `<ActNotice>` and a result beside a control come into the page together with their text, and such a region is skipped by some screen readers, so neither is one. An action that was not done is said as its notice shows it ("The configuration says no. …"); a done one in the sentence that `done(result)` gives, and not at all without one, for a page that has a region of its own that is always there (`crm`, the verdict of `cad`). Call it once the focus is where it stays: `hr` gives the focus back to its button first.
- **A schema that does not fit** an answer shows "This page and its application disagree" with the path, in place of the application; the shell's own parts do not depend on the page's schemas.

**How the four pages stay one product:**

- **Headings:** the page has the `h1`, the band of the tenant the `h2`, every `<AppPanel title icon description>` an `h3`; inside a panel use `h4`.
- **Cards:** every part of an application is an `<AppPanel>` (a rounded border, the title with an optional icon and line, an `actions` slot at its right). The default slot of the shell stacks its children with `space-y-4`, so a page puts its panels there side by side as siblings.
- **Columns:** the shell is one column below `lg` (1024 px) and three from there: the application takes two, the shell's panels one. A page lays out its own part for 358 px (a phone) up to about 800 px.
- **The brand color** is drawn only by `<BrandFill :color>` (a band, a badge): it checks `#RRGGBB` again and writes on it in black or white, whichever contrasts more; its slot gives `chipStyle` for a chip on the fill. Never use the color for text or a border.
- **A changed value** is marked with a word and an icon as well as a tint (`bg-primary/10 ring-1 ring-primary/40`, `i-lucide-sparkles`, "changed, was …"); color is never the only signal. `<ValuePath :path>` writes a path of the settings.
- **Texts** are plain, short and dry, in sentence case, without exclamation marks. Every value of a backend is rendered as text (`formatValue`, `boldParts` of `utils/values.ts`), never with `v-html`.
- **Icons** are literal lucide names (`i-lucide-ticket`): the icon bundle is built by scanning the source. A build scans every time; a dev server scans when it starts, so restart it after the first use of an icon, or the browser asks the Iconify API for it, which the CSP of a deployment refuses.
- **Motion:** `main.css` ends every CSS animation and transition at once under `prefers-reduced-motion`; a scene that is driven by script checks the query itself and shows its last frame.
- **Buttons:** the main action of a panel is a default `UButton`; the others are `color="neutral" variant="outline" size="sm"`. Two looks of Nuxt UI are set right once for the whole app, so no page restates them: a solid primary button keeps 85 % of its fill under the pointer (`vite.config.ts`; the default 75 % leaves its label at 4.1:1 on the dark theme), and the ring of the keyboard's focus has the accent color at full strength (`main.css`; the default quarter is about 1.5:1 against the page). The links of the header draw their ring on a `::before`, which has a rule of its own there. `test/unit/shell/theme.test.ts` and `test/unit/build/focus-ring.test.ts` pin both.
- **Long words:** a path or a JSON pointer in a sentence gets `wrap-anywhere`, so no page scrolls sideways at 320 px.

### The effect of a scenario

`useScenarioEffects(scenario, run)` wakes and watches the applications that a scenario's effects name and gives every tenant of every effect as a card: `apps`, `ready` (every application answered since the player watches it: the gate of **Start**), `groups` (one per effect, with its `effect.note` and its `cards`), `cards` and `changedCount`. `<TenantEffectCard>` draws one card: the band, the watched paths with their values now and the baseline beside a changed one, and the mark.

```vue
<li v-for="card in group.cards" :key="card.id">
  <TenantEffectCard :app="card.app" :tenant-key="card.tenantKey" :effect="card.effect" :tenant="card.tenant"
    :mark="card.mark" :answered="card.answered" :now="card.now" />
</li>
```

The marks come from each tenant's current view (`effectState(effect, tenant)` and `effectMark(...)` of `utils/effects.ts`), never from having seen a change: `idle`, `waiting`, `noticed` (with the seconds, when this tab saw it happen; a tab that was hidden or paused meanwhile has none), `late` (30 seconds after the step, with how the application last read the platform), `restoring`, `restored`, `untouched`. So a visitor who reloads, arrives during the hold or watches another visitor's run sees the same.

### The four applications

Each folder of `components/apps/` has the page (`<App>App.vue`), its parts, its schemas (`<app>-schemas.ts`: what the page reads of the settings, the state and the results) and its texts (`<app>-texts.ts`).

| Page | Panels | Actions (`POST /api/tenants/{key}/…`) |
| --- | --- | --- |
| `cad/CadApp.vue`, LooneyCAD | The ledge (an SVG scene that plays the result of a drop: the hop, the hang with a countdown, then a fall or a drift; three still pictures under `prefers-reduced-motion`), the worker, physics, anvil stock, safety gear | `simulations` |
| `crm/CrmApp.vue`, BoomDesk and LairForce CRM | The ticket desk (what the next ticket gets, a button per category, the newest ticket), your tickets, the customer of record or the ransom, threats | `tickets`, `tectonic-disruption` |
| `hr/HrApp.vue`, ToonDayHR and HammockHR | The roster with hearts (or the perks of HammockHR), the leave desk, the policy at a glance | `incidents`, `leave-requests` |
| `social/SocialApp.vue`, ScorpioSlack | The countdown, the channel with its pinned and canned messages, the team-building GIFs with their quota, the poll | `messages`, `gifs`, `poll-votes` |

- **A value beside its setting.** Every part names the path of the setting that decides it (`tickets.prefix`), so a visitor sees what a scenario will change. A value that changed is marked in place for ten seconds, with "changed, was …".
- **A refusal is an answer.** A quota that is used up or a feature that is off keeps its button; the visitor presses it and reads the application's own reason in an `<ActNotice>`.
- **A busy button is not disabled.** A button that waits for its answer has `aria-disabled` and `aria-busy`, or gets the focus back when the answer is there (`hr/hr-focus.ts`): a disabled button drops the focus of a keyboard.
- **Every answer is said once.** `hr` and `social` say each answer with `page.announce`, `hr` after the focus is back. `cad` says a drop that was done in the verdict under the scene and `crm` a ticket, a tremor and a refusal in its own region; both say everything else with `page.announce`.
- **An answer is of its moment.** `hr` marks an answer whose deciding settings changed since. `social` drops a refusal when its setting changes, and the answer of a GIF too, which quotes the quota: a frozen channel reads "No GIFs today", never "2 of 0 today".

**Adding an application** (a fifth Solution) touches these places:

1. `app/utils/apps.ts`: its name in `appNames` and its card (title, icon, what it is, who uses it, one thing to try).
2. `app/boot/app-config.ts`, `build/environment-config.ts` and `public/staticwebapp.config.json`: its address (`apps.<name>`, `VITE_APP_<NAME>_URL`, `APP_<NAME>_URL`) and its placeholder in `connect-src`, with their tests in `test/unit/boot` and `test/unit/build`.
3. `app/components/apps/<name>/<Name>App.vue` with its schemas, as above, and its entry in `app/pages/apps/[app].vue`.
4. `app/mock/fixtures/<name>.tenants.json` and `<name>.app.json`, written by the application's .NET tests (see the mock mode), their imports in `app/mock/apps.ts`, and `app/mock/modules/<name>.ts` for its actions.
5. `test/unit/apps/<name>/`, `test/e2e/<name>.spec.ts`, and a row in the table of `test/e2e/accessibility.spec.ts`.

### The scenario player

`components/scenarios/` is the catalog (`ScenarioCatalog`, `ScenarioCard`, `ScenarioStageNow`, `ScenarioLevel`) and the player (`ScenarioStage`): one component for `/scenarios/[id]` (prop `scenarioId`) and for the wizard's last step (no prop: the first scenario of the catalog, a compact catalog above it, headings one level lower).

| File | What it is |
| --- | --- |
| `player.ts` | The logic as pure functions: `playerView(...)` (the phase, why **Start** is closed, whether **Put it back** shows), `runToFollow`, `holdLeftMs`, `stepMark`, `recordFacts`, `tryLinks`, `describeProblem` |
| `useScenarioPlayer.ts` | The same tied to the stores: which run is followed, **Start**, **Put it back**, what a screen reader is told |
| `scenario-texts.ts` | Every text of the catalog and the player, the levels with their icons, the titles of the Director's refusals by code |
| `ScenarioControls.vue` | The line of the stage, **Start**, the countdown of the hold, **Put it back**, **Next scenario**, the Director's refusal |
| `ScenarioPanes.vue` | The script and the effect: two columns from 1024 px, two tabs below, the tab of the effect with the count of changed values |
| `ScenarioScript.vue`, `ScenarioStepCard.vue`, `ScenarioCall.vue` | The story, each step with its exact call (method, path, body, **Copy**), its state during a run, the answer, and the call that puts it back |
| `ScenarioEffects.vue` | The effects as groups of `<TenantEffectCard>`, with the way into each application (**Try it in …**) and **Pause updates** |
| `ScenarioAdminLinks.vue` | The scenario's `admin` entries as links to the stage in the admin UI |

- **Phases** (`data-phase` on the root): `asking`, `preparing`, `free`, `busy`, `applying`, `applied`, `restoring`, `restored`, `failed`.
- **Which run it follows.** The player keeps the id that its own **Start** returned, takes up any run of its scenario that is on stage (whoever started it) or ended less than a minute ago, and offers **Put it back** only for the id of this tab's own start.
- **Start is closed through `aria-disabled`**, never `disabled`, with the reason beside it. Without an account it leads to the account step with the page as the target; signed in without the membership it leads to the exhibition step (`player.needs`: `account` or `membership`), and the line beside it names the step.
- **A limit of the Director** closes Start with its wait. `ScenarioLimit` closes the scenario that had its share of the day; the others stay open, as the Director's sentence says.
- **A scenario that rests** shows the Director's reason and adds that the other scenarios still play, unless none does. The catalog then says that nothing can be played.
- **A run that failed** says how it left the stage: everything put back (`restoredAt`), not everything (a step was written), or no step sent.
- **A step that the platform refuses on purpose** (`outcome` `Refused`) is shown as planned, with the platform's sentence, not as a failure.
- **Try it in …** and **Open …** lead to the application's page in the same tab. The run goes on, and the player takes it up again on the way back.

## Mock mode

`npm run dev:mock` runs `build/dev-mock.ts`, which starts `vite --mode e2e` on port 5184. `app/main.ts` then starts MSW in the browser and signs in through a fake AuthKit: **Create an account** and **I have one** go through `/callback` as the real redirect does, and both make the same visitor, Wile E. Visitor. MSW answers the SDK's calls, the Director and the four applications. The mock modules are loaded through static `import.meta.env.MODE === 'e2e'` checks and dynamic imports, so production builds do not contain them. The admin UI is not mocked: its links lead to `/mock/admin/…`, where nothing lives.

### States

A state is who the visitor is to the 2S API:

| State | The mock 2S API |
| --- | --- |
| `signed-out` (default) | Nobody is signed in; the user calls answer `401` |
| `signed-in` | Signed in, no account yet (`GET v1/access/account` is `404`), the exhibition offered. The join creates the account, so the step asks for the agreements |
| `member` | Signed in, a Reader of `fourth-wall.toons-and-tyrants` |
| `closed` | Signed in, no account, the exhibition closed (`404`) |

- `?mock-state=<name>` in the address picks a state at a page load and then leaves the address. The tab keeps the state in `sessionStorage` with what the visitor did since (a sign-in, a join), so a reload continues from there.
- `npm run dev:mock -- --state=<name>` starts new tabs in a state.
- `window.exhibitionMock.setState(name)` and `.reset()` (back to the state of the launch) change it from the console or a test; load the page again afterwards.
- **The agreements** of the mock are production's: the version `0.1` of both, with the three addresses of `42for.software/legal`. A join that creates the account answers as the API does: `400 SignUpIncomplete` without `SignedUpAs` and `AgeConfirmed: true`, then `409 AgreementVersionsOutdated` for other versions, with the API's messages. The account it creates carries `SignedUpAs` and its acceptance with the path `Exhibition`.
- `window.exhibitionMock.changeAgreements(version = '0.2')` changes the current version of both agreements, as a deployment that publishes new ones: the join of a page that is open then answers `409`. `changeAgreements(null)` makes the mock ask for none (`404`); load the page again afterwards. A fresh state starts with `0.1`.
- `window.exhibitionMock.failNextJoin(status = 500)` makes the next join fail once (`409` or `500`).
- `window.exhibitionMock.platformDown(down = true)` answers `503` to every call of the mock 2S API. The app keeps the discovery for five minutes in `sessionStorage`, so remove `2s-exhibition:auth-configuration:*` there to see a sign-in that is unavailable.

### The mock applications and the mock Director

- **Fixtures.** `app/mock/fixtures/` holds the real answers of the backends: `scenarios.json` and `stage.json` of the Director, `{app}.tenants.json` and `{app}.app.json` of each application, at the baseline. The .NET tests own them: `MockFixtureTests` of `Director/test` and `CatalogTests` of each `Apps.<App>/test` compare the files with what the services answer and fail when one differs. `test/unit/api/fixtures.test.ts` parses each with the SPA's schemas and fails with the path of the first mismatch, also for a member that a schema would drop. Never edit them by hand; Prettier leaves the folder alone. After a change of a backend, write them again from the repository root, then build once more:

  ```bash
  EXHIBITION_WRITE_FIXTURES=1 dotnet test --project src/Platform/Exhibition/Director/test --filter-class "*MockFixtureTests"
  EXHIBITION_WRITE_FIXTURES=1 dotnet test --project src/Platform/Exhibition/Apps.Crm/test --filter-class "*CatalogTests"   # and Apps.Cad, Apps.Hr, Apps.Social
  ```
- **The applications** (`app/mock/apps.ts`, `modules/apps.ts`) answer `GET /`, `/api/app`, `/api/tenants` and `/api/tenants/{key}/configuration` from the fixtures, with what moves laid over them: the values that a run of the mock Director set, the visitor's state per session header and tenant (in `sessionStorage`), the clock, and `live` from the mock stage. An application reads on a beat as the real ones do (every 30 s, every 3 s while the stage is live), so a changed value shows a moment after its step. The configuration is a plain document made from the settings, and says so. An unknown key is `404` `TenantNotFound`; an action on a tenant that is not `Active` is `409` `TenantInactive`.
- **The actions** of an application are registered by its page, in a file of `app/mock/modules/` of its own, as the simplified logic only. The mock does the checks of every application before it (the tenant, its status, the session header, the body) and keeps the state:

```ts
// app/mock/modules/crm.ts
import type { CrmSettings, CrmState } from '@/components/apps/crm/crm-schemas'
import { defineMockActions } from '../apps'

export default defineMockActions<CrmSettings, CrmState>('crm', {
  tickets: ({ settings, state, body, now, done, invalid }) => {
    const category = String(body.category)
    if (!settings.tickets.categories.includes(category)) {
      return invalid('A ticket takes a category: one of tickets.categories of this tenant.')
    }
    const number = `${settings.tickets.prefix}-${String(state.tickets.length + 1).padStart(6, '0')}`
    const ticket = { number, category, priority: 'normal', createdAt: now }
    return done(ticket, { ...state, tickets: [...state.tickets, ticket] })
  },
  'tectonic-disruption': ({ refused }) => refused('This desk files tickets about things that fall.'),
})
```

  The context has `tenant`, `settings` (with the values that a run changed), `state`, `body`, `now`, `setState(state)`, and the three answers `done(result, state?)` (`200` `Done`; the first one starts the session), `refused(reason)` (`200` `Refused`, the state stays) and `invalid(detail)` (`400` `InvalidInput`).
- **The Director** (`app/mock/stage.ts`, `modules/director.ts`) serves the catalog of `scenarios.json` and plays it: `POST /api/runs` answers `401` to a visitor who is signed out, `409` `StageBusy` with the stage while a run is on, and `201` with the run in `Applying`; its steps are done one after another (0.6 s each) with a record of the write (a `Refused` step answers `409` with the schema's message), then it is `Applied` until its hold ends or `POST …/restore`, then `Restoring`, `Restored`, and the first of `recent`. When a step is done the `expect` values of its effects are set on the mock tenants (`status` too), and the `baseline` values when it is put back. `live` is true until a minute after the run. A run is kept as its few facts in `sessionStorage` and everything else is worked out from the clock, so a reload keeps a run and nothing runs in the background.

| `window.exhibitionMock` | What it does |
| --- | --- |
| `startRunAsOther(scenarioId)` | Another visitor starts a scenario: a busy stage with a run that is not this tab's. Answers false when the stage is not free |
| `setHold(seconds?)` | The hold of the runs that start from now on, so a test need not wait a minute; without a value each scenario's own again |
| `failNextStart(code)` | The next start answers `TooSoon` (`429`), `PlatformUnavailable` (`503`) or `ScenarioUnavailable` (`409`), once |
| `failNextRun()` | The next run fails at its first write and is put back: `Failed`, with its error |
| `stagePreparing(on = true)` | The stage is `Preparing`; a start answers `409` `StageBusy` |
| `appAsleep(app, seconds = 5)` | The next `GET /` of the application answers that late, once: an application that wakes up |
| `appDown(app, down = true)` | Every route below `/api` of the application answers `503` |
| `appLimited(app, seconds = 5)` | The next `GET /api/tenants` of the application answers `429`, once |
| `forgetAppSessions()` | The applications forget every visitor, as after twenty quiet minutes or a restart |
| `reset()` | Back to the state of the launch; every module forgets what it keeps |

### Adding a backend to the mock

Every file of `app/mock/modules/` is a part of the mock and is picked up by itself (`app/mock/all-modules.ts`). It exports a `MockModule` as its default: MSW handlers, the methods it adds to `window.exhibitionMock`, and how it forgets what it keeps. Nothing else changes.

```ts
// app/mock/modules/director.ts
import { http, HttpResponse } from 'msw'
import { defineMockModule } from '../registry'

declare global {
  interface ExhibitionMock {
    startRunAsOther: (scenario: string) => void
  }
}

export default defineMockModule({
  handlers: [http.get('*/mock/director/api/stage', () => HttpResponse.json(stage()))],
  methods: { startRunAsOther: (scenario) => startRun(scenario, 'other') },
  reset: () => sessionStorage.removeItem('2s-exhibition:mock-stage'),
})
```

- **Handlers** match in the order of the file names. The addresses of the mock's backends are those of `.env.e2e`: `/api` (the 2S API), `/mock/director`, `/mock/cad`, `/mock/crm`, `/mock/hr`, `/mock/social`.
- **Methods** are typed by declaring them on the global `ExhibitionMock` interface, as above.
- **`reset`** runs when a state starts fresh (`?mock-state=`, `setState`, `reset`).
- **Who is signed in:** `loadMockSession()` of `app/mock/state.ts`.
- **In a unit test** the handlers run in Node: `useMockBackends()` of `test/mock-backends.ts`.

## Tests

`npm test` runs Vitest (happy-dom), `npm run test:e2e` Playwright on the mock, on a desktop (1440×900) and a phone (390×844). Both need no backend. `npm run lint` and `npm run typecheck` complete the checks of a change.

| `test/unit/` | What it holds |
| --- | --- |
| `api/` | The fixtures against the Zod schemas (also for a member that a schema would drop), the clients of the applications and the Director with their errors |
| `utils/` | The comparison of two polls and the marks (`changes`), the state and the mark of an effect read from a tenant's view (`effects`), the brand fill (at least 4.5:1 on any color), values, admin links, `safeReturnTo`, and the agreements: the line for each answer, what each capacity sends, the two field errors (`agreements`) |
| `stores/` | The session's states and its end without a redirect, the agreements (read only for a missing account, their `404` and their failure, the body of the join for each capacity, the two refusals), the activity and the pause of the polling, the feeds of the applications and the stage with a clock in the hands of the test |
| `wizard/`, `pages/`, `shell/`, `router/` | The wizard's steps and texts, the join and its failures, the question of a join that creates the account (its errors and the focus, the line for each answer, **Retry**, agreements that changed, nobody asked who has an account), the target of `?then=`, the account step after Back from the sign-in, the callback, the header and the banners, the theme's two overrides, the title of every page and the focus on a change of page. `wizard/admin-wording.test.ts` reads the admin UI's `app/utils/onboarding.ts` and `app/utils/agreements.ts`: the wizard repeats its links, its sentence about hosting and its question about the agreements, and they change together (`docs/Platform/Deployment/decisions.md`) |
| `apps/` | The shell and the compact card as components, and a folder per application: its schemas against the fixtures, its logic, its mock actions, the page on the mock, and what the page says of each answer in the live region |
| `scenarios/` | The player's logic (`player`), the catalog, and the player on the mock from **Start** to **Put it back**, with a refused step, a failed run, a busy stage and the Director's refusals. What the mock does not play is answered by the test itself (`server.use(...)`): a limit of one scenario, a catalog in which every scenario rests, a run that failed before its first write |
| `mock/` | The mock's states and handlers, its agreements with both refusals of a join and `changeAgreements`, the mock applications and a run of the mock Director |
| `boot/`, `build/` | The configuration and its error screen, the sign-in's boot, and what only a deployment would show: the CSP, the environment configuration, the deploy script run with Node, the options of `dev:mock`, the pre-bundling of the dev server, the favicon, the focus ring |

| `test/e2e/` | What it plays |
| --- | --- |
| `wizard.spec.ts` | The wizard signed out through step 3 and into an application without a sign-in or a refused call, a sign-in from the account step, the join as a business to "You are in", a join that waits for both answers and then joins a private person, agreements that change under an open page, a deployment without agreements, a failed join with **Try again**, a closed exhibition, a platform that is down, the target of `?then=`, **Sign out** |
| `navigation.spec.ts` | The header on a desktop and behind the menu of a phone, the pages with their titles, the focus on a change of page, the theme button |
| `app-shell.spec.ts` | The shell on `/apps/crm`: the switcher, the settings, the configuration, **Pause updates**, the pause after three quiet minutes (with Playwright's clock), an application that asks for a breath (`429`), one that wakes up, a value that changes, a tenant that is disabled |
| `cad.spec.ts`, `crm.spec.ts`, `hr.spec.ts`, `social.spec.ts` | Each application: its parts, every action with its refusals, the keyboard, reduced motion, and its scenarios as a visitor watches them without a reload |
| `scenarios.spec.ts` | The catalog, a run from **Start** to **Put it back** with its marks, a run that goes back by itself, the step that the platform refuses, a busy stage, the Director's refusal, the wizard's last step, the two tabs of a phone |
| `accessibility.spec.ts` | Axe (WCAG 2.1 A and AA, serious and critical) on every screen in the light and the dark theme: a table of the screens as a visitor first meets them, then the screens that something has to happen for. The other specs ask axe after each of their own states, also while `rebrand-acme` is applied. Also what axe cannot see: a solid button and a link of the header under the keyboard's focus |

`npm run test:e2e` builds the app in the `e2e` mode and serves it with `vite preview` on port 4184. Set `PLAYWRIGHT_CHANNEL=chrome` to use an installed Chrome instead of `npx playwright install chromium`. A change of the mock's stage reaches a page with its next poll, so the suite waits for real polls and takes about three minutes.

A spec that joins as a person without an account answers the question first: `joinAs(page)` of `test/e2e/support.ts` (as a business; `joinAs(page, 'As a private person')`), or `answerSignUp(page)` before its own click.

**One spec against a server that runs already.** `npm run test:e2e` builds into `dist/` and serves port 4184, so two runs at once collide. With `E2E_BASE_URL` the suite builds nothing and starts no server:

```bash
npm run dev:mock                                                             # once, http://localhost:5184
E2E_BASE_URL=http://localhost:5184 npx playwright test test/e2e/crm.spec.ts   # PowerShell: $env:E2E_BASE_URL = '…'
```

A dev server reloads its pages when a file is saved, which resets a page in the middle of a test: run a spec against it only while nobody edits. Two runs at once also share `test-results/`; give each its own folder with `--output`.

**Helpers of a unit test:**

| File | What it has |
| --- | --- |
| `test/helpers.ts` | `mountInApp(Component, { path, routes, props, stubs })` (a component in `<UApp>` with a router and Vue Query; `stubs` replace parts that have tests of their own), `settle()`, `byText()`, `bootSession(fakeAuth())` for a signed-in session, `handlers` for the four user calls of the 2S API in `msw/node` (a missing account needs `handlers.agreements()` too: without a value the deployment asks for none; `handlers.join(value, sent)` collects what each join sent), `agreements` and `refusal(status, code)` |
| `test/mock-backends.ts` | `useMockBackends(state?)` at the top of a test file: the whole mock in `msw/node` at the addresses of `mockConfig`, as in the browser; `mockHooks()` (what `window.exhibitionMock` has), `bootMockSession()` (the mock's visitor signed in to the SPA) |
| `test/backends.ts` | `fakeBackends()`: a `fetch` whose answers and timing the test writes itself (`json`, `problem`, `never`, `networkFailure`, `deferred`), for tests with fake timers |
| `test/answers.ts` | Answers made from the fixtures: `tenantsOf(app, change?)`, `tenantOf(app, key, change?)`, `scenarioOf(id)`, `catalog()`, `stageOf(change?)`, `runOf(change?)` |
| `test/fixtures.ts` | `mismatchOf(schema, answer)`: where an answer does not fit a schema, also by a member the schema would drop |

A test of a page mounts the page's component on the mock and waits for the tenant:

```ts
// test/unit/apps/crm.test.ts
import { expect, it, vi } from 'vitest'
import CrmApp from '@/components/apps/crm/CrmApp.vue'
import { byText, mountInApp } from '../../helpers'
import { useMockBackends } from '../../mock-backends'

useMockBackends()

it('numbers a ticket by the format of the tenant', async () => {
  const { host } = await mountInApp(CrmApp, { path: '/apps/crm?tenant=exe.acme.crm.rocket-skates' })
  await vi.waitFor(() => expect(host.find('[data-test="tenant-band"]').exists()).toBe(true))

  await byText(host, 'button', 'failed-to-stop')!.trigger('click')

  await vi.waitFor(() => expect(host.text()).toContain('BOOM-000001'))
})
```

**Helpers of an e2e spec** (`test/e2e/support.ts`): `openApp(page, path, state)`, `openTenant(page, app, { tenant, title, state })` (waits for the shell and the band), `appShell`, `appMain` (the application's own part), `tenantBand`, `tenantSwitcher`, `tenantLink`, `settingsPanel`, `settingRow(page, path)`, `configurationPanel`, `expectAccessible(page)` (waits for the running animations that end, then runs axe), `headerMenu`, `isMobile`, and the typed hooks of `window.exhibitionMock`. A change of the mock's stage reaches a page with its next poll, so give the expectation after it up to 20 seconds:

```ts
// test/e2e/crm.spec.ts
import { expect, test } from '@playwright/test'
import { appMain, expectAccessible, openTenant, settingRow } from './support'

test('a ticket takes the prefix that a scenario changed', async ({ page }) => {
  await openTenant(page, 'crm', { tenant: 'exe.acme.crm.rocket-skates', title: 'BoomDesk for Rocket Skates' })
  await page.evaluate(() => window.exhibitionMock!.startRunAsOther('kaboom'))
  await expect(settingRow(page, 'tickets.prefix').locator('[data-test="value"]')).toHaveText('KABOOM', { timeout: 20_000 })

  await appMain(page).getByRole('button', { name: 'failed-to-stop' }).click()

  await expect(appMain(page)).toContainText('KABOOM-000001')
  await expectAccessible(page)
})
```
