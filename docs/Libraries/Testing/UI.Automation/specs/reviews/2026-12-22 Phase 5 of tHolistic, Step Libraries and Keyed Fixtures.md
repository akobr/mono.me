# Phase 5 of tHolistic: Step Libraries and Keyed Fixtures

Linear: [424-433](https://linear.app/424fun/issue/424-433/tholistic-phases-4-to-6-the-plan-of-a-run-step-libraries-with-keyed).

## Overview

Phase 5 is the fifth phase of the [tHolistic roadmap](../../tholistic-plan.md#roadmap) and part 4 of [tHolistic: Phases 4 to 6](../2026-12-21%20tHolistic%20Phases%204%20to%206.md). It executes the spec [Step Libraries and Keyed Fixtures](../2026-12-21%20Step%20Libraries%20and%20Keyed%20Fixtures.md).

- **One step class.** Both suites now create their disposable projects through `OrganizationSteps` in `Automation.Shared`. So the rule, its message and the report's property `disposableProject` exist once, and the property has one form, `<organization>.<project>`.
- **A check.** `StepClassTests` in the admin suite refuses a call of `Step` or `StepAsync` in a step class.
- **Shared fixtures.** A setup that tests only read is shared by a key. `SharedFixture` of `Runtime.TUnit` sets it up once per run through `AutomationSession.SetUpSharedAsync`, in a scope of its own with a leased user. When the set-up fails, every test that reads the fixture fails with one `SharedFixtureException`, and none runs again.
- **The first fixture.** `annotation-queries` is one view with 16 annotations. The CLI suite's cases 251 to 255 read it, in a class of their own, `AnnotationQueryTests`.
- **The plan and the guide.** The plan of a run lists the fixtures of each test. Chapter 12 of the guide shows the code by excerpts.

Two implementers worked at the same time:

- (a) did sections 1 to 3 and 8 on `wip/424-433-p5a`.
- (b) did sections 4 to 7 on `wip/424-433-p5b`.

(b)'s commits were then rebased onto (a)'s. There was no conflict, and every patch stayed identical. This review calls the result, at `0061caf8b`, the combined branch.

The code is in nine commits:

| Commit | What |
|---|---|
| `31a5ef6d0` | The step class and the helpers |
| `72fd79171` | The check |
| `cf4f88b40` | The set-up |
| `7130759e7` | The base class and the rules |
| `53c6b653a` | The plan |
| `947b16098` | The integration tests |
| `feb33a3f3` | The runner options and the lease rule of the CLI suite |
| `a77ed7304` | The move of the five cases |
| `0061caf8b` | The fixture |

Together they change 59 files: 31 are new, and the commits add 2,609 lines and remove 374. The docs commit `b1090a548` changes 23 files.

Nothing ran against a target. The CLI suite has no pool passwords on this machine, and this review's own runs did not use the mock UI. What needs a target, the mock UI, Testiny or the merge is in [Left for the pull request and after the merge](#left-for-the-pull-request-and-after-the-merge).

| Run | Result |
|---|---|
| `dotnet test --project src/Platform/Automation.Shared/test` | 62 passed, 0 failed: at both commits of (a), on the combined branch and before the docs commit. It was 57 before the phase; `OrganizationStepsTests` adds 5 |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test` | 759 passed, 0 failed, on the combined branch. It was 746 before the phase, 756 after `cf4f88b40` (10 in `SharedSetUpTests`) and 759 after `53c6b653a` (3 in `Planning/`) |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/test` | 83 passed, 0 failed, on the combined branch. It was 82 after `7130759e7` (10 new tests) and 83 after `53c6b653a` (1 new test) |
| `dotnet test --project src/Libraries/Testing/UI.Automation.Runtime.TUnit/testint` | 4 passed, 0 failed: at `947b16098` and on the combined branch |
| `dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)\|(Category=Coverage)]"` | 136 passed, 0 failed: on the combined branch and before the docs commit. It was 130 before the phase and stayed 130 up to `a77ed7304`. At `0061caf8b` it is 136: 2 in `SharedFixtureSelfTests` and 4 in `QueryAnnotationsSelfTests` |
| `dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)\|(Category=Narration)]"` | 111 passed, 0 failed: on the combined branch and before the docs commit. It was 105 before the phase. On (a)'s branch it was 110 at `72fd79171` (5 in `StepClassTests`). On (b)'s branch it was 106 at the commit that is now `0061caf8b` (1 in `SharedFixtureTests`). After the docs commit, `GuideExcerptTests` prints "17 chapters, 148 excerpts, 2 sketches": 6 excerpts more and 3 sketches fewer than before it. The 2 sketches are chapter 13's, for Phase 6. `GuideLinkTests` reads 746 relative links |
| `npm test` in `docs/42for.net` | 70 passed, 0 failed, on the combined branch. No file of the player changed |
| `actionlint` 1.7.12 on `Platform.UI.Admin.AutomationTests-checks.yml` | No finding, exit 0: on the combined branch, and after the docs commit, which changed the workflow's header |
| A check of the relative links of `docs/` (a script outside the repository) | 0 broken: 114 pages and 1,388 links on the combined branch; 1,428 links after the docs commit |
| The runs without a target of spec section 10 | [Section 10](#10-tests) |

## What Was Done

### 1. Step classes (`Automation.Shared`)

The new folder is `src/Platform/Automation.Shared/src/Steps/`, namespace `_42.Platform.Automation.Shared.Steps`. It holds `IProjectCreator.cs`, `DisposableProject.cs` and `OrganizationSteps.cs`, with the members of the spec.

`CreateDisposableProjectAsync(name, cancellationToken)` does four things in order:

1. It checks the Owner role. Without it, it throws the admin suite's message.
2. It calls the surface, and lets the surface's exception pass unchanged.
3. It writes `scope.Properties[DisposableProjectProperty] = project.Key`.
4. It sets the placeholder `disposable-project` to the bare name.

The project's references did not change, so it has no test engine.

| Deviation | Reason |
|---|---|
| The method also refuses an empty or blank name (`ArgumentException.ThrowIfNullOrWhiteSpace`), and the constructor checks its arguments for `null` | The spec names neither. The code around it checks its arguments |
| The name of the placeholder is a private constant, `DisposableProjectPlaceholder` | The public surface stays the spec's, with only `DisposableProjectProperty` |
| The placeholder `<disposable-project>` is set after the creation, which is step 4 of the spec. Both old helpers set it before the creation | The output model applies the placeholders when it is built, so a test that passes ends the same. Only when the creation fails does the generated name stay `<prj-n>` in that test's output |

### 2. The suites' helpers over the steps

**The admin suite**

- The new `src/Platform/UI.Admin.AutomationTests/src/Pages/OverviewProjectCreator.cs` holds the old creation steps, unchanged.
- `PlatformTest.CreateDisposableProjectAsync` is now the spec's four lines. It keeps its signature, so no test method changed.
- The excerpt of chapter 05 changed in the same commit.

**The CLI suite**

- The private nested class `SformProjectCreator(CliTest test) : IProjectCreator` in `CliTest.Projects.cs` holds the dialogue in the pseudo terminal and `Home.ResetDefaultProject()`, unchanged.
- `CliTest.CreateDisposableProjectAsync` calls the step with `CliData.ProjectName()` and adds `project.Key` to `ownProjects`. It calls `UseProject` when `actInIt` is true, and returns the key.
- `AccessPointTests` (case 295) keeps its own creation, because the creation is what it tests. It takes only `OrganizationSteps.DisposableProjectProperty`.

| Deviation | Reason |
|---|---|
| `OverviewProjectCreator` also checks that the organization and the project are not empty, and it builds the overview over `routes with { Organization = organization }` | The organization it gets is `Target:Organization`, so the behaviour is the same |
| The CLI suite's message for a user who is not an Owner is now the admin suite's message. It no longer ends with `(every P case of the catalogue is an Owner case)` | Section 1 gives the step the admin suite's message. Only chapter 12 quoted the old text, and the docs commit rewrote it |
| The private constant `PlatformTest.OwnerRole` (`PlatformTest.Roles.cs`) is removed | The helper was its only user. The selection of the whole branch lists it as unused (section 8) |

### 3. The check: a step class never calls `Step`

The new files are in `src/Platform/UI.Admin.AutomationTests/src/Checks/`:

- `StepClassCall.cs`.
- `StepClassCheck.cs`, with `Read` and `Parse`. It reads Roslyn's syntax only and leaves out `bin/` and `obj/`.
- `StepClassTests.cs`, in the category `Checks`, `[Unreported]`, and skipped outside the repository.

The check reads `src/Platform/Automation.Shared/src`, `src/Platform/UI.Admin.AutomationTests/src` and `src/Platform/Cli.AutomationTests/src`.

- **A step class** is every type of a file below a folder named `Steps`, and every type whose name ends in `Steps`.
- **Refused:** a call of `Step` or `StepAsync`, with or without a receiver. A generic call and a call after `?.` count too.
- **Not a call:** a comment, a string and a `nameof`.
- **The message** is the spec's.

No step class calls `Step` today. That includes the admin suite's `Tests/Configurations/ConfigurationSteps.cs`.

| Deviation | Reason |
|---|---|
| The rule of the name takes every type declaration, so a record, a struct or an interface counts too, not only a class. A call in a type nested in a step class counts as well, and `StepClassCall.Class` names the containing types, such as `SampleTests.LocalSteps` | Otherwise a nested helper would be a way around the rule |
| The text of the message is built in `StepClassTests` | `RegexOptionsTests` builds its own message the same way |

### 4. A fixture's set-up in a scope of its own (`Runtime`)

- **The exception.** The new `src/Libraries/Testing/UI.Automation.Runtime/src/SharedFixtureException.cs` has `IsBlocking`. `AutomationOutcomes.IsBlocking` also returns true for `SharedFixtureException { IsBlocking: true }`. The excerpt of chapter 16 changed in the same commit.
- **The new method** `AutomationSession.SetUpSharedAsync(fixture, user, limit, setUp, cancellationToken)` follows the spec's order:
  1. It opens a scope with `Browser`, `SignedIn` and `Record` off.
  2. It runs the set-up under a token that ends with the run, or after the limit on the session's `TimeProvider`.
  3. It ends the scope without a report, which returns the user.
  4. It calls `BrowserProvider.TestCompleted`.
- **A cancellation of the run** is thrown as it is.
- **Any other failure** becomes one `SharedFixtureException` with the spec's message:
  - its reason and target go through the scope's `Redact`;
  - it keeps the inner exception only when `Redact` leaves its text as it is;
  - when the limit ended the set-up, the reason is `TimeoutException: the set-up did not end within <n> s`.
- **A success** logs `The shared fixture '<key>' was set up in <s> s with <user>.`
- **The target check** shares the private `RunUnreportedAsync` with the set-up. Its texts did not change, and `TargetCheckTests` passes unchanged. Each caller names its scope for the warning of a browser provider that throws at the end: `the target check`, as before, or `the shared fixture '<key>'`. It now also redacts what its own runs registered with `AddSecret`.

| Deviation | Reason |
|---|---|
| The message says `Its <files> are in <folder>.` also for one file | This is the target check's wording, which the spec's example follows |

### 5. The base class of a fixture (`Runtime.TUnit`)

There are two new files:

- `SharedFixture.cs` holds `IAsyncInitializer`, `IKeyedDataSource`, `Key`, `RequiredUser`, `SetUpLimit` (5 minutes), `InitializeAsync`, the internal `IdentityOf` and the abstract `SetUpAsync`.
- `SharedFixtureRules.cs` holds `Check(Assembly)` and `KeysOf(Type)`, which read the attributes through `CustomAttributeData`. The messages are the spec's.

`InitializeAsync` returns at once when there is no session. Without a key it throws a `SharedFixtureException` that is not blocking.

`RetryPolicy.ShouldRetry` never retries a `SharedFixtureException`, and the excerpt of chapter 06 changed in the same commit. `TestOutcomeMapper` did not change.

Each suite runs `Check` as a test without a target: `Checks/SharedFixtureTests.cs` in the admin suite, and `SelfTests/SharedFixtureSelfTests.cs` in the CLI suite.

| Deviation | Reason |
|---|---|
| The spec's comment on `SharedFixture` is kept word for word. Lines are added for the return without a session and for the error without a key | Those two early exits have no other comment |

### 6. The first fixture: `annotation-queries` (the CLI suite)

**`feb33a3f3`** makes three small changes first:

- `SformRunnerOptions` is a `sealed record` with the factory `For(scope, baseUrl, workingDirectory, cancellationToken)`. `CliTargetCheck`, `CliTest.CreateRunner` and the fixture use it.
- The rule of `CliTest.WithoutFeatureUsers` moves to `CliFeatures.WithoutFeatureUsers(UserRequirement)`.
- The guard of `ArrangeAsAsync` becomes the method `RequireTargetProject(what)` in `CliTest.Roles.cs`, with the same message: `The test <what> in the project of its role, …`.

**`a77ed7304`** moves cases 251 to 255 unchanged to `Tests/Annotations/AnnotationQueryTests.cs`. It is a commit of its own, so the move shows apart from the change.

- The catalogue gets the heading ``### List and Query: Queries (`AnnotationQueryTests`)``, with the cases' rows and notes.
- `AnnotationListTests` keeps 235, 256 and 257. `ArrangeExecutionsAsync` and `ExecutionTree` are removed.

**`0061caf8b`** adds the fixture:

- `Fixtures/QueryAnnotations.cs` has 16 keys from 11 generated parts, ancestors first, and 27 placeholders.
- `Fixtures/AnnotationQueriesFixture.cs` has `SharedKey` `annotation-queries`, `View` and `Annotations`. It leases an Editor without a user feature, and its `SetUpAsync` follows the spec's order.
- The five tests take the property `Queries` and the private `ReadQueries()`. `ReadQueries()` acts in the shared view, and registers `<queries-view>` and the 27 names.
- The tests used to arrange five views with 29 annotations and five leases.
- Their names, attributes, steps and assertions did not change. They run the same commands over the names of the set.
- Without a target, the five cases are skipped with the reason of every test: `UITESTS_Target__BaseUrl is not configured; see docs/Platform/Cli.AutomationTests/automation-tests.md.`

| Deviation | Reason |
|---|---|
| `CliTargetCheck` now attaches its runs of `sform` without its token | It goes through `SformRunnerOptions.For`. The spec's comment on `For` says that the files are attached without the token. Before, the target check passed its token to the attachment |
| `QueryAnnotationsSelfTests` checks the names of the placeholders by setting them all into a new `PlaceholderMap`. Its `Set` refuses a name that is not a placeholder name | `PlaceholderMap.IsName` is internal to `Runtime` |
| The introduction of `test-cases.md` got its second exception in the docs commit, not in the commit of the move | It is text of section 9 |

### 7. The plan of a run

- `PlannedTest` has the last member `IReadOnlyList<string>? Fixtures = null`.
- `RunPlanFactory.FixturesOf(classType)` fills it from `SharedFixtureRules.KeysOf`, so a test that an attribute skips has it too.
- `RunPlan.Compare` has the part `fixtures` after `dependsOn`, with the text `~ <id>: fixtures none -> annotation-queries`.
- The schema stays `42.ui-automation.plan.v1`, and the committed example `Planning/Fixtures/plan.json` did not change.

| Deviation | Reason |
|---|---|
| The keys are sorted, and a `null` among them refused, in `RunPlan.Canonical`, which `Create` calls, not in the body of `Create`. An empty list is left out of the file | Chapter 11 of the guide quotes the bodies of `Create` and `Compare`, and those stay as they were. Only the comment on `Create` changed |

### 8. The recording selector: what remains

There is no new code, as the spec says.

**(a)'s check.** (a) changed the body of `OrganizationSteps.CreateDisposableProjectAsync` by hand, then ran the selection `Changed` against `HEAD`. (a) then took the change back. The selection had:

- 49 tests, all `shared`, with the reason `uses OrganizationSteps.CreateDisposableProjectAsync`;
- no direct test;
- nothing unused.

These are the 49 tests of the two mock runs of section 10, one to one:

| Area | Tests |
|---|---|
| Settings | 16: `SettingsSecretsPolicyTests` 5, `SettingsSharedTests` 4, `SettingsKeysRecipientsTests` 3, `SettingsPreferencesTests` 2, `SettingsMachineAuthenticationTests` 1, `SettingsProjectTests` 1 |
| KeyValues | 12: `KeyValueLifecycleTests` 4, `KeyValueListTests` 3, `KeyValueSecretTests` 3, `KeyValueImportExportTests` 2 |
| Access | 11: `FederationTests` 5, `MachineCertificateTests` 3, `MemberTests` 2, `MachineTests` 1 |
| Modeling | 4: `ModelingTemplateTests` 2, `ModelingCompareTests` 1, `ModelingSchemaTests` 1 |
| Projects | 2: `ProjectViewTests` 2 |
| Configurations, Graph, Monitoring, Navigation | 1 each: `ConfigurationCreateTests`, `GraphCreateTests`, `MonitorAuditTests`, `NavigationContextSwitcherTests` |

**The whole branch.** I ran the same selection on the combined branch against the base of the phase, run `20261222-023350-btet`:

```
RECORDING_SELECTION=Changed RECORDING_BASE=9150c9f6a dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/RecordingSelectionUpdate/*"
```

- It selects the same 49 tests, all `shared` and none direct.
- Their reason is `uses DisposableProject, DisposableProject.Key, IProjectCreator.CreateProjectAsync, …`.
- It lists the removed `PlatformTest.OwnerRole` as `unused`: a changed declaration that no test reaches.

**What has no user yet.** The CLI suite has no selector, and the admin suite has no fixture. So the path from a fixture's property to its `SetUpAsync` has no user yet.

**The recordings.** 49 tests are more than `Record-Tests.ps1` records at once (`-MaxTests`, 25). No test method changed, so `-DirectOnly` selects none of them. What the videos show does not change. The recordings are left for the pull request and after the merge.

### 9. Docs

The docs commit `b1090a548` does every row of the spec's section:

| Page | What changed |
|---|---|
| `guide/12-step-libraries-and-shared-fixtures.md` | Rewritten, with no "Not built yet" and no sketch:<br>- New excerpts: `OrganizationSteps.CreateDisposableProjectAsync`, `IProjectCreator`, `CliTest.CreateDisposableProjectAsync`, the class `AnnotationQueriesFixture`, the property `AnnotationQueryTests.Queries` and `AnnotationQueryTests.Story_Usages_Combined`. The excerpts of `AuthKitHostedPage.EnterCredentialsAsync` and `RecordingSelector.SourceFolders` stay.<br>- The problem of the step class is the drift of the two copies.<br>- The rules of a fixture say how it signs in and where its failure shows: a scope of its own, not reported, ended before the tests, and the failure in every test that reads it.<br>- "What goes wrong" has the messages of sections 3 to 5, and the 49 recordings of section 8 with how they are recorded.<br>- "Try it" has the commands of the checks, the self tests, the unit tests of `OrganizationSteps` and the integration tests |
| `guide/05-test-data.md` | The step behind both helpers, the one form of `disposableProject`, and a new section "Own data, a shared fixture or a disposable project" with the rule for choosing |
| `guide/06`, `09`, `11`, `14`, `16` | - 06: the `SharedFixtureException` in Retries.<br>- 09: "Shared steps and fixtures" in the selector's section.<br>- 11: the member `fixtures`, its part in the comparison, and the moved cases as five `-` and five `+`.<br>- 14: a row for `Automation.Shared`, and the integration tests in the row of a package.<br>- 16: a fixture that failed, its blocked tests, and the messages of `StepClassTests` and of the rules |
| `guide/readme.md` | Chapter 12 describes Phase 5, and only Phase 6 may have sketches. The contents row no longer says "sketches until Phase 5". In the index, keyed fixtures and step classes point to the reference, and there are three new rows |
| `GuideExcerpts.cs`, `GuideExcerptTests.cs` | `DonePhases = { 1, 2, 3, 4, 5 }` and `PhasesToCome = { 6 }`. The two self tests use Phase 6, and expect `…a phase to come, Phase 6` and `<chapter>:1: Phase 6` |
| `readme.md` (the reference) | - A section "Shared fixtures": the base class, the order of a set-up, the outcomes, the rules, and the rules without a check.<br>- A heading "The Platform's shared code" with the step classes.<br>- The fixture in step 4 of "How a run works", and the line in Retries.<br>- The packages, `tests[].fixtures` and the part of the comparison.<br>- Two limits: a fixture is set up also when its tests are then skipped in `[Before(Test)]`, and a set-up that does not pass its token on runs past the limit |
| The package readmes of `Runtime` and `Runtime.TUnit` | A bullet each |
| `tholistic.md`, `tholistic-plan.md` | - Phase 5 implemented, with the spec, and the sentence about sketches.<br>- The packages.<br>- The mapping's rows of `[Steps]` and of the fixtures, and the projects' rows.<br>- The risk "Step libraries hide what a test does", with its check.<br>- Decision 9 |
| `docs/Platform/Cli.AutomationTests/automation-tests.md`, `test-cases.md` | - A subsection "Shared fixtures" in "Write a test", and the second exception of "one class per sub-folder".<br>- The rows of `ArrangeAsAsync`, `RequireTargetProject` (new) and `CreateDisposableProjectAsync`.<br>- The two self tests.<br>- The catalogue's introduction, with its second exception |
| `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` | The helper over the step. The rule of the step classes after the rule of the regex options, with `StepClassTests` and `SharedFixtureTests` |
| `src/Platform/Automation.Shared/README.md`, `src/Platform/Cli.AutomationTests/README.md` | - `Automation.Shared`: rows for `src/Steps/` and the tests of `OrganizationSteps`, and the rule of a step class.<br>- `Cli.AutomationTests`: a row for `src/Fixtures/`, the helper, the self tests and the second class |
| `docs/github/workflows.md`, the header of `Platform.UI.Admin.AutomationTests-checks.yml`, `CLAUDE.md` | What `Checks` checks: `StepClassTests` and `SharedFixtureTests`. No trigger or step changed. `CLAUDE.md` also has:<br>- the rows of `Automation.Shared/` and `Cli.AutomationTests/`;<br>- the line of the UI.Automation libraries (`SharedFixture`, `SharedFixtureRules`, `SetUpSharedAsync`, the plan's `fixtures`);<br>- the exception for the TUnit project `testint/` |

| Deviation | Reason |
|---|---|
| Chapter 12 shows the CLI suite's helper by an excerpt, and the admin suite's helper by a link to chapter 05, which has its excerpt | No marker of the guide is in it twice. The chapter also shows `IProjectCreator`, which both helpers implement |
| Chapter 12 keeps the excerpt of `AuthKitHostedPage.EnterCredentialsAsync` | It is the first code that both suites shared, and the chapter's precedent |
| Chapter 14 splits the row "A test, a page object or a check of the admin suite, or `Automation.Shared`" into a row of the admin suite and a row of `Automation.Shared` | A change of `Automation.Shared` needs its unit tests and both suites' checks. A change of the admin suite needs only its own |
| Some text outside the spec's list changed: step 4 of the reference's "How a run works", the canonical order in its plan section, decision 9 of the plan, and the row of a package in chapter 14 | Each describes something this phase changed |
| In the docs commit, `tholistic.md` and the roadmap row of `tholistic-plan.md` linked only the spec. The link to this review came in the commit that adds it | No commit links a file it does not have |
| The spec names the review `reviews/2026-12-21 Phase 5 of tHolistic, …`, "with the day it is finished". It is dated 2026-12-22 | That is the day it was finished |
| Chapter 11 still says that no test has a part `model` yet | It is older than this phase, and it is not text of its section 9 |
| The CLI suite's README said 269 cases on two lines. Both now say 271, the total of the catalogue | The phase changed one of the two lines, and the number was wrong there |

### 10. Tests

Where each item of spec section 10 is:

| Spec section 10 | Test |
|---|---|
| `Automation.Shared/test`, `Steps/OrganizationStepsTests.cs` | 5 tests:<br>- an Owner: the order of the calls, the key, the property and the placeholder;<br>- another user: the message, no call and no property;<br>- a surface that throws: its exception and no property;<br>- an empty or blank name, as a theory with two cases.<br>The scope is real, on an `AutomationSession` over `MockFileSystem` with `BrowserProviderStart.OnFirstLease` and a browser factory that throws if it is called |
| `Runtime/test/SharedSetUpTests.cs` | 10 tests:<br>- a set-up that passes;<br>- the message of one that fails;<br>- the secrets of the settings and of `AddSecret` as stars, with the inner exception dropped;<br>- a role that no user has: `IsBlocking`, and the set-up never runs;<br>- the limit, with `FakeTimeProvider`, for a set-up that throws the cancellation and for one that throws anything else;<br>- the cancellation of the run;<br>- a limit that is not positive;<br>- the target check's redaction of `AddSecret`;<br>- `AutomationOutcomes.IsBlocking` with the flag |
| `Runtime/test/Planning/` | - `RunPlanTests.Create_SortsTheFixturesOfATest_AndLeavesOutAnEmptyList`.<br>- In `RunPlanFileTests`: `Read_GivesBackTheFixturesOfATest_AndNoneWithoutTheMember`, and a row with a `null` among the fixtures.<br>- In `RunPlanCompareTests`: the lines `~ t: fixtures none -> annotation-queries` and `~ t: fixtures annotation-queries, views -> annotation-queries` |
| `Runtime.TUnit/test` | - `RetryPolicyTests.ShouldRetry_NeverForASharedFixtureWhoseSetUpFailed_EvenWrapped`.<br>- `TestOutcomeMapperTests.Map_FollowsTheFlagOfASharedFixture_EvenWrapped`.<br>- `RunPlanFactoryTests.FixturesOf_IsTheKeysOfTheSharedFixturesOfTheClass_OrNull`.<br>- `SharedFixtureRulesTests` (8 tests): a clean class; a constructor; a property without the keyed attribute, also of a base class; only concrete test classes; an assembly; `KeysOf`; `IdentityOf`; `InitializeAsync` without a session |
| `Runtime.TUnit/testint` | A TUnit executable in `42.mono.slnx`. It has `[assembly: ReportResults]` and `[assembly: ConfiguredRetry]`. Its `testsettings.json` sets `Target:SignIn` `None`, `Execution:Retries` 1, `Execution:MaxParallelTests` 2 and two pool users.<br>Its four tests start the same executable as a child process over `[Explicit]` samples, with `Target:BaseUrl` `http://localhost:1`:<br>- Two classes with one key and a set-up of half a second: 3 tests pass with one set-up, and `plan.json` names the key at each test.<br>- A set-up that throws: 2 tests fail with its message, at attempt 1.<br>- A role that no user has: the test is blocked.<br>- No target: exit 0, 6 tests skipped, only `plan.json` written, and no set-up |
| The CLI suite, `SelfTest` | - `SharedFixtureSelfTests` (2).<br>- `QueryAnnotationsSelfTests` (4): the 16 keys, each after its ancestors; the same names for the same seed; the placeholders; and, for each case, what its query finds in the set |
| The admin suite, `Checks` | `SharedFixtureTests` (1) and `StepClassTests` (5) |
| By hand, not committed | - (a) put a `StepAsync` in `OrganizationSteps`. `TheStepClasses_OfTheTestCode_NeverNarrate` failed (5 tests, 1 failed) with `src/Platform/Automation.Shared/src/Steps/OrganizationSteps.cs:50: OrganizationSteps calls StepAsync(…). A step class never narrates: …`.<br>- (b) passed a fixture through the constructor of `AnnotationQueryTests`. `SharedFixtureSelfTests` failed with `_42.Platform.Cli.AutomationTests.Tests.Annotations.AnnotationQueryTests: its constructor has parameters. A class argument changes the ids …`.<br>Both files were restored |

**The runs of the spec's table.** These are the runs of the middle column of the spec's table:

| Part | Verified before the merge | Result |
|---|---|---|
| Steps, admin suite | (a) ran this against `npm run dev:mock` on `http://localhost:5174`: `UITESTS_PROFILE=mock dotnet run --no-build --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/**[Category=DisposableProject]"` | - Before the phase (`9150c9f6a`), run `20261222-014147-ylv6`: 49 of 49 passed in 4 min 31.9 s. `disposableProject` was `acme/at-…-prj-…`.<br>- With the content of (a)'s two commits, run `20261222-015213-vc49`: 49 of 49 passed in 4 min 14.0 s. `disposableProject` was `acme.at-…-prj-…` in all 49 results.<br>- In both runs, all 49 `input.json` files name `<disposable-project>`.<br>(b)'s commits change the admin suite only by a check. They also change the runtime's target check, which `TargetCheckTests` covers unchanged. My brief allowed no run on the mock UI, so the run was not repeated on the combined branch. It is the first row of the table below |
| Steps, CLI suite | The unit tests of `OrganizationSteps`; the dialogue moved without a change | 5 of 5 passed (`--filter-class "*OrganizationStepsTests"`), and 62 in the project. `SformProjectCreator` holds the lines of the dialogue as they were |
| The base class and the rules | All of the tests above | All passed (the first table) |
| The first fixture | The self tests, and the CLI suite without a target | - The 6 self tests passed.<br>- `UITESTS_Execution__ComparePlan=<the base plan> dotnet run --project src/Platform/Cli.AutomationTests/src` on the combined branch, run `20261222-023251-kyei`: exit 0, 407 tests, 136 succeeded, 271 skipped and 0 failed.<br>- The five cases are skipped with `UITESTS_Target__BaseUrl is not configured; see docs/Platform/Cli.AutomationTests/automation-tests.md.`<br>- The run folder holds only `plan.json`, so nothing was set up |
| The plan | The comparison of the plans before and after, one per suite, without a target | The base plans come from runs at `9150c9f6a`, kept outside the repository: `20261222-013947-yh4j` (CLI: 401 tests, 130 succeeded, 271 skipped) and `20261222-014048-msll` (admin: 355 tests, 105 succeeded, 250 skipped).<br>- CLI run `kyei` reports "16 change(s)": a `-` for each of the five methods of `AnnotationListTests` (`Story_ContextsAndExecutions`, `Story_Descendants_Listed`, `Story_QueryByName_Filters`, `Story_Tree_Rendered`, `Story_Usages_Combined`), a `+` for the same five of `AnnotationQueryTests`, and a `+` for each of the 4 tests of `QueryAnnotationsSelfTests` and the 2 of `SharedFixtureSelfTests`. Nothing else changed. Its `plan.json` has 407 tests, and `"fixtures": ["annotation-queries"]` only at the five query tests.<br>- Admin run `20261222-023303-u7k9`: exit 0, 361 tests, 111 succeeded, 250 skipped. It reports "6 change(s)": a `+` for `SharedFixtureTests/TheTestClasses_TakeTheirSharedFixturesThroughKeyedProperties` and for each of the 5 tests of `StepClassTests`. No test has fixtures |

Before the rebase, (b) ran the same comparisons at its last commit:

- CLI run `20261222-022813-82sh`: the same 16 changes and 407 tests.
- Admin run `20261222-022853-2hah`: 1 change and 356 tests.

**Done when.** The spec's conditions are met:

- Both suites create their disposable project through `OrganizationSteps`.
- Cases 251 to 255 are in `AnnotationQueryTests`, and read one view that `AnnotationQueriesFixture` creates.
- Without a target, the check of section 3 runs in the admin suite, and the check of section 5 runs in both suites.
- The integration tests of the adapter pass.
- Chapter 12 has no sketch.

The last condition is the pull request: it lists the right column of the spec's table, which is the table below.

**Builds.** Before the docs commit, the builds of both suites had 0 warnings and 0 errors. The implementers report no new warning in a touched or new file.

## Left for the pull request and after the merge

This is the right column of spec section 10's table, and the recordings of section 8, each with its command or step:

| Run or step | When and how | Expected |
|---|---|---|
| The admin suite on the mock with the combined code | Before the merge: `gh workflow run Platform.UI.Admin.AutomationTests.yml --ref <the pull request's branch> -f use_mock_ui=true -f filter='/**[Category=DisposableProject]'` | 49 tests pass, as in (a)'s run against `npm run dev:mock`. Each report names `disposableProject` as `<organization>.<project>` |
| A few of the 49 recordings | In the pull request, after its last change to the tests: `./src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1 -Selection Cases -Cases <a few cases of section 8>`, with its table in the description | The script's table, with the QA reviews |
| The admin suite against a deployed target | After the merge: `gh workflow run Platform.UI.Admin.AutomationTests.yml --ref main -f filter='/**[Category=DisposableProject]'`, with the target of the environment `prod.42.Platform.UI.Admin.AutomationTests` | 49 tests pass, each with `disposableProject` as `<organization>.<project>`. Each project stays in `Target:Organization` |
| The other recordings of the 49 tests | After the merge: `gh workflow run Platform.UI.Admin.Recordings.yml --ref main -f selection=changed -f base=<the commit of main before the merge>` (the workflow runs the script with `-Force`, so the limit of 25 does not apply) | Every test of section 8 is recorded and published with its QA review |
| Steps, CLI suite | After the merge: `gh workflow run Platform.Cli.AutomationTests.yml --ref main -f filter='/**[Category=DisposableProject]'` | Every test of the category passes through `SformProjectCreator`, and its report names `disposableProject` |
| The first fixture against a target | After the merge: `gh workflow run Platform.Cli.AutomationTests.yml --ref main -f filter='/*/*/AnnotationQueryTests/*'` | - One set-up, with the log line `The shared fixture 'annotation-queries' was set up in <s> s with <user>.`<br>- Its runs as `sform-<n>.txt` in `<run>/Fixtures.AnnotationQueriesFixture/annotation-queries/`.<br>- Five passed cases.<br>The limit of 5 minutes stays an estimate until this run |
| The recordings of cases 251 to 255 | After that run: `gh workflow run Platform.Cli.Recordings.yml --ref main -f filter='/*/*/AnnotationQueryTests/*'` | Five sets, published to their Testiny cases with their QA reviews |
| The line `Automated:` of cases 251 to 255 in Testiny | When the pull request is merged, in the preconditions of project `2SC`:<br>- 251: `AnnotationQueryTests.Story_QueryByName_Filters`<br>- 252: `AnnotationQueryTests.Story_Usages_Combined`<br>- 253: `AnnotationQueryTests.Story_ContextsAndExecutions`<br>- 254: `AnnotationQueryTests.Story_Descendants_Listed`<br>- 255: `AnnotationQueryTests.Story_Tree_Rendered` | Nothing else of the cases changes |

The spec's "Later" list stays open:

- the next fixtures: `ConfigGetTests` (cases 368, 371, 372 and 375), and the admin suite's twelve graph tests, which only a deployed target can share;
- more step classes, such as granting a role;
- the renewal of an expired session in a fixture;
- states as data (decision 14);
- a set-up at the first read;
- a CI workflow for the unit tests of the libraries, of `Automation.Shared` and of the new `testint` project. Today only `dotnet test --solution 42.mono.slnx` runs them.
