# 02 A first test

## What you will learn

Before a first test can run, its suite needs a setup, settings and a target. This chapter shows how the adapter finds the setup, how the settings are layered and chosen by profiles, why every test is skipped without a target, and how the target check refuses a target that cannot run the tests. The test itself is in [03 Browser tests](03-browser-tests.md), or in [04 Tests without a browser](04-tests-without-a-browser.md) for a command line.

## The setup of a suite

**The problem.** The runtime needs a few things that only the suite knows: where the suite documents its settings, how its users sign in, which test management systems hold its cases, which of its own settings are wrong, and whether the target is ready. It needs them before TUnit discovers the tests, because attributes such as `[ConfiguredRetry]` read the settings when TUnit registers the tests.

**The concept.** A suite has one class that implements `IUiAutomationSetup`, named by an attribute of the assembly: `[assembly: UiAutomationSetup<PlatformAutomationSetup>]`, or `[assembly: UiAutomationSetup(typeof(PlatformAutomationSetup))]`. Before discovery the adapter finds the attribute on the entry assembly, the test executable, and creates the setup with its parameterless constructor.

`ReadmeHint` is the only member a setup must give: where the suite documents its settings. Every other member has a default: no sign-in flow, no provider, no check of its own settings, no target check. The admin suite's `PlatformAutomationSetup` gives:

- the AuthKit sign-in (`AuthKitSignIn`);
- Testiny as its test management provider (`TestinyReporterProvider`);
- Claude as the reviewer of its recordings (`AnthropicRecordingReviewerProvider`);
- a `Validate` of its own keys, and a `CheckTargetAsync`.

