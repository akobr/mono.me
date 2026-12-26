# Admin UI Automation Tests

Browser tests of the integrated 2S Platform: the deployed admin UI (`src/Platform/ui.admin`), the real Storyteller API and the AuthKit sign-in, driven by Playwright under TUnit from `src/Platform/UI.Admin.AutomationTests` (`42.Platform.UI.Admin.AutomationTests`). The project is built on the [UI automation libraries](../../Libraries/Testing/UI.Automation/readme.md) (`42.Testing.UI.Automation.*`), which own the settings, browsers, user pool, data, artifacts, retries and reporting and document every setting; this page is what the Platform adds: its target, users, sign-in, page objects, tests, profiles, Testiny and BrowserStack use and the CI workflow. What drives the admin UI (the page objects, the data, the sign-in, the helpers and the target check) is in the shared project `42.Platform.UI.Admin.Automation`, `src/Platform/UI.Admin.Automation` ([its README](../../../src/Platform/UI.Admin.Automation/README.md)), which the [journeys](../Journeys.AutomationTests/automation-tests.md) use too; this project holds the tests, the setup, the settings and the checks.

The admin UI's own TypeScript Playwright suite (`src/Platform/ui.admin/src/test/e2e`) stays the fast, hermetic regression suite of the UI alone, against the mock API; this suite covers the integrated system.

The [tHolistic development guide](../../Libraries/Testing/UI.Automation/guide/readme.md) teaches the concepts behind this page, from the problem each one solves to a test that uses it: each section below that it explains links its chapter. The rules of this suite stay here.

Specs: [2026-10-31 UI Automation Testing Project](specs/2026-10-31%20UI%20Automation%20Testing%20Project.md) and [2026-11-02 Initial Test Cases of the Admin UI and Their Automation](specs/2026-11-02%20Initial%20Test%20Cases%20of%20the%20Admin%20UI%20and%20Their%20Automation.md) (the first 233 cases of the catalogue, the roles, modes and helpers; its reviews of Phases 1 to 4 in [`specs/reviews/`](specs/reviews/)); reviews of Phases 1, 2 and 5 (the Platform project, the CI workflow) in [`specs/reviews/`](specs/reviews/), of Phases 3 to 5 for the libraries (Testiny, BrowserStack, the target check) in [`docs/Libraries/Testing/UI.Automation/specs/reviews/`](../../Libraries/Testing/UI.Automation/specs/reviews/). [2026-11-03 No Endless Loading in the Admin UI on a Slow API](../ui.admin/specs/2026-11-03%20No%20Endless%20Loading%20in%20the%20Admin%20UI%20on%20a%20Slow%20API.md) added `Target:ApiTimeoutMs` and `Target:ApiWriteTimeoutMs`, the waits that report the UI's error state and `PurgeAutomationData` (its Phase 3; the reviews in [`docs/Platform/ui.admin/specs/reviews/`](../ui.admin/specs/reviews/)). [2026-11-15 Onboarding Wizard with EU Hosting, Security and the Exhibition](../ui.admin/specs/2026-11-15%20Onboarding%20Wizard%20with%20EU%20Hosting,%20Security%20and%20the%20Exhibition.md) added the seven cases of the onboarding wizard and `MockApi.SetExhibitionAsync` (its section 6), which made the catalogue 240 cases. [2026-11-22 Join or Leave the Exhibition After Onboarding](../ui.admin/specs/2026-11-22%20Join%20or%20Leave%20the%20Exhibition%20After%20Onboarding.md) added the five cases of joining the exhibition on the Organizations page and leaving a project on its Settings, and `MockApi.JoinExhibitionAsync` (its section 5), which made it 245 cases. [2026-12-01 Business or Private Person at Sign-up](../Storyteller/specs/2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md) (424-357) added the four cases of the question how a person signs up and of the agreements (ACC-SGN-14 to ACC-SGN-17), with `SwitchToBusinessDialog` and the card "Agreements" of `AccountPage`, which make it 249 cases.

## Run

