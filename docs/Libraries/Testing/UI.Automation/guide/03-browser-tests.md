# 03 Browser tests

## What you will learn

How a test of the admin UI gets a signed-in page, and how page objects and steps make it read like its case. How the pool of users, the layouts and the mock target decide as whom and where a test runs, and where its browser comes from.

## `UiTest`

**The problem.** A browser test needs a lot before its first line: a browser, a context with the target as its base URL and the run's timeouts, a pool user who is signed in, a trace, and a cleanup that also runs when the test fails. Written in each test, that setup drifts from test to test, and a failure leaves no evidence behind.

**The concept.** `UiTest` is the base class of a test with a page. Before each attempt its scope leases a pool user, opens a context of the session's browser signed in as that user, starts its trace (unless `Execution:Trace` is `Off`) and opens `Page`. After the attempt it keeps the screenshot, trace and video per the `Execution` policies, writes `console.log`, closes the context, returns the user and reports the result. The members that are not about the page (`User`, `Data`, `Scope`, `RequiredUser`, `CleanUpAsync`, `GetSkipReason`) come from `AutomationTest`, the base of tests without a browser ([04](04-tests-without-a-browser.md)).

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiTest.cs#UiTest -->
```csharp
public abstract class UiTest : AutomationTest
{
    // The page of the test's context.
    protected IPage Page => Scope.Page;

    protected IBrowserContext Context => Scope.Context;

    // False for a test that signs in itself on its page. That page is traced, and a trace keeps what every action typed:
    // a test that types a pool user's password keeps it in its trace.zip, so turn its trace off (Execution:Trace Off).
    protected virtual bool SignedIn => true;

    // A UI test always opens its page before the test.
    protected sealed override bool UsesBrowser => true;

    private protected override bool StartsSignedIn => SignedIn && LeasesUser;
}
```

A suite derives its own base class from `UiTest`. The admin suite's is `PlatformTest`: it adds the target's settings (`Target`), the routes of the project the test acts in (`Routes`), the app's shell (`App`) and the generated data (`PlatformData`). A test is a `[Test]` method of a class over that base. This one is the first case of the catalogue. Its context starts signed in, so the test never sees the sign-in page:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Access/SignInTests.cs#SignInTests.SignIn_ShowsOrganizations -->
```csharp
[Test]
[Elementary]
[TestCase(1)]
[NoInputModel("It only opens the Organizations page and looks at the card of the target's organization.")]
public async Task SignIn_ShowsOrganizations()
{
    var organizations = new OrganizationsPage(App, Routes);
    await Step(1, "Open the Organizations page");
    await organizations.OpenAsync();

    await Expect(organizations.Heading).ToBeVisibleAsync();
    await Expect(App.UserMenu).ToBeVisibleAsync();
    await Step(2, "Look at the target organization's card");
    await Expect(organizations.Organization(Target.Organization)).ToBeVisibleAsync();
    await Expect(organizations.Project(Target.Organization, Target.Project)).ToBeVisibleAsync();
}
```

