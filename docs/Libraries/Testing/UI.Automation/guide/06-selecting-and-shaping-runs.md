# 06 Selecting and shaping runs

## What you will learn

A suite has hundreds of tests, and a run rarely needs all of them. This chapter shows how categories group tests and how a filter picks a run from them. It shows how a test states what it needs from a run, how the run limits parallel tests and runs failed tests again, which small set is meant to gate a pull request, and which target-free checks gate one today.

The concepts act at different moments of a test's way through a run:

```mermaid
flowchart TD
    A["Discovery: the categories, the Serial group, the retry limit"] --> B{"Does --treenode-filter select the test?"}
    B -- no --> B1["Not in the run"]
    B -- yes --> C{"Registration: does a skip attribute such as [RequiresProvider] skip it?"}
    C -- yes --> C1["Skipped, no hook runs"]
    C -- no --> D["Waits for a slot: Execution:MaxParallelTests, BrowserStack:MaxParallelSessions"]
    D --> E{"Does GetSkipReason give a reason?"}
    E -- yes --> E1["Skipped with the reason"]
    E -- no --> F["Leases a pool user, waiting up to Users:LeaseTimeoutSeconds"]
    F --> G["The test runs"]
    G --> H{"Failed, RetryPolicy agrees and attempts are left?"}
    H -->|"yes, as a new instance"| F
    H -- no --> I["Reported: the last attempt"]
```

## Categories

**The problem.** A run selects tests by what they are: the gate set, a section of the product, the tests that change shared state. A filter on class names breaks when a class is renamed or a test moves. A run needs labels that stay with the test.

**The concept.** A category is a label on a test. The library names the shared ones in `AutomationCategories`, so a filter means the same in every project:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Abstractions/src/AutomationCategories.cs#AutomationCategories -->
```csharp
public static class AutomationCategories
{
    // The small, fast set that gates a pull request.
    public const string Elementary = "Elementary";

    // Tests that run alone, after the parallel ones, and restore what they change.
    public const string Serial = "Serial";

    // Housekeeping that is skipped unless asked for, e.g. purging generated data or replaying a results file.
    public const string Maintenance = "Maintenance";

    // The prefix of an area category: [Area("Annotations")] is the category "Area-Annotations".
    public const string AreaPrefix = "Area-";

    public static string Area(string area)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);
        return AreaPrefix + area;
    }
}
```

**Example.** Attributes add the categories. `[Elementary]` is a TUnit category:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/ElementaryAttribute.cs#ElementaryAttribute -->
```csharp
public sealed class ElementaryAttribute() : CategoryAttribute(AutomationCategories.Elementary);
```

`[Area("…")]` adds `Area-<area>`. It is not sealed, so a suite wraps it with an enum of its sections, and a misspelled area does not compile:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Attributes/AreaAttribute.cs#AreaAttribute -->
```csharp
public sealed class AreaAttribute(Area area) : Testing.UI.Automation.Runtime.TUnit.AreaAttribute(area.ToString());
```

`[Serial]` adds the category `Serial` and changes how the test runs. It puts the test into one parallel group with a keyed not-in-parallel constraint, so TUnit runs it after every parallel test, one at a time, in `Order`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/SerialAttribute.cs#SerialAttribute.OnTestDiscovered -->
```csharp
public ValueTask OnTestDiscovered(DiscoveredTestContext context)
{
    ArgumentNullException.ThrowIfNull(context);

    context.AddCategory(AutomationCategories.Serial);
    context.AddParallelConstraint(new ParallelGroupConstraint(Key, 0));
    context.AddParallelConstraint(new NotInParallelConstraint([Key]) { Order = Order });
    return default;
}
```

