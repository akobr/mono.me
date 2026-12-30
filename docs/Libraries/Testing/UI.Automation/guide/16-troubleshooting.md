# 16 Troubleshooting

## What you will learn

How to tell from a message where a problem comes from: a skip, the settings, the start of the session, a blocked test, a check of the sources, or the reporting around the tests. What the platform's messages mean and what fixes each. The suites' own messages, such as those of AuthKit, the mock target or `sform`, are in their pages: [the admin UI's Troubleshooting](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#troubleshooting) and [the CLI's](../../../../Platform/Cli.AutomationTests/automation-tests.md#troubleshooting).

## Skip reasons

**The problem.** A run that exits `0` may have run nothing. A skipped test is no pass, and a reader has to know why it was skipped before trusting the run.

**The concept.** Every skip has a reason, on the test's result and in its report. Some reasons skip every test of a run: no target, or a replay. Others skip one test: an attribute that the run does not meet, a requirement of the suite, or a check that cannot read the sources. The reason says which.

**Example.** The reasons that skip every test of a run, no target or a replay, come from the session ([02, Skipping without a target](02-first-test.md#skipping-without-a-target) has the code). A test that the run does not select, or that its class refuses, skips before it leases a user:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/AutomationTest.cs#AutomationTest.SkipWhenAsked -->
```csharp
internal void SkipWhenAsked(TestContext context, AutomationSession session)
{
    if (session is { RecordingSelection: { } selection } && selection.Find(TestIdentityFactory.Create(context), session.ContextOptions.IsMobile) is null)
    {
        Skip.Test("Not selected for recording (Recording:Tests).");
    }

    if (GetSkipReason(context, session) is { } reason)
    {
        Skip.Test(reason);
    }
}
```

The reasons, and what each one means:

| Reason | Means | Fix |
|---|---|---|
| `UITESTS_Target__BaseUrl is not configured; see ….` | No target, the committed default. Every test of a case is skipped | Pick a profile, such as `dev` or `mock`, or set `Target:BaseUrl` ([02 A first test](02-first-test.md#skipping-without-a-target)) |
| `Reporting:ReplayFile is set: the run sends … to the reporters instead of running tests.` | The run replays a `results.jsonl` | None: it is a replay ([08 Reporting](08-reporting.md#replaying-a-run)) |
| `Requires Browser:Provider BrowserStack; the run uses Local.` | `[RequiresProvider]` and another provider | Run with that provider, or leave the test out |
| `Requires Browser:Engine …` | `[RequiresEngine]` and another engine | Run with one of the engines |
| `Mock only: ….` | The admin suite's `[MockOnly]` on a deployed target | Run it against the mock build |
| `Not selected for recording (Recording:Tests).` | A recording run with a selection of tests | None: the selection left the test out ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)) |
| `Requires the machine apikey: Machines:apikey is not configured with a credential (…).` | A CLI test that needs a machine | Set the machine's key in the user secrets ([Machines](../../../../Platform/Cli.AutomationTests/automation-tests.md#machines)) |
| `The test assembly runs outside the repository …` | A check of the sources, run from a copy of the build | Run it from the repository's build |
| `Playwright's Chromium is not installed (…); pwsh bin/<configuration>/net10.0/playwright.ps1 install chromium.` | The CLI suite's self tests of the device page | Install Chromium with the command |
| `Playwright's Chromium is not installed (…); pwsh bin/<configuration>/net10.0/playwright.ps1 install --only-shell chromium.` | The admin suite's checks of the page objects in a browser (category `ChromiumChecks`); with `CI` set to `true` they fail instead | Install the headless Chromium with the command |

**What goes wrong.** A run whose selected tests are all skipped by an attribute starts no session, so it writes no `results.jsonl`, and no reporter sees its skips. Its `plan.json` lists the tests with the reasons of their attributes ([11 The plan of a run](11-the-plan-of-a-run.md#the-plan-file)); the reason of a run without a target is left out, because it says nothing about a test.

**Reference.** [Attributes and filters](../readme.md#attributes-and-filters) and [Limits](../readme.md#limits) in the reference.

## The settings validator

**The problem.** A wrong setting found at the first test that needs it costs a run per setting, and the tests that ran before it are wasted.

**The concept.** The settings load and are checked before discovery: every section of the platform, and the suite's own keys in its setup's `Validate`. Every problem goes into one `UiAutomationSettingsException`, with the sources the settings were read from. The run logs it with `Every UI test fails until the settings are fixed.`, and every UI test then fails at once ([Every test fails at once](#every-test-fails-at-once)). A message names the setting, never a secret's value.

**Example.** How the problems become one message:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Settings/UiAutomationSettingsException.cs#UiAutomationSettingsException -->
```csharp
public sealed class UiAutomationSettingsException : Exception
{
    public UiAutomationSettingsException(string error, Exception? innerException = null)
        : this([error], [], innerException)
    {
    }

    public UiAutomationSettingsException(IReadOnlyList<string> errors, IReadOnlyList<string> sources, Exception? innerException = null)
        : base(FormatMessage(errors, sources), innerException)
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }

    private static string FormatMessage(IReadOnlyList<string> errors, IReadOnlyList<string> sources)
    {
        if (errors.Count == 1 && sources.Count == 0)
        {
            return errors[0];
        }

        var lines = new List<string> { "The UI automation settings are not valid:" };
        lines.AddRange(errors.Select(error => $"- {error}"));

        if (sources.Count > 0)
        {
            lines.Add($"Read from: {string.Join(", ", sources)}.");
        }

        return string.Join(Environment.NewLine, lines);
    }
}
```

Some of the problems, and what fixes them:

| Message | Fix |
|---|---|
| `The profile '…' has no testsettings.….json in ….` | `UITESTS_PROFILE` names a profile the suite does not have; check the spelling |
| `Target:BaseUrl must be an absolute http or https URL; it is '…'.` | Give the scheme, such as `http://localhost:5173` |
| `Users:Pool:<n>:Password is required by the sign-in flow AuthKit; set it in the user secrets or UITESTS_Users__Pool__<n>__Password.` | Set the pool user's password in the user secrets |
| `Target:SignIn '…' names no sign-in flow; use one of: None, ….` | Name a flow of the setup, or `None` |
| `Recording:Enabled needs Browser:Provider Local; it is BrowserStack.` | Record with the local browsers |
| `Recording:Publish needs Recording:Commit, the commit the recordings are of (the recording script sets it).` | Publish through the recording script, which sets the commit |
| `Recording:Store:Kind '…' names no recording store; use one of: ….` | Register the store's provider in the setup, or fix the kind ([15 Extending the platform](15-extending-the-platform.md#a-recording-store)) |
| `Output:MaxLines must be at least 1.`, `Output:MaxValueLength must be at least 1.` | Give a positive number, or leave the key out for its default |
| `Output:Normalize:<n>:Pattern must not be empty.` or `… is not a valid regular expression: …` | Fix the suite's pattern, a .NET regular expression ([The input and output models](#the-input-and-output-models)) |

A warning does not stop the run: `Execution:MaxParallelTests … is more than the … users of Users:Pool; lowered to ….`

**What goes wrong.** Fixing the first line only. The message lists every problem at once, one per line after `The UI automation settings are not valid:`, and ends with `Read from: ….`, the files and variables the settings came from. Fix them all before the next run.

**Reference.** [Settings](../readme.md#settings) and [Layers and profiles](../readme.md#layers-and-profiles) in the reference.

## Every test fails at once

**The problem.** A run fails all its tests with the same message. Retrying them, or reading them one by one, wastes time: the cause is one, and it is not in the tests.

**The concept.** The session did not start. The settings did not load, the target check failed, or a part of the start failed, such as the browser provider. Each UI test then fails at its start with `UiAutomationUnavailableException` and the cause. `[ConfiguredRetry]` never runs a test again for it, because a retry meets the same cause.

**Example.** The exception:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiAutomationUnavailableException.cs#UiAutomationUnavailableException -->
```csharp
public sealed class UiAutomationUnavailableException : InvalidOperationException
{
    public UiAutomationUnavailableException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
```

The messages:

- `UI automation is not available: The UI automation settings are not valid: …`: the settings ([The settings validator](#the-settings-validator)).
- `UI automation is not available: The target check failed: …`: the target lacks what the suite needs, such as its organization, project or view, or the pool user lacks access to it. The rest of the message says which, for example `Target:View '…' was not found in …: the project's views are …` ([02 A first test](02-first-test.md#the-target-check)).
- The log line `The UI automation session did not start: … Every UI test fails.`: another part of the start failed, and the message after the colon says which.

When only the tests of one class, or of a few classes, fail with the same message, the set-up of a shared fixture they read failed: `The shared fixture '<key>' (<class>) was not set up on <target>: <type>: <message>. Every test that reads it fails with this message, and a retry does not set it up again. Its <files> are in <folder>.` The reason names what failed, such as the run of `sform` that did not succeed. The files of the set-up, such as `sform-1.txt`, are in the fixture's folder, `<run>/<fixture class>/<key>/`, not in a test's ([12, Fixtures shared by key](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key)). A set-up past its limit has the reason `TimeoutException: the set-up did not end within <n> s`.

**What goes wrong.** A failed run retried as it is. The next run meets the same cause until the settings or the target are fixed. The first `ui-automation: error:` line of the run has the cause once, with every problem of the settings.

**Reference.** [The target check](../readme.md#the-target-check) and [Retries](../readme.md#retries) in the reference.

## Blocked tests

**The problem.** A test that never reached the product is reported as failed, and someone looks for a bug that is not there.

**The concept.** A test is Blocked when its start failed for a reason outside the product: no pool user was free, or no browser came. A test whose shared fixture could not be set up for one of these reasons is Blocked too: the fixture's `SharedFixtureException` has `IsBlocking` set. Its report says `Blocked`, and Testiny shows the case as blocked. A blocked test is fixed in the run, not in the product: the pool, the parallelism or the browser provider.

**Example.** What makes a failure a block:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/AutomationOutcomes.cs#AutomationOutcomes.IsBlocking -->
```csharp
public static bool IsBlocking(Exception? exception)
{
    while (exception is AggregateException { InnerExceptions.Count: 1 } aggregate)
    {
        exception = aggregate.InnerExceptions[0];
    }

    return exception is UserLeaseException or BrowserUnavailableException or SharedFixtureException { IsBlocking: true };
}
```

The messages:

| Message | Means | Fix |
|---|---|---|
| `Users:Pool is empty; the test needs a user.` | The settings have no pool users | Add `Users:Pool` to the profile |
| `No user of Users:Pool has …; the pool has ….` | No pool user has the role the test asks for | Give a pool user that role (`Roles` in `Users:Pool`) |
| `No free user with … within … s; the pool has …, … leased.` | Every user with the role was leased for too long | Run fewer tests at once (`--maximum-parallel-tests`), or add users |
| `No … browser was available before ….` | The provider gave no browser in time | Check the provider; on BrowserStack, the account's free sessions |
| `The Playwright driver did not start: …` | Playwright did not start | Check the installed Playwright and its browsers |
| `The shared fixture '…' (…) was not set up on …: UserLeaseException: No user of Users:Pool has …` | No pool user has the role the fixture's set-up asks for (its `RequiredUser`), so every test that reads the fixture is blocked | Give a pool user that role, as for a test |

**What goes wrong.** A sign-in that fails is not a block. The pool user and the browser were there, and the product's sign-in did not work, so the test fails: `The sign-in flow AuthKit failed for …: …: …`, with `sign-in-failure.png` in the test's folder.

**Reference.** [Users](../readme.md#users) and [Browser providers](../readme.md#browser-providers) in the reference.

## The checks of the sources

**The problem.** A check that reads the sources fails in a pull request, without a target and without a test of a case behind it. Its message is the only thing to go on.

**The concept.** The checks of the sources are plain TUnit tests that read the code, the case files and the snapshots, and need no target: the admin suite's categories `Checks` and `Narration`, and the CLI suite's `SelfTest` and `Coverage`. Each problem is one line that names the file and the line and says the fix. They are skipped when the test assembly runs outside the repository.

**Example.** The command that the narration check prints when the snapshot of the cases lacks a case:

<!-- excerpt: src/Platform/UI.Admin.AutomationTests/src/Narration/NarrationChecks.cs#NarrationChecks.UpdateSnapshot -->
```csharp
public const string UpdateSnapshot = "UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter \"/*/*/CaseStepsSnapshotUpdate/*\"";
```

The messages:

| Message | Check | Fix |
|---|---|---|
| `…: the steps are …; case … has … steps, so they are ….` | Narration | Number the `Step` calls by the case's steps ([09 Recordings](09-recordings.md#narration-and-its-checks)) |
| `…: Step(…, "…") has a number the check cannot read; give it as a literal or a constant.` | Narration | Write the number in the test |
| `…: case … is not in case-steps.json; update the snapshot.` | Narration | Run `UpdateSnapshot` above; it needs Testiny's key |
| `…: a [TestCase] has no id.` | Narration | Give the case's id |
| `… sets …, an option Playwright refuses ("Unsupported RegularExpression flags" when the call runs); use only ….` | Checks | Use only the options the message lists |
| `<file>: <key> is not a public [Test] method of <class>.`, `… has no [MethodDataSource]; …`, `… has <n> data sources (…); …` or `… takes <n> parameters; a test with JSON models takes its model as its only parameter.` | Checks (`ScenarioModelsTests`) | Fix the key of the model file, or the method: a public `[Test]` with one `[MethodDataSource]` whose only parameter is the model ([10 Scenario models](10-scenario-models.md#when-a-family-of-tests-becomes-one-method)) |
| `<file>: <method>[<index>] (<variant>): $labels: "…" is a category of the admin UI suite (…), which the suite acts on; …` | Checks (`ScenarioModelsTests`) | Give the test the category as an attribute, or make the variant a method of its own |
| `<resource> is embedded, but the assembly … has no class …, so no test reads it; …` or `<Class>.<Method>: its data source <Class>.<Source> throws: …` | Checks (`ScenarioModelsTests`) | Name the model file `<Class>.json` next to `<Class>.cs`, and give `JsonModels.Read` the class and the method's key |
| `<Class>.<Method>: its data source <Class>.<Source> returns the variants of another test: …; JsonModels.Read takes typeof(<Class>) and nameof(<Method>).` | Checks (`ScenarioModelsTests`) | Name the test itself, and its class, in the call of its data source; a copied data source still names the other test |
| `<Class>.<Method>: its data source <Class>.<Source> does not return the variants of <file>: …`, `… returns other values than <file> for …` or `… is no static method that returns TestDataRow<…> or a collection of it, but <file> has the key <Method>; …` | Checks (`ScenarioModelsTests`) | Return the rows of `JsonModels.Read` as they are. Rows written in code go into the model file; a key that no test reads goes |
| `<Class>.<Method> links a case, but has no input model and does not say why; …` | Checks (`ScenarioModelsTests`) | Give the test its entry in `<Class>.json`, or `[NoInputModel("<reason>")]` when it creates, enters and generates nothing, and picks nothing as its parameter ([10, A test without data](10-scenario-models.md#a-test-without-data)) |
| `<Class>.<Method> has an input model in <Class>.json and [NoInputModel]; …`, `… has [NoInputModel] without a reason; …` or `… has [NoInputModel], but links no case; …` | Checks (`ScenarioModelsTests`) | Remove the attribute, or write the reason: one sentence that names what the test does |
| `<Class>.<Method> has [NoInputModel], but takes data (…); …` | Checks (`ScenarioModelsTests`) | Move the test's data into an entry of `<Class>.json` and remove the attribute |
| `<Class>.<Method> has an input model without data in <Class>.json (…); …` | Checks (`ScenarioModelsTests`) | Give the variant its data, or replace the entry with `[NoInputModel("<reason>")]` ([10, A test without data](10-scenario-models.md#a-test-without-data)) |
| `<Class>: <Class>.json does not parse, so its <n> tests are not checked.` | Checks (`ScenarioModelsTests`) | Fix the file; the other check of the class lists what is wrong in it |
| `case <id>: <test> is not in the list of its section`, `… but the case has no such test`, `… "Tests without an input model" …` or `… is in the list <n> times` | Checks (`CaseListTests`) | Correct [test-cases.md](../../../../Platform/UI.Admin.AutomationTests/test-cases.md) of the admin suite: the test and variant of the case, or the reason of its `[NoInputModel]` |
| `… <Type> refused the model: ArgumentException: <name> must …; it is ….` | Checks (`ScenarioModelsTests`), and every run | The test relies on this value: give the JSON one that keeps the rule, or change the test and the rule in the record together ([10, A value the test relies on](10-scenario-models.md#a-value-the-test-relies-on)) |
| `<Class>.json: <Method>(<name>): <…> gets no value; set it with Placeholders.Set("…", …) before Fill, or correct its name.` | Checks (`PlaceholderNamesTests`) | A misspelled placeholder of the model, or one that the test sets too late or not at all ([10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill)) |
| `<Class>.json: <Method>(<name>): <…> gets no value, because the test never calls Fill; take the model of Fill.` | Checks (`PlaceholderNamesTests`) | The model has a placeholder, and the test uses the model as the file has it: start the test with `var model = Fill(declared);` ([10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill)) |
| `<Class>.json: <Method>(<name>): "…" is the same in every run, so the second run finds the data of the first; …` | Checks (`PlaceholderNamesTests`) | Generate the key or the address in the test and write its placeholder in the model |
| `'<name>' is no project or organization of this run (at-<runId>-…), so the cleanup must not delete it. …` | A test with a disposable project or organization | Generate the name and set the placeholder of the model ([05, A disposable project for destructive tests](05-test-data.md#a-disposable-project-for-destructive-tests)) |
| `a name that binds to nothing makes the recording selector take every declaration of that name, …: <path>:<line> <name>` | Narration (`SourceGraphTests`) | Fix the line, or add the global using that the build gives the name to `SourceGraph.GlobalUsings` ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)) |
| `…: the fence differs from <path>#<selector>: line … has "…" where line … of the source has "…"` | Checks (`GuideExcerptTests`) | Copy the declaration from the source again, from its first attribute to its closing brace, without the comments above it |
| `…: <name> names … declarations of <path> (lines …), such as overloads: excerpt another member, whose name is its own` | Checks (`GuideExcerptTests`) | Excerpt a member whose name no other declaration of the file has |
| `…: a sketch of Phase …, which is done: show its code by an excerpt (…)` | Checks (`GuideExcerptTests`) | Replace the sketch with an excerpt of the phase's code |
| `…: a sketch of Phase …: a sketch shows only the code of a phase to come, and no phase is to come` | Checks (`GuideExcerptTests`) | A sketch of a phase that is not planned (`GuideExcerpts.PhasesToCome` is empty): show code of the repository by an excerpt |
| `<file>:<line>: <class> calls <method>(…). A step class never narrates: …` | Checks (`StepClassTests`) | Move the call into the test: it calls `Step(n, "…")` with the number of the step in its own case, and then the step class ([12](12-step-libraries-and-shared-fixtures.md#keeping-the-narration-in-the-test)) |
| `<class>: its constructor has parameters. …` or `<class>.<property>: a shared fixture needs [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]; …` | Checks (`SharedFixtureTests`); SelfTest (`SharedFixtureSelfTests`) in the CLI suite | Take the fixture through a `required` property with the keyed attribute ([12](12-step-libraries-and-shared-fixtures.md#fixtures-shared-by-key)) |
| `…: <link>: <path> does not exist` or `…: <link>: <page> has no heading #<anchor> (…)` | Checks (`GuideLinkTests`) | Fix the link, or the heading it names, after a page or a heading was renamed |
| `… of … cases of … have no test yet (… automated). …` | Coverage (`CatalogueTests`) | Write the tests the message lists ([07 Cases and test management](07-cases-and-test-management.md#the-catalogue-check)) |
| `… of … items of sform's command tree are covered by no [Covers] of the tests (… [Covers] read): ….` | Coverage (`CommandCoverageTests`) | Cover the new items with `[Covers]` on a test |

**What goes wrong.** A check made to pass by changing what it reads: a renumbered case, a snapshot edited by hand, an excerpt marker turned into a sketch. The check is then green, and the contract it guards is broken ([14 Validating changes](14-validating-changes.md#what-to-read-when-a-check-fails)).

**Reference.** The checks of each suite: [Narrate a test](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#narrate-a-test), [Self tests](../../../../Platform/Cli.AutomationTests/automation-tests.md#self-tests), [Command coverage](../../../../Platform/Cli.AutomationTests/automation-tests.md#command-coverage) and [The catalogue check](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-catalogue-check).

## Reporting and the tools around a suite

**The problem.** The reporters and the tools around a suite, such as the snapshot update and the freshness check, talk to systems outside the run. Their problems show as warnings at the end of a run, or as the failure of a tool, and are easy to miss.

**The concept.** Reporting never fails a test. A reporter's problem is a warning of the run, in its summary and on the terminal. The same holds for the plan of a run: a plan that cannot be written or compared is a warning, and the tests run. Two things do stop: a section that its provider refuses, at the start, and `Reporting:UnmappedTests` `Fail`, at the end. A tool that reads cases or recordings needs one case system ([07 Cases and test management](07-cases-and-test-management.md#the-case-system)), and it stops when it has none.

**Example.** The message of a tool without a case system:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Reporting/CaseSystem.cs#CaseSystem.NoneMessage -->
```csharp
private static string NoneMessage(IUiAutomationSetup setup)
{
    var readers = string.Join(", ", setup.TestManagementProviders.OfType<ITestCaseStepSourceProvider>().Select(provider => provider.System));
    return readers.Length == 0
        ? "No system reads the cases of the tests: the setup registers no test management provider that reads cases (ITestCaseStepSourceProvider)."
        : $"No system reads the cases of the tests: configure Reporting:<System> of one of: {readers}, or set Reporting:CaseSystem.";
}
```

The messages:

| Message | Means | Fix |
|---|---|---|
| `Reporting:<System>: …` | The system's provider refused its section, at the start: every test fails at once | Fix the setting that the message names |
| `Reporting:Enabled is true, but no reporter is selected; set Reporting:Systems or add a Reporting:<System> section for one of: ….` | Reporting is on, and no system is chosen | Set `Reporting:Systems`, or add the system's section |
| `Reporting:Systems names '…', but no reporter provider is registered for it; registered: ….` | The setup does not register the system | Register its provider, or fix the name |
| `Reporting:Systems names '…', whose provider does not report runs; reporters: ….` | The system has no reporter | Name a system that reports runs |
| `…: … test(s) have no [TestCase]: ….` | A warning: tests that link no case of the system | Link their cases, or leave the warning |
| `Reporting:UnmappedTests is Fail and … test(s) have no [TestCase]: ….` | The same, as a failure of the run at its end | Link their cases |
| `Recording:Publish needs a system that keeps recordings: …` | A recording run that publishes, without a system that keeps recordings | Configure the system's section, such as `Reporting:Testiny` |
| `…: publishing the recording to Testiny case … failed: …: the file did not arrive in … attempts: …` | A warning: Testiny did not take a file of the set, so the case has the set without its video | Record the test again when Testiny answers, from a newer commit or on another day: on the same day and commit the set would mix two recordings ([09 Recordings](09-recordings.md#publishing)) |
| `…: publishing the recording to Testiny case … failed: …: it is not known whether the file arrived, so it was not sent again (…): …` | A warning: Testiny answered neither the upload nor the look-up of the file | The same |
| `…: publishing the recording to Testiny case … failed: looking for the files of the set failed after … attempts: …` | A warning: Testiny did not say which files of the set are there, so nothing was uploaded | Record the test again when Testiny answers |
| `Repository mode … the recording store, and Recording:Store is not configured; …` | Repository mode keeps its recordings in the recording store | Set `Recording:Store:Kind` and its section |
| `The QA reviews of the recordings have the checks only. No reviewer: …` | A warning: no reviewer, so no model's verdict | Configure `Recording:Review:<Name>`, such as its API key |
| `The newest recording of … case … (…) is older than the change of ….` | A warning of the freshness check: the code the test reaches, such as a page object or a step of `Automation.Shared`, changed since the recording's commit | Record the test again ([09 Recordings](09-recordings.md#the-recording-selector-the-freshness-check-and-record-testsps1)) |
| `… tests use changed code (…), and their newest recordings do not show it: …` | The same warning, shared by the tests that only use the changed code | Record them, or after the merge with the pipeline `Platform.UI.Admin.Recordings` (selection `changed`) |
| `… is of commit …, which is not in this repository, so it may show older code.` | The recording's commit is unknown to git, such as one that a merge rebased | Record the test again |
| `The Testiny key may not list the projects, and ….` | The panel of the recording player's helper: the key may not read every project of the account, and none that the helper was told of | Give the key the right to read projects, or name a project that it may read: `npm run player -- --project <id>` ([09 Recordings](09-recordings.md#the-player-and-its-helper)) |
| `The plan of the run was not written: Two tests of the run have the id '…', so a plan cannot tell them apart.` | A warning: two tests of the run have one id, so the run has no `plan.json` | Give the tests names of their own ([11 The plan of a run](11-the-plan-of-a-run.md#the-plan-file)) |
| `The plan was not compared with …: …` | A warning: the file of `Execution:ComparePlan` is missing or is not a plan | Name the `plan.json` of the other run, relative to the directory of the test assembly ([11, Comparing two runs](11-the-plan-of-a-run.md#comparing-two-runs)) |
| `The plan has no ids of …: …` | A warning: a provider that reads its cases from files, such as repository mode, could not read them, so the plan has only the ids that need no case file | Fix the setting that the message names, such as `Reporting:Repository:CasesPath` |
| `The data source of … failed at discovery, and the filter left its test out of the run: …` | A warning: a data source, such as a model file, failed, and its test has no category for the filter to match | Fix the data source that the message names ([10 Scenario models](10-scenario-models.md#the-model-file-and-its-descriptors)) |

**What goes wrong.** The admin suite's tools run with the profiles of `UITESTS_PROFILE`. When it names profiles without `Reporting:Testiny`, they stop with `No system reads the cases of the tests: configure Reporting:<System> of one of: Testiny, or set Reporting:CaseSystem.` Unset, the tools load the `recording` profile (`ToolSettings.DefaultProfile`), which configures `Reporting:Testiny`. So leave `UITESTS_PROFILE` unset for them, or include `recording` in it.

**Reference.** [The case system](../readme.md#the-case-system), [Reporting](../readme.md#reporting), [The dispatcher and `results.jsonl`](../readme.md#the-dispatcher-and-resultsjsonl) and [The plan of a run](../readme.md#the-plan-of-a-run) in the reference.

## The input and output models

**The problem.** The input and output models never fail a test by their content, so their problems show as warnings, as an `error` inside an observation, or as an exception of the test's own call. A warning in a long log is easy to miss, and a missed one makes every later diff noisy.

**The concept.** Three kinds of message:

- **The test's mistakes** throw at the call, in every profile, also with `Output:Enabled` off: a placeholder name with its brackets, a locator given to `Observe`, two keys that become one when filled.
- **What the product did not give** is the observation's `error`, and the test goes on: a locator that matches nothing, a snapshot that took too long.
- **What the test may not mean** is a warning of the test, once: a placeholder the test never named, an observation after its end.

The output diff never fails a run either. What it cannot read is a note of its test: the table's Output column says `not compared (see note)`, and the note is below the table and in `output-diff.md`.

**Example.** The note of a base whose history git cannot tell:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime/src/Models/Diff/OutputDiffReport.cs#OutputDiffReport.UnknownAncestryNote -->
```csharp
public const string UnknownAncestryNote = "the base is not known to be on this branch's history";
```

The messages:

| Message | Means | Fix |
|---|---|---|
| `Name the placeholder <rst> without the angle brackets: "rst".` | `Placeholders.Set` got the name with its brackets | Give the bare name |
| `'…' is no placeholder name: a letter, then letters, digits and '-'.` | A name with another character, such as `_` or a space | Rename it |
| `<location>: <name> is no placeholder of the test, so it stays as it is.` | A warning: `Fill` met a `<name>` that the test did not register, often because `Fill` came before `Set` | Name the value first, then call `Fill` ([10, Placeholders and `Fill`](10-scenario-models.md#placeholders-and-fill)) |
| `<location>: <path>: the keys … and … are both … when filled.` | Two property names of the model become one name | Rename a key of the model |
| `Fill<T> fills records; use FillJson for a <Type>.` | `Fill` got a JSON document | Call `Placeholders.FillJson` |
| `An ILocator is observed by its ARIA snapshot: use ObserveAsync.` | `Observe` got a locator | Call `ObserveAsync` |
| `A task is no value: await it, then observe its result.` | `Observe` got a task | Await it first |
| `InvalidOperationException: the locator matches no element.` | The `error` of an `ObserveAsync` whose locator matched nothing | Observe after the element shows, or another locator |
| `TimeoutException: the snapshot took more than 2 s.` | The `error` of a snapshot that did not finish in 2 s | A smaller root (`Output:AriaRoot`), or a page that is ready at the end of the step |
| `an observation after the end of the test's steps is ignored (does the test go on after its end?).` | A warning: the test observed after `CompleteStepsAsync`, such as in its clean-up | Observe in the test's body |
| `The scope writes output.json itself (the input and output models); attach the text under another name.` | `AttachTextAsync` got one of the two names | Name the file otherwise |
| `The HTTP client of a test scope observes only asynchronous calls: use SendAsync, GetAsync or another asynchronous method in place of Send.` | A synchronous `Send` on a client of `TestScope.CreateHttpClient`, which would pass by the observer; refused also while nothing is observed | Call `SendAsync`, `GetAsync` or another asynchronous method ([13, Calls of the API as observations](13-journeys.md#calls-of-the-api-as-observations)) |
| `The base address '…' of an HTTP client is not an absolute http or https URL, e.g. http://127.0.0.1:7071/api.` | `CreateHttpClient` got a relative address or another scheme; thrown at once, also before `BeginAsync` | Pass the absolute address, such as `Target:ApiBaseUrl` |
| `The test scope has ended (EndAsync); it makes no more HTTP clients.` | `CreateHttpClient` after the scope's end | Make the client in the test's body, or in its clean-up before the end |
| `the stream ended without an answer to the request` | The `error` of an `mcp` observation: the MCP server's event stream ended without the message of the request's id | Read the server's log; the call itself returned |
| `IUiAutomationSetup.TargetPlaceholders: '…' is a field of the run in input.json already (runId, seed, testSeed, profile, target, user).` | A name of the setup's target clashes with a field of `run`; the start fails, so every test fails at once. Also for a name that is no placeholder name, and for `run`, `base-url` and `user`, which the scope registers itself | Give the target's name another name |
| `Output:Normalize:<n>:Pattern is not a valid regular expression: …` | A pattern of the suite does not parse; the settings do not load | Fix the pattern, a .NET regular expression |
| `output.json has the schema …, not 42.ui-automation.output.v1.` or `output.json holds no steps.` | A file that is not an output model of this version, or a cut one | The diff counts it `not compared` with the message; record the test again |
| `OUTPUT_DIFF_HEAD is not set: it is the commit of the run.` | `OutputDiffUpdate` without its variables | Set `OUTPUT_DIFF_ARTIFACTS`, `OUTPUT_DIFF_HEAD` and `OUTPUT_DIFF_OUTPUT`, or let `Record-Tests.ps1` run it |
| `the case has recordings, but none is a base for this run` | A note: no set of the case has an output model of the same variant and layout on the branch's history | Nothing: the test is `new` until a set with its output model is published |
| `the base is not known to be on this branch's history` | A note: the base was taken, but git does not know its commit: the heads of the pull requests were not fetched, or a force push replaced the commit | `git fetch --no-tags origin '+refs/pull/*/head:refs/output-diff/pull/*'`, with the whole history (`fetch-depth: 0` in a workflow); after a force push record the case again |
| `the steps are paired by their numbers: …` | A note: a recording has no `timeline.json`, or one without steps, so a step put into the case makes the later ones look changed | Narrate the test, or record the case again |
| `the outputs cannot be compared: …` | A note: an output model that the reader takes and the comparison does not, such as an object that has a name twice | Record the case again |
| `the test links no case of <System>` | A note: a test without a case of the case system has no published sets | Link its case |
| `The outputs were not compared: …` | `Record-Tests.ps1` could not run the diff | Read the output above it; the recordings are published all the same |

**What goes wrong.** A warning left in place. An unnamed placeholder fills nothing and leaves `<rst>` in the data, and a value that changes in every run makes each diff show it. Fix both where they start ([14, Reading the output diff of a pull request](14-validating-changes.md#reading-the-output-diff-of-a-pull-request)).

**Reference.** [Input and output models](../readme.md#input-and-output-models) and [`Output`](../readme.md#output) in the reference.

## Exit codes

**The problem.** CI reads only the exit code of a run. A code that is not `0` can mean a failed test, a wrong command or a filter that matched nothing.

**The concept.** The test projects run on Microsoft.Testing.Platform, whose exit codes are:

- `0`: passed, also when every test was skipped;
- `2`: a test failed;
- `5`: the command line is not valid;
- `8`: no test matched the filter.

**Example.** A filter that may match nothing, where that is fine:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/**[Category=Area-Schemas]" --ignore-exit-code 8
```

**What goes wrong.**

- `8` for a category written as an area: `Category=Access` matches nothing, `Category=Area-Access` does.
- `5` for TUnit's options given to the whole solution: `dotnet test --solution 42.mono.slnx --treenode-filter …`. The xUnit modules refuse them; give them with `--project`.
- `0` for a run without a target. Every test was skipped ([Skip reasons](#skip-reasons)).

**Reference.** [Attributes and filters](../readme.md#attributes-and-filters) and [Running](../readme.md#running) in the reference.

## Try it

See a skip reason. It needs nothing: without a target the test is skipped, and the terminal says why:

```bash
dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/AnnotationEditTests/Story_SetGet_RoundTrip"
```

See a settings error. It needs nothing either: the profile does not exist, so every test fails at once with the message:

```bash
UITESTS_PROFILE=nonexistent dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/AnnotationEditTests/Story_SetGet_RoundTrip"
```

## Where to go next

- [The guide's contents](readme.md) and its [index of concepts](readme.md#index-of-concepts), to find the home of a concept that a message names.
- The suites' tables: [the admin UI's](../../../../Platform/UI.Admin.AutomationTests/automation-tests.md#troubleshooting) and [the CLI's](../../../../Platform/Cli.AutomationTests/automation-tests.md#troubleshooting).
- [The reference of the libraries](../readme.md), with every setting and attribute.
