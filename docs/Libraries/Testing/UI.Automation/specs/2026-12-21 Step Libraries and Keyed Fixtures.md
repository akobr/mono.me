# Step Libraries and Keyed Fixtures

> **Status:** plan, before implementation. It details Phase 5 of the [tHolistic roadmap](../tholistic-plan.md#roadmap). Linear: [424-433](https://linear.app/424fun/issue/424-433). It is part 4 of [tHolistic: Phases 4 to 6](2026-12-21%20tHolistic%20Phases%204%20to%206.md), which sets the order of the work. When it starts, the plan of a run (part 1), the recording tools that read shared code (part 2) and the input and output models (part 3) are done. The choices this spec makes are in [Decisions](#decisions).

## Problem

1. **Two copies of one rule.** Both suites create a disposable project, each with its own check of the Owner role, its own message and its own form of the report's property. The copies have drifted already. A journey (Phase 6) needs the action too, and it cannot reference the suites.
2. **The same setup is built again and again.** Five cases of the CLI suite read annotations that an Editor creates first. Each test leases a second user and creates its own set. Together they start `sform story set` 29 times and lease an Editor 5 times, and no test changes what it reads.
3. **A shared setup is easy to get wrong.** TUnit can share an object by a key, but:
   - it initializes the object before the test starts, also in a run without a target;
   - it has no time limit for it;
   - it repeats a failure in every test that uses it;
   - when the object comes through the constructor, a failure is missing from `results.jsonl`.
4. **Nothing checks that a step class never calls `Step`.** The owner decided this rule on 2026-12-19. It is easy to break, because `TestScope.StepAsync` is public.

## Current State

Paths are from the root of the repository. The lines are of commit `3a742140f`; parts 1 to 3 move some of them.

**The disposable project**

- `CliTest.CreateDisposableProjectAsync(bool actInIt = true)` (`src/Platform/Cli.AutomationTests/src/CliTest.Projects.cs:25`) returns the key `<organization>.<project>`. In order:
  1. it checks `User.HasRole(PlatformRoles.Owner)` (line 27);
  2. it runs `sform account points create` in a pseudo terminal, with the dialogue of lines 34 to 41;
  3. it resets the home's default project (line 43);
  4. it adds the key to `ownProjects`, writes the property, and calls `UseProject` when `actInIt` is true.
- `PlatformTest.CreateDisposableProjectAsync(string? description = null)` (`src/Platform/UI.Admin.AutomationTests/src/PlatformTest.Helpers.cs:29`) returns `AppRoutes`. It has the same check, then creates the project on the organization overview and waits for the toast, for the landing on the annotations and for the catalog. One test passes a description (`Tests/Graph/GraphCreateTests.cs:81`).
- The message of the check differs: only the CLI suite adds `(every P case of the catalogue is an Owner case)`.
- The property `disposableProject` has two forms. The CLI suite writes `<organization>.<project>` (`CliTest.Projects.cs:46`, and `Tests/Account/AccessPointTests.cs:113`, whose case is the creation itself). The admin suite writes `<organization>/<project>` (`PlatformTest.Helpers.cs:48`). No code reads it. It goes into `results.jsonl` with the report's other properties, for a person who looks for the project of a failed test.
- 28 files with tests of the CLI suite and 22 of the admin suite call the helpers. 49 tests of the admin suite and 93 of the CLI suite carry `[DisposableProject]`.
- `src/Platform/Automation.Shared/src` references only `UI.Automation.Runtime`, so it has no test engine. It holds the roles, `PlatformTargetSettings` and the steps of the AuthKit page.

**The annotation queries** (`src/Platform/Cli.AutomationTests/src/Tests/Annotations/AnnotationListTests.cs`)

| Case | Test | What an Editor creates today | Can share one view |
|---|---|---|---|
| 235 | `Story_List_ShowsAnnotations` (line 31) | 2 annotations | No. It checks the whole unfiltered list |
| 251 | `Story_QueryByName_Filters` (56) | 4: a responsibility and a subject of one name, and one of each with another name | Yes |
| 252 | `Story_Usages_Combined` (94) | 6: a subject, a responsibility and their usage, twice | Yes |
| 253 | `Story_ContextsAndExecutions` (138) | 7: the tree of `ArrangeExecutionsAsync` (363) | Yes |
| 254 | `Story_Descendants_Listed` (168) | 5: a responsibility with two units, another with one | Yes |
| 255 | `Story_Tree_Rendered` (201) | 7: the same tree | Yes. It looks for nodes by their unique names and their order |
| 256 | `Story_ContinuationToken_NextPage` | 2001 in a disposable project | No |
| 257 | `Story_IncludeInactiveDeletedAll` (308) | 4 | No. It checks whole unfiltered lists |

- Cases 251 to 255 are `[UserRole(Role.Reader)]`, write nothing after the setup, and find their annotations by generated names. A query by name is exact unless the name has a wildcard (`src/Platform/Storyteller/Backend.Core/src/Annotating/NameQuery.cs`), so more annotations in the view do not disturb them.
- The precondition of each case in Testiny names its test (`Automated: <Class>.<Method>`). Only the export of a case file reads that line (`Coverage/CaseFileExport.cs:66`): it leaves the line out of the file, and notes when it names another test than the row. No test checks it. The heading of a case's sub-folder in `test-cases.md` names the class too, and `CatalogueTests` checks it.
- `ArrangeInOwnViewAsync` (line 354) leases the Editor (`ArrangeAsEditorAsync`) and acts in a new view of `Target:Project`. `ArrangeAsAsync` (`CliTest.SignIn.cs:59`) refuses to arrange data when `Target:RoleProjects` maps the test's role (line 63), because the leased user then holds the role in another project only.

**sform outside a test.** `CliTargetCheck` (`CliTargetCheck.cs:52-66`) builds an `SformRunner` of its own over the scope of the target check. `CliTest.CreateRunner` (`CliTest.cs:378`) builds the same options and adds the recording. A run that is cancelled is killed and ends with an `SformTimeoutException`, not with an `OperationCanceledException` (`Running/SformProcess.cs:73`).

**A scope that is no test.** `AutomationSession.CheckTargetAsync` (`src/Libraries/Testing/UI.Automation.Runtime/src/AutomationSession.cs:608`) runs the target check in a `TestScope` that is neither recorded nor reported. It ends the scope, tells the browser provider, and turns a failure into one redacted message with the names of the artifacts. It keeps the inner exception only when its text holds no secret.

**Outcomes and retries.** `AutomationOutcomes.IsBlocking` (`AutomationOutcomes.cs:11`) knows `UserLeaseException` and `BrowserUnavailableException`; a failure caused by one is `Blocked`. `RetryPolicy.ShouldRetry` (`src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/RetryPolicy.cs:14`) lists the exceptions that never run again.

**TUnit 1.78**, checked with probes on 2026-12-21, also with the real adapter:

- With `[ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]` on a **property**, there is one instance per type and key. `InitializeAsync` runs once, after `[Before(TestSession)]` and before the first `[Before(Test)]` of a test that uses it. The ids of the tests do not change.
- The property belongs to the class. So every test of the class waits for the set-up and fails with it, also a test that never reads the property.
- On the **constructor**, the id of each test gets a hash, because the class has an argument (`TestIdentityFactory.IsOneOfSeveral`). A failure then runs no `[After(Test)]` hook and no end receiver, so the test is missing from `results.jsonl`.
- `InitializeAsync` also runs in a run without a target, and when every test that uses it is then skipped in `[Before(Test)]`. A fixture that throws there makes such a run exit with 2.
- A failure is kept. Every test of the key gets the same exception, unwrapped, and a retry does not set the fixture up again: it only spends an attempt.
- `InitializeAsync` gets no token and has no timeout. `TestSessionContext.Current.SessionCancellationToken` is set inside it.
- A test that waits for the set-up holds its place among `Execution:MaxParallelTests`, but no user yet. With two places and two waiting tests, a third test started only when the set-up had ended. The time of the set-up is not in the duration of a test.
- What a fixture writes to the console goes into the output of the test that came first.
- A `TestScope` created inside `InitializeAsync` leases its user, writes its files to `<run>/<fixture class>/<key>/` and returns the user before the tests begin. A failure is reported for each test that uses the fixture. A missing user is reported as `Blocked`, as long as its exception is not wrapped.

## Proposed Changes

### 1. Step classes (`Automation.Shared`)

New folder `src/Platform/Automation.Shared/src/Steps/`, namespace `_42.Platform.Automation.Shared.Steps`. The project's references do not change, so it stays free of a test engine.

**`IProjectCreator.cs`** (new): the surface.

```csharp
// How a surface creates a project: the admin UI's organization overview, or sform account points create.
public interface IProjectCreator
{
    // Returns when the project can be used; throws when the surface did not create it.
    Task CreateProjectAsync(string organization, string project, CancellationToken cancellationToken);
}
```

**`DisposableProject.cs`** (new): the project, and the one form of its address.

```csharp
public sealed record DisposableProject(string Organization, string Project)
{
    // "<organization>.<project>": what sform -p takes.
    public string Key => $"{Organization}.{Project}";
}
```

**`OrganizationSteps.cs`** (new):

```csharp
// The steps of an organization that the suites share. A step class does what a user does and never narrates: the test
// calls Step(n, "…") with the number of the step in its own case, then the method. A shared action that covers several
// steps of a case has one method per step.
public sealed class OrganizationSteps
{
    // The report's property that names the project a test created, as sform -p takes it.
    public const string DisposableProjectProperty = "disposableProject";

    public OrganizationSteps(TestScope scope, PlatformTargetSettings target, IProjectCreator projects);

    // A new project in Target:Organization for a test that changes project-wide state. The leased user must be an Owner
    // of the organization. The project stays there (the data rules).
    public Task<DisposableProject> CreateDisposableProjectAsync(string name, CancellationToken cancellationToken = default);
}
```

`CreateDisposableProjectAsync`, in order:

1. It checks `scope.User.HasRole(PlatformRoles.Owner)`. Otherwise it throws an `InvalidOperationException` with the admin suite's message of today: `A disposable project needs an Owner of Target:Organization '…', and … is none; mark the test [UserRole(Role.Owner)].` Nothing was created then.
2. It calls `projects.CreateProjectAsync(target.Organization, name, cancellationToken)`. An exception of the surface passes through unchanged, because its message says what the surface showed.
3. It writes `scope.Properties[DisposableProjectProperty] = project.Key`.
4. It calls `scope.Placeholders.Set("disposable-project", name)` (part 3), with the bare name of the project. The two registrations that part 3 adds to the suites' helpers move here.

- **The name comes from the caller**, because each suite has its generator and its prefix (`cli-…`, `at-…`), which its purge knows.
- **The property has the form of the key**, `<organization>.<project>`. A person copies it from the report into `sform … -p <key>`, and two of the three places that write it use this form already. No code reads it, so nothing else changes.
- **Out of scope:** the tests whose case is the creation itself (`AccessPointTests`, case 295, and the admin suite's `Tests/Projects/ProjectTests.cs`) keep their code, because a step class would hide what they test. `AccessPointTests` only takes the constant for the property's name.

### 2. The suites' helpers over the steps

Both helpers keep their signatures, so no test method changes.

**The admin suite**

- New `src/Platform/UI.Admin.AutomationTests/src/Pages/OverviewProjectCreator.cs`:

  ```csharp
  // Creates a project on the organization overview, and waits for the toast, the app's own landing and the catalog.
  public sealed class OverviewProjectCreator(App app, AppRoutes routes, string? description = null) : IProjectCreator
  ```

  Its `CreateProjectAsync` holds lines 39 to 46 of `PlatformTest.Helpers.cs`, unchanged, over `routes with { Organization = organization, Project = project, View = AppRoutes.DefaultView }`. The description is an argument of the constructor, because only this surface has one. The page objects take no token, so the method checks it once at its start. The class is in `Pages/`, so Phase 6 moves it together with the page objects.
- `PlatformTest.CreateDisposableProjectAsync` becomes:

  ```csharp
  protected async Task<AppRoutes> CreateDisposableProjectAsync(string? description = null)
  {
      var routes = AppRoutes.For(Target);
      var organization = new OrganizationSteps(Scope, Target, new OverviewProjectCreator(App, routes, description));
      var project = await organization.CreateDisposableProjectAsync(PlatformData.ProjectKey());
      return routes with { Organization = project.Organization, Project = project.Project, View = AppRoutes.DefaultView };
  }
  ```

**The CLI suite**

- A private nested class `SformProjectCreator(CliTest test) : IProjectCreator` in `CliTest.Projects.cs` holds lines 34 to 43, unchanged: the dialogue in the pseudo terminal and `Home.ResetDefaultProject()`. It is nested, because it needs the test's terminal and home.
- `CliTest.CreateDisposableProjectAsync` calls the step with `CliData.ProjectName()`, then adds `project.Key` to `ownProjects`, calls `UseProject(project.Key)` when `actInIt` is true, and returns `project.Key`.

### 3. The check: a step class never calls `Step`

In `src/Platform/UI.Admin.AutomationTests/src/Checks/`, in the style of `RegexOptionsCheck` (Roslyn's syntax, no compilation):

| File (new) | What |
|---|---|
| `StepClassCall.cs` | `public sealed record StepClassCall(string File, int Line, string Class, string Method)` |
| `StepClassCheck.cs` | `Read(IFileSystem fileSystem, string repository, string folder)` and `Parse(string file, string source)`, both `IReadOnlyList<StepClassCall>`; `bin/` and `obj/` are left out |
| `StepClassTests.cs` | The category `Checks`, `[Unreported]`, skipped outside the repository |

- **A step class** is every type in a file below a folder named `Steps`, and every class whose name ends in `Steps`. So the check also reads `Tests/Configurations/ConfigurationSteps.cs`, the admin suite's own step class.
- **The folders:** `src/Platform/Automation.Shared/src`, `src/Platform/UI.Admin.AutomationTests/src` and `src/Platform/Cli.AutomationTests/src`. Phase 6 adds its projects.
- **Refused:** a call of a method named `Step` or `StepAsync`, with or without a receiver. `StepAsync` counts, because `TestScope.StepAsync` is public and is the only one that a class in `Automation.Shared` can reach. A comment, a string and a `nameof` do not count. The check reads the syntax only, so it does not see a call through a delegate. No step class breaks the rule today.
- **The message:** `<file>:<line>: <class> calls <method>(…). A step class never narrates: the test calls Step(n, "…") with the number of the step in its own case, and then the step class.`

### 4. A fixture's set-up in a scope of its own (`Runtime`)

**`SharedFixtureException.cs`** (new):

```csharp
// The set-up of a fixture that several tests share failed. Every test that reads the fixture fails with it, and it never
// runs again: the engine sets a shared fixture up once per run.
public sealed class SharedFixtureException : Exception
{
    public SharedFixtureException(string message, bool isBlocking, Exception? innerException);

    // The set-up could not run for a reason outside the system under test: no user, no browser.
    public bool IsBlocking { get; }
}
```

`AutomationOutcomes.IsBlocking` also returns true for `SharedFixtureException { IsBlocking: true }`. The flag is needed, because the inner exception is dropped when its text holds a secret.

**`AutomationSession.SetUpSharedAsync`** (new):

```csharp
// Sets up what several tests share, in a scope of its own (fixture: its artifacts folder and the seed of its data) with a
// leased user and without a page. The scope is neither recorded nor reported, and it ends before this returns, so no
// lease is held while the tests run. limit bounds setUp, not the wait for the user (Users:LeaseTimeoutSeconds does).
public Task SetUpSharedAsync(
    TestIdentity fixture,
    UserRequirement user,
    TimeSpan limit,
    Func<TestScope, CancellationToken, Task> setUp,
    CancellationToken cancellationToken = default);
```

The order:

1. `TestScope.Create` with `User = user`, `Browser = false`, `SignedIn = false`, `Record = false`, then `BeginAsync(cancellationToken)`, which leases the user.
2. `setUp(scope, token)`. The token ends with `cancellationToken`, or after `limit` on the session's `TimeProvider`. The limit is cooperative: a set-up passes the token on, for example to its `SformRunner`. One that ignores the token runs on.
3. `EndAsync(outcome, failure, report: false)`, which returns the user, then `BrowserProvider.TestCompleted(fixture)`, as the target check does.
4. When the run itself was cancelled and the failure is an `OperationCanceledException`, it is thrown again as it is, as in the target check.
5. Any other failure becomes a `SharedFixtureException` with one message:

   ```
   The shared fixture 'annotation-queries' (AnnotationQueriesFixture) was not set up on http://localhost:7071/api: SformAssertionException: … . Every test that reads it fails with this message, and a retry does not set it up again. Its sform-1.txt, sform-2.txt are in <run>/…/annotation-queries.
   ```

   - The key and the class come from the identity: `MethodName`, and the last part of `ClassName`.
   - The reason is `<type>: <message>`, as in the target check. The sentence about the files is there when there are files. They are named and not attached, because no test owns them.
   - The reason and the target go through `TestScope.Redact` of the fixture's scope, not only through the session's `Redact`. Otherwise a secret that a run of `sform` printed (`AddSecret`) would be in the message, and TUnit's own reports show a message as it was thrown. The scope can redact after its end. The inner exception is kept only when this `Redact` does not change its text.
   - When the limit's token ended the set-up and `cancellationToken` did not, the reason is `TimeoutException: the set-up did not end within 300 s`, whatever exception the set-up threw. `SformRunner` reports a cancelled run as a timeout of its own.
   - `IsBlocking` comes from `AutomationOutcomes.IsBlocking(failure)`, before the inner exception is dropped.
6. On success, one line in the log: `The shared fixture 'annotation-queries' was set up in 41.3 s with Users:Pool:2 (u-…).`

Steps 1, 3 and 4, the redacted reason and the rule for the inner exception are the same in `CheckTargetAsync`. They move into one private method that both call. The texts of the target check's messages do not change, and `TargetCheckTests` stays as it is. The target check gains the redaction of what its own runs registered.

### 5. The base class of a fixture (`Runtime.TUnit`)

**`SharedFixture.cs`** (new):

```csharp
// A setup that tests share by a key and only read: created once per run by the first test that needs it. A test class
// takes it through a property, never through its constructor (SharedFixtureRules):
//   [ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = "annotation-queries")]
//   public required AnnotationQueriesFixture Queries { get; init; }
public abstract class SharedFixture : IAsyncInitializer, IKeyedDataSource
{
    // The key of the attribute; TUnit sets it before InitializeAsync.
    public string Key { get; set; } = string.Empty;

    // The pool user the set-up leases.
    protected virtual UserRequirement RequiredUser => UserRequirement.Any;

    // The time SetUpAsync may take, without the wait for the user.
    protected virtual TimeSpan SetUpLimit => TimeSpan.FromMinutes(5);

    public Task InitializeAsync();

    // Creates the data as scope.User. Names come from scope.Data, never from TestContext.Current: that is whichever test
    // came first.
    protected abstract Task SetUpAsync(TestScope scope, CancellationToken cancellationToken);
}
```

`InitializeAsync`, in order:

1. **Without a session it returns at once** (`UiAutomationSession.Current` is null): no target, a replay, or a session that did not start. TUnit does not call it at all for `--list-tests`. The tests then skip themselves or fail in their own `[Before(Test)]`, with the message they have today, and nothing is reported twice.
2. It throws a `SharedFixtureException` when `Key` is empty: `The shared fixture <type> has no key: …`, with the attribute to write.
3. It calls `SetUpSharedAsync` with the token of `TestSessionContext.Current`, and with the identity:

   | Member | Value |
   |---|---|
   | `Id` | `<assembly>/<full name of the fixture class>/<key>` |
   | `ClassName`, `MethodName`, `DisplayName` | The full name of the class, the key, the key |
   | `Assembly` | The name of the assembly of the fixture class |
   | `Categories`, `Cases` | Empty |

   So the files are in `<run>/Fixtures.AnnotationQueriesFixture/annotation-queries/`, by the same rule as a test's, and `Execution:Seed` repeats the names.

`RetryPolicy.ShouldRetry` adds `SharedFixtureException` to the exceptions that never run again. A retry would fail at once with the same exception. `TestOutcomeMapper` does not change: it uses `AutomationOutcomes`, so each test that reads the fixture is `Blocked` when `IsBlocking` is true, else `Failed`.

The base class has no `DisposeAsync`, because the data is kept. A fixture that needs one implements `IAsyncDisposable` itself, and must accept the call when nothing was set up.

**`SharedFixtureRules.cs`** (new):

```csharp
public static class SharedFixtureRules
{
    // What is wrong with how the test classes of an assembly take their fixtures; empty when nothing is.
    public static IReadOnlyList<string> Check(Assembly tests);

    // The keys of the shared fixtures a test class reads, sorted ordinally; for the plan of a run.
    public static IReadOnlyList<string> KeysOf(Type testClass);
}
```

Both read the attributes by reflection (`CustomAttributeData`), so no fixture is created. `Check` reads the concrete classes that derive from `AutomationTest`, with the properties of their base classes:

| Problem | Message |
|---|---|
| A public constructor has parameters | `<class>: its constructor has parameters. A class argument changes the ids of the class's tests, and a test whose argument cannot be made is missing from results.jsonl. Take a fixture through a property: [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")] public required T … { get; init; }` |
| A property of a `SharedFixture` type has no `[ClassDataSource<T>]` with `Shared = SharedType.Keyed` and a key | `<class>.<property>: a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]; without it each test sets the fixture up again, or never.` |

**A class that takes a fixture holds only tests that read it.** Any other test of the class would wait for the set-up and fail with it. This is a rule of the guide and has no check, because whether a test reads a property through a helper is not visible in its attributes.

**The tests that wait hold their places.** While a set-up runs, each test that waits for it takes one of the `Execution:MaxParallelTests` places. It cannot block the set-up, because it has not leased a user yet. So a set-up should be short, and a fixture is not the place for minutes of preparation.

**Each suite runs `Check` as a test without a target**, because CI runs these categories on every pull request: `src/Platform/UI.Admin.AutomationTests/src/Checks/SharedFixtureTests.cs` (new, category `Checks`) and `src/Platform/Cli.AutomationTests/src/SelfTests/SharedFixtureSelfTests.cs` (new, category `SelfTest`). It is not part of the adapter's start, because an exception there fails every test of the run and reports none.

### 6. The first fixture: `annotation-queries` (the CLI suite)

All five cases, 251 to 255, move. One view then serves them, with 16 annotations instead of 29 and one lease of an Editor instead of five. They get a class of their own, `AnnotationQueryTests`, because cases 235, 256 and 257 of `AnnotationListTests` do not read the view and must not fail with it.

**`src/Platform/Cli.AutomationTests/src/Fixtures/QueryAnnotations.cs`** (new): the names and the keys, without any I/O, so a self test checks them.

```csharp
// The annotations that the query cases of story read (ANN-LST-02 to -06).
public sealed record QueryAnnotations
{
    public static QueryAnnotations Create(CliData data);

    // The names and the keys of the table below, e.g. SubjectName and Subject.

    // Every key, ancestors first: the order in which the fixture creates them.
    public IReadOnlyList<string> Keys { get; }

    // The generated names by placeholder, for the output models of the tests that read the view.
    public IReadOnlyDictionary<string, string> Placeholders { get; }
}
```

| Annotations | Members | Read by |
|---|---|---|
| `sbt.<s>`, `rst.<r>`, `usg.<s>.<r>` | `Subject`, `Responsibility`, `Usage` | 252, 253, 255 |
| `cnt.<s>.<c>`, `cnt.<s>.<c2>`, `exe.<s>.<r>.<c>`, `exe.<s>.<r>.<c2>` | `Context`, `OtherContext`, `Execution`, `OtherExecution` | 253, 255 |
| `sbt.<s2>`, `rst.<r2>`, `usg.<s2>.<r2>` | `OtherSubject`, `OtherResponsibility`, `OtherUsage` | 251 and 252, as what a query must leave out |
| `rst.<n>`, `sbt.<n>` | `NamedResponsibility`, `NamedSubject`, which share `CommonName` | 251 |
| `rst.<p>`, `unt.<p>.<u>`, `unt.<p>.<u2>` | `Parent`, `Units` | 254. `Parent` has no usage, so its descendants are exactly its two units |
| `unt.<r2>.<u3>` | `OtherUnit` | 254, as what the query must leave out |

**`src/Platform/Cli.AutomationTests/src/Fixtures/AnnotationQueriesFixture.cs`** (new):

```csharp
// One view of Target:Project with the annotations the query cases of story only read, created once per run by an Editor.
public sealed class AnnotationQueriesFixture : SharedFixture
{
    public const string SharedKey = "annotation-queries";

    public string View { get; }

    public QueryAnnotations Annotations { get; }

    protected override UserRequirement RequiredUser => CliFeatures.WithoutFeatureUsers(PlatformRoles.Editing);

    protected override Task SetUpAsync(TestScope scope, CancellationToken cancellationToken);
}
```

`SetUpAsync`, in order:

1. It names the view and the annotations from a `CliData` over `scope.Data` and the run's id. It passes no `PlaceholderMap` (part 3), because the tests register the names in their own scopes. The target is the `CliTarget` of the session's settings, as in the target check.
2. It makes a working directory (`SformHomes.NewWorkingDirectory`), removed in a `finally`, and an `SformRunner` over the scope, so each run is attached as `sform-<n>.txt`, redacted.
3. It takes the user's home of the run (`SformHomes.ForUser`, then `ResetDefaults()`) and signs in with `DeviceCodeSignIn.SignInAsync`. It does so also when the home is signed in already, because `sform account` then checks the session, and signs in again when the session is no longer valid. A sign-in that does not end signed in throws, as in `CliTest.EnsureSignedInFor`.
4. It runs `sform story set <key> -p <project> -v <view>` for each key, one after the other, and each must succeed.
5. It sets `View` and `Annotations`. Before that, both throw an `InvalidOperationException` that says the fixture was not set up.

The data is kept, as every test's data is.

**Two small changes make it possible:**

- `SformRunnerOptions` becomes a `sealed record`, with one factory that the target check, `CliTest.CreateRunner` and the fixture use instead of three copies. `CliTest` adds its `Finished` and `Verified` with `with { … }`. The base URL is an argument, because `Target:BaseUrl` is the admin UI in a suite with a browser.

  ```csharp
  // The options of a runner over a scope: the Cli section, the scope's redaction, secrets and attachments. The files are
  // attached without the token, so the last run of a cancelled test is kept.
  public static SformRunnerOptions For(TestScope scope, string? baseUrl, string workingDirectory, CancellationToken cancellationToken);
  ```

- The rule of `CliTest.WithoutFeatureUsers` (`CliTest.Roles.cs:105`) moves to `CliFeatures.WithoutFeatureUsers(UserRequirement)`. The method of `CliTest` stays and calls it.

**The tests** move to `src/Platform/Cli.AutomationTests/src/Tests/Annotations/AnnotationQueryTests.cs` (new, `[Area(Area.Annotations)]`, derived from `CliTest`):

- The class has the property, and one private helper:

  ```csharp
  [ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = AnnotationQueriesFixture.SharedKey)]
  public required AnnotationQueriesFixture Queries { get; init; }

  // Acts in the shared view, and names its annotations for the output model.
  private QueryAnnotations ReadQueries()
  {
      RequireTargetProject("reads the shared view of the annotation queries");
      UseProject(Target.ProjectKey, Queries.View);
      Placeholders.Set("queries-view", Queries.View);
      foreach (var (name, value) in Queries.Annotations.Placeholders)
      {
          Placeholders.Set(name, value);
      }

      return Queries.Annotations;
  }
  ```

- `RequireTargetProject(string what)` (new, `protected` in `CliTest.Roles.cs`) is the guard of `ArrangeAsAsync`. Both call it. The message begins with `The test <what>`, and the rest stays as it is today: it names `Target:RoleProjects:<role>` and the two ways out.
- In each of the five tests, the lines that arrange become `var annotations = ReadQueries();`, and the assertions take their keys from it. The names of the methods, the steps, their titles, the commands, the assertions, `[TestCase]`, `[UserRole]` and `[Covers]` do not change.
- `AnnotationListTests` keeps 235, 256 and 257, with `ArrangeInOwnViewAsync` for 235 and 257. `ArrangeExecutionsAsync` and the record `ExecutionTree` go, because only 253 and 255 used them.
- The ids of the five tests change with the class. No code keeps an id from one run to the next: the reports, the recordings and the catalogue find a test by its case. The comparison of two plans shows five tests removed and five added.
- **In Testiny**, the line `Automated:` in the preconditions of cases 251 to 255 changes to `AnnotationQueryTests.<Method>`, when the pull request is merged. Nothing else of the cases changes.
- The comments of both classes and of the five tests say where the annotations are. The lines `// ANN-LST-0x: …` move with their tests.
- **The catalogue** (`docs/Platform/Cli.AutomationTests/test-cases.md`) gets the heading ``### List and Query: Queries (`AnnotationQueryTests`)`` after "List and Query", with the rows and the notes of `ANN-LST-02` to `ANN-LST-06`. `Catalogue.Parse` takes the class of a plain test from its heading and refuses a Test cell like `AnnotationQueryTests.Story_Usages_Combined`, so the check stays as it is. `ANN-LST-01`, `ANN-LST-07` and `ANN-LST-08` stay under the first heading. The cases stay in their Testiny folder "List and Query", and no count changes. The introduction of the page says that each sub-folder is one test class, with one exception. It gets the second one: a sub-folder whose tests share a fixture has two classes.

**The placeholders matter**, because part 3 replaces a test's generated names in `output.json`, and these names come from another scope. Without them, each run's output would differ. The names in `QueryAnnotations.Placeholders`:

| Value | Name | Example |
|---|---|---|
| Each key | Its member in lower case with hyphens; the two of `Units` are numbered | `other-context`, `unit-1`, `unit-2` |
| The generated part of a key, because the tree prints it alone | The same with `-name` | `other-context-name` |
| `CommonName` | `common-name` only, because two keys share it | `common-name` |

**What it costs.** A run of only one of the five cases creates all 16 annotations. A failed set-up fails five cases at once, with one message that says so. The recordings of the five cases no longer show the runs in which the Editor creates the annotations: they start with step 1.

### 7. The plan of a run

The class of a test says which fixtures it reads, so the list is cheap. The [plan of a run](2026-12-21%20The%20Plan%20of%20a%20Run.md) (part 1) gets one member per test:

```json
{ "fixtures": ["annotation-queries"] }
```

- **`PlannedTest`** gets the last member `IReadOnlyList<string>? Fixtures = null`. It is `null`, so it is not in the file, when the test has none.
- **`RunPlanFactory.Create`** fills it with `SharedFixtureRules.KeysOf(context.Metadata.TestDetails.ClassType)`. It is read from the attributes, so it is also there for a test that an attribute skips, whose fixture TUnit never creates.
- **`RunPlan.Create`** sorts the keys and refuses a `null` among them, as in its other lists. The committed example `Planning/Fixtures/plan.json` has no fixture, so it does not change.
- **`RunPlan.Compare`** gets the part `fixtures` after `dependsOn`. Its text is the keys, joined by `, `: `~ <id>: fixtures none -> annotation-queries`.
- It is a member of its own and not one of `PlanConstraints`, because a fixture does not limit what runs in parallel.
- The schema stays `42.ui-automation.plan.v1`: by the rule of part 1, a new member keeps the version.

This is the first part of the graph of tests and states that decision 14 of the [plan](../tholistic-plan.md#decisions) asks for.

### 8. The recording selector: what remains

Part 2 makes the selector and the freshness check follow the calls into `Automation.Shared`. This phase is its first use:

- **No new code.** The graph follows the calls from a test over `PlatformTest.CreateDisposableProjectAsync` to `OrganizationSteps`, and from `IProjectCreator` to `OverviewProjectCreator`. The review of the phase shows the selection for a change in `OrganizationSteps.cs`: the 49 tests that call the helper, and no other.
- **Fixtures need no code either.** The graph of [part 2](2026-12-21%20Shared%20Code%20and%20JSON%20Models%20in%20the%20Recording%20Tools.md) leads from a type to its members that the framework calls. So a test that reads the property of a fixture reaches its `SetUpAsync`. The admin suite has no fixture yet, and the CLI suite has no selector.
- **The recordings of this pull request.** The change of the helper selects more tests than `Record-Tests.ps1` records at once (`-MaxTests` 25), and no test method changes, so `-DirectOnly` selects none of them. What the videos show does not change. The pull request records a few of them (`-Selection Cases`), and `Platform.UI.Admin.Recordings.yml` with the selection `changed` and, as `base`, the commit before the merge records the rest afterwards. Until then the freshness check warns about the others.

### 9. Docs

**Three excerpts of the guide break with the code**, because they quote a member that changes: `PlatformTest.CreateDisposableProjectAsync` (chapter 05, line 179), `RetryPolicy.ShouldRetry` (06, line 237) and `AutomationOutcomes.IsBlocking` (16, line 149). `RunPlan.Create`, `RunPlan.Compare` and the example plan of chapter 11 come with part 1, and the first two change in section 7. The commit that changes the code also changes the excerpt, because the checks pass at every commit. The rest of the docs follows in the commit of the docs.

- **The guide:**
  - **[12](../guide/12-step-libraries-and-shared-fixtures.md)** shows excerpts instead of its three sketches:
    1. `OrganizationSteps.CreateDisposableProjectAsync`, with both suites' helpers;
    2. `AnnotationQueriesFixture`, with the property `AnnotationQueryTests.Queries`. This also corrects the sketch at line 99, which injects through the constructor;
    3. `AnnotationQueryTests.Story_Usages_Combined` for the narration.

    The text changes with them:
    - "Not built yet" goes, and the drift of line 60 becomes the reason for the step class;
    - the rule of line 78 becomes the answer: a fixture has a scope of its own that ends before the tests, it is not reported, and its failure shows in every test that reads it;
    - "What goes wrong" gets the messages of sections 3 to 5, "Try it" the commands of the checks, and lines 61 to 66 what part 2 made of the selector.
  - **[05](../guide/05-test-data.md)**: a rule for the choice between a test's own data, a shared fixture and a disposable project; the excerpt of the helper; the one form of the property (lines 172 and 179).
  - **06**, the failures that are final. **09**, the selector and the freshness check, as section 8 says. **11**, the member `fixtures` and its part in the comparison. **14**, the row of `Automation.Shared` (line 159) gets its unit tests and the CLI suite's self tests. **16**, a fixture that failed with a missing user or browser is a block, and the two messages of a fixture.
  - **`readme.md`** (lines 16, 37, 62, 114, 122 and 157): 5 is done, only 6 may have sketches, and the index points to the reference.
- **`GuideExcerpts`:** 5 moves from `PhasesToCome` to `DonePhases`. The two self tests that use a phase to come as their example, `ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed` and `AFenceOfCSharpOrJson_WithoutAMarker_Fails_AndAMarkerWithoutAFence`, use Phase 6 instead of the 5 that part 1 gave them, and the expected message ends with `Phase 6`.
- **The reference** ([readme.md](../readme.md)): a new section "Shared fixtures" (the base class, the order of a set-up, the outcomes, `SharedFixtureRules`); a line in "Retries"; the paragraph about `Automation.Shared` (line 476); a limit: a fixture is set up also when every test that reads it is then skipped in `[Before(Test)]`.
- **The package readmes** of `Runtime` and `Runtime.TUnit`: one bullet each.
- **[tholistic.md](../tholistic.md)** (line 100, and the sentence about sketches in line 98) and **[tholistic-plan.md](../tholistic-plan.md)**: the roadmap's row 5, the mapping's row "Fixtures shared by label" (line 57), line 84, and the risk "Step libraries hide what a test does", which now has a check.
- **The suites' pages:** `docs/Platform/Cli.AutomationTests/automation-tests.md` (a subsection "Shared fixtures" in "Write a test", the rule "one class per sub-folder" of line 194 with its second exception, the rows of `ArrangeAsAsync` and `CreateDisposableProjectAsync`, lines 293 and 299, and "Self tests", line 596), `test-cases.md` next to it (section 6) and `docs/Platform/UI.Admin.AutomationTests/automation-tests.md` (the helpers, line 267, and the rule about step classes next to the rule about regex options, line 281).
- **The readmes in `src/Platform`:** `Automation.Shared/README.md` gets rows for `src/Steps/`, and `Cli.AutomationTests/README.md` a row for `src/Fixtures/`.
- **What the category `Checks` checks** is listed in `docs/github/workflows.md` (line 18), in the header of `Platform.UI.Admin.AutomationTests-checks.yml` and in `CLAUDE.md`. All three get the step classes and the fixtures. No workflow changes its triggers or steps.
- **`CLAUDE.md`** also: the rows of `Automation.Shared/` and `Cli.AutomationTests/`, the line of the UI.Automation libraries, and the exception for the new TUnit project of section 10.
- **The review:** `reviews/2026-12-21 Phase 5 of tHolistic, Step Libraries and Keyed Fixtures.md` (new, with the day it is finished).

### 10. Tests

The CLI suite has no pool passwords on this machine, and no workflow has run against a target yet. So each part has a check that needs neither.

- **`src/Platform/Automation.Shared/test`**: `Steps/OrganizationStepsTests.cs` (new). The scope is a real one, on an `AutomationSession` over `MockFileSystem`, with a pool of its own and `BrowserProviderStart.OnFirstLease`, so no browser starts. The surface is a fake `IProjectCreator`.
  - An Owner's project: the order of the calls, the key, the property in the form of the key, the placeholder.
  - Another user: the message, no call of the surface, no property.
  - A surface that throws: the exception as it is, and no property.
- **`src/Libraries/Testing/UI.Automation.Runtime/test`**: `SharedSetUpTests.cs` (new), on the fakes of `TargetCheckTests`.
  - A set-up that passes: the user is back in the pool, the files are in the fixture's folder, nothing is reported or recorded.
  - A set-up that fails: the message, a secret of the settings and one of `AddSecret` shown as stars and the inner exception dropped, no user available gives `IsBlocking`, the limit with `FakeTimeProvider` when the set-up throws an `OperationCanceledException` and when it throws another exception, and a cancelled run, which throws its own exception.
  - `AutomationOutcomes` with the new exception. `TargetCheckTests` stays unchanged and passes.
  - `Planning/RunPlanTests`, `RunPlanCompareTests` and `RunPlanFileTests` of part 1: the keys are sorted, the part has its text, and a plan reads back with the member and without it.
- **`src/Libraries/Testing/UI.Automation.Runtime.TUnit/test`**: `RetryPolicyTests` and `TestOutcomeMapperTests` with the new exception; `SharedFixtureRulesTests.cs` (new) with sample classes for each problem, a clean class, an inherited property, and `KeysOf`.
- **`src/Libraries/Testing/UI.Automation.Runtime.TUnit/testint/UI.Automation.Runtime.TUnit.IntegrationTests.csproj`** (new, also in `42.mono.slnx`): the base class in the real engine. It is a TUnit executable, because TUnit's order of events is what it tests.
  - Its sample classes are `[Explicit]` and derive from `AutomationTest`. Its ordinary tests start the same executable (`Environment.ProcessPath`) as a child process with a filter for the samples, and read `results.jsonl` with `ResultsFile.Read`. This was tried on 2026-12-21, also under `dotnet test`.
  - The assembly has `[assembly: ReportResults]` and `[assembly: ConfiguredRetry]`, as a suite has. Its `testsettings.json` sets `Target:SignIn` `None`, `Execution:Retries` 1 and two pool users. With one user the library lowers `Execution:MaxParallelTests` to 1, and two classes would never wait for one set-up at the same time.
  - The child gets `Target:BaseUrl` `http://localhost:1`, which nothing contacts, and none of the parent's `UITESTS_*` variables. It has a working directory and an `Execution:ArtifactsPath` of its own, because TUnit writes its report into the working directory under one fixed name.

    | Samples | Checked |
    |---|---|
    | Two classes with one key, and a set-up of half a second | One set-up; all pass; the ids have no hash; `plan.json` has the key at each test |
    | A set-up that throws | Each test is `Failed` with the message, at attempt 1, although retries are on |
    | A set-up whose role no user has | Each test is `Blocked` |
    | All of them without a target | Exit code 0, every test skipped, no set-up |

  - It is also the check that an upgrade of TUnit keeps the behaviour this design relies on.
- **The CLI suite, category `SelfTest`:** `SharedFixtureSelfTests.cs` (section 5), and `QueryAnnotationsSelfTests.cs` (new):
  - 16 different keys, each after its ancestors;
  - the same seed gives the same names;
  - per case, the keys that its query must return, worked out from the set: the usages of `<s>`, the executions of `<r>`, the descendants of `Parent`, one responsibility and one subject of `CommonName`.
- **The admin suite, category `Checks`:** `SharedFixtureTests.cs`, and `StepClassTests.cs`: a sample with both calls, with and without a receiver, a comment, a string and a `nameof`; a folder with build output; and the real folders.
- **By hand, not committed:** a `StepAsync` in `OrganizationSteps`, and a constructor fixture on `AnnotationQueryTests`. Each check fails with its message.

| Part | Verified before the merge | Left for after the merge |
|---|---|---|
| Steps, admin suite | `UITESTS_PROFILE=mock` with `--treenode-filter "/**[Category=DisposableProject]"`: all 49 tests of the helper, against `npm run dev:mock` | A run against a deployed target. The recordings of the other tests (section 8) |
| Steps, CLI suite | The unit tests of `OrganizationSteps`; the dialogue moves without a change | `Platform.Cli.AutomationTests.yml` with the filter `/**[Category=DisposableProject]` |
| The base class and the rules | All of the tests above | – |
| The first fixture | The self tests; the CLI suite without a target: exit code 0, and the five cases skipped with today's reason | The same workflow with the filter `/*/*/AnnotationQueryTests/*`, then the recordings of 251 to 255 (`Platform.Cli.Recordings.yml`). The line `Automated:` of the five cases in Testiny |
| The plan | The comparison of the plans before and after this phase, one per suite, without a target: five `-` and five `+` for the query tests, a `+` for each new check and self test, and nothing else. `plan.json` has `fixtures` at the five tests | – |

**Done when:** both suites create their disposable project through `OrganizationSteps`; cases 251 to 255 are in `AnnotationQueryTests` and read one view that `AnnotationQueriesFixture` creates; the check of section 3 runs in the admin suite and the one of section 5 in both, without a target; the integration tests of the adapter pass; and chapter 12 has no sketch. The pull request lists the right column of the table, each item with its command or step.

## Decisions

Taken before this spec:

| Date | Decision | Answer |
|---|---|---|
| 2026-12-19 | Decisions 9 and 10 of the plan (the owner) | A step class never calls `Step`. The test gives the number of the step in its own case. A shared action of several steps has one method per step. `Step("…")` stays for a step that is not in the case. Nothing is numbered automatically |
| 2026-12-20 | Decision 14 of the plan | A run's file shows the graph of tests and states |
| 2026-12-21 | Where the steps are | `Automation.Shared/src/Steps`, without a test engine. The suites' helpers keep their signatures |
| 2026-12-21 | How a fixture reaches a test | Through a property, never the constructor |
| 2026-12-21 | How a fixture signs in | With a leased user in a scope of its own that ends before the tests |

Choices of this spec, open to review:

| Choice | Why | The alternative |
|---|---|---|
| `disposableProject` has the form `<organization>.<project>` | It is what `sform -p` takes, so a person copies it from the report into a command. Two of the three writers use it already | `<organization>/<project>`, CodeRabbit's choice: a route of the admin UI |
| The caller gives the name, and the creator's constructor the description | Each suite has its prefix, and only one surface has a description. The interface has one method and no case that a surface must refuse | A generator in the step class; a `description` that `sform` cannot take |
| All five query cases move at once | One set serves them, and each asserts by unique names. With only 251 and 252, the fixture creates 8 annotations instead of 10 and saves one lease, which does not pay for it | 251 and 252 first, the others later |
| The five cases get a class of their own | TUnit fills the property for every test of the class, so 235, 256 and 257 would create the view and fail with it. The price is five new test ids and one more heading in the catalogue | The property on `AnnotationListTests`. A TUnit data source per method: the fixture becomes an argument of the test, and the id gets a hash |
| One arrangement, without a setting to turn it on | The arrangement that is off is not tested, and the two drift apart | CodeRabbit's opt-in setting, with the old arrangement as a fallback |
| A leased Editor, not a machine | The cases say that an Editor creates the data. A machine that may write is one more secret in CI and one more thing to provision in every target. The scope ends before the tests, so no lease is held | A machine's credential of its own, through the .NET SDK |
| The set-up is a method of `AutomationSession`, and the base class is thin | The target check has the same steps, so one method serves both, and the fakes of the runtime's tests reach it. A journey suite or another engine can use it | All of it in `Runtime.TUnit`, as a second copy |
| `Blocked` through a flag of the exception | The inner exception is dropped when its text holds a secret | The original exception, unwrapped: right outcome, but no word of the fixture |
| A limit of 5 minutes, as a property that a fixture can override | A set-up has no other limit in TUnit. 16 runs of `sform` and a sign-in should take about a minute. This is an estimate, because no run against a target was possible here | A setting, which nobody asked for |
| The step check covers `StepAsync` and every class named `*Steps` | `StepAsync` is the call that `Automation.Shared` can reach. The admin suite has a step class outside `Steps/` | Only `Step(…)`, only the shared folder |
| The fixture calls `sform account` first and has no renewal between its runs | One line instead of moving the orchestration of `CliTest` (homes, renewal, clean-up), which every CLI case uses and which cannot run here without a target | Moving it into a class of its own. [Part 5](2026-12-21%20Journeys.md) does not do it either: its `SformSession` runs `sform` as a machine only |
| A TUnit project for the engine's part | The order of events and the reports are TUnit's. A fake cannot show them | Only unit tests, and the probe's results in this spec |

## Later

- **The next fixtures:** `ConfigGetTests` (cases 368, 371, 372 and 375 read the same small configuration). In the admin suite, twelve graph tests create the same tree, but the mock keeps its data in the browser tab, so a fixture could serve them on a deployed target only.
- **More step classes:** granting a role in a project of the test's own, which both suites do. Phase 6 adds the steps that its journeys need.
- **The renewal of an expired session** in a fixture, when a set-up runs longer than a session lasts. It is in `CliTest` today, and it would then move into a class that both use.
- **States as data** (decision 14): the state of a fixture declared in a JSON model instead of code, with its loader chosen by the target's settings.
- **A set-up at the first read**, so that a fixture whose tests are all skipped in `[Before(Test)]` costs nothing. Today only a recording run whose `Recording:Tests` names other tests skips them there.
- **The unit tests of the libraries in CI:** no workflow runs them, nor those of `Automation.Shared`. So the tests of `OrganizationSteps`, of the set-up and of the new project run only by hand, with `dotnet test --solution 42.mono.slnx`.
