# Exhibition Playground with Demo Applications and Scenarios

## Overview

This review covers [Exhibition Playground with Demo Applications and Scenarios](../2026-12-01%20Exhibition%20Playground%20with%20Demo%20Applications%20and%20Scenarios.md) (Linear [424-361](https://linear.app/424fun/issue/424-361/create-real-exhibition-playground-for-2s-platform)), delivered in one go on the branch `feat/424-361`. The whole spec is implemented: the SPA with its wizard, the four application backends, the Director with its catalog of ten scenarios, an Aspire host, the templates and the workflow of a deployment to a resource group of its own, and the documentation. Nothing is deployed: the deployment, the WorkOS and DNS entries and the public pages are the operator's, by [the runbook](../../../Deployment/runbook-exhibition.md). The services were played once against a real local platform; the SPA has run only against its mock, whose fixtures are the services' real answers.

| Commit | Content |
| --- | --- |
| `bf34809d1` | The spec |
| `486ff662d` | `Shared`, `Apps.Shared`, the four applications, the scenario catalog and the applications' mock fixtures |
| `e5ef46976` | The Director with its tests and fixtures |
| `734e3a5c6` | `exhibition.bicep`, its modules and parameter file, two scripts, the runbook, the CORS origin |
| `dc7566b17`, `b431aa988` | `Platform.Exhibition.yml` and the two documents about workflows |
| `ab014ee7d` | The wait budget, the read pace and `live` while preparing: found by the run against a real platform |
| `972b0b7ff` | The Aspire host, the page about local development, the area's README |
| `f01ca1a7d`, `bbfaa15fd` | The documentation |
| `152abf503`, `8e935cc70` | What the review of the services, templates and workflow found |
| `10e1f0046` | The SPA, the solution entries and the item of `mrepo.json` |
| `88137b4b0` | What the review of the SPA found |

The commits are not in the order of the spec's table: the SPA was finished last, and the fixes of the reviews are commits of their own.

## What Was Done

### 1. Overview and decisions

As planned: six deployable parts under `src/Platform/Exhibition/`, and the seven decisions hold in the code.

- **The stage is the view `stage`.** The applications read it through `STORYTELLER_KEY`, the Director writes it through `Director:Stage`, and outside Development the Director refuses to start on the view `default`.
- **One stage, one scenario at a time.** One lock in the Director; a second start answers `409` `StageBusy` with the stage.
- **A scenario is data.** Ten JSON files and `_baseline.json`, embedded and validated at the start; every start restores the whole catalog.
- **No push, two speeds.** The applications read on demand, fast while the Director says the stage is live.
- **Visitors start runs, machines write.** The Director validates the visitor's token itself by the API's rules; the applications take none.

### 2. Layout

As planned, with one project more than the first draft of the layout shows and two files nobody planned:

- **Projects.** `Shared`, `Apps.Shared`, `Apps.Cad`, `Apps.Crm`, `Apps.Hr`, `Apps.Social`, `Director`, each with `src` and `test`, `Aspire.Host` and `ui`. All are in the folder `/Platform/Exhibition/` of `42.mono.slnx`; the SPA is an item of `mrepo.json`.
- **No new package** in `Directory.Packages.props`.
- **`Director/src/Scenarios/_order.json`** gives the catalog its order: embedded files come alphabetically, and the wizard plays the first scenario.
- **`Apps.Shared/test/Stage`** is an in-memory stage for tests (section 8). The test projects of the applications and the Director link it.

### 3. The application backends

**`Shared`** (`AddExhibitionService`, `UseExhibitionService`): the service defaults, forwarded headers (`X-Forwarded-For`, `ForwardLimit` 1, known proxies cleared), CORS, the rate limiter and the errors as `application/problem+json`. The pipeline has three parts more than the spec names: an exception handler, a status handler and routing stand before CORS, so every error is a problem with CORS headers. `GET /` is outside the rate limit.

**`Apps.Shared`** (`AddExhibitionApp(new CrmApp())`, `UseExhibitionApp`): an application is one class that derives from `ExhibitionApp<TSettings, TState>` and gives its name, its settings from a `ConfigurationReader`, its empty state and its actions. `StageWatch`, `TenantDirectory`, `ConfigurationSnapshots`, `SessionStore` and the common endpoints are as the spec says, with these differences:

- **A read is due at nine tenths of its interval, counted from the start of the last read.** The spec counts whole intervals. Measured against a real platform, a client that polled every 3 seconds got a read only every 6, because each second poll found the read not yet due.
- **A wait budget**, `Exhibition:Refresh:WaitBudget` (2 seconds): a request that holds an earlier snapshot answers from it when a read takes longer, and the read goes on in the background. Without it an application took 10 to 22 seconds to answer while the platform was away.
- **The intervals are `TimeSpan` texts** (`00:00:03`), one second to one hour.
- **`GET /api/app` has an optional member `choices`**, which the social application uses for its canned messages, so the SPA keeps no copy.
- **Only an action that ends `Done` starts a session.** A refusal and a wrong input leave none.
- **`read.error`** is one of four codes of the application with a fixed text, also on a stale tenant; a tenant of `cad` is stale while its JobInstance cannot be read.
- **`409` `TenantInactive`** carries `tenantStatus`.
- **A body over 16 KB or in a charset other than UTF-8** answers `400` `InvalidInput` and is not logged (from the review).

**The four applications** follow the settings tables of the spec. Each decides what the spec left open:

- **`crm`:** a category outside the list is `400`, not a refusal; the ticket counter goes on when the format changes (`BOOM-000001`, then `KABOOM-000002`); `support.*` comes from `solution.supportTier` and `solution.sla.responseMinutes`.
- **`hr`:** an employee has a `role`; `dressCode` is three texts; the alert is true from `survival.alertAfterLosses` on; `leave.totalDays` arrives as `27.0` and is written as `27`.
- **`cad`:** the result also has `part`, `kind` and `weightKg`; the weights are a table in the code, and the dehydrated boulder weighs 2 kg, so the worker ignores it at the baseline; the action has no refusal.
- **`social`:** `countdown.endsAt` is kept only when it is a time; five canned messages, one rude; a second vote moves the vote.

### 4. The Director

As planned: the catalog with its validation, the stage with one lock and no store, the run with its heal, hold and restore, the retries, the restore of the catalog at the start with its repeat after 90 seconds, the stop, the record of every write through a `DelegatingHandler`, the endpoints and the visitors' tokens by the API's rules, with the keys from the bare key set of WorkOS.

Differences worth knowing:

- **`live` is also true while the stage prepares and for 60 seconds after.** After a restart the applications otherwise noticed the Director's restore only at idle speed (19.8 seconds measured).
- **The record of a refused step** carries the platform's sentence and the first error of the schema: "… #/hr.survivalTracking.livesPerEmployee: NumberTooBig". The platform gives a path and a kind, not a sentence.
- **A step without an answer** is recorded with status `0` and the code `Timeout`, `Unreachable` or `Failed`.
- **A failed run** has an error `{ step, code, message }` with six codes of the Director. A run whose heal fails ends without a step sent.
- **The catalog's rules go beyond 4.1:** unknown members are refused, an admin path cannot leave its place or lead to the versions page, and what a `Refused` step writes must be covered by the restore of another step.
- **The holds** are 45, 60 and 90 seconds, not 60 everywhere: `hang-time` needs room for an anvil that hangs 8 seconds.
- **Refused tokens** are one line a minute in the log, not one each (from the review).
- **The limits are no bound across restarts**, as the spec says; under the Aspire host they are set to 1000, because open mode makes every caller one visitor.

### 5. The SPA

`src/Platform/Exhibition/ui`, on the admin UI's stack and versions (the lockfile resolves the same versions), without telemetry.

- **Configuration and session** as planned. The app mounts at once; the sign-in boots behind it; a `401` or a failed refresh signs out with a notice and never redirects, and the session is then ended at AuthKit too. The return path through a sign-in goes through `safeReturnTo`, which also refuses a path that turns protocol-relative after normalization.
- **The wizard** has its five steps. The last one holds the catalog and plays `kaboom` in place with the player. **A deviation:** a signed-in visitor who has not joined is sent to step 3, not step 2, when Start needs the membership.
- **The applications** share one shell (`AppShell`, `useAppPage`): the tenant switcher, the band in the Company's color with black or white text by contrast, "What the platform says" with the marks of changed values, the configuration as read, the links to the admin UI, the pause. Each page shows which setting decides what: BoomDesk's ticket desk, ToonDayHR's roster with hearts and its leave desk, LooneyCAD's ledge as an SVG scene that plays the simulation, ScorpioSlack's channel with the countdown, the stickers and the poll.
- **The player** shows the script with the exact call and its answer, the effect as cards of the affected tenants with their marks (waiting, noticed after N s, back at the baseline, has not noticed yet, untouched), the hold's countdown, **Put it back**, a busy stage, the Director's refusals in its own words, and two tabs on a phone.
- **Polling** is every 10 seconds, and every 3 while the stage is live; it stops when the page is hidden, on **Pause updates** and after 3 minutes without input.
- **Mock mode** answers from fixtures that the .NET tests write: the Director's `scenarios.json` and `stage.json`, and per application `{app}.tenants.json` and `{app}.app.json` (the last four are an addition). The .NET tests fail when a file differs from the service's real answer; a Vitest test parses each with the SPA's schemas.
- **Accessibility.** axe on every screen in light and dark, at 1440 and 390 pixels; one live region with one sentence per poll and application; a title and the focus per page; a still form of every animation. Two looks of Nuxt UI are overridden because the defaults measured under WCAG: the hover of a solid primary button in the dark theme (4.1:1) and the keyboard's focus ring (about 1.5:1).

### 6. Local development

`src/Platform/Exhibition/Aspire.Host` runs the five services on their fixed ports, each with its own machine, and the SPA on 5183, on a third set of dashboard ports. It builds the TypeScript SDK itself when its `dist` is missing, so it also starts on a clean clone. `docs/Platform/Exhibition/local-development.md` has the steps, including the ones that the run against a real platform proved: both views seeded with `--public-pairs-only`, four restricted readers and a writer.

### 7. Deployment

As planned: `exhibition.bicep` with `parameters/prod.exhibition.bicepparam`, five new modules, `exhibitionResourceNames` and `exhibitionResourceTags` in `naming.bicep`, the scripts `New-MachineFederationApplication.ps1` and `Set-ExhibitionGitHubEnvironment.ps1`, `additionalCorsOrigins` in the platform's template, and `Platform.Exhibition.yml`.

- **The template** has one parameter more, `additionalApplicationSettings` (a lever for the refresh intervals), and writes a second CORS origin, the Static Web App's default host name. It refuses the view `default`, a missing audience and a missing initial image before anything is written.
- **The workflow** builds images only after the checks pass, also on a run by hand. The deployment takes the SPA's checked `dist` from an artifact instead of building it in the job that holds the Azure sign-in, updates the four applications and then the Director, checks `GET /` of each, rolls back the service that fails and stops there.
- **The runbook** has the twelve steps, the acceptance checks, the first week, the levers and the way back, and says at its top what is not verified.

### 8. Tests and verification

| Check | Result |
| --- | --- |
| `dotnet test --project` for `Shared`, `Apps.Shared`, `Apps.Cad`, `Apps.Crm`, `Apps.Hr`, `Apps.Social`, `Director` | 150, 363, 112, 73, 114, 156 and 269 tests passed: 1,237 |
| `dotnet build` of the Aspire host | Succeeded |
| The SPA: `npm run lint`, `npm run typecheck`, `npm test` | Clean; 1,270 tests in 59 files passed |
| The SPA: `npm run build`, `npm run build:e2e`, `npm run test:e2e` | 374 tests on desktop and phone: 372 passed, 2 skipped by design. Two of five full runs had one failure each, a refused connection to the preview server under 12 workers; the cause was not found |
| The production build behind its real CSP | No violation, no request to a third party, no trace of the mock |
| `az bicep build` of the three entry points, `build-params` of the three parameter files | No error, no warning |
| PSScriptAnalyzer on the scripts | No error; two warnings of the kind the model script has |
| `Platform.Exhibition.yml` on pull request 236, its first run | The three check jobs passed on Linux: the seven .NET test projects, the SPA's lint, type check, unit tests and build, and its Playwright suite in the container. `images` and `deploy` were skipped, as planned |
| The services against a real local platform | Passed: below |

**The in-memory stage.** `ExhibitStage` loads the files of `exhibit` and resolves with the platform's own merge and binding code; only the walk over the ancestors is written again. It equals the two resolved documents printed in the data set's spec, and its effective documents equal two documents read from the production exhibition (three read-only calls through the 2S MCP server; the documents are committed as recordings). Every scenario is played on it by the tests of the Director and of each application.

**Against a real local platform.** An isolated Cosmos DB emulator and Azurite in containers, the Debug API, both views seeded, five API-key machines, the five services:

- **Restricted readers work.** Each application listed its tenants and read their resolved configurations with a reader restricted to its Solution.
- **The fixtures are true.** The real answers equal the nine committed fixtures apart from times and tags.
- **All ten scenarios** applied, were seen by the applications and were restored; the real schema refused 10 lives with `409`. The view `default` stayed exactly as seeded, and each configuration run added exactly two versions.
- **Measured.** One refresh costs 6, 9, 11 and 7 requests for `cad`, `crm`, `hr` and `social`. With every application polled, 0.73 requests a second idle and 7.7 live, before the read pace changed; the pace raises both by a ninth.
- **Four findings became code** (commit `ab014ee7d`): the wait budget, the read pace, `live` while preparing, and the limits under the Aspire host. They are covered by unit tests; the run was not repeated after them.

### 9. Documentation

As planned: `exhibition.md`, `scenarios.md` and `local-development.md` under `docs/Platform/Exhibition/`, the runbook, the README of the area and of the SPA, and the updates of `access.md`, `data-sets.md`, the README of `exhibit`, `decisions.md`, `runbook-azure-production.md`, the Deployment README, the admin UI's WorkOS checklist, `development.md`, the two documents about workflows and `CLAUDE.md`. The public pages are untouched; the last step of the runbook names them. `exhibition.md` says where the code differs from the spec.

### 10. Security review

The claims of the spec's section 10 hold in the code, with what the reviews added:

- **The token** goes to the 2S API and to the Director's two `POST` routes only; the reviewer saw this on the wire in the mock.
- **The applications** read only keys of their directory, so a caller chooses neither the keys nor a body; a platform failure reaches a caller as a code and a fixed text.
- **The browser session** in `localStorage` on a second origin is left as an open decision in `decisions.md` and as the go-live gate of the runbook.
- **The deployment application** is the exhibition's own; the platform's deployment identity gets no credential for the new environment.

### 11. Delivery

One pull request, as planned. Every subject ends with `(424-361)`.

## Deviations from the spec

| Spec | Done | Why |
| --- | --- | --- |
| A read at most once per interval | Due at nine tenths, from the start of the last read; a wait budget of 2 seconds | Measured against a real platform |
| `live` from a run until 60 seconds after | Also while the stage prepares and 60 seconds after | The same run |
| `AddExhibitionApp(solution)` | Takes the application's object | The types of settings and state come from it |
| The members of `GET /api/app` | One more, `choices` | The SPA needs the canned messages |
| The first action creates a session | Only an action that ends `Done` | A refusal changes nothing, so it starts nothing |
| The catalog's files and rules | `_order.json`; more rules; holds of 45, 60 and 90 | The order, typos, and an anvil that hangs 8 seconds |
| The record carries the platform's `Message` | With the first error of the schema | The sentence alone teaches nothing |
| Three kinds of fixture | Also `{app}.app.json`; the checks compare documents | The mock answers `GET /api/app` too |
| A run by hand always builds images; the deploy job builds the SPA | Images after the checks; the SPA from an artifact | No `npm ci` in the job that can sign in to Azure |
| Start sends a visitor to step 2 | A signed-in visitor who has not joined goes to step 3 | Step 2 had nothing for them to do |
| "Across restarts two bounds hold" | Only one run at a time holds | A restart also resets the time between two starts |
| `"authApiHostname": ""` in `app-config.json` | The member is left out | As the admin UI's deploy step writes it |

## From the reviews

- **The spec** was read by five critics before it was committed (the platform, security, deployment, the front end, consistency), each followed by a skeptic. All 58 findings held and went into the spec: among them the two AppUsages that expire in 2027 (the baseline), the two read speeds, the session states of the SPA, the baseline values of an effect, and the order of the operator's steps.
- **The services, templates and workflow** were read by four reviewers. Of 12 findings 9 held. Five are fixed in code (commit `152abf503`): a body the services cannot read, the one moment of an action, and the refused tokens in the log. Four are in the runbook (commit `8e935cc70`).
- **The SPA** was read by three reviewers. Of 20 findings 16 held and are fixed (commit `88137b4b0`): among them the dead sign-in buttons after Back from AuthKit, a limit of one scenario that closed Start for all ten, and pages that were silent for a screen reader.

## For the owner

- **The federated machines will likely be refused today.** A token of a managed identity is expected to live 86,700 seconds (Entra dates `iat` five minutes back), and the API takes at most 86,400 (`FederationValidation.MaxTokenLifetimeSeconds`). The runbook stops at step 7 until that bound is raised. The number is an inference; no real token was decoded. This change does not touch the bound: it is a security setting of the platform. The reviewers' list of what to change is in the runbook's step 6 and 7.
- **The browser session.** Before a public page links to the playground: the custom AuthKit domain (424-247), or the acceptance in `decisions.md` extended to visitors. The entry is open there.
- **The stage is a view of its own**, not `default`. If the scenarios should play in `default` after all, it is one setting per service; the Director would need its guard removed.
- **The applications are open to everyone**; only a run needs a sign-in.
- **The admin UI's `safeReturnTo`** has the gap that the SPA's copy had: `/.//host` becomes `//host`. It is not changed here, and it is where the value reaches a link (`login.vue`).
- **`additionalApplicationSettings`** reaches the four applications only; a limit of the Director set by hand is removed by the next run of the template.
- **Pull request #228** edits `CLAUDE.md`, `data-sets.md` and the README of `exhibit` too. This change adds its paragraphs beside; the second merge is a rebase.
- **Stale sentences seen and left:** `data-sets.md` still names production's exhibition `exhibition` / `exhibition`; `development.md` and `runbook-azure-production.md` say that the seed brings no key/value pairs.

## Not verified

- Anything in Azure: the templates against a subscription, the images and the deployment job of the workflow (only its checks have run), the Static Web App, the ingress and its `X-Forwarded-For`.
- Federated credentials, a visitor's real token, a real sign-in or join from the SPA, and the SPA against real services. The run against a real platform used API keys and the Director's open mode.
- Linux beyond the workflow's checks: the run against a real platform was on Windows.
- A screen reader, and browsers other than Chromium.
- Request units: the emulator that was used charges none.
- The restore at a graceful stop of the Director; only a kill was tried.
