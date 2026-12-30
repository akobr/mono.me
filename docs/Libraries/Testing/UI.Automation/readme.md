# UI Automation

> Learning the platform? Start with [the development guide](guide/readme.md): it explains each concept with an example of the two suites, in reading order. This page is the reference.

A small framework for browser tests of a deployed web application on **Playwright** (`Microsoft.Playwright`), with the **TUnit** test engine, test management (**Testiny**, or the cases as files of the repository), recording stores (a folder or **Azure Blob**) and browsers on your machine or on **BrowserStack**. It is seven packages under `src/Libraries/Testing/UI.Automation.*`; the first consumer is the Platform's admin UI suite, [`src/Platform/UI.Admin.AutomationTests`](../../../Platform/UI.Admin.AutomationTests/automation-tests.md), and tests without a browser (a command line against the same target, the CLI's suite of the spec [2026-11-08 CLI Automation Testing Project](../../../Platform/Cli.AutomationTests/specs/2026-11-08%20CLI%20Automation%20Testing%20Project.md)) run on it too (see [Tests without a browser](#tests-without-a-browser-automationtest)).

These libraries are the core of **tHolistic**, the testing platform of the 2S Platform: [tholistic.md](tholistic.md) describes the platform, and [tholistic-plan.md](tholistic-plan.md) its roadmap and decisions. This page stays the reference of the libraries.

What the framework owns: layered settings (`testsettings*.json`, user secrets, `UITESTS_*` variables, `--test-parameter`), browsers and their contexts, a pool of pre-provisioned users with cached sign-ins, seeded test data, artifacts (screenshots, traces, videos, console logs), the input and output models of each attempt with their diff against a base, a check of the target before the first test, retries, a reporting pipeline with a replayable results file, the test management providers (runs, the steps of cases, recordings published and read back) and the recording stores. What a consuming project owns: how its users sign in, the extra settings of its target, its page objects, data generators and tests.

Spec and reviews: [2026-10-31 UI Automation Testing Project](../../../Platform/UI.Admin.AutomationTests/specs/2026-10-31%20UI%20Automation%20Testing%20Project.md) (sections 1–4 and 6 are the libraries); the reviews of Phases 1 and 2 are next to it, in [its `reviews/`](../../../Platform/UI.Admin.AutomationTests/specs/reviews/), the reviews of the libraries' Phases 3 to 5 (Testiny, BrowserStack, the target check and the security fixes) in [`specs/reviews/`](specs/reviews/) here, and the Platform's Phase 5 (the CI workflow) again next to the spec. Tests without a browser and the shared Platform library come from Phase 2 of the [CLI Automation Testing Project](../../../Platform/Cli.AutomationTests/specs/2026-11-08%20CLI%20Automation%20Testing%20Project.md), reviewed in [`specs/reviews/`](specs/reviews/2026-11-08%20Phase%202%20of%20CLI%20Automation%20Testing%20Project.md) here. The test management providers, repository mode and the recording stores come from tHolistic's Phase 2, the spec [2026-12-19 Test Management Providers](specs/2026-12-19%20Test%20Management%20Providers.md). The input and output models come from the specs [2026-12-20 Input and Output Models of a Test](specs/2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md) and [2026-12-21 Input and Output Models, Corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md), reviewed in [2026-12-22 Input and Output Models](specs/reviews/2026-12-22%20Input%20and%20Output%20Models.md).

## Packages

| Package | Namespace | Depends on | Contains |
|---|---|---|---|
| `42.Testing.UI.Automation.Abstractions` | `_42.Testing.UI.Automation` | `Microsoft.Extensions.Configuration.Abstractions` | `[TestCase]`, the category names, the run, test, result and artifact records (`ArtifactKind`, with `InputModel` and `OutputModel`); the test management contracts: `ITestManagementProvider` (`System`, `NormalizeCaseId`) and its capabilities, the reporter (`ITestRunReporter`, `ITestRunReporterProvider`, `TransientReporterException`), the steps of cases (`ITestCaseStepSource`), publishing (`ITestRecordingPublisher`) and reading recordings (`ITestRecordingSource`) with their providers; the recording sets (`RecordingSet`, `RecordingSetFiles`, `RecordingSetName`); the recording store (`IRecordingStore`, `IRecordingStoreProvider`, `RecordingStoreSets`, `RecordingStoreConflictException`); the reviewer (`IRecordingReviewer` and its provider) |
| `42.Testing.UI.Automation.Runtime` | `_42.Testing.UI.Automation.Runtime` | Abstractions, `Microsoft.Playwright` 1.63.0, `Microsoft.Extensions.Configuration` (Json, Binder, UserSecrets), `Microsoft.Extensions.Logging.Abstractions`, `Bogus`, `TestableIO.System.IO.Abstractions` | engine-neutral: settings loader and validation, `IUiAutomationSetup`, `AutomationSession`, `TestScope`, the target check, the set-up of a shared fixture in a scope of its own (`AutomationSession.SetUpSharedAsync`, `SharedFixtureException`), browser providers (Local, BrowserStack), user pool, `ISignInFlow` and the storage-state cache, `SeededData`, artifacts, the reporting dispatcher and `results.jsonl`, the plan of a run (`RunPlan`, `RunPlanFile`, `PlanCases`, namespace `…Runtime.Planning`), the case system (`CaseSystem`, `Reporting:CaseSystem`), the recording store of `Recording:Store` (the built-in `Folder` store), the reader of the tests' JSON models (`ScenarioModels`, namespace `…Runtime.Scenarios`), the input and output models of an attempt (`PlaceholderMap`, `OutputModel`, `CommandOutput`, `InputModelFile`, `OutputModelFile`, namespace `…Runtime.Models`), the HTTP client of a scope whose calls are observations (`TestScope.CreateHttpClient`, its handler in `…Runtime.Http`) and their diff (`OutputModelDiff`, `OutputDiffReport`, `OutputDiffMarkdown`, `GitCommitAncestry`, namespace `…Runtime.Models.Diff`) |
| `42.Testing.UI.Automation.Runtime.TUnit` | `_42.Testing.UI.Automation.Runtime.TUnit` | Runtime, `TUnit.Core` 1.78.0 | the TUnit adapter: `AutomationTest` and `UiTest` (with `Placeholders`, `Fill`, `Observe` and `ObserveAsync`), the session hooks (`UiAutomationSession`), which also write the plan of a run, `JsonModels` and the identity of a test (`TestIdentityFactory`), the base class of shared fixtures (`SharedFixture`) and its rules (`SharedFixtureRules`), `[UiAutomationSetup<T>]`, `[Elementary]`, `[Area]`, `[Serial]`, `[RequiresProvider]`, `[RequiresEngine]`, `[ConfiguredRetry]`, `[ReportResults]`, `[Unreported]`, `[BrowserStackSessionLimit]` |
| `42.Testing.UI.Automation.Reporting.Testiny` | `_42.Testing.UI.Automation.Reporting.Testiny` | Abstractions, `Microsoft.Extensions.Configuration.Binder`, `Microsoft.Extensions.Http`, `Microsoft.Extensions.Logging.Abstractions`, `TestableIO.System.IO.Abstractions` | `TestinyReporterProvider` (every capability), `TestinyTestRunReporter`, `TestinyStepSource`, `TestinyRecordingPublisher`, `TestinyRecordingSource`, `TestinyOptions`, `TestinyClient` (API v1) |
| `42.Testing.UI.Automation.Reporting.Repository` | `_42.Testing.UI.Automation.Reporting.Repository` | Abstractions, `Microsoft.Extensions.Configuration.Binder`, `Microsoft.Extensions.Logging.Abstractions`, `TestableIO.System.IO.Abstractions`, `YamlDotNet` | Repository mode, the system `Repository`: `RepositoryProvider` (every capability), the case files (`RepositoryCaseParser`, `RepositoryCase`), `RepositoryOptions`, the check of a suite's case files (`RepositoryCases.Validate`, `RepositoryTest`) (see [Repository mode](#repository-mode)) |
| `42.Testing.UI.Automation.Storage.AzureBlob` | `_42.Testing.UI.Automation.Storage.AzureBlob` | Abstractions, `Azure.Storage.Blobs`, `Azure.Identity`, `Microsoft.Extensions.Configuration.Binder` | `AzureBlobRecordingStoreProvider`, the recording store of the kind `AzureBlob` (see [The recording store](#the-recording-store)) |
| `42.Testing.UI.Automation.Review.Anthropic` | `_42.Testing.UI.Automation.Review.Anthropic` | Abstractions, `Anthropic` (the official Claude SDK), `Microsoft.Extensions.Configuration.Binder` | `AnthropicRecordingReviewerProvider`, `AnthropicRecordingReviewer`, `AnthropicReviewOptions`: the QA review of recordings with Claude (see "QA review") |

```
Abstractions  ←  Runtime  ←  Runtime.TUnit
Abstractions  ←  Reporting.Testiny
Abstractions  ←  Reporting.Repository
Abstractions  ←  Storage.AzureBlob
Abstractions  ←  Review.Anthropic
Runtime.TUnit + a test management provider (+ a store, TUnit, Bogus)  ←  the test project (sign-in flow, target settings, pages, data, tests)
```

All seven are `net10.0`, packable, StyleCop-clean, and versioned with the repository (no own `version.json`). The libraries reference `TUnit.Core` only; the `TUnit` package (engine and entry point) belongs to the test project. Each has a short `package-readme.md` in `docs/Libraries/Testing/<project>/` that its NuGet package carries.

## How a run works

1. **Before discovery** (`[Before(TestDiscovery)]` of `UiAutomationSession`, in the library; TUnit runs the static hooks of a referenced library): the setup named by `[assembly: UiAutomationSetup<T>]` is created, the settings load (with the raw `--test-parameter` values and the setup's `Validate`), and `Execution:MaxParallelTests` goes to TUnit, whose `--maximum-parallel-tests` and `TUNIT_MAX_PARALLEL_TESTS` still win. Settings that do not load are logged once and kept: every UI test fails with the message instead of TUnit's discovery failing.
2. **Registration**: `[RequiresProvider]`/`[RequiresEngine]` skip, `[ConfiguredRetry]` sets the retry limit, `[BrowserStackSessionLimit]` installs its limiter, all from the settings loaded in step 1.
3. **Before the first test** (`[Before(TestSession)]`): in a replay (`Reporting:ReplayFile`) the results file goes to the reporters. Otherwise the adapter builds the [plan of the run](#the-plan-of-a-run) from TUnit's selected tests; without `Target:BaseUrl` it writes `plan.json` and nothing starts. With a target `AutomationSession.StartAsync` runs, with every selected test as planned: it resolves the sign-in flow, builds the user pool, picks the run id (`yyyyMMdd-HHmmss-xxxx`) and the data seed, creates `<ArtifactsPath>/<RunId>/` and writes `plan.json` into it, reads the setup's names of the target (`TargetPlaceholders`, see [Input and output models](#input-and-output-models)), starts the browser provider when a selected test is a `UiTest` (the Local provider launches its browser now, so missing browsers fail at once; a run of `AutomationTest`s without a browser starts it only when a test or the check asks for one, see [Tests without a browser](#tests-without-a-browser-automationtest)), applies the device, sets Playwright's `Expect` timeout (process-wide in Playwright, so a process runs one session at a time), describes the run, creates the reporters (their settings are validated here), logs the effective settings with secrets as `***`, runs the setup's **target check**, and only then starts the reporters (a Testiny run is created) and writes the first line of `results.jsonl`. Any failure stops the start: the browsers close, reporters that started complete, and every UI test fails at once with the message.
4. **Each UI test** (before its hooks, TUnit initializes the [shared fixtures](#shared-fixtures) of its class, once per key and run; then the `[Before(Test)]`/`[After(Test)]` hooks `BeginUiTest`/`EndUiTest` of `AutomationTest`, which `UiTest` derives from, delegating to `TestScope`): skip a test that does not run in the session (`GetSkipReason`), lease a pool user (`RequiredUser`); a `UiTest` then acquires a browser, create a context signed in from the cached storage state (the user signs in once per session, in a throw-away untraced context), start tracing, capture the console, page errors and failed requests, open the page; after the body: the end of the last step for the output model (`CompleteStepsAsync`, so the model shows the page as the test left it), `CleanUpAsync`, the screenshot, trace and video per the `Execution` policies, the refreshed sign-in back to the cache, `input.json` and `output.json` per `Output`, `console.log`, close the contexts, release the browser (BrowserStack marks the session), return the users, report the final attempt and attach the artifacts to TUnit's result (HTML and TRX reports).
5. **Tests that do not report themselves** (not derived from `AutomationTest` or `UiTest`, skipped by an attribute, which runs no hooks, or by `GetSkipReason`, before their scope existed) are reported by `[assembly: ReportResults]`. A class marked `[Unreported]` (a check of the project itself, e.g. of the tests' sources, that links no case) is neither in the planned tests of `results.jsonl` nor reported, so `Reporting:UnmappedTests` does not count its tests; `plan.json` lists its tests with `"reported": false`.
6. **After the last test** (`[After(TestSession)]`): the dispatcher drains and completes every reporter, the browsers close, the totals and every reporter's run URL go to the terminal (`ui-automation: Testiny run: https://…`), and `results.jsonl` is attached to the session's result, as `plan.json` was before the first test. With `Reporting:UnmappedTests` `Fail` and a test without a case, the session fails. When TUnit ran no `[Before(TestSession)]`, because every selected test was skipped by an attribute or failed at discovery, this hook writes the plan.

The terminal shows the session's lines with the prefix `ui-automation:` (standard output; standard error under `--list-tests`; nothing under `--server`, where an IDE or `dotnet test` drives the process: `dotnet test` passes `--server dotnettestcli` and prints a module's output only when it exits with an error, so the run URLs and the seed of a passing run are in `results.jsonl`, or on the terminal of `dotnet run`).

## Settings

### Layers and profiles

`UiAutomationSettingsLoader.Load` reads, each layer over the one before:

1. `testsettings.json` next to the test assembly (the committed defaults);
2. `testsettings.<profile>.json` for each profile, comma-separated and in order; the profile list comes from `UiAutomationSettingsOptions.Profile`, else `--test-parameter Profile=…`, else `UITESTS_PROFILE`. A named profile whose file is missing fails, also without a target;
3. `testsettings.local.json` (git-ignored overrides for the IDE);
4. the user secrets of the test assembly (its `UserSecretsId`);
5. `UITESTS_*` environment variables, `__` between sections (`UITESTS_Target__BaseUrl`, `UITESTS_Users__Pool__0__Password`);
6. `--test-parameter Section:Key=value` (TUnit cuts a value at its second `=`, so the adapter reads the raw command line: `Target:BaseUrl=https://x/?a=b` arrives whole).

**`Users:Pool`** is not merged by index: the highest layer that sets any `Users:Pool:<n>:Email` defines the pool (none of the lower layers' entries survive), and `Users:Pool:<n>:Password` of any layer (typically the user secrets) applies by index onto it; a password of an index the pool lacks (also one the winning layer sets alone) is ignored. Without any `Email` the layers merge as usual.

JSON files may have comments and trailing commas; a file that is not a JSON object fails. The test project copies the files to its output (`<None Update="testsettings*.json" CopyToOutputDirectory="PreserveNewest" />`).

**Skip mode**: without `Target:BaseUrl` nothing else is validated, no browser starts and every UI test is skipped with `UITESTS_Target__BaseUrl is not configured; see <IUiAutomationSetup.ReadmeHint>.`; an all-skipped run exits `0`.

**Validation** (with a target): every error is collected and thrown together, naming the key and, for a secret, where to set it. After it the runtime lowers `Execution:MaxParallelTests` to the pool size (a warning) and warns when `MaxParallelTests × 2` exceeds the pool (a test that leases a second user may wait).

**Secrets**: a key is a secret when a segment contains `Password`, `AccessKey`, `ApiKey`, `Secret`, `Token` or `ConnectionString` (case-insensitive); the logged settings, run descriptions and reports show it as `***` (an empty one stays empty, so a missing password is visible). The query of a `ContainerUrl` (`Recording:Store:AzureBlob:ContainerUrl`), which may hold a SAS, is a secret too: it shows as `?***`, while the address stays. In a text that leaves the process, the `AccountKey` and the SAS of a connection string are masked on their own too. Secrets never go into a committed file: user secrets locally, `UITESTS_*` variables in CI. The values of the secrets are redacted too (with the password in the user info of `Target:BaseUrl`, as written and URL-decoded; also in the logged settings), as is, trimmed, URL-encoded and JSON-escaped (`SettingsRedaction.CreateRedactor`); a secret of fewer than 4 characters is not, as it would mask ordinary text, and the settings warn about it: Playwright's call log of a fill or a type keeps the typed value, so the failure message, stack trace and output of every report (`AutomationSession.CreateReport`, so `results.jsonl`, every reporter and BrowserStack's session reason), the message of a failed target check and every line of the TUnit adapter's `ui-automation:` log show them as `***`; the reports also show the pool users' e-mails as `***`. A secret the settings do not know, produced during a test (a machine's new API key, a printed token), is masked in that test's artifacts and report once the test registers it with `Scope.AddSecret`. The failure that TUnit shows in its own reports is masked in the same way ([Secrets in a failure](#secrets-in-a-failure)).

A consuming project reads its own keys with `settings.Bind<T>("Section")` (cached per type and section), e.g. a `Target` extension that derives from `TargetSettings`.

### `Target`

| Key | Default | Meaning |
|---|---|---|
| `BaseUrl` | empty | The application, an absolute `http`/`https` URL and the `BaseURL` of every context (relative paths stay below it); empty is skip mode |
| `SignIn` | unset | The `Name` of a registered `ISignInFlow`, `None` (a target that is signed in already, or a public site), or unset for the first registered flow (`None` without one). Passwords are required only when the flow says so |

### `Browser`

| Key | Default | Meaning |
|---|---|---|
| `Provider` | `Local` | `Local` (the installed Playwright's browsers) or `BrowserStack` |
| `Engine` | `chromium` | `chromium`, `firefox` or `webkit`, for the Local provider; BrowserStack derives the engine from `BrowserStack:Browser` |
| `Channel` | `null` | A branded Chromium of the Local provider (`chrome`, `msedge`, `chrome-beta`, …); Chromium only |
| `Headless` | `true` | |
| `SlowMoMs` | `0` | Playwright's slow motion per action |
| `Device` | `null` | A Playwright device descriptor (`Pixel 7`, `iPhone 15`, …), mobile emulation; wins over `Viewport`. Firefox does not emulate `isMobile` (a warning; viewport, user agent and touch stay) |
| `Viewport` | `1440` × `900` | `Width` and `Height` without a device |
| `Locale` | `en-US` | `null` for the browser's own |
| `TimeZone` | `UTC` | An IANA time zone; `null` for the machine's |
| `ColorScheme` | `light` | Playwright's `ColorScheme`: `light`, `dark` or `noPreference` |

HTTPS errors are ignored for a `localhost` target only.

### `Execution`

| Key | Default | Meaning |
|---|---|---|
| `MaxParallelTests` | `4` | Handed to TUnit before discovery; lowered to the pool size; TUnit's `--maximum-parallel-tests` and `TUNIT_MAX_PARALLEL_TESTS` win |
| `Seed` | `null` | The session seed of the generated data; random and logged when unset, so `--test-parameter Execution:Seed=<n>` repeats a run's data |
| `ActionTimeoutMs` | `10000` | Default timeout of a Playwright action in the test's contexts |
| `NavigationTimeoutMs` | `30000` | Default navigation timeout |
| `ExpectTimeoutMs` | `10000` | Playwright's `Expect` timeout, set once per process |
| `Retries` | `0` | How often a failed test runs again (0–10); see "Retries" |
| `Trace` / `Screenshot` / `Video` | `OnFailure` / `OnFailure` / `Off` | `Off`, `OnFailure` (kept for a test that did not pass or skip) or `Always` |
| `ArtifactsPath` | `TestResults/artifacts` | Relative to the test assembly's directory (or absolute); the run writes to `<ArtifactsPath>/<RunId>/` |
| `ComparePlan` | `null` | The `plan.json` of another run, relative to the test assembly's directory (or absolute): the run logs how its own plan differs from it, and nothing else changes; see [The plan of a run](#the-plan-of-a-run). Empty: no comparison |

### `Output`

The input and output models of each attempt, `input.json` and `output.json`; see [Input and output models](#input-and-output-models).

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Builds the output model and writes both files. Off: no observation, no snapshot and no file. `Placeholders` and `Fill` work either way, because tests depend on them |
| `Keep` | `Always` | When an attempt that is not recorded keeps the two files: `Off`, `OnFailure` (an attempt that did not pass or skip) or `Always`, as the `Execution` policies. **A recorded attempt** (`Recording:Enabled`) keeps both whatever `Keep` says, because its set is published with them |
| `AriaSnapshots` | `false` | The ARIA snapshot of the scope's page at the end of each step: the observations `page` and `url` (see "Snapshots of the page") |
| `AriaRoot` | `main` | The locator of the snapshot; `body` when it matches nothing |
| `MaxLines` | `200` | The lines each array of an observation keeps (a stream, a screen, a snapshot); the lines left out are counted in its `truncated` |
| `MaxValueLength` | `2000` | The characters each line and string keeps; a longer one is cut and ends with `…` |
| `Normalize` | `[]` | The suite's patterns, each a `Pattern` (a .NET regular expression, culture-invariant, with a timeout of 1 s) and its `Replacement`, applied after the placeholders, `<time>` and `<guid>` |

- **Layers.** `Output:Normalize` resolves like `Users:Pool`: the highest layer that gives an entry gives the whole list, so the patterns of two layers never mix by index. An empty list in a higher layer does not clear a lower one.
- **Checks.** `Output:MaxLines must be at least 1.`, `Output:MaxValueLength must be at least 1.`, `Output:AriaRoot must not be empty.`, `Output:Normalize:<n>:Pattern must not be empty.` and `Output:Normalize:<n>:Pattern is not a valid regular expression: <message>`. The logged settings show the section.
- **A new pattern.** A published output keeps the text of the patterns it was written with, and the output diff takes out only what its own rules know, not the suite's patterns. So an output with such a value differs once from a base written with fewer patterns.
- **The suites.** The CLI suite's `testsettings.json` has four patterns: sform's times without a `T` (`<time>`), dates alone (`<date>`), the id of the leased user's AuthKit account (`<account>`) and sform's version (`<version>`). The admin suite's `recording` profile turns `AriaSnapshots` on, with `AriaRoot` `body` (the admin UI has no `main` landmark, and its dialogs and toasts are children of `body`), `MaxLines` `1500`, and patterns for the RSA keys some tests generate (`<public-key>`, `<key>`), the timer of a toast, every date of the page (those the mock computes from today, and those a test types) with the time and the zone beside it, the times ago at an edge, and the random ids, thumbprints and key versions of what a test makes ([What the outputs leave out](../../../Platform/UI.Admin.AutomationTests/automation-tests.md#record-a-test)).

### `Recording`

A narrated video of each test with a page; see "Recording mode". Checked only while `Enabled` is `true`, except `Store`: the recording store is checked and made whenever a `Recording:Store` section exists, also outside recording mode and in a replay, because repository mode reads and writes it (see [The recording store](#the-recording-store)).

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | Record every test with a page (local browsers only: `Browser:Provider` `Local`) |
| `Width` / `Height` | `1280` / `800` | The largest frame of the video; the page keeps its aspect ratio inside it (a phone's portrait page too) |
| `Quality` | `80` | The quality of the frames, 0–100 |
| `ShowActions` | `true` | A cursor, a dot at the action point and the action's label (written as code) on every action; off for a test that signs in itself |
| `ActionPosition` / `ActionDurationMs` | `Bottom` / `800` | Where the action's label shows (`TopLeft`, `Top`, `TopRight`, `BottomLeft`, `Bottom`, `BottomRight`) and how long |
| `ChapterCards` | `true` | A title card at the start of each step, with the case step's expected result; the test waits while it shows. `false`: no card and no `StepHoldMs`, so the video is shorter; the steps stay in the captions, the chapters and the timeline, and the expected results in the timeline (the recording player shows them) |
| `ChapterDurationMs` / `ChapterDurationPerCharacterMs` / `MaxChapterDurationMs` | `1200` / `30` / `4000` | How long a card shows: the base, plus per character of the expected result, at most the maximum; the test waits while it shows |
| `StepHoldMs` | `700` | The pause before the next step's card, so the captions of a step's last verifications show over the step; only with `ChapterCards` |
| `EndHoldMs` | `1500` | The pause on the last frame |
| `MinCaptionMs` | `1200` | The least time a verification's caption stays; at most three show at once, a burst waits for a free line |
| `Terminal:Columns` / `Terminal:Rows` | `100` / `26` | The size of a terminal recording's screen, in characters (see "Terminal recordings") |
| `Terminal:Prompt` | `$ ` | The prompt before each typed command |
| `Terminal:TypingMs` / `Terminal:MaxTypingMs` | `30` / `1500` | The time per typed character of a command, and the most a command takes to type (a long one is typed faster) |
| `Terminal:CommandPauseMs` / `Terminal:RunPauseMs` | `300` / `600` | The pause after a typed command, and after a run's output |
| `Terminal:MaxIdleMs` | `800` | The longest pause between two lines of output; a longer wait of the real run is cut to it |
| `Terminal:VerificationMs` | `700` | How long each verification holds the frame |
| `Terminal:LeadMs` | `500` | The empty terminal before the first command |
| `Tests` | `null` | A file of the tests to record, `recording-selection.json`, written by the consuming project's selector. Every other test is skipped as not selected. A test is `<Class>.<Method>`, and an entry's `variant` names one variant of the JSON models (`null`: every variant of the method); an entry with `phone` is taken by a phone session only. The entry's `sourceHash`, and its `source` (the test's file, relative to the repository root) and `line`, go into the test's `timeline.json` |
| `Publish` | `false` | Publishes each recording of a test that passed (see "Publishing") and lists it in `recordings.jsonl` of the run; needs `Commit` |
| `Commit` / `Branch` / `PullRequest` | `null` | What the recordings are of: in the timeline and in the name of a published set. The recording script sets them; the run's git values when unset |
| `Review:Enabled` | `false` | The QA review of each recording of a test that passed (`review.json`, see "QA review") |
| `Review:Reviewer` | `null` | The reviewer whose section to use when several are configured; the first configured provider when unset |
| `Review:<Name>` | | A reviewer's section, e.g. `Review:Anthropic` (see "QA review") |
| `Store:Kind` | `null` | The recording store: `Folder` (built in) or a kind of the setup's `RecordingStoreProviders`, e.g. `AzureBlob`. Required when `Recording:Store` is set; an unknown kind fails the load, with a hint when it is `AzureBlob` and its package is not registered |
| `Store:Prefix` | `null` | `/`-separated names under which the store keeps every file, e.g. `recordings/cli`; none empty, `.` or `..` |
| `Store:Folder:Path` | `null` | The folder of the `Folder` store, relative to the test assembly's directory (or absolute); required with that kind |
| `Store:AzureBlob:ContainerUrl` / `ConnectionString` / `Container` | `null` | The `AzureBlob` store (package `42.Testing.UI.Automation.Storage.AzureBlob`): the container's URL, signed in with `DefaultAzureCredential` or a SAS in its query; or a connection string (a secret, user secrets or `UITESTS_Recording__Store__AzureBlob__ConnectionString` only) with the container's name. The URL, or the connection string with the container, is required |

### `Users`

| Key | Default | Meaning |
|---|---|---|
| `LeaseTimeoutSeconds` | `120` | How long a lease waits for a free user before the test is **Blocked** (`No free user with role X …`) |
| `Pool` | `[]` | The pre-provisioned users: `Email` (required, unique), `Password` (a secret; required when the sign-in flow needs one), `DisplayName`, `Roles` (a list, matched by a test's `UserRequirement`: at least one of its roles, none of its `Except` roles) |

A user is never held by two running tests; `TestUser.ToString()` and every report show only `Users:Pool:<n> (u-<hash of the e-mail>)`, never the e-mail or the password (both are `***` in a failure's message and stack trace too).

### `BrowserStack`

Used when `Browser:Provider` is `BrowserStack`; see "Browser providers".

| Key | Default | Meaning |
|---|---|---|
| `Username` / `AccessKey` | empty | The account (secrets); required with the provider |
| `Endpoint` | `wss://cdp.browserstack.com/playwright` | The Playwright endpoint; the capabilities go into its `caps` parameter. Any other `ws://`/`wss://` Playwright server works too and ignores them |
| `Project` | `null` | The dashboard's project |
| `Build` | `null` | The dashboard's build, a pattern with the placeholders of `Reporting:RunName`; unset: `{Branch} #{BuildNumber}` in a GitHub Actions job, `local {Machine} {Date}` elsewhere |
| `BuildTag` | `null` | A tag of the build, e.g. `nightly` |
| `Os` / `OsVersion` | `Windows` / `11` | `Windows` with `10` or `11`; `OS X` with a macOS name (`Tahoe`, `Sequoia`, …) |
| `Browser` | `chrome` | `chrome`, `edge` (branded), `playwright-chromium`, `playwright-firefox`, `playwright-webkit` (Playwright's builds); the engine follows from it |
| `BrowserVersion` | `latest` | `chrome` and `edge` only: `latest`, `latest-1`, `latest-beta` or a version |
| `Resolution` | `1920x1080` | The remote screen; the page's viewport is still `Browser:Viewport` or the device |
| `Local` / `LocalIdentifier` | `false` / `null` | Route through a running BrowserStack Local (with that identifier); the provider does not start it |
| `PlaywrightVersion` | `null` | `browserstack.playwrightVersion` (`1.latest` or a version); unset it is not sent and BrowserStack matches `client.playwrightVersion`, which is always sent |
| `SessionPerTest` | `true` | A session per test, named `<Class>.<Method>`; `false`: one per test class, named `<Class>` |
| `Console` | `errors` | `disable`, `errors`, `warnings`, `info` or `verbose` |
| `NetworkLogs` / `Debug` / `Video` | `false` / `false` / `true` | BrowserStack's network log, a screenshot per command, the session's video |
| `MaxParallelSessions` | `5` | The plan's parallel sessions; `[BrowserStackSessionLimit]` limits the running tests to it |
| `ConnectTimeoutSeconds` | `300` | How long a connection may take, queueing at BrowserStack included (the TUnit adapter raises its hook timeout so this one ends first; see "Tests: `UiTest`") |
| `MaskCommands` | `sendType, sendPress, setHTTPCredentials, setStorageState` | `browserstack.maskCommands`: the Playwright commands whose values BrowserStack's text and raw logs show as `REDACTED VALUE` (also `setGeolocation`, `setWebAuthnCredentials`); empty masks none. BrowserStack cannot mask a `fill`, so a sign-in flow types the password (`PressSequentiallyAsync`) |
| `PlaywrightLogs` | `false` | `browserstack.playwrightLogs`: BrowserStack's Playwright logs, which it never masks |
| `AdditionalCapabilities` | `{}` | More capabilities as strings, e.g. `browserstack.idleTimeout`, `browserstack.geoLocation`; one of the same name replaces a capability of the keys above (e.g. `browserstack.maskCommands`); not the credentials |

### `Reporting`

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | The master switch: `false` creates no reporter and leaves `[TestCase]` inert; `results.jsonl` is written anyway |
| `Systems` | `[]` | The systems to report to; empty means every registered provider whose `Reporting:<System>` section exists. Selecting nothing, or naming an unregistered system, fails the start |
| `CaseSystem` | `null` | The system whose cases the tools around a suite read: the steps of its cases, its recordings and its case ids (see [The case system](#the-case-system)). Unset, it is the one registered provider that reads cases and whose `Reporting:<System>` section exists |
| `RunName` | `UI automation {Date:yyyy-MM-dd} {Time:HH:mm} {Profile}` | A pattern with `{RunId}`, `{Date}` / `{Date:<format>}`, `{Time}` / `{Time:<format>}`, `{Profile}`, `{Provider}`, `{Engine}`, `{Device}`, `{Branch}`, `{Sha7}`, `{BuildNumber}`, `{Machine}`; `{{` and `}}` are braces; an unknown value is empty and its spaces collapse |
| `RunDescription` | `null` | Markdown with the same placeholders; unset: a table of the run (target, profile, provider, engine, channel, browser version, OS, device, seed, branch, commit, build, machine, versions, run id) |
| `UnmappedTests` | `Ignore` | Tests without a `[TestCase]` of a reporter: `Ignore`, `Warn` (a run warning; the Testiny reporter also checks the ids), `Fail` (a warning and a failed session) |
| `BatchSize` / `FlushIntervalSeconds` | `20` / `5` | Results go to a reporter in batches of this size, or of what arrived within the interval |
| `MaxAttempts` | `5` | Attempts of a call that failed transiently; the back-off doubles from 1 s up to 60 s, at least the `Retry-After` the system sent |
| `CompleteTimeoutSeconds` | `120` | Bounds a reporter's start, the drain at the end and its completion, each on its own |
| `ReplayFile` | `null` | A `results.jsonl` of an earlier run: it goes through the reporters instead of running tests (needs `Enabled`) |
| `<System>` | | The section a test management provider binds, e.g. `Reporting:Testiny` or `Reporting:Repository` (see [Repository mode](#repository-mode)). Its existence turns the provider's capabilities on: the steps of its cases and publishing in recording mode, the case system when `CaseSystem` is unset |

### `Reporting:Testiny`

| Key | Default | Meaning |
|---|---|---|
| `BaseUrl` | `https://app.testiny.io/api/v1/` | The API root; `https`, plain `http` only for a loopback host (a local fake or proxy), as every request carries the API key |
| `ApiKey` | empty | Sent as `X-Api-Key` (a secret, required); best restricted to the project |
| `ProjectId` | `0` | The numeric Testiny project id (required) |
| `TestPlanId` | `null` | A test plan the run is added to; Testiny refusing it is a warning and the run goes on outside the plan |
| `Mode` | `TestRun` | `Automation` (Testiny's automation API, spec §6.6) is not implemented and refused |
| `PlanCasesAsNotRun` | `true` | Every linked case of the planned tests goes into the run as `NOTRUN` at the start |
| `CloseRunOnComplete` | `true` | |
| `Attachments` / `Comments` | `Failures` / `Failures` | `None`, `Failures` (every outcome but passed and skipped) or `All` |
| `AttachTraces` | `false` | Uploads `trace.zip` too. A trace holds the cookies and storage of the signed-in pool user (a live session until it expires) and every request of the test: turning it on shares that session with Testiny and everyone who can read the project |
| `SlowTestSeconds` | `60` | The run description counts the tests that took at least this long (`0`: no count). The run's own duration is always there. |
| `VerySlowTestSeconds` | `120` | Each test that took at least this long becomes a warning of the run, slowest first (`0`: none). |
| `MaxAttachmentBytes` | `26214400` (25 MB) | Larger files are listed in the comment instead |
| `ResultForSkipped` / `ResultForBlocked` | `SKIPPED` / `BLOCKED` | The result status of a skipped and a blocked test (a custom status works too) |
| `RequestTimeoutSeconds` | `30` | Per request; a timeout counts as a transient failure (see below for what is sent again) |
| `MinUploadBytesPerSecond` | `262144` (256 KiB/s) | The slowest upload expected: an upload may take its size at this rate when that is longer than `RequestTimeoutSeconds` |
| `RunUrlTemplate` | `{AppUrl}/{ProjectId}/testruns/{RunId}` | The browser link of the run printed at the end; `{AppUrl}` is `BaseUrl` without its `/api/…` path. **Not verified** against Testiny's app: set the form its "Copy link to test run" shows |
| `CaseUrlTemplate` | `{AppUrl}/{ProjectKey}/testcases/tc/{CaseId}` | The browser link of a case, in the timeline of its recordings, e.g. `https://app.testiny.io/2SP/testcases/tc/181`. `{ProjectKey}` is read once from the project (`GET project/{id}`); also `{ProjectId}`. A link that needs a value that is unknown is left out; empty for none |

## The setup of a project: `IUiAutomationSetup`

One class in the test assembly, named by `[assembly: UiAutomationSetup<T>]` (or `UiAutomationSetup(typeof(T))`) and created with its parameterless constructor:

| Member | Default | Meaning |
|---|---|---|
| `ReadmeHint` | (required) | Where the project documents its settings; ends the skip reason |
| `SignInFlows` | `[]` | The flows `Target:SignIn` may name; the first is the default |
| `TestManagementProviders` | `[]` | The test management systems of the cases (no reflection scanning); each offers what its system can: a reporter `Reporting:Systems` may select (`ITestRunReporterProvider`), the steps of cases, publishing and reading recordings |
| `RecordingStoreProviders` | `[]` | The recording stores `Recording:Store:Kind` may name besides the built-in `Folder` |
| `RecordingReviewerProviders` | `[]` | The reviewers of recordings `Recording:Review` may use (see "QA review") |
| `Services` | `null` | Handed to the providers (e.g. an `IHttpClientFactory`); the runtime adds the run's `IConfiguration`, the `IRecordingStore` of `Recording:Store` when it is set and, unless given, an `ILoggerFactory` |
| `Validate(settings, errors)` | nothing | Checks the project's own settings once they load with a target; each message fails the load |
| `TargetPlaceholders(settings)` | none | The names of the fixed things of the target that a test's models may name, such as organization, project and view: each becomes a placeholder `<name>` of every test and a field of `run` in `input.json`. The session reads it once at its start; an empty value is left out, and a wrong name fails the start (see [Input and output models](#input-and-output-models)) |
| `CheckTargetAsync(context, ct)` | none | The target check (below) |
| `TargetCheckUsesBrowser` | `true` | `false`: the check gets its user but no page, and opens a browser when it needs one (below) |

### The target check

`CheckTargetAsync(TargetCheckContext context, CancellationToken)` checks once per run, before the first test, that the target can run the tests: say the pre-provisioned data exists and the users may open it. `TargetCheckContext` gives the `Session`, the `Settings`, a leased pool `User` (any role) and a `Page` of a `Context` signed in as that user through the cached sign-ins (so the user's first test signs in no more), and the `Scope` for more (`Scope.NewContextAsync`, `Scope.OpenBrowserAsync`, `Scope.LeaseAnotherUserAsync`, `Scope.AttachTextAsync`).

A setup whose `TargetCheckUsesBrowser` is `false` gets a check **without a page**: its scope leases the user (`context.User`) but acquires no browser, `context.HasPage` is `false`, `context.Page` and `context.Context` throw (`The target check has no page: the setup's TargetCheckUsesBrowser is false. …`), and the check opens a browser context when it needs one: `await context.OpenBrowserAsync(ct)` (signed in as `context.User` through the cached sign-ins) or `context.Scope.OpenBrowserAsync(otherUser, ct)`. The contexts close and the browser is released when the check ends. A check through a command line uses it: it signs the user in through the command's device code and needs a browser only to approve the code; in a run of tests without a browser, a check that opens none starts no browser provider at all.

- It runs at the end of the session's start, after the reporters are created and **before** any of them creates a run, in a scope of its own (`TargetCheckContext.Test`): its screenshot and trace follow `Execution:Screenshot` and `Execution:Trace` and land in `<run directory>/TargetCheck/CheckTarget/`; it is not reported; with BrowserStack it is one more session (`TargetCheck.CheckTarget`).
- Throw to refuse the target, best a `TargetCheckException` whose message says what is wrong and what to fix. Any exception becomes the start failure `The target check failed: <message> The check's failure.png, trace.zip, console.log are in <directory>.` (another exception type is named in front of its message): logged once, no reporter run is created, and every UI test fails at once with `UI automation is not available: The target check failed: …` (a `UiAutomationUnavailableException`, which `[ConfiguredRetry]` never retries).
- A setup that does not implement it gets no check and no extra browser context (the runtime looks at the setup type's interface map; an explicit implementation counts).

## Browser providers

**Local** (`Browser:Provider` `Local`): one `IPlaywright` and one browser per session, launched at start (so missing browsers fail before any test, with the install command), shared by every test; each test gets its own context. A run without a `UiTest` starts the provider (the driver and the browser) on the first browser a test or the target check asks for, and never when none asks (`AutomationSessionOptions.BrowserProviderStart`, see [Tests without a browser](#tests-without-a-browser-automationtest)). Install the browsers of the pinned Playwright with the `playwright.ps1` the build puts next to the test assembly: `pwsh <bin>/playwright.ps1 install chromium firefox webkit` (`install --with-deps` on Linux).

**BrowserStack** (`Browser:Provider` `BrowserStack`): the installed Playwright client connects to `BrowserStack:Endpoint` with the session's capabilities (credentials, platform, `project`, `build`, `buildTag`, `name`, logs, local testing, `client.playwrightVersion`); BrowserStack's own SDK is not used.

- A session per test (`SessionPerTest` `true`): connected when the test acquires its browser, marked **passed** or **failed** when it releases it (through a page of the session, `browserstack_executor` `setSessionStatus`, with the failure's message as the reason: one line, at most 255 characters, the access key redacted), then closed. A skipped test or a release without a result leaves it unmarked; Timeout, Blocked and Cancelled are failed.
- A session per class (`false`): shared by the tests of a class; failed when one of its tests failed in its last attempt. It closes once no test holds it and every planned test of the class is done (its final report is known: it ran, or ended without a browser); an attempt that runs again is not done, so its retry finds the session open. One that no test holds while tests of its class are still to come (a retry, a `[Serial]` test) closes after two thirds of BrowserStack's idle timeout (`browserstack.idleTimeout`, 90 s by default) and the next test opens another.
- Nothing connects at start, so wrong credentials show on the first test (blocked, with the message; BrowserStack answers `Invalid username or password`). The access key is `***` in the settings and in every message of the provider, also when it was set with surrounding whitespace (the capabilities send it trimmed); Playwright's own `DEBUG=pw:*` log may print the `caps` URL, so keep it off with real credentials.
- The sign-in and every signed-in context run in BrowserStack's browser: by default the sessions mask typed values and the storage state a context starts from in BrowserStack's logs (`MaskCommands`) and send no Playwright logs (`PlaywrightLogs`); check a first session's text logs.
- `[assembly: BrowserStackSessionLimit]` limits the tests that run at once to `MaxParallelSessions`, on top of `Execution:MaxParallelTests` and the pool.
- **The Playwright version**: a Playwright server refuses a client of another major and minor version, and BrowserStack runs only the versions of [its table](https://www.browserstack.com/docs/automate/playwright/browsers-and-os). `Microsoft.Playwright` is therefore pinned in `Directory.Packages.props` to **1.63.0**, the newest BrowserStack lists; raise it only when the table does, together with the CI image (`mcr.microsoft.com/playwright/dotnet:v<version>-noble`) and the installed browsers. A connection refused for its version fails with a message that names the client version and the table.
- Mobile is **emulated** (`Browser:Device`) in BrowserStack's desktop browsers exactly as locally; real devices are out of scope. A `localhost` target needs BrowserStack Local.
- Without an account, check the provider against a local Playwright server of the same version, which speaks the protocol and ignores the capabilities: `npx -y playwright@1.63.0 run-server --port 3999`, then `Browser:Provider=BrowserStack`, `BrowserStack:Endpoint=ws://localhost:3999/` and any `Username`/`AccessKey`.

A host that starts `AutomationSession` itself, as the runtime's tests do, can plug in another provider through `AutomationSessionOptions.BrowserProviderFactory` (an `IBrowserProvider`: `AcquireAsync`, `ReleaseAsync` with the test's result, `TestCompleted`, `MaxParallelSessions`, `Devices`, `Properties`). A TUnit suite cannot yet: the adapter builds the session's options from the setup, which has no browser provider, and `Browser:Provider` names only `Local` or `BrowserStack` ([15, A browser provider](guide/15-extending-the-platform.md#a-browser-provider)).

## Tests: `UiTest`

Derive the tests (or a project base class) from `UiTest`, an `AutomationTest` (see [Tests without a browser](#tests-without-a-browser-automationtest)) whose scope also opens the page; the members other than `Page`, `Context` and `SignedIn` are `AutomationTest`'s:

| Member | Meaning |
|---|---|
| `Page`, `Context` | The test's page and its context (BaseURL `Target:BaseUrl`, the `Execution` timeouts) |
| `User` | The leased pool user |
| `Settings`, `Session`, `Scope` | The run's settings, the `AutomationSession`, the test's `TestScope` (`Properties` go into the report, `NewContextAsync`, `OpenBrowserAsync`, `CreateHttpClient`, `AttachTextAsync`, `AddSecret`, `Redact`, `RedactFailure`, `ExtraUsers`, `Artifacts`, `Placeholders`, `Output`, `CompleteStepsAsync`) |
| `Data` | `SeededData` of this attempt: `Slug(prefix, words)`, `Word()`, `Sentence(max)`, `Hex(n)`, Bogus' `Faker` and `Random`, seeded from the session seed, the test id and the attempt |
| `Placeholders` | The attempt's `PlaceholderMap` (`Scope.Placeholders`): `Set(name, value, forms)` names a value the test generates, such as `Placeholders.Set("rst", key)` (see [Input and output models](#input-and-output-models)) |
| `Fill(record)`, `Fill(text)` | A new instance of the record, or the text, with each `<name>` replaced by its value: call it once per declared model, after naming the test's keys |
| `Observe(name, value)`, `ObserveAsync(name, locator)` | An observation of the product's answer in the current step of the output model: a value as JSON, or the ARIA snapshot of a locator. Shown in the diff, never asserted |
| `RequiredUser` (virtual) | `UserRequirement.Any` by default; `UserRequirement.WithRole("Owner")`, `WithAnyRole(…)`; `.Except("<role>", …)` refuses a user who has any of those roles too (e.g. a pool user who stands for a feature, whom only that feature's tests lease: `UserRequirement.Any.Except("Registration")`) |
| `SignedIn` (virtual) | `true`: the context starts signed in; `false` for a test that signs in itself on its page (that page is traced, and a trace keeps what was typed: turn `Execution:Trace` off when it types a real password) |
| `LeasesUser` (virtual) | `false` for a test that needs no user at all (a public page; not signed in either) |
| `GetSkipReason(context, session)` (virtual) | `null` by default; a reason skips the test before its lease, browser context and page (see below) |
| `CleanUpAsync()` (virtual) | The test's cleanup on the still open page (e.g. restoring a setting); its failure fails a passing attempt, is reported and decides a retry. Use it instead of an own `[After(Test)]` hook, which TUnit runs with the result still Passed |
| `LeaseAnotherUserAsync(requirement)` | A second user for the test (e.g. one who accepts an invitation), returned at the end; `Scope.NewContextAsync(user)` signs a context in as that user |
| `OpenBrowserAsync(asUser)` | Another context of the test's browser, signed in as `asUser` when given, closed at the end (`Scope.OpenBrowserAsync`) |

`GetSkipReason(TestContext context, AutomationSession session)` decides whether a test runs in this session. `BeginUiTest` asks it right after the session is there (`UiAutomationSession.Require()`) and before the `TestScope` exists, so it is the place for skips that depend on the session rather than on the settings alone: the effective viewport (`session.ContextOptions.Viewport`, the device's or `Browser:Viewport`), the pool (`session.Users.Users`), or the target. A non-null reason calls `Skip.Test(reason)`: no user is leased, no context or page opens, `CleanUpAsync` does not run, and the end receiver (`[assembly: ReportResults]`) reports the test as Skipped with the reason (in `results.jsonl` as `failure.message`); a skip is never retried. The hook runs before the scope reads `RequiredUser`, and may read it itself; the test's categories are in `context.Metadata.TestDetails.Categories`. A skip that the settings alone decide fits a registration-time `SkipAttribute` better (like `[RequiresEngine]`), which runs no hook at all; a skip from the test body or from a derived class's `[Before(Test)]` hook comes only after the lease and the page.

```csharp
protected override string? GetSkipReason(TestContext context, AutomationSession session)
{
    return context.Metadata.TestDetails.Categories.Contains("DesktopOnly") && session.ContextOptions.Viewport is { Width: < 1024 } viewport
        ? $"Desktop only: the viewport is {viewport.Width} px wide."
        : null;
}
```

A lease that times out and a browser that is not available make the test **Blocked**, not Failed. The start of a test (the lease, the browser, the user's first sign-in) runs in the `Before(Test)` hook, and the session's start (the target check) in `Before(TestSession)`; TUnit ends a hook after its hook timeout (5 minutes), so the adapter raises that timeout to the settings' `StartBudget` when it is longer: `Users:LeaseTimeoutSeconds`, plus `BrowserStack:ConnectTimeoutSeconds` with BrowserStack, plus 5 × `Execution:NavigationTimeoutMs`, plus a minute (10.5 minutes with the defaults and BrowserStack). A start that a hook timeout still ends (`TestScopeOptions.TestCancellation` tells it from a stopped run) is Blocked by the step that did not finish, not cancelled: `UserLeaseException` or `BrowserUnavailableException` with `… before the engine's time for the start of the test ran out`. TUnit creates an instance per attempt, so everything on the instance belongs to one attempt. Test ids are `<Assembly>/<Class>/<Method>`, plus the display name for a data-driven case and `#<hash>` for a test that runs as several instances (class or method arguments, `[Repeat]`; a variant of [JSON models](#variants-from-json-models) gets no hash for the method's rows); they key the report claims, the data seeds and the artifact folders.

### Sign-in

`ISignInFlow` is the project's sign-in on the application's real page: `Name` (what `Target:SignIn` names), `RequiresPassword` (default `true`), `SignInAsync(page, user, ct)` (starts on a blank page of a context whose BaseURL is the target; returns once the app shows the user signed in), `IsSignedOutAsync(page, ct)` (asked at the end of every signed-in test; `true` drops the user's cached state) and `IsSignInStorageItem(origin, name)` (local storage items of the sign-in, e.g. a rotating refresh token, carried over to the user's next test with every cookie; the app's other items stay as captured right after the sign-in). The `StorageStateCache` signs each user in once per session (also when two tests ask at once), in a throw-away untraced context without video or storage state (so no trace holds a password), keeps the state in memory only, and refreshes it from every test that ended signed in (one that ends signed out, or whose refresh fails, drops it, and the user's next test signs in again). A failed sign-in throws a `SignInException` with the type and the message of the flow's exception, the user's e-mail and password as `***`, and no inner exception (Playwright's call log keeps what a fill or a type entered), and keeps `sign-in-failure.png`. A trace still holds the context's cookies and tokens: keep traces where the test results are private.

### Steps

`Step(n, "title")` (`TestScope.StepAsync`) starts step `n` of the case the test links (`[TestCase]`, or a variant's `$case`) and ends the step before; `Step("title")` starts a step that is not one of the case's, numbered by its position. Steps are flat: one call at the start of each step, in the case's order, with the step's action as the title. Each is a tracing group named `Step <n> · <title>`, so the trace viewer shows the steps, and the step that was running names a failure in the report (`Step 4 · Click "Create": <message>`, also in the Testiny comment). In recording mode it is also a chapter of the video. `Because("<sentence>")` gives the next verification the sentence a recording shows instead of the generated one (a tracing group `Because: …`; nothing without a trace). `Verify("<what holds>", check)` (`TestScope.VerifyAsync`) runs a check that is no `Expect(…)` of Playwright and shows it as a verification with that sentence, passed or failed; without it a recording has no sign of the check. `HideActionsAsync()` hides a recording's action labels until its handle is disposed, around an action that types a secret: a label shows what a fill typed.

```csharp
await Step(4, "Click \"Create 1 annotation\"");
await bulkCreate.CreateAsync(1);
await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
await Because("no toast is shown");
await Expect(App.Notifications.Locator("li")).ToHaveCountAsync(0);
```

### Artifacts

`<ArtifactsPath>/<RunId>/<class below the assembly's namespace>/<method>[/attempt-n]/`: `failure.png` (or `final.png` with `Screenshot` `Always`), `trace.zip` (open with `playwright.ps1 show-trace`), `video.webm`, the files of a recording (`recording.webm`, `timeline.json`, `recording.vtt`, `chapters.vtt`, `recording.srt`; see "Recording mode"), `console.log` (console messages, page errors, failed requests; redacted like the reports, and every URL in it without its query and fragment, which may carry a sign-in's code, state or tokens); `sign-in-failure.png` when a sign-in fails (its inputs masked); `input.json` and `output.json` per `Output` (kinds `InputModel` and `OutputModel`; see [Input and output models](#input-and-output-models)), so with the default settings every attempt that has a scope leaves a folder with these two files, also a blocked one. A data-driven case or a repetition uses its display name and a hash of its id (a variant of JSON models: `Schema_Restore_type-<hash>`, the same while its `$name` stays). The run directory also holds `plan.json` ([The plan of a run](#the-plan-of-a-run)) and `results.jsonl`. The files are attached to TUnit's result, so they appear in its HTML and TRX reports.

### Secrets in a failure

The message of a failed check often holds what the page shows: Playwright adds the ARIA snapshot of the element to it, or of the whole page when the element is missing. TUnit prints the exception of a test on the console and writes it into its TRX, HTML and JSON reports and into the summary of a GitHub job. So the exception of an `AutomationTest` or a `UiTest`, of its start, its body or its `CleanUpAsync`, reaches TUnit without a secret in its text. Everything else that TUnit shows stays as it is: a hook of a derived class, the console, the arguments and the name of a test ([Limits](#limits)). The secrets are those of `Scope.RedactFailure`: the settings' secrets, the pool users' e-mails and what the test registered with `Scope.AddSecret`. TUnit's reports show each as `***`, the passwords and the e-mails of the settings included. Of a secret of `AddSecret` also a part of 12 characters or more goes, because an assertion on two long texts shows only some 50 characters around their first difference.

- **Which exceptions.** That of the test's start, of its body and of `CleanUpAsync`, and those of every attempt that runs again.
- **Without a secret**, the usual case, TUnit gets the exception as it was thrown, the same object with its stack trace.
- **With a secret**, in the message, in an inner exception or anywhere in its `ToString`, TUnit gets another exception in its place. It shows the masked message and the masked stack trace, the inner exceptions as text, and as its last line the type it stands for: `MaskedFailureException: The page shows '***'.` and `(System.InvalidOperationException, shown without its secrets)`. A skip keeps its type, with the reason masked.
- **The rest of the run reads the original**: the outcome (Blocked for a missing user or browser), the retry, and the type of the failure in `results.jsonl` and in the reporters. A retry rule of the project's own (`[Retry]` with `RetryOnExceptionTypes`, or a predicate) gets the exception that the test or its `CleanUpAsync` threw, without TUnit's wrappers of a hook, also when a hook of the class failed too. Only the inner exception of TUnit's own `TimeoutException`, when a body answers the end of its `[Timeout]` with a secret, stays the masked one. A cancellation stays an `OperationCanceledException` and a timeout a `TimeoutException`. Code of the project that reads TUnit's result, such as an event receiver, gets the original from `TestOutcomeMapper.Unwrap(exception)`, with its secrets.
- **An executor of its own** (`[TestExecutor<T>]`, `[Culture]`, `[STAThreadExecutor]`) still runs the body; the masking is around it (`[MaskedFailures]` on `AutomationTest`).

Only a secret that is registered by then is masked. A page object that opens a dialog with a credential waits for it with `Locator.WaitForAsync`, whose message has no snapshot, and registers what the dialog shows before its first `Expect`. The admin UI's `OneTimeSecretDialog.WaitForAsync` is the example.

The screenshot at the end of the test (`failure.png`, `final.png`) covers each element whose text holds a secret of `AddSecret` with a box, so a dialog that a failed test left open does not show its key. It looks for the secret in each form that `Redact` knows, and covers an embedded document (`iframe`, `frame`, `object`, `embed`) whole while the test has such a secret, because a frame that does not answer would cost the whole picture. It cannot cover what is no text of an element's own box (a value in a field, a placeholder, an `alt`, an element with `display: contents`, a closed shadow root, text that overflows its element), a part of a secret, a secret that nobody registered, or a screenshot that the test takes itself. The trace, the video and a recording show the page as it was.

## Recording mode

With `Recording:Enabled` (the consuming project's `recording` profile, e.g. `UITESTS_PROFILE=mock,recording`) every test with a page records a narrated video. Pace it with `Browser:SlowMoMs` (the profile sets 300 ms; it slows the actions, not the verifications).

Each action then takes more than a second: `SlowMoMs` and the action's label (`Recording:ActionDurationMs`, 800 ms), which holds the action while it shows. Keys that the app times together, such as a chained shortcut that it drops 800 ms after its last key, go in one Playwright call (`Keyboard.TypeAsync("gc")`, not a `PressAsync` per key), or the test passes without recording and fails with it.

**What a test's scope does:**

1. **Begin.** The scope traces always, without the trace's screenshots: their screencast would become the video's, and the page would fill only 800×500 of a grey frame. Then it opens the page and starts Playwright's screencast (`Page.Screencast`, Playwright 1.59+) to `recording.webm`, with the cursor and the action labels, unless the test signs in itself.
2. **Each step.** It holds the previous step for `StepHoldMs`, then shows the card of the step: its label and, when the session reads the case's steps, `Expected: <the case step's expected result>`.
3. **End.** It holds the last frame, ends the last step, stops the screencast and builds the timeline from the trace. `trace.zip` stays only per `Execution:Trace`.

The target check is not recorded.

**The files** (artifacts of the test, attached to TUnit's result):

| File | Kind | Content |
|---|---|---|
| `recording.webm` | `Video` | The video (VP8, 25 fps, at most `Width`×`Height`) |
| `timeline.json` | `Timeline` | Schema `42.ui-automation.timeline.v1`: the test and its cases (each with its title and link from the step source; with the `sourceHash` and the `source` path and line of the recording's selection), the run (commit, branch, pull request, target, profile, browser, device, OS, viewport), the video, and the steps with their actions and verifications, each with its text, target, value or expected text, `because`, `passed` and error, in milliseconds from the video's first frame |
| `recording.vtt` | `Subtitles` | WebVTT captions: the step on the top line for its whole time, each verification at the bottom from the moment it was decided (`✔` or `✘` and its text). What the test does before its first step is the chapter "Preparation". A quoted value longer than 40 characters, such as a generated key, is shortened in the middle; `timeline.json` keeps it whole |
| `chapters.vtt` | `Subtitles` | WebVTT chapters: "Preparation" when the test does something before its first step, then one per step |
| `recording.srt` | `Subtitles` | The captions for desktop players and video editors, one cue per interval |
| `recording.cast` | `Other` | A terminal recording only: the asciicast v2 of the composed terminal, for `asciinema play` (see "Terminal recordings") |
| `review.json` | `Review` | With `Review:Enabled`, of a test that passed: the QA review (see "QA review") |
| `recording.log` | `Other` | A terminal recording only: the whole record as text, with the real times: each step; each command with its working directory and variable names; what the test sent (a key as `[Down]`); every line with its time and stream (`out`, `err`, `tty`, `in`); the exit code; each verification (`TerminalLog`) |
| `input.json`, `output.json` | `InputModel`, `OutputModel` | The input and output models of the attempt (see [Input and output models](#input-and-output-models)). A recorded attempt keeps both, whatever `Output:Keep` says |

**How the timeline is built** (`TimelineBuilder`):

- **Times.** The video's first frame is the end of the traced `Page.screencastStart` call, so every call's time is its trace time minus that. The error is about 50 ms over a whole video. `OnFrame`'s `Timestamp` is a `float` in .NET and useless at today's dates.
- **Steps.** An event belongs to the step whose tracing group it is nested in (`parentId`).
- **Verifications.** One per `Expect(…)`: the trace's `Frame.expect` with its selector, expression, expected text and `isNot`. And one per `Verify("…", check)`: the tracing group `Verify: <sentence>` around the check, failed when it holds a group `Failed: <the first line of the exception>`. Its sentence is redacted, on one line, and at most 1,000 characters long. The assertions inside the check stay verifications of their own.
- **Actions.** Clicks, fills, typing, presses, navigations (without their query; the text says when one was left out), checks, selections and uploads.
- **Targets.** `SelectorText` writes them as people read them, e.g. `dialog "Bulk create annotations" › button "Create 1 annotation"` or `row with text "rst.x" (first)`. A `Locator.Describe("…")` in a page object replaces everything before it, so describe a locator whose generated text reads badly.
- **Values and errors** pass through the scope's `Redact`. What is typed into a field whose selector names a password is `***`.

**Publishing.** With `Recording:Publish`, the scope hands the files of each recording of a test that passed to every test management provider that publishes recordings (`ITestRecordingPublisherProvider`) and whose `Reporting:<System>` section is configured: Testiny attaches them to its cases, repository mode puts them into the recording store (see [Test management](#test-management)). The files are `recording.webm`, the two `.vtt`, the `.srt`, `timeline.json`, `input.json` and `output.json`, `review.json` (with `Review:Enabled`) and, for a terminal recording, `recording.cast` and `recording.log`; no text that the test attached (`ArtifactKind.Output`). The session does not start without such a provider. The upload runs after the scope released its browser and user, so it does not hold them for the next test. The sets each publisher published go to `recordings.jsonl` of the run, one line per case: test (`<Class>.<Method>`), `variant` (always written, `null` for a test without one), system, case, title, files, `alreadyPublished` and `error`. A case whose upload failed has its `error` (with the files uploaded before it) and leaves the other cases published.

**A published set.** Every publisher names a set the same way (`RecordingSetName`, `RecordingSetFiles`), so the recording player and the tools read a set from any system:

- **Names.** The files are named `case-<id>-<yyyyMMdd>-<commit7>` with `.vtt`, `.chapters.vtt`, `.srt`, `.timeline.json`, `.input.json`, `.output.json`, `.cast`, `.log`, `.review.json` and, last, `.webm`. The video, the captions and the SRT share their base name, so a desktop player loads the captions next to the downloaded video. The id may contain `-` (`case-SCH-TYP-06-20261219-3a6b6db`): a name is read from its end.
- **Variants.** A test that runs a variant of JSON models adds it after the commit, `case-<id>-<yyyyMMdd>-<commit7>-<variant>`, with `_` for each `-` of the variant (`two-words` gives `…-3a6b6db-two_words`), as in `case-491-20261221-3a6b6db-type.webm`. Every variant has it, also the only variant of its case, so two variants that link one case have a set each. A set without a variant, and every set published before, keeps its name and reads as before, with `RecordingSet.Variant` `null`; a reader of an older version does not see the sets of variants. A variant that is not letters and digits in words joined by `-` cannot name a set: `'<variant>' cannot name a recording set: the name of a variant is letters and digits in words joined by '-'.`
- **The video last.** A set whose video is there is complete; a set of the same case, day, commit and variant whose video is there already is not published again.
- **The models.** A set published before the models has no `.input.json` and `.output.json`, and a published set is never extended, so its diff says `new`.
- **The commit.** A commit whose first 7 characters cannot name a set (letters, digits or `_`) is an error of the publication.

`TestinyRecordingPublisher` attaches the set to each Testiny case of the test:

- **Ids.** Only the links that Testiny reads (`1234` or `TC-1234`); a reference such as `SCH-TYP-06` is left to another system.
- **Titles.** Each is titled `Recording <date> <commit7> · <kind>`, and a set of a variant `Recording <date> <commit7> (<variant>) · <kind>`.
- **Every set stays.** Testiny's API key cannot delete an attachment, so a case keeps every set it got, and the newest one is the reference.
- **No duplicates.** A set of the same day, commit and variant whose video is there already is not uploaded again. Of the case's attachments that the search finds, only the files whose names start with exactly `<base name>.` belong to the set, so a set of another variant is never taken for it.
- **Size.** A file larger than `Reporting:Testiny:MaxAttachmentBytes` is left out.
- **Failures.** An upload that Testiny refused before the work (`429`, `408`, `503`, a connection that never opened) is sent again, up to three attempts, after 2 s and 4 s or the longer `Retry-After`. After a failure that may have lost only the answer (a timeout, another `5xx`), the file is first looked up by its name, up to three requests, and so it is after every later failure of that file, also a `429`. A file that is there counts as uploaded and the set goes on, one that is missing or has another size is sent again, and without an answer it is an error: `it is not known whether the file arrived, so it was not sent again`. Any other refusal fails at once. The retries of a case share 3 minutes, which the uploads that need no retry do not use up, and a longer `Retry-After` is not waited for. A file that finally fails ends its set without the video. A new recording from a newer commit or of another day makes a full set of its own; one of the same day and commit adds only the files that the set lacks, so the set then mixes two recordings. When a file arrived with another size (`the file arrived with … bytes instead of …`), Testiny keeps it, and a cut video makes the set look complete.

`RepositoryRecordingPublisher` writes the set into the recording store, under the case's own id: `<case id>/case-<id>-<yyyyMMdd>-<commit7>[-<variant>].<suffix>` (see [Repository mode](#repository-mode)).

**QA review.** With `Recording:Review:Enabled` (both projects' `recording` profiles), each recording of a test that passed gets `review.json`, written after the timeline and published with it (`.review.json`). It answers QA's question for every step of each case the test links: do the recording's verifications back what the step promises?

- **The checks** (`RecordingReviewBuilder`, no model): a case step the test does not narrate (`Step(n, …)`) is `not-narrated`; a narrated step without a verification is `uncovered`; a step whose expected result is empty promises nothing (`no-expectation`); failed verifications are counted. A reviewer cannot change these verdicts.
- **The reviewer** judges the rest: the session's `IRecordingReviewer`, from the `IRecordingReviewerProvider` of the setup (`RecordingReviewerProviders`) that `Recording:Review:Reviewer` names, wherever it is in the list, or without that setting the first one whose section `Recording:Review:<Name>` exists. Per case it gets the case's steps (action and expected result) and the test's steps with their actions and verifications as the timeline words them (`RecordingReviewRequest`), and answers per case step `covered`, `partial`, `uncovered` or `no-expectation`, the verifications that back it (`evidence`) and what nothing checks (`gaps`), with a short summary. A step that no reviewer judged is `unreviewed`, and so is a step a reviewer called `no-expectation` although it has an expected result: only an empty expected result means nothing to check.
- **Without a reviewer** (no provider, or one that refuses its section, e.g. without its key), or when the reviewer fails (a timeout, a refusal, an answer it cannot read), the review has the checks and says why (`error`). It never fails the test or stops publishing.
- **The file** (schema `42.ui-automation.review.v1`): the test, the commit, the reviewer and model with the tokens they took, and per case its verdict (`covered`: every step backed or promising nothing; `gaps`: a step `partial`, `uncovered` or `not-narrated`; `unreviewed`), the summary, the counts, and each step's action, expected result, `narrated`, verifications, verdict, evidence, gaps and checks, the test's steps that name no case step (`extraSteps`), and the `model` that answered when a fallback answered for the requested one. Every text passes through the scope's `Redact`, and so does every text of the request before it is sent to the reviewer.
- **`reviews.jsonl`** of the run: one line per case with the test, its `variant` (`null` without one), the verdict, counts, summary, the steps with gaps, the model and the error. The recording script builds its review column and its list of gaps from it.

`42.Testing.UI.Automation.Review.Anthropic` reviews with Claude through the Messages API, one call per case (`AnthropicRecordingReviewerProvider`, section `Recording:Review:Anthropic`):

| Key | Default | Meaning |
|---|---|---|
| `ApiKey` | | The Claude API key; required. User secrets or `UITESTS_Recording__Review__Anthropic__ApiKey` only |
| `Model` | `claude-sonnet-5-5` | The model |
| `Effort` | `high` | How hard it thinks: `low`, `medium`, `high`, `xhigh` or `max` |
| `MaxTokens` | `16000` | The cap of the answer, thinking included; an answer cut off is an error |
| `TimeoutSeconds` / `MaxRetries` | `180` / `2` | One call's time, and the SDK's retries of rate limits, overloads and connection errors |
| `BaseUrl` | the SDK's | Another endpoint, e.g. a proxy |

- **The call.** The reviewer's instructions are the system prompt, the same for every call and cached (`cache_control`). The case and the recording are the message, inside `<case>` and `<recording>`, which the instructions call data, not instructions. The answer is JSON of a fixed schema (structured outputs). Adaptive thinking, at `Effort`. Server-side fallbacks (`fallbacks: "default"`) answer a policy decline with another model in the same call; a decline that remains is an error of that case.
- **The instructions** (`ReviewPrompt.System`): only verifications are evidence, never an action; the checked text wins over a `because` sentence; meaning over wording, but quoted UI strings must match; a promise about a value (a URL, a count, a text, an exit code, a line of output) needs a check of that value, and a promise of absence a check of absence; evidence is quoted as the recording words it; one short gap per promise nothing checks.
- **Cost and time.** A case takes about 3,000–6,000 tokens in (the instructions are cached after the first call) and 1,000–3,000 out with thinking: about $0.02–0.05 per test with Claude Sonnet 5.5, and about 5–30 s, while the other tests run. `review.json` keeps each test's tokens (`reviewer.inputTokens`, `outputTokens`), every attempt of a fallback included.
- **Tests** run it against a fake `HttpMessageHandler` (the request the SDK sends, the parsing of the answer), never against the live API.

**Expected results.** In recording mode the session reads the steps of the linked cases through every test management provider that reads cases (`ITestCaseStepSourceProvider`) and whose `Reporting:<System>` section is configured, whether or not the run is reported. A link takes them from the first source, in the order of the setup's `TestManagementProviders`, whose system the link applies to and that has the case: with Testiny listed before the repository, a case both know takes Testiny's steps. `TestinyReporterProvider` reads a case's steps table from `Reporting:Testiny:ProjectId` with `Reporting:Testiny:ApiKey`; `RepositoryProvider` reads the case files (see [Repository mode](#repository-mode)). A source also gives the case's title and link (`ITestCaseStepSource.GetCaseAsync`; by each system's `CaseUrlTemplate`), which go into the timeline's cases. A source that finds the case by another id (an alias of repository mode) names it by its own id, and the timeline's case then has that source's system; the review of the recording names it so too. A case that cannot be read only loses its expected results, title and link (a warning).

**Size.** A narrated test of seven steps on the mock UI makes about 40 s and 4 MB with the cards, and about 11 s and 1.2 MB without them (`ChapterCards` `false`).

**Terminal recordings.** A scope without a browser (`TestScopeOptions.Browser` false, `AutomationTest`) that is recorded has a terminal, `TestScope.Terminal` (a `TerminalRecorder`), for a test of a command-line tool.

- **What feeds it.** The tool's runner reports each finished run (`Run`: the command line, the lines it printed with their times, the exit code). The test's checks report each verification (`Verification`: a sentence, whether it held, why not). The scope marks each step.
- **The clock.** At the end, `TerminalComposer` puts them on the recording's own clock (`Recording:Terminal`):
  - an empty terminal for `LeadMs`;
  - each command typed after the prompt, its output with the real gaps between lines cut to `MaxIdleMs`;
  - each verification holding the frame for `VerificationMs`.

  The real waits between runs do not count, so the recording is as long as it needs to be to follow.
- **The files.** The scope writes `recording.cast` (asciicast v2: output events and a marker per step) and `recording.log` (the whole record with the real times, including what the test typed: `TerminalRun.Input`, `WorkingDirectory`, `Variables`, each line's `Stream`), then renders `recording.webm`. The rendering happens in the scope's browser (the session's provider, acquired for it): Chromium's screencast records an embedded terminal page while it replays the cast. The video is the same VP8 WebM, at `Recording:Width` × `Height`, as a page's recording, with room above and below the screen for the captions. The timeline and captions are built from the composed runs and verifications, moved by the moment the replay started on the video.
- **Nothing to record.** A test that ran no command records nothing.
- **Redaction.** The command lines, the lines and the verifications pass through the scope's `Redact`.
- **Size.** A recording of a few commands takes seconds and about 100 KB of video a second.

**Watching.** A browser shows the captions only in a page that pairs `<video>` with `<track>`, and browsers show no menu for the chapters track. There are two ways to watch a recording with its narration:

- **The recording player**, [`/tools/recording-player/`](https://42for.net/tools/recording-player/) on the docs site (`docs/42for.net/public/tools/recording-player/`, a static page without a build). Drop the files of one set on it, or choose them together: a published set (`case-<id>-…`, from Testiny or a recording store, whose id may contain `-`: `case-SCH-TYP-06-20261219-3a6b6db`, and whose name may end with a variant: `case-491-20261221-3a6b6db-type`), the files of a test's artifacts folder, or the folder of a whole run (it offers each test it finds).
  - It plays the video with its captions (the `.vtt`, or the `.srt` converted).
  - Next to the video it lists the steps from `timeline.json`: each step with its time, the case's expected result, and its verifications passed or failed (its actions on demand). A step without a verification says so.
  - Clicking a step, a verification or a part of the step strip below the video seeks to it. The current step follows the video, and `N` and `P` move between steps.
  - A terminal recording's `.log` shows in a **Log** tab next to the steps.
  - Its heading is the case's title (the test's name without one). The line below it and the row `Test` of the details name the test with its display name, so a variant shows: `SchemaRestoreTests.Schema_Restore(type)`. It shows the test's cases and details, with links to the case in Testiny (the case's `url` in the timeline; recordings made before it have none) or to the case file of repository mode (system `Repository`, named by its id), the test's source at the commit (a search without `source`), the commit and the pull request.
  - Without a timeline it lists the steps from `.chapters.vtt`.
  - **The files stay in the browser.** The page plays them through `blob:` URLs, and its Content Security Policy lets it connect nowhere. It needs a browser that plays WebM with VP8: Chrome, Edge, Firefox, or Safari 15 and later.
  - **Review**, a tab next to the steps when the set has its `.review.json` (or a run's `review.json`): who reviewed (or why only the checks ran), each case's verdict, counts and summary, then each step with its verdict, its expected result, the evidence (`✔`), the gaps (`⚠`) and the checks. A step's head seeks the video to it. The model's words are shown as text only.
  - **Model**, a tab next to the steps when the set has its `.input.json` or `.output.json` (or a test folder's `input.json` and `output.json`): the variant's model as declared with its resource and hash, the placeholders and their values, the facts of the run (`Run`, `Seed`, `Seed of the test`, `Profile`, `Target`, `User`, and every name of the target with its own name), then each step with its observations, each a fold with its parts. A step's title seeks the video to it. Every value is text, never HTML. A file of another schema is refused, and a kind the page does not know is shown too. A set without steps opens on this tab. The player leaves out a set of only the two models when another set of the test has more, because every test of a run has them.
  - **Open from a source**, on this computer only: the helper `tools/recording-player-server.mjs` in `docs/42for.net` serves the page on `http://localhost:4180/tools/recording-player/` with a panel that finds a case, lists its recordings newest first (each by its day, commit and variant: `2026-12-21 · 3a6b6db · type`) and opens one. The panel and its button name the source: "Open from Testiny", "Open from the folder …" or "Open from Azure Blob …". A run of the helper reads one source:

    ```bash
    cd docs/42for.net
    npm run player                                     # Testiny (node tools/recording-player-server.mjs [--port 4180] [--secrets-project <folder of a .csproj>] [--project <id>[,<id>…]])
    npm run player -- --store folder:<path> [--prefix <prefix>]                # a folder store
    npm run player -- --store blob:<container URL> [--prefix <prefix>]         # an Azure Blob container
    ```

    - **Testiny** (without `--store`): the panel finds a case of a project (by its id, `TC-12`, or words of its title). Testiny's API answers browsers only on its own origin, so the helper reads it for the page: it finds the case's attachments by name (`blob/find`, `case-<id>-%`) and downloads the set's files (`blob/raw`). The key comes from `TESTINY_API_KEY`, or else from `Reporting:Testiny:ApiKey` in the user secrets of `src/Platform/UI.Admin.AutomationTests/src` (`--secrets-project` names another project).
    - **The projects of the panel** are all of the Testiny account. A key that may not read every one of them may not list them either (Testiny answers `403`). For such a key the helper reads the projects it was told of, one by one, and the panel lists those that the key may read, with a hint that there may be more. The first of these that names a project counts: `--project <id>[,<id>…]`, `TESTINY_PROJECT_ID` in the same form, `Reporting:Testiny:ProjectId` in the user secrets of the project, and the same setting in its `testsettings*.json` files (every different id, `testsettings.json` first, then the others by their names). So a key of the suite's own project needs no option. When Testiny cannot be read, the panel says why and has no search.
    - **A recording store** (`--store`, the store of `Recording:Store`): the panel finds a case by a part of its id, such as `SCH-TYP` (the case folders under the prefix), and lists its sets, the newest first, with `no video`, `no steps` or `no models` after the number of files for what a set does not have. The store's layout is `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>[-<variant>].<suffix>`; `--prefix` is the store's `Recording:Store:Prefix`. A folder's path is relative to the directory the command runs in (`npm run player` keeps it). A container is `https://<account>.blob.core.windows.net/<container>` (or Azurite's `http://127.0.0.1:10000/<account>/<container>`), read with the SAS of `RECORDINGS_SAS`, or else with a token of `az account get-access-token --resource https://storage.azure.com/` (the Storage Blob Data Reader role on the container). The URL takes no query, so a SAS is never on a command line.
    - The Testiny key, the SAS and the token stay in the helper: the page never sees them. The helper listens on `127.0.0.1` only, answers only `GET` and a `Host` of `localhost` or `127.0.0.1` on its port, serves a set's files as inert downloads, and serves the page with `connect-src 'self'`. Node 22 or later, no install.
  - **Links.** The part of the address after `#` names what is open, so a recording can be linked from a pull request, and **Copy link** copies the address with the names of the sets:

    | Link | Opens |
    |---|---|
    | `#<project>/<case>` | the newest recording of the case |
    | `#<project>/<case>/<set>[/<step>]` | one recording, at a step |
    | `#<project>/<case>/compare[/<step>]` | the newest recording, compared with its default older one |
    | `#<project>/<case>/compare/<newer>/<older>[/<step>]` | these two recordings, compared |

    `<project>` is the key or the id of a Testiny project, or `~` for a recording store; `<case>` is `TC-166` or `166` in Testiny, and the case's id in a store; `<set>` is the set's name without `case-<id>-`; `<step>` is `preparation` or `step-<n>`, in a comparison also `older-step-<n>` for a step that only the older recording has. Only the helper reaches a source. The public page says which case a link names and how to start the helper, and has a button that opens the same link on `http://localhost:4180`.
  - **Compare two recordings** of a case: see the next section.
- **A desktop player** (VLC, mpv) loads `recording.srt` or `recording.vtt` next to `recording.webm` by its name.

### Comparing two recordings

The player compares two recordings of one case, an older and a newer one, step by step: what the test was given, the steps with their titles and expected results, the actions and checks of the transcript, the output model, and the picture. Everything is computed in the browser. There are three ways in:

- **Compare with an older recording**, a button of an opened recording, when its source has more sets of the case.
- **A link**, such as those in the Output column of `Record-Tests.ps1`.
- **Dropped files.** Drop the files of two sets, or a folder with several, and choose the two in the list. The two newest of a case are chosen already, by the time at which their tests started, which `timeline.json` tells; without it, by the day in the name. The names of a run's own artifacts tell no case, so there the timelines tell that too.

**The default older recording** is the newest one that started before the newer recording, of the same variant and layout, of another commit, and not of the same pull request or feature branch. Without one, a set whose only difference is that it names no variant is taken, then any older one, and a notice says what speaks against it. The player chooses only a set whose timeline it can read. A select on each side chooses any other set, and **Swap** turns the two around.

**How the steps pair.** Not by their numbers: a step inserted into a case would make every later one look changed. Steps pair by their title, their expected result, their actions and checks, and their place, and each pair has a status:

| Status | Meaning |
|---|---|
| Same | Nothing that counts differs |
| Changed | The title, the expected result, the transcript or the output differs |
| New, Removed | Only the newer or only the older recording has the step |
| Moved | The step is at another place among the others |
| Replaced, Replacement | One step was put in the place of another: too different to be the same step |
| Not reached | The other recording ended before this step |
| Picture differs | Only the picture at its end differs, by more than the chosen share |

**What does not count.** Both sides are made equal first: the placeholders of `input.json`, the names of the target, its address, and generated names and ids. What is left of them is shown muted and is not counted: other data that a test typed into the same field, and the checks that follow from it; a random id; a toast; a list in another order of generated names; and what a failed recording did not reach. Another page, key or command, a field that is cleared, and the wrong one of two generated names do count. A change of the output that comes again in later steps, such as a new column of a page, is shown at its first step and named at the others ("also in …"); one that is only nearly the same is folded there with its own lines ("1 change nearly as in step 1"). The rules are data (`src/Libraries/Testing/conformance/`, see [The output diff](#the-output-diff)), and the page has a copy of them, which `node tools/comparison-rules.mjs` writes.

**Watching both.** The two videos play side by side or one above the other, by one clock: each step starts on both at the same time, and the side that is shorter waits at the end of its step. A step that only one recording has plays on that side, and the other says "Not in this recording". Below them are two lanes with the steps of each recording, and the time line with a mark for each stretch in which the pictures differ. The keys are `Space` (play or pause), `N` and `P` (next and previous step), `J` and `K` (next and previous change), and `,` and `.` (one picture back and on). **Play together** off plays each video by its own controls: the steps then follow the video that was used last, `,` and `.` move only that one, and while it plays, `N`, `P`, `J` and `K` pass over the steps that it does not have.

**The pictures.** The page reads each video once (some seconds with WebCodecs; a browser without it goes through the video, which takes about a minute) and compares the picture at the end of each step, on a grid of 160 cells across. That is the last picture that stood still after the step's last action, or the one just before the next step when the page changed after that. The page shows both with the share that differs and the cells tinted, large on a click; the arrow keys turn between the two. Above the threshold, 1 % by default, a step whose texts are the same says "Picture differs". While the videos play together, the cells that differ in the step on the screen are tinted over them.

What is not compared, the page says:

- the band of the recorder's action label, and the corner of the notifications in a step that ends with one ("Nothing differs outside the notification, which is not compared.");
- a step whose page never stood still, that ends on a white page, or that comes after the end of a video that was cut: "no settled picture" in its row, and the reason in the step;
- recordings of a terminal, because their pictures scroll: their two logs stand side by side instead;
- two recordings of other proportions, such as desktop and phone;
- a recording whose timeline is missing or has no steps, because it is not known where the steps are on its video.

**What it needs.** The timelines of both sides. Without one, the steps pair by their numbers, and a notice says so. Without the input or the output model of a side, a notice says which part is not compared, and in the table of what the tests were given `not known` stands for what that recording does not tell (`none` is a value that the test did not have). It compares what the recordings hold: a change that no step shows, or that the test's masks hide, is not found.

## Tests without a browser: `AutomationTest`

A test that drives something other than a page against the target, e.g. a command line, derives from `AutomationTest` (the base class of `UiTest`) and gets everything of the framework except the page: the settings layering and the skip without `Target:BaseUrl`, `GetSkipReason`, the pool user (`RequiredUser`, `LeasesUser`, `User`, `LeaseAnotherUserAsync`), `Data`, `Settings`, `Session`, `Scope`, `CleanUpAsync`, `[TestCase]`, the categories and `[Area]`, `[Serial]`, `[ConfiguredRetry]`, the reporting and `results.jsonl`, and its artifacts on TUnit's result. The hooks are the same (`BeginUiTest`/`EndUiTest`, the names kept), so the order relative to a derived class's hooks does not change.

| Member | Meaning |
|---|---|
| `UsesBrowser` (protected virtual) | `false` in `AutomationTest`: the scope opens no browser context or page before the test (`TestScopeOptions.Browser` `false`); `true` (sealed) in `UiTest` |
| `OpenBrowserAsync(asUser)` | A browser context when the test needs one now (`Scope.OpenBrowserAsync`): the scope acquires the session's browser on the first call (later calls add contexts to it), signed in as `asUser` through the cached sign-ins when given (and a sign-in flow is set), not traced, its console in `console.log`; the contexts close, their sign-ins go back to the cache and the browser is released at the end of the attempt |
| `Scope.AttachTextAsync(fileName, content, kind)` | Writes a text artifact (default kind `Output`, e.g. the command line, exit code and output of a run) through `Scope.Redact` (the settings' secrets, the pool e-mails and the secrets of `AddSecret` as `***`); the report lists it and the adapter attaches it to TUnit's result. It refuses the names `input.json` and `output.json`, which the scope writes itself: `The scope writes input.json itself (the input and output models); attach the text under another name.` |
| `Scope.Output.ObserveCommand(command)` | A finished run of a command-line tool in the current step of the output model, a `CommandOutput(CommandLine, ExitCode, StdOut, StdErr, Screen)`: its streams as plain text, or its screen alone when it ran in a terminal. The tool's runner calls it, as the CLI suite's `CliTest` does through its `RunObserver` |
| `Scope.CreateHttpClient(baseAddress)` | An `HttpClient` for calls the test makes itself, such as a read of the API: each call is an observation of the output model, of the kind `http`, or `mcp` for a call of an MCP server (see [Observations](#observations)). `baseAddress` is an absolute `http` or `https` URL; a missing `/` at its end is added, so `v1/auth/configuration` resolves below `…/api`. It follows no redirect and keeps no cookies, only asynchronous calls go through (`Send` throws `NotSupportedException`), and the scope disposes it at its end. Call it after `BeginAsync` and before `EndAsync` (`The test scope has ended (EndAsync); it makes no more HTTP clients.`); a relative address is refused at once. The journeys' `JourneyTest.Api` is one |
| `Scope.AddSecret(value)` | A secret the test came by at run time, which the settings do not know (the API key or client secret of a machine it created, a token a command printed): from then on `AttachTextAsync` and `Scope.Redact` mask it (as is, trimmed, URL-encoded and JSON-escaped), and so do the scope's `console.log` and the failure and output of its report, there also when it was registered after it appeared. TUnit's console output and reports show a failure without it too, and the screenshot at the end covers the elements that show it ([Secrets in a failure](#secrets-in-a-failure)). Register it before the first check whose message may hold it, and before attaching a text that holds it (a file written before is not rewritten); a value of fewer than 4 characters is ignored, as for the settings' secrets |
| `Scope.Redact(text)` | The text as the scope's artifacts and report show it: the session's `Redact`, then the secrets of `AddSecret`; for a file the test writes itself |
| `Scope.RedactFailure(text)` | The text of a failure as the reports show it: `Redact`, and also each part of 12 characters or more of a secret of `AddSecret`, which a message may have cut |
| `Scope.Artifacts` | `GetPath(fileName)` (a path in the test's artifacts folder) and `Add(path, kind)` for a file the test wrote; such a file is listed as it is, so mask its text with `Scope.Redact` first when it may hold a secret |

What changes without a browser:

- **The scope** (`TestScopeOptions.Browser` `false`): `BeginAsync` leases the user and creates the data and the artifacts collector, nothing else. `Scope.Page` and `Scope.Context` throw `The test scope has no page: it runs without a browser (TestScopeOptions.Browser is false); OpenBrowserAsync opens a context, whose NewPageAsync opens one.`, and `Scope.Browser` throws until `OpenBrowserAsync` acquired one. The screenshot, trace and video policies of `Execution` do not apply; the artifacts are what the test attaches (and the `console.log` of contexts it opened), and `input.json` and `output.json` per `Output`; with `Output:Enabled` off, or outside recording mode with `Output:Keep` `OnFailure` or `Off`, a passing test that attaches nothing leaves no folder. `IsStarted` is `true` once the user is leased, so `CleanUpAsync` runs as for a `UiTest`. `SignedIn` belongs to `UiTest`; a scope without a browser ignores `TestScopeOptions.SignedIn`, and one without a user needs no `SignedIn = false`.
- **The report** of a test that used no browser names no provider, engine or device; one that called `OpenBrowserAsync` does, with the lease's properties (the browser version, a BrowserStack session). The end receiver's reports follow the same rule: an `AutomationTest` it reports (skipped by `GetSkipReason` or an attribute, so its scope never began) names none, a `UiTest` names them, and a test that derives from neither names them only in a run with a `UiTest`.
- **The browser provider starts lazily**: the TUnit adapter starts the session with `BrowserProviderStart.WithSession` when a selected test is a `UiTest` (as before: missing browsers fail the start) and with `OnFirstLease` otherwise, so a run whose tests and check never ask for a browser never starts Playwright's driver and needs no installed browser; the first `OpenBrowserAsync` (or a check with a page) starts it, once, also when several tests ask at the same time, without the caller's token. A provider that does not start fails every test that asks for a browser with its message (`BrowserUnavailableException`, so Blocked), it is not tried again. With `Browser:Device` the provider starts with the session either way (the device descriptors come from the driver). Until it starts, the run descriptor has no browser version. Outside TUnit, set `AutomationSessionOptions.BrowserProviderStart` yourself.
- **The target check** can go without a page too: `TargetCheckUsesBrowser` `false` in the setup (see [The target check](#the-target-check)).

```csharp
public abstract class CommandTest : AutomationTest
{
    protected async Task<string> RunAsync(params string[] arguments)
    {
        var output = await Tool.RunAsync(arguments, User);                 // the project's own runner
        if (Tool.CreatedApiKey(output) is { } apiKey)
        {
            Scope.AddSecret(apiKey);                                        // a credential of this run: masked from now on
        }

        await Scope.AttachTextAsync($"run-{Data.Hex(4)}.txt", output);      // redacted, attached to the result
        return output;
    }

    protected async Task ApproveAsync(string verificationUrl)
    {
        var context = await OpenBrowserAsync(User);                         // the browser starts here, signed in as the user
        var page = await context.NewPageAsync();
        await page.GotoAsync(verificationUrl);
        await page.GetByRole(AriaRole.Button, new() { Name = "Confirm" }).ClickAsync();
    }
}
```

### The Platform's shared code

In this repository the Platform's three suites (the admin UI's `src/Platform/UI.Admin.AutomationTests`, the CLI's `src/Platform/Cli.AutomationTests` and the journeys `src/Platform/Journeys.AutomationTests`) share their code through three projects, and no suite references another:

| Project | Used by | Contents |
|---|---|---|
| `42.Platform.Automation.Shared` (`src/Platform/Automation.Shared/src`) | the three suites and the two projects below | What every surface shares (below); no test engine |
| `42.Platform.UI.Admin.Automation` (`src/Platform/UI.Admin.Automation/src`) | the admin suite, the journeys | What drives the admin UI: the page objects (`Pages/`), the generated data (`Data/`, `PlatformData`), the AuthKit sign-in (`Access/AuthKitSignIn.cs`), the support of the tests (`Support/`), `PlatformTarget` with `ValidateAdminUi` and `PlatformTargetCheck`, and the step class `ConfigurationSteps`; it references `Runtime.TUnit` for `TUnit.Core`, never the `TUnit` package |
| `42.Platform.Cli.Automation` (`src/Platform/Cli.Automation/src`) | the CLI suite, the journeys | What runs `sform`: the runner (`Running/`, with `SformResult`, `SformLocator` and `SformSession`), the homes and sign-ins (`Access/`), `CliData`, `CliSettings`, and the step class `ConfigurationExportSteps`; no test engine. It references `src/Platform/Cli/src` as build output and records the path of the built `42.Platform.Cli.dll` in its own assembly (the target `RecordSformPath`), which `SformLocator.RecordedPath` reads, so every suite that references it builds and finds `sform` |

`42.Platform.Automation.Shared` (not packable, without a test engine) holds: `AuthKitHostedPage` (the steps on WorkOS' AuthKit hosted page: `EnterCredentialsAsync`, `ContinueButton`, `PasswordOf`, `TypeAsync`, `IsOnHost`), `AuthKitSignInFlow` (the base of a Platform project's `ISignInFlow` "AuthKit": `Name`, the `workos:*` sign-in storage items), `Role`, `[UserRole]` with `UserRoleAttribute.Of(type, method)`, `PlatformRoles` (the project role names and `RequirementOf(role)`), `PlatformNames` and `PlatformTargetSettings` (the shared `Target` keys `Organization`, `Project`, `View`, `RoleProjects` with `RoleProjectOf(role)` and `Validate(errors)`, and `Placeholders()`, the names `organization`, `project` and `view` that the three setups return as their `TargetPlaceholders`; `BaseUrl` is the admin UI's URL for the admin suite and the journeys, and the API's base with `/api` for the CLI's).

It also holds the step classes, in `Steps/` (namespace `_42.Platform.Automation.Shared.Steps`): the business actions that more than one surface takes, each over the test's `TestScope` and an interface for the surface the test drives. `OrganizationSteps(scope, target, projects)` has `CreateDisposableProjectAsync(name, cancellationToken)`: it checks that the leased user is an Owner of `Target:Organization` (else `A disposable project needs an Owner of Target:Organization '…', and … is none; mark the test [UserRole(Role.Owner)].`, and nothing is created), has the surface (`IProjectCreator.CreateProjectAsync(organization, project, cancellationToken)`) create the project and lets its exception pass unchanged, then writes the key into the report's property `disposableProject` (`OrganizationSteps.DisposableProjectProperty`) and names the bare name `<disposable-project>` in the scope's placeholders. It returns a `DisposableProject` (`Organization`, `Project`, and `Key`, `<organization>.<project>`, as `sform -p` takes it). The caller gives the name, because each suite has its generator and its prefix. The admin UI's surface is `OverviewProjectCreator` (the organization overview, in `UI.Admin.Automation`), which the admin suite and the journeys use, the CLI suite's `SformProjectCreator` (`sform account points create` in a pseudo terminal). `ConfigurationApiSteps(api)` reads the API over a client of `TestScope.CreateHttpClient`: `ReadResolvedAsync(organization, project, view, key, apiKey, cancellationToken)` is `GET v1/{organization}/{project}/{view}/configuration/{key}/resolved` as a machine, with `Authorization: ApiKey <key>` on the request, and returns the `Content` of the answer as a detached `JsonObject`; another answer throws `GET <path> gave <code> (<status>): <why>. The body: <first 500 characters>`. A step class never narrates: the test calls `Step(n, "…")` with the number of the step in its own case and then the step class, and a shared action of several steps has one method per step. The admin suite's `StepClassTests` (category `Checks`) holds every type in a folder named `Steps` and every type named `*Steps` of the three projects and of the three suites to that rule. The project's unit tests are in `src/Platform/Automation.Shared/test`.

## Shared fixtures

A setup that tests share by a key and only read derives from `SharedFixture` (`Runtime.TUnit`), TUnit's `IAsyncInitializer` and `IKeyedDataSource`. A test class takes it through a `required` property; TUnit makes one instance per key and run and calls its `InitializeAsync` once, before the first test that reads it:

```csharp
[ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = AnnotationQueriesFixture.SharedKey)]
public required AnnotationQueriesFixture Queries { get; init; }
```

| Member | Meaning |
|---|---|
| `Key` | The key of the attribute; TUnit sets it before `InitializeAsync` |
| `RequiredUser` (protected virtual) | The pool user the set-up leases; `UserRequirement.Any` by default |
| `SetUpLimit` (protected virtual) | The time `SetUpAsync` may take, 5 minutes by default, without the wait for the user (`Users:LeaseTimeoutSeconds`) |
| `SetUpAsync(scope, cancellationToken)` (protected abstract) | Creates the data as `scope.User`. Names come from `scope.Data`, never from `TestContext.Current`, which is whichever test came first. The limit is cooperative: pass the token on |
| `InitializeAsync()` | TUnit's call: the set-up below |

**The set-up** (`AutomationSession.SetUpSharedAsync(fixture, user, limit, setUp, cancellationToken)`, engine-neutral):

1. Without a session (`UiAutomationSession.Current` is null: no target, a replay, a start that failed) `InitializeAsync` returns at once, and the tests skip themselves or fail in their own `[Before(Test)]` with their usual message. TUnit does not call it for `--list-tests`. Without a key it throws a `SharedFixtureException`: `The shared fixture <type> has no key: take it with [ClassDataSource<…>(Shared = SharedType.Keyed, Key = "…")], so the tests that name one key share one set-up.`
2. A scope of its own, with the identity `<assembly>/<full name of the class>/<key>` and the key as its method: its files are in `<run>/<class>/<key>/` by the rule of a test's folder, and `Execution:Seed` repeats its names. It leases the user and opens no page (`TestScopeOptions` `Browser`, `SignedIn` and `Record` off).
3. `setUp(scope, token)`. The token ends with the run, or after the limit on the session's `TimeProvider`.
4. The scope ends without a report, which returns the user, and the browser provider learns that it is done. So no lease is held while the tests run, and the scope is neither recorded nor in `results.jsonl`.
5. On success the log has `The shared fixture '<key>' was set up in <s> s with <user>.`
6. A cancellation of the run is thrown again as it is. Any other failure becomes one `SharedFixtureException`: `The shared fixture '<key>' (<class>) was not set up on <target>: <type>: <message>. Every test that reads it fails with this message, and a retry does not set it up again. Its <files> are in <folder>.` When the limit ended the set-up, the reason is `TimeoutException: the set-up did not end within <n> s`, whatever it threw. The reason and the target go through the scope's `Redact`, so a secret that the set-up registered with `AddSecret` is masked too, and the inner exception is kept only when that leaves its text as it is. The files are named and not attached, because no test owns them.

The target check takes the same steps through one private method, and its messages did not change.

**The outcomes.** Each test that reads a fixture whose set-up failed fails with its `SharedFixtureException` at its first attempt: `[ConfiguredRetry]` never runs it again, because the engine sets a fixture up once per run. `IsBlocking` is `true` when no pool user or browser was there for the set-up (`AutomationOutcomes.IsBlocking` of the failure, taken before the inner exception can be dropped); the tests are then `Blocked`, else `Failed`.

**The rules** (`SharedFixtureRules`, read by reflection over `CustomAttributeData`, so no fixture is created):

- `Check(assembly)`: what is wrong with how the concrete classes that derive from `AutomationTest` take their fixtures, with the properties of their base classes; empty when nothing is. It refuses a public constructor with parameters, `<class>: its constructor has parameters. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from results.jsonl. Take a fixture through a property: [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")] public required T … { get; init; }`, and a property of a `SharedFixture` type without `[ClassDataSource<T>]` with `Shared = SharedType.Keyed` and a key, `<class>.<property>: a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]; without it each test sets the fixture up again, or never.` A suite runs it as a test without a target (the admin suite's `SharedFixtureTests` in `Checks`, the CLI suite's `SharedFixtureSelfTests` in `SelfTest`), not at its start, because an exception there fails every test of the run and reports none.
- `KeysOf(testClass)`: the keys of the shared fixtures a test class reads, sorted ordinally. The plan of a run lists them at each test as `tests[].fixtures`.

**Rules without a check.** A fixture is read-only: a test that changes what it reads takes a project of its own. A class that takes a fixture holds only tests that read it, because TUnit fills the property for every test of the class, and each would wait for the set-up and fail with it. While a set-up runs, each test that waits for it holds one of the places of `Execution:MaxParallelTests`. It cannot block the set-up, because it has not leased a user yet, but a set-up should be short. The base class has no `DisposeAsync`, because the data is kept: a fixture that needs one implements `IAsyncDisposable` and accepts the call when nothing was set up.

In this repository the first fixture is the CLI suite's `annotation-queries` (`AnnotationQueriesFixture`, see its [Shared fixtures](../../../Platform/Cli.AutomationTests/automation-tests.md#shared-fixtures)), and the guide's [chapter 12](guide/12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key) shows it. The adapter's integration tests (`src/Libraries/Testing/UI.Automation.Runtime.TUnit/testint`, a TUnit executable) run sample fixtures in TUnit's own engine: two classes with one key share one set-up, a set-up that throws fails each test at its first attempt, a set-up whose role no pool user has blocks them, and a run without a target sets nothing up.

## Variants from JSON models

A test method can run once per variant, with its variants kept as data in `<Class>.json` next to `<Class>.cs`. Use it for a family of cases that differ only in their data: the same steps, with another noun, address or annotation. A single test keeps its data there, too, as one variant ([One case with a model](guide/10-scenario-models.md#one-case-with-a-model)); in the admin suite every test of a case does, or says why it has none ([A test without data](guide/10-scenario-models.md#a-test-without-data)).

- **`ScenarioModels`** (`Runtime`, namespace `_42.Testing.UI.Automation.Runtime.Scenarios`) reads and checks the file. It knows no engine.
- **`JsonModels`** (`Runtime.TUnit`) turns the variants of a method into TUnit's data rows (`TestDataRow<T>`).
- **`TestIdentityFactory`** (`Runtime.TUnit`) gives each variant its id and its case.

The spec is [2026-12-19 Scenario Models as Data](specs/2026-12-19%20Scenario%20Models%20as%20Data.md); `$shared` and `$variants` come from section 2 of [2026-12-21 Input and Output Models, Corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md). The first user is the CLI suite's `SchemaRestoreTests` (`src/Platform/Cli.AutomationTests/src/Tests/Schemas/`), the restore of the three kinds of schema, whose file holds the data each variant creates.

### The file

- **Place and name.** `<Class>.json` lies next to `<Class>.cs` and is embedded without `DependentUpon`. MSBuild then names the resource after the project's root namespace, the folders and the file. That is the class's full name plus `.json` while the namespace mirrors the folders (`ScenarioModels.ResourceNameOf(type)`). One item embeds every model file of a project:

  ```xml
  <EmbeddedResource Include="Tests\**\*.json" />
  ```

  With `DependentUpon`, MSBuild names the resource after the first type of the `.cs` file, without `.json`, and the reader does not find it.
- **Shape.** The root is an object keyed by the names of `[Test]` methods of the class. Each value has one of two forms:
  - a non-empty array of variants, where a variant is an object;
  - an object with `$variants`, that array, and the optional `$shared`, an object of the model keys that every variant of the method shares.

  The keys of a variant that start with `$` are its descriptors; the other keys are its model.
- **Syntax.** Comments and trailing commas are allowed. A key twice in one object is an error, at any depth.

```jsonc
{
  // SCH-TYP-06, SCH-ANN-06 and SCH-DSC-06 of docs/Platform/Cli.AutomationTests/test-cases.md: a Testiny case each.
  "Schema_Restore": {
    "$shared": {
      "schemas": {
        "v1": { "type": "object", "properties": { "req": { "type": "string" } }, "required": ["req"] },
        "v2": { "type": "object", "properties": { "req": { "type": "string" } } }
      },
      "configuration": { "a": 1 }
    },
    "$variants": [
      { "$name": "type", "$case": 491, "kind": "type", "annotations": ["<rst>", "<unt>"], "address": ["unt"], "configured": "<unt>" },
      { "$name": "annotation", "$case": 489, "kind": "annotation", "annotations": ["<rst>"], "address": ["<rst>"], "configured": "<rst>" },
      { "$name": "descendant", "$case": 490, "kind": "descendant", "annotations": ["<rst>", "<unt>"], "address": ["<rst>", "unt"], "configured": "<unt>" }
    ]
  }
}
```

**Shared keys.** `$shared` keeps the data that every variant of a method has once:

- The merge is shallow: a variant's key replaces the shared key of the same name whole, also when both are objects.
- The merged model has the shared keys first, in their order. An override takes the place of its shared key, and the variant's own keys follow.
- `$shared` holds model keys only: a descriptor in it is an error. A variant's key that equals a shared key only when the case is ignored is an error too.
- A variant's location stays `Method[index]`, with its index in `$variants`.
- `ScenarioVariant.Model` is the merged model, so the binding, `ModelHash`, the input model and the tools of the recordings see the variant's whole data. A variant with `$shared` has the hash of the same model written out.
- A shared value that does not bind is reported once per variant, because the binding knows the merged model only.

**Data, not expectations.** A model holds the test's parameters and the data it creates: the annotations, the schemas and the configurations, with placeholders such as `<rst>` for the keys the test generates. The expected results stay in the checks of the test's code, next to the case's steps; a model holds no logic, so it never becomes a second test language (decision 11 of [the plan](tholistic-plan.md#decisions)). A placeholder binds as text. The test names its generated values with `Placeholders.Set` and calls `Fill(declared)` once, which returns a new model with every `<name>` replaced (see [Input and output models](#input-and-output-models)).

| Descriptor | Required | Value | Becomes |
|---|---|---|---|
| `$name` | yes | Lowercase words joined by hyphens (`^[a-z0-9]+(-[a-z0-9]+)*$`), at most 40 characters, unique in the method | The display name `<Method>(<name>)`, and through it the test's id |
| `$case` | no | A positive integer or a non-empty string | The variant's only case link, in place of the method's and the class's `[TestCase]`. It has no `System`, so it applies to every reporter. A number is written in invariant digits, as `[TestCase(491)]` writes it |
| `$labels` | no | An array of non-empty strings, unique without case | The variant's categories |
| `$skip` | no | A non-empty string | The skip reason: TUnit skips the variant |

Any other key that starts with `$` is an error. A label cannot be a category of the framework: `Elementary`, `Serial`, `Maintenance` or `Area-…`, in any case. Their attributes do more than add a category (`[Serial]` adds a parallel constraint), and the method's attributes decide them for all its variants. A suite may refuse more labels: the CLI's catalogue check refuses its own categories.

**The model** is the variant without its descriptors. It binds to the type of the test's parameter, an immutable record, through System.Text.Json with reflection (`ScenarioVariant.Bind`):

- camelCase names, matched in any case; a name twice in one model (also `Kind` and `kind`) is an error;
- no unknown property;
- every required constructor parameter is there;
- no `null` for a non-nullable property;
- enum values as their camelCase names, never as numbers;
- numbers as numbers, never as strings.

### `JsonModels`

A test takes its variants through `[MethodDataSource]` and a one-line static method of its class:

```csharp
[Area(Area.Schemas)]
public sealed class SchemaRestoreTests : CliTest
{
    public static IEnumerable<TestDataRow<SchemaRestoreModel>> Kinds()
        => JsonModels.Read<SchemaRestoreModel>(typeof(SchemaRestoreTests), nameof(Schema_Restore));

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task Schema_Restore(SchemaRestoreModel declared)
    {
        await CreateDisposableProjectAsync();
        var rst = Placeholders.Set("rst", CliData.ResponsibilityKey());
        if (declared.Kind != SchemaKind.Annotation)
        {
            Placeholders.Set("unt", CliData.UnitKeyOf(rst));
        }

        var model = Fill(declared);   // <rst> and <unt> replaced, a new instance
        // The steps, on model.Kind, model.Annotations, model.Schemas, …
    }
}

public sealed record SchemaRestoreModel(SchemaKind Kind, string[] Annotations, string[] Address, string Configured, SchemaVersions Schemas, JsonObject Configuration);
```

`JsonModels.Read<TModel>(testClass, method)` returns one `TestDataRow<TModel>` per variant, in the order of the file. A row has the bound model, the `DisplayName` `<method>(<$name>)`, the `Categories` of `$labels` and the `Skip` of `$skip`. `--list-tests` shows `Schema_Restore(type)`, `Schema_Restore(annotation)` and `Schema_Restore(descendant)`. TUnit calls the source once per process and passes the instance it yielded to the test, so a test must not change its model; `Fill` returns a new instance and leaves the declared one as it is.

`Read` checks everything before it returns:

- the class's assembly has the resource;
- the file parses (the rules above);
- every key of the file is a public `[Test]` method of the class or of a base class, and the method has a key;
- neither the method, nor its class, nor the assembly has TUnit's `[DisplayName]` (any `DisplayNameFormatterAttribute`), which would replace the names of the variants;
- every variant binds to `TModel`.

### A variant's identity and cases

`TestIdentityFactory` finds the variant of a test by its class, its method and its display name: `ScenarioModels.Find`, then the variant whose `DisplayName` is the test's. Neither the order of the rows nor the argument instance matters.

| | A test without models | A variant |
|---|---|---|
| Id | `<assembly>/<class>/<method>`; a data-driven case adds its display name and `#<hash>` of TUnit's positional `TestId` | `<assembly>/<class>/<method>/<method>(<name>)`, without `#<hash>`. Class rows and `[Repeat]` still add it |
| Cases | `[TestCase]` of the method and the class | The variant's `$case` alone when it has one, else the `[TestCase]` of the method and the class |
| Categories | TUnit's: `[Category]` and the attributes derived from it | TUnit's, `$labels` included |

The same rules work without a `TestContext`: `FindVariant(classType, methodName, displayName)`, `CasesOf(classType, methodName, variant)` and `IsOneOfSeveral(details, variant)`. What follows from them:

- A variant keeps its data seeds, its artifact folder and its key in `results.jsonl` when its file is reordered or gets more variants.
- The session plans the variants with their cases from its start. A Testiny run therefore plans the case of each variant, and each variant's result goes to its own case. A case that several tests link still gets the worst of their results, so a case that a passed and a skipped variant share is SKIPPED.
- A recording takes the steps of the variant's case and is published to that case, and its QA review compares it with that case.
- TUnit skips a `$skip` variant before the test's hooks, as it skips a test by an attribute, so `[assembly: ReportResults]` reports it.

### Errors

Every problem names the file, the method, the variant (its index from 0, and its `$name` when it has one) and what is wrong:

```text
SchemaRestoreTests.json: Schema_Restore[2]: $name is missing.
SchemaRestoreTests.json: Schema_Restore[1] (annotation): $.kind: The JSON value could not be converted to _42.Platform.Cli.AutomationTests.Tests.Schemas.SchemaRestoreModel.
```

The two forms of a method add their own problems, each after `<file>: <method>: `:

| Case | Problem |
|---|---|
| The value is neither an array nor an object | `the value must be an array of variants, or an object with $shared and $variants, not <value>.` |
| `$variants` is missing | `$variants is missing.` |
| `$variants` is no array | `$variants must be an array of variants, not <value>.` |
| `$variants` is empty | `the array of variants is empty.` |
| `$shared` is no object | `$shared must be an object, not <value>.` |
| A `$` key in `$shared` | `$shared: <key> is a descriptor; $shared holds model keys only.` |
| Another key beside the two | `<key> is not a key of a method; the keys are $shared and $variants.` |

A key twice in `$shared` is reported once, with its path `$shared.<key>`. A variant's key that differs from a shared key only in case is reported at the variant, `<file>: <method>[<index>] (<name>): <key> and the shared key <shared> differ only in case.` A file without the method's key names both forms: `SchemaRestoreTests.json: the file has no key Schema_Restore; its variants go in "Schema_Restore": [ { "$name": "…", … } ], or with shared keys in "Schema_Restore": { "$shared": { … }, "$variants": [ … ] }.`

- `ScenarioModels.Parse` checks the whole file except the models. It collects every problem, then throws one `ScenarioModelException`: `Problems` has one line per problem, and the message is the one problem, or `N problems in the JSON models:` with a line `- <problem>` each.
- `ScenarioModels.Find` reads the resource once per class and keeps the result, an error included, so every caller gets the same exception. A class without the resource gets `null`.
- `ScenarioVariant.Bind` gives the JSON path of the failure in the model (`$` for a missing required parameter) and the message of System.Text.Json without its line numbers, which count in the model and not in the file. The message names the type that System.Text.Json names: for a wrong enum value of a record's constructor parameter, the record and not the enum. Two more problems name the variant too, so that a reader collects them with the others. A type that System.Text.Json cannot bind gives `<Type> cannot be bound: …`, for example a constructor parameter that binds to no property, or two properties of one JSON name. An exception of the model's own code, such as a constructor that checks a value, gives `<Type> refused the model: <exception type>: …`, on one line.
- A missing resource names the expected resource and the `EmbeddedResource` item. It also lists the resources of the assembly whose names end with `.<Class>.json`, from a folder that does not follow the namespace, or `.<Class>`, from `DependentUpon`.
- `JsonModels.Read` throws every problem of the method at once. TUnit then reports one failed test named after the method, with all of them in its message, and no variant runs (exit code `2`).
- `TestIdentityFactory` finds no variant in a file that does not parse; the method's failed test says why.

| Type | Members |
|---|---|
| `ScenarioModels` | `ResourceNameOf(type)` (`<full name of the class>.json`), `Find(type)` (the class's `ScenarioModelFile`, `null` without the resource), `Parse(json, source)` (for tools and tests; `source` is the file name the problems give) |
| `ScenarioModelFile` | `Source` (`SchemaRestoreTests.json`), `Methods` (the keys, in the order of the file), `VariantsOf(method)` (empty without the key) |
| `ScenarioVariant` | `Source`, `Method`, `Index`, `Name`, `Case` (a `TestCaseLink` or `null`), `Labels`, `Skip`, `Model` (a `JsonElement`: the merged model, `$shared` included), `ModelHash` (`sha256:<hex>` of the model as canonical JSON: the order of keys, whitespace, comments and escapes do not count, a value and the order of an array do), `DisplayName`, `Bind(type)`, `Bind<T>()` |
| `ScenarioModelException` | `Problems` |

## Input and output models

Each attempt of a test writes two files next to its other artifacts: `input.json`, what the test was given, and `output.json`, what the product answered in each step. A recording's set carries both, so the player shows them, and the output diff compares the output models of a run with those of a base, so a reviewer sees what a change did to the product's answers. The models are evidence and never a verdict: an observation is never asserted, and a changed output never fails a test; the checks in the code decide that (decisions 11 and 12 of [the plan](tholistic-plan.md#decisions)). The specs are [2026-12-20 Input and Output Models of a Test](specs/2026-12-20%20Input%20and%20Output%20Models%20of%20a%20Test.md) and [2026-12-21 Input and Output Models, Corrections](specs/2026-12-21%20Input%20and%20Output%20Models%2C%20Corrections.md); the types are in the namespace `_42.Testing.UI.Automation.Runtime.Models` and, for the diff, `….Models.Diff`.

### The files

| File | Schema | What it holds |
|---|---|---|
| `input.json` | `42.ui-automation.input.v1` | `test` (its id, class, method, display name, variant and cases), `attempt`; `model`, the variant as its file declares it: `resource` (`<namespace>.<Class>.json`), `method`, `name`, `hash` (its `ModelHash`) and `value` (the model with `$shared` merged in and its placeholders as written), or `null` for a test without JSON models; `placeholders`, each `<name>` and the value it took, in the order of registration; `run`: `runId`, `seed` (the session's), `testSeed` (the attempt's `SeededData.Seed`), `profile`, `target` (the base URL without user info, query and fragment), `user` (the leased user's fingerprint, never the e-mail address), and a field per name of the target (see the setup's `TargetPlaceholders`) |
| `output.json` | `42.ui-automation.output.v1` | `test` and `attempt` as in `input.json`, `layout` (`desktop` or `phone` for a test with a page, else `null`), `outcome`, and `steps`: each with its `index` (0 for the preparation before the first step, then the step's position), `caseStep` (its number in the case, `null` for a step that is not the case's), `title` and `observations` by name |

- **When.** The scope writes both at its end, after the video and before `console.log`, for a scope that is recorded (not the target check) while `Output:Enabled` is on: always in recording mode, else as `Output:Keep` says. A blocked attempt that has a scope gets them too. Their kinds are `ArtifactKind.InputModel` and `ArtifactKind.OutputModel`, and TUnit's result gets them like the other artifacts.
- **Redaction.** Every string and property name goes through `Redact` before a file is written: the settings' secrets, the pool users' e-mails and the secrets of `AddSecret` are `***`.
- **Reserved names.** `AttachTextAsync` refuses both names: `The scope writes input.json itself (the input and output models); attach the text under another name.`
- **Reading.** `InputModelFile` and `OutputModelFile` are the records. `OutputModelFile.Read(json)` ignores properties it does not know and throws an `InvalidDataException` for another schema (`output.json has the schema <found>, not 42.ui-automation.output.v1.`) and for a file without what a reader needs: `output.json holds no test.`, `… holds no steps.`, `… has a step without its title or observations.` and the like.

### Placeholders and `Fill`

`Placeholders` (`Scope.Placeholders`, a `PlaceholderMap`) names the values that differ in every run, such as a generated key. `Fill` puts the values into the test's declared model; the output model puts the names back into what the product printed, so the outputs of two runs compare equal.

| Member | Meaning |
|---|---|
| `Set(name, value, forms)` | Names a value and returns it. `forms` are other texts of the same value, such as a path with the other separator, which normalize to the same name. A name set again fills with its later value, and its earlier values still normalize to it |
| `Next(kind, value)` | Gives a generated value the automatic name `<kind-n>`, counted from 1 per kind, and returns the value. A value that has a name keeps it. A name from `Set` takes the value over from its automatic name |
| `Fill(record)` | A new instance of the record with every string and property name filled: serialized by its own type and bound again as strictly as a JSON model. `Fill<T>` refuses what is not a record: `Fill<T> fills records; use FillJson for a <Type>.` |
| `Fill(text)`, `FillJson(node)` | A filled text, and a filled copy of a JSON document |
| `Normalize(text)` | Each registered value becomes its `<name>`: in one pass, the longest value first |
| `Values` | Each `<name>` and its value, in the order of registration: the `placeholders` of `input.json` |

- **Names.** A letter, then letters, digits and `-`, given without the angle brackets: `Name the placeholder <rst> without the angle brackets: "rst".`, `'…' is no placeholder name: a letter, then letters, digits and '-'.` An empty value is refused: `A placeholder's value must not be empty.`
- **Short values.** A value under 4 characters fills but never normalizes, as the redaction leaves short texts alone, so `ab` in an output stays `ab`.
- **Unknown names.** A `<name>` that the test did not register stays as it is, with one warning per name: `<location>: <name> is no placeholder of the test, so it stays as it is.`, where the location is the variant's (`SchemaRestoreTests.json: Schema_Restore[0] (type)`).
- **Keys.** When two keys of one object become the same key once filled, `Fill` throws a `ScenarioModelException`: `<location>: <path>: the keys <first> and <second> are both <filled> when filled.`
- **Once per record.** `Fill(declared)` once, after the test has named its keys, and the filled record from then on. The declared model is the instance TUnit passes to every attempt, so it stays as declared.

**What the scope registers.** Before the test's body: `<run>`, the run id in three forms (as it is, with `_` for each `-`, and that in upper case, as keys and variable names have it); `<base-url>`, the target without user info, query, fragment and trailing `/`; the names of the target from the setup's `TargetPlaceholders`, replaced as whole tokens only (no letter, digit, `_` or `-` next to them), the value `default` never; and `<user>`, the leased user's display name when the pool gives one. `LeaseAnotherUserAsync` names the second user `<user-1>` (`Next("user")`). The suites register more: their data generators name every key and name they generate (`Next`), so `<rst-1>` and `<prj-1>` need no code in the test; see the guide's [05, Generated names in the output](guide/05-test-data.md#generated-names-in-the-output).

### Observations

The output model (`Scope.Output`, an `OutputModel`) keeps per step what the product answered, as observations by name. An observation goes to the step that is current at the call; step 0, `Preparation`, holds what comes before the first `Step`, and appears only when it has an observation.

| Call | Kind | Data |
|---|---|---|
| `Observe(name, value)` | `value` | The value as JSON (the web defaults, enums as names), serialized at once; a `JsonNode` as a copy. A string of several lines becomes the array of its lines, at any depth. A value that cannot be serialized records its error |
| `ObserveAsync(name, locator)` | `aria` | The ARIA snapshot of the locator's first match, as lines, with the values of its password fields as `***`; also without `Output:AriaSnapshots`. A locator that matches nothing records the error `InvalidOperationException: the locator matches no element.` |
| `Scope.Output.ObserveCommand(command)` | `command` | A finished run of a command (`CommandOutput`), named by its command line: `exitCode`, and `stdout` and `stderr` as lines, or `screen` alone for a run in a terminal, whose screen holds both streams. An empty stream is left out |
| The scope, with `Output:AriaSnapshots` | `aria`, `url` | `page`, the snapshot of the page at the end of each step, and `url`, its path (see "Snapshots of the page") |
| A call of a client of `Scope.CreateHttpClient` | `http` | Named `<METHOD> <path>`: the path below the base address, unescaped, without the query (a call outside the base address keeps its scheme, host, port and path, never its user info). `status`, `contentType` (the media type alone, left out when the answer has none), and `body`: JSON as JSON (as text when it does not parse, or has a key twice), any other text as text, nothing of another type; a body over 1 MiB as its length, `bytes` |
| The same, for a POST of `application/json` whose body is a JSON-RPC request | `mcp` | Named by the JSON-RPC method and its tool or prompt (`params.name`), such as `tools/call list_projects`. `status`, and the answer of the request's id, read from the JSON body or the event stream to its end: `result`, or `rpcError` for an error of JSON-RPC, without `contentType`; a stream that ends without it has the error `the stream ended without an answer to the request`. An answer without JSON-RPC, such as a `401`, is kept as an `http` answer is. A notification, a request whose `id` is `null` and the client's answer to a request of the server are not observed |

- **Errors.** An observation that fails has `error` in place of its data, with the kind it would have had.
- **Calls.** The observer reads the body of a request only for a `POST` of `application/json`, to find a JSON-RPC request. Never kept: the value of any header but the answer's content type (a machine's key goes in a header), the query, the user info of an address, and the body and the arguments of a request (of a JSON-RPC request, only its method and tool, in the observation's name). A failure of the transport fails the call with its own exception, as without the observer, and is observed as `error`: a failed send; a request body that breaks while it is buffered (the request is not sent); an answer body that breaks while it is buffered, or the caller's cancellation while it is read (the answer is disposed). A failure of the observer itself, such as a charset it cannot decode, never fails the call: the observation has `error`, and the caller reads the same bytes. Each observation goes to the step that is open when its answer was read. The client refuses a synchronous `Send`, also while nothing is observed: `The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.`
- **Refused.** `Observe` throws for an empty name, for an `ILocator` (`An ILocator is observed by its ARIA snapshot: use ObserveAsync.`) and for a task (`A task is no value: await it, then observe its result.`), also while the model is off, so a test behaves the same in every profile.
- **Names.** Trimmed and normalized as the data; over 120 characters, the first 111, `…` and 8 hex digits of a hash of the whole name. A name the step has already gets ` #2`, ` #3`.
- **Off.** With `Output:Enabled` off, and in a scope that is not recorded (the target check), every call returns at once. `Placeholders` and `Fill` work either way.
- **After the end.** `CompleteStepsAsync` ends the steps; an observation after it is ignored with one warning: `an observation after the end of the test's steps is ignored (does the test go on after its end?).` A command and a call after it are ignored without one, because the clean-up of many tests runs commands and makes calls; the client still works.

**How the data is built.** An observation stays raw until the scope writes `output.json`, which builds every step once, in this order: `Redact`; the placeholders (`Normalize`); `<time>` for an ISO 8601 time and `<guid>` for a GUID; the suite's patterns of `Output:Normalize`; the split into lines at `\r\n`, `\n` and `\r`; and the cuts. Each array keeps `Output:MaxLines` items and counts the others in the observation's `truncated`; each line and string keeps `Output:MaxValueLength` characters, the last of them `…`; an error keeps 200. So a secret or a name that a test registers late applies to every step. The step titles are normalized as the data.

### Snapshots of the page

With `Output:AriaSnapshots`, the start of each step (and `CompleteStepsAsync` at the end of the last one) observes the page of the step that ends: `page`, the ARIA snapshot of `Output:AriaRoot` (`body` when the root matches nothing, then its first match), and `url`, the page's path, percent-decoded, without the query and fragment. The values of the page's password fields are `***` in the snapshot. One reading has 2 s in all; a snapshot that takes longer records `TimeoutException: the snapshot took more than 2 s.` A failed snapshot never fails the test.

`CompleteStepsAsync` (`TestScope`) runs once: the engine adapter calls it before `CleanUpAsync`, so the last snapshot shows the page as the test left it and not after its clean-up, and the end of the scope calls it for a scope without one. Later calls return the same task, and it never throws.

The admin suite turns the snapshots on in its `recording` profile. Measured on its area Annotations (34 tests, runs of `Record-Tests.ps1 -Preview`): 229 snapshots a run (195 steps and 34 preparations) with no error, the output models of one run 4.36 MB (0.05 MB without the snapshots, the largest test's 0.27 MB), and the runs 2.8 % longer on the mean of their sums (667.7 s against 649.5 s, three runs of each kind in turn at one commit). The pages have up to 642 lines and the bulk create of 1,001 keys 1,239, so the profile keeps 1,500.

### The output diff

`OutputModelDiff.Compare(before, after)` compares two recordings of one test, a base and a head, by the same rules as the recording player ([Comparing two recordings](#comparing-two-recordings)), so a pull request's table and the page that it links to say the same. Each side is a `ComparedRecording`: its output model, and with them its timeline, which says which step is which however they are numbered, and its input model, which says which texts are placeholders. Without a timeline the steps pair by their numbers, and the result says so (`PairingNote`).

- **What is compared.** The texts without what changes in every run: the generated names, the ids, the address and the names of the target. They are shown as the files have them. Observations pair by name; in one step, the commands left over pair when their leading words are equal, so `sform story set rst.common` and `sform story set <rst>` are one renamed command. Values compare property by property, and names by their case; a value of another type, such as `"3"` in place of `3`, is a change.
- **Once.** A change that stays on the page is in the snapshot of every later step. It is one change, told at its first step, with the steps that have it again (`AlsoIn`) or nearly (`NearlyIn`).
- **What does not count.** Lines inside a toast, generated names that only stand in another order, and the steps that a failed recording did not reach are in the result with `Counts` `false`. `Count` is the number of the others, and `Same` is a count of 0. The wrong one of two generated names, such as the row of the other key or a request for it, does count (`Why` `Name`). Which name of one recording is which of the other is taken from `input.json` when both tests gave names to the same placeholders, else from the lines that are equal otherwise.
- **Another page.** When a step ends at another address, that is the one change of its page: the snapshots of two pages are not compared.

The result is an `OutputDiff` of `OutputChange`s: the `Kind`, the `Step` as a reader names it (`Step 2`, `Preparation`), the `Observation`, the `Path` inside it such as `$.stdout`, the lines `Removed` and `Added`, and up to 3 lines around them (`LinesBefore`, `LinesAfter`). `Cuts` names the observations with lines that a recording left out (`Output:MaxLines`), where a difference is not seen.

| `Kind` | The difference |
|---|---|
| `Lines` | Lines of a value |
| `Added`, `Removed`, `AnotherKind` | An observation that only one side has, or one of another kind |
| `Renamed` | A command with another name and the same output, or an observation, such as a request, whose name has the wrong one of two generated names (`Why` `Name`) |
| `AnotherPage` | Another address at the end of the step |
| `StepAdded`, `StepRemoved`, `StepMoved`, `StepReplaced` | A whole step |
| `StepNotReached` | A step that the other recording did not reach, because it failed before |

The rules are data, in `src/Libraries/Testing/conformance/`: `rules.json` with the thresholds and the patterns, and vectors that the tests of the library and of the player both run. After a change of `rules.json`, `node tools/comparison-rules.mjs` in `docs/42for.net` writes the page's copy.

`OutputDiffReport.RunAsync(fileSystem, caseSystem, ancestry, variable)` compares a run with its base, from variables:

| Variable | Meaning |
|---|---|
| `OUTPUT_DIFF_ARTIFACTS` | The run's artifacts folder. Every `output.json` below it, by its name; of the attempts of one test and layout the last that passed. A test that did not pass is left out, because it has no published set |
| `OUTPUT_DIFF_HEAD` | The commit of the run |
| `OUTPUT_DIFF_OUTPUT` | The folder for `output-diff.json` and `output-diff.md` |
| `OUTPUT_DIFF_SINCE` | Optional: the commit where the branch starts; the head without it |
| `OUTPUT_DIFF_BASE` | Optional: an artifacts folder of another run as the base, in place of the published sets: a test pairs by its id and layout, and no case system, git or network is used |

A missing required variable is an `InvalidOperationException` that names it (`OUTPUT_DIFF_HEAD is not set: it is the commit of the run.`); nothing else throws. The `timeline.json` and `input.json` next to each output model are read too; one that is missing or cannot be read makes the comparison less exact, and the latter is a note. **The base** of a test is the newest complete set of its case's recordings in the case system (`Reporting:CaseSystem`) that is of the same variant, has an output model of the head's layout, is not of the head's own commit nor `local`, and whose commit is in the history of `OUTPUT_DIFF_SINCE`, or of the head without it. `GitCommitAncestry` answers that with `git merge-base --is-ancestor`, then `git cherry` for a commit that a rebase gave another id (pull requests are merged by rebase). `git cherry` misses the copy when another merge had changed a line next to its change; then a commit of the history with the same author, author's date and subject is the copy when it also changes the same lines. A file that the pull request renamed may have changed elsewhere before the merge. A pull request whose merge changed its lines (a conflict, a squash of several commits) is not found, nor one that changed a file which `main` had renamed by then, and neither is an empty commit, or a merge commit, which a rebase leaves out: a set recorded there, such as after the button "Update branch", is no base. Git's other answers, and a commit git does not know, are unknown. So a pull request's first recording is never the base of its second.

A fresh clone, such as a job's checkout with its whole history, does not know the commits of merged pull requests: the merge gives them other ids, the branch is deleted, and only `refs/pull/<n>/head` of the remote still has them. So `Record-Tests.ps1` and the CLI suite's workflow fetch these refs before the diff, and so does a run by hand:

```bash
git fetch --no-tags --quiet origin '+refs/pull/*/head:refs/output-diff/pull/*'
```

The refs stay in the clone, in a namespace of their own: below `refs/remotes` they would show in `git branch -r`, by which the script checks that a commit is pushed. A commit that a force push replaced is on no ref and stays unknown.

| Status | When | Note |
|---|---|---|
| `same` | The base has the same output | |
| `changed` | It differs in something that counts; `changes` is the number of changes | |
| `new` | The case has no recording, or none is a base, or the test links no case of the system | `the case has recordings, but none is a base for this run`, `the test links no case of <System>` |
| `unread` | The recordings, the base's or the head's output model cannot be read, the two cannot be compared, or the case system cannot be resolved | `the recordings of case <id> cannot be read: …` and the like |

Notes of a compared output are doubts about its answer: `the steps are paired by their numbers: no timeline of the base` (or of the head, or a timeline without steps), a timeline or an input model that cannot be read, and what follows about the base. A set of unknown ancestry is the base only when no set is known to be an ancestor, with the note `the base is not known to be on this branch's history`. When a known ancestor is the base and a newer set of unknown ancestry was passed over, the base may be older than it should be, and the note names that set: `the newer set case-489-20261220-1a2b3c4 was passed over: its commit is not known to be on this branch's history` (of several, their number and the newest). The note does not change the base or the status. A passed-over set may be of the other layout, which only its output model says; it is not downloaded for the note, so such a set is left out only when the run read it already.

`output-diff.json` (schema `42.ui-automation.output-diff.v1`) has the `head`, the number of outputs `leftOut` because their test did not pass, and per test its `test` (`<Class>.<Method>`), `variant`, `case`, `layout`, `status`, `changes`, `base` (the set's name, or the folder), `older` and `newer` (the two sets as a link of the recording player names them, such as `20261224-3e91e25`; `newer` is the name that the head's recording gets when it is published) and `note`.

`output-diff.md` (`OutputDiffMarkdown.Render`) begins with one line of counts, where an output is one test, variant, case and layout: `12 outputs compared: 10 same, 2 changed. 3 new (no base), 1 not compared, 2 left out (test did not pass).` The sentence `No test's output changed.` follows only when every output was compared and is the same, so not when a test failed; a run without any output says `There was no output to compare.` Then come, when there are any, the outputs that were not compared with the reason, the new outputs with a note (`New, with a note:`; the case has recordings but none is a base, or the test links no case), and the compared outputs with a note (`1 compared output has a note:`), also one that is the same; each list shows at most 20 outputs and 300 characters of a note. Then each changed test is a `<details>` block with its base and its changes. A change is headed by its step, the later steps that have it again or nearly, its observation and path, and what it is when its lines do not say it (`added`, `another kind`, `step moved, it was Step 3`), and has a `diff` block of its lines with up to 3 lines around them. After the changes one line has the number of differences that do not count (`Not counted: 2 in toasts, 1 only in another order.`), and one the observations with lines behind a cut; a change shows at most 40 lines, a test at most 20 changes, and the whole text keeps under 40,000 characters.

**The suites.** Each has the explicit test `OutputDiffUpdate` (`[Explicit]`, `[Unreported]`; the admin suite's in `Narration/`, the CLI suite's in `Coverage/`), which runs the report with the case system of the `recording` profile and git of the repository, and prints `The output of <n> test(s) of <head>: <a> same, <b> changed, <c> new, <d> not compared.`, then a line per test that changed or was not compared. Without the case system's key every test is `unread`.

```bash
OUTPUT_DIFF_ARTIFACTS=<run>/artifacts OUTPUT_DIFF_HEAD=<commit> OUTPUT_DIFF_OUTPUT=<run> dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/OutputDiffUpdate/*"
```

The admin suite's `Record-Tests.ps1` runs it after the publishing, with `OUTPUT_DIFF_SINCE` the merge base of `-Base` and `HEAD`, and adds the column **Output** to its table (`same`, `1 change`, `<n> changes`, `new`, `not compared`; `same (see note)` and the like for an output with a note), the notes below the table (`**Notes of the output**`, one line per note with its cases) and, when a test changed, `**Changes of the output**` with `output-diff.md`. The CLI suite's workflow runs it after the recordings with `record` and adds `### Changes of the output` with `output-diff.md` to the job summary, also when no test changed. A failure of the diff, or of the fetch before it, is a warning in both; it never changes the exit code.

## Attributes and filters

| Attribute | Where | Effect |
|---|---|---|
| `[assembly: UiAutomationSetup<T>]` | assembly | Names the setup (required for sign-in flows, reporters, validation, the target check) |
| `[assembly: ReportResults]` | assembly | Reports the tests that do not report themselves (plain tests, attribute skips) |
| `[assembly: ConfiguredRetry]` | assembly | Retries per `Execution:Retries`; replaces any `[Retry(n)]` |
| `[assembly: BrowserStackSessionLimit]` | assembly | Limits running tests to `BrowserStack:MaxParallelSessions` with the BrowserStack provider |
| `[Elementary]` | test, class | Category `Elementary`: the small, fast set that gates a pull request |
| `[Area("Annotations")]` | test, class | Category `Area-Annotations`; not sealed, so a project wraps an enum of its areas |
| `[Serial]` (`Order = n`) | test, class | Runs alone, after every parallel test, in `Order`; adds the category `Serial` |
| `[RequiresProvider(BrowserProviderKind.BrowserStack)]` | test, class | Skipped unless the run uses that provider |
| `[RequiresEngine(BrowserEngine.Chromium, …)]` | test, class | Skipped unless the browsers run one of the engines |
| `[TestCase(1234)]` (`System = "Testiny"`) | test, class | Links the test to a case of a test management system: an id a system reads, such as Testiny's `1234` or a case file's `"SCH-TYP-06"` (see [Test management](#test-management)); `System` restricts the link to one system; several per test, several tests per case. A variant's `$case` replaces them for that variant ([Variants from JSON models](#variants-from-json-models)) |

Select with TUnit's `--treenode-filter` (not `--filter`), one `[...]` per path segment:

```bash
dotnet run --project <test project> -- --treenode-filter "/**[Category=Elementary]"
dotnet run --project <test project> -- --treenode-filter "/**[Category=Area-Annotations]"
dotnet run --project <test project> -- --treenode-filter "/**[Category!=Serial]"      # leave the serial tests out
dotnet run --project <test project> -- --treenode-filter "/*/*/SignInTests/*"         # a class
dotnet run --project <test project> -- --treenode-filter "/*/*/SchemaRestoreTests/Schema_Restore"   # a method, with all its variants
```

Exit codes (Microsoft.Testing.Platform): `0` passed (also when every test was skipped), `2` a test failed, `5` an invalid command line, `8` no test matched the filter (`--ignore-exit-code 8` where that is fine).

### Serial

`[Serial]` puts a test into one parallel group with a keyed not-in-parallel constraint (`ui-automation-serial`): TUnit runs that group after every unconstrained test, one test at a time, sorted by `Order`. A keyed `[NotInParallel]` alone would run interleaved with the parallel tests. A serial test restores what it changes (`CleanUpAsync`) and never depends on another test's order; the `Serial` category also allows two invocations (`[Category!=Serial]`, then `[Category=Serial]`).

### Retries

`[assembly: ConfiguredRetry]` runs a failed test again up to `Execution:Retries` times, never for a skip, a `DataConflictException` (the runtime's signal that a test met data it did not expect, so idempotency bugs surface), a `SharedFixtureException` (the set-up of a [shared fixture](#shared-fixtures) the test reads failed, and the engine sets it up once per run) or a run whose session is not available (`UiAutomationUnavailableException`: the settings did not load, the start or the target check failed). Each attempt is a new instance with its own scope, user lease, data seed and artifact folder (`attempt-2/`, …); only the last attempt is reported, and the reports count it (`Attempt` in the report).

## Test management

A test management system holds the cases that the tests link with `[TestCase]` (or a variant's `$case`). The setup registers one provider per system in `IUiAutomationSetup.TestManagementProviders`. Each is an `ITestManagementProvider` (`System`, `NormalizeCaseId`) and offers what its system can, each capability through a contract of its own; the runtime takes each capability from every provider that has it. Reporting is turned on by `Reporting:Enabled`; the other capabilities are on while the provider's section `Reporting:<System>` exists.

| Capability | Contract | Used by | Testiny | Repository |
|---|---|---|---|---|
| Report a run | `ITestRunReporterProvider` | `Reporting:Enabled` and `Reporting:Systems` | A classic test run (see [Testiny](#testiny)) | With `Reporting:Repository:Runs`, the run's `results.jsonl` and `summary.md` in the store; without it nothing |
| The steps, title and link of a case | `ITestCaseStepSourceProvider` | Recording mode (the expected results); the tools of the case system | The case's steps table | The case file |
| Publish a recording | `ITestRecordingPublisherProvider` | `Recording:Publish` | Attachments of the case | The recording store, under `<case id>/` |
| Read the recordings of a case | `ITestRecordingSourceProvider` | The tools of the case system, e.g. a check that recordings are fresh | `blob/find` of `case-<id>-%`, then `blob/raw` | The sets of the case's folder in the store |
| Canonical case ids | `ITestManagementProvider.NormalizeCaseId`; the case system's `CanonicalCaseId` | The case system; the check of case files | The digits of `1234` or `TC-1234`; none for another id, such as `SCH-TYP-06` | An id that can name a set (`SCH-TYP-06`, `491`); none otherwise. In the case system, an alias is the id of its case (`491` is `SCH-TYP-06`) |

The default `NormalizeCaseId` trims the id and gives none for an empty one. A reporter and a publisher see only the links that apply to their system (a link without `System` applies to every system), and each leaves out an id that its system does not read (Testiny's reporter with a run warning). A recording source lists the sets of a case newest first, a set without its video too, as not `Complete`, and each set of a variant with its `Variant`.

### The case system

The tools around a suite read one system: the snapshot of the cases' steps, the narration checks, the check that recordings are fresh. That is the **case system**, `CaseSystem` of the runtime (namespace `…Runtime.Reporting`):

- `Reporting:CaseSystem` names it: any registered provider that reads cases or recordings, whose section need not exist.
- Unset, it is the one registered provider that reads cases (`ITestCaseStepSourceProvider`) and whose `Reporting:<System>` section exists.
- `CaseSystem.Resolve(settings, setup)` throws `UiAutomationSettingsException`, whose message names `Reporting:CaseSystem`, for two such providers without the setting, a name that no provider has, a provider that reads neither cases nor recordings, and none at all. `CaseSystem.Find` gives null for none, e.g. for a check that passes with a notice then.
- It gives `Provider`, `System`, `Section`, `ReadsCases`, `ReadsRecordings`, `ReadsLocalCases`, `NormalizeCaseId`, `CanonicalCaseId`, `CreateStepSource` and `CreateRecordingSource`, the sources made with the services a session gives its providers (the run's configuration and the store of `Recording:Store`).
- **Cases at hand.** A provider whose cases are files of the repository says so (`ITestCaseStepSourceProvider.ReadsLocalCases`, repository mode), and its step source is an `ILocalTestCaseStepSource`, whose `FindCaseId` gives the id of the case that has an id or an alias. Such a case system is `ReadsLocalCases`: the tools read its files without a snapshot and without a secret.
- **`CanonicalCaseId`** is the id by which the tools compare the cases of the tests: for a system whose cases are at hand, the id of the case that has the id or alias (`491` is `SCH-TYP-06`), else `NormalizeCaseId`. The narration checks, the case snapshot, the recording selection (`Cases` takes the case's id or an alias) and the freshness check use it.

A suite with Testiny and the repository side by side sets `Reporting:CaseSystem` to the one its tools read.

### Repository mode

`42.Testing.UI.Automation.Reporting.Repository` keeps the cases as markdown files of the repository, next to the tests' code. Its system is `Repository` (`RepositoryProvider.Instance`), next to Testiny or alone. One file per case, in folders that mirror the tests, `cases/<folder of Tests>/<class>/<id>.md`, named after the case's id:

```markdown
---
id: SCH-TYP-06
title: "`schema type restore --version` stores an earlier version; configurations that break it need `-f`"
priority: Medium
test: SchemaRestoreTests.Schema_Restore(type)
links:
  testiny: 491
role: Owner
modes: [P]
covers: [restore, arg0, --version, -f, --force]
---

## Preconditions

A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.

## Steps

1. `schema type restore unt --version 1`
   Expected: Refused with exit 2 and the non-complying key; no new version.
2. `schema type restore unt --version 1 -f`
   Expected: "Restored v1 of the schema for 'unt' as v3."
```

(The CLI suite's file, shortened: `docs/Platform/Cli.AutomationTests/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md`.)

- **The front matter** (YAML) needs `id` and `title`. `priority`, `test` (`<Class>.<Method>`, or `<Class>.<Method>(<variant>)` for a variant) and `links` are optional, and every other key is the suite's own (`RepositoryCase.Properties`), such as the CLI suite's `role`, `modes` and `covers`. YAML aliases (`*name`) are refused.
- **The steps.** `## Steps` holds one ordered list numbered from 1; an indented `Expected:` line is a step's expected result. `## Preconditions` is the case's `TestCaseDetails.Preconditions`, which the QA reviewer of recordings reads (masked as the steps are); any other text is a note for people.
- **Aliases.** `links` names the case's ids in other systems (`testiny: 491`). A link resolves by the case's id or by an alias, so `[TestCase(491)]` finds `SCH-TYP-06`; the publications, run summaries, timelines and reviews of recordings name the case by its own id (the timeline with the system `Repository`), and the tools of a case system `Repository` compare the cases by it (`CanonicalCaseId`).
- **A file that does not parse** is a warning that names it and its line; its case has no steps.

`Reporting:Repository` turns it on; no key is a secret:

| Key | Default | Meaning |
|---|---|---|
| `CasesPath` | `cases` | The folder of the case files, relative to the test assembly's directory (or absolute); read once per session |
| `CaseUrlTemplate` | `null` | The browser link of a case, in the timeline of its recordings and the run summary, with `{CaseId}` and `{Path}` (the file's path below the cases folder), e.g. `https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/{Path}`; empty for none |
| `Runs` | `false` | A run reported to `Repository` writes `runs/<yyyyMMdd-HHmmss>-<commit7>/results.jsonl` and `summary.md` into the store at its end (its table links the sets of the run's commit of every variant, else the newest set of each variant, as `2026-12-21 3a6b6db (type)`); without it the reporter writes nothing |

The publisher, the recording source and the run summaries need `Recording:Store`; without it they refuse with a message that names it.

**The check of the case files.** A suite checks its files in a plain test: `RepositoryCases.Validate(path, tests, setup.TestManagementProviders)` returns the problems, empty when the files are right, with each test as a `RepositoryTest` (`RepositoryTest.Of(type, method, testsNamespace)`). Its rules:

- every file parses, and its id is its file name;
- the ids are unique, and so are the aliases of each system; no alias is the id of another case;
- no id is one that another registered system reads as its own, and an alias of a registered system is one of that system's ids;
- the file names its test, the test exists, the file is in the folder of the test's class, and the test links the case by its id or an alias;
- every test that links a case meant for the repository (an id no other system reads, such as `"SCH-TYP-06"`) has its file.

### The recording store

`Recording:Store` keeps recordings apart from a test management system (the keys are in [`Recording`](#recording)). The runtime makes the store of the settings (`AutomationSession.RecordingStore`) and hands it to the providers through their services, as `IRecordingStore`, under `Recording:Store:Prefix`.

- **Kinds.** `Folder` is built in (`Recording:Store:Folder:Path`). `AzureBlob` comes from `42.Testing.UI.Automation.Storage.AzureBlob`: register `AzureBlobRecordingStoreProvider.Instance` in `IUiAutomationSetup.RecordingStoreProviders`, and set `ContainerUrl`, or `ConnectionString` with `Container`. Another kind is an `IRecordingStoreProvider` (`Kind`, `Create(services, section)`) that reads `Recording:Store:<Kind>`.
- **The layout.** The set of a case is `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>.<suffix>`, and the set of a variant `<prefix>/<case id>/case-<id>-<yyyyMMdd>-<commit7>-<variant>.<suffix>`, written by `RecordingStoreSets.WriteAsync` (the video last; a set whose video is there is not written again, one without its video is completed) and listed by `RecordingStoreSets.ListAsync`.
- **No overwrite.** `PutAsync` never replaces a file: one that exists is a `RecordingStoreConflictException`. The folder store creates each file new; the Azure Blob store puts each blob with `If-None-Match: *`. `OpenAsync` of a missing file throws `FileNotFoundException`.
- **No deletes.** The contract has none; retention is the store's business, such as a lifecycle rule of the container.
- **Watching.** The recording player's helper reads a store (`--store folder:<path>`, `--store blob:<container URL>`, `--prefix`; see "Watching").

### The reporter contract

A reporter (`ITestRunReporter`, one instance per run) is created by its `ITestRunReporterProvider` (`System`, `Create(services, section, run)`, which validates its `Reporting:<System>` section and throws with the setting at fault). The dispatcher calls it from a background consumer, never from a test: `StartAsync(run, plannedTests)` once, `ReportAsync(batch)` with batches, `CompleteAsync(summary)` once, then `DisposeAsync`; `RunUrl` once known. Every exception is caught, logged as a run warning and never reaches a test; a `TransientReporterException` (throttling, `5xx`, a timeout; `RetryAfter` optional) is retried with back-off, and so are an `HttpRequestException` with `429`/`5xx`/no status, a `TimeoutException`, an unrequested cancellation and an `IOException`. `TestIdentity.Cases` holds only the links that apply to the reporter's `System` (a link without `System` applies to every reporter).

The records: `TestRunDescriptor` (run id, name, description, start, properties: profile, target, provider, engine, channel, browser version, OS, device, headless, seed, branch, sha, build number and URL, machine, test engine, Playwright version), `TestIdentity` (id, display name, class, method, assembly, categories, case links, and the `Variant` of a test of JSON models), `TestResultReport` (outcome `Passed`/`Failed`/`Skipped`/`Blocked`/`Timeout`/`Cancelled`, start, duration, attempt, `TestFailure` with message, exception type, stack trace and source line, output, `TestArtifact`s, properties such as the user's fingerprint and the remote session), `TestRunSummary` (totals, warnings).

### The dispatcher and `results.jsonl`

- One channel and consumer per reporter; results in batches (`BatchSize`, `FlushIntervalSeconds`); a reporter whose start failed gets nothing more, and the run's other reporters go on.
- Every report is also appended to `<run directory>/results.jsonl`: the first line is the run with the planned tests (the reported ones; [the plan of the run](#the-plan-of-a-run) lists every selected test), each further line a result. A cut last line is skipped with a warning.
- The end drains the queues within `CompleteTimeoutSeconds`; what was not sent is a warning that names the replay command. A start that fails before the reporters started creates no run anywhere.
- **Replay**: `--test-parameter Reporting:ReplayFile=<path of results.jsonl>` (relative to the test assembly's directory, like `ArtifactsPath`) with reporting on sends the file through the reporters as a new run instead of running tests (every UI test is skipped with the reason; the run must select at least one test, because TUnit runs no session hook for zero tests). Artifact paths in the file are absolute, so a replay on another machine lists them as gone.

### The plan of a run

`plan.json`, in the run directory next to `results.jsonl` (`<ArtifactsPath>/<RunId>/plan.json`), is what a run is going to execute: every selected test with its cases, categories and constraints, written once before the first test, with or without a target. It holds what the commit, the settings and the command line decide, and no results, no run id and no time, so two runs of one commit with the same settings and the same filter give the same plan: the same file without a target or with a fixed `Execution:Seed`, and else two files that differ only in the seed a run with a target drew, which the comparison leaves out. The records are in `Runtime` (namespace `…Runtime.Planning`): `RunPlan`, `PlannedTest`, `PlanSeed`, `PlanConstraints` (with `PlanExclusion`, `PlanGroup` and `PlanLimiter`) and `PlanChange`; `RunPlanFile` writes and reads the file, and `PlanCases` finds the case ids. The TUnit adapter builds the plan from TUnit's selected tests in `[Before(TestSession)]` (`RunPlanFactory`, internal); the guide's [chapter 11](guide/11-the-plan-of-a-run.md) shows the file and the code.

- **The file.** The schema is `42.ui-automation.plan.v1`. The names are in camel case, the text is indented, UTF-8 without a byte order mark, and every line ends with LF, the last one too. A member that is `null` is left out; `categories`, `cases` and `reported` are always there. `RunPlanFile.Write` writes `plan.json.tmp` and moves it over `plan.json`, so a reader never sees half a plan. `RunPlanFile.Read` refuses a file that is not JSON, another schema or none, and a missing member, and ignores an unknown one, so a new member keeps the schema's version.
- **Canonical.** `RunPlan.Create` sorts the tests by id, and the categories, systems, case ids, keys, constraints, dependencies and fixtures of each test ordinally (an id once in its list). The writer, the reader and the comparison all go through it, so a plan edited by hand compares as one the writer wrote. It refuses two tests with one id, a `null` in a list, and a parallel group or a limiter without a name.

| Member | Meaning |
|---|---|
| `schema` | `42.ui-automation.plan.v1` |
| `suite` | The assembly of the suite's setup, or the entry assembly without one |
| `filter` | TUnit's filter as given (`--treenode-filter`); left out without one |
| `seed` | `value` and `fixed`: `fixed` is `true` when `Execution:Seed` set it. A run with a session writes the seed it drew; a run without one has only a fixed seed |
| `tests` | Every selected test, sorted by id |
| `tests[].id` | `TestIdentity.Id`, the id of its results ([A variant's identity and cases](#a-variants-identity-and-cases)) |
| `tests[].categories` | TUnit's categories, a variant's `$labels` among them |
| `tests[].cases` | The case ids by system (see below); `{}` for a test without a case |
| `tests[].reported` | `false` for a test of an `[Unreported]` class, which runs but is not in `results.jsonl` |
| `tests[].variant` | The `$name` of the test's variant of JSON models |
| `tests[].skip` | The reason of a skip that an attribute decided from the settings: `[RequiresEngine]`, `[RequiresProvider]`, a suite's own skip attribute such as the admin suite's `[MockOnly]`, or a `$skip`. Through the redactor of the settings, the pool users' e-mail addresses included, because CI uploads the artifacts. Never the reason of a run without a target, which says nothing about the test, and never a skip decided later (`GetSkipReason`, `Recording:Tests`, `Skip.Test`), which the results have |
| `tests[].constraints` | The parallel constraints TUnit was told, all of them: `notInParallel` (`keys`, `order`), `parallelGroups` (`name`, `order`), `limiter` (`name`, `limit`, such as the BrowserStack session limit) and `dependsOn` (the ids of the tests it waits for; a test outside the run keeps TUnit's id). `[Serial]` gives a group and a key, both `ui-automation-serial`. Left out without any |
| `tests[].model` | The `ModelHash` of the test's variant (`sha256:<hex>`), the hash its `input.json` declares; left out for a test without JSON models. A change of the model's data changes it, so a comparison of two plans shows a test whose data changed |
| `tests[].fixtures` | The keys of the [shared fixtures](#shared-fixtures) the test's class reads (`SharedFixtureRules.KeysOf`), read from the attributes, so also for a test that an attribute skips. A member of its own, not a constraint, because a fixture does not limit what runs in parallel. Left out without any |

**The case ids by system** (`PlanCases`). A test links a case by one id, and each system has its own form of it. For each link, in this order:

1. Every registered provider that the link applies to gives its form. A provider whose cases are not at hand, such as Testiny, gives `NormalizeCaseId`. A provider whose cases are files at hand (`ReadsLocalCases`, repository mode) gives `FindCaseId` of its step source, `491` gives `SCH-TYP-06`, and only while its section `Reporting:<System>` exists, because without it nobody knows the case files.
2. A link that no provider took goes to the first provider it applies to whose `NormalizeCaseId` takes it, so `SCH-TYP-06` is an id of `Repository` without the section too.
3. A link that is still left keeps its id as written, under its own `System`, or under `Unknown`, so a misspelled id shows.

No external system is asked, so a plan works offline and depends only on the commit and the settings. A step source that throws is one warning, `The plan has no ids of <System>: <message>`, and its provider then counts as one without its section.

**When it is written.**

| Run | Plan |
|---|---|
| With a target | Written by `AutomationSession.StartAsync` right after it creates the run directory, before the browser provider and the target check; `results.jsonl` follows after the target check |
| With a target, and the start fails | Written, also when the start fails before the first line of `results.jsonl`. A start that fails before the run directory, at the sign-in flow or the user pool, leaves the plan to the adapter, with only a fixed seed |
| Without a target | Written by the adapter into `<ArtifactsPath>/<RunId>/`, alone |
| Every selected test skipped by an attribute, or failed at discovery | Written after the last test by `[After(TestSession)]`, because TUnit runs no `[Before(TestSession)]` |
| Two tests with one id | None, and the warning `The plan of the run was not written: Two tests of the run have the id '<id>', so a plan cannot tell them apart.` The tests run |
| Settings that do not load | None: the artifacts path is not known. Every test fails with the message of the settings |
| A replay (`Reporting:ReplayFile`) | None: no test runs |
| `--list-tests`, or a filter that matches nothing | None: TUnit runs no session hook |

The log has the line `ui-automation: Plan of the run: <path>`, and the file is attached to TUnit's session. No problem of the plan stops a run: each is a warning, and a plan that cannot be built or written is `The plan of the run was not written: <message>`. A test whose data source failed at discovery has no category, so a category filter leaves it out: the run warns with `The data source of <Class>.<Method> failed at discovery, and the filter left its test out of the run: <message>`.

**Comparing two plans.** `RunPlan.Compare(before, after)` gives one `PlanChange` per difference, each one line of text:

| Change | Text |
|---|---|
| A test only in `after` | `+ <id>` |
| A test only in `before` | `- <id>` |
| A part of a test that differs | `~ <id>: <part> <before> -> <after>`, e.g. `~ <id>: cases Testiny 491 -> 492` |
| A part of the run that differs | `~ run: <part> <before> -> <after>`, e.g. `~ run: filter /**[Category=Elementary] -> none` |

- **The order.** The run first (`suite`, `filter`, `seed`), then the tests by id, each with one line per part in this order: `variant`, `skip`, `model`, `categories`, `cases <System>` (one part per system), `reported`, `notInParallel`, `parallelGroups`, `limiter`, `dependsOn`, `fixtures` (e.g. `~ <id>: fixtures none -> annotation-queries`).
- **The text.** An empty value is `none`, and a line break in a value is a space. Lists are joined by `, `. A `notInParallel` is `registration-user (order 2)`, its keys joined by ` + ` and the constraints by `; `, `alone` without keys; a group is `ui-automation-serial (order 0)`, a limiter `<name> (limit 5)`.
- **The seed.** Only a fixed seed counts; a random one is `none`, so two runs with random seeds do not differ.
- **A renamed test** is a `-` and a `+`: the id is the only link between two plans.

With `Execution:ComparePlan` the run reads the `plan.json` of another run after it wrote its own, and logs `The plan is the same as <path>.` or `The plan differs from <path>, <n> change(s):` with one line per change. A file that is missing or not a plan is the warning `The plan was not compared with <path>: <message>`, such as `The plan <path> does not exist.`, `<path> is not a plan of a run: <the serializer's message>` for a file that is not JSON (a `results.jsonl` too), or `<path> has the schema '<schema>', and this version reads '42.ui-automation.plan.v1'.` for a JSON file with another schema or none. The comparison changes nothing else, because a pull request often changes the plan on purpose, and it needs no target. Run both sides with `dotnet run`, one suite at a time (under `dotnet test --solution` the variable reaches every suite, and `~ run: suite …` says why every test differs), and with the same filter and profile: a profile changes skips, limiters and the ids of `Repository`.

### Testiny

`42.Testing.UI.Automation.Reporting.Testiny` reports a run as a classic Testiny **test run** whose test cases are the `[TestCase]` ids (`"1234"`, or `"TC-1234"` whose digits are taken):

- **Start**: the run (title `Reporting:RunName`, the description under Testiny's `<!--markdown-->` header), added to `TestPlanId`; with `Reporting:UnmappedTests` `Warn` or `Fail` the ids are checked once (`POST /testcase/find`; unknown ids are warnings and left out); every linked case planned as `NOTRUN`, 200 per request.
- **Results**: each linked case gets the worst result over the tests that link it (`FAILED` > `BLOCKED` > `SKIPPED` > `PASSED`; a retried test counts its last attempt); per `Attachments` the artifacts but the trace (see `AttachTraces`) are uploaded to each linked case (`MaxAttachmentBytes`; an upload that fails transiently twice is listed in the comment instead); per `Comments` one markdown comment per test and linked case: test, outcome, **duration** (Testiny has no duration field), attempt, browser, OS, seed, remote session, run, build, artifacts, exception and stack trace.
- **Complete**: the totals, the cases by status and the run's warnings go into the description, then the run is closed. A run whose reporting stopped early is still closed, with why in its description.
- Every step remembers what Testiny accepted, so a retried call repeats only what is missing. A failure after which Testiny may have done the work anyway (a timeout, a network failure once connected, a `5xx` other than `503`) is never blindly sent again: the retried start (or the reporter's disposal) first looks the run up (`POST /testrun/find` by project and title, the one whose description names the run id) and creates one only when there is none, and an upload or a comment is given up as a warning; `429`, `408` and `503` are sent again. Testiny refusing one case, upload, comment, the plan or the id check is a warning and the rest goes on. Rate limits (per account: writes 270 / 6 min, bulk writes 960 / 12 min, uploads 3200 / 30 min) are met by batching and back-off; a long throttle can outlast `MaxAttempts`, and the batch can then be replayed.
- With an `IHttpClientFactory` in the setup's `Services` the provider uses its client named `Testiny`; otherwise it creates its own.

`TestinyReporterProvider` has every capability of the table above, all from `Reporting:Testiny`:

- **Case ids.** `NormalizeCaseId` gives the digits of `1234` or `TC-1234` (`TestinyCaseIds`), and none for another id, so a reference of a case file is never taken for a Testiny case.
- **The steps** (`TestinyStepSource`): `POST /testcase/find` with the case's values, its title and its link (`CaseUrlTemplate`). `GetCaseMarkdownAsync` reads a case with its precondition and steps as markdown, e.g. to move it into a case file.
- **The recordings** (`TestinyRecordingSource`): the attachments of a case cannot be listed by the case, so its sets are found by their names, `POST /blob/find` of `case-<id>-%` (newest first, at most 500 blobs, `TestinyRecordingSource.DefaultLimit`, the page that the player's helper asks for too, because a case with variants has more sets), and a file is read with `GET /blob/raw/{id}/{blobId}`.

### Add a test management provider

1. A library `42.Testing.UI.Automation.Reporting.<System>` that references the Abstractions only.
2. An options class bound from `Reporting:<System>` with a `Validate` that names the wrong key; secrets only through user secrets or `UITESTS_Reporting__<System>__<Key>`.
3. One provider class with `System = "<System>"` that implements `ITestManagementProvider` and the capabilities its system has: `ITestRunReporterProvider`, `ITestCaseStepSourceProvider`, `ITestRecordingPublisherProvider`, `ITestRecordingSourceProvider`. Each `Create…` binds and validates the section and throws with the setting at fault. Override `NormalizeCaseId` when the system's ids have a canonical form, and give none for an id the system does not read.
4. `ITestRunReporter`: create the external run in `StartAsync` (set `RunUrl`), map each batch in `ReportAsync`, aggregate per case yourself when several tests share one, finish in `CompleteAsync`, and close a run you created but never completed in `DisposeAsync`. Throw `TransientReporterException` (with `RetryAfter` when the system sends one) for what may go away; anything else becomes a warning. Make a retried call idempotent: remember what the system accepted.
5. A publisher and a recording source name the sets with `RecordingSetName` and `RecordingSetFiles`, the video last; a system without storage of its own writes into the `IRecordingStore` of its services with `RecordingStoreSets`, as the repository does.
6. The consumer registers it in `IUiAutomationSetup.TestManagementProviders`; `Reporting:Enabled` and `Reporting:Systems` select it as a reporter, its section turns the other capabilities on, `Reporting:CaseSystem` may name it, and `[TestCase("…", System = "<System>")]` restricts a link to it.

Test it against a fake `HttpMessageHandler`, as `UI.Automation.Reporting.Testiny/test` does, never against the live system. A new recording store is an `IRecordingStoreProvider` of a library `42.Testing.UI.Automation.Storage.<Kind>`, registered in `IUiAutomationSetup.RecordingStoreProviders`; its `PutAsync` never overwrites a file.

## Adopt the framework in another project

1. **The project**: a TUnit executable that references `UI.Automation.Runtime.TUnit` and a test management provider (`UI.Automation.Reporting.Testiny`, `UI.Automation.Reporting.Repository`, or both), plus `TUnit` (engine and entry point) and, for data, `Bogus`:

   ```xml
   <PropertyGroup>
     <OutputType>Exe</OutputType>
     <IsPackable>false</IsPackable>
     <IsTestProject>true</IsTestProject>
     <UserSecretsId>…a new guid…</UserSecretsId>
   </PropertyGroup>
   <ItemGroup>
     <PackageReference Include="TUnit" />
     <PackageReference Include="Bogus" />
   </ItemGroup>
   <ItemGroup>
     <ProjectReference Include="…\Libraries\Testing\UI.Automation.Runtime.TUnit\src\UI.Automation.Runtime.TUnit.csproj" />
     <ProjectReference Include="…\Libraries\Testing\UI.Automation.Reporting.Testiny\src\UI.Automation.Reporting.Testiny.csproj" />
     <ProjectReference Include="…\Libraries\Testing\UI.Automation.Review.Anthropic\src\UI.Automation.Review.Anthropic.csproj" />   <!-- optional: the QA review of recordings -->
   </ItemGroup>
   <ItemGroup>
     <None Update="testsettings*.json" CopyToOutputDirectory="PreserveNewest" />
   </ItemGroup>
   ```

   No `Microsoft.NET.Test.Sdk`, `xunit` or `coverlet`. Git-ignore `testsettings.local.json` and `TestResults/`. In this repository, add it to `42.mono.slnx`: `dotnet test --solution 42.mono.slnx` runs it with the xUnit projects, all of them on Microsoft.Testing.Platform (`global.json`).
2. **The setup and the assembly attributes** (one file, no session class: the library's hooks run):

   ```csharp
   [assembly: UiAutomationSetup<ShopAutomationSetup>]
   [assembly: ReportResults]
   [assembly: ConfiguredRetry]
   [assembly: BrowserStackSessionLimit]

   public sealed class ShopAutomationSetup : IUiAutomationSetup
   {
       public string ReadmeHint => "src/Shop/UI.AutomationTests/README.md";
       public IReadOnlyList<ISignInFlow> SignInFlows { get; } = [new ShopSignIn()];
       public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [TestinyReporterProvider.Instance];
       public IReadOnlyList<IRecordingReviewerProvider> RecordingReviewerProviders { get; } = [new AnthropicRecordingReviewerProvider()];   // optional: the QA review of recordings

       public void Validate(UiAutomationSettings settings, ICollection<string> errors)
       {
           if (string.IsNullOrWhiteSpace(settings.Bind<ShopTarget>("Target").Store))
           {
               errors.Add("Target:Store is required.");
           }
       }

       // Optional: once per run, before the first test.
       public async Task CheckTargetAsync(TargetCheckContext context, CancellationToken cancellationToken)
       {
           var store = context.Settings.Bind<ShopTarget>("Target").Store;
           await context.Page.GotoAsync($"stores/{store}");
           if (await context.Page.GetByRole(AriaRole.Heading, new() { Name = store }).CountAsync() == 0)
           {
               throw new TargetCheckException($"Target:Store '{store}' was not found for {context.User}.");
           }
       }
   }
   ```
3. **The sign-in**: an `ISignInFlow` that drives the application's real sign-in page (no bypass in the application), or none with `Target:SignIn` `None`.
4. **The target extension**: `public sealed class ShopTarget : TargetSettings { public string Store { get; set; } = ""; }`, read with `Settings.Bind<ShopTarget>("Target")`, its defaults in `testsettings.json`.
5. **The tests**: a base class over `UiTest` with the project's page objects (over `AutomationTest` for tests without a browser); tests with `[Test]`, `[Elementary]`, `[Area(…)]`, `[TestCase(…)]`; data from `Data` (or a project generator on top of it), nothing shared between tests.
6. **Run** it with `dotnet test --project <path> <options>` or `dotnet run --project <path>` (options after `--`): `testsettings.json` without a `Target:BaseUrl` skips every test; a `testsettings.local.json`, user secrets (`dotnet user-secrets set "Users:Pool:0:Password" "…"`) and `UITESTS_*` variables configure a real run.

## Running

```bash
dotnet run --project <test project>                                                   # every test
dotnet run --project <test project> -- --treenode-filter "/**[Category=Elementary]"   # a category
UITESTS_PROFILE=mobile,webkit dotnet run --project <test project>                     # profiles, in order
dotnet run --project <test project> -- --test-parameter Browser:Headless=false --test-parameter Browser:SlowMoMs=200 --maximum-parallel-tests 1
dotnet run --project <test project> -- --report-trx --results-directory <dir>         # TRX besides TUnit's HTML report
dotnet run --project <test project> -- --list-tests
UITESTS_Execution__ComparePlan="<plan.json of another run>" dotnet run --project <test project>   # how this run's plan differs
UITESTS_Output__AriaSnapshots=true dotnet run --project <test project>                # the page's snapshot in output.json at the end of each step
dotnet test --project <test project> --treenode-filter "/**[Category=Elementary]"     # dotnet test on Microsoft.Testing.Platform: no --
```

- In GitHub Actions TUnit writes its summary into the job's step summary (`GITHUB_STEP_SUMMARY`); the run URLs are on the terminal as `ui-automation: <System> run: <url>`.
- IDE: Visual Studio "Use testing platform server mode", Rider "Enable Testing Platform support", VS Code C# Dev Kit "Use Testing Platform Protocol".
- `dotnet test` runs it only on Microsoft.Testing.Platform (`"test": { "runner": "Microsoft.Testing.Platform" }` in `global.json`, as in this repository); the VSTest mode of the .NET 10 SDK refuses it ("Testing with VSTest target is no longer supported"). With a solution, TUnit's options reach every test project, so give them with `--project`. The `ui-automation:` lines of a passing run do not show under `dotnet test` (see "How a run works"); use `dotnet run` to watch a run.

## Limits

- A run in which every selected test is skipped by an attribute starts no session (TUnit runs `Before(TestSession)` only for a test that executes), so no `results.jsonl` is written; `[After(TestSession)]` writes its `plan.json`.
- No `plan.json` for a replay, for settings that do not load, for `--list-tests`, for a filter that matches nothing (TUnit runs no session hook), and for two tests with one id (a warning). The warnings of the plan, and the lines of `Execution:ComparePlan`, are `ui-automation:` lines, which `dotnet test` does not show for a run that passes: compare under `dotnet run`.
- These still share one recording set per case, day and commit, because they have no variant: the rows of `[Arguments]`, a `[Repeat]`, two tests that link one case, and one test on two layouts. The first set with its video wins, and the next is `alreadyPublished`.
- Tests that do not derive from `AutomationTest` (or `UiTest`) are not skipped in skip mode; check `UiAutomationSession.LoadedSettings` yourself where that matters.
- Whether the browser provider starts with the session is decided by the test classes (`UiTest` or not), not by an `AutomationTest` that overrides `UsesBrowser`: such a test starts the provider at its first lease.
- The target check leases one user: a missing membership of another pool user shows in that user's tests.
- A shared fixture is set up when the first test that reads it is about to run, also when every test that reads it is then skipped in `[Before(Test)]`; today only a recording run whose `Recording:Tests` names other tests skips them there. A run of one of its tests sets all of it up.
- The limit of a shared fixture's set-up (`SetUpLimit`) is cooperative: a set-up that does not pass its token on runs on.
- A secret produced at run time is masked only once the test registers it (`Scope.AddSecret`), and only in what the scope writes and reports, in the failure that TUnit shows and in the text that the screenshot at the end shows ([Secrets in a failure](#secrets-in-a-failure)); a file the test lists with `Artifacts.Add` is kept as written, and so are the traces and the videos.
- TUnit's own console output and reports show what a test writes to the console, the exception of a `[Before(Test)]` or `[After(Test)]` hook that a derived class adds, the arguments and the display name of a test, and the reason of `OverrideResult`, as they are.
- A tree node filter selects all the variants of a method: the variant's name is no segment of the path. A label of `$labels` selects some (`/**[Category=<label>]`).
- TUnit's `[DisplayName]` does not go with JSON models: on the method, its class or the assembly, it fails the method's variants.
- `Recording:Tests` names a test `<Class>.<Method>`, so an entry of `recording-selection.json` without a `variant` selects every variant of the method.
- Testiny's automation API (`Mode` `Automation`) and real mobile devices on BrowserStack are not implemented.
- A recording store has no deletes: every set it got stays until its own retention removes it.
- With two systems that read cases, the steps of a case that both know come from the first in `TestManagementProviders`; the other's steps are not compared.
- A published set is never extended, so a set from before the input and output models has neither file, and its test's output is `new` until a newer set is published.
- The output models show what the product answers in an order of its own: two requests answered in either order, or a list without a sort, give a change between two runs of one commit. The admin suite's measurement saw it once in six comparisons of two runs with snapshots, for a grid without a sort.
- `<time>` and `<guid>` cover ISO 8601 times with a `T` and GUIDs; other times, dates and ids need a pattern of `Output:Normalize`.
- A call of `Scope.CreateHttpClient` returns only once its answer is read: a JSON or text body that does not end, and the event stream of an MCP call that stays open after its answer (MCP lets a server keep it open) or in which the server asks the client something (sampling, elicitation), hold the call until its token or `HttpClient.Timeout` (100 s by default) ends it, also with `HttpCompletionOption.ResponseHeadersRead`. A body over the 2 GiB of a buffer fails the call. The GET stream of an MCP client does not end: send it with `ResponseHeadersRead`, and its events are not read.
- No journey calls the Platform's MCP server: it takes only a token of its own OAuth sign-in, which the pool's sign-in does not give. The kind `mcp` is tested against fakes only.