In the guide: [02, Skipping without a target](../../Libraries/Testing/UI.Automation/guide/02-first-test.md#skipping-without-a-target), [06 Selecting and shaping runs](../../Libraries/Testing/UI.Automation/guide/06-selecting-and-shaping-runs.md).

```bash
# once: build, then install the browsers of the pinned Playwright (1.63.0)
dotnet build src/Platform/UI.Admin.AutomationTests/src
pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium firefox webkit   # Linux: install --with-deps

dotnet run --project src/Platform/UI.Admin.AutomationTests/src                                                   # without a target: every test skipped
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src                               # everything against the local admin UI, headless Chromium
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"   # the PR gate set
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Area-Access]"
UITESTS_PROFILE=mobile dotnet run --project src/Platform/UI.Admin.AutomationTests/src                            # Pixel 7 emulation
UITESTS_PROFILE=webkit,mobile dotnet run --project src/Platform/UI.Admin.AutomationTests/src                     # profiles combine, in order
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --test-parameter Execution:Seed=1383911092     # repeat a run's data
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --maximum-parallel-tests 1 --test-parameter Browser:Headless=false --test-parameter Browser:SlowMoMs=200
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --report-trx                                   # also a TRX file
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --list-tests
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Maintenance]" --test-parameter Maintenance:Purge=true   # purge earlier runs' data ("Data rules")

dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Elementary]"      # the same through dotnet test: no --
dotnet test --solution 42.mono.slnx                                                                               # with every other test of the repository
```

- **`dotnet test`**: the repository runs `dotnet test` on Microsoft.Testing.Platform (`global.json`), like TUnit, so `dotnet test --solution 42.mono.slnx` runs the suite together with the xUnit projects (skipped without a target), and `dotnet test --project src/Platform/UI.Admin.AutomationTests/src <options>` runs it alone with the options of `dotnet run`, without the `--`. TUnit's options (`--treenode-filter`, `--test-parameter`, `--maximum-parallel-tests`) only go with `--project`: the xUnit modules of the solution refuse them (exit 5). `dotnet test` prints the suite's own output only when it fails, so the `ui-automation:` lines below (the seed, the run URLs) need `dotnet run`, or `results.jsonl`.
- **Without a target** (`Target:BaseUrl` empty, the committed default) every test is skipped with a reason and the run exits `0`, so the solution's `dotnet test` passes without a running admin UI. A filter that matches nothing exits `8`.
- **The `dev` profile** (`UITESTS_PROFILE=dev`) targets the local admin UI, `http://localhost:5173` (`npm run dev` or Aspire); a run against it needs the passwords of the committed pool in the user secrets (`Users:Pool:<n>:Password`), and with nothing on the port the target check fails every test (`net::ERR_CONNECTION_REFUSED at http://localhost:5173/login`). A local API in a Debug build (the default of Aspire, `func start` and the IDEs) skips the role checks of users (`DEV_AUTH`, see [access.md](../Storyteller/access.md#roles)), so there the `Contributor` and `Reader` tests pass on what the admin UI hides or refuses by itself and on the checks of the services, which run in every build (the members and the invitations of ACC-MEM-04); a "No access" that only the role check of a route would give shows only against a Release API, such as a deployed target. The Machines page checks the role itself for that reason (ACC-MCH-08, 424-164).
- The terminal of `dotnet run` shows the session's lines prefixed `ui-automation:`: the run id, the data seed, the effective settings (secrets as `***`), the path of `plan.json`, the target check, warnings, and at the end the totals, every reporter's run URL and the path of `results.jsonl`.
- Results go to `src/Platform/UI.Admin.AutomationTests/src/bin/<configuration>/net10.0/TestResults/` (git-ignored): TUnit's HTML report (and the TRX) under `dotnet run` (under `dotnet test` they go to `TestResults/` of the current directory, or to `--results-directory`), and `artifacts/<runId>/` with `plan.json` (the tests the run selected, with their cases and constraints, written before the first test by every run that selects tests, also without a target: [the plan of a run](../../Libraries/Testing/UI.Automation/readme.md#the-plan-of-a-run)) and, with a target, `results.jsonl` and a folder per test (`Tests.Access.SignInTests/SignIn_ShowsOrganizations/`) with `failure.png`, `trace.zip` (`pwsh …/playwright.ps1 show-trace <file>`), `console.log`, and the input and output models of the attempt, `input.json` and `output.json` ([Input and output models](../../Libraries/Testing/UI.Automation/readme.md#input-and-output-models); kept for every attempt, `Output:Keep` `Always`). The target check has its own folder, `TargetCheck/CheckTarget/`.
- **Keep traces private**: a `trace.zip` holds the network log and the context's storage state, so the pool user's session cookies and tokens (never a password: the sign-in runs untraced). Do not publish traces of a deployed target; the CI workflow leaves them (every `.zip` of the results) out of its artifact.
- **Secrets in messages**: Playwright's call log of a fill or a type keeps the typed value, so a failed sign-in could carry the e-mail and the password in its message. The runtime shows the settings' secrets (the pool passwords, `BrowserStack:AccessKey`, `Reporting:Testiny:ApiKey`) as `***` in every report (`results.jsonl`, Testiny, BrowserStack's session reason) and in the `ui-automation:` log, and the pool users' e-mails as `***` in the reports; a failed sign-in throws a `SignInException` without the original exception. TUnit's console output and its TRX, HTML and JSON reports show a test's failure without these values too, the e-mails included ([Secrets in a failure](../../Libraries/Testing/UI.Automation/readme.md#secrets-in-a-failure)).
- **The credentials a dialog shows once** (a new machine's API key, a certificate's password): a failed `Expect` has the snapshot of the page in its message, so `OneTimeSecretDialog.WaitForAsync` registers them as secrets of the test before any check can fail, and every report shows them as `***`. The screenshot of a failure covers them with a box, as every element whose text holds a registered secret. The trace and a recording still show them.
- IDE: Visual Studio "Use testing platform server mode", Rider "Enable Testing Platform support", VS Code C# Dev Kit "Use Testing Platform Protocol".

## Configure

In the guide: [02, Settings layers and profiles](../../Libraries/Testing/UI.Automation/guide/02-first-test.md#settings-layers-and-profiles).

The layers, from the bottom: `testsettings.json`, `testsettings.<profile>.json` (each profile of `UITESTS_PROFILE` or `--test-parameter Profile=…`), `testsettings.local.json` (git-ignored), the user secrets of the project (`UserSecretsId` `3d07d28d-5b62-432e-9cfc-b53b6b883740`), `UITESTS_*` variables (`UITESTS_Target__BaseUrl`), `--test-parameter Section:Key=value`. The library's [settings reference](../../Libraries/Testing/UI.Automation/readme.md#settings) lists every key of `Browser`, `Execution`, `Users`, `BrowserStack` and `Reporting`; the committed `testsettings.json` sets every one of them, with these Platform values over the library's defaults: `Target:SignIn` `AuthKit`, `Browser:TimeZone` `Europe/Prague`, `BrowserStack:Project` `2S Platform - admin UI`.

The Platform's keys of `Target` (`PlatformTarget` of `UI.Admin.Automation`, read with `Settings.Bind<PlatformTarget>("Target")`; `Organization`, `Project`, `View` and `RoleProjects` and their checks come from `PlatformTargetSettings` of the shared library `42.Platform.Automation.Shared`, `src/Platform/Automation.Shared`, which the CLI's suite uses too), with their committed values:

| Key | `testsettings.json` | Meaning |
|---|---|---|
| `BaseUrl` | empty | The admin UI, e.g. `https://admin.staging.example.com` (the `dev` profile: the local dev server, `http://localhost:5173`); empty skips every test |
| `SignIn` | `AuthKit` | `AuthKit` (deployed environments) or `None` (a target that is signed in already: the mock build) |
| `Organization` / `Project` / `View` | `ui-tests` / `automation` / `default` | The pre-provisioned organization, project and view the tests work in (placeholders until the environment exists); Platform names: 2 to 63 of `a-z`, `0-9` and `-` |
| `MockScenario` | `null` | Mock build only: `?mock-scenario=<name>` (`default`, `new-user`, `invited`, `large`, `showcase`) on the first navigation of each test |
| `EmailDomain` | `example.com` | Generated e-mail addresses are `ui-tests+<slug>@<domain>` |
| `RoleProjects` | `{}` | By role (`Contributor`, `Reader`, …; not `Any`): `<org>/<project>[/<view>]` where every pool user holds exactly that role ("Users and roles") |
| `ApiTimeoutMs` | `65000` (the `mock` profile: `15000`) | How long a wait for the answer to a read may take (`App.ApiTimeoutMs`: a loaded catalog, a history, the deleted banner, a template): two reads in a row (an annotation, then its history or its deletion) at the admin UI's 30 s read timeout, plus a margin. A request that does not answer ends in the UI's error state, which the wait reports with its text, rather than in a bare test timeout; a wait that passes is not slower. `Execution:ExpectTimeoutMs` stays for everything else |
| `ApiWriteTimeoutMs` | `185000` (the `mock` profile: `15000`) | The same for a write (`App.ApiWriteTimeoutMs`: a save's toast, a created configuration; Bulk create's result waits twice as long, its deleted-key lookup and its create being two writes in a row): the admin UI gives a write 120 s, and a configuration save that timed out reads its content again (two reads at 30 s) before its toast, so the wait outlasts both and reports the UI's failure. The purge's deletes use it too |

The `Maintenance` section (`MaintenanceSettings`, read with `Settings.Bind<MaintenanceSettings>("Maintenance")`) is the purge of earlier runs' data ("Data rules"):

| Key | `testsettings.json` | Meaning |
|---|---|---|
| `Purge` | `false` | `PurgeAutomationData` runs only with `true` (`--test-parameter Maintenance:Purge=true` or `UITESTS_Maintenance__Purge=true`); never on the mock |
| `OlderThanHours` | `72` | Only the roots created, and the deleted roots deleted, more than this many hours ago (the server's UTC); at least 1, so a run working in the view meanwhile keeps its data |
| `BudgetSeconds` | `120` | No request starts after this many seconds; the next run continues |

`PlatformAutomationSetup.Validate` checks those names, the scenario name, the domain, each `Target:RoleProjects` entry, a positive `Target:ApiTimeoutMs` and `Target:ApiWriteTimeoutMs`, `Maintenance:OlderThanHours` (1 or more) and `Maintenance:BudgetSeconds` (positive), and requires a non-empty `Users:Pool`.

A `testsettings.local.json` for a deployed environment, and its secrets (from `src/Platform/UI.Admin.AutomationTests/src`):

```json
{
  "Target": { "BaseUrl": "https://admin.staging.example.com", "Organization": "ui-tests", "Project": "automation" },
  "Users": {
    "Pool": [
      { "Email": "ui-test-01@example.com", "DisplayName": "UI Test 01", "Roles": [ "Owner" ] },
      { "Email": "ui-test-02@example.com", "DisplayName": "UI Test 02", "Roles": [ "Contributor" ] }
    ]
  }
}
```

```bash
dotnet user-secrets set "Users:Pool:0:Password" "…"
dotnet user-secrets set "Users:Pool:1:Password" "…"
dotnet user-secrets set "BrowserStack:Username" "…" ; dotnet user-secrets set "BrowserStack:AccessKey" "…"   # the browserstack-* profiles
dotnet user-secrets set "Reporting:Testiny:ApiKey" "…"                                                       # the reporting-testiny profile
```

### Profiles

| Profile | What it changes |
|---|---|
| `dev` | The local admin UI on `http://localhost:5173` (`npm run dev` or Aspire), with the committed pool and the AuthKit sign-in |
| `mock` | The mock build on `http://localhost:5174` (`npm run dev:mock`), `acme` / `billing` / `default`, `SignIn` `None`, `MockScenario` `default`, `Target:RoleProjects` `Contributor` → `acme/shipping` and `Reader` → `northwind/portal`, eight placeholder pool users with the role `Owner`, and longer timeouts for the unbundled dev server (`NavigationTimeoutMs` 60000, `ExpectTimeoutMs` 15000), `Target:ApiTimeoutMs` and `Target:ApiWriteTimeoutMs` 15000 (MSW answers at once) |
| `mobile` | `Browser:Device` `Pixel 7` (412×839, scale 2.625, touch, mobile user agent; the TypeScript suite narrows it to 390×844, the same layout below 640 px) |
| `firefox` / `webkit` | `Browser:Engine` |
| `browserstack-win-chrome` | BrowserStack, Chrome `latest` on Windows 11, 1920×1080 |
| `browserstack-mac-safari` | BrowserStack, `playwright-webkit` (Safari's engine; BrowserStack runs no branded Safari for Playwright) on OS X Tahoe, the newest macOS BrowserStack lists for Playwright 1.59 to 1.63 |
| `reporting-testiny` | Reporting on, to Testiny (`Reporting:Testiny` with every key; the project id and the API key are not committed) |
| `recording` | Recording mode: a narrated video of each test (`recording.webm`) with its timeline, WebVTT captions and chapters and an SRT, `Browser:SlowMoMs` 300, `Execution:Video` `Off`; the expected results of the steps from Testiny project 1 (`Reporting:Testiny:ProjectId`, with the API key of the user secrets; reporting stays off). Its `Reporting:Testiny` section also makes Testiny the case system of the tools ("The case system" under [Narrate a test](#narrate-a-test)). The snapshots of the page in each step's output model (`Output:AriaSnapshots`, root `body`, `MaxLines` 1500, and patterns for the times, dates and random ids that change in every run: "What the outputs leave out" under [Record a test](#record-a-test)), and the seed 4711 (`Execution:Seed`), so the words of generated titles repeat. Combine it with a target: `UITESTS_PROFILE=mock,recording` |

## Users and roles

In the guide: [03, The pool of users and `[UserRole]`](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#the-pool-of-users-and-userrole).

**This suite and the journeys never run against one target at the same time.** The [journey suite](../Journeys.AutomationTests/automation-tests.md#one-suite-at-a-time-on-a-target) leases the same eight users (`ui-test-*`), so two runs at once would sign the same users in and out of each other's tests. Run one, then the other. In CI the two workflows share the concurrency group `ui-admin-automation-target`, so a run against a deployed target waits for the other one.

`Users:Pool` lists pre-provisioned users; a test leases one for its duration, so the pool bounds the parallelism (`Execution:MaxParallelTests` is lowered to the pool size). `Roles` are the user's roles in the target's organization and project. A test asks for a role with `[UserRole(Role.<role>)]` on its method (or its class), which `PlatformTest.RequiredUser` maps to the pool (`Role`, `[UserRole]` and the mapping, `PlatformRoles.RequirementOf`, are in the shared library `42.Platform.Automation.Shared`, imported globally by the project):

| `Role` | Leases | Used by |
|---|---|---|
| `Any` (no attribute) | any user | sign-in, onboarding, the agreements, the exhibition, navigation, read-only pages (43 tests) |
| `Editor` | Owner, Administrator, ContributorWithSecrets or Contributor (`PlatformTest.EditingUser`; a Reader has no create, edit or save action) | everything that creates or edits (94) |
| `Admin` | Owner or Administrator (`AdminUser`) | members, invitations, transfers, monitoring, project settings (25) |
| `Secrets` | Owner, Administrator or ContributorWithSecrets (`SecretsUser`) | secrets, imports and exports with secret values (8) |
| `Owner` | Owner | new projects and organizations, and every `[DisposableProject]` test (55) |
| `Contributor`, `Reader` | exactly that role, in the project `Target:RoleProjects` maps it to (any pool user there), else a pool user with that role in the target's project | what a Contributor (11) or a Reader (13) may and may not do |

`Target:RoleProjects` maps a role to `<org>/<project>[/<view>]` where every pool user holds exactly that role; `Routes` then points at that project. The mock profile maps `Contributor` to `acme/shipping` and `Reader` to `northwind/portal`, where Ada Lovelace holds exactly those roles; it is empty by default, so on a deployed target the pool needs a Contributor and a Reader of the target's project (or the mapping: `UITESTS_Target__RoleProjects__Reader=ui-tests/read-only`). The target check verifies each entry on `/orgs`: the project's link must name the role.

The committed `testsettings.json` holds a pool of 8 users (their e-mails and roles; the passwords go to the user secrets as `Users:Pool:<n>:Password`), enough for the default 4 parallel tests. A pool set in a higher layer (a profile such as `mock`, `testsettings.local.json`, `UITESTS_*` variables) replaces it entirely: the highest layer that sets any `Users:Pool:<n>:Email` defines the pool, and passwords of any layer apply to it by index. A lease that waits longer than `Users:LeaseTimeoutSeconds` (120 s) blocks the test (`No user of Users:Pool has role …` when none could ever match). A pool of eight suits the catalogue: 3 Owners (of the organization and the project), 1 Administrator, 1 ContributorWithSecrets, 2 Contributors and 1 Reader. The CI workflow passes six (`UITESTS_USER_0…5`) and no `Target:RoleProjects` yet, so a CI run against a deployed target needs a Contributor and a Reader among those six. When no user could ever match, a deployed target blocks the test at once (a gap of the environment), and the mock skips it with the reason.

## AuthKit checklist

In the guide: [03, Sign-in flows and the cached storage state](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#sign-in-flows-and-the-cached-storage-state).

`Target:SignIn` `AuthKit` (`AuthKitSignIn` in `src/Platform/UI.Admin.Automation/src/Access/AuthKitSignIn.cs`, on `AuthKitSignInFlow` and `AuthKitHostedPage` of the shared library `42.Platform.Automation.Shared`) signs each pool user in once per run, through `/login`, "Continue with AuthKit" and the AuthKit hosted page (Email, Continue or Continue with email, also with its "Last used" badge, Password, Sign in, WorkOS' labels; the e-mail and the password are typed, not filled, because BrowserStack can mask only a typed value in its logs), then gives the user's later tests the captured storage state; authkit-js rotates the refresh token on every page load, so the cookies and the `workos:*` local storage items of a test that ended signed in carry over to the user's next test. The AuthKit environment of the target needs, by hand:

- password authentication enabled;
- no MFA (and no other second step) for the pool users;
- verified e-mail addresses of the pool users;
- each pool user a member of the default organization and project with the roles listed in `Users:Pool`;
- the target's Redirect URI `<admin origin>/callback` and its Sign-out URI `<admin origin>/login`, set as the default one (the `dev` profile: `http://localhost:5173/callback` and `http://localhost:5173/login` in the Staging environment); without the Sign-out URI a sign-out ends on WorkOS' error page `app-homepage-url-not-found`, and cases 12, 13 and 107 fail there (the admin UI's README, "WorkOS dashboard checklist");
- the admin origin as an allowed CORS origin of the WorkOS environment (the `dev` profile: `http://localhost:5173` in the Staging environment); authkit-js calls the WorkOS API from the browser. This is separate from the CORS settings of the Function App, which also need the admin origin;
- a custom auth domain (`authApiHostname` in the deployment's `app-config.json`) on any host other than `localhost`.

The pools stay in staging, without MFA: production requires it ([MFA policy](../Storyteller/authentication.md#mfa-policy)), and the automated sign-in has no step for a second factor.

**The agreements.** When the target's API asks for agreements (`Legal:*`, [Agreements](../Storyteller/access.md#agreements)), the admin UI asks an account that has not accepted their current versions once, in a modal over the shell of the first page (**Accept the agreements**, or **Our agreements changed** after a new version). The pool users' accounts come from DbCreator without an acceptance, so they are business customers (424-357: the question asks for both agreements and sends `SignedUpAs` `Business`), and `AuthKitSignIn` accepts the question when it is open after the sign-in (`AgreementsDialog`, a page object of `UI.Admin.Automation`): the first sign-in of each pool user after a new version records the acceptance (path `SignIn`), and no test meets the modal. The acceptance waits for its write up to `Target:ApiWriteTimeoutMs`; when the dialog shows its alert instead (the API's message, or versions that changed again meanwhile), the sign-in fails with that text. Nothing needs to be done by hand. A run against an API without the settings is asked nothing.

**The step-up.** A deployed API under AuthKit needs a sign-in of at most `Auth:StepUp:MaxAge` (10 minutes by default) for secret values, role and member changes, invitations and machine credentials ([Recent sign-in](../Storyteller/authentication.md#recent-sign-in-step-up)). A pool user signs in once per run and its later tests reuse that session, whose refreshed tokens keep the time of the first sign-in. So a run longer than the window meets the step-up in those cases: the admin UI asks to **Confirm it's you** where the test expects the screen, and the test fails. Until the cached sessions sign in again on their own (a follow-up), run such cases within the window of their user's first sign-in (a filter, or fewer tests per run), or against a target API with a longer `Auth:StepUp:MaxAge`. The mock profile and the `dev` profile's Debug API are not affected by default: the mock's stale sign-in is off unless a test turns it on, and a Debug build leaves the step-up off unless `Auth:StepUp:Enabled` is set to `true` (as [development.md](../development.md) describes for trying it), in which case a long `dev` run meets it too.

## The target check

In the guide: [02, The target check](../../Libraries/Testing/UI.Automation/guide/02-first-test.md#the-target-check).

Before the first test, `PlatformAutomationSetup.CheckTargetAsync` (`PlatformTargetCheck` of `UI.Admin.Automation`, which the journeys run too) opens, as a pool user on a signed-in page, the annotations of `Target:Organization` / `Project` / `View` and waits for the catalog; for a view other than `default` it also looks for the view on the project's Views page. A good target costs one page load (about 2 s on the mock dev server), two for another view, and one more (`/orgs`) with `Target:RoleProjects`, whose entries it checks there. A bad target fails every test at once with one message, logged once, and no Testiny run is created:

| Problem | Message (after `The target check failed:`) |
|---|---|
| Organization not found | `Target:Organization 'x' was not found: it is not among the organizations of Users:Pool:0 (u-…) (acme, northwind). The organization does not exist, or the user is not a member of it or of one of its projects; …` |
| Project not found | `Target:Project 'x' was not found in organization 'acme': it is not among the projects of Users:Pool:0 (u-…) there (billing, shipping). The project does not exist, or the user has no role in it (a role in the organization does not grant one); …` |
| View not found | `Target:View 'x' was not found in acme/billing: the project's views are default, staging. Create it on the project's Views page (New view, an Administrator; …) or fix Target:View.` |
| No access | `Users:Pool:0 (u-…) has no access to acme/billing: the project is listed for the user, but its annotations show "You have no access here". …` |
| The catalog fails | `The annotations of acme/billing/default did not load for Users:Pool:0 (u-…): <the API's error>` |
| Role project not found | `Target:RoleProjects:Reader 'x/y': the project is not among the projects of Users:Pool:0 (u-…) (…); …` |
| Wrong role in a role project | `Target:RoleProjects:Reader 'acme/shipping': Users:Pool:0 (u-…) is not Reader there: its link on the organizations reads 'shipping Contributor'. …` |

The admin UI shows an organization or a project outside the user's memberships as "no access" whether it exists or not, so the check reads the user's memberships on `/orgs` to tell "not found" (which also covers a missing membership) from "no access" (listed, but the role is None). The check's screenshot, trace and console log are in `artifacts/<runId>/TargetCheck/CheckTarget/`; the message names the folder.

## The mock target

In the guide: [03, The mock target](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#the-mock-target).

The admin UI's mock build serves the API with MSW in the browser and has Ada Lovelace signed in, so the suite and its page objects run without a deployed environment (it is the mock build of the TypeScript suite, not a sign-in bypass):

```bash
# once: the TypeScript SDK, which the admin UI installs as a packed copy of its dist/ (not committed; see the admin UI's README)
(cd src/Platform/Storyteller/sdk.typescript/src && npm ci && npm run build)

(cd src/Platform/ui.admin/src && npm ci && npm run dev:mock)    # in a second terminal: http://localhost:5174
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src
UITESTS_PROFILE=mock,mobile dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"

# the bundled e2e build on 127.0.0.1:4174, as the CI workflow serves it
(cd src/Platform/ui.admin/src && VITE_MOCK_DATASET=default npm run build:e2e && npx vite preview --host 127.0.0.1 --port 4174 --strictPort)
UITESTS_PROFILE=mock UITESTS_Target__BaseUrl=http://127.0.0.1:4174 dotnet run --project src/Platform/UI.Admin.AutomationTests/src
```

`MockScenario` `default` matters: `npm run dev:mock` starts the `showcase` dataset otherwise, which has no `acme`. In the default dataset Ada is Owner of `acme` and `acme/billing`, Contributor of `acme/shipping` and Reader of `northwind/portal` (no role on `northwind`); `acme/billing` has the views `default` and `staging`, enables the credential kinds ApiKey and Federated, and gives its secrets only to federated machines. The dataset also holds the deployment's exhibition, the project `exhibition/exhibition` of Grace Hopper with a small catalog, which Ada is not a member of: in the `default` scenario the Organizations page offers to join it as a Reader (`MockApi.JoinExhibitionAsync` joins it behind the page's back, as from another tab), and once she joined, she can leave it again on its Settings, after which the page offers it again; in the scenario `new-user` (Ada signed in without an account, as `invited`) the onboarding wizard offers it; `MockApi.SetExhibitionAsync(null)` turns it off. The mock asks for the agreements, version `0.1` of both with the privacy policy, which every seeded account accepted as a business, so no scenario meets the question of the agreements; an account created by an accepted invitation accepted none and is asked once, as a business (ACC-MYI-02 accepts it), `MockApi.SetAgreementsAsync` publishes new versions and `MockApi.ForgetAgreementsAsync` empties the account's record, both shown at the next page load. The last step of onboarding asks **How do you sign up?** and the age before either way to end (`OnboardingPage.AnswerAsync`); the cases that end the wizard (ACC-SGN-06, ACC-SGN-10 and ACC-SGN-11) answer as a business, the case they had before the question. ACC-SGN-15 ends it only once both are answered, ACC-SGN-16 signs up as a private person (the CLA and the Privacy Policy, no DPA; `OnboardingPage.ChooseSignUpAsync` and `ConfirmAgeAsync` answer one at a time), ACC-SGN-17 then switches to business on the Account page (`AccountPage.OpenSwitchToBusinessAsync`, `SwitchToBusinessDialog`), and ACC-SGN-14 meets the question of new versions in the default scenario (`MockApi.SetAgreementsAsync("0.2", "0.2")` and a reload) and accepts it. As in the API, any member leaves a project on its Settings (Leave project; ACC-MEM-05 leaves `acme/shipping` as its Contributor), except its only Owner (Ada in `acme/billing`). The mock's data lives in the tab's `sessionStorage`: every test starts from the scenario's seed, and what it creates is gone with its page.

## Data rules

In the guide: [05 Test data](../../Libraries/Testing/UI.Automation/guide/05-test-data.md).

Tests create what they act on, in the target's view (or a new project in its organization), and delete nothing: the growing data set is intended load, and nothing is deleted unless a run purges the data of earlier runs (below). Every generated name carries the run id (`yyyyMMdd-HHmmss-xxxx`, `PlatformData`): slugs `at-<runId>-<kind>-<hex4>-<word>-<word>` with the kind `org`, `prj`, `view` or `mach` (organizations, projects, views, machines; e.g. `at-20261031-142233-k3x9-prj-1f2e-dolor-amet`), every generated part of an annotation key (`rst.at-<runId>-<hex4>-<word>-<word>`, cut to 40, so the missing ancestors Bulk create adds carry it too), key values `at_<runId with '_' for '-'>.<word>_<hex4>` (e.g. `at_20261031_142233_k3x9.dolor_1f2e`; a segment must not start with a digit), labels `at-<runId>-lbl-<hex4>-<word>`, titles `<words> <hex4> (at-<runId>)`, e-mails `ui-tests+at-<runId>-<hex4>-<word>-<word>@<EmailDomain>`. The 4 random hex digits before the words keep the names of a run unique after the cuts to 40 and 63 characters (Bogus has only 181 words). Search the target for `at-<runId>` and `at_<runId with '_'>` to find a run's data. The data is seeded per test from the logged session seed and the test id, so `Execution:Seed` repeats a run's data (a retry gets fresh names); the run id still differs per run. The project settings (the default time zone, the date format, the names, colors and icons of the annotation types) are saved for everyone and stay, and many tests expect the defaults of the target's project (UTC, yyyy-mm-dd, the built-in type names), so a test saves them only in a disposable project (`SettingsSharedTests`, SET-PRF-02 and 03), never in `Target:Project` or the projects of `Target:RoleProjects`.

**Purging earlier runs.** `Tests/Maintenance/AutomationDataTests.PurgeAutomationData` (category `Maintenance`, `[Serial]`: after the tests without a parallel constraint and never beside another serial test, though not ordered against a test with its own `[NotInParallel]` key; the age of the data, not the order, keeps it off a running test's data) keeps the shared view from growing without end. It is skipped unless a run sets `Maintenance:Purge=true`, and always on the mock. It acts as an Owner or Administrator of `Target:Project`, in the target's view whatever `Target:RoleProjects` maps, and works through the API with the signed-in user's own token, which it takes from the admin UI's first API request on `/orgs` (and once more from a new `/orgs` after a 401). It:

1. lists the roots `subjects` and `responsibilities` of the view named `^at-` (active or not), following the continuation tokens;
2. keeps those named like generated data (`at-<yyyyMMdd>-<HHmmss>-<xxxx>-…`) of another run and created more than `Maintenance:OlderThanHours` ago;
3. deletes them with their descendants and configurations, the subjects before the responsibilities (their descendants overlap), four at a time;
4. purges the deleted roots of the view named so and deleted more than `OlderThanHours` ago or by step 3 (a 409, restored meanwhile, is skipped);
5. starts no request after `Maintenance:BudgetSeconds`, so the next run continues, and writes what it deleted, purged, skipped and left to the test's output (`--output Detailed` of `dotnet test`, or TUnit's HTML report).

It fails, with the response or the cause, when the API refuses it (a second 401, a 403, a 5xx, a list answer other than 2xx), when a list gets no answer within `Target:ApiTimeoutMs`, when the admin UI gives no `Authorization` header (on the first `/orgs` or after a 401) and on a network error. Keys left for the next run are not a failure: by the budget, or a delete or purge without an answer within `Target:ApiWriteTimeoutMs` (it may still finish on the server). It does not touch the disposable projects and organizations (the API cannot delete a project), the key values `at_<runId>…` or the views of `Target:RoleProjects`.

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Maintenance]" --test-parameter Maintenance:Purge=true
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Maintenance]" --test-parameter Maintenance:Purge=true --test-parameter Maintenance:OlderThanHours=24
```

## The Elementary set

In the guide: [06, The Elementary set as a pull request gate](../../Libraries/Testing/UI.Automation/guide/06-selecting-and-shaping-runs.md#the-elementary-set-as-a-pull-request-gate).

`--treenode-filter "/**[Category=Elementary]"`: the case of priority Elementary (Critical) of each of the ten sections, the PR gate set; each creates what it acts on:

| Case | Test | Section | User | What it does |
|---|---|---|---|---|
| 1 | `SignInTests.SignIn_ShowsOrganizations` | Access | any | `/orgs` lists the target's organization and project, signed in |
| 5 | `ProjectTests.Project_Create_OpensSettings` | Organizations and Projects | Owner | Creates a project with a description in the organization; its Settings, opened through the navigation, show the description |
| 6 | `NavigationMenuTests.Navigation_MobileMenu_OpensPages` | Navigation | any | The sidebar (the "Open navigation" slideover below 1024 px; from 1024 to 1279 px the icon rail, expanded first) opens Configurations, Values store, Settings, Organizations and Annotations |
| 2 | `AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid` | Annotations | editing | Bulk create (the toolbar; the command palette on a phone) creates `rst.at-<runId>-…`; the grid (the list on a phone) filtered by `key:` shows it, and its detail, opened by its URL, shows the key in its identity line |
| 3 | `ConfigurationCreateTests.Configurations_SetDocument_EffectiveShowsIt` | Configurations | editing | Bulk create creates a responsibility; Create empty, a generated JSON document in the editor, save (`v2`); the Effective tab shows every value |
| 92 | `ModelingSchemaTests.Schemas_CreateAnnotationSchema_ListsVersionOne` | Modeling | editing | An annotation schema for a new responsibility, created in the schema editor, is listed with version 1 |
| 16 | `GraphOverviewTests.Graph_FocusOnCreatedTree_OpensNodeByKeyboard` | Graph | editing | The graph focused on a bulk-created tree shows its neighbourhood, and the keyboard opens a node's detail |
| 4 | `KeyValueCreateTests.KeyValues_CreateAndRead` | Key-Values | editing | A new key `at_<runId with '_' for '-'>.<word>_<hex4>` with a value; its detail shows the value and the Versions tab `v1(current)` |
| 17 | `SettingsProjectTests.Settings_OpenAsAdministrator_ShowsEverySection` | Settings | Admin | The project's Settings show every section and card to an Administrator |
| 7 | `MonitorTests.Monitor_SwitchTabs_ShowsUsageAndAudit` | Monitoring | Admin | Monitor opens on Usage, and its tabs switch to Audit and back with the `tab` query |

## The catalogue

In the guide: [07, Catalogues](../../Libraries/Testing/UI.Automation/guide/07-cases-and-test-management.md#catalogues).

The suite automates the catalogue of [2026-11-02 Initial Test Cases of the Admin UI and Their Automation](specs/2026-11-02%20Initial%20Test%20Cases%20of%20the%20Admin%20UI%20and%20Their%20Automation.md) , the seven cases of the onboarding wizard of [2026-11-15 Onboarding Wizard with EU Hosting, Security and the Exhibition](../ui.admin/specs/2026-11-15%20Onboarding%20Wizard%20with%20EU%20Hosting,%20Security%20and%20the%20Exhibition.md) the five cases of joining and leaving of [2026-11-22 Join or Leave the Exhibition After Onboarding](../ui.admin/specs/2026-11-22%20Join%20or%20Leave%20the%20Exhibition%20After%20Onboarding.md) and the four cases of the business or private person at sign-up and the agreements of [2026-12-01 Business or Private Person at Sign-up](../Storyteller/specs/2026-12-01%20Business%20or%20Private%20Person%20at%20Sign-up.md): 249 functional cases of Testiny project `2SP`, one test each. [test-cases.md](test-cases.md) lists every case with its reference, Testiny id, priority, role, mode and test. A Testiny section folder is a folder of `Tests/`, and a sub-folder is a class:

| Testiny folder | `Tests/` | `[Area]` | Classes (sub-folders) |
|---|---|---|---|
| Access | `Access` | `Access` | `SignInTests`, `MemberTests`, `InvitationTests`, `MyInvitationTests`, `MachineTests`, `MachineCertificateTests`, `FederationTests` |
| Organizations and Projects | `Projects` | `Projects` | `OrganizationTests`, `ProjectTests`, `ProjectViewTests` |
| Navigation | `Navigation` | `Navigation` | `NavigationMenuTests`, `NavigationContextSwitcherTests`, `NavigationCommandPaletteTests`, `NavigationShortcutTests`, `NavigationRoutingTests`, `NavigationDetailPanelTests` |
| Annotations | `Annotations` | `Annotations` | `AnnotationBulkCreateTests`, `AnnotationCreateTests`, `AnnotationFilterTests`, `AnnotationCatalogTests`, `AnnotationDetailTests`, `AnnotationFormTests`, `AnnotationDeleteTests`, `AnnotationRoleTests` |
| Configurations | `Configurations` | `Configurations` | `ConfigurationCreateTests`, `ConfigurationEditTests`, `ConfigurationConflictTests`, `ConfigurationSchemaFormTests`, `ConfigurationInheritanceTests`, `ConfigurationBindingTests`, `ConfigurationNavigationTests`, `ConfigurationRoleTests` |
| Modeling | `Modeling` | `Modeling` | `ModelingTabsTests`, `ModelingSchemaTests`, `ModelingTemplateTests`, `ModelingExportImportTests`, `ModelingDeletedTests`, `ModelingCompareTests` |
| Graph | `Graph` | `Graph` | `GraphOverviewTests`, `GraphLegendTests`, `GraphFocusTests`, `GraphToolbarTests`, `GraphNodeDetailTests`, `GraphCreateTests`, `GraphMemoryTests` |
| Key-Values | `KeyValues` | `KeyValues` | `KeyValueCreateTests`, `KeyValueDetailTests`, `KeyValueSecretTests`, `KeyValueVersionTests`, `KeyValueListTests`, `KeyValueLifecycleTests`, `KeyValueImportExportTests`, `KeyValueRoleTests` |
| Settings | `Settings` | `Settings` | `SettingsProjectTests`, `SettingsSharedTests`, `SettingsPreferencesTests`, `SettingsMachineAuthenticationTests`, `SettingsSecretsPolicyTests`, `SettingsKeysRecipientsTests` |
| Monitoring | `Monitoring` | `Monitoring` | `MonitorTests`, `MonitorAuditTests` |

`SignInTests` is one class in three files: the ten cases of the onboarding wizard (ACC-SGN-06 to ACC-SGN-13, ACC-SGN-15 and ACC-SGN-16) are in `SignInTests.Onboarding.cs`, the two of the agreements (ACC-SGN-14 and ACC-SGN-17) in `SignInTests.Agreements.cs`. `Tests/Maintenance` (`AutomationDataTests.PurgeAutomationData`) is housekeeping, not a case: no Testiny folder, no `[Area]` and no `[TestCase]` ("Data rules").

The mode of a case decides where its test runs:

| Mode | Attribute | Runs | Cases |
|---|---|---|---|
| B | (none) | on the mock and on a deployed target (every case that is not M), desktop and phone | 227 (164 with no other letter) |
| D | `[DesktopOnly]` (category `DesktopOnly`) | from 1024 px; skipped before its lease below (the `mobile` profile) | 18 |
| Ph | `[PhoneOnly]` (category `PhoneOnly`) | below 640 px; skipped before its lease from 640 px | 3 |
| M | `[MockOnly("<why>")]` | on the mock only (another mock scenario, its seed data, a `window.storytellerMock` hook, or a change a deployed target's pool users must not get, such as leaving a project); skipped at registration on a deployed target | 22 |
| P | `[DisposableProject]` (category `DisposableProject`) | creates its own project in `Target:Organization` (`CreateDisposableProjectAsync`, an Owner) for project-wide changes, such as the project settings | 49 |

The combinations are 164 B, 42 B,P, 11 B,D, 7 B,D,P, 3 B,Ph and 22 M; the 7 B,D,P tests count under both D and P. So a full run on the mock skips the 3 Ph tests on desktop and the 18 D tests on `mobile`; a deployed target also skips the 22 M tests. On a deployed target the P tests leave their projects in the organization (49 per desktop run, 42 per phone run); leave them out with `--treenode-filter "/**[Category!=DisposableProject]"`. Two more tests create lasting data in the organization outside that category: `OrganizationTests.Organization_Create_ListsItWithFirstProject` (an organization with its first project) and the Elementary `ProjectTests.Project_Create_OpensSettings` (a project). The Graph's whole-view checks skip once the target view holds more than 20,000 annotations, where the admin UI disables Show everything; the Export & Import tests run one at a time, because the API allows three active view transfers per project.

```bash
# the whole catalogue against the mock e2e build, desktop and phone
UITESTS_PROFILE=mock UITESTS_Target__BaseUrl=http://127.0.0.1:4174 dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**"
UITESTS_PROFILE=mock,mobile UITESTS_Target__BaseUrl=http://127.0.0.1:4174 dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**"
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Area-Modeling]"     # one section
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/MachineTests/*"            # one sub-folder
```

The tests use these helpers of `PlatformTest` besides the page objects: `CreateDisposableProjectAsync()` (through the shared step `OrganizationSteps.CreateDisposableProjectAsync` of `Automation.Shared`, with the organization overview as its surface, `OverviewProjectCreator` of `UI.Admin.Automation`; it refuses a user who is no Owner of `Target:Organization`, the report's property `disposableProject` names the key `<organization>.<project>`, and the models and outputs call the name `<disposable-project>`); `InstallClipboardRecorderAsync()` with `CopiedTextAsync()` and `WaitForCopiedTextAsync(text)` (an init script records what the page copies, on every engine and provider); `InstallRequestRecorderAsync()` with `RecordedRequestsAsync()` (what the page fetched); `DownloadAsync(action)` (the file name and bytes of a download, read over the browser connection and never kept as an artifact); `MockApi` (mock only: an in-page `fetch` of the MSW-served API, `JoinExhibitionAsync` over it, and the hooks `window.storytellerMock.changeConfiguration`, `addMachine`, `setExhibition`, `setAgreements` and `forgetAgreements`); and `OpenSecondPageAsync()`. A concurrent-edit test writes as "someone else" through `MockApi` on the mock and through a second page of the same context on a deployed target. A test of another mock scenario (`new-user` for onboarding, `invited`) builds its own `App` (`new App(Page, "new-user")`: the first navigation of `PlatformTest.App` would add the default scenario) and, for a hook, a `MockApi` on it (`new MockApi(app, Routes)`).

## Write a test

In the guide: [03, `UiTest`](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#uitest), [Page objects](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#page-objects).

- Derive from `PlatformTest` (`Page`, `App`, `Target`, `Routes`, `PlatformData`, `User`, `Data`); mark it `[Test]`, `[Area(Area.<area>)]` (`Access`, `Annotations`, `Configurations`, `Graph`, `KeyValues`, `Modeling`, `Monitoring`, `Navigation`, `Projects`, `Settings`), `[Elementary]` for the PR gate set, `[Serial]` for a test that must run alone (after the parallel ones, restoring what it changes), and `[TestCase(<id>)]` with its Testiny case id (a number; a string such as `"TC-1234"` works too).
- Mark the role a test acts as with `[UserRole(Role.<role>)]` on the method (or the class; the method wins): `Editor` for anything that creates or edits, `Admin`, `Secrets`, `Owner`, or exactly `Contributor` or `Reader`, which act in the project `Target:RoleProjects` maps them to (on the mock `acme/shipping` and `northwind/portal`); `Routes` follows the role. Overriding `RequiredUser` still works for a whole class. `[DesktopOnly]` and `[PhoneOnly]` skip a test before its lease on the other layout, `[MockOnly("<why>")]` skips it on a deployed target, and `[DisposableProject]` marks a test that creates its own project (`CreateDisposableProjectAsync`). `[CertificateKinds]` marks a test that needs the credential kind `Certificate` or `CertificateAndApiKey` (5: the three Machine Certificates cases, and the machine policy case and the CA certificate case of Settings; the last one also needs a target that has issued a certificate before, because the first one creates the authority); a deployment that turns these kinds off (`MachineAuth:DisabledCredentialKinds`, e.g. one without mTLS) refuses them, so leave them out there with `--treenode-filter "/**[Category!=CertificateKinds]"`. A test of **Only these machines get secrets** needs no certificates: it enables `Federated` in its disposable project (`ProjectSettingsPage.SaveMachinePolicyWithKindAsync`), because a box can be ticked only while the project enables a kind of its machines, and uses the box **Federated machines** (`AllowedLevelsCard.SecretMachine`).
- Narrate the test with its case's steps; see "Narrate a test".
- Restore what a test changed in an override of `CleanUpAsync`, not in an own `[After(Test)]` hook.
- Name the values a test generates through `PlatformData` (keys, slugs, machine and key/value names): it registers each as a placeholder of the output model, such as `<prj-1>` or `<kv-2>`, so two runs' outputs compare equal ([05, Generated names in the output](../../Libraries/Testing/UI.Automation/guide/05-test-data.md#generated-names-in-the-output)). Observe what the page shows beyond the snapshots of the recording profile with `ObserveAsync("<name>", <locator>)`, as case 18 does with the grid of annotations it filtered (`AnnotationBulkCreateTests`), or a value with `Observe`; an observation is evidence, never a check.
- Navigate with `App.GotoAsync(Routes.<page>)` or a page object's `OpenAsync`, relative to `Target:BaseUrl` (the first navigation carries the mock scenario); follow links with `App.NavigateAsync("<link>")`; locate by role, label and text.
- The page objects in `Pages/` of `UI.Admin.Automation` (`src/Platform/UI.Admin.Automation/src/Pages/`, namespace `_42.Platform.UI.Admin.Automation.Pages`) follow the app's layouts: `App` (the shell: ready state, the no-access state, navigation in the sidebar or the slideover, the user menu, the command palette, toasts and their actions), `AppRoutes`, `LoginPage`, `OnboardingPage` (the wizard: its step list, the steps, the question how the person signs up and its ends), `AccountPage` (its cards, also "Agreements" with its acceptances and "Switch to business", whose confirmation is `SwitchToBusinessDialog`), `OrganizationsPage` (the cards, New organization and the offer of the exhibition), `OrganizationOverview`, `ProjectSettingsPage` (its cards and Leave project), `ViewsPage`, `AnnotationsPage` with `BulkCreateDialog` and `NewAnnotationDialog`, `AnnotationDetail`, `ConfigurationsPage`, `ConfigurationDetail`, `KeyValuesPage`, and Modeling's `ModelingPage`, `ModelingSchemaPage` and `ModelingTemplatePage`. The parts several pages share have their own: `ConfirmDialog` (a confirmation by its title, also the typed one), `DiscardChangesDialog`, `AgreementsDialog` (the one-time question of the agreements), `CodeEditor` (a CodeMirror editor by its name), `DetailPanel` (the detail's modes, Close and Back), `VersionsView` (the history of a configuration, a template or a schema), `TimeZoneSelect` and `ContextSwitcher`. Every one is `partial`: a section adds its members in `<Type>.<Section>.cs`. They branch on the viewport like the app: the phone layout below 640 px (sm), the list instead of the grid below 768 px (md), the slideover instead of the docked sidebar below 1024 px (lg), and the docked sidebar as the icon rail, whose links have no name until "Expand sidebar" widens it, from 1024 to 1279 px (below xl). `OneTimeSecretDialog`, the credentials that the admin UI shows once, comes only from `OneTimeSecretDialog.WaitForAsync(app, title)`, which registers them as secrets of the test (`Scope.AddSecret`, given to `App` by the base class) before the first check; `MachineCreateDialog.CreateAsync` and `IssueCertificateDialog.IssueAsync` return it so, and a test that opens it by a reset calls it itself. An action returns once its effect shows (the page it opens, its dialog closed, the editor in place of the empty state, or its toast); the test asserts the exact text it cares about.
- The grids and lists of annotations and configurations are virtualized: look for a row only in a filtered result (`key:<key>`), or open the detail's URL.
- Press the app's keyboard shortcuts with `App.PressShortcutAsync`: it blurs a focused text box first, and types a chain (`"g", "c"`) in one keyboard call, because the recording profile's pace (`SlowMoMs` and the action labels) would put a press per key past the app's 800 ms for a chain.
- Give a regex only the options Playwright takes: `IgnoreCase`, `Multiline` and `Singleline` (`Compiled` does not matter). Playwright turns a .NET `Regex` (a locator's `NameRegex` or `HasTextRegex`, `GetByText`, `ToHaveTextAsync`, `ToHaveURLAsync`, …) into a JavaScript one. It reads a leading inline group (`(?i)…`) the same way, and throws `Unsupported RegularExpression flags` on any other option (`CultureInvariant`, `ExplicitCapture`, `NonBacktracking`, …, or a leading `(?n)` or `(?x)`), but only when the call runs. The plain test `RegexOptionsTests` (category `Checks`, no target) holds every `RegexOptions.<name>` and every leading inline group of a string literal in this project, in `UI.Admin.Automation`, in `Automation.Shared` and in the journey suite to that list, whether the regex reaches Playwright or not. It runs in the solution and, with the narration checks, in the workflow `Platform.UI.Admin.AutomationTests-checks` on every pull request that touches the tests:

  ```bash
  dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Checks]"
  ```
- The category `ChromiumChecks` checks page objects against a stand-in page in a headless Chromium, without a target: `OneTimeSecretDialogTests` holds `OneTimeSecretDialog` and the dialogs that open it to the rule above, also when a label or the title of the dialog changed or it does not close. Run it after a change of one of them. It is skipped when Playwright's Chromium is not installed, except when the variable `CI` is `true`, where it fails:

  ```bash
  pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install --only-shell chromium
  dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=ChromiumChecks]"
  ```
- A step class never narrates. A business action that more than one surface takes goes into a step class of `Automation.Shared` (`src/Steps/`, such as `OrganizationSteps`), an action of the admin UI that the journeys take too into one of `UI.Admin.Automation` (`src/Platform/UI.Admin.Automation/src/Steps/ConfigurationSteps.cs`), and a step class is one in a folder named `Steps` or whose name ends in `Steps`. The test calls `Step(n, "…")` with the number of the step in its own case, then the step class; a shared action of several steps has one method per step ([12 Step libraries and shared fixtures](../../Libraries/Testing/UI.Automation/guide/12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test)). The plain test `StepClassTests` (category `Checks`, `[Unreported]`, no target) reads every step class of `Automation.Shared`, `UI.Admin.Automation`, `Cli.Automation` and the three suites and fails on a call of `Step` or `StepAsync` in one, with or without a receiver, with its file and line. Next to it, `SharedFixtureTests` holds every test class of this suite to the rules of shared fixtures (`SharedFixtureRules.Check`: no constructor with parameters, a fixture only through a keyed property). The suite has no shared fixture yet: the mock keeps its data in the browser tab, so one would serve a deployed target only.
- Write each case as a `[TestCase]` method of its own, unless a family of cases has the same steps and differs only in data: then one method may take its variants from JSON models (`<Class>.json` next to `<Class>.cs`, embedded by `Tests\**\*.json`, read by `JsonModels.Read` in a `[MethodDataSource]`; docs/Libraries/Testing/UI.Automation/readme.md, "Variants from JSON models", and [10 Scenario models](../../Libraries/Testing/UI.Automation/guide/10-scenario-models.md) of the guide). Each variant links its `$case`, or else the method's `[TestCase]`. The suite's narration checks, its case snapshot, its recording selector and its freshness check read the variants as tests. The plain test `ScenarioModelsTests` (category `Checks`, `[Unreported]`, no target) holds every embedded model file to its test through `ScenarioModelsCheck`: the file belongs to a class of the assembly and parses; each key is a public `[Test]` method with `[MethodDataSource]` that takes its model as its only parameter; each variant binds to that model; no `$labels` is a category of the suite (`PlatformCategories`: the method's attributes give a category to all its variants, so a variant labelled `PhoneOnly` would be selected for the desktop and never recorded); and every data source that returns `TestDataRow<…>` reads without an error (TUnit gives a test whose data source throws no category, so a filtered run leaves it out). It runs with `RegexOptionsTests`, in the solution and in `Platform.UI.Admin.AutomationTests-checks`. The case snapshot and [test-cases.md](test-cases.md) name a variant as `<Method>(<variant>)`.
- A single case may take its data from a JSON model, too: the method then has one variant, keeps its `[TestCase]`, names what it generates with `Placeholders.Set` and calls `Fill` once ([One case with a model](../../Libraries/Testing/UI.Automation/guide/10-scenario-models.md#one-case-with-a-model) of the guide). Three long tests do so, each with its record next to it: `AnnotationDetail_Lineage_LinksAncestorsAndDescendants(six-executions)` (ANN-DET-04), `Schemas_VersionsAndDelete_KeepHistoryToRestore(maximum-raised)` (MOD-SCH-07) and `KeyValues_ImportReplaceUnderPrefix_UndoRestores(one-kept-one-dropped)` (KV-IEX-04). Use it when a test has data worth reading on its own, such as a tree of keys or the documents of an import: the recording's **Model** tab then shows that data next to the steps. A test that needs one generated key stays as it is.
- Assert a toast (`App.Toast("<title>")`) right after its action: it closes after about 5 s and covers the bottom right while open.
- No `Task.Delay`: Playwright's `Expect` waits up to `Execution:ExpectTimeoutMs`. A wait for the answer to a read (a loaded catalog, a history, the deleted banner, the list of deleted annotations, a template) waits up to `App.ApiTimeoutMs` (`Target:ApiTimeoutMs`), a wait for the answer to a write (a save's toast, Bulk create's result) up to `App.ApiWriteTimeoutMs` (`Target:ApiWriteTimeoutMs`), and both also end on the UI's failure (its error state with Retry, the "not saved" toast, the dialog's alert), which they throw with its text: `AnnotationsPage.WaitForCatalogAsync` and `GraphPage.WaitForCatalogAsync`, `AnnotationHistory.WaitForLoadAsync` (also `AnnotationDetail.OpenHistoryTabAsync`) and `WaitForEntryAsync`, `DeletedAnnotationBanner.WaitForAsync`, `ModelingDeletedPage.WaitForListAsync`, `ModelingTemplatePage.OpenAsync`, `ConfigurationDetail.OpenAsync` and `SetDocumentAsync` with the read timeout; `ConfigurationDetail.SaveAsync`, `CreateEmptyAsync` and `StartFromTemplateAsync`, `ModelingTemplatePage`'s saves, `AgreementsDialog.AcceptAsync` and `SwitchToBusinessDialog.ConfirmAsync` with the write timeout, `BulkCreateDialog.CreateAsync` with twice the write timeout.

## Record a test

In the guide: [09, The recording mode](../../Libraries/Testing/UI.Automation/guide/09-recordings.md#the-recording-mode), [The recording selector, the freshness check and `Record-Tests.ps1`](../../Libraries/Testing/UI.Automation/guide/09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1).

`scripts/Record-Tests.ps1` (PowerShell 7) records narrated tests as videos with captions and publishes them to their cases, in the systems that publish them: today their Testiny cases. In order, it:

1. **Checks before publishing:**
   - a clean working tree;
   - a pushed commit, because a published recording names its commit.

   The Claude key of the QA reviews is optional: `Recording:Review:Anthropic:ApiKey` of the user secrets, or `UITESTS_Recording__Review__Anthropic__ApiKey`. Without it the reviews have the checks only (a warning).
2. **Selects the tests** (`RecordingSelector`, through the explicit test `RecordingSelectionUpdate`). By default (`Changed`) it compares the declarations of the code that runs in the tests (`RecordingSelector.SourceFolders`: this project without `Checks/` and `Narration/`, `src/Platform/UI.Admin.Automation/src` and `src/Platform/Automation.Shared/src`) with those of the merge base with `origin/main`, committed work or not, and takes:
   - the tests that changed: a test method, a variant of the JSON models or its model (`new test`, `new variant`, `test changed`, `model changed`), and the tests whose class has a changed header (`uses <Class>`) or helper (`uses <Class>.<member>`);
   - the tests that use changed code: a page object or a helper of `UI.Admin.Automation`, or a step of `Automation.Shared`, that they reach, also through a helper or a base class (a graph of bound symbols, Roslyn's semantic model over the same sources). Their reason names the code: `uses GraphLegend.AllTypesButton`.

   A comment, the layout, the line ends of a literal, an access modifier or a move to another folder or namespace changes no declaration. The script says how many of each group it found (`4 test(s) to record: 2 changed, 2 use changed code.`), names a variant after its test (`…Tests.Method(variant)`), and lists the changed declarations that no recorded test uses (`Changed, but no recorded test uses: …`). `-DirectOnly` records only the tests that changed; the rest are for the pipeline after the merge, which the line below the table names. `-Selection All`, `Cases -Cases 2,18` (ids of the case system: Testiny's `2` or `TC-2`) or `Area -Area Annotations` select from the source as it is. More than 25 tests need `-Force`; for `Changed` the message gives both numbers and names `-DirectOnly` when that is enough.

   The selection also writes what the run needs, `recording-needs.json` of the run folder (`RecordingNeeds`, no secret in it): the case system (`Reporting:CaseSystem` of the `recording` profile; unset, the one configured system that reads cases, Testiny), the systems that publish (the providers that publish recordings and whose `Reporting:<System>` section exists), and the recording store of `Recording:Store`, if any. The script prints them: `Case system: Testiny; publishing to: Testiny.`, and then checks what they need:
   - **Testiny**, when it publishes or is the case system: the key, `Reporting:Testiny:ApiKey` of the user secrets or `UITESTS_Reporting__Testiny__ApiKey`. Publishing needs it; a preview uses it when it is there, for the cases' expected results, titles and links.
   - **A recording store**, when publishing: a folder that can be written (`Recording:Store:Folder:Path`, which the script mounts into the tests' container at `/store`), or an Azure Blob container that signs in with the Azure identity, for which `az account show` must succeed and the run must be `-InImage` (the tests' container has no sign-in of this machine; a SAS or a connection string needs neither). The admin suite registers neither the repository nor the Azure Blob store yet, so its runs have no store.
3. **Builds the tests for Linux.** In Playwright's node image it builds the admin UI's e2e mock build of the working tree and serves it. It records the tests in Playwright's .NET image, which shares that container's network, so the UI is on `127.0.0.1:4174`. Every recording therefore comes from the same Linux Chromium and fonts, on any machine. It uses the profile `mock,recording`, and `mock,mobile,recording` for the `[PhoneOnly]` tests. Every case runs on the mock.
4. **Reviews.** Each recording of a test that passed gets its QA review, `review.json`: for every step of its case, whether the recording's verifications back what the step promises. The checks need no model (a step the test does not narrate, a step without a verification); Claude (`claude-sonnet-5-5`, the `recording` profile) judges the rest, with the verifications that back each step and the gaps. See "QA review" in `docs/Libraries/Testing/UI.Automation/readme.md`.
5. **Publishes.** Each recording of a test that passed goes to its case in each system that publishes (its Testiny case), with its review and its input and output models.
6. **Compares the outputs.** On this machine, where git is. First it fetches the heads of the remote's pull requests (`git fetch --no-tags --quiet origin '+refs/pull/*/head:refs/output-diff/pull/*'`, some seconds the first time): the commits that recordings of merged pull requests name are on no branch, and git must know them to find the base. The refs stay in your clone below `refs/output-diff/`, not among the remote branches, so that the next fetch is quick; `git log --all` shows them, and ``git for-each-ref --format='delete %(refname)' refs/output-diff | git update-ref --stdin`` removes them; without `origin` or the network it warns (`The heads of the pull requests were not fetched, …`) and goes on. Then the explicit test `OutputDiffUpdate` compares the `output.json` of each test that passed with its base, the newest published set of its case and variant whose commit is in the history of the merge base with `-Base` (so a second recording of a pull request still shows all its changes), and writes `output-diff.json` and `output-diff.md` into the run folder. It reads the case system with the key of the user secrets. A set made before the models has no output model and is no base, so until its case has one, a test is `new`. With `OUTPUT_DIFF_BASE`, the artifacts folder of an earlier run (`.recordings/<time>/artifacts`), it compares with that run instead, with no case system, git or network, and nothing is fetched. A failure is a warning (`The outputs were not compared: <reason>`) that leaves the column empty, and the report has the same line under its table. How to read the changes: [14, Reading the output diff of a pull request](../../Libraries/Testing/UI.Automation/guide/14-validating-changes.md#reading-the-output-diff-of-a-pull-request).
7. **Reports.** The script prints a Markdown table of the cases for the pull request's description: the outcome, the published set, the review (`covered`, `3/5 backed · 2 gaps`, `not reviewed`; `(checks only)` without Claude) and the output (`same`, `1 change`, `3 changes`, `new` for a test without a base, `not compared`; `(see note)` after it when the output has a note), then the **Notes of the output**, one line per note with its cases (why an output was not compared, or that a newer recording was passed over as its base; an output without a row in the table has the name of its test or folder), the **Gaps of the QA reviews**, one line per gap (`TC-112 step 4 (partial): Nothing checks that the URL has q=type:exe has:config.`), and, when an output changed, the **Changes of the output**: `output-diff.md`, which begins with the counts (`12 outputs compared: 10 same, 2 changed. 3 new (no base), 1 not compared, 2 left out (test did not pass).`). It exits non-zero when a selected test did not pass or a recording was not published; a gap or a changed output does not fail it.

Its run folder is `.recordings/<time>/`, ignored by git: the selection, `recording-needs.json`, the artifacts with the videos and the input and output models, the results, `output-diff.json`, `output-diff.md` and `report.md`. It needs Docker.

```bash
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Preview            # record, do not publish
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1                     # record and publish the changed tests
pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Selection Cases -Cases 2
```

`-NoContainer` runs on this machine against a mock UI on `127.0.0.1:4174`, as a preview only. `-InImage` is for a run that is already in the Playwright image, the pipeline's. `-PullRequest <number>` names the pull request in the recordings' `timeline.json`; by default it is the branch's open pull request, when the GitHub CLI knows one. Every `UITESTS_*` variable you set reaches the tests, also in the container (the script's own values win), e.g. `UITESTS_Recording__ChapterCards=true` for videos with a title card per step (the `recording` profile has none: a video about a third as long, the steps in the captions and the timeline).

**What the outputs leave out.** Two recordings of one commit should have the same output models, so that the comparison shows what a change did and nothing else. The `recording` profile replaces what changes in every run (`Output:Normalize` in `testsettings.recording.json`, after the placeholders and before the output is written):

| Value | In the output |
|---|---|
| A date in the five formats of the settings | `<date>`; `<date dd.mm.yyyy>`, `<date nn/nn/yyyy>` (both orders) and `<date d mmm yyyy>`, so another format shows |
| The time of day beside a date, and the zone of the suite's browser in winter and summer (GMT+1, GMT+2) | `<time> <zone>`; any other zone, or none, shows |
| The time in the name of an exported archive | `<time>` |
| A time ago at an edge, which reads differently a moment later: `1 minute ago` to `9 minutes ago`, `23 hours ago`, `in 5 days`, `in 6 days` | `just now`, `yesterday`, `in 4 days`, `next week`; every other time ago shows |
| The random ids of what a test makes in the mock: a machine and its object, a deletion, the correlation id of an audit event | `<machine-id>` (`<cut-machine-id>` without its last digit), `<object-id>`, `<deletion-id>`, `<id>` |
| The thumbprint of a certificate that a test issued: whole, or the 8 digits its revocation asks for; cut to 16 or 12 digits | `<thumbprint>`; `<thumbprint-16>`, `<thumbprint-12>` |
| The name and the version of the key-encryption keys of a project that a test made, and the version after a rotation | `<key-name>`, `<key-version>` |
| An RSA key that a test generates, and the timer of a toast | `<public-key>` or `<key>`, and nothing |

The ids of the mock's own data (`mach-billing-sync`, `A1B2C3D4E5F6…`, `kek-2a851f4e9dba89f7`) stay, and so does every text, name, role, state and count, also one beside such a value. A date or an id that is wrong but has the right form does not show: a test that depends on one checks it. Some values change with the day and stay on purpose, because a change of them may be a real one: the days left of a certificate at the edge of a day (`Expires in 30 d`), and the usage report of Monitor, which counts the days of the month so far (`Daily reads and keys for 23 days`). A page that was still busy at the end of a step, such as a toast that is there in one run and gone in the next, also shows as a change: 7 of the 246 outputs of two full runs of one commit, so one such change is no reason to look for a cause in the pull request.

A new pattern is as narrow as it can be, and comes with its lines in `Checks/RecordingPatternsTests.cs`: what two runs show, what both become, and the real changes beside it that must still show. A pattern without a line fails there.

A published output keeps the text of the patterns it was written with. So the first recording after a new pattern differs once from a base written with fewer patterns, in every output with such a value (`16:14 GMT+1` against `<time> <zone>`), whatever the pull request changed; the next recording has a base with the same patterns.

**The routine of a pull request.** When a pull request adds or changes an automated test, or a page object or shared code (`UI.Admin.Automation`, `Automation.Shared`) that tests use:

1. Narrate the test (see "Narrate a test").
2. Commit and push after the last change to the tests.
3. Run the script.
4. Put its table, the gaps and the changes of the output in the pull request's description. A gap is a finding for QA, not a failure: close it with a verification when the case's promise matters, or leave it with a word in the description. A changed output is not a failure either: say in the description why the product answers differently, or fix what changed by mistake.

The check `Platform.UI.Admin.Recordings-check` warns on a pull request about a changed test whose newest recording on its case is of an older source, or that has none, and about a test that uses changed code whose newest recording is older than that change. The explicit test behind it, `RecordingFreshnessCheck`, reads the recordings through the recording source of the case system (`CaseSystem.CreateRecordingSource`), takes the newest complete set of the case and of the test's variant, and compares the test's source hash with the `sourceHash` of the set's timeline. For a test that uses changed code it also asks git whether a declaration the test reaches differs between the set's commit and the working tree (contents, not the order of commits: a change taken back again makes no recording old); a commit that git does not know, such as one of a merged pull request, may show older code. A changed test gets an annotation per case; the tests that only use changed code share one. The workflow reads them with the Testiny key of its environment `test.42.Platform.UI.Admin.Recordings` (a key that may only read, secret `UITESTS_TESTINY_API_KEY`); without it the check passes with a notice. Reading a recording store's Azure Blob container instead (after `azure/login`, as the case system `Repository`) waits for the suite to register the repository provider and the Azure Blob store; until then the job has no Azure sign-in.

**The full refresh.** After a visual change of the UI that no test change triggered, run the pipeline `Platform.UI.Admin.Recordings` by hand from `main` with `selection` `all` (about 0.4 GB for all the cases; Testiny keeps the older sets). With the secret `UITESTS_ANTHROPIC_API_KEY` of the environment `mock.42.Platform.UI.Admin.AutomationTests` (the pipeline's environment, with the Testiny key and project id), each recording gets Claude's review (about $0.02–0.05 per test with Claude Sonnet 5.5, so $5–12 for all the cases); without it, the checks only.

**Watching.**

- **In Testiny:** the case's attachments: the video, `.vtt`, `.chapters.vtt`, `.srt`, `.timeline.json`, `.input.json`, `.output.json` and `.review.json` of each set. The newest set is the reference; the sets made before the input and output models have neither file.
- **In the recording player:** download the `.webm`, `.vtt`, `.timeline.json` and `.review.json` of one set and drop them on [42for.net/tools/recording-player](https://42for.net/tools/recording-player/). It plays the video with its captions next to the case's steps, each with its expected result and the verifications the test made, and follows the video. Its **Review** tab shows the QA review: each step's verdict, the evidence and the gaps, and its **Model** tab the set's `.input.json` and `.output.json`: the declared model, the placeholders, the facts of the run and each step's observations, such as its snapshot of the page. The files stay in the browser. It also opens a local run: drop the run's artifacts folder (`.recordings/<time>/artifacts`) and choose a test.
- **In the recording player, straight from Testiny:** run `npm run player` in `docs/42for.net` and open `http://localhost:4180/tools/recording-player/`. Its panel "Open from Testiny" finds a case (`TC-181` or words of its title), lists its recordings and opens one without a download by hand. The helper reads Testiny with the key of `TESTINY_API_KEY` or of the user secrets (`Reporting:Testiny:ApiKey`) of this project; the page never sees the key. A key that may read only this suite's project works too: the helper takes the project's id from `Reporting:Testiny:ProjectId` of the settings (`npm run player -- --project <id>` names another). With `--store folder:<path>` or `--store blob:<container URL>` it reads a recording store instead (see "Watching" in `docs/Libraries/Testing/UI.Automation/readme.md`).
- **On a desktop:** download the video and the `.srt` (or `.vtt`) of one set into one folder. VLC and mpv load the captions by the shared base name.

## Narrate a test

In the guide: [03, Steps and `Because`](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#steps-and-because), [09, Narration and its checks](../../Libraries/Testing/UI.Automation/guide/09-recordings.md#narration-and-its-checks).

**What narration is.** A test starts each step of its Testiny case with one line, `await Step(n, "<the step's action>");`, in the case's order. The steps then:

- name a failure in the report (`Step 4 · Click "Create": …`);
- become groups in the trace;
- become the chapters and the captions' step line of a recording, and the steps of its timeline with the case step's expected result, which the recording player shows next to the video (`UITESTS_PROFILE=mock,recording`; docs/Libraries/Testing/UI.Automation/readme.md, "Recording mode").

**How to write it** (`AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid`, ANN-BLK-01, is the model):

- Put `Step(n, …)` right before the first statement of step `n`'s action, in the `[Test]` method itself (not in a helper). Variables that several steps use may be declared above step 1.
- The title is a short imperative summary of the action, with the UI's strings: `await Step(2, "Click \"Bulk create\"");`. It holds no placeholders and no expected result; the recording takes that from the case.
- Do not reorder the test to fit the case. A step without code of its own gets its line where its action starts, next to the following one if need be.
- `await Because("<sentence>");` before an `Expect` gives its caption a sentence, where the generated one reads badly: a count of 0 that means "no toast is shown", a regular expression, a locator without a name. Better still, a page object names such a locator with `Locator.Describe("…")`.
- `Step("<title>")` without a number marks a step that is not one of the case's.

**The checks.** `Narration/case-steps.json` is a snapshot of the steps of every case the tests link, as their case system had them: action and expected result, one line per step. Its `system` names that system (`Testiny`), whose `NormalizeCaseId` gives the ids of the cases (`TC-12` is `12`), and its `project` the system's project. The narration checks compare the tests' `Step(…)` calls with it. They are plain tests without a target, run in the solution, form the category `Narration`, and are `[Unreported]`: a run with a test run reporter neither plans nor reports them, so `Reporting:UnmappedTests` does not count them.

- `NarrationTests.NarratedTests_StartEveryStepOfTheirCase_InOrder`: a narrated test links one case, and its numbers are 1 to the case's step count, in order, each once. A call with two arguments is numbered; its number is a literal or a constant in scope at the call, else the check reports it. Calls in a lambda or a local function are not the test's steps. A method with variants has one narration for the cases of all its variants: its steps are checked against the case of each variant.
- `NarrationTests.TheTestsOfANarratedArea_AreNarrated`: every test of an area in `NarrationTests.NarratedAreas` links its case and is narrated. Every area with tests of cases is listed (all but `Maintenance`, which has none), so every new test of a case is narrated in the pull request that adds it.
- `NarrationTests.TheSnapshot_HasEveryCaseOfTheTests_AndNoOther`: the snapshot is current, with every linked case and its test, and no `[TestCase]` is blank. The test of a variant is `<Class>.<Method>(<variant>)`, and `<Class>.<Method>` for a case that several variants of the method share.

```bash
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[Category=Narration]"
# after a case or its steps changed in Testiny: read the snapshot again (Reporting:Testiny of the recording profile, the API key of the user secrets)
UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/CaseStepsSnapshotUpdate/*"
```

`CaseStepsSnapshotUpdate` is `[Explicit]`: only a filter that names it runs it.

**The case system.** The tools around the tests read one test management system, the case system of the library (`CaseSystem`, `Reporting:CaseSystem`; [the library's case system](../../Libraries/Testing/UI.Automation/readme.md#the-case-system)), through its contracts and not through Testiny's client: `CaseStepsSnapshotUpdate` reads the cases' steps through its step source, `RecordingFreshnessCheck` the recordings through its recording source, and the narration checks, the selector and `-Cases` take its case ids (its `CanonicalCaseId`). `ToolSettings` loads their settings (the layers of the `recording` profile, the user secrets, the test parameters) and resolves the system among the providers of `PlatformAutomationSetup`. The suite registers only Testiny and sets no `Reporting:CaseSystem`, so the case system is Testiny, whose section the `recording` profile has. A case system whose cases are files at hand (`CaseSystem.ReadsLocalCases`, repository mode) would need no snapshot: the narration checks would read its case files, with an alias resolved to its case (`-Cases` takes either), the last of them would only ask that the files have every linked case, and `CaseStepsSnapshotUpdate` would skip; the suite does not register the repository provider, so that path waits for it.

## Testiny

In the guide: [07, Testiny](../../Libraries/Testing/UI.Automation/guide/07-cases-and-test-management.md#testiny), [08, Replaying a run](../../Libraries/Testing/UI.Automation/guide/08-reporting.md#replaying-a-run).

Testiny is the suite's only test management system: `PlatformAutomationSetup.TestManagementProviders` registers `TestinyReporterProvider`, which reports runs, gives the steps of the cases, and publishes and reads back their recordings. Its reporting is turned on by the `reporting-testiny` profile (`UITESTS_PROFILE=<target>,reporting-testiny`). The project id goes into `testsettings.local.json` (`{ "Reporting": { "Testiny": { "ProjectId": 12, "TestPlanId": null } } }`) or `UITESTS_Reporting__Testiny__ProjectId`, the API key (best restricted to the project) into the user secrets or `UITESTS_Reporting__Testiny__ApiKey`. Every key and what lands in Testiny: the library's [Reporting:Testiny](../../Libraries/Testing/UI.Automation/readme.md#reportingtestiny) and [Testiny](../../Libraries/Testing/UI.Automation/readme.md#testiny) sections.

Every test is linked to its case of the Testiny project `2SP` (numeric id 1) with `[TestCase(<id>)]` on its method, except the maintenance test `PurgeAutomationData`, which is not a case and is not reported: the ten section folders and their sub-folders match `Tests/` and its classes ("The catalogue"), and [test-cases.md](test-cases.md) lists every id. The cases 1–6 of the first Elementary set moved into their section folders and kept their ids; the empty folder `Elementary` can be deleted. These IDs are resolved within the configured project; changing `ProjectId` does not remap them. If you select another project, update each `[TestCase(...)]` attribute to a case ID from that project. With `--test-parameter Reporting:UnmappedTests=Warn`, missing IDs are listed and their results are not reported. The check covers every planned test, a skipped one too, so a run with `Warn` or `Fail` leaves the maintenance test out with `--treenode-filter "/**[Category!=Maintenance]"`: otherwise `Warn` lists `PurgeAutomationData` in every run and `Fail` fails the session even while the test is skipped. The default `Ignore` policy skips this validation and uses the IDs unchecked. The default run URL template is not verified against Testiny's app; set `Reporting:Testiny:RunUrlTemplate` to the form "Copy link to test run" shows.

```bash
UITESTS_PROFILE=mock,reporting-testiny dotnet run --project src/Platform/UI.Admin.AutomationTests/src
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --test-parameter Profile=reporting-testiny --test-parameter "Reporting:RunName=Nightly {Date:yyyy-MM-dd} {Engine} {Branch}"
# send a run again (e.g. one made while Testiny was down) as a new Testiny run; no test runs
UITESTS_PROFILE=mock,reporting-testiny dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --test-parameter "Reporting:ReplayFile=TestResults/artifacts/<runId>/results.jsonl"
```

## BrowserStack

In the guide: [03, Browser providers](../../Libraries/Testing/UI.Automation/guide/03-browser-tests.md#browser-providers-local-and-browserstack), [06, Parallel limits](../../Libraries/Testing/UI.Automation/guide/06-selecting-and-shaping-runs.md#parallel-limits).

The `browserstack-*` profiles run the browsers on BrowserStack Automate (keys and behaviour: the library's [BrowserStack](../../Libraries/Testing/UI.Automation/readme.md#browser-providers) section). The credentials go into the user secrets (or `UITESTS_BrowserStack__Username` and `UITESTS_BrowserStack__AccessKey`); set `BrowserStack:MaxParallelSessions` to the plan's parallel limit (`[assembly: BrowserStackSessionLimit]` applies it). The sign-in and every signed-in context run in BrowserStack's browser, so by default the sessions mask what is typed and the storage state a context starts from in BrowserStack's text and raw logs (`BrowserStack:MaskCommands`) and send no Playwright logs, which BrowserStack never masks (`BrowserStack:PlaywrightLogs` `false`); check a first session's text logs for `REDACTED VALUE`.

```bash
UITESTS_PROFILE=browserstack-win-chrome dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
UITESTS_PROFILE=browserstack-mac-safari,reporting-testiny dotnet run --project src/Platform/UI.Admin.AutomationTests/src
UITESTS_PROFILE=browserstack-win-chrome,mobile dotnet run --project src/Platform/UI.Admin.AutomationTests/src      # Pixel 7, emulated in Chrome
UITESTS_PROFILE=browserstack-win-chrome UITESTS_BrowserStack__Browser=edge dotnet run --project src/Platform/UI.Admin.AutomationTests/src
```

A deployed target is reachable as it is; the mock on `localhost` needs BrowserStack Local (`BrowserStackLocal --key <access key> --local-identifier <id>`, then `BrowserStack:Local` `true` and `BrowserStack:LocalIdentifier` `<id>`). Without an account the provider can be checked against a local Playwright server: `npx -y playwright@1.63.0 run-server --port 3999` (besides `npm run dev:mock`), then `UITESTS_PROFILE=mock UITESTS_Browser__Provider=BrowserStack UITESTS_BrowserStack__Endpoint=ws://localhost:3999/ UITESTS_BrowserStack__Username=local UITESTS_BrowserStack__AccessKey=local-key-0000 dotnet run --project src/Platform/UI.Admin.AutomationTests/src`.

## Playwright 1.63

`Microsoft.Playwright` is pinned to **1.63.0** in `Directory.Packages.props` (the spec planned 1.64.1): a Playwright server refuses a client of another minor version, and BrowserStack's [version table](https://www.browserstack.com/docs/automate/playwright/browsers-and-os) ends at 1.63. Raise it only when BrowserStack runs the new version, and change with it the CI image and `PLAYWRIGHT_VERSION` in `.github/workflows/Platform.UI.Admin.AutomationTests.yml` (its step "Playwright version matches the image", after the checkout, fails unless the pin, `PLAYWRIGHT_VERSION` and the job's image `mcr.microsoft.com/playwright/dotnet:v<version>-noble` agree, and prints all three) and the local browsers (`playwright.ps1 install`). The browsers of 1.63 share the machine's Playwright cache with the admin UI's TypeScript suite (`@playwright/test` 1.64): installing one version's browsers can remove the other's, so run `npx playwright install` in `src/Platform/ui.admin/src` before its e2e suite again.

## CI: `Platform.UI.Admin.AutomationTests.yml`

In the guide: [14, What an agent runs](../../Libraries/Testing/UI.Automation/guide/14-validating-changes.md#what-an-agent-runs).

`.github/workflows/Platform.UI.Admin.AutomationTests.yml` runs the suite by hand (`workflow_dispatch`) or from another workflow (`workflow_call`); it has no push or pull request trigger yet (gating pull requests on the Elementary set, and a staging deployment per pull request, are follow-ups). The job runs in `mcr.microsoft.com/playwright/dotnet:v1.63.0-noble` (the browsers of the pinned Playwright, and a .NET 10 SDK that `global.json` accepts) as the runner's user 1001 (`--user 1001`, Playwright's own CI setup: Firefox refuses to start as the image's root when `HOME` belongs to another user), builds the project in Release and runs:

```bash
dotnet run --project src/Platform/UI.Admin.AutomationTests/src -c Release --no-build -- --treenode-filter "<filter>" --report-trx --results-directory TestResults/ui-admin-automation
```

| Input | Default | Meaning |
|---|---|---|
| `profile` | empty | `UITESTS_PROFILE`, comma-separated (`mobile`, `firefox`, `webkit`, `browserstack-win-chrome`, `browserstack-mac-safari`; spaces are dropped); empty for the base settings |
| `filter` | `/**[Category=Elementary]` | The tree node filter; empty runs every test |
| `target_url` | empty | The admin UI to test; empty for the environment's `UITESTS_TARGET_BASE_URL` |
| `report_testiny` | `false` | Adds the `reporting-testiny` profile with the environment's project and API key |
| `use_mock_ui` | `false` | Builds the TypeScript SDK and the admin UI's e2e build (`npm run build:e2e` with `VITE_MOCK_DATASET=default`), serves it with `vite preview --host 127.0.0.1` on port 4174 and runs with `UITESTS_PROFILE=mock` (plus `profile`) and `UITESTS_Target__BaseUrl=http://127.0.0.1:4174`. Needs no secret, so it runs on any branch; a `browserstack*` profile is refused with it (BrowserStack's browsers would need BrowserStack Local) |

A run against a deployed target uses the GitHub environment **`prod.42.Platform.UI.Admin.AutomationTests`** (the target, the pool, BrowserStack, Testiny); a mock run with `report_testiny` uses **`mock.42.Platform.UI.Admin.AutomationTests`** (Testiny only, which `Platform.UI.Admin.Recordings` shares, with the Claude key); a mock run without reporting uses none, so no protection rule applies. **Restrict both environments to `main`** (Settings, Environments, the environment, Deployment branches and tags: Selected branches, `main`): the prod one holds the pool users' passwords and the BrowserStack and Testiny keys, the mock one a Testiny key that may write, and without the rule a run of any branch, with that branch's version of the workflow, could read them; branch runs then use `use_mock_ui` (without `report_testiny`). Only the variables that are set reach the run, so a profile's values stay where a variable is empty:

| Variable | Becomes |
|---|---|
| `UITESTS_TARGET_BASE_URL` | `Target:BaseUrl` when `target_url` is empty |
| `UITESTS_TARGET_ORGANIZATION` / `_PROJECT` / `_VIEW` / `_EMAIL_DOMAIN` | `Target:Organization` / `Project` / `View` / `EmailDomain` |
| `UITESTS_USER_<n>_EMAIL`, `UITESTS_USER_<n>_ROLES` (n = 0…7; roles comma-separated, e.g. `Owner` or `Contributor, Reader`) | `Users:Pool:<n>:Email` and `Users:Pool:<n>:Roles`; a slot without an e-mail is skipped; any e-mail makes these slots replace the committed pool entirely |
| `UITESTS_BROWSERSTACK_MAX_PARALLEL_SESSIONS` | `BrowserStack:MaxParallelSessions` (with a `browserstack*` profile) |
| `UITESTS_TESTINY_PROJECT_ID` / `UITESTS_TESTINY_TEST_PLAN_ID` | `Reporting:Testiny:ProjectId` / `TestPlanId` (with `report_testiny`) |

| Secret | Becomes |
|---|---|
| `UITESTS_USER_<n>_PASSWORD` (n = 0…7) | `Users:Pool:<n>:Password`, applied by index to the pool (the committed one when no slot has an e-mail) |
| `UITESTS_BROWSERSTACK_USERNAME` / `UITESTS_BROWSERSTACK_ACCESS_KEY` | `BrowserStack:Username` / `AccessKey` when a profile starts with `browserstack` |
| `UITESTS_TESTINY_API_KEY` | `Reporting:Testiny:ApiKey` (with `report_testiny`) |

A caller passes the secrets explicitly (or `secrets: inherit`); a secret of the environment wins over the passed one. The `Run` step gets only the secrets of its path (the passwords for a deployed target, the BrowserStack ones with a `browserstack*` profile, the Testiny key with `report_testiny`; none for a mock run without reporting), and unsets its copies before the tests start, which see them only as their `UITESTS_*` settings.

```bash
# once the workflow is on main; --ref runs a branch's version of it
gh workflow run Platform.UI.Admin.AutomationTests.yml --ref feat/my-branch -f use_mock_ui=true
gh workflow run Platform.UI.Admin.AutomationTests.yml -f use_mock_ui=true -f profile=mobile -f filter=''
gh workflow run Platform.UI.Admin.AutomationTests.yml -f target_url=https://admin.staging.example.com -f report_testiny=true
gh workflow run Platform.UI.Admin.AutomationTests.yml -f profile=browserstack-win-chrome
```

```yaml
jobs:
  ui-mock:
    uses: ./.github/workflows/Platform.UI.Admin.AutomationTests.yml
    with:
      use_mock_ui: true
  ui-staging:
    uses: ./.github/workflows/Platform.UI.Admin.AutomationTests.yml
    with:
      target_url: https://admin.staging.example.com
      profile: browserstack-win-chrome
      report_testiny: true
    secrets: inherit
```

- The job's **step summary** gets TUnit's results (failures grouped by cause) and, with reporting, the Testiny run's link.
- A failed or cancelled run (`timeout-minutes` 60 included) uploads the masked copy of `TestResults/ui-admin-automation/`, `TestResults/ui-admin-automation-masked/` (TRX, `run.log`, `summary.md`, the artifacts with `plan.json` and `results.jsonl`; a mock run without `report_testiny` also TUnit's HTML and JSON reports) as `ui-admin-automation-<mock|target>-<profile>-<attempt>` for 7 days. Artifacts of this public repository are readable by anyone, so the copy never has the traces of a deployed target (any `.zip` of the results: the TRX keeps a retried test's traces as `trace.zip`, `trace_1.zip`, …), its videos and other files of a recording (a video can show the dialog with a machine's credentials) and its output models (`output.json`, `output_1.json`, …), whose snapshots of the pages may show a value no code registered as a secret; its `input.json` stays. The message of a failed `Expect` holds such a snapshot too, in the TRX, the HTML and JSON reports, `run.log` and `results.jsonl`: what the test registered as a secret, and the secrets and e-mails of the settings, are `***` in it. The mock's user and data are fake, so its traces and models stay. Run a deployed target's failing test locally to get its trace. What stays is masked: the step after `Run`, `Mask the secrets in the results`, makes the copy, also after a cancelled run, with `***` for the secrets of the run, in every form a file can hold, and for the credentials of machines that a test created, and then writes the job summary; without its success nothing is uploaded ([the masking of a run's results](../../../src/Platform/Automation.Shared/README.md#the-masking-of-a-runs-results)). TUnit's HTML report cannot be masked, so a run with a secret has none.
- Runs against a deployed target share its pool users, so every deployed target shares one concurrency group, `ui-admin-automation-target`, with the runs of the journeys (`Platform.Journeys.AutomationTests.yml`), which lease the same users; mock runs share one per branch. One run of a group runs at a time and up to 100 wait in order (`queue: max`; without it GitHub keeps one pending run per group, and a newer one cancels it); a running run is never cancelled. A caller that starts several target runs can also chain them with `needs:`.
- The inputs and variables reach the scripts only through `env:`, the secrets only the `env:` of `Run` and of the masking step after it (no npm install script, action or build step sees them; `dotnet run --no-build` runs no build targets there). The settings dump shows secrets as `***`, the runtime redacts them in every message, GitHub masks them in its log view (not in uploaded files), and `Run` filters the credentials of machines that a test created, which GitHub does not know, out of the log.

## Troubleshooting

In the guide: [16 Troubleshooting](../../Libraries/Testing/UI.Automation/guide/16-troubleshooting.md), for the messages of the platform; this table has the suite's own.

| Symptom | Cause and fix |
|---|---|
| Every test skipped: `UITESTS_Target__BaseUrl is not configured; see docs/Platform/UI.Admin.AutomationTests/automation-tests.md.` | No target (the committed default): use the `dev` profile for the local admin UI, a profile such as `mock`, or set `Target:BaseUrl` (local settings, `UITESTS_Target__BaseUrl`) |
| Every test fails at once: `UI automation is not available: The target check failed: …` | The target lacks the configured organization, project or view, or the pool user lacks access; the message says which ("The target check") |
| Every test fails at once: `… The profile 'x' has no testsettings.x.json …`, `Users:Pool is empty …`, `Users:Pool:0:Password is required …` | The settings did not load; the first `ui-automation: error:` line lists every problem |
| `Executable doesn't exist at …ms-playwright…` on start | The browsers of Playwright 1.63 are not installed: `pwsh …/bin/Debug/net10.0/playwright.ps1 install chromium` (the channel's name with `Browser:Channel`) |
| A BrowserStack session refused for its version | The client (1.63) is not in BrowserStack's table; see "Playwright 1.63" |
| Tests Blocked: `No free user with role …` / `No user of Users:Pool has role …` | The pool is too small for the parallelism, or no user has the role the test asks for (`Roles` in `Users:Pool`) |
| Tests Blocked: `… before the engine's time for the start of the test ran out (e.g. its hook timeout)` | TUnit's hook timeout ended the start before the pool's or the provider's own timeout; the adapter raises it to the settings' start budget (library readme, "Tests: `UiTest`"), so another hook timeout (a `[Timeout]` on a hook) is lower than the budget |
| The sign-in fails (`sign-in-failure.png` in the test's folder) | The AuthKit hosted page changed or a checklist item is missing ("AuthKit checklist") |
| A test of secrets, members, invitations or machines finds the dialog **Confirm it's you** instead of its screen, on a deployed target | The pool user's sign-in of this run is older than the API's step-up window ("The step-up" under "AuthKit checklist") |
| A test finds **Our agreements changed** or **Accept the agreements** instead of its screen, on a deployed target | The target published new versions of the agreements during the run, after the user's sign-in, which accepts only the versions of its time; run again ("The agreements" under "AuthKit checklist") |
| `The sign-out ended on https://error.workos.com/user_management/app-homepage-url-not-found instead of <origin>/login …` (cases 12, 13 and 107) | `<origin>/login` is not a Sign-out URI of the target's WorkOS environment, which has no default one either; add it as the default ("AuthKit checklist") |
| `Users:Pool:<n>:Email is required …` on the mock | The user secrets hold passwords of more pool users (`Users:Pool:<n>:Password`, for a deployed pool) than the profile lists: the mock profile has eight placeholders; with a larger deployed pool, add placeholders to `testsettings.mock.json` or set `UITESTS_Users__Pool__<n>__Email` |
| A request to the mock fails with `net::ERR_CONNECTION_REFUSED` (an asset, then the user menu never shows) | `vite preview` listens on one address of `localhost` only (e.g. `::1`) and the browser asked the other: serve it with `--host 127.0.0.1` and use `UITESTS_Target__BaseUrl=http://127.0.0.1:4174` |
| `CaseStepsSnapshotUpdate` or `RecordingFreshnessCheck` fails with `No system reads the cases of the tests: configure Reporting:<System> of one of: Testiny, or set Reporting:CaseSystem.` | The tools found no case system: `UITESTS_PROFILE` names profiles without `Reporting:Testiny`. Leave it unset (the tools take the `recording` profile) or include `recording`, whose section makes Testiny the case system ("The case system" under "Narrate a test") |
| Exit code `8` | The filter matched no test; check the category (`Area-Access`, not `Access`) or add `--ignore-exit-code 8` |
| A test fails at once with `System.ArgumentException: Unsupported RegularExpression flags` | A `Regex` with an option Playwright refuses (e.g. `RegexOptions.CultureInvariant`) reached a locator or an assertion; use only `IgnoreCase`, `Multiline` and `Singleline` (see "Write a test"). The category `Checks` finds it without a target |
| `dotnet test`: "global.json defines test runner to be Microsoft.Testing.Platform. All projects must use that test runner …" | A test project of the solution is still on VSTest (`Microsoft.NET.Test.Sdk`, xUnit v2); move it to `xunit.v3` (`CLAUDE.md`, "Testing") |
| `dotnet test --solution 42.mono.slnx --treenode-filter …` exits `5` | The xUnit modules refuse TUnit's options; use `dotnet test --project src/Platform/UI.Admin.AutomationTests/src …` |
| On the `dev` profile a page stays loading ("Reload the catalog" disabled, "Loading the history…", a spinning Save or Create), or a wait fails with the UI's error "The API did not answer in time" | The local API is slow on every new connection. Before 424-166 the API connected to the Windows Cosmos DB emulator by `localhost`, which costs about 2 s per new connection (IPv6 first, and the emulator listens on `127.0.0.1` only): update the branch and restart the API (`docs/Platform/development.md`, Troubleshooting). The Functions host listens on IPv4 only, so the browser's new connections to `http://localhost:7071` wait for the IPv6 attempt too (about 300 ms). The first requests of a cold API are slow as well: run again. The test's trace shows the pending requests |
| Case 158 (`CertificateAuthority_Download_SavesPem`) ends with a timeout of the download, and the page showed "The CA certificate could not be downloaded" | The deployment has no certificate authority yet (`GET v1/access/certificate-authority` answers `404`): the first certificate it issues creates one. Issue a certificate once in any project that allows the kind, e.g. a shared certificate, and run again |
| Page loads time out in Firefox on the mock, or the first Firefox run fails at once in the target check (`The annotations of acme/billing/default did not show …`) | The unbundled dev server is slow in Firefox on a cold start (the first Firefox run after the dev server started took over 2 minutes for the check's first page); run again, use `--maximum-parallel-tests 2`, or the e2e build on 4174 |
| The admin UI's TypeScript e2e suite cannot find its browsers | The 1.63 browsers replaced its 1.64 ones in the shared cache: `npx playwright install` in `src/Platform/ui.admin/src` |