`[Elementary]` is in [06](06-selecting-and-shaping-runs.md), `[TestCase]` in [07](07-cases-and-test-management.md), `[NoInputModel]` in [10](10-scenario-models.md#a-test-without-data).

**What goes wrong.**

- TUnit creates the instance of a test class before the test's scope begins. A page object made in a field initializer reads `Page` too early and fails with `The test has not begun; use its scope from the test body or a Before(Test) hook of the derived class.` Create page objects in the test body.
- TUnit creates an instance per attempt, so everything on the instance belongs to one attempt ([01, A session and a test's scope](01-overview.md#a-session-and-a-tests-scope)). A static field shares state between tests and between attempts.
- A cleanup in an own `[After(Test)]` hook runs while the result is still Passed, so its failure is reported wrong. Override `CleanUpAsync` instead: its failure fails the attempt and decides a retry.
- Without `Target:BaseUrl` every test is skipped with `UITESTS_Target__BaseUrl is not configured; see docs/Platform/UI.Admin.AutomationTests/automation-tests.md.` ([02](02-first-test.md)).

**Reference.** [Tests: `UiTest`](../readme.md#tests-uitest), [Artifacts](../readme.md#artifacts), the admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test).

## Page objects

**The problem.** A test that writes its locators inline breaks in many places when a label changes, and it reads as a list of selectors instead of as its case. The admin UI also changes its layout with the viewport: the same action is a toolbar button on a desktop and an entry of the command palette on a phone.

**The concept.** A page object is a class for a page, or for a part that several pages share, in `Pages/` of the project that drives the surface: for the admin UI `src/Platform/UI.Admin.Automation/src/Pages/`, which the admin suite and the journeys share. It holds the page's locators, by role, label and text, and its actions. An action returns once its effect shows: the page it opens, its dialog closed, its toast. The test then asserts only the text it cares about. `App` is the shell around every page: its ready state, the navigation, the toasts and the user menu. Every page load goes through `App.GotoAsync`, relative to `Target:BaseUrl`. Page objects are `partial`, so a section of the catalogue adds its members in `<Type>.<Section>.cs`, such as `LoginPage.ACC.cs`. A page object branches on the viewport as the app does (`App.IsPhone`, `App.HasDockedSidebar`), so the test does not.

**Example.** `LoginPage` is a small one:

<!-- excerpt: src/Platform/UI.Admin.Automation/src/Pages/LoginPage.cs#LoginPage -->
```csharp
public sealed partial class LoginPage(App app)
{
    public ILocator Heading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "Sign in to 2S Admin" });

    public ILocator ContinueWithAuthKit => app.Page.GetByRole(AriaRole.Button, new() { Name = "Continue with AuthKit" });

    // Shown instead of ContinueWithAuthKit when the browser is signed in already.
    public ILocator Continue => app.Page.GetByRole(AriaRole.Link, new() { Name = "Continue", Exact = true });

    // path: the login route, by default plain /login; AppRoutes.Login(returnTo, error, …) adds its query.
    public async Task OpenAsync(string path = "login")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        await app.GotoAsync(path);
        await Expect(Heading).ToBeVisibleAsync();
    }
}
```

The base class creates `App` once per attempt, with the target's mock scenario, its waits for the API, and the scope's `AddSecret`, by which a page object registers a credential that a page shows once ([Secrets in a failure](../readme.md#secrets-in-a-failure)):

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformTest.cs#PlatformTest.App -->
```csharp
protected App App => app ??= App.Of(Scope, Page, Target);
```

**What goes wrong.**

- A locator that matches nothing fails after Playwright's timeout, `Execution:ExpectTimeoutMs` or `Execution:ActionTimeoutMs` (10 s each by default). The report puts the step that was running in front of Playwright's message ([Steps and `Because`](#steps-and-because)).
- A locator whose generated text reads badly in a recording, such as one by a regular expression, gets a name with `Locator.Describe("…")`, as `App.UserMenuOf` does with `.Describe("the user menu")`.
- A `Regex` with an option that Playwright refuses throws `Unsupported RegularExpression flags`, but only when the call runs. The suite's plain test `RegexOptionsTests` (category `Checks`, no target) finds it in the sources.
- A `Task.Delay` makes a test slow and still flaky. Playwright's `Expect` waits up to its timeout; the admin suite's waits for the API (`App.ApiTimeoutMs`, `App.ApiWriteTimeoutMs`) also end on the UI's error state and throw its text.

**Reference.** The admin suite's [Write a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#write-a-test), which lists its page objects and their rules.

## Steps and `Because`

**The problem.** A failure in a long test says which assertion failed, not what the test was doing at that moment. A reader of its trace or its recording cannot tell which step of the case it reached. And the generated caption of an assertion, such as a count of `0`, does not say what the count means.

**The concept.** A test marks the steps of its case as it goes, and the platform turns each mark into the evidence of that step:

- `Step(n, "…")` starts step `n` of the case that the test links and ends the step before. Call it once at the start of each step of the case, in the case's order, in the test method itself and not in a helper.
- The title is the step's action in the UI's words: its strings, no placeholders, no expected result.
- A step becomes three things: a tracing group named `Step <n> · <title>`, which the trace viewer shows; the name of a failure in the report, while it is the step that runs; and, in recording mode, a chapter of the video with the case step's expected result.
- `Step("…")` without a number marks a step that is not one of the case's, numbered by its position.
- `Because("…")` gives the next assertion, the next `Expect(…)`, the sentence a recording shows instead of the generated one (a recording calls it a verification, [09, The timeline, captions and chapters](09-recordings.md#the-timeline-captions-and-chapters)).
- `Verify("<what holds>", () => …)` runs a check that is no `Expect(…)`: the name and the content of a downloaded file, a recorded request, an answer of the API. A recording knows only Playwright's assertions, so such a check needs a sentence to be seen at all, and the QA review counts it as evidence with it. Prefer an `Expect` where one can make the check. Always await it.
- `HideActionsAsync()` hides a recording's action labels until its handle is disposed, around an action that types a secret.

**Why a number, and not the position.** The number is not a counter. It is the number of the step in the linked case, and it ties the code to that step. The title is the test's own words, so it cannot be the tie; the runtime keeps each step's position too, apart from its number. A number taken from the position would tie the code to the case by order alone:

- A step done in a loop, or a number chosen by the data, has no position that matches the case. The CLI suite's `KeyValueAuditTests` picks the step of each operation from a table, inside a loop.
- Code moved in a refactoring would take the case's expected results to other code, in the recording and in its QA review, and nothing would say so. With the number in the code, the admin suite's narration checks compare what the test says with its order and with the case, from the source and without a target.

Sharing steps between tests needs no counter either. A shared action is a step class that never calls `Step`, and each test says which step of its own case the action is ([12, Keeping the narration in the test](12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test)).

**Example.** The admin suite's example of a narrated test, ANN-BLK-01. That is the case's reference, by which the catalogue names it; in Testiny it is case 2, the id that `[TestCase]` takes ([07, Case links](07-cases-and-test-management.md#case-links)). Its key and its filter come from a JSON model, `declared`, whose placeholder `<r>` the test names before it fills the model ([10](10-scenario-models.md)):

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Tests/Annotations/AnnotationBulkCreateTests.cs#AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid -->
```csharp
[Test]
[MethodDataSource(nameof(Responsibilities))]
[Elementary]
[TestCase(2)]
[UserRole(Role.Editor)]
public async Task Annotations_CreateResponsibility_AppearsInGrid(AnnotationFilterModel declared)
{
    ArgumentNullException.ThrowIfNull(declared);

    Placeholders.Set("r", PlatformData.AnnotationPart());
    var model = Fill(declared);
    var key = model.Key;
    var annotations = new AnnotationsPage(App, Routes);
    await Step(1, "Open the Annotations page");
    await annotations.OpenAsync();

    // An empty view (a fresh local target) shows its empty state instead of the grid.
    var items = Page.ViewportSize is { Width: < AnnotationsPage.GridWidth } ? annotations.AnnotationList : annotations.AnnotationGrid;
    await Expect(items.Or(annotations.EmptyState)).ToBeVisibleAsync();
    await Expect(annotations.Filter).ToBeVisibleAsync();

    await Step(2, "Click \"Bulk create\"");
    var bulkCreate = await annotations.OpenBulkCreateAsync();
    await Expect(bulkCreate.Keys).ToBeVisibleAsync();

    await Step(3, "Type the new key into \"Keys\"");
    await bulkCreate.EnterKeysAsync(key);
    await Expect(bulkCreate.Summary).ToHaveTextAsync("1 new");
    await Expect(bulkCreate.ReviewRow(key)).ToContainTextAsync("New");

    await Step(4, "Click \"Create 1 annotation\"");
    await bulkCreate.CreateAsync(1);
    await Expect(bulkCreate.Result).ToHaveTextAsync("Created 1 annotation.");
    await Because("the result replaces the form");
    await Expect(bulkCreate.Keys).ToHaveCountAsync(0);
    await Because("no toast is shown");
    await App.ExpectNoToastAsync();

    await Step(5, "Click \"Done\"");
    await bulkCreate.CloseAsync();

    await Step(6, "Filter the annotations by the key");
    await annotations.FilterAsync(model.Filter);
    await Expect(annotations.Item(key)).ToBeVisibleAsync();

    await Step(7, "Open the annotation's page");
    var detail = new AnnotationDetail(App, Routes);
    await detail.OpenAsync(key);
    await Expect(detail.Identity).ToHaveTextAsync(key);
}
```

**What goes wrong.**

- A failure in step 4 is reported as `Step 4 · Click "Create 1 annotation": <Playwright's message>`, in `results.jsonl` and in the Testiny comment. TUnit's own reports show the exception as it was thrown, without the step, and a secret of the test in it as `***` ([Secrets in a failure](../readme.md#secrets-in-a-failure)).
- `Step(0, …)` throws `The steps of a case are numbered from 1.`
- Numbers that do not match the case fail the suite's narration checks, with a message such as `<Class>.<Method> (Tests/<file>:<line>): the steps are 1, 2, 4; case 2 has 3 steps, so they are 1, 2, 3.` The checks and the snapshot of the cases' steps are in [09](09-recordings.md).
- `Because` is a marker in the trace. In a run without a trace it changes nothing, so it never replaces an assertion. `Verify` runs its check in every run.
- The sentence of `Verify` is written to the trace. A secret in it must be registered before, with `Scope.AddSecret`; then it shows as `***`.
- A check for something that must *not* show can pass for the wrong reason. `ToHaveCountAsync(0)` waits until the count is 0, so for a toast, which closes by itself after some seconds, it passes for a wrong toast too. The admin suite's `App.ExpectNoToastAsync()` gives a closing toast one second and then watches for another second that none comes.

**Reference.** [Steps](../readme.md#steps), the admin suite's [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test).

## Sign-in flows and the cached storage state

**The problem.** A sign-in through the real identity provider takes seconds, and every test would depend on the sign-in page. A bypass in the application would test something that users never run. And a trace of a sign-in keeps the password that was typed.

**The concept.** An `ISignInFlow` is the suite's sign-in on the application's real page. The setup registers its flows (`SignInFlows`), and `Target:SignIn` names one of them: `AuthKit` for the Platform's deployed targets, or `None` for a target that is signed in already, such as the mock build. The runtime's `StorageStateCache` runs the flow once per pool user per session, in a throw-away context without trace, video or storage state. It keeps the captured storage state, the cookies and the local storage, in memory only. Every later test of that user starts from it. A test that ends signed in refreshes it; `IsSignInStorageItem` names the local storage items that carry over, such as the rotating tokens `workos:*` of AuthKit. A test that ends signed out (`IsSignedOutAsync`) drops it, and the user's next test signs in again.

```mermaid
sequenceDiagram
    participant First as First test of a user
    participant Later as Later test of the user
    participant Cache as StorageStateCache
    participant Flow as ISignInFlow
    First->>Cache: the user's storage state
    Cache->>Flow: SignInAsync in a throw-away, untraced context
    Flow-->>Cache: signed in
    Cache-->>First: the captured state
    First->>Cache: ended signed in: refresh the state
    Later->>Cache: the user's storage state
    Cache-->>Later: the cached state, no sign-in
```

**Example.** The contract:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Access/ISignInFlow.cs#ISignInFlow -->
```csharp
public interface ISignInFlow
{
    // What Target:SignIn names, e.g. "AuthKit".
    string Name { get; }

    // Whether Users:Pool:<n>:Password is required for this flow.
    bool RequiresPassword => true;

    // Starts on a blank page of a context whose BaseURL is Target:BaseUrl and returns once the application shows the
    // user as signed in. Throws when the sign-in fails.
    Task SignInAsync(IPage page, TestUser user, CancellationToken cancellationToken);

    // Whether the page shows the user as signed out (e.g. it was sent to the identity provider). Asked at the end of
    // every test that started signed in; true drops the user's cached state, so the next test of the user signs in again.
    ValueTask<bool> IsSignedOutAsync(IPage page, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(false);
    }

    // Whether a local storage item belongs to the sign-in, e.g. a refresh token the identity provider rotates on use.
    // When a test ends signed in, these items and every cookie of its context replace those of the cached state, so the
    // next test of the user starts from tokens that are still valid; the application's other items (preferences) stay
    // as captured right after the sign-in. None by default: only the cookies are carried over.
    bool IsSignInStorageItem(string origin, string name)
    {
        return false;
    }
}
```

The admin suite registers its flow, `AuthKitSignIn` in `src/Platform/UI.Admin.Automation/src/Access/AuthKitSignIn.cs` (the journeys register the same flow), on the shared `AuthKitSignInFlow` of `42.Platform.Automation.Shared`:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs#PlatformAutomationSetup.SignInFlows -->
```csharp
public IReadOnlyList<ISignInFlow> SignInFlows { get; } = [new AuthKitSignIn()];
```

**What goes wrong.**

- A name that no flow has fails the settings: `Target:SignIn 'x' names no sign-in flow; use one of: None, AuthKit.`
- A pool user without a password, with a flow that needs one, fails them too: `Users:Pool:0:Password is required by the sign-in flow AuthKit; set it in the user secrets or UITESTS_Users__Pool__0__Password.`
- A sign-in that fails fails the test with `The sign-in flow AuthKit failed for Users:Pool:0 (u-…): <exception type>: <message>`, with the e-mail and the password as `***`, and keeps `sign-in-failure.png` in the test's folder. In the admin suite this means that the AuthKit hosted page changed, or that an item of the AuthKit checklist is missing.
- A test that signs in itself on its page sets `SignedIn` to `false`. Its page is traced, and the trace keeps what was typed: turn `Execution:Trace` off for it. Every trace of a signed-in test holds the context's cookies and tokens, so keep traces where the test results are private.

**Reference.** [Sign-in](../readme.md#sign-in), [`Target`](../readme.md#target) (`SignIn`), the admin suite's [AuthKit checklist](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#authkit-checklist).

## The pool of users and `[UserRole]`

**The problem.** Tests that run in parallel against a deployed target cannot share one account: a sign-out or a change of one test would break another. And a test of a Reader must not run as an Owner by chance, or it passes on actions that a Reader never gets.

**The concept.** `Users:Pool` lists pre-provisioned users with their `Roles` in the target. A test leases one user for its duration, and no user is held by two running tests. So the pool bounds the parallelism: `Execution:MaxParallelTests` is lowered to the pool size. A test says which user it needs with `RequiredUser`, a `UserRequirement`: any user, a role, any of some roles, and `Except` the roles it must not have. The Platform's suites say it with `[UserRole(Role.X)]` on the method or its class, where the method's wins. A `Role` is what a test needs, not a role of the pool: `Role.Editor` accepts any of four Platform roles, and the pool lists the Platform roles in `Roles`. `PlatformRoles.RequirementOf` turns the `Role` into the requirement. `Target:RoleProjects` can map a role to a project where every pool user holds exactly that role; a test of that role then acts there (`Routes`) with any pool user. `LeaseAnotherUserAsync` leases a second user for a test that needs two, such as an invitation and its acceptance.

**Example.** The admin suite's committed pool; the passwords are in the user secrets:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.json#$.Users -->
```json
{
  "LeaseTimeoutSeconds": 120,
  "Pool": [
    { "Email": "ui-test-owner-1@42for.software", "DisplayName": "Auto Owner1", "Roles": [ "Owner" ] },
    { "Email": "ui-test-owner-2@42for.software", "DisplayName": "Auto Owner2", "Roles": [ "Owner" ] },
    { "Email": "ui-test-admin-1@42for.software", "DisplayName": "Auto Admin1", "Roles": [ "Administrator" ] },
    { "Email": "ui-test-admin-2@42for.software", "DisplayName": "Auto Admin2", "Roles": [ "Administrator" ] },
    { "Email": "ui-test-contributor-1@42for.software", "DisplayName": "Auto Contributor1", "Roles": [ "Contributor" ] },
    { "Email": "ui-test-contributor-2@42for.software", "DisplayName": "Auto Contributor2", "Roles": [ "Contributor" ] },
    { "Email": "ui-test-reader-1@42for.software", "DisplayName": "Auto Reader1", "Roles": [ "Reader" ] },
    { "Email": "ui-test-reader-2@42for.software", "DisplayName": "Auto Reader2", "Roles": [ "Reader" ] }
  ]
}
```

What each `Role` accepts of the pool's Platform roles:

<!-- excerpt: src/Platform/Automation.Shared/src/Role.cs#Role -->
```csharp
public enum Role
{
    // Any pool user.
    Any,

    // Contributor, ContributorWithSecrets, Administrator or Owner: may create and edit.
    Editor,

    // Administrator or Owner.
    Admin,

    // ContributorWithSecrets, Administrator or Owner: may handle secrets.
    Secrets,

    // Owner, also of the target's organization (Users:Pool lists Owner for an organization Owner).
    Owner,

    // Exactly Contributor.
    Contributor,

    // Exactly Reader.
    Reader,
}
```

The test of [Steps and `Because`](#steps-and-because) acts as `[UserRole(Role.Editor)]`, so it leases an Owner, an Administrator, a ContributorWithSecrets or a Contributor; of the committed pool, one of its Owners, Administrators or Contributors.

**What goes wrong.**

- No user of the pool can ever match: the test is Blocked, a result of its own for a test that never reached the product ([16, Blocked tests](16-troubleshooting.md#blocked-tests)), with `No user of Users:Pool has role Reader; the pool has 8.` The mock skips such a test instead, with its reason ([The mock target](#the-mock-target)).
- Every matching user is leased for longer than `Users:LeaseTimeoutSeconds`: the test is Blocked with `No free user with role Owner within 120 s; the pool has 8, 4 leased.`
- A pool set in a higher layer of the settings replaces the committed pool entirely ([02, Settings layers and profiles](02-first-test.md#settings-layers-and-profiles)): the highest layer that sets any `Users:Pool:<n>:Email` defines it, and the passwords of every layer apply by index. A lone entry in the user secrets or in a `UITESTS_*` variable makes a pool of one user.
- A report never shows a user's e-mail: a user is `Users:Pool:<n> (u-<hash of the e-mail>)`.

**Reference.** [`Users`](../readme.md#users), the admin suite's [Users and roles](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#users-and-roles), the CLI suite's [`Users` and roles](../../../../Platform/Cli.AutomationTests/automation-tests.md#users-and-roles).

## The layouts: `[DesktopOnly]` and `[PhoneOnly]`

**The problem.** The admin UI has a desktop layout and a phone layout. A case of the docked sidebar means nothing on a phone, and a case of the phone's filter sheet means nothing on a desktop. Run on the other layout, such a test fails for a reason that is not a bug.

**The concept.** A test runs on both layouts by default. The `mobile` profile emulates a Pixel 7 (`Browser:Device`), and the page objects branch on the viewport as the app does. A test of one layout carries `[DesktopOnly]` or `[PhoneOnly]`, which add the categories `DesktopOnly` and `PhoneOnly`. `PlatformTest.GetSkipReason` reads them before the lease: a `[DesktopOnly]` test is skipped below `App.DockedSidebarWidth` (1024 px), a `[PhoneOnly]` test at `App.PhoneWidth` (640 px) and wider. Such a skip costs no lease, no context and no page. In the catalogue's Mode column ([07, Catalogues](07-cases-and-test-management.md#catalogues)) these are D and Ph.

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Attributes/DesktopOnlyAttribute.cs#DesktopOnlyAttribute -->
```csharp
public sealed class DesktopOnlyAttribute() : CategoryAttribute(PlatformCategories.DesktopOnly);
```

**Example.** The `mobile` profile:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.mobile.json#$.Browser -->
```json
{
  "Device": "Pixel 7"
}
```

**What goes wrong.**

- A test of the wrong layout is skipped with its reason: `Desktop only: the viewport is 412 px wide (Pixel 7), below the desktop layout's 1024 px.` or `Phone only: the viewport is 1440 px wide, not below the phone layout's 640 px.`
- A test without an attribute runs on both layouts and branches where they differ, as the test of [Steps and `Because`](#steps-and-because) does with `Page.ViewportSize` and `AnnotationsPage.GridWidth`.
- From 1024 to 1279 px the docked sidebar starts as an icon rail, whose links have no names. A test that needs the names sets the viewport itself, as `NavigationMenuTests.Sidebar_Unpin_MovesMenuBehindButtonAndIsKept` does with `Page.SetViewportSizeAsync(1440, 900)`.
- Firefox does not emulate a phone's `isMobile`: the settings warn, and the viewport, the user agent and touch stay.

**Reference.** [`Browser`](../readme.md#browser) (`Device`, `Viewport`), the admin suite's [Profiles](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#profiles) and [The catalogue](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-catalogue) (the modes).

## The mock target

**The problem.** A deployed target needs an environment, pool users with passwords and an identity provider. Without one, a developer or a pull request could not run a browser test at all, and nobody could check the page objects against the UI.

**The concept.** The admin UI's mock build serves the API with MSW in the browser and has Ada Lovelace signed in. The suite runs against it without a deployed environment and without a secret. The `mock` profile targets it: `Target:SignIn` `None`, so no sign-in flow runs; `Target:MockScenario` `default`, so the first navigation of each test carries `?mock-scenario=default` and every test starts from the scenario's seed; eight placeholder pool users, who all stand for Ada; and `Target:RoleProjects` for the Contributor and Reader tests. The mock's data lives in the tab's `sessionStorage`: what a test creates is gone with its page. A test that needs the mock, such as another scenario, its seed data or a `window.storytellerMock` hook, carries `[MockOnly("<why>")]` and is skipped on a deployed target. `PlatformTest.MockApi` works on the mock only.

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.mock.json#$.Target -->
```json
{
  "BaseUrl": "http://localhost:5174",
  "Organization": "acme",
  "Project": "billing",
  "View": "default",
  "SignIn": "None",
  "MockScenario": "default",
  "ApiTimeoutMs": 15000,
  "ApiWriteTimeoutMs": 15000,
  "RoleProjects": {
    "Contributor": "acme/shipping",
    "Reader": "northwind/portal"
  }
}
```

**Example.** How the suite tells the mock from a deployed target:

<!-- excerpt: src/Platform/UI.Admin.Automation/src/PlatformTarget.cs#PlatformTarget.IsMock -->
```csharp
public bool IsMock => !string.IsNullOrWhiteSpace(MockScenario) || string.Equals(SignIn, NoSignIn, StringComparison.OrdinalIgnoreCase);
```

**What goes wrong.**

- Nothing serves the mock on its port: the target check fails, and every test fails at once with `UI automation is not available: The target check failed: …` ([02](02-first-test.md)).
- Without `Target:MockScenario` `default`, `npm run dev:mock` starts its `showcase` dataset, which has no `acme`, and the target check says `Target:Organization 'acme' was not found: …`.
- A `[MockOnly]` test on a deployed target is skipped with `Mock only: <why>.`, such as `Mock only: the new-user scenario, a signed-in user without an account.`
- `MockApi` on a deployed target throws `MockApi works on the admin UI's mock build only (Target:MockScenario set or Target:SignIn None); mark the test [MockOnly(…)], or write through a second page (OpenSecondPageAsync) on a deployed target.`
- A role that no placeholder user holds and that `Target:RoleProjects` does not map is skipped on the mock: `The mock has no user with <requirement>: every user of its Users:Pool stands for Ada Lovelace, and Target:RoleProjects maps no project to <role>.` A deployed target blocks such a test instead: there it is a gap of the environment.
- The mock is not the API. A run that passes on the mock says nothing about the API's own rules, such as the role checks of a Release build.

**Reference.** The admin suite's [The mock target](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-mock-target) and [Profiles](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#profiles).

## Browser providers: local and BrowserStack

**The problem.** A test must run in the browsers that people use, not only in the Chromium of one machine, and a CI job may have no browsers installed. The test's code should not change with where its browser runs.

**The concept.** `Browser:Provider` names where the browsers come from. `Local`, the default, launches one browser of the installed Playwright per session: `Browser:Engine` `chromium`, `firefox` or `webkit`, or a branded Chromium with `Browser:Channel`. Each test gets a context of its own in it. `BrowserStack` connects the installed Playwright client to BrowserStack's Playwright endpoint, by default with a session per test (`BrowserStack:SessionPerTest`), marked passed or failed when the test releases its browser. The test sees the same `Page` either way. A phone is emulated (`Browser:Device`) in BrowserStack's desktop browsers exactly as it is locally. A third provider is a change of the runtime today ([15, A browser provider](15-extending-the-platform.md#a-browser-provider)).

**Example.** The admin suite's profile `browserstack-win-chrome`:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.browserstack-win-chrome.json#$.Browser -->
```json
{
  "Provider": "BrowserStack"
}
```

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.browserstack-win-chrome.json#$.BrowserStack -->
```json
{
  "Os": "Windows",
  "OsVersion": "11",
  "Browser": "chrome",
  "BrowserVersion": "latest",
  "Resolution": "1920x1080"
}
```

Tests that run only with one provider or engine (`[RequiresProvider]`, `[RequiresEngine]`) and the limit of BrowserStack's sessions (`[BrowserStackSessionLimit]`) are in [06](06-selecting-and-shaping-runs.md).

**What goes wrong.**

- The local browsers are not installed: the session's start fails, and with it every test, with `The chromium browser did not launch; install it with 'pwsh bin/<configuration>/net10.0/playwright.ps1 install chromium' in the test project. …`
- BrowserStack without its credentials fails the settings: `BrowserStack:Username is required when Browser:Provider is BrowserStack; set it in the user secrets or UITESTS_BrowserStack__Username.`
- Wrong credentials show only on the first test, which is Blocked with BrowserStack's answer (`Invalid username or password`): nothing connects at the start.
- A Playwright server refuses a client of another major and minor version. `Microsoft.Playwright` is pinned to 1.63.0, the newest version that BrowserStack lists; the message names the client's version and BrowserStack's table.
- A `localhost` target, such as the mock, needs BrowserStack Local.
- Recording mode needs local browsers: `Recording:Enabled needs Browser:Provider Local; it is BrowserStack.`

**Reference.** [Browser providers](../readme.md#browser-providers), [`BrowserStack`](../readme.md#browserstack), the admin suite's [BrowserStack](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#browserstack) and [Playwright 1.63](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#playwright-163).

## Try it

The sign-in cache's own tests need nothing, no target and no browser:

```bash
dotnet test --project src/Libraries/Testing/UI.Automation.Runtime/test --filter-class "*StorageStateCacheTests"
```

The tests of this chapter need the browsers of the pinned Playwright, the TypeScript SDK and the admin UI's mock build, but no secret:

```bash
# once: build the suite and install its browsers
dotnet build src/Platform/UI.Admin.AutomationTests/src
pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 install chromium

# once: the TypeScript SDK; then, in a second terminal, the mock build on http://localhost:5174
(cd src/Platform/Storyteller/sdk.typescript/src && npm ci && npm run build)
(cd src/Platform/ui.admin/src && npm ci && npm run dev:mock)

# the first test of this chapter, with its trace kept
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/SignInTests/SignIn_ShowsOrganizations" --test-parameter Execution:Trace=Always

# the layouts: the [PhoneOnly] test runs and the two [DesktopOnly] tests are skipped with their reason; without mobile, the other way round
UITESTS_PROFILE=mock,mobile dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/NavigationDetailPanelTests/*"
```

The trace of the first test is `trace.zip` in `TestResults/artifacts/<runId>/Tests.Access.SignInTests/SignIn_ShowsOrganizations/` under the suite's `bin/Debug/net10.0/`. `pwsh src/Platform/UI.Admin.AutomationTests/src/bin/Debug/net10.0/playwright.ps1 show-trace <trace.zip>` shows its two steps as the groups `Step 1 · Open the Organizations page` and `Step 2 · Look at the target organization's card`.

## Where to go next

- [04 Tests without a browser](04-tests-without-a-browser.md): `AutomationTest`, the base of `UiTest`, for a command line against the same target.
- [05 Test data](05-test-data.md): `Data`, `PlatformData` and the rules that let runs share a target.
- [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md): the categories, the filters, the retries and the parallel limits.
- [09 Recordings](09-recordings.md): what the steps become in recording mode, and the checks of the narration.
