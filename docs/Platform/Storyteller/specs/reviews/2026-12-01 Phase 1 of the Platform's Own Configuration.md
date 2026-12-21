# Phase 1 of the Platform's Own Configuration

Linear: [424-368](https://linear.app/424fun/issue/424-368/use-its-own-configuration).

## Overview

This review covers phase 1 of [the spec](../2026-12-01%20The%20Platform%20Uses%20Its%20Own%20Configuration.md), sections 1-7: the Storyteller API reads its own configuration from the platform, from itself, through the .NET provider `42.Platform.Storyteller.Configuration`, as a customer's application does. The provider got what the API needed and every application can use: a deferred startup, sections that limit the top-level members it takes, and a public hook for its variables. The API takes one section, `Exhibition`, which follows the platform live, and the Aspire host wires the API to itself with the Storyteller integration. Before the code, three reviewers (the engine, security, the runtime) checked the spec against the code; their findings shaped it before it was committed (the first read at the host's `StartedAsync` instead of at `Load()`, the sections applied in the engine's one wrapper so that a secret rotation cannot bypass them, the public variable hook, an explicit switch instead of `STORYTELLER_KEY`). After the code, four reviewers (the engine, the API and security, the tests, the docs) and a skeptic per lens reviewed the branch; section 8 lists what they found and what changed. An end-to-end run of the real Functions host showed the API reading itself (section 9).

## What Was Done

### 1. Deferred startup of the provider

- **`StorytellerStartup`** (`Configuration/src/StorytellerStartup.cs`): `Blocking` (0, today's behaviour) and `Deferred`. `StorytellerConfigurationOptions.Startup` is `StorytellerStartup?`, set in code only; `SettingsReader` refuses an undefined value as it refuses an undefined `Placement`, and gives the document service (`ReadForDocuments`, also Hosting) always `Blocking`.
- **The startup** (`RunStartupAsync`): the deferred branch calls the new `StartDeferredAsync`, which reads no document. With a cache directory it uses the cache entry when it applies (`TryUseCacheEntryAsync`), and starts empty otherwise, also when the entry runs out of `ReadTimeout` (logged as a warning). No failure is recorded. The engine logs at Information "Started the configuration {Key} without waiting for the platform, from {Origin}; its first read runs when the host has started."
- **The first read**: `StorytellerLoggingHandover.StartedAsync` calls the new internal `StorytellerConfigurationEngine.StartFirstRead()`, which starts `TryRefreshAsync()` without waiting for it when `IsAwaitingFirstRead` holds (`Startup` is `Deferred`, `_lastError` is `null` and the origin of the snapshot is not `Platform`, under the engine's lock). `StartedAsync` runs after `Host.StartAsync` has validated the options of `ValidateOnStart` and after the other hosted services have started, which a test now pins with a probe hosted service.
- **Deviation: no poll before the first read.** The spec kept "the timer is armed as after any startup". The branch review found that this lets a poll read the platform between `Build()` and the start of the host when that time outlasts `RefreshInterval` (migrations, a wait for a dependency, or a short interval), before any `IOptionsMonitor` exists to roll back a document that does not bind, so `ValidateOnStart` would then stop the start: the problem the spec set out to avoid. A deferred startup therefore arms no timer; the first refresh run arms it in its `finally`, as every run does. Without `AddStorytellerConfiguration()` a deferred source reads only when the application calls `TryRefreshAsync`. A restart of the engine (the last root disposed, then a new `Build()`) arms the timer as before.
- **Logging**:
  - `UseLoggerFactory` logs the Information line above instead of the degraded warning while the first read has not finished, and replays the warnings of the confirmed snapshot (`_confirmed`) instead of the swapped one.
  - `Confirm` logs "Loaded the configuration {Key}, version {Version}, from the platform." when the origin turns to `Platform` and the data stayed the same (an empty document, or sections that hold what the other sources held), which applied nothing and so logged nothing before.
  - A failed run while the origin is `Empty` says "nothing from the platform is applied yet" instead of "the configuration {Key} stays applied".

### 2. Sections of the document

- **`StorytellerConfigurationOptions.Sections`** (`IReadOnlyCollection<string>?`), code only. `SettingsReader.ReadSections` refuses an empty list and a `null`, blank or padded name or one with `:`, and keeps a frozen copy (`ToFrozenSet(StringComparer.OrdinalIgnoreCase)`) in `StorytellerSettings.Sections`; the document service gets `null`.
- **`Engine/DocumentSections.cs`** (new): `Select` returns the content itself without sections, for content that is not an object, or when nothing is left out, and otherwise a new `JObject` of the matching top-level properties (a parented property is cloned, so the server's document, which the cache keeps, never changes). `LeftOut` gives the count and up to 20 JSON paths (`JsonPaths.Property`, escaped) of the members left out.
- **`ContentApplication.ApplyAsync`** takes `IReadOnlySet<string>? sections` and selects before it flattens and resolves; the engine's one wrapper `ApplyContentAsync` passes `_settings.Sections`, so the startup, a cache entry, a `200`, a switch and the `304` of a secret rotation all apply them. The document service passes `null`. `ContentApplication.ToToken` is the conversion of a document's content both share.
- **Warnings**: `WarnUnboundBindings` gets the selected content (`SelectContent`), so it names no path of a member left out.
- **`ReportLeftOut`** logs at Information "The configuration {Key} has {Count} top-level members outside the sections of the source, which are left out: {Members}." at a startup, in `Confirm` when the document is a new one (outside the data check, so also when the data stayed the same), and in the replay of `UseLoggerFactory`. A `304`, a secret rotation and a rollback keep the document and log nothing.

### 3. A public variable hook

`StorytellerConfigurationOptions.GetEnvironmentVariable` is public: the source of every `STORYTELLER_*` variable, the credential's included. The API uses it to hide two variables; tests use it as before.

### 4. The API reads its own configuration

- **`Api.Functions/src/OwnConfiguration/OwnConfigurationEntryPoint.cs`** (namespace `_42.Platform.Storyteller.Api.OwnConfiguration`, as the runtime reviewer suggested, instead of a third `Configuring`):
  - `EnabledVariable = "OwnConfiguration__Enabled"`, read by `IsEnabled`: `true` or `false` (trimmed, any case), unset is off, anything else throws.
  - `Sections = [ExhibitionOptions.SectionName]`, with the rule for adding a section and the sections that never qualify.
  - `AddOwnConfiguration(this IConfigurationBuilder, IHostEnvironment, Func<string, string?>? getVariable = null)` adds `AddStoryteller` with `Startup = Deferred`, `Sections`, `Mode = Resolved` and `GetEnvironmentVariable = Visible(variables)`, which hides `STORYTELLER_CACHE_DIR` and `STORYTELLER_OPTIONAL`.
  - `RequiresCredential` is `false` in a `DEV_AUTH` build and `true` otherwise, a property rather than an `#if` in the method, so the tests of both builds can check it; `RequireCredential` throws when `StorytellerCredentialVariables.Read` finds no credential.
  - **Deviation: Development only.** The branch review showed that the one section breaks the rule of its own comment: a writer of the chain can name any project whose only Owner they know, and the joined users stay `Readers`. The spec accepted that for phase 1 "which runs locally"; the code now enforces it: `OwnConfiguration__Enabled=true` outside the environment `Development` stops the start, with a message that names the environment. Phase 2 lifts it together with pinning the owner and the organization.
- **`Program.cs`**: `configuration.AddOwnConfiguration(context.HostingEnvironment)` after the user secrets, and `services.AddStorytellerConfiguration()` right after `DevelopmentAuthenticationGuard.Ensure`.
- **`Api.Functions.csproj`** references the provider project. Nothing clashed: the SDK's types stay in `_42.Platform.Storyteller.Sdk*`, and the Functions generators see only the API's own functions.

### 5. The exhibition follows the platform

- **`ExhibitionHttp`** takes `IOptionsMonitor<ExhibitionOptions>?` and reads the exhibition once, in its constructor, through `ReadExhibition`: one value per invocation, so a request checks and joins the same exhibition. An `OptionsValidationException` (a rebind failed and the rollback has not finished) logs `InvalidSettingsWarning`, which names the settings only, and the exhibition is not offered.
- **`ExhibitionEntryPoint`** is unchanged; its `ValidateOnStart` is what makes the rollback work.
- **Docs**: `access.md` (the exhibition from the platform, a fifth case of "When the exhibition is not offered", "within a poll"), `development.md` (setting it with `sform story config set`).

### 6. The Aspire host wires the API to itself

- `Aspire.Host.Platform.csproj` references the Storyteller integration with `IsAspireProjectResource="false"`.
- `AppHost.cs`: in run mode, the resource `storyteller` at `http://127.0.0.1:{api-functions port}/api` (an `EndpointProperty.Port` reference) with `WithView("42dotnet", "main")`, an API key only with the user secret `Parameters:storyteller-api-key`, and on `api-functions` `WithReference(storyteller)`, `WithExecution("42", "storyteller", "system")` and `OwnConfiguration__Enabled=true`.
- **Deviation: a Release host.** A Release host starts a Release API, which needs a machine, so the review found that a Release run without the key would stop the API at every start. The host now wires the own configuration only when it is a Debug build (`#if DEBUG`) or when the key is set.

### 7. Documentation, CI and tests

- **Docs**: the new `own-configuration.md` (the parts, the key, the sections and their rule, the switch and its variables, the order of the sources, the startup, the credentials, the trust boundary, Aspire, the deployment); `configuration-provider.md` (the options, "Deferred startup", "Sections", logging, status, the options the document service ignores); `hosting.md` (the same list); the public `configuration.md`; `aspire.md`; `local-development.md`; `docs/github/workflows.md`; `CLAUDE.md`.
- **CI**: `Platform.Storyteller.Api.Functions.UnitTests.yml` also runs on `src/Libraries/Platform/Storyteller/Configuration/**`, for pull requests and pushes.
- **Tests of the provider** (`Configuration/test`, 665 before, 710 after, of which 2 skip on Windows as before; Hosting's 565 pass unchanged):
  - `Settings/StartupAndSectionsSettingsTests` (14): defaults, an undefined startup, the frozen case-insensitive copy, every refused section, the document service, the public hook and a hidden variable.
  - `Engine/DocumentSectionsTests` (6): the selection, its copy, escaping and the cap.
  - `Engine/DeferredStartupTests` (13): no request at `Build()`; a start from the cache, and from one that does not apply; no poll before the first read, and polls after it; `TryRefreshAsync` as the first read; a `404` in the status; a host that reads in `StartedAsync`, after a probe hosted service; an `IOptionsMonitor` that sees the document; a rejected document rolled back with the host still running, also when the time before the start outlasts the refresh interval; one degraded warning after a read that failed before the start; the refresh off; a blocking source not read again.
  - `Engine/SectionsTests` (12): only the sections reach `IConfiguration`, ignoring case; members left out are not validated, a section still is; a reference left out is never resolved, also at a rotation; a `200` that changes only a member left out raises no reload; the log, once per new document and capped; an all-left-out document turns the origin to `Platform`; unbound bindings only inside the sections; a start from the cache (deferred and blocking) takes the sections; the document service returns whole documents.
- **Tests of the API** (`Api.Functions/test`, 4302 pass in Debug, and in Release with 1 skipped as before): `OwnConfigurationTests` (the sections are exactly `Exhibition`; no source without the switch, also with a machine's variables; a switch that is no boolean; no endpoint; outside Development; the credential in either build; the hidden variables; the placement below the app settings and a build that does not wait; and an end-to-end host against a Kestrel stand-in of the platform whose document also holds `Auth`, `MachineAuth`, `AllowedHosts`, `Kestrel`, `ConditionalReads` and `IsSystem`, of which only the exhibition arrives, read with the API key); `ExhibitionHttpTests` (the next invocation sees a change, one request joins what it checked, a failed validation is not offered); `TestOptionsMonitor` for them.

### 8. The review of the branch

Four reviewers and a skeptic per lens. Confirmed and fixed:

| Finding | Severity | Change |
| --- | --- | --- |
| A deferred source's timer could read before `ValidateOnStart` and stop the start | minor (two lenses) | No poll before the first read (section 1), two tests, docs |
| `Exhibition` breaks the rule of `Sections`, and the trust docs understated it | minor | Development only (section 4), the comment, `own-configuration.md#trust`, `access.md` |
| A Release run of the Aspire host without the key stopped the API | minor | Debug host or key only (section 6), docs |
| No test pins that the first read waits for the other hosted services | minor | The probe test |
| Hiding `STORYTELLER_CACHE_DIR` was not verified | minor | `Visible` and its test |
| `access.md` listed four "not offered" cases; "the next request" omitted the poll | nit | Five cases, "within a poll" |
| The option lists of the document service and Hosting missed the new options | nit | `configuration-provider.md`, `hosting.md` |

Not taken: a deterministic negative check of "not read again" (the skeptic showed the relevant regression fails the test anyway), and the wording "Anything at all" was changed with the timer fix. A cache-path test with sections, which the skeptic rated optional, was added.

### 9. Verification

- Built in Debug and Release: the provider, Hosting, the API and the Aspire host, without new warnings in the changed files.
- **End to end**, twice: with the real Functions host (`func start --port 7072`, Core Tools 4.15) of a Debug build against a throwaway Cosmos DB vNext emulator (the pinned digest of `CosmosTestEmulator`) and Azurite, seeded with `core` and `exhibit` by DbCreator, and `OwnConfiguration__Enabled=true`, `STORYTELLER_ENDPOINT=http://127.0.0.1:7072/api`, `STORYTELLER_KEY=@42dotnet.main.default.exe.42.storyteller.system`, `STORYTELLER_REFRESH_INTERVAL=5s`. The second run, after the review's fixes:
  - The start did not wait for the platform. Once the worker was initialized, the API answered its own first read (`GetConfigurationResolved`, `200` in 1.2 s, 6 s later while the host also started its timer listeners; 2.8 s in the first run): the Functions host held the request until the worker served it. Then a `304` every 5 s, and no poll before the first read (the first run, before the fix, polled once at startup next to it).
  - `GET v1/access/exhibition` answered `404`; after a `PUT` of the exhibition into `exe.42.storyteller.system` it answered `200` with the exhibit project within 0.6 s.
  - A `PUT` of a padded owner was stored by the platform, rolled back by the API, and the exhibition stayed offered.
  - The containers and the processes were removed afterwards.
- Not verified here: a run of the whole Aspire host (it would share the persistent Cosmos DB volume of the developer's own runs) and a Release API reading with a machine key; both are in the docs, and phase 2 exercises the machine.

### 10. The reviews of the pull request (2026-12-21)

CodeRabbit and Grok read the pull request. Every finding was checked against the code first, the two about the timer with tests that failed before the fix.

Fixed:

| Finding | By | Change |
| --- | --- | --- |
| A `SwitchKeyAsync` that its caller cancelled armed the timer of a deferred source in the `finally` of its run | CodeRabbit | `ArmTimer` is the one guard now: nothing is armed while the first read is awaited and nobody asked for it (`_isRefreshRequested`, set in `TryRefreshAsync`) |
| A root that is built again before the first read armed the timer in `Attach` | Grok | The same guard. It is not the suggested "skip while the first read is awaited": a first read that a restart interrupts would then leave the source without any poll, which `ARestartDuringTheFirstRead_LeavesItToThePolls` pins |
| "Development only" looked at the name of the environment, which is one app setting, and `DevelopmentAuthenticationGuard` lets every Release build start | Grok | `AddOwnConfiguration` also refuses where a hosting platform sets its variables (`DevelopmentAuthenticationGuard.FindHostingVariable`), in every build |
| `RequireCredential` read other variables than the source | Grok | Both read `Visible(variables)` |
| The line of a deferred start was logged from two places | Grok | `ReportDeferredStart`, which also names what starts the first read |
| Section names that differ only in case were not tested | Grok | `TwoSpellingsOfASection_Merge`; the code merged them already |

Not taken:

- **A fallback or a warning for a deferred source without `AddStorytellerConfiguration()`** (Grok). A timer that starts anyway is the poll before the start of the host that section 1 removed. A warning after a while has no logger in exactly that case, and would be wrong for a host that starts slowly. The option, the documentation and a test state the rule, and the status is degraded meanwhile.
- **A version, a changelog or an API baseline for the new public members** (Grok): the package is `0.10-alpha` under Nerdbank.GitVersioning, and the repository has neither of the other two.
- **`Retry-After` on the `503` of the clients' endpoint** (CodeRabbit; the `503` itself was taken). Neither client reads the header, and the time of the rollback is not known.
- **A warning in the browser's console for a telemetry host outside the content security policy** (CodeRabbit). The page cannot read the policy of its own response, and the browser already reports every blocked request with its URL and directive.
- **Awaiting the task of `StartFirstRead`, throttling the warning of an invalid exhibition, and the look of `isDebugHost` in the Aspire host** (Grok): the run catches and logs everything, the rollback comes in the same pass, and the last is a matter of taste.

Of the provider's 717 tests 715 pass and 2 are skipped on Windows, and the deferred ones passed six times in a row; Hosting's 565 pass; the API's 4620 pass in Debug, and 4619 in Release with 1 skipped.
