# 04 Tests without a browser

## What you will learn

A suite does not have to drive a page. This chapter shows how a test runs a command-line tool against the target with `AutomationTest`, with the CLI suite as the example. You will see how a test runs `sform` and checks its result, where each run keeps its state, how a test answers prompts and edits in an editor, and how it acts as a machine.

## `AutomationTest`

**The problem.** A test of a command line needs most of what a browser test has: the settings, the skip without a target, a pool user, seeded data, artifacts, retries and the report. It does not need a browser. A run that starts Playwright for nothing is slower, and it needs installed browsers on every agent.

**The concept.** `AutomationTest` is the base class of `UiTest` without the page. Its `UsesBrowser` is `false`, so the test's scope opens no browser context before the test. `UiTest` seals it to `true`. The rest is the same in both: the hooks, `[TestCase]`, the categories, `[ConfiguredRetry]`, the report and the artifacts.

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/AutomationTest.cs#AutomationTest.UsesBrowser -->
```csharp
protected virtual bool UsesBrowser => false;
```

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiTest.cs#UiTest.UsesBrowser -->
```csharp
protected sealed override bool UsesBrowser => true;
```

The session starts the browser provider only when a test may need it. When a selected test is a `UiTest`, the provider starts with the session. Otherwise it starts at the first `OpenBrowserAsync`, the call a test makes when it needs a browser for a moment, such as the CLI suite's device page:

<!-- excerpt: src/Libraries/Testing/UI.Automation.Runtime.TUnit/src/UiAutomationSession.cs#UiAutomationSession.ChooseBrowserProviderStart -->
```csharp
internal static BrowserProviderStart ChooseBrowserProviderStart(IEnumerable<Type> testClasses)
{
    ArgumentNullException.ThrowIfNull(testClasses);
    return testClasses.Any(type => typeof(UiTest).IsAssignableFrom(type)) ? BrowserProviderStart.WithSession : BrowserProviderStart.OnFirstLease;
}
```

Without a page, the evidence of a test is what it attaches. `Scope.AttachTextAsync` writes a text artifact through the scope's redaction. `Scope.AddSecret` masks a secret the test learned at run time, such as the key of a machine it created: in the artifacts and the report, and in the failure that TUnit prints and writes into its own reports ([Secrets in a failure](../readme.md#secrets-in-a-failure)). Register it before the first check whose message may hold it.

**What goes wrong.**

