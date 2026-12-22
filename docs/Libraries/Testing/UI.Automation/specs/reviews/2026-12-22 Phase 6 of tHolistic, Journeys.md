# Phase 6 of tHolistic: Journeys

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

Phase 6 is the last phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap) and part 5 of [tHolistic: Phases 4 to 6](../2026-12-21%20tHolistic%20Phases%204%20to%206.md). It executes the spec [Journeys](../2026-12-21%20Journeys.md). A test scope now has an HTTP client, `TestScope.CreateHttpClient`, and each of its calls is an observation of the output model, of the kind `http` or `mcp`. The code that drives the admin UI moved out of the admin suite into `UI.Admin.Automation`, and the runner of `sform` moved out of the CLI suite into `Cli.Automation`, so a third suite uses both and no suite references another. The new journey suite `Journeys.AutomationTests` has the base class `JourneyTest`, the limiter `JourneyLimit`, a target check of the admin UI and of its API, case files of repository mode, checks that need no target, and the first journey, JRN-CFG-01: a configuration saved in the admin UI is what a machine exports with `sform` and what the API returns. JRN-CFG-01 passed in every run against the local platform that was meant to pass, the last one on the final code. Two workflows run the journeys by hand and their checks on pull requests. Chapter 13 of the guide is now excerpts of the code, and the guide has no sketch left. The work was done in three rounds of implementers, reviewers and fixers, then the docs and their review. Nothing ran against a deployed target. What needs the pull request, the owner or GitHub is in [Left for the pull request and after the merge](#left-for-the-pull-request-and-after-the-merge).

## Commits and checks

The commits are named by subject, because their hashes change when they are integrated into `feat/424-433`. The column "Spec" is the commit of the spec's list that each one belongs to.

| Spec | Commit |
|---|---|
| 1 | `feat(testing): observe the HTTP and MCP calls of a test (424-433)` |
| 1 | `fix(testing): address the review of the HTTP and MCP observers (424-433)` |
| 2 | `refactor(platform): prepare the move of the shared automation code (424-433)` |
| 3 | `refactor(platform): move the page objects and the runner of sform into shared projects (424-433)` |
| 3 | `fix(platform): address the review of the move of the shared automation code (424-433)` |
| 4 | `feat(platform): add the journey suite with its first journey, JRN-CFG-01 (424-433)` |
| 4 | `fix(platform): address the review of the journey suite (424-433)` |
| 5 | `ci(platform): run the journeys by hand and their checks on pull requests (424-433)` |
| 5 | `fix(ci): address the review of the journey workflows (424-433)` |
| 1 | `fix(testing): address the review of Phase 6's HTTP observer (424-433)` |
| 4 | `fix(platform): address the review of Phase 6's journey suite (424-433)` |
| 5 | `fix(ci): address the review of Phase 6's journey workflow (424-433)` |
| 6 | `docs(testing): document the journeys, the shared projects and the observers (424-433)` |
| 6 | `docs(testing): address the review of the docs of Phase 6 (424-433)` |
| 7 | `docs(testing): review Phase 6 of tHolistic, journeys (424-433)`, this review and the two links to it |

The first twelve commits change 403 files: 188 renames, 37 new files and 178 changed files, with 4,831 lines added and 622 removed. The move alone changes 358 files. The two docs commits change 32 and 12 files.

The target-free checks, with the number of tests at the commit before the phase (`fix(testing): address the review of Phase 5's step libraries and keyed fixtures (424-433)`) and after each step. Every run passed with 0 failed.

| Check | Before | During and after the phase |
|---|---|---|
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 759 | 781 after commit 1 (21 tests of the handler and 1 of `OutputModelTests`), 785 after its fix, 790 after the third round (5 more tests of the handler) |
| The other library tests: `Abstractions`, `Runtime.TUnit`, `Runtime.TUnit/testint`, `Reporting.Testiny`, `Reporting.Repository`, `Storage.AzureBlob`, `Review.Anthropic` | | 84, 83, 4, 184, 90, 41 and 19, in the lead's run and in the third round. No library but `Runtime` changed in the phase |
| `dotnet test --project src/Platform/Automation.Shared/test` | 62 | 69 after commit 4 (7 tests of `ConfigurationApiStepsTests`), 70 after the third round |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 136 | 136 at the preparation and at the move, also in Release; 143 after commit 4 (4 tests of `SformSessionSelfTests`, 3 of `ConfigurationExportStepsSelfTests`) |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 113 | 113 up to the move's fix; 116 after commit 4 (3 tests of `JourneyNarrationTests`); 117 with the docs (1 self test of `GuideExcerptTests`), in the runs of the docs' reviewer and fixer. My run at the docs fix: 117, and `GuideExcerptTests` prints "17 chapters, 162 excerpts, 0 sketches", `GuideLinkTests` "17 chapters, 826 relative links" |
| `dotnet test --project src/Platform/Journeys.AutomationTests/src`, no filter, no target | | 30 at commit 4 (29 passed, the journey skipped); 47 after its fix (46 and 1); 54 after the third round (53 and 1), also at the docs fix |
| `actionlint` 1.7.12 | The known findings: `queue` at `Platform.Cli.AutomationTests.yml:92` and `Platform.UI.Admin.AutomationTests.yml:95`, SC1012 at `Platform.UI.Admin.AutomationTests.yml:260` | One new finding of the same kind: `queue` at `Platform.Journeys.AutomationTests.yml:91` (89 before the third round). At the fix of the workflows, actionlint with shellcheck, on a copy without the `queue` line, found nothing in the two journey workflows and the admin checks |
| The link probe (a script outside the repository) over `docs/Libraries/Testing`, the pages of the admin and CLI suites, `docs/github`, three READMEs and `CLAUDE.md` | | 116 pages, 1,545 relative links and 2 broken before the docs commit (both to the journeys' page, which the docs commit adds); 0 broken after the docs fix; with this review and its two links ([section 12](#12-docs)), 117 pages, 1,605 relative links and 0 broken, of them 19 links of this review |

The lead ran every check of the table at `fix(ci): address the review of the journey workflows (424-433)`, the end of the second round, with the numbers of that column: Runtime 785, Automation.Shared 69, the CLI suite 143, the admin suite 116 and the journey suite 47. The fixers of the third round ran them again after their three commits, with the last numbers of the table. The fixer of the docs ran the admin suite's checks (117) and the journey suite (54), and I ran the admin suite's checks again for this review.

## What Was Done

### 1. The observers of HTTP and MCP (`Runtime`)

What was built, in `src/Libraries/Testing/UI.Automation.Runtime/src`:

- **`TestScope.CreateHttpClient(Uri)`** and the internal overload over another inner handler, for the unit tests. The address check, the added `/`, `NotStarted()` before the begin, and the disposal of the clients in `ReleaseAsync`, after the clean-up, are as 1.1 says. The scope keeps its clients under its lock, so a client made while the scope ends is on the list or disposed at once.
- **`Http/ObservingHttpHandler.cs`** and **`Http/JsonRpcCall.cs`**, both internal. The public overload builds the handler over a `SocketsHttpHandler` with `AllowAutoRedirect` and `UseCookies` off.
- **`OutputModel.ObserveCall(string, JsonObject)`**. The observation stays raw, and `Build` applies the rules to every member but `kind`.
- The order of one call, the table of answers, the 1 MiB rule, the names of `http` and `mcp`, `rpcError`, the notification and the client's answer that are not observed, and the stream without the answer are as 1.2 to 1.4 say. No MCP package is referenced, and no journey uses MCP.

| Deviation | Reason |
|---|---|
| `ObserveCall` also ignores a call after `Close`, without a warning, as `ObserveCommand` does. The handler checks before it calls too | A call whose answer comes just after the last step then logs no warning. The spec names only the handler's check |
| After the end, `CreateHttpClient` throws `The test scope has ended (EndAsync); it makes no more HTTP clients.` The end is the call of `EndAsync`, or the disposal of a scope without it. A client made while the scope ends is disposed, and the call throws | `Ended()` now takes what the scope no longer does, so the message names the client and not a browser context |
| A base address that is not absolute `http` or `https` is an `ArgumentException` in every state, also before `BeginAsync`, with the address through `Redact` | The address is checked before the state |
| A call outside the base address is named by the method and the address's scheme, host, port and path, without the query and without the user info | The spec names only calls below the base address. The first version kept the user info (`GetLeftPart`), so a password in the address reached `output.json` (first review of the observers, F1) |
| `contentType` is the media type alone. It is left out when the answer has none, and for an MCP call with its answer of JSON-RPC (`result` or `rpcError`) or with an event stream that ended without it. An observation whose body cannot be read or decoded keeps it | The spec's examples. The first version lost it when the decoding failed (first review of the observers, F4) |
| A JSON body with a key twice counts as a body that does not parse, and is kept as text | `Build` cannot fail on it later |
| A message with `"id": null` is not observed, as a notification is not | MCP does not allow a null id |
| The event stream of an MCP call is buffered whole, then parsed from its bytes with `SseParser` | It is read to its end, the caller gets the same content, and the 1 MiB rule applies |
| A synchronous `Send` throws `NotSupportedException`: `The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.` It throws also while nothing is observed | `DelegatingHandler.Send` passes by the observer, so such a call was never observed (first review, F2). The refusal makes a test behave the same in every run |
| A failure of the transport while a body is buffered fails the call with its own exception, and is observed as `error`: a request body that breaks (the request is not sent), an answer's body that breaks, and the caller's cancellation while the answer is read (the answer is disposed, also with `ResponseHeadersRead`) | Up to the third round the handler took such a failure for a failure of the observer. The caller then got `InvalidOperationException: The stream was already consumed. It cannot be read again.` in place of the cause, for a broken answer and for a broken request body (correctness review, C1, shown by a probe). Step 2 of 1.2 says a transport failure is thrown again |
| A request body that cannot be read as text, such as one with an unknown charset, is sent as it is. Its observation is of the kind `http`, with that error, and the answer is not read | A failure of the observer itself never fails the call (1.2) |
| The limits are wider than 1.4 says. A JSON or text body that does not end, and the event stream of an MCP call that stays open after its answer or in which the server asks the client something, hold the call until its token or `HttpClient.Timeout` (100 s by default) ends it, also with `ResponseHeadersRead`. A body over the 2 GiB of a buffer fails the call. The header of the handler, the reference and chapter 13 say so. The code did not change | 1.4 names only a server that asks inside the stream, and says it "would wait for ever" (correctness review, C3). The fix documents the limits that stay; no journey uses MCP yet |

The tests are in [section 13](#13-tests).

### 2. The preparation of the move

`refactor(platform): prepare the move of the shared automation code (424-433)` does each item of section 2:

- `DeviceCodeSignIn` takes `string? authKitOrganizationId`. Its three callers (`CliTest.SignIn.cs`, `CliTargetCheck.cs`, `AnnotationQueriesFixture`) pass `AuthKitOrganizationId`.
- `SformResult.ToCommandOutput()` and `SformHomes.EndWorkingDirectoryAsync(scope, directory, keep)` are new. `CliTest` calls the second with `keep: !passed || Cli.KeepWorkingDirectories`, so it behaves as before.
- `PlatformTargetCheck`, `PageScripts` and `ConfigurationSteps` are public.
- The target `RecordSformPath` is split, and the new `RecordEditorPath` records the path of the fake editor.
- The two messages of `SformLocator` have the spec's texts, and chapter 13 quotes them.

The lead built both suites at this commit alone: the CLI suite passed 136 of 136 and the admin suite 113 of 113.

| Deviation | Reason |
|---|---|
| `CliTest.CommandOf` is removed, not kept as a wrapper. `ModelSelfTests` calls `ToCommandOutput()` | The spec does not say whether it stays. One conversion stays, in one place |
| The excerpt of `AnnotationQueriesFixture` in chapter 12 changed in this commit, and `docs/Platform/Cli.AutomationTests/automation-tests.md` names `SformResult.ToCommandOutput` in place of `CliTest.CommandOf` | `GuideExcerptTests` compares the excerpt with its source, and the page named a member that is gone |
| The preparation did not change the CLI suite's page for the second message of `SformLocator`. The docs commit later quotes both messages whole in its troubleshooting table | Its only quote then, in a troubleshooting row (line 878, not 817), was the prefix `sform is not built at '…'`, which the new text keeps |

### 3. The two shared projects

`refactor(platform): move the page objects and the runner of sform into shared projects (424-433)` is 188 renames by `git mv`, with a similarity of 84 % to 99 %:

- 137 files to `src/Platform/UI.Admin.Automation/src`: `Pages/` (113, with `OverviewProjectCreator`), `Data/` (7), `Support/` (13), `Access/AuthKitSignIn.cs`, `PlatformTarget.cs`, `PlatformTargetCheck.cs`, and `Tests/Configurations/ConfigurationSteps.cs` as `Steps/ConfigurationSteps.cs` in `_42.Platform.UI.Admin.Automation.Steps`.
- 51 files to `src/Platform/Cli.Automation/src`: `Running/` (21) with `Processes/` (10) and `Terminal/` (2), `Access/` (16), `Data/CliData.cs` and `CliSettings.cs`.

The two project files are as the table of section 3 says: `UI.Admin.Automation.csproj` with `TUnitImplicitUsings` off and `using TUnit.Core;` in `AllowedLevelsCard`, `GraphPage` and `MachineCreateDialog`; `Cli.Automation.csproj` with the build output of `Cli.csproj`, `AllowUnsafeBlocks`, `RecordSformPath` and `InternalsVisibleTo` for the CLI suite. Neither is packable or has a test project. A script changed the namespaces and sorted the usings it touched again, so the builds have no new SA1208 or SA1210. Each suite references its shared project and has a global `Using` of its root namespace. The CLI suite no longer references `Cli.csproj` and keeps `RecordEditorPath`. The rows of "What breaks" changed in the same commit, and the self tests of the runner reach the internals of `Cli.Automation` through `InternalsVisibleTo`.

**No suite references another suite.** The reviewer of the move checked it, and also that the assembly of `sform` does not reach the CLI suite's output. The project references are now:

- the admin suite: `Reporting.Repository` (since commit 4, for `JourneyNarrationTests`), `Reporting.Testiny`, `Review.Anthropic`, `Runtime.TUnit`, `Automation.Shared` and `UI.Admin.Automation`;
- the CLI suite: `Reporting.Repository`, `Reporting.Testiny`, `Review.Anthropic`, `Runtime.TUnit`, `Storage.AzureBlob`, `Automation.Shared`, `Cli.Automation`, and its editor as a build output;
- the journey suite: `Reporting.Repository`, `Runtime.TUnit`, `Automation.Shared`, `UI.Admin.Automation` and `Cli.Automation`;
- `UI.Admin.Automation`: `Runtime.TUnit` and `Automation.Shared`;
- `Cli.Automation`: `Runtime`, `Automation.Shared`, and `Cli.csproj` as a build output.

**The proof of the move.** Before any change, the implementer saved the plan of each suite from a run without a target: the admin suite with 363 tests (113 passed, 250 skipped), the CLI suite with 407 tests (136 passed, 271 skipped). After the move, each suite ran with `UITESTS_Execution__ComparePlan=<the saved plan>`, and both logged `The plan is the same as …`. The reviewer repeated both runs, and also compared the two admin plans as JSON with sorted keys: no difference. The fixer ran both comparisons again after the move's fix: the same. In Release, the CLI suite passed its 136 self tests and coverage checks, and `Cli.Automation` records the path of the Release build of `sform`.

**The recording selector** (`RECORDING_SELECTION=Changed`) for the move commit alone, with the preparation as the base: `"tests": []` and `"unused": []`. For the preparation and the move together, and for both with the move's fix: the same. The selection of the whole phase is in [section 13](#13-tests).

| Deviation | Reason |
|---|---|
| `Tests/Account/AccountSetTests.cs` also broke. It wrote `Access.SformHome.SettingsFileName`, relative to its namespace, and got `using _42.Platform.Cli.Automation.Access;` | The table of section 3 does not list it. The fix is the one of `SformRunnerSelfTests` |
| The excerpt of `RecordingSelector.SourceFolders` in chapter 12 changed in the move commit | `GuideExcerptTests` requires it |
| The CLI suite keeps `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`, which only the moved code needed. It is still there | The move commit changes nothing else |
| Comments that describe the changed lists changed in the move commit: `StepClassTests`, the references of the CLI suite's project file, and one line of the header of `Platform.UI.Admin.Recordings-check.yml` | They still match the code |
| `fix(platform): address the review of the move …` changed the comments of `SformLocator` (the path is recorded in `Cli.Automation`'s assembly, by its `RecordSformPath`), the skip reason of `Coverage/CoverageContext.cs`, which now starts `42.Platform.Cli.Automation records no path of 42.Platform.Cli.dll (SformPath); …`, two lines of the CLI suite's page, the header of the admin checks workflow, the comment of `Automation.Shared.csproj`, the header of `SformHomes.cs`, and three rows of `docs/github/workflows.md` | Section 2 says that the message of `CoverageContext` stays, but after the move it named the wrong assembly (review of the move, N1 to N3). A commit after the move, because it changes two moved files |

### 4. The session of `sform` and the step classes

What was built:

- **`src/Platform/Cli.Automation/src/Running/SformSession.cs`**, with the spec's members. The runner of `SformRunnerOptions.For` with `Finished`, the placeholder `<work>` in both forms, a new home per run with `Next("home", …)`, and the end of the working directory through `SformHomes.EndWorkingDirectoryAsync` are as section 4 says. `CliTest` does not use it.
- **`src/Platform/Cli.Automation/src/Steps/ConfigurationExportSteps.cs`**: `ExportAsync` runs `story config export <key> --export <file> --format json` as the machine and returns the document of the file.
- **`src/Platform/Automation.Shared/src/Steps/ConfigurationApiSteps.cs`**: `ReadResolvedAsync`, with the key on each request and each segment of the path escaped.
- `ConfigurationSteps` came with the move.

| Deviation | Reason |
|---|---|
| `SformSession` has an internal `FileSystem`, the session's | `ConfigurationExportSteps` reads the exported file through it. The public surface is the spec's |
| `SformSession` makes its homes, its `WorkingDirectory` and its runner under one lock, and `CleanUpAsync` takes them under the same lock | Two first uses at once could each make a working directory and a runner (correctness review, C7). Journeys run `sform` one at a time today |
| `ExportAsync` also fails when `sform` wrote no file. Its messages name the file and the reason, never the file's text | The spec names only an exit code other than 0 and a file that is no JSON object. A resolved configuration may hold a secret |
| `ReadResolvedAsync` also refuses an answer that is not a JSON object, and returns `Content` detached from the answer | The caller can put the result into another document (correctness review, C6). `ExportAsync` returns a root node too |

### 5. The journey suite

`src/Platform/Journeys.AutomationTests/src/Journeys.AutomationTests.csproj` is as section 5 says: the assembly and root namespace, an executable with `IsTestProject` that is not packable, the package `TUnit`, the five references, the admin suite's `UserSecretsId`, and `testsettings*.json` and the case files copied to the output. It has global usings of the three shared projects' root namespaces. `42.mono.slnx` lists it, with the two shared projects, in `/Platform/AutomationTests/`.

- **The files** are those of the spec's table.
- **`JourneyAutomationSetup`** has `[assembly: UiAutomationSetup<JourneyAutomationSetup>]`, `[assembly: ReportResults]` and `[assembly: ConfiguredRetry]`, and no `[assembly: BrowserStackSessionLimit]`. Its members are as the spec's table says, with `[new AuthKitSignIn()]` and `[RepositoryProvider.Instance]`.
- **`JourneyTest`** has the spec's members, each made at its first use. `Organization` is over `OverviewProjectCreator`. Whether the attempt passed is read from `TestContext`, as in `CliTest`, and `Sform` ends only when it was used.
- **`JourneyLimit`** takes `Journeys:MaxParallel`, 1 by default and never more than `BrowserStack:MaxParallelSessions`.
- **Without `Target:BaseUrl`** every journey is skipped with `UITESTS_Target__BaseUrl is not configured; see docs/Platform/Journeys.AutomationTests/automation-tests.md.`

| Deviation | Reason |
|---|---|
| `JourneyTest.CleanUpAsync` is sealed. A journey overrides the new hook `CleanUpJourneyAsync`, which runs first; then `Sform` ends, then the base class. Each part runs also when one before it failed. One failure is thrown again with its stack, more than one as an `AggregateException` with the journey's own first. `Sform` keeps its working directory when the journey's clean-up failed | With the spec's "calls the base last", the working directory went when the body passed and the journey's own clean-up then failed (review of commit 4, N1). In the next form, a failure of `sform`'s clean-up hid the journey's own failure, such as a machine that was not deleted (correctness review, C4) |
| `testsettings.json` has one `Output:Normalize` pattern, the CLI suite's: `\buser_[0-9A-Z]{26}\b` becomes `<account>` | `Modified.By.Id` of the API's answer is the AuthKit id of the leased Owner, so two runs with different Owners would differ only there (review of commit 4, N3) |
| The project references `TestableIO.System.IO.Abstractions.TestingHelpers` | `JourneySettingsTests` loads the committed settings in a `MockFileSystem` |
| `src/Platform/Journeys.AutomationTests/src/.gitignore` ignores `testsettings.local.json` and `TestResults/` | The empty-pool message asks for that file, and the other two suites ignore it (conformance review, R6C-2) |

### 6. Settings and the target check

What was built:

- `JourneyTarget` and `JourneySettings` are the spec's classes.
- `PlatformTarget` is `partial` and has the public `ValidateAdminUi(ICollection<string> errors)`, which both setups call.
- `Validate` adds the errors of the spec's table.
- The three settings files have the spec's keys. `testsettings.dev.json` sets `http://localhost:5173` and `http://127.0.0.1:7071/api`, and `testsettings.recording.json` is in [section 8](#8-the-recording-of-a-journey).
- `CheckTargetAsync` runs `PlatformTargetCheck`, then `GET v1/auth/configuration` with a client of the check's scope, within `Target:ApiTimeoutMs`.

| Deviation | Reason |
|---|---|
| The check of `Target:ApiBaseUrl` is `sform`'s rule (`StorytellerUrlRule` of the SDK): `https`, or `http` on a loopback IP literal or on a host written as `localhost`, and no user info, query or fragment. The message is `Target:ApiBaseUrl '<address>' is not the address of the Storyteller API: an absolute https URL, or http on localhost or a loopback address such as 127.0.0.1, with /api and without user info, a query or a fragment, e.g. http://127.0.0.1:7071/api.`, with user info shown as `***@` | `Validate` took addresses that `sform` refuses (`http://loopback:7071/api`, a query, user info). Such a journey failed only in step 3, after it had made a project and a machine (correctness review, C2) |
| The API part of the check needs a 200 with `application/json` and a JSON object with a string `Provider`. Otherwise the message's `gave` is `200 with text/html, not the API's auth configuration`, `200 with no content type, …` or `200 with JSON that is not the API's auth configuration (an object with a string Provider)`. The hint at the end is `Set it to the Storyteller API that the admin UI at Target:BaseUrl calls, with /api, e.g. http://127.0.0.1:7071/api.` | The dev server of the admin UI answers every path with its `index.html` and a 200, so `http://localhost:5173/api` passed the spec's check (review of commit 4, S1, shown by a run whose target check passed in 10.2 s). The old hint could be read as "the admin UI's address with `/api`" |
| `AnswerOfApiAsync` is `internal static` and takes an `HttpClient` | `JourneyTargetCheckTests` tests it |
| The excerpt of `PlatformTarget` in chapter 01 of the guide was taken again in commit 4, with a sentence about `ValidateAdminUi` | `GuideExcerptTests` failed without it, because the class is now partial and has the new method |

### 7. The first journey: JRN-CFG-01

The case file `docs/Platform/Journeys.AutomationTests/cases/Configurations/ConfigurationJourneyTests/JRN-CFG-01.md` is the text of section 7, line for line, and `test-cases.md` links it. `Tests/Configurations/ConfigurationJourneyTests.cs` follows the spec's code: the six steps, `AddSecret` right after `CreateApiKeyMachineAsync`, `MachineCredentials.ForApiKey`, the comparison of whole documents with `JsonNode.DeepEquals`, and no wait. Its clean-up opens `about:blank`, then the machines page, then deletes the machine. No run showed an older document in step 6.

| Deviation | Reason |
|---|---|
| The state for the clean-up is two read-only lists, `machinesPages` and `machineIds`, filled by `Add`, in place of the fields `machines` and `machineId` | The analyzer rule TUnit0018 refuses a test method that assigns instance data. The admin suite's `MachineCertificateTests` does the same |
| The documents go to the editor, and into the messages, with `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` | The default encoder writes `ü`, `&` and `"` as `\u00FC`, `\u0026` and `\u0022`, so the editor would get the escapes and not the characters themselves |
| `ExpectDocumentAsync` is a private static method of `ConfigurationJourneyTests`, not a member of `JourneyTest` | The spec's list of the members of `JourneyTest` does not have it |
| The clean-up is `CleanUpJourneyAsync` ([section 5](#5-the-journey-suite)). It throws when the machine's row is not on the machines page: `The machine <id> is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.` | The spec's `DeleteMachineIfListedAsync` returned without a word when the page did not list the machine, for example without access or after an error. A journey could then pass and leave a machine with a valid key (security review, N4) |

### 8. The recording of a journey

As the spec says, only `testsettings.recording.json` was built: the recording of the page at the pace of the admin suite's profile (`Browser:SlowMoMs` 300, `Recording:ChapterCards` false, 1280 × 800), without a review, a store or publishing. No report or note of this phase shows a run with this profile, and no recording of a journey was published.

### 9. The checks that need no target

**In the journey suite**, category `Checks`, `[Unreported]`:

- `Checks/CaseFilesTests.cs`: `CaseFiles_MatchTheJourneys`, `CaseFiles_AreCopiedToTheOutput` and `TheIndex_HasEveryCase`, with the helper `Checks/CaseFiles.cs`.
- `Checks/JourneyClassTests.cs`: `EveryJourney_DerivesFromJourneyTest`, and two more tests (below).
- `Checks/JourneySettingsTests.cs`: each error of `Validate` and `JourneyLimit.Of`. It loads the suite's own settings with `UiAutomationSettingsLoader.Load` and a dictionary of variables, so it reads no variable and no secret of the machine.
- `Checks/JourneyTargetCheckTests.cs`, 11 tests over a fake handler.
- The tests that read the repository's files are skipped outside the repository.

**In the admin suite**, `Narration/JourneyNarrationTests.cs`, category `Narration`, `[Unreported]`, with 3 tests: `TheJourneys_StartEveryStepOfTheirCase_InOrder`, `EveryFolderOfTheJourneys_IsNarrated` and `TheCaseFiles_HaveEveryCaseOfTheJourneys`. It reads the sources with `TestNarration.Read` and the cases with a `RepositoryStepSource`. The admin suite references `UI.Automation.Reporting.Repository`, and not the journey suite. `RegexOptionsTests.Folders` is `RecordingSelector.SourceFolders` and `src/Platform/Journeys.AutomationTests/src`, and `StepClassTests` reads that folder too.

| Deviation | Reason |
|---|---|
| `CaseFiles_MatchTheJourneys` also names every journey that links no case, with the fix in its message: `<journey> (Tests/<folder>) links no case; give it [TestCase("<id>")] and the case file …` | `RepositoryCases.Validate` checks only the tests that link a case. A journey without `[TestCase]` passed every check, while the checks workflow and `workflows.md` say that each journey has its case file (conformance review, R6C-1) |
| `CaseFiles.TestClasses` also takes the classes of `Tests/` itself. `JourneyClassTests` also has `EveryAutomationTest_DerivesFromJourneyTest`, over every concrete `AutomationTest` of the assembly, and `TheNamespaceOfTests_AndOfItsFolders_IsBelowTests` (5 cases) | A class directly in `Tests/` escaped both checks (review of commit 4, N2) |
| `JourneyTargetCheckTests` is a test class the spec does not list | The check of section 6 changed ([section 6](#6-settings-and-the-target-check)) |
| `TheCommittedSettings_WithTheDevProfile_HaveNoError` loads `testsettings.json` and `testsettings.dev.json` with the profile `dev`. The fixer checked it by breaking the dev file, then restored the file | The test before set the two addresses itself and read no dev file (correctness review, C5) |
| `CaseFilesTests` uses a `GeneratedRegex` without options | `RegexOptionsTests` reads the journey folder and refuses `RegexOptions.CultureInvariant` |
| The comment of `JourneyClassTests` says that a class that derives from `UiTest` alone is left out of a run of `Category=Journey`, and runs without the limit in an unfiltered run | The first comment said it would run in a run of the checks, which is not true (conformance review, R6C-3) |

### 10. Aspire

`src/Platform/Aspire.Host/src/AppHost.cs` has the resource `ui-tests-journeys` next to `ui-tests-all`: `UITESTS_PROFILE` `dev`, `Target:BaseUrl` of `ui-admin` as a test parameter, `Browser:Headless=true`, the parent `ui-automation`, waits for `api-functions` and `ui-admin`, an explicit start, and not in the manifest. `Aspire.Host.Platform.csproj` has the project reference. Its comment says that the admin suite and the journeys lease the same users, so one of them runs at a time. Like `ui-tests-all` it has no filter, so it also runs the suite's checks. The implementer of commit 4 built the host. No report shows a run of the resource.

### 11. CI

What was built:

- **`.github/workflows/Platform.Journeys.AutomationTests.yml`**, by hand (`workflow_dispatch`) or called (`workflow_call`), with the inputs of the spec's table. The environment is `test.42.Platform.Journeys.AutomationTests` with `local_platform`, else `prod.42.Platform.Journeys.AutomationTests`. The concurrency group is `ui-admin-automation-target` with `queue: max` and without cancelling. The job runs on `ubuntu-latest` for at most 60 minutes, with the steps of section 11: the check of the inputs, the whole history, the SDK, a Release build, Chromium, the local platform, `Run`, the summary step `Fail without a passed journey`, the deletion of traces, videos and recording files, and the upload for 7 days after a failure or a cancellation.
- **`.github/workflows/Platform.Journeys.AutomationTests-checks.yml`** on pull requests and pushes to `main`, with the spec's paths.
- **`Platform.UI.Admin.AutomationTests-checks.yml`**: both path lists have the journey suite and its docs, and its header names the journeys' narration.
- `docs/github/workflows.md` and `docs/github/naming-convention.md` got both workflows and both environments in commit 5.

Nothing ran on GitHub. The implementer of commit 5 and the later reviewers and fixers ran the scripts of the steps on their own:

- the check of the inputs, over 8 combinations at commit 5;
- `Run`, with a stub `dotnet`;
- the summary step, on samples of `results.jsonl`;
- the deletion, on a sample tree;
- the lookup of the pinned images;
- the readiness addresses, against the lead's local platform;
- the masking of the third round, on sample files.

| Deviation | Reason |
|---|---|
| The images of the Cosmos DB vNext emulator and of Lowkey Vault are read at run time from `CosmosTestEmulator.cs` and `LowkeyVaultTestContainer.cs`. A missing pin fails the step with `::error::The pinned images were not found: the vNext image with its digest in …, Lowkey Vault in ….` | The job runs what the suites run. Without `\|\| true` after the lookups, `bash -eo pipefail` ended the step before its error line (review of commit 5, F1) |
| Azurite runs with the Aspire host's arguments (`--disableProductStyleUrl`, `--skipApiVersionCheck`) | 3.35.0, the spec's tag, is the tag of `Aspire.Hosting.Azure.Storage` 13.6.4, and no test pins Azurite |
| The emulators listen on 127.0.0.1 only | Nothing outside the job needs them |
| Azure Functions Core Tools 4.15.2 is installed from npm | The spec names `func start` and no version. 4.15.2 is the version on the implementer's machine; 4.17.0 was the newest on npm |
| The admin UI's dev server runs with an empty `VITE_SENTRY_DSN` and `VITE_POSTHOG_PROJECT_TOKEN` | A CI run would only send noise. The spec does not name it |
| A step `Local platform – no error reporting` removes `Sentry:Dsn` from the job's `local.settings.json` and `logging.sentryDsn` from its `app.config.json` with `jq`, before the seed, and fails when `sentry.io` is still in either file. The committed files did not change | Commit 5 left the DSNs of the API and of DbCreator on, so the job's Debug API and DbCreator would report their errors to Sentry (security review, N3; an open point of commit 5 and of the lead's notes) |
| A deployed run also reads the optional variables `UITESTS_TARGET_ORGANIZATION`, `_PROJECT`, `_VIEW` and `_EMAIL_DOMAIN` | As `Platform.UI.Admin.AutomationTests.yml` does |
| `api_url` without `target_url` is refused too: `::error::api_url without target_url: set target_url to the admin UI of that API, or leave both empty for the environment's target.` `local_platform` with addresses gives a warning that they are ignored | The spec refuses only `target_url` without `api_url`, but one input with the other address of the environment mixes two deployments either way (review of commit 5, F3) |
| `Run` exports `UITESTS_Output__AriaSnapshots=false` | The public artifact keeps `output.json` because it has no snapshot of a page. Without the variable, a profile could turn the snapshots on (review of commit 5, F5) |
| The masking is a step of its own, `Mask the secrets in the results`, with `if: always()`, before the deletion and the upload. It masks each secret as written, JSON-escaped (`\"` and `\\`, or `\uXXXX` for what System.Text.Json escapes by default: `"`, `&`, `'`, `+`, `<`, `>`, `` ` `` and every character outside ASCII) and XML-escaped. So the passwords reach the `Run` step and this step | The spec puts the masking in `Run`. A cancelled run then skipped it and still uploaded `run.log` and `output.json`, and the escaped forms of a secret were not masked (security review, N1) |
| The comment of the job says that the services of the local platform run beside `Run` as the same user and could read the environment of the test process | The comment said no service sees the secrets (security review, N2) |
| `run-name` shows both `target_url` and `api_url`. The header of the workflow, `docs/github/workflows.md` and the journeys' page say that `prod.42.Platform.Journeys.AutomationTests` needs required reviewers | On the prod environment, whoever starts a run chooses where the pool's passwords are typed and where the machine's key goes; `main` alone does not stop that (security review, S1). The workflow cannot set reviewers, and there is no list of allowed hosts in the code |
| The message's `<n> failed` counts `Failed`, `Timeout` and `Cancelled`. The summary step runs only when `Run` ran and the job was not cancelled | As the library's own summary counts |
| `Run` keeps the block `### Test case management` of the other workflows | As the other workflows do. It writes nothing when no reporter prints an address |
| The checks workflow builds, then runs `dotnet test … --no-build` | One build |
| The comment of `Run` says the admin UI is on `localhost:5173` and the API on `127.0.0.1:7071` | It said both were on 127.0.0.1 (review of commit 5, F2) |

### 12. Docs

The docs commit and its fix do every row of section 12:

| Page | What changed |
|---|---|
| `docs/Platform/Journeys.AutomationTests/automation-tests.md` (new) | Its first section is the rule that the admin suite and the journeys never run against one target at the same time. Then what a journey is; run; configure, with every key, its default and the profiles; the target check and its messages, with the new text of `Validate`; write a journey (`JourneyTest`, the step classes, `Step(n)`, `CleanUpJourneyAsync`, `AddSecret`); the case files and their index; the checks; CI with its inputs, environments and the owner's steps; troubleshooting: a missing password, both suites at once, `Target:ApiBaseUrl` at the admin UI, a closed port, a slow API, `sform` not built, the mock UI, a refused machine, a machine that is not listed, a clean-up that failed more than once, and a pool with no free user |
| `docs/Platform/Journeys.AutomationTests/test-cases.md` | Came with commit 4, because the checks of section 9 read it. Unchanged since |
| The READMEs | New: `src/Platform/UI.Admin.Automation/README.md`, `src/Platform/Cli.Automation/README.md` and `src/Platform/Journeys.AutomationTests/README.md`. The READMEs of `Automation.Shared` and of the two suites say what moved out of them |
| `guide/13-journeys.md` | Rewritten as excerpts: the journey method, `ExpectDocumentAsync`, `CleanUpJourneyAsync`, `SformLocator.RecordedPath`, `JourneyTest.Api`, `BrowserStackSessionLimitAttribute.SessionLimit` and `JourneyLimit`, with a sample of an `http` observation, and the commands of JRN-CFG-01 and of the checks in "Try it". It has no sketch |
| The other pages of the guide | Chapters 01, 03, 04, 05, 06, 09, 11, 12, 14, 15, 16 and the guide's readme: the three suites, the new places of the code, the journeys' checks, the new messages in troubleshooting |
| `GuideExcerpts.cs`, `GuideExcerptTests.cs` | `DonePhases` has 6 and `PhasesToCome` is empty. `Check` and `CheckChapter` take an optional set of the phases to come, and with an empty set the message says `and no phase is to come`. The self tests pass their own set, Phase 7, and the new self test `ASketch_WithNoPhaseToCome_Fails_AndTheJourneysAreDone` covers the empty set |
| `readme.md` (the reference), the package readme of `Runtime` | `Scope.CreateHttpClient`, the kinds `http` and `mcp`, what a call observation reads and keeps, the limits of section 1, and a table of the three shared projects of the Platform |
| `tholistic.md`, `tholistic-plan.md`, `tholistic-contract.md` | The three new projects; row 6 of the roadmap as implemented, with what is left after the merge; "Where the code goes"; the risks, with a row for the pool that the journeys and the admin suite share; in the contract, the kinds `http` and `mcp` as they are built in .NET |
| The pages of the admin and CLI suites, `docs/Platform/development.md`, the help of `Record-Tests.ps1` | The new places of the files, the rule about one suite at a time, the shared concurrency group, `SourceFolders`, the folders of the checks, the messages of `SformLocator`; the commands of the journeys and the CLI suite against the local platform, and the Aspire resources; in the help, the changed code of `UI.Admin.Automation` |
| `docs/github/naming-convention.md` | Four workflows that it lacked from before the phase |
| `CLAUDE.md` | The rows of `UI.Admin.Automation`, `Cli.Automation` and `Journeys.AutomationTests`, and what moved out of the rows of the admin suite, the CLI suite and `Automation.Shared`; the journeys' commands; the journey suite in the exception of the testing rules; both journey workflows and the changed paths of the admin checks; the entry of `Runtime`; "three automation suites" |

| Deviation | Reason |
|---|---|
| Chapter 13 quotes neither `TestScope.CreateHttpClient` nor the head of the class `JourneyTest`. The excerpt of `JourneyTest.Api`, the call of `CreateHttpClient`, with the sample of an `http` observation stands for both. The chapter states `[Category]` and `[ParallelLimiter<JourneyLimit>]` of the class in prose, and `JourneyClassTests` checks that every journey derives from it | An excerpt quotes a whole declaration as Roslyn gives it. `CreateHttpClient` has a second, internal declaration, and the check refuses a name with two declarations. The whole class has 116 lines. The review of the docs asked for both (F8), and its fixer rejected it for these reasons |
| The sample of `output.json` is a `text` fence, marked as shortened | A `json` fence would need an excerpt marker, and an output model is not source code |
| Chapter 13 has a section the spec does not name, "Calls of the API as observations", between "The shared page objects and runner" and "Limits on sessions" | Every heading the spec names stays |
| The example of the admin suite's project file in chapter 01 also lists the references of `Reporting.Repository` and `UI.Admin.Automation` | The example shows the file as it is. The phase added both references |
| Chapters 05, 11 and 12 say "every suite" where they said "both suites". Chapter 11 changed in the fix of the docs | Three suites now share what these pages describe, such as `OrganizationSteps`, and the comparison of plans under `dotnet test --solution` reaches every suite |
| `naming-convention.md` got four workflows from before the phase: `Platform.UI.Admin.AutomationTests-checks`, `Platform.UI.Admin.Recordings`, `Platform.UI.Admin.Recordings-check` and `Platform.Cli.Recordings` | Its table "Current workflows" lacked them |
| The fix of the docs also changed the header comment of `ObservingHttpHandler.cs` | One wording, in chapters 09 and 13, the reference, the runtime's package readme, the contract, the journeys' page, `CLAUDE.md` and the handler's comment, for what a call observation reads and keeps: the body of a request only for a `POST` of `application/json`, and no header value but the answer's content type (review of the docs, F4) |
| The links to this review came with this commit, in row 6 of the roadmap in `tholistic.md` and in the row "6. Journeys" of `tholistic-plan.md`. The docs commit had them, and the fix of its review removed them | They were broken until this review existed (review of the docs, F6) |
| The spec names this review `reviews/2026-12-21 Phase 6 of tHolistic, Journeys.md`, "dated by its day". It is dated 2026-12-22 | That is the day it was written |

### 13. Tests

Where each item of section 13 is:

| Section 13 | Test |
|---|---|
| `Runtime`: a JSON body, a text body, a body that does not parse; a binary body and a body over 1 MiB are not kept, and the caller reads both from a stream that cannot seek | `Json_IsKeptAsJson_TextAsItsLines_AndABodyThatDoesNotParse_AsText`, `ABinaryBody_AndABodyOverOneMebibyte_AreNotKept_AndTheCallerReadsBoth_FromAStreamThatCannotSeek` |
| The name, and ` #2` for a second call | `Name_IsTheMethodAndThePathBelowTheBaseAddress_Unescaped_WithoutTheQuery_WithThePlaceholders`, which also has an address outside the base with user info and a port |
| No header value, query or request body; a secret of `AddSecret` | `NoHeaderValue_NoQuery_AndNoRequestBody_AreKept_AndASecretOfAnAnswer_IsHidden_AlsoWhenItCameLater` |
| A transport failure; a broken observer | `ATransportFailure_IsObserved_AndThrownAgain`, `AFailureOfTheObserver_IsTheErrorOfItsObservation_WithTheContentType_AndTheCallGoesOn`, and five tests of a body that breaks, cannot be decoded or is cancelled ([section 1](#1-the-observers-of-http-and-mcp-runtime)) |
| The caller reads the whole answer | `TheCaller_ReadsTheWholeAnswer_AfterTheObserver` |
| MCP: `initialize`, `tools/list`, `tools/call`; a charset; ids as a number and as a string; a stream with a notification before the answer; `rpcError`; a notification and a client's answer; a stream without the answer; a 401; an ordinary JSON `POST` | `McpCalls_AreNamedByTheMethodAndTheTool_AndKeepTheirResult_WithoutTheArguments`, `AnEventStream_IsReadToItsEnd_ForTheMessageWithTheRequestsId_ComparedAsJson`, `AnErrorOfJsonRpc_IsTheRpcError`, `ANotification_ARequestWithANullId_AndAnAnswerOfTheClient_AreNotObserved`, `AStreamThatEndsWithoutTheAnswer_IsAnError`, `AnAnswerWithoutAMessageOfJsonRpc_KeepsItsBody_AsAnHttpCallDoes`, `AnOrdinaryJsonPost_AndJsonRpcThatIsNotJson_AreCallsOfKindHttp` |
| A `GET` with an event stream and `ResponseHeadersRead` | `TheEventStreamOfAGet_PassesThroughUnread_AndTheCallReturnsBeforeItEnds` |
| The client before the begin, after the end and with a relative address; the disposal; `Output:Enabled` off; a call after `CompleteStepsAsync` | `CreateHttpClient_NeedsAnAbsoluteHttpAddress_AndAScopeThatHasBegun_AndNotEnded`, `TheScope_DisposesItsClients_AtItsEnd_AndACallAfterTheLastStep_IsNotObserved_WithoutAWarning`, `TheScope_DisposesItsClients_AlsoWithoutEndAsync`, `NothingIsObserved_WithOutputOff_NorInAScopeThatIsNotRecorded_AndTheClientWorks` |
| Beyond the list | `TwoCallsAtOnce_GoToTheStepThatIsOpen_WhenTheirAnswerWasRead`, `ASynchronousSend_IsRefused_AlsoWithOutputOff_AndReachesNoServer`, and `OutputModelTests.ObserveCall_KeepsItsKind_AndBuildAppliesTheRulesToEveryOtherMember` |
| `Automation.Shared/test`: `ConfigurationApiStepsTests` | 8 tests: the escaped address with the header `ApiKey` and `Content` returned, `Content` without a parent, a 404 with the path, the status and the body, an answer without an object in `Content`, and the first 500 characters of a long body |
| The CLI suite's self tests, on a real scope over the `StubApi` | `SelfTests/SelfTestScope.cs` starts an `AutomationSession` on the suite's `testsettings.json`, with the `StubApi` as `Target:BaseUrl`, the sign-in `None` and the artifacts in a temporary folder; no user is leased and no browser starts. `SformSessionSelfTests`: `ARun_IsAttached_AndObserved`, `TwoRunsOfAMachine_HaveTwoHomes_ThatTheCleanUpRemoves`, `TheWorkingDirectory_IsRemovedAfterAPass`, `TheWorkingDirectory_IsKeptAfterAFailure_WithTheListOfItsFiles`. `ConfigurationExportStepsSelfTests`: `Export_RunsTheCommandAsTheMachine_AndReturnsTheDocument`, `AnExport_ThatEndsWithAnotherCode_FailsWithItsOutput`, `AFile_ThatIsNoJsonObject_FailsWithItsName` |
| The suites | The checks of [section 9](#9-the-checks-that-need-no-target). The existing self tests, coverage checks, checks and narration tests kept their number; the new tests are the ones of this table and of section 9, and the self test of `GuideExcerptTests` |

**The live runs.** All of them ran with `UITESTS_PROFILE=dev`, with the filter `/**[Category=Journey]` unless the table names another, against the local platform: the Debug API on `127.0.0.1:7071` with `DEV_AUTH`, the admin UI on `localhost:5173` against AuthKit staging, and the vNext emulator seeded by DbCreator with `stagingSeed__enabled=true`. Every machine of a passed run was deleted by the clean-up. The disposable projects stay, by design.

| Run | Who and when | What | Result |
|---|---|---|---|
| `20261222-061605-641r` | The implementer of commit 4 | JRN-CFG-01 | Passed. `output.json` has the two exports (exit 0) and the `GET` of the resolved configuration (200, the saved document). No match of `2s\.[A-Za-z0-9_-]+\.` in the artifacts. The project's list of machines is `[]` |
| `20261222-061731-w0kx` | The same | JRN-CFG-01 again | Passed, the same. The homes and the working directory below `%TEMP%/sform-automation/<run id>` are gone |
| `20261222-061811-vwbi` | The same | `Target:ApiBaseUrl` on the closed port 7999 | Exit 2. The journey failed at once (0 ms) with the message of the target check |
| `20261222-061909-4waz` | The same | Step 6 expecting `timeout` 30, by hand, then restored | Failed in step 6 with both documents. The machine is gone, and the kept working directory's `work-files.txt` lists `first.json` and `second.json`. `failure.png` shows the machines page after the toast of the deletion, and no dialog with the key. The reviewer of commit 4 read these artifacts: no key in the screenshot or the text files, and the key in `trace.zip`, which the spec accepts and the workflow deletes before the upload |
| `20261222-062743-ajxd` | The reviewer of commit 4 | JRN-CFG-01 | Passed in about 61 s. The plan has the category `Journey` and the limiter `JourneyLimit` with the limit 1. No key in the artifacts, the `sform-<n>.txt` files or TUnit's HTML report. The machine is gone |
| No id | The same | The closed port; `Target:ApiBaseUrl=http://localhost:5173/api` with the filter `/*/*/JourneyClassTests/*` | The closed port: exit 2, the check's message. The admin UI's address: the target check passed in 10.2 s, which is finding S1 |
| `20261222-064556-uxmi` | The fixer of commit 4 | `Target:ApiBaseUrl=http://localhost:5173/api` | Exit 2 in the target check, before any journey made a project: `… gave 200 with text/html, not the API's auth configuration. Set it to the Storyteller API that the admin UI at Target:BaseUrl calls, with /api, e.g. http://127.0.0.1:7071/api.` |
| `20261222-064616-1bl0` | The same | JRN-CFG-01 | Passed; the target check took 7.7 s and the journey 22.9 s. `Modified.By.Id` is `<account>`. No key in the artifacts. The machine is gone |
| `20261222-065325-a5uy`, `20261222-065427-wq08` | The lead, at `fix(ci): address the review of the journey workflows (424-433)` | JRN-CFG-01 twice in a row | Both passed, in about 1 minute each. `output.json`: step 3 the export of `<rst-1>`; step 4 `GET /v1/<organization>/<disposable-project>/default/configuration/<rst-1>/resolved`, kind `http`, 200, the saved document, with `Modified.By.Id` `<account>` and `Name` `<user>`; step 6 the second export. No key in the artifacts the lead read. The machine was deleted |
| No id | The lead | `UITESTS_Target__ApiBaseUrl=http://127.0.0.1:7999/api` | Exit 2: `Target:ApiBaseUrl 'http://127.0.0.1:7999/api' does not answer as the Storyteller API: GET v1/auth/configuration gave the error No connection could be made because the target machine actively refused it. (127.0.0.1:7999). Set it to the Storyteller API that the admin UI at Target:BaseUrl calls, with /api, e.g. http://127.0.0.1:7071/api.` |
| `20261222-065637-rzkk` | The lead | Step 6 compared with the first document, by hand, then restored (`git diff` empty, built again) | Failed in 18.8 s with `sform's second export has {"greeting":"Grüezi & \"welcome\"","timeout":45}, and the admin UI saved {…"timeout":30}`. `failure.png` shows the machines page with "No machine access" and the toast "Machine b699f31c-… deleted", and no dialog with a key. `work-files.txt` lists `first.json` and `second.json` |
| `20261222-074526-8ir9` | The fixer of the third round, after its three commits | JRN-CFG-01 | Exit 0 in 27 s: `1 passed, 0 failed, 0 skipped, 0 blocked, 0 warning(s)`, the target check in 10.9 s. The clean-up, with the check that the machine is listed and its deletion, did not throw |

**A product observation.** In `failure.png` of runs `4waz` and `rzkk`, the delete dialog of the machine fades out with the title "Delete undefined?". The admin UI clears the machine's name before the dialog has closed. It is cosmetic, and the journey is not affected.

**Not run**, as far as the reports show: a journey whose own clean-up fails; a run with the `recording` profile; the Aspire resource; a Release build of the journey suite, which the workflow makes. In run `8ir9` the deletion of the machine was not checked against the API on its own.

**The recordings of the admin suite.** I ran the selection over the whole phase, with the commit before it as the base, at the docs fix, run `20261222-084006-fojs`:

```
RECORDING_SELECTION=Changed RECORDING_BASE=df45dbee8 RECORDING_OUTPUT=<scratch>/selection-phase6.json dotnet test --project src/Platform/UI.Admin.AutomationTests/src --no-build --treenode-filter "/*/*/RecordingSelectionUpdate/*"
```

- `"tests": []`: no test to record, as the spec expects.
- `"unused"`: `ConfigurationApiSteps` with `Escape`, `Failure`, `ReadResolvedAsync` and `ShownBody`; `PlatformAutomationSetup.ScenarioPattern` and `PlatformAutomationSetup.Validate`; `PlatformTarget.ScenarioPattern` and `PlatformTarget.ValidateAdminUi`. These are changed declarations that no admin test reaches: the journeys' read of the API, and the checks that moved into `ValidateAdminUi`.

The implementer of commit 4 had the same result for that commit alone, with the move's fix as the base. The move's selections are in [section 3](#3-the-two-shared-projects).

**Done when.** The spec's conditions:

- No suite references another suite: yes, checked by the reviewer of the move, and the project files of [section 3](#3-the-two-shared-projects) show it.
- The plan of each suite is the same before and after the move: yes ([section 3](#3-the-two-shared-projects)).
- JRN-CFG-01 passes against the local platform: yes, in every run that was meant to pass, the last one `8ir9` on the final code.
- Chapter 13 has no sketch: yes, the guide has 0 sketches.
- The target-free checks pass in the pull request: left for the pull request.

## Reviews

The findings of each review, and what became of them.

**First round**, the observers and the move:

- The observers: F1 (should), the user info of an address outside the base in the name; F2, a synchronous `Send` that was not observed; F3, missing tests; F4, `contentType` lost when the decoding failed; F5, comments. All were fixed.
- The preparation and the move: three nits, N1 to N3, the comments, a skip message and rows of `workflows.md` that named the old places. All were fixed after the move.

**Second round**, the journey suite and the workflows:

- The suite: S1 (should), the target check passed with the admin UI as the API; N1, the working directory after a failed clean-up of the journey; N2, a class directly in `Tests/`; N3, the account id in `output.json`; N4, a comment of `SformSession`. All were fixed.
- The workflows: F1 (should), the error of a missing pin that never printed; F2, a comment; F3, `api_url` alone; F4, the header and row of the admin checks; F5, `Output:AriaSnapshots` not forced off. All were fixed.

**Third round**, three reviews of the whole phase, each with a lens of its own:

- Correctness: C1 (should), the transport failures that the observer swallowed; nits C2 to C7. All were fixed. C3 was fixed by the documentation of the limits only.
- Security: S1 (should), the addresses of a run by hand on the prod environment. It was fixed in part, by `run-name` and the docs; the required reviewers are the owner's step. Nits N1 to N4 were fixed.
- Conformance: R6C-1 and R6C-2 (should), the journey without a case and the missing `.gitignore`, and the nit R6C-3, were fixed. The nit R6C-4, the two broken links to the journeys' page, was rejected for the fixes, because the docs commit adds the page. The link probe found these 2 broken links then, and 0 after the docs fix.

**The docs** had a review of their own. It had nine findings, F1 to F9. F1 to F7 and F9 were fixed in 12 files; F4, the wording of what a call observation keeps, also in the header of `ObservingHttpHandler.cs`, and F6 removed the two links to this review, which did not exist yet. F8, two more excerpts in chapter 13, was rejected ([section 12](#12-docs)).

## Left for the pull request and after the merge

| Run or step | When and how | Expected |
|---|---|---|
| The journeys' checks | In the pull request: `Platform.Journeys.AutomationTests-checks.yml` | It builds the suite with `sform` and runs the category `Checks`, which passed locally: 53 tests, beside the skipped journey |
| The admin suite's checks and the CLI suite's unit tests | In the pull request: `Platform.UI.Admin.AutomationTests-checks.yml` and `Platform.Cli.UnitTests.yml` | 117 checks and narration tests, with `JourneyNarrationTests`; the CLI suite's 143 self tests and coverage checks |
| The environment of the local platform | After the merge, the owner, steps 1 and 2 of [section 11 of the spec](../2026-12-21%20Journeys.md#11-ci): create `test.42.Platform.Journeys.AutomationTests`, restrict it to `main`, and add `UITESTS_USER_0_PASSWORD` to `UITESTS_USER_7_PASSWORD` in the order of the pool | The workflow can start |
| The first run in CI | Step 3: `gh workflow run Platform.Journeys.AutomationTests.yml -f local_platform=true` | JRN-CFG-01 passes, and the summary says `1 of 1 journeys passed.` This is the roadmap's "The first journey runs in CI". The job has never run on GitHub, so this run is also the first of the emulators' step, the install of Core Tools from npm, `func start` and `npm run dev` on a runner, the sign-ins to AuthKit staging from it, and the steps of masking and of no error reporting |
| The Sentry DSNs | In that run | The step `Local platform – no error reporting` passes, so neither the API nor DbCreator reports to Sentry. The committed `local.settings.json` of the API and `app.config.json` of DbCreator keep their DSNs, so a local run reports to Sentry as before the phase |
| The environment of a deployed target | Step 4, once a deployed target exists: create `prod.42.Platform.Journeys.AutomationTests` with the variables `UITESTS_TARGET_BASE_URL` and `UITESTS_TARGET_API_URL`, restrict it to `main`, and give it required reviewers | A reviewer reads both addresses in the run's name before the passwords and the machine's key go to them |
| "Delete undefined?" | A fix in the admin UI, outside this phase | The delete dialog keeps the machine's name until it has closed |

Seen during the phase and not changed:

- Older than the phase: `Platform.Cli.AutomationTests.yml` masks the results in its `Run` step only, as the journey workflow did before the third round.
- Older than the phase: `Platform.UI.Admin.AutomationTests.yml` sends the secrets of its prod environment to a `target_url` given by hand, the pattern of finding S1.
- Older than the phase: `actionlint` finds `actions/checkout@v3` in `Docs.42for.net.yml:22`, SC2016 in `Platform.GitHubAction-release.yml:97` and SC2086 in `Platform.Storyteller.CosmosDb.yml:143`.
- Left by the move: the CLI suite keeps `AllowUnsafeBlocks`, which only the moved code needed ([section 3](#3-the-two-shared-projects)). A later change can remove it.

The spec's [Later](../2026-12-21%20Journeys.md#later) list stays open:

- the first journey over MCP, with a sign-in of its own;
- a user of `sform` in a journey, once the device code has run against the real AuthKit;
- a journey about a refusal, which needs an API in Release;
- a pool of its own for the journeys;
- the runs of `sform` in the video of a journey, and published recordings of journeys;
- a trigger on pull requests, after the first runs in CI;
- a clean-up of old disposable projects, once the API can delete a project.