The same file holds the other attributes of the assembly: `[assembly: ReportResults]`, which reports the tests that have no scope of their own ([08, The reporter contract](08-reporting.md#the-reporter-contract)), `[assembly: ConfiguredRetry]` ([06, Retries](06-selecting-and-shaping-runs.md#retries)) and `[assembly: BrowserStackSessionLimit]` ([06, Parallel limits](06-selecting-and-shaping-runs.md#parallel-limits)). There is no session class to write.

**Example.** What a suite writes. The admin suite names its setup in `PlatformAutomationSetup.cs`, with `[assembly: UiAutomationSetup<PlatformAutomationSetup>]` above the namespace. The one member the setup must give:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs#PlatformAutomationSetup.ReadmeHint -->
```csharp
public string ReadmeHint => "docs/Platform/UI.Admin.AutomationTests/automation-tests.md";
```

A member with a default is given only to change it. The CLI suite's target check signs its user in through `sform` and needs no page, so its setup turns off the page of the check:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliAutomationSetup.cs#CliAutomationSetup.TargetCheckUsesBrowser -->
```csharp
public bool TargetCheckUsesBrowser => false;
```

The sign-in flows, the providers and the target check have their own sections: [03, Sign-in flows](03-browser-tests.md#sign-in-flows-and-the-cached-storage-state), [07, Systems and providers](07-cases-and-test-management.md#systems-and-providers) and [The target check](#the-target-check).

**What goes wrong.**

- A type that is no setup. The generic form lets the compiler refuse it (`where TSetup : class, IUiAutomationSetup, new()`). The `typeof` form finds out at run time, when the adapter creates the setup, and every test fails with its message:

  <!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiAutomationSetupAttribute.cs#UiAutomationSetupAttribute.CreateSetup -->
  ```csharp
  internal IUiAutomationSetup CreateSetup()
  {
      if (!typeof(IUiAutomationSetup).IsAssignableFrom(SetupType) || SetupType.IsAbstract)
      {
          throw new InvalidOperationException($"[UiAutomationSetup] names {SetupType.FullName}, which is not a class implementing {nameof(IUiAutomationSetup)}.");
      }

      return Activator.CreateInstance(SetupType) as IUiAutomationSetup
          ?? throw new InvalidOperationException($"[UiAutomationSetup] could not create {SetupType.FullName}.");
  }
  ```

- No attribute at all. The suite still runs, with no sign-in flow, no reporter, and a skip reason that points nowhere: `UITESTS_Target__BaseUrl is not configured.`
- A wrong key of the suite. `Validate` adds one message per problem, and the load fails with all of them at once: `The UI automation settings are not valid:` and a line for each, such as `- Users:Pool:0:Password is required: the pool user types it on the AuthKit page of sform's device code; …` in the CLI suite. `Validate` runs only once there is a target.

**Reference.** [The setup of a project: `IUiAutomationSetup`](../readme.md#the-setup-of-a-project-iuiautomationsetup) has every member. [Adopt the framework in another project](../readme.md#adopt-the-framework-in-another-project) has the whole setup of a new suite.

## Settings layers and profiles

**The problem.** One suite runs against many targets: none, the local dev server, the admin UI's mock build, a deployed environment, in CI and on BrowserStack. The values differ from run to run, some of them are secrets, and none of them may be edited into the committed file for one run.

**The concept.** The settings load in layers, each over the one before:

1. `testsettings.json` next to the test assembly: the committed defaults;
2. `testsettings.<profile>.json` for each profile, in order;
3. `testsettings.local.json`: git-ignored, for the IDE;
4. the user secrets of the test assembly;
5. `UITESTS_*` variables, with `__` between the sections (`UITESTS_Target__BaseUrl`);
6. `--test-parameter Section:Key=value` on the command line.

A profile is a small file with what one kind of run changes. `UITESTS_PROFILE` names the profiles, comma-separated and applied in order (`UITESTS_PROFILE=mock,mobile`); `--test-parameter Profile=…` does the same. Secrets live only in the two layers that are never committed: the user secrets on a machine, and `UITESTS_*` variables in CI. A suite reads its own keys from the same layers with `Settings.Bind<T>("Section")`.

**Example.** The committed `Target` of the admin suite has an empty `BaseUrl`:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.json#$.Target -->
```json
{
  "BaseUrl": "",
  "Organization": "ui-tests",
  "Project": "automation",
  "View": "default",
  "SignIn": "AuthKit",
  "MockScenario": null,
  "EmailDomain": "example.com",
  "RoleProjects": {},
  "ApiTimeoutMs": 65000,
  "ApiWriteTimeoutMs": 185000
}
```

Its `dev` profile, `testsettings.dev.json`, sets one key over them, the local admin UI:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/testsettings.dev.json -->
```jsonc
{
  // The local admin UI: the Vite dev server of npm run dev (src/Platform/ui.admin/src) or of the Aspire host, on port
  // 5173 (the redirect URI of AuthKit staging), with the committed pool users of AuthKit staging (passwords in the user
  // secrets). It must be running: otherwise the target check fails every test.
  "Target": {
    "BaseUrl": "http://localhost:5173"
  }
}
```

The passwords of the pool go to the user secrets, by the position of each user in the pool:

```bash
cd src/Platform/UI.Admin.AutomationTests/src
dotnet user-secrets set "Users:Pool:0:Password" "…"
```

At its start the run logs which layers existed and the effective settings, with the secrets as `***`: `ui-automation: UI automation settings from testsettings.json, testsettings.dev.json, user secrets:`. Read that line first when a value is not the one you expect.

**What goes wrong.**

- A profile without its file. It fails at once, also without a target: `The profile 'nosuch' has no testsettings.nosuch.json in <directory>.` The directory is the test assembly's, so the project copies the files to its output (`<None Update="testsettings*.json" CopyToOutputDirectory="PreserveNewest" />`).
- A file that is not a JSON object: `testsettings.local.json must hold a JSON object.` Comments and trailing commas are allowed.
- A pool from two layers. `Users:Pool` does not merge by index: the highest layer that sets any `Users:Pool:<n>:Email` defines the whole pool, and the passwords of every layer apply to it by index. A layer that adds one user replaces the pool with that one user ([03 Browser tests](03-browser-tests.md) has the pool).

**Reference.** [Layers and profiles](../readme.md#layers-and-profiles) in the reference, with every section after it. The suites' profiles: [the admin suite's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#profiles) and [the CLI suite's](../../../../Platform/Cli.AutomationTests/automation-tests.md#configure).

## Skipping without a target

**The problem.** The suites are part of the solution, so `dotnet test --solution 42.mono.slnx` runs them on every machine and in every pull request, also where no admin UI or API runs. They must not fail there, and they must not hide that nothing ran.

**The concept.** Without `Target:BaseUrl`, the committed default, a suite is in skip mode. Nothing else of the settings is validated, and no session and no browser start. Every test that derives from `AutomationTest` or `UiTest` is skipped in its `Before(Test)` hook, with one reason that ends with the setup's `ReadmeHint`. A run whose tests are all skipped exits `0`.

**Example.** The reason, decided once for the run (`UiAutomationSession.SkipReason`). A replay of an earlier run's results skips every test too, with its own reason ([08 Reporting](08-reporting.md)):

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiAutomationSession.cs#UiAutomationSession.SkipReason -->
```csharp
public static string? SkipReason => settings switch
{
    null => null,
    { IsReplay: true } => $"Reporting:ReplayFile is set: the run sends {settings.Reporting.ReplayFile} to the reporters instead of running tests.",
    { IsConfigured: false } => UiAutomationSettings.NotConfiguredReason(setup?.ReadmeHint),
    _ => null,
};
```

**What goes wrong.**

- A job that forgot its target passes, with every test skipped. The reason is in each test's result and in the log: `ui-automation: UITESTS_Target__BaseUrl is not configured; see docs/Platform/Cli.AutomationTests/automation-tests.md. Every UI test is skipped.` The CLI suite's workflow therefore fails at once when it has neither its `target_url` input nor the environment's `UITESTS_TARGET_BASE_URL`.
- A plain test, which derives from neither base class, is not skipped. That is on purpose for the checks that need no target: the CLI suite's categories `SelfTest` and `Coverage`, and the admin suite's `Checks` and `Narration`.
- A filter that matches nothing exits `8`, not `0`. Check the category: `Area-Access`, not `Access` ([06 Selecting and shaping runs](06-selecting-and-shaping-runs.md)).

**Reference.** Skip mode in [Layers and profiles](../readme.md#layers-and-profiles), and [Limits](../readme.md#limits). The admin suite's [Run](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#run) and the CLI suite's [Run](../../../../Platform/Cli.AutomationTests/automation-tests.md#run).

## The target check

**The problem.** A target can answer and still be unable to run the tests: the organization of `Target:Organization` is missing, a pool user lost a membership, a machine's key was revoked. Without a check, every test fails on its own with another message, and a reporter records a run full of failures that say nothing about the product.

**The concept.** The setup's `CheckTargetAsync` runs once per run, at the end of the session's start and before any reporter creates a run. It gets a `TargetCheckContext`: the session, the settings, a leased pool user and a page signed in as that user. It throws when the target cannot run the tests, best a `TargetCheckException` whose message says what is wrong and what to fix.

A setup whose `TargetCheckUsesBrowser` is `false` gets the user without a page, and the check opens a browser only when it needs one. The CLI suite's check works so: it signs its user in through `sform` and needs a browser only to approve the device code.

The check runs in a scope of its own. Its artifacts are in `<run directory>/TargetCheck/CheckTarget/`, and it is not reported.

**Example.** The admin suite's setup hands the check to `PlatformTargetCheck`:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformAutomationSetup.cs#PlatformAutomationSetup.CheckTargetAsync -->
```csharp
public Task CheckTargetAsync(TargetCheckContext context, CancellationToken cancellationToken)
{
    ArgumentNullException.ThrowIfNull(context);
    return new PlatformTargetCheck(context.Page, context.Settings.Bind<PlatformTarget>(PlatformTarget.Section), context.User).RunAsync();
}
```

It opens the annotations of the target's organization, project and view, and refuses what does not load:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/PlatformTargetCheck.cs#PlatformTargetCheck.RunAsync -->
```csharp
public async Task RunAsync()
{
    var annotations = new AnnotationsPage(app, routes);
    await app.GotoAsync(routes.Annotations);
    await ExpectShownAsync(annotations.CatalogLoaded.Or(annotations.CatalogError).Or(app.NoAccessHeading).First, $"The annotations of {View}", app.ApiTimeoutMs);

    if (await app.NoAccessHeading.IsVisibleAsync())
    {
        throw await NoAccessAsync();
    }

    if (await annotations.CatalogError.IsVisibleAsync())
    {
        throw new TargetCheckException($"The annotations of {View} did not load for {user}: {await ErrorTextAsync(annotations.CatalogError)}");
    }

    if (!string.Equals(target.View, AppRoutes.DefaultView, StringComparison.Ordinal))
    {
        await CheckViewAsync();
    }

    if (target.RoleProjects.Count > 0)
    {
        await CheckRoleProjectsAsync();
    }
}
```

**What goes wrong.**

- A target that the check refuses. Every test fails at once with `UI automation is not available: The target check failed: <message>`, the message is logged once, and no reporter creates a run. For a view that does not exist: `Target:View 'x' was not found in acme/billing: the project's views are default, staging. Create it on the project's Views page (New view, an Administrator; …) or fix Target:View.` `[ConfiguredRetry]` never retries it: fix the target or the settings.
- Nothing listens on the target. The check opens the first page of the run, so on the `dev` profile without a running admin UI it fails with `net::ERR_CONNECTION_REFUSED at http://localhost:5173/login`.
- A page in a check without one: `The target check has no page: the setup's TargetCheckUsesBrowser is false. …`.
- A membership of another pool user. The check leases one user, so a missing membership of another pool user shows only in that user's tests.

**Reference.** [The target check](../readme.md#the-target-check) in the reference. The suites' checks, with their messages: [the admin suite's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-target-check) and [the CLI suite's](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-target-check).

## Try it

Run the CLI suite's Elementary set without a target. It needs a build and nothing else: each test is skipped with the reason, and the run exits `0`:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
```

Name a profile that does not exist. It needs nothing either: every test fails at once with the settings' message, and the run exits `2`:

```bash
UITESTS_PROFILE=nosuch dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
```

Let the target check refuse an organization that the target does not have. It needs no secret, but it needs the admin UI's mock build on `http://localhost:5174` (`npm run dev:mock`: [The mock target](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-mock-target)) and the browsers of the pinned Playwright:

```bash
UITESTS_PROFILE=mock dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/SignInTests/SignIn_ShowsOrganizations" --test-parameter Target:Organization=nosuch
```

The test fails with `UI automation is not available: The target check failed: Target:Organization 'nosuch' was not found: …`, and the message names the folder of the check's artifacts. Without the `--test-parameter`, the same test passes.

## Where to go next

- [03 Browser tests](03-browser-tests.md): the test itself on a page, its page objects, its steps and its users.
- [04 Tests without a browser](04-tests-without-a-browser.md): a test of a command line.
- [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md): the categories and `--treenode-filter`.
- [16 Troubleshooting](16-troubleshooting.md): the messages of the settings and the checks.