Each suite adds categories of its own. The CLI suite's `CliCategories` has `MachineOnly`, `FreshSignIn`, `Terminal`, `DisposableProject`, `CertificateKinds`, `ClientCredentialsKind`, `Maintenance`, `SelfTest` and `Coverage`. The admin suite's `PlatformCategories` has `DesktopOnly`, `PhoneOnly`, `DisposableProject`, `CertificateKinds`, `Narration` and `Checks`. The journey suite's `JourneyCategories` has `Journey`, which every journey gets from its base class `JourneyTest`, and `Checks`.

**What goes wrong.**

- A filter on the name of an area without its prefix matches no test, and the run exits with `8`. The admin suite's troubleshooting says it: check the category (`Area-Access`, not `Access`).
- A keyed `[NotInParallel]` alone does not make a test run alone: TUnit runs it interleaved with the parallel tests. Use `[Serial]`.
- `[Serial]` does not undo a change. A serial test restores what it changes in `CleanUpAsync`, and it never depends on the order of other tests. The admin suite's two serial tests, `PurgeAutomationData` and `PurgeDisposableTargets` of `AutomationDataTests`, are also in the category `Maintenance` ([05 Test data](05-test-data.md#data-is-kept)), as the CLI suite's `DisposableTargetMaintenance.PurgeDisposableTargets` is.

