# Journey Automation Tests

Tests whose steps cross the surfaces of the 2S Platform in one scenario: the admin UI in a browser, the source build of `sform` run out of process, and the Storyteller API over HTTP, all of one deployment. The suite is `src/Platform/Journeys.AutomationTests/src` (`42.Platform.Journeys.AutomationTests`), TUnit 1.78 on Microsoft.Testing.Platform with Playwright 1.63, on the libraries `42.Testing.UI.Automation.*` and the Platform's shared projects. Its cases are case files in [`cases/`](cases/), listed in [test-cases.md](test-cases.md). The plan is [2026-12-21 Journeys](../../Libraries/Testing/UI.Automation/specs/2026-12-21%20Journeys.md); the guide's chapter is [13 Journeys](../../Libraries/Testing/UI.Automation/guide/13-journeys.md), and every setting and attribute of the framework is in [UI Automation](../../Libraries/Testing/UI.Automation/readme.md).

## One suite at a time on a target

The journeys lease the pool of the admin UI suite: the same eight users of `ui-tests` (`ui-test-<role>-<n>@42for.software`), in the same order, with the passwords of the same user secrets (the project shares the admin suite's `UserSecretsId`). A run signs each user in once and keeps that session for the user's later tests. Two runs that sign one user in at the same time replace each other's refresh tokens, and the tests of one of them fail at their next page load.

So **never run the admin suite and the journeys at the same time against one target**. Run one, then the other. In CI both workflows share the concurrency group `ui-admin-automation-target`, so a run of one waits for a run of the other. On the Aspire host, `ui-tests-elementary`, `ui-tests-all` and `ui-tests-journeys` lease the same users: start one of them at a time. The CLI suite has a pool of its own (`cli-test-<role>-<n>`) and may run beside either.

## What a journey is

A journey tests a seam between two surfaces: a value one surface writes and another reads. Each suite tests its own surface, so a seam is tested by neither. The first journey, JRN-CFG-01, saves a configuration in the admin UI, exports it with `sform` as a machine created in the admin UI, and reads it from the API with the machine's key.

Write a journey when a scenario needs two surfaces and a case of one suite cannot show the seam. Leave a check of one surface to its suite: a journey costs a browser, runs of `sform` and HTTP calls, and takes about a minute against the local platform.

A journey is a test like any other: it links its case with `[TestCase("<id>")]`, narrates every step of its case with `Step(n, "…")`, acts through step classes and page objects of the shared projects, and follows the data rules of the admin suite (a pool user with a role, generated names, a disposable project for what it changes), but for one: a journey does not delete its disposable project, which stays until the admin suite's maintenance test `PurgeDisposableTargets` deletes and purges it.

## Run

```bash
dotnet build src/Platform/Journeys.AutomationTests/src          # builds sform (src/Platform/Cli/src) too
pwsh src/Platform/Journeys.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium   # once: Playwright 1.63's Chromium

dotnet test --project src/Platform/Journeys.AutomationTests/src                                            # without a target: the checks run, every journey is skipped
UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src                         # against the local admin UI (:5173) and API (:7071)
UITESTS_PROFILE=dev dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Journey]"   # the journeys alone
dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Checks]"  # the checks alone, no target
UITESTS_PROFILE=dev,recording dotnet run --project src/Platform/Journeys.AutomationTests/src -- --treenode-filter "/**[Category=Journey]"   # a narrated video of each journey's page
```

- **`dotnet test`** runs on Microsoft.Testing.Platform (`global.json`): `--project src/Platform/Journeys.AutomationTests/src <options>` takes the options of `dotnet run` without the `--`. `dotnet test --solution 42.mono.slnx` runs the suite with the rest of the repository's tests.
- **Without a target** (`Target:BaseUrl` empty, the committed default) every journey is skipped with `UITESTS_Target__BaseUrl is not configured; see docs/Platform/Journeys.AutomationTests/automation-tests.md.`, the checks (category `Checks`) run, and the run exits 0.
- **The `dev` profile** targets the local platform: the admin UI on `http://localhost:5173` (`npm run dev`, or `ui-admin` of the Aspire host) and the API on `http://127.0.0.1:7071/api` (`func start`, or `api-functions` of the host). Both must run, and the pool users must have their accounts and the organization `ui-tests` with the project `automation` in the local database: DbCreator seeds them with `stagingSeed__enabled=true` ([Aspire host](../Aspire.Host/local-development.md)). The Aspire host has the resource `ui-tests-journeys` under `ui-automation`, started by hand: every test of the suite, the checks included, headless, with the `dev` profile and its `Target:BaseUrl` passed as a parameter.
- **Results** go to `src/Platform/Journeys.AutomationTests/src/bin/<configuration>/net10.0/TestResults/` under `dotnet run`, or `TestResults/` of the current directory under `dotnet test`: TUnit's HTML report, and `artifacts/<runId>/` with `plan.json`, `results.jsonl` and a folder per journey with its `input.json`, `output.json`, the runs of `sform` (`sform-<n>.txt`) and, after a failure, its screenshot and trace.
- **The working directory** of a journey's runs of `sform` is `<temp>/sform-automation/<run id>/work/<Class>.<Method>-<8 hex digits>`, outside the artifacts, because an export can hold a secret. It is removed when the journey passes and kept, with the list of its files as `work-files.txt` in the artifacts, when it does not.

## Configure

The settings come in layers, each over the one before: `testsettings.json` (committed, no secrets), `testsettings.<profile>.json` for each profile of `UITESTS_PROFILE` (comma-separated), `testsettings.local.json` (git-ignored), the user secrets of the admin suite (`3d07d28d-5b62-432e-9cfc-b53b6b883740`), `UITESTS_*` variables (`UITESTS_Target__ApiBaseUrl`) and `--test-parameter Section:Key=value`.

| Key | Default | Meaning |
|---|---|---|
| `Target:BaseUrl` | empty | The admin UI; empty skips every journey |
| `Target:ApiBaseUrl` | empty | The Storyteller API of that admin UI, with `/api`: `sform`'s `STORYTELLER_ENDPOINT` and the base address of the journey's HTTP client. An absolute `https` URL, or `http` on `localhost` or a loopback address such as `127.0.0.1`, without user info, a query or a fragment (`sform`'s rule) |
| `Target:Organization`, `Target:Project`, `Target:View` | `ui-tests`, `automation`, `default` | Where the target check looks, and the organization of the journeys' disposable projects |
| `Target:SignIn` | `AuthKit` | The sign-in of the admin suite (`AuthKitSignIn`); the mock (`None`, or a `Target:MockScenario`) is refused |
| `Target:EmailDomain`, `Target:ApiTimeoutMs`, `Target:ApiWriteTimeoutMs` | `example.com`, `65000`, `185000` | As in the admin suite: the domain of generated e-mail addresses, and the waits for a read and a write of the API. The target check waits `ApiTimeoutMs` for the API too |
| `Journeys:MaxParallel` | `1` | How many journeys run at once (`JourneyLimit`); on BrowserStack never more than `BrowserStack:MaxParallelSessions` |
| `Cli:Path` | `null` | `42.Platform.Cli.dll` (run as `dotnet <dll>`) or an `sform` executable; `null` runs the build of `src/Platform/Cli/src` that building the suite makes, whose path MSBuild records in `42.Platform.Cli.Automation` |
| `Cli:TimeoutMs` | `120000` | How long one run of `sform` may take before its process tree is killed |
| `Cli:KeepWorkingDirectories` | `false` | `true` keeps the working directory of every journey, also one that passed |
| `Browser:Viewport`, `Browser:TimeZone` | 1440 × 900, `Europe/Prague` | The desktop layout of the admin UI and the time zone of its dates |
| `BrowserStack:Project` | `2S Platform - journeys` | The project name of the sessions on BrowserStack |
| `Output:Normalize` | `\buser_[0-9A-Z]{26}\b` → `<account>` | The id of the leased user's AuthKit account, as in the CLI suite, for example `Modified.By.Id` of a configuration the user saved |
| `Users:Pool` | the admin suite's 8 users | `ui-test-owner-1`, `-owner-2`, `-admin-1`, `-admin-2`, `-contributor-1`, `-contributor-2`, `-reader-1`, `-reader-2` at `42for.software`; the passwords pair with them by position (`Users:Pool:<n>:Password`) |
| `Reporting:CaseSystem` | `Repository` | The case files are the suite's only case system: `Reporting:Repository:CasesPath` `cases` (the copies next to the assembly), `CaseUrlTemplate` the file on GitHub |

The passwords are in the admin suite's user secrets already when that suite runs on the machine. Otherwise set them once (ids 0 to 7 in the order above):

```bash
dotnet user-secrets set "Users:Pool:0:Password" "<password>" --project src/Platform/Journeys.AutomationTests/src
```

The settings' checks fail every journey at once, with each problem on a line of `The UI automation settings are not valid: …`:

- the admin UI's keys, as the admin suite checks them (`Target:EmailDomain must be a domain such as example.com.`, `Target:ApiTimeoutMs 0 is not positive; …`, a name that is no Platform name);
- `Users:Pool is empty; add the pre-provisioned users to testsettings.local.json and their passwords to the user secrets (docs/Platform/Journeys.AutomationTests/automation-tests.md, "Configure").`;
- `Target:ApiBaseUrl '<address>' is not the address of the Storyteller API: an absolute https URL, or http on localhost or a loopback address such as 127.0.0.1, with /api and without user info, a query or a fragment, e.g. http://127.0.0.1:7071/api.` (an address with user info shows it as `***`);
- `The journeys need a real API: the mock of the admin UI has its API inside the browser, where sform cannot reach it. Remove Target:MockScenario and set Target:SignIn to AuthKit.`;
- `Journeys:MaxParallel 0 is not positive; it is how many journeys run at once, e.g. 1.`;
- `Cli:TimeoutMs 500 is less than 1000; it is how long one run of sform may take, e.g. 120000.`;
- the messages of `SformLocator` about the path of `sform` (see [Troubleshooting](#troubleshooting)).

### Profiles

| Profile | Contents |
|---|---|
| `dev` | The local platform: `Target:BaseUrl` `http://localhost:5173` (the redirect URI registered in AuthKit staging) and `Target:ApiBaseUrl` `http://127.0.0.1:7071/api` (`127.0.0.1`, not `localhost`: the API's local host listens on IPv4 only, and with `localhost` each new connection of a .NET client waits about 2 seconds) |
| `recording` | Combine it with a target profile (`dev,recording`): `Recording:Enabled`, `Browser:SlowMoMs` 300, no chapter cards, 1280 × 800. A narrated `recording.webm` of each journey's page with its steps as captions and chapters, the expected result of each step from its case file in `timeline.json`. The runs of `sform` and the calls of the API are not in the video: they are in `output.json` and `sform-<n>.txt`. No review, no store and no publishing |

## The target check

Before the first journey, `JourneyAutomationSetup.CheckTargetAsync` checks the target once, as a pool user on a signed-in page. A failure fails every journey at once with one message after `The target check failed:`, and the run exits 2:

1. The admin UI: `PlatformTargetCheck` of `UI.Admin.Automation`, as in the admin suite. It opens the annotations of `Target:Organization` / `Project` / `View` and fails with the admin suite's messages ([The target check](../UI.Admin.AutomationTests/automation-tests.md#the-target-check)), such as `Target:Organization 'x' was not found: …`.
2. The API: `GET v1/auth/configuration` below `Target:ApiBaseUrl`, anonymous, through `Scope.CreateHttpClient`. It passes on `200` with `application/json` and a JSON object that has a string `Provider`. A `200` alone is not enough: the dev server of the admin UI answers every path with its `index.html` and `200`. Otherwise:

| Answer | Message |
|---|---|
| Another status | `Target:ApiBaseUrl '<api>' does not answer as the Storyteller API: GET v1/auth/configuration gave 404 (Not Found). Set it to the Storyteller API that the admin UI at Target:BaseUrl calls, with /api, e.g. http://127.0.0.1:7071/api.` |
| A page | `… gave 200 with text/html, not the API's auth configuration. …` |
| No content type | `… gave 200 with no content type, not the API's auth configuration. …` |
| Other JSON | `… gave 200 with JSON that is not the API's auth configuration (an object with a string Provider). …` |
| No answer in time | `… gave no answer within 65000 ms (Target:ApiTimeoutMs). …` |
| A transport error | `… gave the error <message>. …`, such as `No connection could be made because the target machine actively refused it. (127.0.0.1:7999)` on Windows or `Connection refused (127.0.0.1:7999)` on Linux |

The check's screenshot, trace and console log are in `artifacts/<runId>/TargetCheck/CheckTarget/`.

## Write a journey

In the guide: [13 Journeys](../../Libraries/Testing/UI.Automation/guide/13-journeys.md).

- **The class.** Derive from `JourneyTest` (`JourneyTest.cs`), put it in `Tests/<Area>/<Class>.cs` with the namespace of its folder (`_42.Platform.Journeys.AutomationTests.Tests.<Area>`), and mark each journey `[Test]`, `[TestCase("JRN-<AREA>-<nn>")]` and `[UserRole(Role.<role>)]` (`Role.Owner` for a journey with a disposable project). `JourneyTest` carries the category `Journey` and the limiter `[ParallelLimiter<JourneyLimit>]` for every class below it.
- **The members of `JourneyTest`.** Each is made at its first use, so a journey that needs no `sform` starts none:

| Member | What it is |
|---|---|
| `Target`, `ApiBaseUrl` | The admin UI's `Target` (`PlatformTarget` of `UI.Admin.Automation`) and `Target:ApiBaseUrl` |
| `App`, `PlatformData` | The app shell of the admin UI and its generated data, as `PlatformTest` makes them: names with the prefix `at-<run id>`, each a placeholder of the output model (`<rst-1>`, `<prj-1>`) |
| `Sform` | A `SformSession` of `Cli.Automation`: `RunAsync(machine, arguments…)` runs `sform` as a machine in a new empty home against `ApiBaseUrl`, in the journey's `WorkingDirectory` (`<work>` in the outputs); each finished run is a `command` observation and an artifact `sform-<n>.txt` |
| `Api` | `Scope.CreateHttpClient(new Uri(ApiBaseUrl))`: each call is an `http` observation of the output model |
| `Organization` | `OrganizationSteps` of `Automation.Shared` with the organization overview of the admin UI as its surface: `CreateDisposableProjectAsync(name)` |
| `CleanUpJourneyAsync()` (virtual) | The journey's own clean-up, such as the deletion of a machine it created. It runs also after a failure, before `Sform` ends; its exception fails an attempt that passed |

- **The steps.** The journey narrates each step of its case with `Step(n, "…")` in order, once, and then calls a step class or a page object. A step class never narrates ([12 Step libraries](../../Libraries/Testing/UI.Automation/guide/12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test)). The step classes a journey uses live in the shared projects: `OrganizationSteps` and `ConfigurationApiSteps` (`ReadResolvedAsync`, a read of the API as a machine) in `Automation.Shared`, `ConfigurationSteps` in `UI.Admin.Automation`, `ConfigurationExportSteps` (`ExportAsync`, `sform story config export … --format json`) in `Cli.Automation`. An action that a journey needs and no project has goes into the shared project of its surface, never into the journey.
- **The clean-up.** `JourneyTest.CleanUpAsync` is sealed: it runs `CleanUpJourneyAsync`, then ends `Sform` (its homes go; its working directory goes when the attempt and the clean-up passed), then the library's clean-up. Each part runs also when one before it failed; one failure is thrown again, several as `AggregateException` `The clean-up of the journey failed more than once.` with the journey's own first. Keep what the clean-up needs in fields of the class: TUnit creates an instance per attempt, so each field belongs to one attempt.
- **Secrets.** The API key of a machine that the journey creates in the admin UI is a secret of the test before the journey gets it: the page object of the dialog registers it before its first check (`OneTimeSecretDialog.WaitForAsync`). A secret that the journey gets in another way goes to `Scope.AddSecret(value)` at once. From then on it is `***` in every report, TUnit's own included ([Secrets in a failure](../../Libraries/Testing/UI.Automation/readme.md#secrets-in-a-failure)), in every text artifact and in the output model, and the screenshot at the end covers the elements that show it; the trace shows what the page shows. Pass it on the request, never on the client: `ConfigurationApiSteps` puts `Authorization: ApiKey <key>` on its request, and an observation keeps no header value but the answer's content type.
- **The output model.** `output.json` holds, per step, the runs of `sform` (`command`: the command line, the exit code, the streams) and the calls of `Api` (`http`: the method and the path below the base address, the status, the content type and the body as JSON). The recording profile's page snapshots are off in CI. See [Observations](../../Libraries/Testing/UI.Automation/readme.md#observations).

A journey takes a machine with an API key where any machine will do: every plan includes the kind, and production offers it, but neither certificates nor client credentials. No journey needs one of those, so the suite has no category for them, and a run against production needs no filter for them.

JRN-CFG-01 (`Tests/Configurations/ConfigurationJourneyTests.cs`) is the example: an Owner creates a disposable project, saves a configuration with `Grüezi & "welcome"` and `30` in the admin UI, creates a machine with an API key there, exports the configuration with `sform` as the machine, reads it from the API with the same key, changes the timeout to `45` in the admin UI and exports it again. Each document is compared whole and typed (`JsonNode.DeepEquals`), so `30` is not `"30"` and an extra key fails. Its clean-up deletes the machine on the project's Machines page, and fails when the machine is not listed there: `The machine <id> is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.`

## The case files

The cases are markdown files of repository mode ([Repository mode](../../Libraries/Testing/UI.Automation/readme.md#repository-mode)), `cases/<folder of Tests>/<class>/<id>.md` in this folder, with YAML front matter (`id`, `title`, `priority`, `test`, the method as `<Class>.<Method>`) and `## Steps` with an `Expected:` line per step. The build copies them to `cases/` next to the test assembly (`LinkBase` `cases` in the project file), where `Reporting:Repository:CasesPath` reads them, also in a run outside the repository.

Every case file has its row in [test-cases.md](test-cases.md), linked as `](cases/<path>.md)`, and the page links no other file. A new journey needs its case file and its row in the same change.

## The checks

Plain TUnit tests of the category `Checks`, `[Unreported]`, without a target; they run in the solution, without a filter and in the workflow `Platform.Journeys.AutomationTests-checks`.

| Test | What it holds |
|---|---|
| `CaseFilesTests.CaseFiles_MatchTheJourneys` | The case files by the repository's rules (`RepositoryCases.Validate`): each parses and is named by its id, the ids are unique, each file names its journey in the file's folder, which links the case, and every journey that links a case has its file; and every journey links a case |
| `CaseFilesTests.CaseFiles_AreCopiedToTheOutput` | The build copied every file, as it is, to `cases/` next to the test assembly; skipped outside the repository |
| `CaseFilesTests.TheIndex_HasEveryCase` | `test-cases.md` links every case file and no other; skipped outside the repository |
| `JourneyClassTests` | Every class below `Tests/` and every `AutomationTest` of the assembly derives from `JourneyTest`, so none runs without the category and the limit; the namespace of `Tests/` and of its folders |
| `JourneySettingsTests` | The committed settings with the `dev` profile have no error; each check of the settings above; `JourneyLimit` (`1` by default, the setting and at least 1, the smaller of the two on BrowserStack) |
| `JourneyTargetCheckTests` | The API part of the target check over a fake handler: only the API's auth configuration passes, every other answer is named for the message |

The admin suite checks the journeys' code too, in its target-free checks: `JourneyNarrationTests` (category `Narration`: each journey starts every step of its case, in order, once; every folder of `Tests/` is narrated; every case a journey links has its file), `StepClassTests` (no step class of the shared projects or of the three suites narrates) and `RegexOptionsTests` (the journeys' regex options are ones Playwright takes):

```bash
dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"
```

## CI: `Platform.Journeys.AutomationTests.yml`

`.github/workflows/Platform.Journeys.AutomationTests.yml` runs the journeys on `ubuntu-latest`, by hand (`workflow_dispatch`) or from another workflow (`workflow_call`). It has no push or pull request trigger. `Platform.Journeys.AutomationTests-checks.yml` runs the checks on every pull request and push to `main` that touches the suite, `Automation.Shared`, `UI.Admin.Automation`, `Cli.Automation`, `src/Platform/Cli/src`, the UI.Automation libraries, this folder, `Directory.Packages.props` or itself: it builds the suite (and so `sform`) and runs `--treenode-filter "/**[Category=Checks]"`, without a secret.

| Input | Default | Meaning |
|---|---|---|
| `profile` | empty | Settings profiles, comma-separated (e.g. `recording`) |
| `filter` | `/**[Category=Journey]` | TUnit's tree node filter; empty runs every test, the checks included |
| `target_url`, `api_url` | empty | The admin UI and its API (with `/api`), always together; both empty for the environment's variables. Ignored with `local_platform` |
| `local_platform` | `false` | Starts the platform in the job and tests it with the `dev` profile |

- **The local platform** (`local_platform`, environment `test.42.Platform.Journeys.AutomationTests`): the Cosmos DB vNext emulator and Lowkey Vault with the images that `CosmosTestEmulator.cs` and `LowkeyVaultTestContainer.cs` pin (read from those files at run time), Azurite, all on `127.0.0.1`; DbCreator with `stagingSeed__enabled=true`; the Debug API with `func start` (Azure Functions Core Tools 4.15.2 from npm) and the admin UI with `npm run dev` on `http://localhost:5173`, signed in through AuthKit staging. The step `Local platform – no error reporting` removes the Sentry DSNs of `local.settings.json` and `app.config.json` and fails while one is left; the admin UI runs with empty `VITE_SENTRY_DSN` and `VITE_POSTHOG_PROJECT_TOKEN`. The Debug API skips the role checks of users (`DEV_AUTH`), so a journey about a refusal needs a deployed target.
- **A deployed target** (environment `prod.42.Platform.Journeys.AutomationTests`): `target_url` and `api_url`, or the environment's variables `UITESTS_TARGET_BASE_URL` and `UITESTS_TARGET_API_URL`, and the optional `UITESTS_TARGET_ORGANIZATION`, `UITESTS_TARGET_PROJECT`, `UITESTS_TARGET_VIEW` and `UITESTS_TARGET_EMAIL_DOMAIN`. The run's name shows both addresses. Refused inputs: `target_url without api_url: …`, `api_url without target_url: …`, and `No target: set target_url and api_url, or the variables UITESTS_TARGET_BASE_URL and UITESTS_TARGET_API_URL of the environment prod.42.Platform.Journeys.AutomationTests, or run with local_platform.`
- **The secrets** `UITESTS_USER_0_PASSWORD` to `UITESTS_USER_7_PASSWORD`, in the order of the pool, reach only the steps `Run` and `Mask the secrets in the results`. A caller may pass them; a secret of the job's environment wins.
- **The run.** `Run` builds nothing (`--no-build` after `Build`), sets `UITESTS_Output__AriaSnapshots=false` (the public artifact keeps `output.json`, so it holds no snapshot of a page; the message of a failed `Expect` still has one, with the key of a machine as `***`) and keeps `run.log`. `Fail without a passed journey` writes the outcomes and the journeys to the job summary and fails the job when no journey passed: `No journey passed: <n> failed, <n> skipped, <n> blocked.` (failed counts Failed, Timeout and Cancelled), or `No journey ran; read run.log.`
- **The artifact** `journeys-automation-<local|target>-<profile|base>-<attempt>`, 7 days, only after a failure or a cancel: `plan.json`, `results.jsonl`, `run.log`, the TRX report, and each journey's `input.json`, `output.json`, `sform-<n>.txt` and screenshots. It is the copy that the step `Mask the secrets in the results` makes right after `Run`, also after a cancel (`TestResults/journeys-automation-masked`), with the pool's passwords, in every form a file can hold, and the credentials of every machine replaced in all of these files; without its success nothing is uploaded. The step then writes the run's part of the job summary (`summary.md`); `Run` filters such credentials out of the log ([the masking of a run's results](../../../src/Platform/Automation.Shared/README.md#the-masking-of-a-runs-results)). Traces, videos, the files of a recording and TUnit's HTML report never go into it.
- **Concurrency.** The group `ui-admin-automation-target`, shared with `Platform.UI.Admin.AutomationTests.yml`: one run at a time, the others queued, none cancelled ([One suite at a time on a target](#one-suite-at-a-time-on-a-target)).

```bash
# once the workflow is on main
gh workflow run Platform.Journeys.AutomationTests.yml -f local_platform=true
gh workflow run Platform.Journeys.AutomationTests.yml -f target_url=https://<admin UI> -f api_url=https://<API>/api
```

### After the merge

The owner's steps, which no pull request can take (spec, section 11):

1. Create the environment `test.42.Platform.Journeys.AutomationTests` and restrict it to `main` (Settings > Environments > Deployment branches and tags): its secrets are the pool's passwords.
2. Add its secrets `UITESTS_USER_0_PASSWORD` to `UITESTS_USER_7_PASSWORD`, in the order of the pool: owner-1, owner-2, admin-1, admin-2, contributor-1, contributor-2, reader-1, reader-2.
3. Run `gh workflow run Platform.Journeys.AutomationTests.yml -f local_platform=true`. Its first pass is the first journey run in CI; the job has never run on GitHub before.
4. Once a deployed target exists, create `prod.42.Platform.Journeys.AutomationTests` the same way, with the variables `UITESTS_TARGET_BASE_URL` and `UITESTS_TARGET_API_URL`, and give it required reviewers: whoever starts a run chooses where the pool's passwords are typed and where the key of the journey's machine goes.

## Troubleshooting

In the guide: [16 Troubleshooting](../../Libraries/Testing/UI.Automation/guide/16-troubleshooting.md), for the messages of the platform; this table has the suite's own.

| Symptom | Cause |
|---|---|
| Every journey fails at once with `The UI automation settings are not valid: … Users:Pool:<n>:Password is required` | The pool's passwords are not in the admin suite's user secrets (or `UITESTS_Users__Pool__<n>__Password`) |
| A journey fails, or its users' tests in the admin suite fail at a page load, while both suites run | The admin suite and the journeys ran at the same time against one target ([One suite at a time on a target](#one-suite-at-a-time-on-a-target)) |
| `… does not answer as the Storyteller API: GET v1/auth/configuration gave 200 with text/html, not the API's auth configuration. …` | `Target:ApiBaseUrl` points at the admin UI (its dev server answers every path with its page): set it to the API, `http://127.0.0.1:7071/api` locally |
| `… gave the error No connection could be made because the target machine actively refused it. (127.0.0.1:7999)` (`Connection refused` on Linux) | Nothing listens on the port of `Target:ApiBaseUrl`: start the API (`func start` in `src/Platform/Storyteller/Api.Functions/src`, or the Aspire host), or fix the port |
| `… gave no answer within 65000 ms (Target:ApiTimeoutMs)` | The API is starting (a first `func start` builds it) or hangs: wait for it, then run again |
| `The path of sform is unknown: the build recorded none (build the tests with dotnet build, which builds src/Platform/Cli/src too), and Cli:Path is not set.` | The suite was not built with `dotnet build` (for example a copy of its output), so no path is recorded in `42.Platform.Cli.Automation` |
| `sform is not built at '…'; build the tests with dotnet build, which builds src/Platform/Cli/src too, or set Cli:Path.` | The recorded build is gone, for example after `dotnet clean` of the CLI: build the suite again |
| `The journeys need a real API: the mock of the admin UI has its API inside the browser, where sform cannot reach it. …` | A layer sets `Target:MockScenario` or `Target:SignIn` `None` (such as the admin suite's `mock` profile in `UITESTS_PROFILE`): the journeys have no mock target |
| `sform story config export rst.… --export first.json --format json did not succeed: exit 44 (Unauthorized), expected 0 (Success).` | The API refused the journey's machine: the deployment turns off the credential kind `ApiKey` (`MachineAuth:DisabledCredentialKinds`), the organization's machine authentication policy asks for another kind, or `Target:ApiBaseUrl` is another deployment than the admin UI's. The output in the message has the API's error |
| `GET v1/…/configuration/rst.…/resolved gave 401 (Unauthorized): the status is not 200. The body: …` | The same refusal of the machine, through the API |
| `The machine <id> is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.` | JRN-CFG-01's clean-up found no row of its machine (no access, an error of the page): delete the machine in the admin UI, in the journey's disposable project |
| `The clean-up of the journey failed more than once.` | Several parts of the clean-up failed: the inner exceptions, the journey's own first, name each |
| Every journey is Blocked with `No free user with … within … s` | Another run leases the pool, or the pool has no user of the journey's role |