- A test without a browser that reads `Scope.Page` fails with `The test scope has no page: it runs without a browser (TestScopeOptions.Browser is false); OpenBrowserAsync opens a context, whose NewPageAsync opens one.`
- A browser that does not start fails only the tests that ask for one, as Blocked ([16, Blocked tests](16-troubleshooting.md#blocked-tests); `BrowserUnavailableException`). In the CLI suite the device page's self tests skip instead, with `Playwright's Chromium is not installed (…); pwsh bin/<configuration>/net10.0/playwright.ps1 install chromium.`
- The classes of the selected tests decide when the provider starts, not `UsesBrowser`. An `AutomationTest` that overrides `UsesBrowser` does not start the provider with the session. The provider starts when that test's scope first asks for a browser, so the test waits for the start. (`OnFirstLease` means the first browser a scope leases, not a pool user's lease.)

**Reference.** [Tests without a browser: `AutomationTest`](../readme.md#tests-without-a-browser-automationtest), and its [Limits](../readme.md#limits). The browser side is in [03 Browser tests](03-browser-tests.md).

## Running a command line

**The problem.** A test of a command line must run the real program the way a person does, and get the same result on every machine. A prompt must not wait forever, a secret must not reach a log, and a failure must show what the program printed.

**The concept.** In the CLI suite, `CliTest` derives from `AutomationTest`. `Sform(...)` runs the source build of sform to its end as the leased pool user and returns an `SformResult`. The runner builds the environment from scratch, closes the standard input, and kills the process tree after `Cli:TimeoutMs`. It attaches every run to the test as `sform-<n>.txt`, with the secrets that sform printed masked. The assertions of `SformResult` check the exit code and the output, and return the result, so they chain. The runner and `SformResult` are in the shared project `Cli.Automation` (`src/Platform/Cli.Automation/src/Running/`), which the journeys use too, through `SformSession` ([13, The shared page objects and runner](13-journeys.md#the-shared-page-objects-and-runner)):

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Account/AccessPointTests.cs#AccessPointTests.Points_GetAsContributor_Refused -->
```csharp
[Test]
[TestCase(274)]
[UserRole(Role.Contributor)]
[Covers("account points get")]
public async Task Points_GetAsContributor_Refused()
{
    await Step(1, "Run sform account points get -p as a Contributor");
    (await Sform("account", "points", "get", "-p", ProjectKey))
        .ShouldExitWith(CliExit.WrongInput)
        .ShouldContain($"You don't have administration permissions to the access point '{ProjectKey}'.")
        .ShouldNotContain("# Access point");
}
```

A test starts without a default project, so a command that works in a project names it. `InProject(...)` adds the `-p` and `-v` of the project the test acts in:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliTest.cs#CliTest.InProject -->
```csharp
protected string[] InProject(params string[] arguments)
{
    ArgumentNullException.ThrowIfNull(arguments);
    return [.. arguments, "-p", ProjectKey, "-v", View];
}
```

Each assertion names what it checked and how it fails:

<!-- excerpt: src/Platform/Cli.Automation/src/Running/SformResult.cs#SformResult.ShouldSucceed -->
```csharp
public SformResult ShouldSucceed()
{
    return Check(ExitCode == 0, "sform succeeded (exit 0)", () => Fail("did not succeed", expected: "0 (Success)"));
}
```

The sentence, "sform succeeded (exit 0)", is what a recording shows for the check. A check of the test's own, such as one on a run's JSON, goes through `Verify("<what holds>", () => …)`, which gives it a sentence too and rethrows its failure. How the checks become captions is in [09 Recordings](09-recordings.md#terminal-recordings).

**What goes wrong.**

- A failed assertion throws an `SformAssertionException`. Its message is the command line, what went wrong, the exit code with the one expected, the duration and both streams, all redacted. If sform showed the access point to the Contributor, the test above would fail like this:

  ```text
  sform account points get -p <org>.<project> ended with another code: exit 0 (Success), expected 2 (WrongInput).
  exit 0 (Success) after <n> s
  --- stdout ---
  …
  --- stderr ---
  …
  ```

- A run that does not end in time fails with `sform … did not end within 120 s; its process tree was killed.` (an `SformTimeoutException` with the output so far). A run usually waits like that for a device code that nobody approved.
- A prompt on the closed standard input does not wait: sform ends at once, with 43 (`InteractionNeeded`) or 2. The self test `PromptOnRedirectedInput_FailsFast` checks this. A command that prompts needs a terminal (next sections).
- A process that sform started and that kept its streams open is killed. The run then ends with `[the tests stopped reading: a process sform started kept its standard streams open after sform ended]` on its standard error.

**Reference.** In the CLI suite's runbook, [Running sform](../../../../Platform/Cli.AutomationTests/automation-tests.md#running-sform), [`CliTest`](../../../../Platform/Cli.AutomationTests/automation-tests.md#clitest), [`SformRunOptions`](../../../../Platform/Cli.AutomationTests/automation-tests.md#sformrunoptions) and [`SformResult`](../../../../Platform/Cli.AutomationTests/automation-tests.md#sformresult).

## Homes and working directories

**The problem.** sform keeps state: a session, a default project, an editor, its logs. If the tests shared one profile, a test would see what the test before it left, and two parallel tests would overwrite each other's session. The developer's own profile would change. And a job that uploads the artifacts must never upload a session or a secret file.

**The concept.** Every run gets `SFORM_HOME`, so sform keeps all its files there. The homes and the tests' working directories are under one folder of the run, outside the artifacts:

```text
<temp>/sform-automation/<runId>/
├── homes/<user fingerprint>/      a pool user's home for the session, signed in once
├── homes/tests/<id>/              an empty home of one test, removed when the test ends
└── work/<class>.<method>-<id>/    the test's working directory, removed when the test passes
```

**Example.** `SformHomeKind` names the three kinds of home:

<!-- excerpt: src/Platform/Cli.Automation/src/Access/SformHomeKind.cs#SformHomeKind -->
```csharp
public enum SformHomeKind
{
    // A pool user's, for the session, signed in once and reused by the user's tests.
    User,

    // An empty folder of one test: [FreshSignIn], CliTest.FreshHome().
    Fresh,

    // An empty folder of one test for a machine's runs: no user state at all.
    Machine,
}
```

A pool user's home lives for the whole session, so the user signs in once. Before each test the runner removes the home's `sform.settings.json`, so every test starts without a default project and without an editor. A lease is exclusive, so two tests never share a home. A test that must sign in itself is marked `[FreshSignIn]` and gets an empty home.

**What goes wrong.**

- A test that relies on the default project of an earlier test finds none. Name the project with `InProject(...)`, or set it in the test.
- A test that does not pass keeps its working directory and attaches `work-files.txt`, the list of its files without their contents. The list starts with `The working directory of the test (kept, outside the artifacts): <path>`. `Cli:KeepWorkingDirectories` keeps the folder after a pass too.
- A file in the working directory never reaches the artifacts by itself. A test attaches a file that a failure needs with `AttachFileAsync`, which redacts it.

**Reference.** [Homes and working directories](../../../../Platform/Cli.AutomationTests/automation-tests.md#homes-and-working-directories).

## The terminal and the fake editor

**The problem.** Some commands need a person at the keyboard. They ask in a prompt, or they open an editor and wait for it. On a redirected input sform refuses a prompt, so a plain `Sform(...)` cannot test them. A real editor needs a person too.

**The concept.** Two stand-ins take the person's place: a pseudo terminal, in which the test answers the prompts, and a fake editor, which edits the file as the test tells it.

**The terminal (the catalogue's mode T).** `StartSformInTerminal(...)` runs sform in a pseudo terminal: ConPTY on Windows, util-linux `script` on Linux. It returns a running `SformProcess`. The test waits for text with `ExpectAsync`, answers with `SendAsync`, `SendLineAsync` and `SendKeyAsync`, and ends with `WaitForExitAsync`, which returns an `SformResult`. The test is marked `[Terminal]`, so it skips where no pseudo terminal exists:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Account/AccountSetTests.cs#AccountSetTests.AccountSet_Interactive_SelectsProject -->
```csharp
[Test]
[TestCase(269)]
[UserRole(Role.Any)]
[Terminal]
[Covers("account set")]
public async Task AccountSet_Interactive_SelectsProject()
{
    (await Sform("account", "set", "-p", ProjectKey)).ShouldSucceed();

    await Step(1, "Run sform account set in a terminal");
    await using var terminal = await StartSformInTerminal("account", "set");
    await terminal.ExpectAsync($"Currently the default project is set to {ProjectKey} and view is default.");
    await terminal.ExpectAsync("Which project would you like to set as default");
    await terminal.ExpectAsync(ProjectKey);
    await Step(2, "Pick the target project from the list");
    await terminal.SendKeyAsync(TerminalKey.Enter);
    await terminal.ExpectAsync($"Default project set to {ProjectKey} with view default.");
    (await terminal.WaitForExitAsync()).ShouldSucceed();

    await AssertDefaultAsync("default");
}
```

The same command on a redirected input is a case of its own, `AccountSet_RedirectedWithoutProject_Fails`: sform ends with 2 and `! sform cannot ask for the default project: the input is redirected.`

**The fake editor (the catalogue's mode E).** The `edit` commands open the editor of the home's settings. `UseEditorAsync()` makes the suite's fake editor that editor. `editor.With(EditorChange.…)` returns the options of one run of sform: what the editor does to the document when sform opens it. `editor.ReadLog(options)` tells what sform gave the editor in that run:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Configurations/ConfigHistoryTests.cs#ConfigHistoryTests.Config_Edit_StoresChange -->
```csharp
[Test]
[TestCase(434)]
[UserRole(Role.Editor)]
[Covers("story config edit", "arg0", "-y", "--yes")]
public async Task Config_Edit_StoresChange()
{
    var key = CliData.ResponsibilityKey();
    (await Sform(InProject("story", "set", key))).ShouldSucceed();
    var before = (await Sform(InProject("story", "config", "set", key, "-x", "a=1"))).ShouldSucceed().JsonNode()["Version"]!.GetValue<long>();
    var editor = await UseEditorAsync();

    await Step(1, "Run config edit -y");
    var five = editor.With(EditorChange.Merge("""{ "a": 5 }"""));
    var first = (await Sform(five, InProject("story", "config", "edit", key, "-y")))
        .ShouldSucceed()
        .ShouldContain($"Configuration for '{key}' has been saved (version ");
    var fifth = ConfigOutput.SavedVersion(first);
    await Assert.That(fifth).IsGreaterThan(before);
    await Assert.That(editor.ReadLog(five).Single().OriginalJson()!["a"]!.GetValue<long>()).IsEqualTo(1L);
    await AssertStoredAsync(InProject("story", "config", key), fifth, 5);

    await Step(2, "Run config edit --yes");
    var six = editor.With(EditorChange.Merge("""{ "a": 6 }"""));
    var second = (await Sform(six, InProject("story", "config", "edit", key, "--yes"))).ShouldSucceed();
    var sixth = ConfigOutput.SavedVersion(second);
    await Assert.That(sixth).IsGreaterThan(fifth);
    await Assert.That(editor.ReadLog(six).Single().OriginalJson()!["a"]!.GetValue<long>()).IsEqualTo(5L);
    await AssertStoredAsync(InProject("story", "config", key), sixth, 6);
}
```

A command that both prompts and edits, such as `story edit`, uses both modes: `StartSformInTerminal(editor.With(…), …)`.

**What goes wrong.**

- Where no pseudo terminal exists, a `[Terminal]` test skips with a reason that starts with `Terminal: `, for example `Terminal: A pseudo terminal on Linux needs util-linux script (/usr/bin/script); install util-linux (or bsdutils).` macOS is not supported: `Terminal: A pseudo terminal is not supported on <OS>: only Windows (ConPTY) and Linux (util-linux script).`
- Each wait of an `SformProcess` has 30 s. A text that never comes fails with `<command line> wrote no '<text>' within 30 s.` and what sform wrote so far. When sform ends first, the message is `<command line> ended before it wrote '<text>'.` with its exit code.
- In a terminal, the standard output and the standard error are one screen: `StdOut` has both, and `StdErr` is empty.
- `Editor exited with code 65.` means that the test ran `edit` without `editor.With(…)`, so the fake editor got no change to make.
- A change that gives the stored document again is `No changes detected.` and exit 42. Merging the same patch twice does that.
- Call `editor.With(…)` once per run of sform. Reusing its result for a second run continues the first run, and the log puts both under one name.

**Reference.** [`SformProcess` and the terminal](../../../../Platform/Cli.AutomationTests/automation-tests.md#sformprocess-and-the-terminal) and [The fake editor (mode E)](../../../../Platform/Cli.AutomationTests/automation-tests.md#the-fake-editor-mode-e).

## Machines

**The problem.** Pipelines run sform as a machine, with `STORYTELLER_*` credentials and nobody to sign in. A test of that must not lease a pool user it does not need. It must not leak the machine's key, and it can run only on a target that has such a machine.

**The concept.** There are two kinds of machine in a test:

- **A machine the test creates.** `CreateMachineAsync(options…)` runs `sform account machine create` in the acting project as the leased user. It registers the machine's deletion before anything else is checked, and every secret it printed becomes a secret of the test.
- **A machine of the target.** `Machines:<name>` in the settings holds its credentials, and `MachineOf("<name>")` reads them. The test is marked `[RequiresMachine("<name>")]`, so it skips on a target without that machine.

`AsMachine(...)` gives the options of a run as a machine: its `STORYTELLER_*` variables and an empty home of its own (`SformHomeKind.Machine`). This test creates a machine and signs in with it:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/Tests/Machines/MachineLifecycleTests.cs#MachineLifecycleTests.Machine_CreateApiKey_ReadsOnly -->
```csharp
[Test]
[TestCase(259)]
[Elementary]
[UserRole(Role.Editor)]
[Covers("account machine create", "-r")]
public async Task Machine_CreateApiKey_ReadsOnly()
{
    var key = CliData.ResponsibilityKey();
    (await Sform(InProject("story", "set", key))).ShouldSucceed();

    await Step(1, "Run machine create -r");
    var machine = await CreateMachineAsync("-r");

    await Assert.That(machine.CredentialKind).IsEqualTo("ApiKey");
    await Assert.That(machine.AccessKey).IsNotNull();
    await Assert.That(machine.Scopes.Select(NormalizeScope)).IsEquivalentTo(new[] { "annotationread", "configurationread" });
    machine.Result
        .ShouldContain("Make sure to copy the access key (secret), it is not stored anywhere.")
        .ShouldContain("To sign in sform in a pipeline, set:")
        .ShouldContain($"STORYTELLER_ENDPOINT={Target.BaseUrl}")
        .ShouldContain("STORYTELLER_API_KEY=<access key above>");

    await Step(2, "Run sform account with the key");
    var asMachine = AsMachine(machine.ApiKeyCredentials);
    (await Sform(asMachine, "account"))
        .ShouldSucceed()
        .ShouldContain($"Signed in as machine {machine.Id} with an API key")
        .ShouldContain($"Project {ProjectKey} with {View} view.");

    await Step(3, "Read with story get as the machine");
    var read = (await Sform(asMachine, "story", "get", key)).ShouldSucceed();
    await Assert.That(read.JsonNode()["AnnotationKey"]!.GetValue<string>()).IsEqualTo(key);
}
```

A test that only acts as a machine of the target is marked `[MachineOnly]`. It then leases no pool user:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliTest.Roles.cs#CliTest.LeasesUser -->
```csharp
protected override bool LeasesUser => !HasCategory(CliCategories.MachineOnly);
```

**What goes wrong.**

- A test that calls `MachineOf` without `[RequiresMachine]` fails on a target without the machine, instead of skipping:

<!-- excerpt: src/Platform/Cli.AutomationTests/src/CliTest.Machines.cs#CliTest.MachineOf -->
```csharp
protected MachineCredentials MachineOf(string name)
{
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    if (!Machines.TryGetValue(name, out var machine) || !machine.HasCredential)
    {
        throw new InvalidOperationException(
            $"Machines:{name} is not configured with a credential; set Machines:{name}:ApiKey (user secrets or UITESTS_Machines__{name}__ApiKey) and mark the test [RequiresMachine(\"{name}\")] so it skips without one.");
    }

    return MachineCredentials.FromSettings(name, machine, Target.BaseUrl, Settings.ResolvePath);
}
```

- With the attribute, the test skips with `Requires the machine apikey: Machines:apikey is not configured with a credential (…)`. How that skip works is in [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md#requirements-of-a-test).
- The target check reads with each configured machine. A wrong or revoked key, or one without `Annotation.Read`, fails the check with `Machines:<name> cannot read …`, and every test fails with it.

**Reference.** The [`Machines`](../../../../Platform/Cli.AutomationTests/automation-tests.md#machines) settings, and the machine members of [`CliTest`](../../../../Platform/Cli.AutomationTests/automation-tests.md#clitest).

## Try it

The CLI suite's self tests run the built sform, the fake editor and the pseudo terminal without a target. They need nothing but a build:

```bash
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/**[Category=SelfTest]"

# one class: the runner (environment, timeout, a prompt on the closed input), or the fake editor through sform
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/*/*/SformRunnerSelfTests/*"
dotnet test --project src/Platform/Cli.AutomationTests/src --treenode-filter "/*/*/EditorThroughSformSelfTests/*"
```

The terminal self tests skip without a pseudo terminal, and the device page's self tests skip without Playwright's Chromium.

The tests of this chapter run against a target. With the local API (Aspire, `http://localhost:7071/api`) and the CLI pool's passwords in the user secrets:

```bash
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/AccessPointTests/*"
UITESTS_PROFILE=dev dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/MachineLifecycleTests/*"
```

Without a target every test skips with a reason ([02 A first test](02-first-test.md#skipping-without-a-target)).

## Where to go next

- [05 Test data](05-test-data.md): the generated names of `CliData`, and the disposable project of `[DisposableProject]`.
- [06 Selecting and shaping runs](06-selecting-and-shaping-runs.md): the categories `MachineOnly`, `Terminal`, `Requires-` and `Machine-` in a filter, and how the skips work.
- [07 Cases and test management](07-cases-and-test-management.md): `[TestCase]`, and `[Covers]` in the [command coverage](07-cases-and-test-management.md#command-coverage).
- [09 Recordings](09-recordings.md#terminal-recordings): the terminal recording of a test's runs.
- The runbook of the CLI suite: [CLI Automation Tests](../../../../Platform/Cli.AutomationTests/automation-tests.md).