**Reference.** [Attributes and filters](../readme.md#attributes-and-filters) and [Serial](../readme.md#serial); the CLI suite's [Attributes](../../../../Platform/Cli.AutomationTests/automation-tests.md#attributes).

## The tree node filter

**The problem.** The command line must say which tests run: the gate set, one section, the tests without a target, or the one test you are fixing.

**The concept.** TUnit selects with `--treenode-filter`, not `--filter`. A test's path is `/<assembly>/<namespace>/<class>/<test>`. `*` matches one segment and `/**` any number of them. A condition in `[...]` tests a property of the node, such as its category:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"            # a category
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Area-Schemas]"          # a section
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category!=DisposableProject]"    # leave a category out
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"   # either category
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/AccessPointTests/*"             # a class
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/SchemaRestoreTests/Schema_Restore"   # a method
```

`dotnet run` takes the options after `--`. `dotnet test` takes them with `--project` and without `--`:

```bash
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[Category=Elementary]"
```

**What goes wrong.**

- Exit `8`: no test matched the filter. Check the spelling and the category's prefix, or add `--ignore-exit-code 8` where an empty selection is fine.
- Exit `5`: the command line is not valid. `--treenode-filter` with `--solution` reaches every module of the solution, and the xUnit modules refuse it. Give TUnit's options with `--project`. The exit codes are in [16, Exit codes](16-troubleshooting.md#exit-codes).
- A path cannot pick one variant of a method with JSON models: `/*/*/SchemaRestoreTests/Schema_Restore` runs all its variants. A label of `$labels` selects some of them, as a category: `/**[Category=<label>]` ([10 Scenario models](10-scenario-models.md#the-model-file-and-its-descriptors)).

**Reference.** [Attributes and filters](../readme.md#attributes-and-filters) and [Running](../readme.md#running).

## Requirements of a test

**The problem.** Some tests can run only in some runs: on BrowserStack, in one browser engine, on a target with a feature or a configured machine, on a machine with a pseudo terminal. When they fail elsewhere, their failures hide the real ones. Leaving them out of the filter by hand is a step that someone forgets.

**The concept.** A test states what it needs, and a run that does not have it skips the test with a reason. The skip happens at one of two moments.

**At registration**, before any hook. `[RequiresProvider(BrowserProviderKind.BrowserStack)]` and `[RequiresEngine(BrowserEngine.Chromium, …)]` are TUnit skip attributes. They read the settings, which load before discovery. No hook of the test runs, so `[assembly: ReportResults]` reports the skip:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/RequiresProviderAttribute.cs#RequiresProviderAttribute.ShouldSkip -->
```csharp
public override Task<bool> ShouldSkip(TestRegisteredContext context)
{
    return Task.FromResult(UiAutomationSession.LoadedSettings switch
    {
        null => false,
        { IsConfigured: false } or { IsReplay: true } => true,
        var settings => settings.Browser.Provider != Provider,
    });
}
```

**Before the lease**, in `GetSkipReason`. A suite's base class reads the test's categories and the session. The CLI suite's `CliTest` skips a `Terminal` or `DisposableProject` test without a pseudo terminal, a `Maintenance` test without `Maintenance:Purge=true`, a `Requires-<Feature>` test whose feature `Target:Features` does not list, and a `Machine-<name>` test whose machine has no credential. `[RequiresFeature("<Feature>")]` and `[RequiresMachine("<name>")]` only add those categories:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Attributes/RequiresMachineAttribute.cs#RequiresMachineAttribute -->
```csharp
public sealed class RequiresMachineAttribute(string name) : CategoryAttribute(MachinePrefix + name)
{
    public const string MachinePrefix = "Machine-";

    public string Name { get; } = name;
}
```

Because the requirement is a category, a filter can also leave such tests out, or run only them. The admin suite's layouts, `[DesktopOnly]` and `[PhoneOnly]`, skip in `GetSkipReason` too ([03 Browser tests](03-browser-tests.md#the-layouts-desktoponly-and-phoneonly)). Neither suite uses `[RequiresProvider]` or `[RequiresEngine]` yet.

**What goes wrong.** The reasons of the skips show it:

- `Requires Browser:Provider BrowserStack; the run uses Local.`
- `Requires the chromium engine; the run uses webkit.`
- `Requires the feature <Feature>: Target:Features does not list it (docs/Platform/Cli.AutomationTests/automation-tests.md, "Features").`
- `Requires the machine apikey: Machines:apikey is not configured with a credential (Machines:apikey:ApiKey in the user secrets or UITESTS_Machines__apikey__ApiKey; docs/Platform/Cli.AutomationTests/automation-tests.md, "Machines").`
- `Terminal: A pseudo terminal on Linux needs util-linux script (/usr/bin/script); install util-linux (or bsdutils).`

Without a target, the session's own skip reason wins over all of these ([02 A first test](02-first-test.md#skipping-without-a-target)). A skip is not a pass: a run without `Machines:apikey` passes without testing a machine's sign-in, so read the skip reasons of a run. A run in which an attribute skips every selected test starts no session and writes no `results.jsonl`; its `plan.json` has the reasons ([11 The plan of a run](11-the-plan-of-a-run.md#the-plan-file)).

**Reference.** [Attributes and filters](../readme.md#attributes-and-filters) and `GetSkipReason` in [Tests: `UiTest`](../readme.md#tests-uitest); the CLI suite's [Attributes](../../../../Platform/Cli.AutomationTests/automation-tests.md#attributes) and [feature users](../../../../Platform/Cli.AutomationTests/automation-tests.md#feature-users).

## Parallel limits

**The problem.** Tests run in parallel to be fast. Each one needs a pool user, though, and BrowserStack runs only so many sessions at once. With too many tests at once, tests wait for a user until they time out, or BrowserStack refuses a session.

**The concept.** Three limits work together:

- `Execution:MaxParallelTests` is the number of tests at once, 4 in every suite (the journey suite keeps the library's default, 4). The session hands it to TUnit before discovery. TUnit's `--maximum-parallel-tests` and `TUNIT_MAX_PARALLEL_TESTS` still win.
- The pool: a test waits for a free user that meets its requirement, up to `Users:LeaseTimeoutSeconds`.
- `[assembly: BrowserStackSessionLimit]` limits the tests at once to `BrowserStack:MaxParallelSessions`, with the BrowserStack provider only. The admin suite declares it and allows 5 sessions. The CLI suite uses no BrowserStack and does not declare it. The journey suite does not declare it either: its own limit, `JourneyLimit` (`Journeys:MaxParallel`, 1 by default), takes the smaller of the two on BrowserStack, because a class has one parallel limiter ([13, Limits on sessions](13-journeys.md#limits-on-sessions)).

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/BrowserStackSessionLimitAttribute.cs#BrowserStackSessionLimitAttribute.OnTestRegistered -->
```csharp
public ValueTask OnTestRegistered(TestRegisteredContext context)
{
    ArgumentNullException.ThrowIfNull(context);

    if (UiAutomationSession.LoadedSettings is { IsConfigured: true, IsReplay: false, Browser.Provider: BrowserProviderKind.BrowserStack })
    {
        context.SetParallelLimiter(SessionLimit.Instance);
    }

    return default;
}
```

**What goes wrong.**

- More parallel tests than pool users: the settings lower the number and warn with `Execution:MaxParallelTests <n> is more than the <size> users of Users:Pool; lowered to <size>.`
- A pool with fewer than two users per parallel test warns with `Users:Pool has <size> users for <n> parallel tests: a test that leases a second user may wait up to Users:LeaseTimeoutSeconds (<s> s).`
- A test that waited too long for a user is Blocked ([16, Blocked tests](16-troubleshooting.md#blocked-tests)): `No free user with role Owner within <s> s; the pool has <size>, <leased> leased.` A requirement of several roles lists them, such as `role Owner or Administrator or ContributorWithSecrets or Contributor` for `Role.Editor`.
- A requirement that no user of the pool meets is Blocked at once: `No user of Users:Pool has role Registration; the pool has <size>.`

**Reference.** [`Execution`](../readme.md#execution), [`Users`](../readme.md#users) and [`BrowserStack`](../readme.md#browserstack); the admin suite's [BrowserStack](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#browserstack). The pool and `[UserRole]` are in [03 Browser tests](03-browser-tests.md#the-pool-of-users-and-userrole).

## Retries

**The problem.** A test against a deployed target sometimes fails for a reason outside the code under test, such as a slow device page. A run by hand again wastes a whole run. A retry that hides a real bug is worse.

**The concept.** `[assembly: ConfiguredRetry]` runs a failed test again up to `Execution:Retries` times. The count comes from the settings, so a profile decides it. Both suites commit 0, and the CLI suite's `ci` profile sets 1:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/testsettings.ci.json#$.Execution -->
```json
{
  "MaxParallelTests": 4,
  "Retries": 1,
  "Trace": "Off",
  "Screenshot": "OnFailure"
}
```

The attribute reads the count at discovery, after the settings loaded. It replaces any `[Retry(n)]`:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/ConfiguredRetryAttribute.cs#ConfiguredRetryAttribute.OnTestDiscovered -->
```csharp
public ValueTask OnTestDiscovered(DiscoveredTestContext context)
{
    ArgumentNullException.ThrowIfNull(context);

    var settings = UiAutomationSession.LoadedSettings;
    var retries = settings is { IsConfigured: true, IsReplay: false } ? settings.Execution.Retries : 0;
    context.SetRetryLimit(retries, static (_, exception, _) => Task.FromResult(RetryPolicy.ShouldRetry(exception)));
    return default;
}
```

Some failures are final:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/RetryPolicy.cs#RetryPolicy.ShouldRetry -->
```csharp
public static bool ShouldRetry(Exception exception)
{
    ArgumentNullException.ThrowIfNull(exception);

    var cause = TestOutcomeMapper.Unwrap(exception);
    return exception is not SkipTestException && cause is not (SkipTestException or DataConflictException or SharedFixtureException or UiAutomationUnavailableException);
}
```

A `DataConflictException` means that a test met data it did not expect, and a retry with fresh names would hide that bug ([05 Test data](05-test-data.md#names-are-unique)). A `SharedFixtureException` means that the set-up of a fixture the test reads failed. The engine sets a fixture up once per run, so a retry would fail at once with the same exception ([12, Fixtures shared by key](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key)). Each attempt is a new instance with its own scope, user lease, data seed and artifact folder (`attempt-2/`, …). Only the last attempt is reported ([08 Reporting](08-reporting.md)).

**What goes wrong.**

- When the settings do not load, or the start or the target check fails, every test fails at once with `UI automation is not available: …`. No test runs again: a retry cannot fix the run.
- A test that passes on its second attempt passes. Its first attempt's files are in the test's own folder, `<class>/<method>/`, and the second attempt's in `attempt-2/` below it; they show what failed. A test that often needs a retry is a test to fix.

**Reference.** [Retries](../readme.md#retries) and [`Execution`](../readme.md#execution).

## The Elementary set as a pull request gate

**The problem.** A pull request needs quick feedback that the main paths still work. The whole catalogue takes too long, and it needs a target with secrets.

**The concept.** The Elementary set is the planned gate. Today a pull request runs only the checks that need no target (below). Each suite marks the tests of its cases of priority Elementary with `[Elementary]`: a few per section. The run workflows of both suites take the set as their default filter:

```yaml
filter:
  description: TUnit tree node filter; empty runs every test
  required: false
  type: string
  default: '/**[Category=Elementary]'
```

These workflows run by hand or when another workflow calls them, not on a pull request yet: gating pull requests on the Elementary set is a follow-up. What runs on every pull request today is what needs no target. For the CLI suite that is its self tests and coverage checks, in `Platform.Cli.UnitTests.yml`:

```yaml
- name: CLI automation self tests and coverage checks
  run: dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"
```

For the admin suite it is the categories `Checks` and `Narration`, in `Platform.UI.Admin.AutomationTests-checks.yml`. For the journeys it is their category `Checks`, in `Platform.Journeys.AutomationTests-checks.yml`. The journeys have no Elementary set: their workflow, `Platform.Journeys.AutomationTests.yml`, runs `/**[Category=Journey]` by default.

**What goes wrong.**

- In the CLI suite the catalogue check ties `[Elementary]` to the priority of the case's row. A row of priority Elementary whose test lacks the attribute fails with `priority Elementary: [Elementary] is missing.` A test with the attribute whose row has another priority fails with `[Elementary]: the row's priority is <priority>.` The catalogue check is in [07 Cases and test management](07-cases-and-test-management.md#the-catalogue-check).
- The CLI suite's Elementary set needs the pool passwords and `Machines:apikey`. Without the key, its machine sign-in test skips, and the set passes without it.

**Reference.** The admin suite's [The Elementary set](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#the-elementary-set), the CLI suite's [The Elementary set](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-elementary-set) and [CI](../../../../Platform/Cli.AutomationTests/automation-tests.md#ci); the workflows' [Automatic checks](../../../../github/workflows.md#automatic-checks-on-pushes-and-pull-requests) and [Automation test runs](../../../../github/workflows.md#automation-test-runs-by-hand-or-called).

## Try it

The checks that run on every pull request need no target and no secret:

```bash
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[(Category=SelfTest)|(Category=Coverage)]"
dotnet test --project src/Platform/UI.Admin.AutomationTests/src --treenode-filter "/**[(Category=Checks)|(Category=Narration)]"
dotnet test --project src/Platform/Journeys.AutomationTests/src --treenode-filter "/**[Category=Checks]"
```

List the Elementary set without running it. This needs no target either:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]" --list-tests
```

Run the set against the local API (Aspire). This needs the CLI pool's passwords and `Machines:apikey:ApiKey` in the user secrets:

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Elementary]"
```

## Where to go next

- [07 Cases and test management](07-cases-and-test-management.md): the cases behind the tests, their priorities and the catalogue check.
- [08 Reporting](08-reporting.md): how skips, retries and the last attempt reach the report.
- [10 Scenario models](10-scenario-models.md): the variants of one method, and their labels as categories.
- [14 Validating changes with tHolistic](14-validating-changes.md): what to run before a pull request.
- The overview of the workflows: [GitHub Workflows](../../../../github/workflows.md).
